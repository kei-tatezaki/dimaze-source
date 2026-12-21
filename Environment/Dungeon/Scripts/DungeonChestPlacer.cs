using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋・廊下モジュールに宝箱を置くコンポーネント。<see cref="DungeonPotPlacer"/> の宝箱版。
    ///
    /// ■ 壺との違い
    /// 壺は「どこを歩いても壊せるものがある」ための量。宝箱は<b>層に数個</b>で、
    /// 見つけた瞬間が報酬になる。なので 1 モジュールに最大 1 個、確率で置く。
    ///
    /// ■ レア度
    /// <see cref="ChestRarityRules"/> で層の深さから抽選する。見た目（鉄 / 銀 / 金）と
    /// 中から出る武器の最低レア度が、これひとつで決まる。
    /// 座標から作ったシードで引くので、同じ間取りなら同じ宝箱が同じ場所に出る。
    ///
    /// ■ 置き場所
    /// 壺と同じく <see cref="DungeonModule.CollectFloorFootprints"/> の床の箱から点を撒く。
    /// ただし宝箱は:
    ///   ・必ず壁際（部屋の真ん中に宝箱がぽつんとあると作り物に見える）
    ///   ・開口の前と部屋の中央は大きく空ける
    ///   ・既に置かれている壺・柱・小物と重ならない（壺より後に走る）
    ///
    /// ■ 実行順
    /// <see cref="DungeonPotPlacer"/>(120) の<b>後</b>。壺の位置を占有として拾うため。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonModule))]
    [DefaultExecutionOrder(130)]
    public class DungeonChestPlacer : MonoBehaviour
    {
        public const string ChestRootName = "Chests";

        /// <summary>
        /// 普通の部屋・廊下に確率で宝箱を置くか（2026-11-04）。OFF のとき置くのは
        /// 宝物庫（<see cref="GuaranteeOne"/> を立てた所）と、動作確認の強制だけ。層の設定（DungeonLayerProfile.autoChestsInRooms）から入る。
        /// </summary>
        public static bool AutoPlaceInRooms = false;

        /// <summary>これより大きい塊は「置物」ではなく部屋の構造とみなす。</summary>
        const float MaxOccupantRadius = 3f;

        [Header("プレハブ")]
        [Tooltip("置く宝箱。WorldTreasureChest を持つプレハブ。未設定なら何もしない。")]
        public GameObject chestPrefab;

        // ------------------------------------------------------------------
        [Header("数")]
        [Tooltip("このモジュールに宝箱が 1 個置かれる確率。")]
        [Range(0f, 1f)] public float chestChance = 0.18f;

        [Tooltip("このモジュールに置く上限。2 以上にすると 1 個ずつ chestChance で追加抽選する。")]
        [Min(0)] public int maxChests = 1;

        [Tooltip("宝箱どうしを離す距離(m)。maxChests が 1 なら効かない。")]
        [Min(0f)] public float minChestSeparation = 10f;

        // ------------------------------------------------------------------
        [Header("レア度")]
        [Tooltip("ON: 層の深さで抽選する（既定）。OFF: 下の固定レア度を使う。")]
        public bool rollRarityByDepth = true;

        [Tooltip("rollRarityByDepth が OFF のときのレア度。")]
        public ItemRarity fixedRarity = ItemRarity.Common;

        [Tooltip("実際より深い層として扱う下駄。特別な部屋で当たりを出やすくする。")]
        [Min(0)] public int rarityDepthBonus;

        // ------------------------------------------------------------------
        [Header("置き場所")]
        [Tooltip("床の縁からの距離(m)。宝箱の奥行きぶんは最低でも要る。")]
        [Min(0.1f)] public float wallInset = 1.1f;

        [Tooltip("宝箱 1 個の占有半径(m)。")]
        [Min(0.1f)] public float footprintRadius = 0.95f;

        [Tooltip("開口(Socket)の前をこの半径だけ空ける。")]
        [Min(0f)] public float doorClearRadius = 3f;

        [Tooltip("部屋の中央をこの半径だけ空ける。")]
        [Min(0f)] public float centerClearRadius = 4f;

        [Tooltip("床の箱がこの幅(m)を下回るなら、その箱には置かない。")]
        [Min(0f)] public float minFloorSpan = 2.4f;

        [Tooltip("1 個あたりの試行回数の上限。")]
        [Min(1)] public int attemptsPerChest = 40;

        // ------------------------------------------------------------------
        [Header("実地確認 (コライダー)")]
        public bool verifyFloorByRaycast = true;
        public bool verifyClearanceByOverlap = true;
        public LayerMask solidMask = ~0;

        [Min(0.05f)] public float floorHeightTolerance = 0.35f;

        // ------------------------------------------------------------------
        [Header("見た目")]
        [Tooltip("壁を背にして置く。ON にすると宝箱の正面が部屋の内側を向く。")]
        public bool faceRoomCenter = true;

        [Tooltip("向きに足すランダムな振れ幅(度)。きっちり揃うと並べた感が出る。")]
        [Range(0f, 90f)] public float yawJitter = 18f;

        [Tooltip("レンダラ境界の底を床に合わせる。")]
        public bool snapToGroundByBounds = true;

        [Tooltip("宝箱は数が少ないので影を落としてよい。存在感が出る。")]
        public bool castShadows = true;

        // ------------------------------------------------------------------
        [Header("NavMesh")]
        [Tooltip("ON: NavMesh に焼いて障害物にする。OFF(既定): 焼かない。")]
        public bool bakeIntoNavMesh;

        // ------------------------------------------------------------------
        [Header("乱数")]
        [Tooltip("ON: 部屋のワールド座標からシードを作る。同じ間取りなら毎回同じ結果になる。")]
        public bool seedFromWorldPosition = true;

        public int seed = 7743;

        // ------------------------------------------------------------------
        [Header("実行")]
        public bool placeOnStart = true;

        [Tooltip("ON: 確率を無視して必ず 1 個置く。動作確認用。")]
        public bool forceChestForTesting;

        public bool logGeneration;
        public bool drawGizmos = true;

        // ------------------------------------------------------------------
        public int SpawnedChestCount { get; private set; }

        /// <summary>
        /// 層の保証（<see cref="DungeonFloorChestGuarantee"/>）がこのモジュールを選んだら true。
        /// 1 個目を確率なしで置く。フラグとして持たせるのは、あとから Start の Place() が
        /// 走り直しても同じ結果（保証ぶんの宝箱が残る）になるようにするため。
        /// </summary>
        public bool GuaranteeOne { get; set; }

        /// <summary>
        /// 素材箱の配置（<see cref="DungeonMaterialChestPlacement"/>）がこのモジュールを選んだら true。
        /// 確率なしで 1 個置き、それを素材箱にする（2026-11-17）。
        /// </summary>
        public bool MaterialChest { get; set; }

        Transform _root;
        readonly List<Vector4> _occupied = new List<Vector4>(64);
        readonly List<Bounds> _floors = new List<Bounds>(16);
        readonly List<Vector3> _chestPositions = new List<Vector3>(4);

        // ==================================================================
        void Start()
        {
            if (placeOnStart) Place();
        }

        [ContextMenu("Place Chests")]
        public void Place()
        {
            Clear();

            if (!AutoPlaceInRooms && !GuaranteeOne && !MaterialChest && !forceChestForTesting)
                return;

            if (chestPrefab == null)
            {
                if (logGeneration)
                    Debug.LogWarning($"[{nameof(DungeonChestPlacer)}] 宝箱プレハブが未設定: {name}", this);
                return;
            }

            _floors.Clear();
            var module = GetComponent<DungeonModule>();
            if (module == null || module.CollectFloorFootprints(_floors) == 0)
                return;

            // 宝箱は壺より大きいので、狭い床は最初から外す
            for (int i = _floors.Count - 1; i >= 0; i--)
            {
                Bounds b = _floors[i];
                if (b.size.x < minFloorSpan || b.size.z < minFloorSpan) _floors.RemoveAt(i);
            }
            if (_floors.Count == 0) return;

            Bounds total = _floors[0];
            for (int i = 1; i < _floors.Count; i++) total.Encapsulate(_floors[i]);

            var rng = new System.Random(ResolveSeed());

            int depth = WeaponRarityRules.ResolveCurrentDepth(transform);

            EnsureRoot();
            SeedOccupied();

            if (verifyFloorByRaycast || verifyClearanceByOverlap)
                Physics.SyncTransforms();

            int slots = MaterialChest ? 1 : Mathf.Max(Mathf.Max(0, maxChests), GuaranteeOne ? 1 : 0);
            for (int made = 0; made < slots; made++)
            {
                bool forced = (forceChestForTesting || GuaranteeOne || MaterialChest) && made == 0;
                // 層の修飾（ディムグリフ「宝」）
                float chance = Mathf.Clamp01(chestChance * LayerRunState.ChestChanceMultiplier);
                if (!forced && rng.NextDouble() > chance) continue;

                // 保証の 1 個は置けないと困るので、場所探しを多めに粘る。
                if (!TryFindSpot(rng, total, out Vector3 pos, forced ? 4 : 1)) continue;

                ItemRarity rarity = rollRarityByDepth
                    ? ChestRarityRules.Roll(rng, depth, rarityDepthBonus)
                    : ChestRarityRules.Clamp(fixedRarity);

                // 層の修飾（ディムグリフ「鉱脈」）で下限が上がる
                rarity = LayerRunState.Raise(rarity, LayerRunState.ChestMinRarity);

                SpawnChest(pos, total, rarity, rng);
            }

            if (logGeneration && SpawnedChestCount > 0)
                Debug.Log($"[ChestPlacer] {name}: 宝箱{SpawnedChestCount}個 (層{depth})", this);
        }

        [ContextMenu("Clear Chests")]
        public void Clear()
        {
            SpawnedChestCount = 0;
            _occupied.Clear();
            _chestPositions.Clear();
            _root = null;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c != null && c.name == ChestRootName) DestroyAny(c.gameObject);
            }
        }

        int ResolveSeed()
        {
            if (!seedFromWorldPosition) return seed;

            Vector3 p = transform.position;
            int hx = Mathf.RoundToInt(p.x * 2f);
            int hy = Mathf.RoundToInt(p.y * 2f);
            int hz = Mathf.RoundToInt(p.z * 2f);
            unchecked
            {
                // 壺とは別のソルト。同じ数列だと壺と宝箱が同じ場所を狙う
                int h = seed ^ 0x5C3D;
                h = h * 397 ^ hx;
                h = h * 397 ^ hy;
                h = h * 397 ^ hz;
                return h;
            }
        }

        void EnsureRoot()
        {
            _root = new GameObject(ChestRootName).transform;
            _root.SetParent(transform, false);

            if (!bakeIntoNavMesh)
            {
                var modifier = _root.gameObject.AddComponent<NavMeshModifier>();
                modifier.ignoreFromBuild = true;
                modifier.applyToChildren = true;
            }
        }

        // ==================================================================
        //  置き場所さがし
        // ==================================================================
        bool TryFindSpot(System.Random rng, Bounds total, out Vector3 pos, int attemptMultiplier = 1)
        {
            pos = default;
            float sepSqr = minChestSeparation * minChestSeparation;

            int attempts = attemptsPerChest * Mathf.Max(1, attemptMultiplier);
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                Bounds floor = PickFloorByArea(rng);
                if (!TryPickEdgePoint(rng, floor, out float x, out float z)) continue;
                if (!TryGetFloorTop(x, z, out float y)) continue;

                var candidate = new Vector3(x, y, z);

                float dx = x - total.center.x, dz = z - total.center.z;
                if (dx * dx + dz * dz < centerClearRadius * centerClearRadius) continue;

                bool tooClose = false;
                for (int c = 0; c < _chestPositions.Count; c++)
                {
                    if ((_chestPositions[c] - candidate).sqrMagnitude < sepSqr) { tooClose = true; break; }
                }
                if (tooClose) continue;

                if (IsNearSocket(candidate, doorClearRadius)) continue;
                if (!IsFree(candidate, footprintRadius)) continue;
                if (!VerifyOnSite(ref candidate)) continue;

                pos = candidate;
                return true;
            }

            return false;
        }

        bool VerifyOnSite(ref Vector3 pos)
        {
            if (verifyFloorByRaycast)
            {
                var from = new Vector3(pos.x, pos.y + 2f, pos.z);
                if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 4f,
                                     solidMask, QueryTriggerInteraction.Ignore))
                    return false;

                if (Mathf.Abs(hit.point.y - pos.y) > floorHeightTolerance)
                    return false;

                pos.y = hit.point.y;
            }

            if (verifyClearanceByOverlap)
            {
                var center = new Vector3(pos.x, pos.y + footprintRadius + 0.1f, pos.z);
                if (Physics.CheckSphere(center, footprintRadius * 0.8f,
                                        solidMask, QueryTriggerInteraction.Ignore))
                    return false;
            }

            return true;
        }

        Bounds PickFloorByArea(System.Random rng)
        {
            float total = 0f;
            for (int i = 0; i < _floors.Count; i++) total += _floors[i].size.x * _floors[i].size.z;
            if (total <= 0f) return _floors[0];

            float pick = (float)rng.NextDouble() * total;
            for (int i = 0; i < _floors.Count; i++)
            {
                pick -= _floors[i].size.x * _floors[i].size.z;
                if (pick <= 0f) return _floors[i];
            }
            return _floors[_floors.Count - 1];
        }

        /// <summary>床の箱の 4 辺のどれかに寄せた点。宝箱は必ず壁を背にする。</summary>
        bool TryPickEdgePoint(System.Random rng, Bounds floor, out float x, out float z)
        {
            x = z = 0f;

            float insetX = Mathf.Min(wallInset, floor.size.x * 0.45f);
            float insetZ = Mathf.Min(wallInset, floor.size.z * 0.45f);
            if (insetX <= 0.01f || insetZ <= 0.01f) return false;

            float padX = Mathf.Min(insetX * 2f, floor.size.x * 0.4f);
            float padZ = Mathf.Min(insetZ * 2f, floor.size.z * 0.4f);

            switch (rng.Next(4))
            {
                case 0:
                    x = Mathf.Lerp(floor.min.x + padX, floor.max.x - padX, (float)rng.NextDouble());
                    z = floor.min.z + insetZ;
                    break;
                case 1:
                    x = Mathf.Lerp(floor.min.x + padX, floor.max.x - padX, (float)rng.NextDouble());
                    z = floor.max.z - insetZ;
                    break;
                case 2:
                    x = floor.min.x + insetX;
                    z = Mathf.Lerp(floor.min.z + padZ, floor.max.z - padZ, (float)rng.NextDouble());
                    break;
                default:
                    x = floor.max.x - insetX;
                    z = Mathf.Lerp(floor.min.z + padZ, floor.max.z - padZ, (float)rng.NextDouble());
                    break;
            }
            return true;
        }

        bool TryGetFloorTop(float x, float z, out float y)
        {
            y = 0f;
            bool found = false;
            for (int i = 0; i < _floors.Count; i++)
            {
                Bounds b = _floors[i];
                if (x < b.min.x || x > b.max.x || z < b.min.z || z > b.max.z) continue;
                if (!found || b.max.y > y) { y = b.max.y; found = true; }
            }
            return found;
        }

        // ==================================================================
        //  生成
        // ==================================================================
        void SpawnChest(Vector3 pos, Bounds total, ItemRarity rarity, System.Random rng)
        {
            GameObject go = Spawn(chestPrefab, _root, MaterialChest ? "MaterialChest" : $"Chest_{rarity}_{SpawnedChestCount:00}");

            float yaw;
            if (faceRoomCenter)
            {
                Vector3 toCenter = new Vector3(total.center.x - pos.x, 0f, total.center.z - pos.z);
                yaw = toCenter.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(toCenter.normalized, Vector3.up).eulerAngles.y
                    : (float)rng.NextDouble() * 360f;
                yaw += ((float)rng.NextDouble() * 2f - 1f) * yawJitter;
            }
            else
            {
                yaw = (float)rng.NextDouble() * 360f;
            }

            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));

            if (snapToGroundByBounds) SnapBottomTo(go, pos.y);
            SetShadows(go, castShadows);

            var chest = go.GetComponentInChildren<WorldTreasureChest>(true);
            if (chest != null && MaterialChest)
                chest.ConfigureAsMaterialChest();
            else if (chest != null)
                chest.ConfigureRarity(rarity);
            else if (logGeneration)
                Debug.LogWarning($"[{nameof(DungeonChestPlacer)}] {chestPrefab.name} に WorldTreasureChest が無い", this);

            _chestPositions.Add(pos);
            MarkOccupied(pos, footprintRadius);
            SpawnedChestCount++;

            TrySpawnFairiesNearChest(pos, total, rng);
        }

        // ------------------------------------------------------------------
        //  宝箱のまわりの妖精（2026-10-21 本人「自動生成でダンジョン内にも。宝箱の周りとか」）
        //  ドレインホールで吸うと、赤は HP、青は魔力が戻る。全回復はしない（取得演出の妖精だけが全回復）。
        // ------------------------------------------------------------------
        [Header("宝箱のまわりの妖精")]
        [Range(0f, 1f)] public float fairyNearChestChance = 0.6f;
        [Range(0f, 1f)] public float secondFairyChance = 0.35f;
        [Range(0f, 1f)] public float fairyHealthChance = 0.6f;
        [Range(0f, 1f)] public float fairyHealFraction = 0.25f;
        [Range(0f, 1f)] public float fairyManaFraction = 0.25f;

        void TrySpawnFairiesNearChest(Vector3 chestPos, Bounds total, System.Random rng)
        {
            if (!Application.isPlaying || fairyNearChestChance <= 0f)
                return;
            // 抽選は宝箱と同じ乱数列から引く（同じ間取りなら同じ妖精）
            if (rng.NextDouble() > fairyNearChestChance)
                return;

            int count = rng.NextDouble() < secondFairyChance ? 2 : 1;
            Vector3 toCenter = new Vector3(total.center.x - chestPos.x, 0f, total.center.z - chestPos.z);
            toCenter = toCenter.sqrMagnitude > 0.01f ? toCenter.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, toCenter);

            for (int i = 0; i < count; i++)
            {
                float lateral = count == 1 ? 0f : (i == 0 ? -0.7f : 0.7f);
                Vector3 p = chestPos + toCenter * 1.3f + side * lateral + Vector3.up * (1.0f + 0.25f * i);
                bool health = rng.NextDouble() < fairyHealthChance;
                if (count == 2 && i == 1)
                    health = !health; // 2 匹なら赤と青を 1 匹ずつ
                DrainFairy.Kind kind = health ? DrainFairy.Kind.Health : DrainFairy.Kind.Mana;
                DrainFairy f = DrainFairy.Spawn(p, _root, this, (float)rng.NextDouble() * 10f, kind, i == 0);
                f.MakeFree(health ? fairyHealFraction : fairyManaFraction);
            }
        }

        GameObject Spawn(GameObject prefab, Transform parent, string label)
        {
            GameObject go;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent);
            else
