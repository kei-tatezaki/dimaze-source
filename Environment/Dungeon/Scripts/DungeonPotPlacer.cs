using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋・廊下モジュールに壺(PotCrusherCore の破壊可能オブジェクト)を散らすコンポーネント。
    ///
    /// <see cref="DungeonRoomDresser"/> が「部屋の見た目」を作るのに対し、こちらは
    /// 「どこを歩いても壺がある」というプレイ体験のための専用配置役。
    /// 装飾テーマの抽選に左右されず、全モジュールに一定数を必ず湧かせる。
    ///
    /// ■ 配置の考え方
    /// DungeonModule.CollectFloorFootprints() で床の実体(箱の集合)を取り、そこから点を撒く。
    /// 壁の形を解析しないので、部屋でも細い廊下でも同じコードで通る。
    ///   ・hugWallChance の確率で床の箱の縁(= 壁際)に寄せる
    ///   ・開口(Socket)の前と部屋の中央は空ける(通行と戦闘スペースを潰さない)
    ///   ・Dresser が置いた柱・小物と重ならない
    ///
    /// ■ 生成タイミング
    /// Start。ただし DungeonRoomDresser より後に走る必要がある(置かれた小物を避けるため)ので
    /// DefaultExecutionOrder で後ろにずらしている。
    ///
    /// ■ NavMesh
    /// 壺は壊れて消える。NavMesh に焼くと壊した後も障害物の穴が残って敵が回り込むので、
    /// 既定では NavMeshModifier(ignoreFromBuild) 配下に置いて焼かせない。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonModule))]
    [DefaultExecutionOrder(120)]
    public class DungeonPotPlacer : MonoBehaviour
    {
        public const string PotRootName = "Pots";

        /// <summary>これより大きい塊は「置物」ではなく部屋の構造とみなす。</summary>
        const float MaxOccupantRadius = 3f;

        [Header("プレハブ")]
        [Tooltip("湧かせる壺。複数入れるとランダムに選ばれる。未設定なら何もしない。")]
        public List<GameObject> potPrefabs = new List<GameObject>();

        [Tooltip("レア壺(耐久が高くコインが多い)のプレハブ。未設定なら potPrefabs から選んで " +
                 "PotBreakable.rewardIsRare だけ立てる。")]
        public GameObject rarePotPrefab;

        [Tooltip("1 個ごとにレア壺になる確率。")]
        [Range(0f, 1f)] public float rareChance = 0.08f;

        // ------------------------------------------------------------------
        [Header("数")]
        [Tooltip("このモジュールに置く壺の下限。")]
        [Min(0)] public int minPots = 2;

        [Tooltip("このモジュールに置く壺の上限。")]
        [Min(0)] public int maxPots = 5;

        [Tooltip("床 100m^2 あたりの上限。広い部屋だけ多く、狭い部屋で詰まらせないための天井。\n" +
                 "0 なら面積を見ない。")]
        [Min(0f)] public float potsPer100SqM = 3.5f;

        // ------------------------------------------------------------------
        [Header("置き場所")]
        [Tooltip("1 個ごとに、壁際に寄せる確率。残りは床のどこでも。")]
        [Range(0f, 1f)] public float hugWallChance = 0.7f;

        [Tooltip("壁際に寄せるときの、床の縁からの距離(m)。壺の半径ぶんは最低でも要る。")]
        [Min(0.1f)] public float wallInset = 0.7f;

        [Tooltip("壺 1 個の占有半径(m)。他の壺・柱・小物と重ならない距離。")]
        [Min(0.1f)] public float footprintRadius = 0.55f;

        [Tooltip("開口(Socket)の前をこの半径だけ空ける。通行を塞がないため。")]
        [Min(0f)] public float doorClearRadius = 2.2f;

        [Tooltip("部屋の中央をこの半径だけ空ける。戦闘スペースを潰さないため。廊下では 0 で良い。")]
        [Min(0f)] public float centerClearRadius = 3f;

        [Tooltip("床の箱がこの幅(m)を下回るなら、その箱には置かない。細すぎる通路のはみ出し防止。")]
        [Min(0f)] public float minFloorSpan = 1.6f;

        [Tooltip("1 個あたりの試行回数の上限。置けない部屋で無限に粘らないため。")]
        [Min(1)] public int attemptsPerPot = 24;

        // ------------------------------------------------------------------
        [Header("実地確認 (コライダー)")]
        [Tooltip("ON: 候補地点の真下に本当に床があるかレイで確かめる。\n" +
                 "床の当たり判定は箱で近似しているので、六角形の部屋などでは箱の角が部屋の外に出る。\n" +
                 "それを弾くための保険。")]
        public bool verifyFloorByRaycast = true;

        [Tooltip("ON: 壺が入る空間に壁や柱が無いかを球で確かめる。")]
        public bool verifyClearanceByOverlap = true;

        [Tooltip("床・壁の判定に使うレイヤー。既定は Ignore Raycast 以外の全部。")]
        public LayerMask solidMask = ~0;

        [Tooltip("床の高さがこの差(m)を超えてずれていたら、そこは別の段差とみなして弾く。")]
        [Min(0.05f)] public float floorHeightTolerance = 0.35f;

        // ------------------------------------------------------------------
        [Header("見た目")]
        [Tooltip("スケールの振れ幅。同じ壺が並んでも単調にならないように。")]
        public Vector2 scaleRange = new Vector2(0.9f, 1.15f);

        [Tooltip("Y 回転をランダムにする。")]
        public bool randomYaw = true;

        [Tooltip("レンダラ境界の底を床に合わせる。原点が中心のアセット対策。")]
        public bool snapToGroundByBounds = true;

        [Tooltip("壺に影を落とさせる。数が多いので既定は OFF。")]
        public bool castShadows;

        // ------------------------------------------------------------------
        [Header("NavMesh")]
        [Tooltip("ON: NavMesh に焼いて障害物にする。\n" +
                 "OFF(既定): 焼かない。壊した後に穴が残らない。")]
        public bool bakeIntoNavMesh;

        // ------------------------------------------------------------------
        [Header("乱数")]
        [Tooltip("ON: 部屋のワールド座標からシードを作る。同じ間取りなら毎回同じ配置になる。")]
        public bool seedFromWorldPosition = true;

        public int seed = 5150;

        // ------------------------------------------------------------------
        [Header("実行")]
        [Tooltip("OFF にすると自動では走らない。エディタでプレビューだけしたいとき用。")]
        public bool placeOnStart = true;

        [Tooltip("生成数を Console に出す。出ない・多すぎるの切り分け用。")]
        public bool logGeneration;

        public bool drawGizmos = true;

        // ------------------------------------------------------------------
        public int SpawnedPotCount { get; private set; }

        Transform _root;
        readonly List<Vector4> _occupied = new List<Vector4>(64);   // (x, y, z, radius)
        readonly List<Bounds> _floors = new List<Bounds>(16);

        // ==================================================================
        //  ライフサイクル
        // ==================================================================
        void Start()
        {
            if (placeOnStart) Place();
        }

        [ContextMenu("Place Pots")]
        public void Place()
        {
            Clear();

            if (!HasAnyPrefab())
            {
                if (logGeneration)
                    Debug.LogWarning($"[{nameof(DungeonPotPlacer)}] 壺プレハブが未設定: {name}", this);
                return;
            }

            _floors.Clear();
            var module = GetComponent<DungeonModule>();
            if (module == null || module.CollectFloorFootprints(_floors) == 0)
            {
                if (logGeneration)
                    Debug.LogWarning($"[{nameof(DungeonPotPlacer)}] 床が見つからない: {name}", this);
                return;
            }

            // 細すぎる床は落とす。壺が壁にめり込む
            for (int i = _floors.Count - 1; i >= 0; i--)
            {
                Bounds b = _floors[i];
                if (b.size.x < minFloorSpan || b.size.z < minFloorSpan) _floors.RemoveAt(i);
            }
            if (_floors.Count == 0) return;

            Bounds total = _floors[0];
            for (int i = 1; i < _floors.Count; i++) total.Encapsulate(_floors[i]);

            var rng = new System.Random(ResolveSeed());
            EnsureRoot();
            SeedOccupied();

            // 生成直後はコライダーの位置がまだ物理側に届いていない。
            // レイと球判定を使うので、ここで一度そろえておく
            if (verifyFloorByRaycast || verifyClearanceByOverlap)
                Physics.SyncTransforms();

            int target = ResolveTargetCount(rng);
            if (target <= 0) return;

            for (int i = 0; i < target; i++)
            {
                if (!TryFindSpot(rng, total, out Vector3 pos)) continue;
                SpawnPot(pos, rng);
            }

            // 生成の後で出入口が塞がれてトンネルの床が消えることがある（2026-11-10 見回りで、床の無い所に浮いた壺を見つけた）。
            // 層ができ上がるまで待ってから、下に床の無い壺を片付ける
            if (Application.isPlaying && isActiveAndEnabled)
            {
                if (_verifyRoutine != null) StopCoroutine(_verifyRoutine);
                _verifyRoutine = StartCoroutine(RemoveFloatingPotsLater());
            }

            if (logGeneration)
                Debug.Log($"[PotPlacer] {name}: 壺{SpawnedPotCount}/{target} " +
                          $"(床{_floors.Count}枚 / {total.size.x:F1}x{total.size.z:F1}m)", this);
        }

        Coroutine _verifyRoutine;

        System.Collections.IEnumerator RemoveFloatingPotsLater()
        {
            yield return null;
            yield return new WaitForSeconds(1.5f);
            _verifyRoutine = null;
            if (_root == null) yield break;
            Physics.SyncTransforms();
            int removed = 0;
            for (int i = _root.childCount - 1; i >= 0; i--)
            {
                Transform pot = _root.GetChild(i);
                if (pot == null) continue;
                Vector3 from = pot.position + Vector3.up * 0.6f;
                bool floor = false;
                foreach (var h in Physics.RaycastAll(from, Vector3.down, 1.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider.transform.IsChildOf(pot)) continue;
                    floor = true; break;
                }
                if (floor) continue;
                Destroy(pot.gameObject);
                removed++;
            }
            if (removed > 0)
                Debug.Log($"[PotPlacer] {name}: 床の無い所の壺を {removed} 個片付けた", this);
        }

        [ContextMenu("Clear Pots")]
        public void Clear()
        {
            SpawnedPotCount = 0;
            _occupied.Clear();
            _root = null;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c != null && c.name == PotRootName) DestroyAny(c.gameObject);
            }
        }

        bool HasAnyPrefab()
        {
            if (rarePotPrefab != null) return true;
            if (potPrefabs == null) return false;
            for (int i = 0; i < potPrefabs.Count; i++)
                if (potPrefabs[i] != null) return true;
            return false;
        }

        int ResolveSeed()
        {
            if (!seedFromWorldPosition) return seed;

            // Dresser と同じ丸め方。ただし別のソルトを混ぜて配置が重ならないようにする
            Vector3 p = transform.position;
            int hx = Mathf.RoundToInt(p.x * 2f);
            int hy = Mathf.RoundToInt(p.y * 2f);
            int hz = Mathf.RoundToInt(p.z * 2f);
            unchecked
            {
                int h = seed ^ 0x2B1F;
                h = h * 397 ^ hx;
                h = h * 397 ^ hy;
                h = h * 397 ^ hz;
                return h;
            }
        }

        void EnsureRoot()
        {
            _root = new GameObject(PotRootName).transform;
            _root.SetParent(transform, false);

            if (!bakeIntoNavMesh)
            {
                // 壊れて消えるものを焼くと、破壊後も NavMesh に穴が残る
                var modifier = _root.gameObject.AddComponent<NavMeshModifier>();
                modifier.ignoreFromBuild = true;
                modifier.applyToChildren = true;
            }
        }

        int ResolveTargetCount(System.Random rng)
        {
            int lo = Mathf.Min(minPots, maxPots);
            int hi = Mathf.Max(minPots, maxPots);
            int count = lo + rng.Next(hi - lo + 1);

            if (potsPer100SqM > 0f)
            {
                float area = 0f;
                for (int i = 0; i < _floors.Count; i++) area += _floors[i].size.x * _floors[i].size.z;
                int cap = Mathf.CeilToInt(area / 100f * potsPer100SqM);
                count = Mathf.Min(count, Mathf.Max(lo, cap));
            }

            // 層の修飾（ディムグリフ「壺」）
            if (!Mathf.Approximately(LayerRunState.PotCountMultiplier, 1f))
                count = Mathf.RoundToInt(count * LayerRunState.PotCountMultiplier);

            return count;
        }

        // ==================================================================
        //  置き場所さがし
        // ==================================================================
        bool TryFindSpot(System.Random rng, Bounds total, out Vector3 pos)
        {
            pos = default;

            for (int attempt = 0; attempt < attemptsPerPot; attempt++)
            {
                Bounds floor = PickFloorByArea(rng);
                bool hug = rng.NextDouble() < hugWallChance;

                float x = 0f, z = 0f;
                if (hug)
                {
                    if (!TryPickEdgePoint(rng, floor, out x, out z)) continue;
                }
                else
                {
                    float inset = Mathf.Min(wallInset, Mathf.Min(floor.size.x, floor.size.z) * 0.45f);
                    x = Mathf.Lerp(floor.min.x + inset, floor.max.x - inset, (float)rng.NextDouble());
                    z = Mathf.Lerp(floor.min.z + inset, floor.max.z - inset, (float)rng.NextDouble());
                }

                if (!TryGetFloorTop(x, z, out float y)) continue;

                var candidate = new Vector3(x, y, z);

                float dx = x - total.center.x, dz = z - total.center.z;
                if (dx * dx + dz * dz < centerClearRadius * centerClearRadius) continue;
                if (IsNearSocket(candidate, doorClearRadius)) continue;
                if (!IsFree(candidate, footprintRadius)) continue;
                if (!VerifyOnSite(ref candidate)) continue;

                pos = candidate;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 床の箱は実際の床の外接箱でしかない。六角形の部屋なら箱の角は部屋の外なので、
        /// 最後にコライダーで「本当にそこに床があって、壺が入る隙間がある」ことを確かめる。
        /// </summary>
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

                // 実測の床に合わせる。わずかな段差やタイルの厚みを拾う
                pos.y = hit.point.y;
            }

            if (verifyClearanceByOverlap)
            {
                // 壺の胴のあたり。床そのものは掴まないように少し浮かせる
                var center = new Vector3(pos.x, pos.y + footprintRadius + 0.1f, pos.z);
                if (Physics.CheckSphere(center, footprintRadius * 0.85f,
                                        solidMask, QueryTriggerInteraction.Ignore))
                    return false;
            }

            return true;
        }

        /// <summary>床の箱を面積で重み付けして選ぶ。広い床にちゃんと散るようにするため。</summary>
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

        /// <summary>床の箱の 4 辺のどれかに寄せた点。= 壁際。</summary>
        bool TryPickEdgePoint(System.Random rng, Bounds floor, out float x, out float z)
        {
            x = z = 0f;

            float insetX = Mathf.Min(wallInset, floor.size.x * 0.45f);
            float insetZ = Mathf.Min(wallInset, floor.size.z * 0.45f);
            if (insetX <= 0.01f || insetZ <= 0.01f) return false;

            // 角に寄りすぎないように、辺に沿う方向は両端を少し詰める
            float padX = Mathf.Min(insetX * 1.5f, floor.size.x * 0.4f);
            float padZ = Mathf.Min(insetZ * 1.5f, floor.size.z * 0.4f);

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
        void SpawnPot(Vector3 pos, System.Random rng)
        {
            bool rare = rng.NextDouble() < rareChance;

            GameObject prefab = rare && rarePotPrefab != null
                ? rarePotPrefab
                : PickRandom(potPrefabs, rng);

            if (prefab == null) prefab = rarePotPrefab;
            if (prefab == null) return;

            GameObject go = Spawn(prefab, _root, (rare ? "Pot_Rare_" : "Pot_") + prefab.name);

            Quaternion rot = randomYaw
                ? Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f)
                : prefab.transform.rotation;
            go.transform.SetPositionAndRotation(pos, rot);

            float s = Mathf.Lerp(scaleRange.x, scaleRange.y, (float)rng.NextDouble());
            if (!Mathf.Approximately(s, 1f))
                go.transform.localScale = go.transform.localScale * s;

            if (snapToGroundByBounds) SnapBottomTo(go, pos.y);
            SetShadows(go, castShadows);

            // レア専用プレハブが無い場合は、通常プレハブのフラグだけ立てて代用する
            if (rare && rarePotPrefab == null)
            {
                var breakable = go.GetComponentInChildren<PotCrusherCore.PotBreakable>(true);
                if (breakable != null) breakable.rewardIsRare = true;
            }

            MarkOccupied(pos, footprintRadius);
            SpawnedPotCount++;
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

        static GameObject PickRandom(List<GameObject> list, System.Random rng)
        {
            if (list == null || list.Count == 0) return null;

            int usable = 0;
            for (int i = 0; i < list.Count; i++) if (list[i] != null) usable++;
            if (usable == 0) return null;

            int target = rng.Next(usable);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == null) continue;
                if (target == 0) return list[i];
                target--;
            }
            return null;
        }

        /// <summary>レンダラ境界の底を床に合わせる。原点が中心にある壺アセット対策。</summary>
        static void SnapBottomTo(GameObject go, float floorY)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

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
        /// <summary>
        /// Dresser が置いた柱・小物と、プレハブに元からある置物を占有済みとして拾う。
        /// 松明のように床から浮いている物は無視する(壁際が全部埋まってしまうため)。
        /// </summary>
        void SeedOccupied()
        {
            foreach (Transform child in transform)
            {
                if (child == null) continue;
                if (child.name == PotRootName) continue;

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

            // プレハブに手で置かれた壺は階層の深いところに居ることがあるので、別途拾う。
            // 自動配置がその上に重なると 2 個が同じ場所で刺さって見える
            var existing = GetComponentsInChildren<PotCrusherCore.PotBreakable>(true);
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == null) continue;
                if (_root != null && existing[i].transform.IsChildOf(_root)) continue;
                MarkOccupied(existing[i].transform.position, footprintRadius);
            }
        }

        void MarkOccupiedIfOnFloor(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            // 床より 1m 以上浮いている = 松明・壁飾り。足元は空いているので占有にしない
            if (TryGetFloorTop(b.center.x, b.center.z, out float floorY) && b.min.y > floorY + 1f)
                return;

            float radius = Mathf.Max(b.extents.x, b.extents.z);

            // 部屋全体を覆うようなまとめ役 (Connectors / 床マーカー群など) を 1 個の障害物として
            // 扱うと部屋が丸ごと埋まる。大きすぎるものは中身に降りて見る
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
        //  デバッグ表示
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

            // 壁際の帯 (壺が寄る場所)
            Gizmos.color = new Color(0.95f, 0.6f, 0.25f, 0.8f);
            for (int i = 0; i < floors.Count; i++)
            {
                Bounds b = floors[i];
                float ix = Mathf.Min(wallInset, b.size.x * 0.45f);
                float iz = Mathf.Min(wallInset, b.size.z * 0.45f);
                var c = new Vector3(b.center.x, b.max.y + 0.05f, b.center.z);
                var s = new Vector3(Mathf.Max(0.1f, b.size.x - ix * 2f), 0f,
                                    Mathf.Max(0.1f, b.size.z - iz * 2f));
                Gizmos.DrawWireCube(c, s);
            }

            // 中央の空け(戦闘スペース)
            if (centerClearRadius > 0f)
            {
                Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.7f);
                Gizmos.DrawWireSphere(new Vector3(total.center.x, total.max.y + 0.05f, total.center.z),
                                      centerClearRadius);
            }

            // 開口の空け
            if (doorClearRadius > 0f)
            {
                Gizmos.color = new Color(1f, 0.35f, 0.35f, 0.7f);
                var sockets = GetComponentsInChildren<DungeonSocket>(true);
                for (int i = 0; i < sockets.Length; i++)
                    if (sockets[i] != null)
                        Gizmos.DrawWireSphere(sockets[i].DoorPosition, doorClearRadius);
            }
        }
    }
}
