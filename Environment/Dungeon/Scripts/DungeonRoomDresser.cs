using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 出来上がった部屋モジュールに、後付けで作り込みを足すコンポーネント。
    /// 部屋プレハブのルートに付けるだけで、そのプレハブの壁を読んで
    ///   ・角と開口の脇に柱  (壁の突き合わせを隠す)
    ///   ・壁面に松明＋ライト (明暗のリズムを作る)
    ///   ・壁際と床に小物     (テーマ抽選で部屋ごとに表情を変える)
    /// を並べる。
    ///
    /// 部屋プレハブを作り直さずに全部屋の質を上げるための仕組み。
    /// <see cref="DungeonGrassFieldRoom"/> と同じ「後付けで中身を生やす」方式。
    ///
    /// ■ 壁の規約
    /// 直下の子で名前が "Wall" で始まるものを壁とみなす。
    /// 壁の +Z が部屋の外向き (DungeonPackModuleBuilder / DungeonHexRoomBuilder 共通の規約)。
    ///
    /// ■ 生成タイミング
    /// Awake ではなく Start。ModularDungeonGenerator は候補を Instantiate してから
    /// 重なり判定で棄却して壊すので、Awake だと捨てられる部屋の分まで作ってしまう。
    /// DungeonRunController は生成 → 1 フレーム待ち → NavMesh Bake の順なので、
    /// Start で置いた障害物はちゃんと Bake に乗る。
    ///
    /// ■ NavMesh
    /// Bake は useGeometry = RenderMeshes。樽や柱は焼かれてほしいが、
    /// 松明・炎・薄い装飾が焼かれると床が塞がる。so 生成物は 2 つのルートに分ける:
    ///   Dressing_Solid … 素通し。NavMesh に焼かれる
    ///   Dressing_Deco  … NavMeshModifier(ignoreFromBuild) 配下。焼かれない
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonModule))]
    public class DungeonRoomDresser : MonoBehaviour
    {
        public const string SolidRootName = "Dressing_Solid";
        public const string DecoRootName = "Dressing_Deco";

        [Header("カタログ")]
        [Tooltip("使うプレハブ一式。未設定なら何も置かない。")]
        public DungeonRoomDressingCatalog catalog;

        // ------------------------------------------------------------------
        [Header("柱 — 角と開口の継ぎ目隠し")]
        [Tooltip("壁が折れ曲がる角に柱を立てる。壁同士の突き合わせが隠れる。")]
        public bool placeCornerPillars = true;

        [Tooltip("開口(Socket)の両脇に柱を立てる。壁の切り口が隠れて枠らしくなる。")]
        public bool placeDoorJambPillars = true;

        [Tooltip("この距離内の柱候補は 1 本にまとめる。角で 2 本重なるのを防ぐ。")]
        [Min(0.1f)] public float pillarMergeDistance = 1.2f;

        [Tooltip("プレハブに元から柱がある場所は飛ばす。HexGrass のように自前で柱を持つ部屋のため。")]
        [Min(0f)] public float existingPillarSkipRadius = 1.5f;

        [Tooltip("柱の高さを壁の高さに合わせて Y スケールする。")]
        public bool matchPillarHeightToWall = true;

        [Tooltip("柱 2 本を差し引いた開口の残り幅がこれを下回るなら、その開口には柱を立てない。\n" +
                 "4m の開口 + Pillar_A(0.82m) なら残り約 2.3m なので 2.0 前後が目安。")]
        [Min(0f)] public float doorwayMinClearWidth = 2f;

        // ------------------------------------------------------------------
        [Header("松明 — 明暗のリズム")]
        public bool placeTorches = true;

        [Tooltip("壁沿いに置く間隔(m)。")]
        [Min(1f)] public float torchSpacing = 7f;

        [Tooltip("床からの取り付け高さ(m)。")]
        public float torchHeight = 2.6f;

        [Tooltip("壁面からの浮かし量(m)。Z ファイティング避け。")]
        public float torchWallOffset = 0.02f;

        [Tooltip("1 部屋に置く松明の上限。")]
        [Min(0)] public int maxTorches = 6;

        [Tooltip("実際にライトを付ける松明の数。残りは見た目だけ。URP の追加ライト負荷を抑えるため。")]
        [Min(0)] public int maxTorchLights = 3;

        public Color torchLightColor = new Color(1f, 0.72f, 0.42f, 1f);
        [Min(0f)] public float torchLightRange = 10f;
        [Min(0f)] public float torchLightIntensity = 3.5f;

        [Tooltip("松明のライトに影を落とさせる。重いので通常は OFF。")]
        public bool torchLightShadows;

        [Tooltip("ライトをゆらがせる。1 部屋あたり数個なので負荷はほぼ無い。")]
        public bool torchLightFlicker = true;

        // ------------------------------------------------------------------
        [Header("小物")]
        public bool placeProps = true;

        [Tooltip("壁際に置く小物の上限。")]
        [Min(0)] public int maxWallProps = 8;

        [Tooltip("床の内側に置く小物の上限。")]
        [Min(0)] public int maxFloorProps = 3;

        [Tooltip("壁沿いに小物を試す間隔(m)。小さいほど密。")]
        [Min(0.5f)] public float wallPropSpacing = 3.5f;

        [Tooltip("壁沿いの各地点で実際に置く確率。")]
        [Range(0f, 1f)] public float wallPropChance = 0.55f;

        [Tooltip("開口(Socket)の前をこの半径だけ空ける。通行を塞がないため。")]
        [Min(0f)] public float doorClearRadius = 3.5f;

        [Tooltip("部屋の中央をこの半径だけ空ける。戦闘スペースを潰さないため。")]
        [Min(0f)] public float centerClearRadius = 4f;

        // ------------------------------------------------------------------
        [Header("負荷")]
        [Tooltip("小物の影を落とさない。")]
        public bool propsCastShadows;

        [Tooltip("柱の影を落とす。柱は数が少なくシルエットに効くので既定は ON。")]
        public bool pillarsCastShadows = true;

        [Tooltip("小物プレハブが持っているライトを外す。\n" +
                 "アセットに仕込まれたライトが積み上がると URP の追加ライト上限(8/オブジェクト)を食い潰すため。")]
        public bool stripPropLights = true;

        // ------------------------------------------------------------------
        [Header("乱数")]
        [Tooltip("ON: 部屋のワールド座標からシードを作る。同じ間取りなら毎回同じ見た目になる。")]
        public bool seedFromWorldPosition = true;

        public int seed = 7777;

        // ------------------------------------------------------------------
        [Header("実行")]
        [Tooltip("OFF にすると自動では走らない。エディタでプレビューだけしたいとき用。")]
        public bool dressOnStart = true;

        [Tooltip("生成数を Console に出す。多すぎる・出ないの切り分け用。")]
        public bool logGeneration;

        public bool drawGizmos = true;

        // ------------------------------------------------------------------
        //  結果
        // ------------------------------------------------------------------
        public int SpawnedPillarCount { get; private set; }
        public int SpawnedTorchCount { get; private set; }
        public int SpawnedPropCount { get; private set; }
        public string PickedThemeName { get; private set; }

        Transform _solidRoot;
        Transform _decoRoot;

        // 重なり回避用。(中心, 半径) をワールドで持つ
        readonly List<Vector4> _occupied = new List<Vector4>(64);

        // ==================================================================
        //  壁の解析
        // ==================================================================
        /// <summary>壁 1 枚を、外向き法線・辺方向・平面位置・区間 に分解したもの。</summary>
        struct WallPiece
        {
            public Vector3 normal;   // 外向き(水平・正規化済み)
            public Vector3 tangent;  // 辺に沿う向き = cross(up, normal)
            public float planeD;     // 壁の中心面の normal 方向の位置
            public float innerD;     // 部屋側の面の normal 方向の位置 (planeD より小さい)
            public float t0, t1;     // tangent 方向の区間
            public float baseY, topY;
        }

        /// <summary>同じ面に並んだ壁をつなげた「壁の走り」。柱・松明・小物はこの単位で置く。</summary>
        class WallRun
        {
            public Vector3 normal;
            public Vector3 tangent;
            public float planeD;
            public float innerD;
            public float t0, t1;
            public float baseY, topY;

            public float Length => t1 - t0;
            public float WallHeight => topY - baseY;

            public Vector3 PointOnPlane(float t, float y) =>
                normal * planeD + tangent * t + Vector3.up * y;

            public Vector3 PointOnInnerFace(float t, float y, float inward) =>
                normal * (innerD - inward) + tangent * t + Vector3.up * y;
        }

        // ==================================================================
        //  ライフサイクル
        // ==================================================================
        void Start()
        {
            if (dressOnStart) Dress();
        }

        [ContextMenu("Dress")]
        public void Dress()
        {
            Clear();

            if (catalog == null)
            {
                if (logGeneration)
                    Debug.LogWarning($"[{nameof(DungeonRoomDresser)}] catalog 未設定なので何もしない: {name}", this);
                return;
            }

            List<WallRun> runs = BuildWallRuns();
            if (runs.Count == 0)
            {
                if (logGeneration)
                    Debug.LogWarning($"[{nameof(DungeonRoomDresser)}] 壁が見つからない: {name}\n" +
                                     "直下の子で名前が \"Wall\" で始まるものを壁として読む。", this);
                return;
            }

            var rng = new System.Random(ResolveSeed());
            EnsureRoots();
            SeedOccupiedFromExisting();

            float wallHeight = MedianWallHeight(runs);

            PlacePillars(runs, rng, wallHeight);
            PlaceTorches(runs, rng);

            DungeonRoomDressingCatalog.Theme theme = catalog.PickTheme(rng);
            PickedThemeName = theme != null ? theme.themeName : "(none)";
            if (placeProps && theme != null)
            {
                PlaceWallProps(runs, theme, rng, wallHeight);
                PlaceFloorProps(theme, rng, wallHeight);
            }

            if (logGeneration)
                Debug.Log($"[RoomDresser] {name}: テーマ={PickedThemeName} 柱{SpawnedPillarCount} " +
                          $"松明{SpawnedTorchCount} 小物{SpawnedPropCount} (壁の走り{runs.Count}本 / 壁高{wallHeight:F1}m)", this);
        }

        [ContextMenu("Clear")]
        public void Clear()
        {
            SpawnedPillarCount = 0;
            SpawnedTorchCount = 0;
            SpawnedPropCount = 0;
            PickedThemeName = null;
            _occupied.Clear();
            _solidRoot = null;
            _decoRoot = null;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c == null) continue;
                if (c.name == SolidRootName || c.name == DecoRootName)
                    DestroyAny(c.gameObject);
            }
        }

        int ResolveSeed()
        {
            if (!seedFromWorldPosition)
                return seed;

            // 位置を 0.5m 刻みに丸めてハッシュ。同じ間取りなら毎回同じ見た目になる
            Vector3 p = transform.position;
            int hx = Mathf.RoundToInt(p.x * 2f);
            int hy = Mathf.RoundToInt(p.y * 2f);
            int hz = Mathf.RoundToInt(p.z * 2f);
            unchecked
            {
                int h = seed;
                h = h * 397 ^ hx;
                h = h * 397 ^ hy;
                h = h * 397 ^ hz;
                return h;
            }
        }

        void EnsureRoots()
        {
            _solidRoot = new GameObject(SolidRootName).transform;
            _solidRoot.SetParent(transform, false);

            _decoRoot = new GameObject(DecoRootName).transform;
            _decoRoot.SetParent(transform, false);

            // これが無いと松明や炎が NavMesh のジオメトリとして拾われて床が欠ける
            var modifier = _decoRoot.gameObject.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            modifier.applyToChildren = true;
        }

        // ==================================================================
        //  壁 → 走り
        // ==================================================================
        List<WallRun> BuildWallRuns()
        {
            var pieces = new List<WallPiece>(32);

            foreach (Transform child in transform)
            {
                if (child == null) continue;
                if (child.name == SolidRootName || child.name == DecoRootName) continue;
                if (!child.name.StartsWith("Wall", System.StringComparison.OrdinalIgnoreCase)) continue;

                if (TryMeasureWall(child, out WallPiece piece))
                    pieces.Add(piece);
            }

            // 同一平面の壁をまとめる。角度の量子化はラップアラウンドで壊れるので総当たりで寄せる
            var runs = new List<WallRun>(8);
            var buckets = new List<List<WallPiece>>();

            for (int i = 0; i < pieces.Count; i++)
            {
                WallPiece p = pieces[i];
                bool placed = false;
                for (int b = 0; b < buckets.Count; b++)
                {
                    WallPiece head = buckets[b][0];
                    if (Vector3.Dot(head.normal, p.normal) > 0.999f &&
                        Mathf.Abs(head.planeD - p.planeD) < 0.2f)
                    {
                        buckets[b].Add(p);
                        placed = true;
                        break;
                    }
                }
                if (!placed) buckets.Add(new List<WallPiece> { p });
            }

            const float GapTolerance = 0.35f;

            foreach (List<WallPiece> bucket in buckets)
            {
                bucket.Sort((a, b) => a.t0.CompareTo(b.t0));

                WallRun current = null;
                foreach (WallPiece p in bucket)
                {
                    if (current != null && p.t0 <= current.t1 + GapTolerance)
                    {
                        current.t1 = Mathf.Max(current.t1, p.t1);
                        current.baseY = Mathf.Min(current.baseY, p.baseY);
                        current.topY = Mathf.Max(current.topY, p.topY);
                        current.innerD = Mathf.Min(current.innerD, p.innerD);
                        continue;
                    }

                    current = new WallRun
                    {
                        normal = p.normal,
                        tangent = p.tangent,
                        planeD = p.planeD,
                        innerD = p.innerD,
                        t0 = p.t0,
                        t1 = p.t1,
                        baseY = p.baseY,
                        topY = p.topY,
                    };
                    runs.Add(current);
                }
            }

            return runs;
        }

        /// <summary>壁 1 枚のレンダラ境界を、外向き法線基準の区間に落とす。回転していても正しく出る。</summary>
        static bool TryMeasureWall(Transform wall, out WallPiece piece)
        {
            piece = default;

            Vector3 normal = wall.forward;
            normal.y = 0f;
            if (normal.sqrMagnitude < 0.0001f) return false;
            normal.Normalize();

            Vector3 tangent = Vector3.Cross(Vector3.up, normal).normalized;

            var renderers = wall.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0) return false;

            float nMin = float.MaxValue, nMax = float.MinValue;
            float tMin = float.MaxValue, tMax = float.MinValue;
            float yMin = float.MaxValue, yMax = float.MinValue;
            bool any = false;

            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer mr = renderers[r];
                if (mr == null) continue;

                Bounds lb = mr.localBounds;
                Matrix4x4 m = mr.transform.localToWorldMatrix;
                Vector3 c = lb.center, e = lb.extents;

                for (int corner = 0; corner < 8; corner++)
                {
                    var local = new Vector3(
                        c.x + ((corner & 1) == 0 ? -e.x : e.x),
                        c.y + ((corner & 2) == 0 ? -e.y : e.y),
                        c.z + ((corner & 4) == 0 ? -e.z : e.z));

                    Vector3 w = m.MultiplyPoint3x4(local);
                    float dn = Vector3.Dot(w, normal);
                    float dt = Vector3.Dot(w, tangent);

                    if (dn < nMin) nMin = dn;
                    if (dn > nMax) nMax = dn;
                    if (dt < tMin) tMin = dt;
                    if (dt > tMax) tMax = dt;
                    if (w.y < yMin) yMin = w.y;
                    if (w.y > yMax) yMax = w.y;
                    any = true;
                }
            }

            if (!any) return false;

            piece = new WallPiece
            {
                normal = normal,
                tangent = tangent,
                planeD = (nMin + nMax) * 0.5f,
                innerD = nMin,          // 外向き法線の投影が小さい側 = 部屋の内側の面
                t0 = tMin,
                t1 = tMax,
                baseY = yMin,
                topY = yMax,
            };
            return true;
        }

        static float MedianWallHeight(List<WallRun> runs)
        {
            var heights = new List<float>(runs.Count);
            for (int i = 0; i < runs.Count; i++) heights.Add(runs[i].WallHeight);
            heights.Sort();
            return heights.Count == 0 ? 0f : heights[heights.Count / 2];
        }

        // ==================================================================
        //  柱
        // ==================================================================
        void PlacePillars(List<WallRun> runs, System.Random rng, float wallHeight)
        {
            if (!placeCornerPillars && !placeDoorJambPillars) return;
            if (catalog.pillarPrefabs == null || catalog.pillarPrefabs.Count == 0) return;

            // 走りの端点 = 角 か 開口の切り口。どちらも壁の断面が見えている場所
            var ends = new List<(Vector3 pos, float height, WallRun run, float t)>(runs.Count * 2);
            foreach (WallRun run in runs)
            {
                ends.Add((run.PointOnPlane(run.t0, run.baseY), run.WallHeight, run, run.t0));
                ends.Add((run.PointOnPlane(run.t1, run.baseY), run.WallHeight, run, run.t1));
            }

            float mergeSqr = pillarMergeDistance * pillarMergeDistance;
            var accepted = new List<(Vector3 pos, float height, int shareCount)>(ends.Count);

            foreach (var e in ends)
            {
                int hit = -1;
                for (int i = 0; i < accepted.Count; i++)
                {
                    if ((accepted[i].pos - e.pos).sqrMagnitude < mergeSqr) { hit = i; break; }
                }

                if (hit >= 0)
                {
                    var a = accepted[hit];
                    // 2 本の走りが出会っている = 角。位置は平均を取る
                    a.pos = Vector3.Lerp(a.pos, e.pos, 1f / (a.shareCount + 1f));
                    a.height = Mathf.Max(a.height, e.height);
                    a.shareCount++;
                    accepted[hit] = a;
                }
                else
                {
                    accepted.Add((e.pos, e.height, 1));
                }
            }

            foreach (var a in accepted)
            {
                bool isCorner = a.shareCount >= 2;
                if (isCorner && !placeCornerPillars) continue;
                if (!isCorner && !placeDoorJambPillars) continue;

                // 開口が狭すぎるなら柱で塞がない
                if (!isCorner && doorwayMinClearWidth > 0f && IsDoorwayTooNarrow(a.pos, runs)) continue;

                if (HasExistingPillarNear(a.pos)) continue;

                GameObject prefab = DungeonRoomDressingCatalog.PickRandom(catalog.pillarPrefabs, rng);
                if (prefab == null) continue;

                GameObject go = Spawn(prefab, _solidRoot, isCorner ? "Pillar_Corner" : "Pillar_Jamb");
                go.transform.position = a.pos;
                go.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

                if (matchPillarHeightToWall && a.height > 0.1f)
                    ScaleHeightTo(go, a.height);

                AlignByBounds(go, a.pos, true, true);
                SetShadows(go, pillarsCastShadows);
                MarkOccupied(a.pos, 0.7f);
                SpawnedPillarCount++;
            }
        }

        /// <summary>この端点が属する開口の幅を測り、柱 2 本ぶんを引いても通れるか判定する。</summary>
        bool IsDoorwayTooNarrow(Vector3 pos, List<WallRun> runs)
        {
            // 同じ平面上でいちばん近い別の端点までの距離が、その開口の幅
            float best = float.MaxValue;
            foreach (WallRun run in runs)
            {
                foreach (float t in new[] { run.t0, run.t1 })
                {
                    Vector3 p = run.PointOnPlane(t, run.baseY);
                    float d = Vector3.Distance(p, pos);
                    if (d > 0.05f && d < best) best = d;
                }
            }
            if (best == float.MaxValue) return false;
            return best - 1.7f < doorwayMinClearWidth;   // 柱 2 本ぶん(≒0.85 x2)を引いた残り
        }

        bool HasExistingPillarNear(Vector3 pos)
        {
            if (existingPillarSkipRadius <= 0f) return false;
            float rSqr = existingPillarSkipRadius * existingPillarSkipRadius;

            foreach (Transform child in transform)
            {
                if (child == null) continue;
                if (child.name.IndexOf("Pillar", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                Vector3 d = child.position - pos;
                d.y = 0f;
                if (d.sqrMagnitude < rSqr) return true;
            }
            return false;
        }

        // ==================================================================
        //  松明
        // ==================================================================
        void PlaceTorches(List<WallRun> runs, System.Random rng)
        {
            if (!placeTorches || maxTorches <= 0) return;
            if (catalog.torchPrefabs == null || catalog.torchPrefabs.Count == 0) return;

            var spots = new List<(WallRun run, float t)>(16);

            foreach (WallRun run in runs)
            {
                if (run.Length < torchSpacing * 0.6f) continue;

                int count = Mathf.Max(1, Mathf.FloorToInt(run.Length / torchSpacing));
                float step = run.Length / (count + 1f);

                for (int i = 1; i <= count; i++)
                {
                    float t = run.t0 + step * i;
                    Vector3 p = run.PointOnInnerFace(t, run.baseY, 0f);
                    if (IsNearSocket(p, 2.0f)) continue;
                    spots.Add((run, t));
                }
            }

            // 上限を超えたら間引く。詰めて切らずに均等に残す
            if (spots.Count > maxTorches)
            {
                var trimmed = new List<(WallRun, float)>(maxTorches);
                float stride = spots.Count / (float)maxTorches;
                for (int i = 0; i < maxTorches; i++)
                    trimmed.Add(spots[Mathf.Min(spots.Count - 1, Mathf.FloorToInt(i * stride))]);
                spots = trimmed;
            }

            // ライトを付ける松明を均等に選ぶ
            int lightCount = Mathf.Min(maxTorchLights, spots.Count);
            var withLight = new HashSet<int>();
            if (lightCount > 0)
            {
                float stride = spots.Count / (float)lightCount;
                for (int i = 0; i < lightCount; i++)
                    withLight.Add(Mathf.Min(spots.Count - 1, Mathf.FloorToInt(i * stride)));
            }

            for (int i = 0; i < spots.Count; i++)
            {
                (WallRun run, float t) = spots[i];

                GameObject prefab = DungeonRoomDressingCatalog.PickRandom(catalog.torchPrefabs, rng);
                if (prefab == null) continue;

                Vector3 pos = run.PointOnInnerFace(t, run.baseY + torchHeight, torchWallOffset);
                // 壁の走りは「Wall」で始まる子の見た目から作るので、出入口の作り替え（2026-11-09）で開けた所や
                // 消した壁の上にも点が来て、松明が宙に浮いていた（2026-11-10 本人報告）。後ろに本当に壁があるか確かめる
                if (!HasWallBehind(pos, run.normal)) continue;

                GameObject go = Spawn(prefab, _decoRoot, "Torch");
                go.transform.position = pos;
                // 松明の +Z を部屋の内側に向ける
                go.transform.rotation = Quaternion.LookRotation(-run.normal, Vector3.up);
                SetShadows(go, false);

                if (catalog.torchFlamePrefab != null)
                {
                    GameObject flame = Spawn(catalog.torchFlamePrefab, go.transform, "Flame");
                    flame.transform.localPosition = Vector3.zero;
                    flame.transform.localRotation = Quaternion.identity;
                    StripLights(flame);   // 炎プレハブが持つライトは二重になるので落とす
                }

                if (withLight.Contains(i))
                    AttachTorchLight(go.transform, run);

                // 置いた時は壁があっても、そのあと出入口の作り替えやゲート部屋の組み立てで後ろの壁が消えることがある
                // （2026-11-16 自動点検で Crypt のゲート部屋に浮いた松明）。組み上がった後にもう一度確かめて、浮いていたら消す
                if (Application.isPlaying)
                    go.AddComponent<TorchWallRecheck>().Init(run.normal);

                SpawnedTorchCount++;
            }
        }

        /// <summary>
        /// p の後ろ（outward の向き）に、当たりのある壁が本当にあるか。
        /// 見た目だけの壁・消えた壁・開いた出入口の上に飾りを置かないため（2026-11-10）。
        /// </summary>
        static bool HasWallBehind(Vector3 p, Vector3 outward, float reach = 0.9f)
        {
            Physics.SyncTransforms();
            Vector3 from = p - outward * 0.35f;
            if (!Physics.Raycast(from, outward, out RaycastHit hit, reach + 0.35f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return false;
            return Vector3.Dot(hit.normal, -outward) > 0.5f;   // 正面を向いた面（柱の角や床ではない）
        }

        void AttachTorchLight(Transform torch, WallRun run)
        {
            var lightGo = new GameObject("TorchLight");
            lightGo.transform.SetParent(torch, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.25f, 0.15f);

            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = torchLightColor;
            light.range = torchLightRange;
            light.intensity = torchLightIntensity;
            light.shadows = torchLightShadows ? LightShadows.Soft : LightShadows.None;
            light.renderMode = LightRenderMode.Auto;

            if (torchLightFlicker)
                lightGo.AddComponent<DungeonTorchFlicker>().Configure(torchLightIntensity);
        }

        static void StripLights(GameObject go)
        {
            var lights = go.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
                if (lights[i] != null) DestroyAny(lights[i]);
        }

        // ==================================================================
        //  小物 — 壁際
        // ==================================================================
        void PlaceWallProps(List<WallRun> runs, DungeonRoomDressingCatalog.Theme theme,
                            System.Random rng, float wallHeight)
        {
            if (maxWallProps <= 0 || theme.wallProps == null || theme.wallProps.Count == 0) return;

            int placed = 0;

            foreach (WallRun run in runs)
            {
                if (placed >= maxWallProps) break;
                if (run.Length < wallPropSpacing) continue;

                for (float t = run.t0 + wallPropSpacing * 0.5f;
                     t <= run.t1 - wallPropSpacing * 0.5f && placed < maxWallProps;
                     t += wallPropSpacing)
                {
                    if (rng.NextDouble() > wallPropChance) continue;

                    var entry = DungeonRoomDressingCatalog.PickEntry(theme.wallProps, rng, wallHeight);
                    if (entry == null) continue;

                    float jitter = (float)(rng.NextDouble() * 2.0 - 1.0) * wallPropSpacing * 0.25f;
                    float tt = Mathf.Clamp(t + jitter, run.t0 + entry.footprintRadius, run.t1 - entry.footprintRadius);

                    Vector3 pos = run.PointOnInnerFace(
                        tt, run.baseY, entry.wallOffset + entry.footprintRadius);

                    if (!IsFree(pos, entry.footprintRadius)) continue;
                    if (IsNearSocket(pos, doorClearRadius)) continue;
                    if (!HasWallBehind(pos + Vector3.up * 1.0f, run.normal, entry.wallOffset + entry.footprintRadius + 0.6f)) continue;   // 宙に浮かせない（2026-11-10）

                    Quaternion rot = entry.faceRoomCenter
                        ? Quaternion.LookRotation(-run.normal, Vector3.up) *
                          Quaternion.Euler(0f, (float)(rng.NextDouble() * 2.0 - 1.0) * entry.yawJitter, 0f)
                        : Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

                    SpawnProp(entry, pos, rot, rng);
                    placed++;
                }
            }
        }

        // ==================================================================
        //  小物 — 床
        // ==================================================================
        void PlaceFloorProps(DungeonRoomDressingCatalog.Theme theme, System.Random rng, float wallHeight)
        {
            if (maxFloorProps <= 0 || theme.floorProps == null || theme.floorProps.Count == 0) return;

            var floors = new List<Bounds>(16);
            var module = GetComponent<DungeonModule>();
            if (module == null || module.CollectFloorFootprints(floors) == 0) return;

            Bounds total = floors[0];
            for (int i = 1; i < floors.Count; i++) total.Encapsulate(floors[i]);

            Vector3 center = total.center;
            int placed = 0;

            for (int attempt = 0; attempt < 120 && placed < maxFloorProps; attempt++)
            {
                var entry = DungeonRoomDressingCatalog.PickEntry(theme.floorProps, rng, wallHeight);
                if (entry == null) return;

                float x = Mathf.Lerp(total.min.x, total.max.x, (float)rng.NextDouble());
                float z = Mathf.Lerp(total.min.z, total.max.z, (float)rng.NextDouble());

                if (!TryGetFloorTop(floors, x, z, out float y)) continue;

                var pos = new Vector3(x, y, z);

                float dx = x - center.x, dz = z - center.z;
                if (dx * dx + dz * dz < centerClearRadius * centerClearRadius) continue;
                if (!IsFree(pos, entry.footprintRadius)) continue;
                if (IsNearSocket(pos, doorClearRadius)) continue;

                var rot = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                SpawnProp(entry, pos, rot, rng);
                placed++;
            }
        }

        static bool TryGetFloorTop(List<Bounds> floors, float x, float z, out float y)
        {
            y = 0f;
            bool found = false;
            for (int i = 0; i < floors.Count; i++)
            {
                Bounds b = floors[i];
                if (x < b.min.x || x > b.max.x || z < b.min.z || z > b.max.z) continue;
                if (!found || b.max.y > y) { y = b.max.y; found = true; }
            }
            return found;
        }

        void SpawnProp(DungeonRoomDressingCatalog.Entry entry, Vector3 pos, Quaternion rot, System.Random rng)
        {
            Transform parent = entry.blocksNavigation ? _solidRoot : _decoRoot;
            GameObject go = Spawn(entry.prefab, parent, "Prop_" + entry.prefab.name);
            go.transform.SetPositionAndRotation(pos, rot);

            float s = Mathf.Lerp(entry.scaleRange.x, entry.scaleRange.y, (float)rng.NextDouble());
            if (!Mathf.Approximately(s, 1f))
                go.transform.localScale = go.transform.localScale * s;

            // 原点が中心・上端にあるアセットが混ざるので、境界基準で置き直す
            AlignByBounds(go, pos, entry.centerByBounds, entry.snapToGroundByBounds);

            if (stripPropLights) StripLights(go);
            SetShadows(go, propsCastShadows);
            MarkOccupied(pos, entry.footprintRadius);
            SpawnedPropCount++;
        }

        // ==================================================================
        //  占有・近接判定
        // ==================================================================
        /// <summary>プレハブに元からある柱・小物の位置を占有済みとして拾っておく。</summary>
        void SeedOccupiedFromExisting()
        {
            foreach (Transform child in transform)
            {
                if (child == null) continue;
                if (child.name == SolidRootName || child.name == DecoRootName) continue;
                if (child.name.StartsWith("Wall", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.name.StartsWith("Floor", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.GetComponent<DungeonSocket>() != null) continue;

                if (child.GetComponentInChildren<MeshRenderer>(true) != null)
                    MarkOccupied(child.position, 0.9f);
            }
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

        // ==================================================================
        //  生成ヘルパー
        // ==================================================================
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

        /// <summary>レンダラ境界を基準に置き直す。原点が中心や上端にあるアセットを床に乗せるため。</summary>
        static void AlignByBounds(GameObject go, Vector3 target, bool centerXZ, bool snapBottom)
        {
            if (!centerXZ && !snapBottom) return;

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            Vector3 delta = Vector3.zero;
            if (centerXZ)
            {
                delta.x = target.x - b.center.x;
                delta.z = target.z - b.center.z;
            }
            if (snapBottom)
                delta.y = target.y - b.min.y;

            go.transform.position += delta;
        }

        static void ScaleHeightTo(GameObject go, float targetHeight)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            if (b.size.y < 0.05f) return;

            Vector3 s = go.transform.localScale;
            s.y *= targetHeight / b.size.y;
            go.transform.localScale = s;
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

            List<WallRun> runs = BuildWallRuns();
            foreach (WallRun run in runs)
            {
                Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.9f);
                Vector3 a = run.PointOnInnerFace(run.t0, run.baseY + 0.1f, 0f);
                Vector3 b = run.PointOnInnerFace(run.t1, run.baseY + 0.1f, 0f);
                Gizmos.DrawLine(a, b);

                Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
                Gizmos.DrawWireSphere(run.PointOnPlane(run.t0, run.baseY), 0.5f);
                Gizmos.DrawWireSphere(run.PointOnPlane(run.t1, run.baseY), 0.5f);
            }
        }
    }

    /// <summary>
    /// 壁掛けの松明が、層が組み上がった後も壁に付いているかを一度だけ確かめる（2026-11-16）。
    /// 置いた時点の確認（HasWallBehind）の後で壁が消えると宙に浮くので、少し待ってから見直し、壁が無ければ消す。
    /// </summary>
    public sealed class TorchWallRecheck : MonoBehaviour
    {
        Vector3 _outward;
        float _at;

        public void Init(Vector3 outward)
        {
            _outward = outward;
            _at = Time.time + 1.0f;
        }

        void Update()
        {
            if (Time.time < _at) return;
            enabled = false;
            Physics.SyncTransforms();
            Vector3 p = transform.position;
            bool wall = false;
            foreach (var col in Physics.OverlapSphere(p, 1.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (col.transform.IsChildOf(transform)) continue;
                if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) continue;
                if (col.GetComponentInParent<CharacterController>() != null) continue;
                wall = true;
                break;
            }
            if (!wall)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
                return;
            }
            Destroy(this);
        }
    }
}
