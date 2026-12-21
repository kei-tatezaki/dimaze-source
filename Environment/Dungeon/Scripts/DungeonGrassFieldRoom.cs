using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 六角形の草原部屋。中央の通路を残して床を草で埋め、低確率で草の代わりに宝箱を置く。
    ///
    /// NavMesh について:
    /// DungeonRunController.BakeNavMeshForLayer() は useGeometry = RenderMeshes で焼くため、
    /// 草の Renderer をそのまま置くと葉が壁として拾われて床の NavMesh が穴だらけになる。
    /// 生成した草は必ず NavMeshModifier(ignoreFromBuild) を付けたルートの下にぶら下げること。
    /// WorldTreasureChest / WorldDimensionalRift と同じ除外パターン。
    /// </summary>
    [DisallowMultipleComponent]
    public class DungeonGrassFieldRoom : MonoBehaviour
    {
        /// <summary>正六角形の辺の外向き法線の角度(度)。30/90/150 で南北が平らな辺になる。</summary>
        static readonly float[] EdgeNormalAngles = { 30f, 90f, 150f };

        [Header("部屋形状")]
        [Tooltip("正六角形の内接円半径 = 対辺距離の半分。壁もこの距離に立っている前提。")]
        [Min(1f)] public float hexApothem = 16f;

        [Tooltip("六角形全体の回転(度)。ビルダーが作った部屋と必ず揃えること。")]
        public float hexRotationDegrees;

        [Tooltip("壁際に草を生やさない余白。")]
        [Min(0f)] public float wallMargin = 1.0f;

        [Header("中央通路")]
        [Tooltip("南北に通る通路の半幅。ここには草を置かない。")]
        [Min(0f)] public float corridorHalfWidth = 3f;

        [Tooltip("通路の縁の揺らぎ幅。0 で直線的な縁になる。")]
        [Min(0f)] public float corridorEdgeNoise = 1.2f;

        [Header("草")]
        [Tooltip("ランダムに選ばれる草タイルのプレハブ。")]
        public List<GameObject> grassPrefabs = new List<GameObject>();

        [Tooltip("草を置く格子の間隔(m)。小さいほど密で重い。")]
        [Min(0.25f)] public float spacing = 1f;

        [Tooltip("格子からのずらし量。spacing に対する割合。")]
        [Range(0f, 0.5f)] public float positionJitter = 0.35f;

        [Tooltip("1 枚ごとのスケールの振れ幅。")]
        public Vector2 scaleRange = new Vector2(0.85f, 1.15f);

        [Tooltip("OFF にすると草が影を落とさなくなる。負荷対策。")]
        public bool grassCastsShadows = true;

        [Header("宝箱")]
        public GameObject chestPrefab;

        [Tooltip("この部屋に宝箱が 1 個出る確率。0.2 なら 5 部屋に 1 部屋。\n" +
                 "草 1 枚ごとの確率だと草の枚数で結果が変わって読めないので、部屋単位で抽選する。")]
        [Range(0f, 1f)] public float chestRoomChance = 0.2f;

        [Tooltip("草の中の宝箱を「実際より深い層」として扱う下駄。\n" +
                 "背丈を超える草をかき分けて見つけたぶん、少し当たりを出やすくする。")]
        [Min(0)] public int grassChestRarityBonus = 2;

        [Tooltip("1 部屋に置く宝箱の上限。2 個以上にすると chestRoomChance で 1 個ずつ追加抽選する。")]
        [Min(0)] public int maxChests = 1;

        [Tooltip("宝箱同士をこの距離より近づけない。")]
        [Min(0f)] public float minChestSeparation = 9f;

        [Tooltip("宝箱の周りをこの半径だけ草から空ける。近づけば見つかるようにするため。")]
        [Min(0f)] public float chestClearRadius = 1.4f;

        [Header("潜みと物音")]
        [Tooltip("草の中にいる敵の視界距離の上限(m)。目の前しか見えない状態にする。")]
        [Min(0.2f)] public float enemyViewDistanceInGrass = 2.5f;

        [Tooltip("草の高さ判定。床からこの高さまでを『草の中』とみなす。")]
        [Min(0.1f)] public float grassHeightMeters = 2.2f;

        [Tooltip("草をかき分ける音。1つでもピッチをずらして鳴らす。")]
        public AudioClip[] rustleClips;

        [Tooltip("草の中をこの距離だけ動くごとに1回鳴る。")]
        [Min(0.2f)] public float rustleStepMeters = 1.5f;
        [Range(0f, 1f)] public float rustleVolume = 0.55f;

        [Tooltip("草擦れ音のローパス。低いほどこもる。22000 で無効（素の音）。\n"
                 + "葉の擦れは高域が耳につきやすく、素のままだと歩くたび前に出てくる。")]
        [Range(500f, 22000f)] public float rustleLowPassHz = 4200f;

        [Tooltip("ローパスの共振。1 で素直。上げると切ったところが鳴きはじめる。")]
        [Range(1f, 5f)] public float rustleLowPassQ = 1f;

        [Tooltip("プレイヤーが歩いて草をかき分けたときに敵へ届く音の半径(m)。")]
        [Min(0f)] public float playerNoiseRadiusWalk = 5f;

        [Tooltip("プレイヤーがダッシュで草をかき分けたときに敵へ届く音の半径(m)。")]
        [Min(0f)] public float playerNoiseRadiusSprint = 16f;

        [Tooltip("この速度以上をダッシュ扱いにして、音の半径を最大まで上げる。")]
        [Min(0.1f)] public float sprintSpeedThreshold = 5.5f;

        [Tooltip("ON: 敵のかき分け音も他の敵に聞こえる。連鎖して騒がしくなるので通常は OFF。")]
        public bool enemyRustleAlertsOtherEnemies;

        [Header("乱数")]
        [Tooltip("ON: 実行のたびに配置が変わる。OFF: seed で固定。")]
        public bool randomizeSeedAtRuntime = true;
        public int seed = 12345;

        [Header("デバッグ")]
        public bool drawGizmos = true;

        [Tooltip("生成した草と宝箱の数を Console に出す。出ない・多すぎるの切り分け用。")]
        public bool logGeneration = true;

        [Tooltip("ON にすると確率を無視して必ず宝箱を 1 個出す。動作確認用。")]
        public bool forceChestForTesting;

        GameObject _grassRoot;
        readonly List<Vector3> _chestPositions = new List<Vector3>();

        public int SpawnedGrassCount { get; private set; }
        public int SpawnedChestCount { get; private set; }

        // --- 草地レジストリ ---------------------------------------------------
        // 敵やプレイヤーが「今、草の中か」を毎フレーム安く問い合わせるため。
        static readonly List<DungeonGrassFieldRoom> ActiveFields = new List<DungeonGrassFieldRoom>();
        public static IReadOnlyList<DungeonGrassFieldRoom> Active => ActiveFields;

        void OnEnable()
        {
            if (!ActiveFields.Contains(this)) ActiveFields.Add(this);
        }

        void OnDisable() => ActiveFields.Remove(this);

        /// <summary>このワールド座標が、草が生えている範囲（六角形の内側かつ通路の外）にあるか。</summary>
        public bool ContainsWorldPosition(Vector3 world)
        {
            Vector3 l = transform.InverseTransformPoint(world);

            // 上下の階層や、壁の上に乗っている相手を拾わないよう高さで足切りする
            if (l.y < -1f || l.y > grassHeightMeters)
                return false;

            if (!IsInsideHex(l.x, l.z, Mathf.Max(0f, hexApothem - wallMargin)))
                return false;

            return !IsOnCorridor(l.x, l.z);
        }

        /// <summary>いずれかの草地の中か。中なら、その草地を返す（設定値の参照元になる）。</summary>
        public static bool TryGetFieldAt(Vector3 world, out DungeonGrassFieldRoom field)
        {
            for (int i = 0; i < ActiveFields.Count; i++)
            {
                DungeonGrassFieldRoom f = ActiveFields[i];
                if (f != null && f.isActiveAndEnabled && f.ContainsWorldPosition(world))
                {
                    field = f;
                    return true;
                }
            }

            field = null;
            return false;
        }

        /// <summary>
        /// Awake ではなく Start で生成する。ModularDungeonGenerator は候補を Instantiate してから
        /// 重なり判定で棄却し DestroyAny() するため、Awake で作ると捨てられる部屋の分まで生成してしまう。
        /// </summary>
        void Start() => Generate();

        public void Generate()
        {
            Clear();

            if (grassPrefabs == null || grassPrefabs.Count == 0)
            {
                Debug.LogWarning($"[{nameof(DungeonGrassFieldRoom)}] grassPrefabs が空なので生成しない: {name}", this);
                return;
            }

            _grassRoot = new GameObject("GrassField");
            _grassRoot.transform.SetParent(transform, false);

            // これが無いと草の葉が NavMesh のジオメトリとして拾われて床が塞がる
            var modifier = _grassRoot.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            modifier.applyToChildren = true;

            var rng = new System.Random(randomizeSeedAtRuntime ? Random.Range(int.MinValue, int.MaxValue) : seed);

            var slots = CollectSlots(rng);
            PickChestSlots(slots, rng);
            PlaceGrass(slots, rng);

            if (logGeneration)
                Debug.Log($"[GrassFieldRoom] {name}: 草{SpawnedGrassCount}枚 / 宝箱{SpawnedChestCount}個 " +
                          $"(候補{slots.Count}箇所, 宝箱確率{chestRoomChance:P0}, 上限{maxChests})", this);
        }

        public void Clear()
        {
            _chestPositions.Clear();
            SpawnedGrassCount = 0;
            SpawnedChestCount = 0;

            if (_grassRoot != null)
            {
                DestroyAny(_grassRoot);
                _grassRoot = null;
            }

            // 再生成時に取り残しが出ないよう名前でも掃除する
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (child != null && child.name == "GrassField")
                    DestroyAny(child.gameObject);
            }
        }

        List<Vector3> CollectSlots(System.Random rng)
        {
            var slots = new List<Vector3>(1024);

            float inset = Mathf.Max(0f, hexApothem - wallMargin);
            float reach = inset / Mathf.Cos(30f * Mathf.Deg2Rad); // 外接円半径
            int steps = Mathf.CeilToInt(reach / spacing);
            float jitter = spacing * positionJitter;

            for (int ix = -steps; ix <= steps; ix++)
            {
                for (int iz = -steps; iz <= steps; iz++)
                {
                    float x = ix * spacing + (float)(rng.NextDouble() * 2.0 - 1.0) * jitter;
                    float z = iz * spacing + (float)(rng.NextDouble() * 2.0 - 1.0) * jitter;

                    if (!IsInsideHex(x, z, inset))
                        continue;
                    if (IsOnCorridor(x, z))
                        continue;

                    slots.Add(new Vector3(x, 0f, z));
                }
            }

            return slots;
        }

        void PickChestSlots(List<Vector3> slots, System.Random rng)
        {
            if (chestPrefab == null || maxChests <= 0 || chestRoomChance <= 0f || slots.Count == 0)
                return;

            float sepSqr = minChestSeparation * minChestSeparation;

            for (int made = 0; made < maxChests; made++)
            {
                // 1 個ごとに部屋単位で抽選する。外れたらそこで打ち切り。
                bool forced = forceChestForTesting && made == 0;
                if (!forced && rng.NextDouble() > chestRoomChance)
                    return;

                int slotIndex = -1;
                for (int attempt = 0; attempt < 24 && slotIndex < 0; attempt++)
                {
                    int candidate = rng.Next(slots.Count);
                    Vector3 cp = slots[candidate];

                    bool tooClose = false;
                    for (int c = 0; c < _chestPositions.Count; c++)
                    {
                        if ((_chestPositions[c] - cp).sqrMagnitude < sepSqr) { tooClose = true; break; }
                    }
                    if (!tooClose) slotIndex = candidate;
                }
                if (slotIndex < 0)
                    return;

                Vector3 p = slots[slotIndex];
                _chestPositions.Add(p);
                slots.RemoveAt(slotIndex);

                var chest = Instantiate(chestPrefab, transform);
                chest.transform.localPosition = p;
                chest.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                chest.name = $"GrassChest_{SpawnedChestCount:00}";

                // 元プレハブが非アクティブ状態で保存されていても必ず出るようにする。
                // 実際これで宝箱が一切見えない不具合を踏んだ。
                if (!chest.activeSelf)
                    chest.SetActive(true);

                // レア度を引く。これを呼ばないと常に鉄（Common）になる。
                // 草に埋もれた宝箱は「わざわざ探した」ぶん、少しだけ当たりを出やすくしてある。
                var treasure = chest.GetComponentInChildren<WorldTreasureChest>(true);
                if (treasure != null)
                {
                    int depth = WeaponRarityRules.ResolveCurrentDepth(transform);
                    treasure.ConfigureRarity(ChestRarityRules.Roll(rng, depth, grassChestRarityBonus));
                }

                SpawnedChestCount++;
            }
        }

        void PlaceGrass(List<Vector3> slots, System.Random rng)
        {
            float clearSqr = chestClearRadius * chestClearRadius;
            Transform parent = _grassRoot.transform;

            for (int i = 0; i < slots.Count; i++)
            {
                Vector3 p = slots[i];

                bool nearChest = false;
                for (int c = 0; c < _chestPositions.Count; c++)
                {
                    if ((_chestPositions[c] - p).sqrMagnitude < clearSqr) { nearChest = true; break; }
                }
                if (nearChest)
                    continue;

                GameObject prefab = grassPrefabs[rng.Next(grassPrefabs.Count)];
                if (prefab == null)
                    continue;

                var go = Instantiate(prefab, parent);
                go.transform.localPosition = p;
                go.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

                float s = Mathf.Lerp(scaleRange.x, scaleRange.y, (float)rng.NextDouble());
                go.transform.localScale = new Vector3(s, s, s);

                if (!grassCastsShadows)
                {
                    var renderers = go.GetComponentsInChildren<MeshRenderer>();
                    for (int r = 0; r < renderers.Length; r++)
                        renderers[r].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                SpawnedGrassCount++;
            }
        }

        /// <summary>正六角形の内側判定。3 本の辺法線に対する投影が apothem 以内なら内側。</summary>
        public bool IsInsideHex(float x, float z, float apothem)
        {
            for (int k = 0; k < EdgeNormalAngles.Length; k++)
            {
                float rad = (EdgeNormalAngles[k] + hexRotationDegrees) * Mathf.Deg2Rad;
                float d = x * Mathf.Cos(rad) + z * Mathf.Sin(rad);
                if (Mathf.Abs(d) > apothem)
                    return false;
            }
            return true;
        }

        /// <summary>中央通路(南北)の内側か。縁は Perlin ノイズで揺らす。</summary>
        public bool IsOnCorridor(float x, float z)
        {
            if (corridorHalfWidth <= 0f)
                return false;

            float w = corridorHalfWidth;
            if (corridorEdgeNoise > 0f)
                w += (Mathf.PerlinNoise(z * 0.06f + 13.7f, 0.5f) - 0.5f) * 2f * corridorEdgeNoise;

            return Mathf.Abs(x) <= w;
        }

        static void DestroyAny(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        void OnDrawGizmosSelected()
        {
            if (!drawGizmos) return;

            Gizmos.matrix = transform.localToWorldMatrix;

            // 六角形の外周
            Gizmos.color = new Color(0.4f, 1f, 0.5f, 0.9f);
            DrawHex(hexApothem);
            Gizmos.color = new Color(0.4f, 1f, 0.5f, 0.35f);
            DrawHex(Mathf.Max(0f, hexApothem - wallMargin));

            // 通路
            Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.9f);
            float reach = hexApothem / Mathf.Cos(30f * Mathf.Deg2Rad);
            Vector3 prevL = Vector3.zero, prevR = Vector3.zero;
            bool first = true;
            for (float z = -reach; z <= reach; z += 1f)
            {
                float w = corridorHalfWidth;
                if (corridorEdgeNoise > 0f)
                    w += (Mathf.PerlinNoise(z * 0.06f + 13.7f, 0.5f) - 0.5f) * 2f * corridorEdgeNoise;

                var l = new Vector3(-w, 0.05f, z);
                var r = new Vector3(w, 0.05f, z);
                if (!first) { Gizmos.DrawLine(prevL, l); Gizmos.DrawLine(prevR, r); }
                prevL = l; prevR = r; first = false;
            }
        }

        void DrawHex(float apothem)
        {
            float radius = apothem / Mathf.Cos(30f * Mathf.Deg2Rad);
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= 6; i++)
            {
                float rad = (60f * i + hexRotationDegrees) * Mathf.Deg2Rad;
                var p = new Vector3(Mathf.Cos(rad) * radius, 0.05f, Mathf.Sin(rad) * radius);
                if (i > 0) Gizmos.DrawLine(prev, p);
                prev = p;
            }
        }
    }
}
