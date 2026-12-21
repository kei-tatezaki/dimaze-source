using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// PlainRoom_A のパーツを使って、寸法と出入口配置の違う部屋プレハブを組み立てる。
    ///
    /// ■ なぜ要るのか
    /// 部屋が「正方形・4辺中央に出入口」の 1 形状しか無いと、部屋同士が碁盤の目にしか
    /// つながらず、層の外形が必ず四角い塊になる。出入口の位置と数、部屋の縦横比を
    /// 変えるだけで、通路を足さずに（＝移動時間を増やさずに）形を崩せる。
    ///
    /// ■ 座標の決まり（PlainRoom_A から実測）
    ///   - 床/天井タイル 4m、壁 2m 刻み（基準点は左端、ローカル +X へ伸びる）
    ///   - 壁の面は内寸の縁から 0.2m 内側、高さ 8m
    ///   - 出入口 1 つ = 柱 1m + 開口 8m + 柱 1m の計 10m（2026-11-09 4m → 8m）。高さ 5m
    ///   - その外に折れ曲がりトンネル: 首（長さ 4m）→ 曲がり角（幅 16m・奥行き 8m）→ 横に 8m ずれた所にソケット。
    ///     出入口から真っすぐ見ても曲がり角の壁しか見えない（隣の部屋が入るまで見えない）。
    ///     トンネルに松明は置かず、曲がり角に弱い青白い明かり 1 つ。部屋の入口に霧の幕（DoorMistVeil）
    ///   - 使わない出入口を塞ぐ壁の板は非表示で持っておく（DungeonDoorway.Close）
    ///   - 各辺は「北辺を θ 回転したもの」として組む（t = 辺に沿う座標, n = 外向き）
    ///   - 出入口の中心 t は偶数（壁 2m 格子に乗せるため）
    ///
    /// ■ 見えない床マーカー
    /// Floor_PlainRoom / Floor_Tunnel_* はレンダラ無効の板。NavMesh のベイクマスクと
    /// ミニマップ・重なり判定が「名前に floor を含む」で拾うので、寸法に合わせて必ず置く。
    /// </summary>
    public static class PlainRoomVariantBuilder
    {
        /// <summary>部品の見本。PlainRoom_A 自体も新しい出入口に作り替えるので、作り替える前の写しを見本にする（2026-11-09）。</summary>
        public const string SourcePrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland/Kit/PlainRoom_KitTemplate.prefab";
        const string OutputFolder = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland/PlainVariants";

        public enum Side { N = 0, E = 1, S = 2, W = 3 }

        public struct Door
        {
            public Side side;
            /// <summary>辺に沿った出入口中心（北辺なら +X 方向、各辺は北辺を時計回りに回した座標）。偶数。</summary>
            public int t;
            public Door(Side side, int t) { this.side = side; this.t = t; }
        }

        public class RoomSpec
        {
            public string name;
            /// <summary>内寸 X（m）。4 の倍数。</summary>
            public int width;
            /// <summary>内寸 Z（m）。4 の倍数。</summary>
            public int depth;
            public Door[] doors;
        }

        /// <summary>作るバリエーション一覧。形を足したいときはここに 1 行足して再実行する。</summary>
        public static readonly RoomSpec[] Specs =
        {
            // 4 方向だが全出入口を中心から外す。つながった部屋が互い違いにずれる。
            new RoomSpec { name = "PlainRoom_Offset4", width = 24, depth = 24, doors = new[]
            {
                new Door(Side.N, -6), new Door(Side.E, 6), new Door(Side.S, -6), new Door(Side.W, 6),
            }},
            // 通り抜け（向かい合う 2 辺、ずらし）。ジグザグの連なりを作る。
            new RoomSpec { name = "PlainRoom_PassStraight", width = 24, depth = 24, doors = new[]
            {
                new Door(Side.N, -6), new Door(Side.S, -6),
            }},
            // 通り抜け（隣り合う 2 辺）。道を曲げる。
            new RoomSpec { name = "PlainRoom_PassCorner", width = 24, depth = 24, doors = new[]
            {
                new Door(Side.N, 6), new Door(Side.E, -6),
            }},
            // T 字（3 辺）。
            new RoomSpec { name = "PlainRoom_Tee", width = 24, depth = 24, doors = new[]
            {
                new Door(Side.N, 2), new Door(Side.E, 6), new Door(Side.W, -6),
            }},
            // 細長い広間。両端 + 長辺に 1 つずつ。
            new RoomSpec { name = "PlainHall_Long", width = 24, depth = 40, doors = new[]
            {
                new Door(Side.N, 2), new Door(Side.S, -2), new Door(Side.E, -12), new Door(Side.W, -12),
            }},
            // 小部屋（前室）。3 辺。
            new RoomSpec { name = "PlainRoom_Small", width = 16, depth = 16, doors = new[]
            {
                new Door(Side.N, 2), new Door(Side.E, -2), new Door(Side.S, 2),   // 真ん中を避ける（2026-11-09）
            }},
            // 行き止まりの小部屋（宝物・寄り道用）。出入口 1 つ。
            new RoomSpec { name = "PlainRoom_Nook", width = 16, depth = 16, doors = new[]
            {
                new Door(Side.S, 2),
            }},
        };

        [MenuItem("Tools/Dungeon/Build Plain Room Variants")]
        public static void BuildAllMenu()
        {
            var built = BuildAll();
            Debug.Log($"[PlainRoomVariantBuilder] {built.Count} 個のプレハブを作成: {OutputFolder}");
        }

        public static List<string> BuildAll()
        {
            var result = new List<string>();
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (source == null)
            {
                Debug.LogError($"[PlainRoomVariantBuilder] 元プレハブが見つかりません: {SourcePrefabPath}");
                return result;
            }

            EnsureFolder(OutputFolder);
            foreach (RoomSpec spec in Specs)
            {
                string path = Build(source, spec);
                if (path != null)
                    result.Add(path);
            }

            AssetDatabase.SaveAssets();
            return result;
        }

        public static string Build(GameObject source, RoomSpec spec, string outputFolder = OutputFolder)
        {
            if (!ValidateSpec(spec, out string error))
            {
                Debug.LogError($"[PlainRoomVariantBuilder] {spec.name}: {error}");
                return null;
            }

            EnsureFolder(outputFolder);
            EnsureMistMaterial();

            // ルートのコンポーネント（DungeonModule / 壺 / 宝箱の設定）を引き継ぐため、元を読み込んで子だけ作り直す。
            // LoadPrefabContents は隔離シーンに展開するので、開いているシーンを汚さない。
            string sourcePath = AssetDatabase.GetAssetPath(source);
            GameObject root = PrefabUtility.LoadPrefabContents(sourcePath);
            try
            {
                root.name = spec.name;
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(root.transform.GetChild(i).gameObject);

                var ctx = new BuildContext(source.transform, root.transform);
                float halfW = spec.width * 0.5f;
                float halfD = spec.depth * 0.5f;

                BuildFloorAndCeiling(ctx, spec, halfW, halfD);
                BuildCorners(ctx, halfW, halfD);
                BuildBeams(ctx, spec, halfW, halfD);

                for (int s = 0; s < 4; s++)
                {
                    var side = (Side)s;
                    var sideDoors = new List<int>();
                    foreach (Door d in spec.doors)
                        if (d.side == side) sideDoors.Add(d.t);
                    BuildSide(ctx, side, sideDoors, halfW, halfD);
                }

                // 柱は部屋を組んだあとに焼き込む（四隅・壁 4 枚ごと。松明は柱へ移す）。
                RoomPillarBaker.Bake(root);

                string path = $"{outputFolder}/{spec.name}.prefab";
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
                return saved != null ? path : null;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static bool ValidateSpec(RoomSpec spec, out string error)
        {
            error = null;
            if (spec.width < 16 || spec.depth < 16 || spec.width % 4 != 0 || spec.depth % 4 != 0)
            {
                error = "内寸は 16m 以上の 4 の倍数にしてください。";
                return false;
            }

            if (spec.doors == null || spec.doors.Length == 0)
            {
                error = "出入口が 1 つもありません。";
                return false;
            }

            for (int i = 0; i < spec.doors.Length; i++)
            {
                Door d = spec.doors[i];
                float ht = TangentHalf(d.side, spec.width * 0.5f, spec.depth * 0.5f);
                if (d.t % 2 != 0)
                {
                    error = $"{d.side} の出入口中心 {d.t} は偶数にしてください（壁 2m 格子）。";
                    return false;
                }

                // 出入口グループ（柱+開口+柱 = 10m）が角柱に掛からないこと。
                if (d.t - DoorHalf < -(ht - 1) || d.t + DoorHalf > ht - 1)
                {
                    error = $"{d.side} の出入口中心 {d.t} が辺からはみ出します（許容 ±{ht - 1 - DoorHalf}）。";
                    return false;
                }

                for (int j = i + 1; j < spec.doors.Length; j++)
                {
                    Door o = spec.doors[j];
                    if (o.side == d.side && Mathf.Abs(o.t - d.t) < DoorHalf * 2)
                    {
                        error = $"{d.side} の出入口 {d.t} と {o.t} が重なります。";
                        return false;
                    }
                }
            }

            return true;
        }

        static float NormalHalf(Side side, float halfW, float halfD) =>
            side == Side.N || side == Side.S ? halfD : halfW;

        static float TangentHalf(Side side, float halfW, float halfD) =>
            side == Side.N || side == Side.S ? halfW : halfD;

        // ---------------------------------------------------------------- 床・天井・角・梁

        static void BuildFloorAndCeiling(BuildContext ctx, RoomSpec spec, float halfW, float halfD)
        {
            int nx = spec.width / 4;
            int nz = spec.depth / 4;
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    var p = new Vector3(-halfW + 2f + 4f * i, 0f, -halfD + 2f + 4f * j);
                    ctx.Place("Floor_2_2", $"Floor_{i}_{j}", p, 0f);
                    ctx.Place("Ceil_2_2", $"Ceil_{i}_{j}", p + Vector3.up * 8f, 0f);
                }
            }

            // 見えない床マーカー（NavMesh・ミニマップ・重なり判定用）。
            GameObject marker = ctx.Place("Floor_PlainRoomA", "Floor_PlainRoom", Vector3.zero, 0f);
            marker.transform.localScale = new Vector3(spec.width, 0.02f, spec.depth);
        }

        static void BuildCorners(BuildContext ctx, float halfW, float halfD)
        {
            // 角柱は 1m 角、基準点は最小角。
            float[] xs = { -halfW, halfW - 1f };
            float[] zs = { -halfD, halfD - 1f };
            int k = 0;
            foreach (float x in xs)
                foreach (float z in zs)
                    ctx.Place("Corner_8_8", $"Corner_{k++}", new Vector3(x, 0f, z), 0f);
        }

        static void BuildBeams(BuildContext ctx, RoomSpec spec, float halfW, float halfD)
        {
            Transform template = ctx.Template("Beam_0");
            if (template == null)
                return;

            // 元メッシュは 15m、PlainRoom_A では 23m になるよう X を拡大している。
            float meshLength = 15f;
            MeshFilter mf = template.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                meshLength = mf.sharedMesh.bounds.size.x;

            int k = 0;
            for (float z = -halfD + 4f; z <= halfD - 4f + 0.01f; z += 4f)
            {
                GameObject beam = ctx.Place("Beam_0", $"Beam_{k++}", new Vector3(-halfW + 0.5f, 8f, z), 0f);
                Vector3 s = beam.transform.localScale;
                beam.transform.localScale = new Vector3((spec.width - 1f) / meshLength, s.y, s.z);
            }
        }

        // ---------------------------------------------------------------- 辺（壁・出入口・トンネル）

        static void BuildSide(BuildContext ctx, Side side, List<int> doors, float halfW, float halfD)
        {
            float theta = (int)side * 90f;
            float hn = NormalHalf(side, halfW, halfD);
            float ht = TangentHalf(side, halfW, halfD);
            string sName = side.ToString();

            // 壁（2m 刻み、出入口グループ [t-3, t+3] を避ける）
            int wallIndex = 0;
            for (float a = -(ht - 1f); a + 2f <= ht - 1f + 0.01f; a += 2f)
            {
                bool blocked = false;
                foreach (int t in doors)
                    if (a < t + DoorHalf - 0.01f && a + 2f > t - DoorHalf + 0.01f) { blocked = true; break; }
                if (blocked)
                    continue;

                ctx.PlaceInSide("Wall_N_0", $"Wall_{sName}_{wallIndex++}", theta, a, 0f, hn - 0.2f, 0f);
            }

            // 壁の松明。2m 刻みの候補を端から見て、出入口から 4m 以上・前の松明から 6m 以上離れた所に置く。
            // （PlainRoom_A の手置き配置 = 1 辺 3 本・間隔 6m 前後に近くなる）
            // 2026-11-09 本人「松明を減らして、クリスタルの光源を増やしたい」: 置き場所は同じまま、松明と壁のクリスタルを交互にする（松明は半分）
            int torchIndex = 0, crystalIndex = 0, slot = 0;
            var crystal = EnsureWallCrystalPrefab();
            float lastTorch = float.NegativeInfinity;
            for (float t = -ht + 4f; t <= ht - 4f + 0.01f; t += 2f)
            {
                bool nearDoor = false;
                foreach (int d in doors)
                    if (Mathf.Abs(t - d) < DoorHalf + 1f - 0.01f) { nearDoor = true; break; }
                if (nearDoor || t - lastTorch < 6f - 0.01f)
                    continue;

                lastTorch = t;

                if (slot++ % 2 == 1 && crystal != null)
                {
                    var cg = (GameObject)PrefabUtility.InstantiatePrefab(crystal, ctx.Root);
                    cg.name = $"Sconce_Crystal_{sName}_{crystalIndex++}";
                    Quaternion rotS = Quaternion.Euler(0f, theta, 0f);
                    cg.transform.localPosition = rotS * new Vector3(t, 0f, hn - 0.2f);
                    cg.transform.localRotation = Quaternion.Euler(0f, theta + 180f, 0f);   // 前（+Z）を部屋の内側へ
                    continue;
                }
                ctx.PlaceInSide("Torch_N", $"Torch_{sName}_{torchIndex++}", theta, t, 2.2f, hn - 0.5f, 180f);
            }

            for (int i = 0; i < doors.Count; i++)
                BuildDoor(ctx, sName + (doors.Count > 1 ? i.ToString() : ""), theta, doors[i], hn);
        }

        public const string WallCrystalPath = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Shared/Sconce_Crystal.prefab";

        /// <summary>
        /// 壁のクリスタル（松明の代わりの明かり。2026-11-09）。根の原点＝壁の面の足もと、+Z が部屋の内側。
        /// 光る結晶（Hall_Crystal を上向きに・高さ 1.76m）を床から 2.4m に。青白い点光源（影なし）と、かすかなうなり音（近くだけ鳴る）。
        /// </summary>
        public static GameObject EnsureWallCrystalPrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(WallCrystalPath);
            if (existing != null) return existing;
            var art = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Hall_Crystal/Hall_Crystal.prefab");
            if (art == null) return null;
            var root = new GameObject("Sconce_Crystal");
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(art, root.transform);
                model.name = "Crystal";
                // 根の座標で大きさを測ってから、上下を返して高さ 1.1m に
                model.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
                Bounds b = new Bounds(); bool any = false;
                foreach (var r in model.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                float k = any ? 1.76f / Mathf.Max(0.01f, b.size.y) : 1f;   // 1.1m では小さすぎた
                model.transform.localScale = Vector3.one * k;
                b = new Bounds(); any = false;
                foreach (var r in model.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                model.transform.localPosition += new Vector3(-b.center.x, 2.4f - b.min.y, 0.35f - b.center.z + b.extents.z * 0.4f);
                foreach (var c in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                var mod = model.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
                mod.ignoreFromBuild = true; mod.applyToChildren = true;

                var lg = new GameObject("CrystalLight");
                lg.transform.SetParent(root.transform, false);
                lg.transform.localPosition = new Vector3(0f, 3.3f, 1.0f);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.color = new Color(0.62f, 0.85f, 1f); l.intensity = 8f; l.range = 11f; l.shadows = LightShadows.None;
                lg.AddComponent<HallCrystalGlow>();

                var ag = new GameObject("CrystalHum");
                ag.transform.SetParent(root.transform, false);
                ag.transform.localPosition = new Vector3(0f, 3.0f, 0.5f);
                var src = ag.AddComponent<AudioSource>();
                src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Project/RogueAI/Audio/Ambience/Dungeon/Props/Amb_Crystal_Hum_Loop.wav");
                src.loop = true; src.playOnAwake = false; src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 1f; src.maxDistance = 7f; src.dopplerLevel = 0f;
                var loop = ag.AddComponent<AmbientPropLoop>();
                var so = new SerializedObject(loop);
                so.FindProperty("volume").floatValue = 0.22f;
                so.FindProperty("flicker").floatValue = 0.15f;
                so.FindProperty("flickerSpeed").floatValue = 0.4f;
                so.ApplyModifiedPropertiesWithoutUndo();

                EnsureFolder("Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Shared");
                return PrefabUtility.SaveAsPrefabAsset(root, WallCrystalPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>柱込みの出入口の半幅（柱 1m + 開口 8m + 柱 1m = 10m）。</summary>
        public const int DoorHalf = 5;
        const float OpenHalf = 4f;       // 開口の半幅
        public const float OpenHeight = 5f;     // 開口とトンネルの高さ
        const float NeckLen = 4f;        // 首の長さ
        const float BendDepth = 8f;      // 曲がり角の奥行き
        const float BendShift = 8f;      // 曲がり角で横にずれる量（開口の幅と同じ＝正面から抜けが見えない）

        public const string MistMaterialPath = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Shared/DoorMist_Mat.mat";

        /// <summary>
        /// 出入口 1 つ（北辺の座標 t = c・壁の線 n = hn で組んで θ 回す）。
        /// 横にずれる向きは部屋の真ん中の側（トンネルが角の外へはみ出しにくい）。
        /// </summary>
        public static void BuildDoor(BuildContext ctx, string tag, float theta, int c, float hn)
        {
            float wallLine = hn - 0.25f;
            var dw = BuildTunnel(ctx, tag, theta, c, hn, OpenHeight, null);
            var mouth = dw.gameObject;

            // 柱と鴨居（高さ 5m の開口）
            var jl = ctx.PlaceInSide("Jamb_N_3", $"Jamb_{tag}_L", theta, c - DoorHalf, 0f, hn - 0.2f, 0f);
            var jr = ctx.PlaceInSide("Jamb_N_3", $"Jamb_{tag}_R", theta, c + DoorHalf - 1f, 0f, hn - 0.2f, 0f);
            foreach (var j in new[] { jl, jr })
                j.transform.localScale = Vector3.Scale(j.transform.localScale, new Vector3(1f, OpenHeight / 4f, 1f));
            var hd = ctx.PlaceInSide("Header_N", $"Header_{tag}", theta, c, (OpenHeight + 8f) * 0.5f, hn - 0.2f, 0f);
            hd.transform.localScale = new Vector3(DoorHalf * 2f, 8f - OpenHeight, hd.transform.localScale.z);
            var perch = ctx.PlaceInSide("WatcherPerch_N", $"WatcherPerch_{tag}", theta, c, 0f, hn - 2.5f, 0f);
            dw.openingParts.AddRange(new[] { jl, jr, hd, perch });

            // 塞ぐための壁の板（非表示）。部屋の壁と同じ板を 5 枚
            AddFills(ctx, dw, tag, theta, c, wallLine, 2f);

            // 出入口の石の枠（Tripo の部品・部屋の側）。四角い穴に見えないように。塞ぐときは一緒に消す
            var frame = AddDoorFrame(ctx.Root, tag, theta, c, wallLine);
            if (frame != null) dw.openingParts.Add(frame);
        }

        public const string DoorFramePrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Tower_DoorFrame/Tower_DoorFrame.prefab";

        /// <summary>
        /// 出入口の石の枠（幅 12.6m・高さ 7.4m・奥行き 0.9m）。壁の前（部屋の側）に、開口の真ん中へ。
        /// 枠の内側（柱と柱のあいだ）が開口 8m とほぼ同じになる大きさ。
        /// </summary>
        public static GameObject AddDoorFrame(Transform root, string tag, float theta, float c, float wallLine)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(DoorFramePrefabPath);
            if (pf == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root);
            go.name = $"DoorFrame_{tag}";
            // モデルの大きさ（根の座標）
            Bounds lb = new Bounds(); bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var lp = go.transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { lb = new Bounds(lp, Vector3.zero); any = true; } else lb.Encapsulate(lp);
                }
            }
            Vector3 want = new Vector3(12.6f, 7.4f, 0.9f);
            Vector3 k = new Vector3(want.x / lb.size.x, want.y / lb.size.y, want.z / lb.size.z);
            Quaternion rotS = Quaternion.Euler(0f, theta, 0f);
            go.transform.localScale = k;
            go.transform.localRotation = rotS;
            // 底の中央を (c, 0, 壁の線 - 0.25 - 奥行きの半分) に
            Vector3 bottomCenter = Vector3.Scale(new Vector3(lb.center.x, lb.min.y, lb.center.z), k);
            go.transform.localPosition = rotS * new Vector3(c, 0f, wallLine - 0.25f - want.z * 0.5f) - rotS * bottomCenter;
            // 当たり（MeshCollider）は残す: 柱を通り抜けないように。NavMesh では床でない物として穴になる
            return go;
        }

        /// <summary>塞ぐための壁の板（非表示）を開口 10m ぶん。yScale = 板の縦の倍率（板 1 枚は高さ 4m）。</summary>
        public static void AddFills(BuildContext ctx, DungeonDoorway dw, string tag, float theta, float c, float wallLine, float yScale)
        {
            int fi = 0;
            for (float a = c - DoorHalf; a < c + DoorHalf - 0.01f; a += 2f)
            {
                var f = ctx.PlaceInSide("Wall_N_0", $"DoorFill_{tag}_{fi++}", theta, a, 0f, wallLine, 0f);
                f.transform.localScale = new Vector3(1f, yScale, 1f);
                f.transform.SetParent(dw.transform, true);
                f.SetActive(false);
                dw.fills.Add(f);
            }
        }

        /// <summary>
        /// 折れ曲がりトンネル（出入口の印・床・壁・天井・明かり・霧の幕・ソケット）。
        /// socket に既存のソケットを渡すと、それを動かして使う（部屋のスクリプトがソケットを名前で持っていても切れない）。
        /// </summary>
        public static DungeonDoorway BuildTunnel(BuildContext ctx, string tag, float theta, float c, float hn, float openHeight, Transform socket, bool bend = true)
        {
            float sg = c > 0.01f ? -1f : 1f;
            float sx = bend ? sg * BendShift : 0f;
            float wallLine = hn - 0.25f;
            Quaternion rotS = Quaternion.Euler(0f, theta, 0f);

            // 出入口の印（DungeonDoorway）。名前は Wall_ で始める（材質の差し替え・天井上げで一緒に扱われる）
            var mouth = new GameObject($"Wall_DoorMouth_{tag}");
            mouth.transform.SetParent(ctx.Root, false);
            mouth.transform.localPosition = rotS * new Vector3(c, 0f, wallLine);
            mouth.transform.localRotation = rotS;
            var dw = mouth.AddComponent<DungeonDoorway>();

            var parts = dw.tunnelParts;
            float n0 = hn, n1 = hn + NeckLen, n2 = hn + NeckLen + BendDepth;
            if (!bend)
            {
                BuildStraightTunnelBody(ctx, parts, tag, theta, c, n0, n2, openHeight);
                goto Light;
            }
            float lo = Mathf.Min(c - OpenHalf, c + sx - OpenHalf);
            float hi = Mathf.Max(c + OpenHalf, c + sx + OpenHalf);
            int k = 0;
            for (float t = c - OpenHalf + 2f; t < c + OpenHalf; t += 4f)
                for (float n = n0 + 2f; n < n1; n += 4f) Tile(ctx, parts, tag, theta, t, n, openHeight, ref k);
            for (float t = lo + 2f; t < hi; t += 4f)
                for (float n = n1 + 2f; n < n2; n += 4f) Tile(ctx, parts, tag, theta, t, n, openHeight, ref k);

            int w = 0;
            float outer = sg > 0 ? c - OpenHalf : c + OpenHalf;
            float inner = sg > 0 ? c + OpenHalf : c - OpenHalf;
            float far = sg > 0 ? hi : lo;
            RunN(ctx, parts, tag, theta, outer - sg * 0.25f, n0, n2, openHeight, ref w);
            RunN(ctx, parts, tag, theta, inner + sg * 0.25f, n0, n1, openHeight, ref w);
            RunN(ctx, parts, tag, theta, far + sg * 0.25f, n1, n2, openHeight, ref w);
            RunT(ctx, parts, tag, theta, Mathf.Min(inner, far), Mathf.Max(inner, far), n1 - 0.25f, openHeight, ref w);
            RunT(ctx, parts, tag, theta, c - OpenHalf, c + OpenHalf, n2 + 0.25f, openHeight, ref w);
            int pk = 0;
            foreach (var cp in new[] { new Vector2(outer - sg * 0.25f, n2 + 0.25f), new Vector2(far + sg * 0.25f, n1 - 0.25f), new Vector2(far + sg * 0.25f, n2), new Vector2(inner + sg * 0.25f, n1 - 0.25f) })
            {
                var post = ctx.PlaceInSide("Wall_N_0", $"Wall_Corr_{tag}_Post{pk++}", theta, cp.x - 0.4f, 0f, cp.y, 0f);
                post.transform.localScale = new Vector3(0.4f, openHeight / 4f, 1.6f);
                parts.Add(post);
            }

        Light:
            var lg = new GameObject($"TunnelGlow_{tag}");
            lg.transform.SetParent(ctx.Root, false);
            lg.transform.localPosition = rotS * new Vector3(c + sx * 0.5f, openHeight - 0.8f, (n1 + n2) * 0.5f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.color = new Color(0.62f, 0.76f, 1f); l.range = 13f; l.intensity = 9f; l.shadows = LightShadows.None;
            parts.Add(lg);

            var veil = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(veil.GetComponent<Collider>());
            veil.name = $"DoorMist_{tag}";
            veil.transform.SetParent(ctx.Root, false);
            veil.transform.localPosition = rotS * new Vector3(c, openHeight * 0.5f, n0 + 0.6f);
            veil.transform.localRotation = rotS;
            veil.transform.localScale = new Vector3(OpenHalf * 2f + 0.4f, openHeight + 0.2f, 1f);
            var vr = veil.GetComponent<MeshRenderer>();
            vr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MistMaterialPath);
            vr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            vr.receiveShadows = false;
            veil.AddComponent<DoorMistVeil>();
            var vmod = veil.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            vmod.ignoreFromBuild = true;
            parts.Add(veil);

            if (socket == null)
                socket = ctx.PlaceInSide("Socket_N", $"Socket_{tag}", theta, c + sx, 0f, n2, 0f).transform;
            else
            {
                socket.localPosition = rotS * new Vector3(c + sx, 0f, n2);
                socket.localRotation = rotS;
            }
            dw.socket = socket.GetComponent<DungeonSocket>();
            return dw;
        }

        /// <summary>
        /// まっすぐのトンネル（2026-11-10 本人「通路が全部曲がってるのやめない？」→ まっすぐを基本に、曲がりは 3 本に 1 本くらい）。
        /// 幅は開口と同じ 8m・長さ 12m。見通しは入口の霧の幕と暗さで切る。
        /// </summary>
        static void BuildStraightTunnelBody(BuildContext ctx, List<GameObject> parts, string tag, float theta, float c, float n0, float n2, float h)
        {
            int k = 0, w = 0;
            for (float t = c - OpenHalf + 2f; t < c + OpenHalf; t += 4f)
                for (float n = n0 + 2f; n < n2; n += 4f) Tile(ctx, parts, tag, theta, t, n, h, ref k);
            RunN(ctx, parts, tag, theta, c - OpenHalf - 0.25f, n0, n2, h, ref w);
            RunN(ctx, parts, tag, theta, c + OpenHalf + 0.25f, n0, n2, h, ref w);
        }

        /// <summary>
        /// 作ってある部屋の曲がったトンネルを、組み立て直さずにまっすぐへ作り替える（2026-11-10）。
        /// keepBend が true を返す出入口は曲がったまま残す。
        /// </summary>
        public static string StraightenExisting(string prefabPath, System.Func<string, bool> keepBend)
        {
            var kit = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (kit == null) return "kit missing";
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var log = new System.Text.StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": ");
            bool changed = false;
            try
            {
                var ctx = new BuildContext(kit.transform, root.transform);
                foreach (var dw in root.GetComponentsInChildren<DungeonDoorway>(true))
                {
                    if (dw.legacyClose || dw.socket == null) { log.Append("[" + dw.name + " skip] "); continue; }
                    string tag = dw.name.Replace("Wall_DoorMouth_", "");
                    if (keepBend(tag)) { log.Append("[" + tag + " 曲がり] "); continue; }
                    // すでにまっすぐ（ソケットが出入口の正面）なら何もしない
                    Vector3 sl = dw.transform.InverseTransformPoint(dw.socket.transform.position);
                    if (Mathf.Abs(sl.x) < 0.5f) { log.Append("[" + tag + " 済] "); continue; }
                    Transform mt = dw.transform;
                    Vector3 lp = root.transform.InverseTransformPoint(mt.position);
                    Vector3 f = root.transform.InverseTransformDirection(mt.forward);
                    float theta = Mathf.Round(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg / 90f) * 90f;
                    Vector3 q = Quaternion.Euler(0f, -theta, 0f) * lp;
                    float c = q.x, hn = q.z + 0.25f;
                    float h = OpenHeight;
                    foreach (var g in dw.tunnelParts)
                        if (g != null && g.name.StartsWith("Wall_Corr_") && !g.name.Contains("Post")) { h = g.transform.localScale.y * 4f; break; }
                    foreach (var g in dw.tunnelParts) if (g != null) Object.DestroyImmediate(g);
                    dw.tunnelParts.Clear();
                    Quaternion sockRot = dw.socket.transform.rotation;
                    var tmp = BuildTunnel(ctx, tag, theta, c, hn, h, dw.socket.transform, bend: false);
                    dw.tunnelParts.AddRange(tmp.tunnelParts);
                    Object.DestroyImmediate(tmp.gameObject);
                    // ソケットが根の直下でないこともあるので、世界の位置で置き直す（向きは元のまま）
                    dw.socket.transform.position = root.transform.TransformPoint(Quaternion.Euler(0f, theta, 0f) * new Vector3(c, 0f, hn + NeckLen + BendDepth));
                    dw.socket.transform.rotation = sockRot;
                    changed = true;
                    log.Append("[" + tag + " まっすぐ h=" + h.ToString("F1") + "] ");
                }
                if (changed) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return log.ToString();
        }

        /// <summary>
        /// どの出入口にも「まっすぐ」と「曲がり」の両方のトンネルを持たせる（2026-11-11 本人「部屋を接続する時に抽選すればいいんじゃない？」）。
        /// ふだんはまっすぐ（tunnelParts）を出し、曲がり（bentParts）は非表示。曲げるかどうかは生成器が部屋をつなぐ時にくじで決める。
        /// 今曲がっている出入口は、曲がりを bentParts へ移して、まっすぐを作る。
        /// </summary>
        public static string AddBentVariants(string prefabPath)
        {
            var kit = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (kit == null) return "kit missing";
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var log = new System.Text.StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": ");
            bool changed = false;
            try
            {
                var ctx = new BuildContext(kit.transform, root.transform);
                foreach (var dw in root.GetComponentsInChildren<DungeonDoorway>(true))
                {
                    if (dw.legacyClose || dw.socket == null) { log.Append("[" + dw.name + " skip] "); continue; }
                    if (dw.bentParts != null && dw.bentParts.Count > 0) { log.Append("[" + dw.name + " 済] "); continue; }
                    string tag = dw.name.Replace("Wall_DoorMouth_", "");
                    Transform mt = dw.transform;
                    Vector3 lp = root.transform.InverseTransformPoint(mt.position);
                    Vector3 f = root.transform.InverseTransformDirection(mt.forward);
                    float theta = Mathf.Round(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg / 90f) * 90f;
                    Vector3 q = Quaternion.Euler(0f, -theta, 0f) * lp;
                    float c = q.x, hn = q.z + 0.25f;
                    float h = OpenHeight;
                    foreach (var g in dw.tunnelParts)
                        if (g != null && g.name.StartsWith("Wall_Corr_") && !g.name.Contains("Post")) { h = g.transform.localScale.y * 4f; break; }
                    Transform sock = dw.socket.transform;
                    Quaternion sockRot = sock.rotation;
                    Vector3 sl = mt.InverseTransformPoint(sock.position);
                    bool isBent = Mathf.Abs(sl.x) > 0.5f;
                    var dummy = new GameObject("tmpSocket").transform;
                    dummy.SetParent(root.transform, false);
                    if (isBent)
                    {
                        dw.bentParts.AddRange(dw.tunnelParts);
                        dw.tunnelParts.Clear();
                        dw.bentSocketLocal = sl;
                        var tmp = BuildTunnel(ctx, tag, theta, c, hn, h, dummy, bend: false);
                        dw.tunnelParts.AddRange(tmp.tunnelParts);
                        Object.DestroyImmediate(tmp.gameObject);
                        sock.position = root.transform.TransformPoint(Quaternion.Euler(0f, theta, 0f) * new Vector3(c, 0f, hn + NeckLen + BendDepth));
                        sock.rotation = sockRot;
                        log.Append("[" + tag + " 曲がり→まっすぐ＋曲がり] ");
                    }
                    else
                    {
                        var tmp = BuildTunnel(ctx, tag, theta, c, hn, h, dummy, bend: true);
                        dw.bentParts.AddRange(tmp.tunnelParts);
                        dw.bentSocketLocal = mt.InverseTransformPoint(dummy.position);
                        Object.DestroyImmediate(tmp.gameObject);
                        log.Append("[" + tag + " まっすぐ＋曲がり] ");
                    }
                    Object.DestroyImmediate(dummy.gameObject);
                    foreach (var g in dw.bentParts) if (g != null) g.SetActive(false);
                    changed = true;
                }
                if (changed) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return log.ToString();
        }

        static void Tile(BuildContext ctx, List<GameObject> parts, string tag, float theta, float t, float n, float h, ref int k)
        {
            parts.Add(ctx.PlaceInSide("Floor_2_2", $"Floor_Corr_{tag}_{k}", theta, t, 0f, n, 0f));
            var cg = ctx.PlaceInSide("Ceil_2_2", $"Ceil_Corr_{tag}_{k}", theta, t, h, n, 0f);
            parts.Add(cg);
            k++;
        }

        /// <summary>辺に直角（n 向き）に並ぶ壁。t = 板の真ん中の線、n の a から b まで。</summary>
        static void RunN(BuildContext ctx, List<GameObject> parts, string tag, float theta, float t, float a, float b, float h, ref int w)
        {
            for (float n = a; n < b - 0.01f; n += 2f)
            {
                var g = ctx.PlaceInSide("Wall_N_0", $"Wall_Corr_{tag}_{w++}", theta, t, 0f, n, 270f);
                g.transform.localScale = new Vector3(1f, h / 4f, 1f);
                parts.Add(g);
            }
        }

        /// <summary>辺に沿う（t 向き）壁。n = 板の真ん中の線、t の a から b まで。</summary>
        static void RunT(BuildContext ctx, List<GameObject> parts, string tag, float theta, float a, float b, float n, float h, ref int w)
        {
            for (float t = a; t < b - 0.01f; t += 2f)
            {
                var g = ctx.PlaceInSide("Wall_N_0", $"Wall_Corr_{tag}_{w++}", theta, t, 0f, n, 0f);
                g.transform.localScale = new Vector3(1f, h / 4f, 1f);
                parts.Add(g);
            }
        }

        /// <summary>霧の幕の材質（無ければ作る）。縦と横の端がぼけた白い板 × 色はスクリプトが層の霧の色を入れる。</summary>
        public static void EnsureMistMaterial()
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(MistMaterialPath) != null) return;
            string folder = Path.GetDirectoryName(MistMaterialPath).Replace('\\', '/');
            EnsureFolder(folder);
            string texPath = folder + "/DoorMist.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(texPath) == null)
            {
                const int W = 128, H = 128;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        float u = x / (W - 1f), v = y / (H - 1f);
                        float edge = Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) / 0.18f);
                        float top = Mathf.SmoothStep(0f, 1f, (1f - v) / 0.25f);
                        float bottom = Mathf.Lerp(0.85f, 1f, Mathf.SmoothStep(0f, 1f, v / 0.3f));
                        float n = Mathf.PerlinNoise(u * 5f, v * 3f) * 0.25f + 0.75f;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(edge * top * bottom * n)));
                    }
                tex.Apply();
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath);
                var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
                ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; ti.SaveAndReimport();
            }
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            mat.SetColor("_BaseColor", new Color(0.06f, 0.07f, 0.09f, 0.8f));
            // 透明・両面
            mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f); mat.SetFloat("_Cull", 0f);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.SetOverrideTag("RenderType", "Transparent");
            AssetDatabase.CreateAsset(mat, MistMaterialPath);
        }

        // ---------------------------------------------------------------- 共通

        public class BuildContext
        {
            readonly Transform _source;
            readonly Transform _root;
            public Transform Root => _root;

            public BuildContext(Transform source, Transform root)
            {
                _source = source;
                _root = root;
            }

            public Transform Template(string name) => _source.Find(name);

            public GameObject Place(string templateName, string newName, Vector3 localPos, float yaw)
            {
                Transform template = Template(templateName);
                if (template == null)
                {
                    Debug.LogWarning($"[PlainRoomVariantBuilder] テンプレート '{templateName}' が PlainRoom_A にありません。");
                    return new GameObject(newName);
                }

                GameObject go = Object.Instantiate(template.gameObject, _root);
                go.name = newName;
                // 元の PlainRoom_A では柱の近くの松明が隠れている。部品として使うときは必ず表示する。
                go.SetActive(true);
                go.transform.localPosition = localPos;
                go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                go.transform.localScale = template.localScale;
                return go;
            }

            /// <summary>北辺の座標 (t, y, n) と北辺基準の yaw で置き、辺ぶん θ 回す。</summary>
            public GameObject PlaceInSide(string templateName, string newName, float theta, float t, float y, float n, float yaw)
            {
                Quaternion rot = Quaternion.Euler(0f, theta, 0f);
                Vector3 pos = rot * new Vector3(t, y, n);
                return Place(templateName, newName, pos, yaw + theta);
            }
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