#endif
                go = Instantiate(prefab, parent);

            go.name = label;
            if (!go.activeSelf) go.SetActive(true);
            return go;
        }

        /// <summary>
        /// レンダラ境界の底を床に合わせる。
        ///
        /// 「見えているもの」だけを数えること。宝箱プレハブのルートには
        /// 昔の当たり判定用 1m キューブの MeshRenderer が無効のまま残っていて、
        /// それを含めると底が 0.5m 下に伸び、宝箱が床から 0.5m 浮いた（実際に浮いた）。
        /// パーティクル（ビーコンの粒）も同じ理由で外す。
        /// </summary>
        static void SnapBottomTo(GameObject go, float floorY)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = new Bounds();
            bool first = true;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (r is ParticleSystemRenderer) continue;
                if (!r.enabled) continue;
                if (!r.gameObject.activeInHierarchy) continue;

                if (first) { b = r.bounds; first = false; }
                else b.Encapsulate(r.bounds);
            }
            if (first) return;

            go.transform.position += new Vector3(0f, floorY - b.min.y, 0f);
        }

        static void SetShadows(GameObject go, bool cast)
        {
            var renderers = go.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                renderers[i].shadowCastingMode = cast
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        // ==================================================================
        //  占有
        // ==================================================================
        void SeedOccupied()
        {
            foreach (Transform child in transform)
            {
                if (child == null) continue;
                if (child.name == ChestRootName) continue;

                // 壺は DungeonPotPlacer が先に置いている。1 個ずつ拾う
                if (child.name == DungeonPotPlacer.PotRootName)
                {
                    foreach (Transform pot in child)
                        if (pot != null) MarkOccupied(pot.position, 0.7f);
                    continue;
                }

                if (child.name == DungeonRoomDresser.SolidRootName ||
                    child.name == DungeonRoomDresser.DecoRootName)
                {
                    foreach (Transform prop in child)
                        if (prop != null) MarkOccupiedIfOnFloor(prop);
                    continue;
                }

                if (child.name.StartsWith("Wall", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.name.StartsWith("Floor", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.GetComponent<DungeonSocket>() != null) continue;

                MarkOccupiedIfOnFloor(child);
            }

            // 手で置かれた宝箱があれば、その上に重ねない
            var existing = GetComponentsInChildren<WorldTreasureChest>(true);
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == null) continue;
                if (_root != null && existing[i].transform.IsChildOf(_root)) continue;
                MarkOccupied(existing[i].transform.position, footprintRadius);
                _chestPositions.Add(existing[i].transform.position);
            }
        }

        void MarkOccupiedIfOnFloor(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            if (TryGetFloorTop(b.center.x, b.center.z, out float floorY) && b.min.y > floorY + 1f)
                return;

            float radius = Mathf.Max(b.extents.x, b.extents.z);

            if (radius > MaxOccupantRadius)
            {
                if (t.childCount > 0)
                    foreach (Transform child in t)
                        if (child != null) MarkOccupiedIfOnFloor(child);
                return;
            }

            MarkOccupied(b.center, Mathf.Max(0.35f, radius));
        }

        void MarkOccupied(Vector3 pos, float radius) =>
            _occupied.Add(new Vector4(pos.x, pos.y, pos.z, radius));

        bool IsFree(Vector3 pos, float radius)
        {
            for (int i = 0; i < _occupied.Count; i++)
            {
                Vector4 o = _occupied[i];
                float dx = o.x - pos.x, dz = o.z - pos.z;
                float min = o.w + radius;
                if (dx * dx + dz * dz < min * min) return false;
            }
            return true;
        }

        bool IsNearSocket(Vector3 pos, float radius)
        {
            if (radius <= 0f) return false;
            float rSqr = radius * radius;

            var sockets = GetComponentsInChildren<DungeonSocket>(true);
            for (int i = 0; i < sockets.Length; i++)
            {
                if (sockets[i] == null) continue;
                Vector3 d = sockets[i].DoorPosition - pos;
                d.y = 0f;
                if (d.sqrMagnitude < rSqr) return true;
            }
            return false;
        }

        static void DestroyAny(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        // ==================================================================
        void OnDrawGizmosSelected()
        {
            if (!drawGizmos) return;

            var module = GetComponent<DungeonModule>();
            if (module == null) return;

            var floors = new List<Bounds>(8);
            if (module.CollectFloorFootprints(floors) == 0) return;

            Bounds total = floors[0];
            for (int i = 1; i < floors.Count; i++) total.Encapsulate(floors[i]);

            Gizmos.color = new Color(1f, 0.82f, 0.25f, 0.85f);
            for (int i = 0; i < floors.Count; i++)
            {
                Bounds b = floors[i];
                float ix = Mathf.Min(wallInset, b.size.x * 0.45f);
                float iz = Mathf.Min(wallInset, b.size.z * 0.45f);
                var c = new Vector3(b.center.x, b.max.y + 0.06f, b.center.z);
                var s = new Vector3(Mathf.Max(0.1f, b.size.x - ix * 2f), 0f,
                                    Mathf.Max(0.1f, b.size.z - iz * 2f));
                Gizmos.DrawWireCube(c, s);
            }

            if (centerClearRadius > 0f)
            {
                Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.7f);
                Gizmos.DrawWireSphere(new Vector3(total.center.x, total.max.y + 0.06f, total.center.z),
                                      centerClearRadius);
            }
        }
    }
}
