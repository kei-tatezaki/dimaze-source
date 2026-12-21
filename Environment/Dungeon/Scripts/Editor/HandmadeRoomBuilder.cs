using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 手作りの部屋（見せ場のある部屋）を組み立てる（2026-11-09 本人「部屋ごとにしっかり作りこまないとな」）。
    /// 設計: design/ダンジョンの種類と手作りの部屋_設計.md
    ///
    /// いまは「形」の段階（グレーボックス）。骨組みは PlainRoom_A の部品（床・壁・柱・鴨居・トンネル・ソケット）を
    /// そのまま使うので、生成器のつなぎ方（ソケット・使わない出入口の封鎖）は今の部屋と同じに動く。
    /// 中の段（踊り場・回廊・階段）は箱で組む。上面は名前に Floor（NavMesh で歩ける床）、側面は Wall。
    ///
    /// ■ 大広間 GreatHall_A（36m 四方・天井 16m）
    ///   1 階: 出入口 4 つ（2026-11-09 40m 四方へ広げた。南は東寄り・北は西寄り、東西はずらし）
    ///   踊り場: 南西の角に 8×8m・高さ 3.2m。南の壁沿いの階段（10 段・8m）で上がる
    ///   回廊: 西・北・東の壁沿いに奥行き 4m・高さ 6.4m（2 階）。踊り場から西の壁沿いの階段で上がる
    ///         回廊の内側の縁に低い手すり（1m）。回廊の角に太い柱 4 本（下から支える）
    ///   → 回廊から飛び降りると落下攻撃の「高い落下」（3m 以上）になる。踊り場（3.2m）からでも届く
    /// </summary>
    public static partial class HandmadeRoomBuilder
    {
        const string SourcePrefabPath = PlainRoomVariantBuilder.SourcePrefabPath;   // 部品の見本（PlainRoom_A の作り替え前の写し）
        public const string OutputFolder = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Handmade";

        const float Ceil = 16f;           // 天井の高さ
        const float Mezz = 3.2f;          // 踊り場の高さ
        const float Gallery = 6.4f;       // 回廊の高さ
        const float GalleryDepth = 7f;    // 2026-11-09 4m → 7m（ゴロツキ 1 体で塞がっていた。体 1.4×3m・動くのに幅 1.9m）
        const float Slab = 0.4f;
        const float StepRise = 0.32f;
        const float StepRun = 0.8f;
        const float StairWidth = 6f;      // 3m → 6m（同上。敵と主人公がすれ違える）
        const float MezzSize = 12f;       // 踊り場 8m → 12m

        [MenuItem("Tools/Dungeon/Build Handmade Rooms (GreatHall)")]
        public static void BuildMenu()
        {
            string p = BuildGreatHall();
            Debug.Log("[HandmadeRoomBuilder] " + p);
        }

        public static string BuildGreatHall()
        {
            var spec = new PlainRoomVariantBuilder.RoomSpec
            {
                name = "GreatHall_A", width = 40, depth = 40, doors = new[]
                {
                    new PlainRoomVariantBuilder.Door(PlainRoomVariantBuilder.Side.S, -8),   // x = +8（南の壁沿いの階段 A の前を空ける）
                    new PlainRoomVariantBuilder.Door(PlainRoomVariantBuilder.Side.N, -4),
                    new PlainRoomVariantBuilder.Door(PlainRoomVariantBuilder.Side.E, -8),
                    new PlainRoomVariantBuilder.Door(PlainRoomVariantBuilder.Side.W, 8),
                }
            };
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            string basePath = PlainRoomVariantBuilder.Build(source, spec, OutputFolder);
            if (basePath == null)
                return null;

            GameObject root = PrefabUtility.LoadPrefabContents(basePath);
            try
            {
                float half = 20f;
                RaiseShell(root.transform, half);
                Material floorMat = MatOf(root.transform, "Floor_0_0");
                Material wallMat = MatOf(root.transform, "Wall_N_0");
                var inner = new GameObject("Handmade").transform;
                inner.SetParent(root.transform, false);
                BuildGreatHallInterior(inner, half, floorMat, wallMat);
                DressTower(inner);
                AddCeilingCrystal(inner);
                string path = PrefabUtility.SaveAsPrefabAsset(root, basePath) != null ? basePath : null;
                return path;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// 天井を 8m → 16m に上げる。壁の板・柱・角柱は縦に 2 倍、鴨居は上の天井まで伸ばし、天井と梁を上へ移す。
        /// 壁の板を 2 段に重ねず 1 枚を伸ばすのは、生成器が使わない出入口を「隣の壁の板の複製」で埋めるため
        /// （2 段にすると、埋めた所の上半分に穴が空く）。
        /// </summary>
        static void RaiseShell(Transform root, float half, float ceil = Ceil)
        {
            float k = ceil / 8f;
            foreach (Transform t in root)
            {
                string n = t.name;
                if ((n.StartsWith("Ceil_") && !n.StartsWith("Ceil_Corr")) || n.StartsWith("Beam_"))
                    t.localPosition += Vector3.up * (ceil - 8f);
                else if (n.StartsWith("Corner_") || n.StartsWith("Jamb_") || (n.StartsWith("Wall_") && !n.StartsWith("Wall_Corr")))
                    t.localScale = new Vector3(t.localScale.x, t.localScale.y * k, t.localScale.z);
                else if (n.StartsWith("Header_"))
                {
                    // 鴨居（下端 6m）を天井まで伸ばす
                    var r = t.GetComponent<Renderer>();
                    if (r == null) continue;
                    Bounds b = r.bounds;
                    float h = b.size.y;
                    if (h < 0.01f) continue;
                    float want = ceil - b.min.y;
                    float bottom = b.min.y;
                    t.localScale = new Vector3(t.localScale.x, t.localScale.y * (want / h), t.localScale.z);
                    Bounds nb = r.bounds;
                    t.localPosition += Vector3.up * (bottom - nb.min.y);
                }
            }
            var pillars = root.Find("BakedPillars");
            if (pillars != null)
                foreach (Transform p in pillars.GetComponentsInChildren<Transform>(true))
                    if (p != pillars && p.parent == pillars)
                        p.localScale = new Vector3(p.localScale.x, p.localScale.y * k, p.localScale.z);
        }

        static void BuildGreatHallInterior(Transform root, float half, Material floorMat, Material wallMat)
        {
            float wall = half - 0.2f;   // 壁の面

            // ── 踊り場（南西の角 8×8・高さ 3.2）
            float mx0 = -wall, mx1 = -wall + MezzSize, mz0 = -wall, mz1 = -wall + MezzSize;
            Solid(root, "MezzFloor", new Vector3((mx0 + mx1) * 0.5f, Mezz * 0.5f, (mz0 + mz1) * 0.5f), new Vector3(MezzSize, Mezz, MezzSize), floorMat);

            // ── 階段 A: 南の壁沿い。踊り場の東の縁（x = mx1）から東へ下る 10 段
            Stairs(root, "StairA", new Vector3(mx1, 0f, mz0 + StairWidth * 0.5f), Vector3.right, 0f, Mezz, floorMat);

            // ── 回廊（西・北・東の壁沿い。奥行き 4m・高さ 6.4m の板）
            float g0 = wall - GalleryDepth;
            // 西: 階段 B の上端（z = mz1 + 8）から北の壁まで
            float wStart = mz1 + (Gallery - Mezz) / StepRise * StepRun;
            Slabs(root, "GalleryFloor_W", new Vector3(-wall + GalleryDepth * 0.5f, Gallery - Slab * 0.5f, (wStart + wall) * 0.5f),
                new Vector3(GalleryDepth, Slab, wall - wStart), floorMat);
            // 北: 西の回廊から東の回廊まで
            Slabs(root, "GalleryFloor_N", new Vector3(0f, Gallery - Slab * 0.5f, wall - GalleryDepth * 0.5f),
                new Vector3(wall * 2f - GalleryDepth * 2f, Slab, GalleryDepth), floorMat);
            // 東: 北の壁から南へ。南の端は 10m 手前で止める（東の出入口の上を通る）
            float eStart = -wall + 10f;
            Slabs(root, "GalleryFloor_E", new Vector3(wall - GalleryDepth * 0.5f, Gallery - Slab * 0.5f, (eStart + wall) * 0.5f),
                new Vector3(GalleryDepth, Slab, wall - eStart), floorMat);

            // ── 階段 B: 踊り場の北の縁（z = mz1）から西の回廊へ。西の壁沿いに北へ上る 10 段
            Stairs(root, "StairB", new Vector3(-wall + StairWidth * 0.5f, 0f, mz1), Vector3.forward, Mezz, Gallery, floorMat, upward: true);

            // ── 手すり（回廊の内側の縁。1m の低い壁。階段の口は空ける）
            Rail(root, "GalleryWall_RailW", new Vector3(-wall + GalleryDepth, Gallery, wStart), new Vector3(-wall + GalleryDepth, Gallery, g0), wallMat);
            Rail(root, "GalleryWall_RailN", new Vector3(-g0, Gallery, g0), new Vector3(g0, Gallery, g0), wallMat);
            Rail(root, "GalleryWall_RailE", new Vector3(g0, Gallery, g0), new Vector3(g0, Gallery, eStart), wallMat);
            Rail(root, "MezzWall_RailN", new Vector3(mx0 + StairWidth, Mezz, mz1), new Vector3(mx1, Mezz, mz1), wallMat);

            // ── 回廊を支える太い柱（回廊の内側の角と途中）
            float pillar = 1.4f;
            foreach (var p in new[]
            {
                new Vector3(-g0 + pillar * 0.5f, 0f, g0 - pillar * 0.5f), new Vector3(g0 - pillar * 0.5f, 0f, g0 - pillar * 0.5f),
                new Vector3(-g0 + pillar * 0.5f, 0f, 10f), new Vector3(g0 - pillar * 0.5f, 0f, 2f),
                new Vector3(0f, 0f, g0 - pillar * 0.5f), new Vector3(g0 - pillar * 0.5f, 0f, eStart + pillar * 0.5f),
            })
                Solid(root, "HallWall_Pillar", p + Vector3.up * (Gallery - Slab) * 0.5f, new Vector3(pillar, Gallery - Slab, pillar), wallMat);

            // ── 回廊の上の松明（2 階の明かり）
            // 骨組みの松明（1 階）はそのまま。2 階は回廊の奥の壁に、松明の複製を置く
            var torch = root.parent.Find("Torch_N_0");
            if (torch != null)
            {
                int k = 0;
                foreach (var tp in new[]
                {
                    (new Vector3(-8f, Gallery + 2.2f, wall - 0.3f), 180f), (new Vector3(8f, Gallery + 2.2f, wall - 0.3f), 180f),
                    (new Vector3(-wall + 0.3f, Gallery + 2.2f, 4f), 90f), (new Vector3(wall - 0.3f, Gallery + 2.2f, 6f), 270f),
                    (new Vector3(-wall + 0.3f, Mezz + 2.2f, -wall + 4f), 90f),
                })
                {
                    var t = Object.Instantiate(torch.gameObject, root);
                    t.name = "Torch_Upper_" + (k++);
                    t.transform.localPosition = tp.Item1;
                    t.transform.localRotation = Quaternion.Euler(0f, tp.Item2, 0f);
                }
            }

            // ── 箱に埋まった骨組みの松明を外す
            var solids = new List<Bounds>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) solids.Add(r.bounds);
            var torches = new List<Transform>();
            foreach (Transform t in root.parent) if (t.name.StartsWith("Torch_") || t.name.StartsWith("Sconce_Crystal")) torches.Add(t);
            foreach (var t in torches)
            {
                var tr = t.GetComponentInChildren<Renderer>();
                Vector3 p = tr != null ? tr.bounds.center : t.position;
                foreach (var b in solids)
                    if (b.Contains(p)) { Object.DestroyImmediate(t.gameObject); break; }
            }

            // ── 杭の刺さる所（2 階へすぐ上がる近道）。実行時に杭を刺す
            var stakes = new GameObject("StakePoints").AddComponent<HandmadeStakePoints>();
            stakes.transform.SetParent(root, false);
            foreach (var sp in new[] { new Vector3(0f, Gallery + 1.55f, wall), new Vector3(wall, Gallery + 1.55f, 12f), new Vector3(-wall, Mezz + 1.55f, -10f) })
            {
                var m = new GameObject("StakePoint").transform;
                m.SetParent(stakes.transform, false);
                m.localPosition = sp;
                Vector3 inward = -new Vector3(Mathf.Abs(sp.x) > 17f ? Mathf.Sign(sp.x) : 0f, 0f, Mathf.Abs(sp.z) > 17f ? Mathf.Sign(sp.z) : 0f);
                m.localRotation = Quaternion.LookRotation(inward);
            }
        }

        // ── ① 古い塔の飾り（Tripo の部品）──────────────
        const string ArtRoot = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/";

        static GameObject Art(string name) => AssetDatabase.LoadAssetAtPath<GameObject>(ArtRoot + name + "/" + name + ".prefab");

        /// <summary>
        /// 箱の形の上に Tripo の部品をかぶせる。
        ///   階段: 段の箱は見えなくして（名前に Floor があるので NavMesh を焼くときだけ表示されて歩ける床になる）、石の階段のモデルをかぶせる。
        ///         モデルは NavMesh から外す（段の上に重なる「歩けない」物は、段を歩けなくしてしまう）
        ///   柱・手すり: 箱を一回り小さくしてモデルの中に隠す（箱は当たり判定と NavMesh の穴のまま）
        ///   真ん中: 崩れたアーチを 1 つ（目印。上に飛び乗れる）
        /// </summary>
        static void DressTower(Transform inner)
        {
            var dress = new GameObject("TowerDress").transform;
            dress.SetParent(inner, false);

            DressStructure(inner, dress);
            var archArt = Art("Tower_RuinedArch");

            // 古い旗（2 階の回廊より上の壁。北の壁と南の壁）。布なので当たりは消す
            var bannerArt = Art("Tower_Banner");
            if (bannerArt != null)
            {
                float wl = 19.5f - 0.3f;   // 壁の板の面は 19.5m（板の真ん中 19.75・厚み 0.5）
                int bi = 0;
                foreach (var bp in new[] { new Vector4(-12f, 0f, wl, 0f), new Vector4(0f, 0f, wl, 0f), new Vector4(12f, 0f, wl, 0f), new Vector4(-14f, 0f, -wl, 180f), new Vector4(15f, 0f, -wl, 180f) })
                {
                    var bgo = Inst(bannerArt, dress, "Tower_Banner_" + (bi++));
                    Vector3 bs = ModelSize(bgo);
                    float bk = 6.5f / Mathf.Max(0.01f, bs.y);
                    FitBox(bgo, new Vector3(bp.x, 8.6f, bp.z), Quaternion.Euler(0f, bp.w, 0f), bs * bk);
                    foreach (var col in bgo.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                }
            }

            // 崩れた石の山（1 階の床。出入口から真ん中への通り道は空ける）
            var rubbleArt = Art("Tower_Rubble");
            if (rubbleArt != null)
            {
                int ri = 0;
                foreach (var rp in new[] { new Vector4(14.5f, 0f, -14.5f, 30f), new Vector4(9f, 0f, 14f, 160f), new Vector4(-5f, 0f, -10f, 75f) })
                {
                    var rgo = Inst(rubbleArt, dress, "Tower_Rubble_" + (ri++));
                    Vector3 rs = ModelSize(rgo);
                    float rk = 3.6f / Mathf.Max(0.01f, rs.x);
                    FitBox(rgo, new Vector3(rp.x, 0f, rp.z), Quaternion.Euler(0f, rp.w, 0f), rs * rk);
                }
            }

            // 真ん中の崩れたアーチ（南北の通り道を空けて、少し東寄りに東西向きで立てる）
            if (archArt != null)
            {
                // 縦横比はそのまま（幅 6.5m）。口は南北に向けて、南の出入口から見て正面にくぐれる。
                // モデルの足もとの草の板は床の下へ沈めて隠す
                var arch = Inst(archArt, dress, "Tower_CenterArch");
                Vector3 ms = ModelSize(arch);
                float ak = 6.5f / Mathf.Max(0.01f, ms.x);
                FitBox(arch, new Vector3(3f, -0.18f, -2f), Quaternion.identity, ms * ak);
            }
        }

        /// <summary>段・柱（HallWall_Pillar）・手すり（名前に _Rail）に Tripo の部品をかぶせる（部屋の形を問わず使う）。</summary>
        static void DressStructure(Transform inner, Transform dress)
        {
            var stairsArt = Art("Tower_Stairs");
            var colArt = Art("Tower_CrackedColumn");
            var railArt = Art("Tower_Balustrade");
            var archArt = Art("Tower_RuinedArch");

            // 階段
            foreach (Transform st in inner)
            {
                if (!st.name.StartsWith("Stair")) continue;
                var steps = new List<Renderer>();
                foreach (var r in st.GetComponentsInChildren<Renderer>()) steps.Add(r);
                if (steps.Count == 0 || stairsArt == null) continue;
                Bounds b = steps[0].bounds;
                foreach (var r in steps) b.Encapsulate(r.bounds);
                foreach (var r in steps) r.enabled = false;
                // 上る向き: 一番高い段の方
                Renderer hi = steps[0];
                foreach (var r in steps) if (r.bounds.max.y > hi.bounds.max.y) hi = r;
                Vector3 up = hi.bounds.center - b.center; up.y = 0f;
                up = Mathf.Abs(up.x) > Mathf.Abs(up.z) ? new Vector3(Mathf.Sign(up.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(up.z));
                float len = Mathf.Abs(up.x) > 0.5f ? b.size.x : b.size.z;
                float wid = Mathf.Abs(up.x) > 0.5f ? b.size.z : b.size.x;
                float top = b.max.y;
                PlaceStairArt(dress, stairsArt, new Vector3(b.center.x, b.min.y, b.center.z), up, len, wid, top - b.min.y, st.name);   // 穴の底や宙に浮いた段にも合わせる（下端から）
            }
            // 段の面の高さで合わせ直す・土台・歩く面（2026-11-10 HandmadeRoomBuilder.StairFit.cs）
            FitStairArtToSurface(inner.root, inner, dress, FindStairWallMat(inner.root));

            // 柱
            foreach (Transform t in inner)
            {
                if (t.name != "HallWall_Pillar" || colArt == null) continue;
                Vector3 s0 = t.localScale;
                var c = Inst(colArt, dress, "Tower_Column");
                // 細長く伸ばしすぎない（モデルは幅:高さ = 1:2。柱は 6m なので幅 2.2m で縦の伸びを 1.4 倍に抑える）
                FitBox(c, new Vector3(t.localPosition.x, 0f, t.localPosition.z), Quaternion.identity, new Vector3(2.2f, s0.y, 2.2f));
                t.localScale = new Vector3(s0.x * 0.8f, s0.y, s0.z * 0.8f);
            }

            // 手すり（3m ごとに並べる）
            foreach (Transform t in inner)
            {
                if (!t.name.Contains("_Rail") || railArt == null) continue;
                float len = t.localScale.z;
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 4f));   // 2026-11-09 3m → 4m ごと（1 個 3 千ポリゴン。6m だと伸びて板に見えた）
                float seg = len / n;
                Vector3 dir = t.localRotation * Vector3.forward;
                Vector3 a = t.localPosition - dir * (len * 0.5f) - Vector3.up * 0.5f;
                for (int i = 0; i < n; i++)
                {
                    var r = Inst(railArt, dress, "Tower_Rail");
                    Quaternion q = Quaternion.LookRotation(Vector3.Cross(Vector3.up, dir));   // モデルの長い辺（x）を手すりの向きへ
                    FitBox(r, a + dir * (seg * (i + 0.5f)), q, new Vector3(seg + 0.05f, 1.05f, 0.5f));
                }
                t.localScale = new Vector3(0.25f, 0.9f, len);
            }

        }

        /// <summary>
        /// 天井の真ん中に吊るした光る結晶（2026-11-09 本人「中心の天井に光る crystal を置けば明るくできるんじゃない？」）。
        /// 36m 四方・天井 16m の大広間は壁の松明（届くのは 10m）だけでは真ん中と 2 階が暗い。
        /// 結晶の中に強い点光源を 1 つ（影なし・届く距離 40m）。結晶のモデルは光る材質（Emission）。
        /// 見た目だけなので当たり判定と NavMesh からは外す。
        /// </summary>
        static void AddCeilingCrystal(Transform inner, float ceil = Ceil, Vector3? at = null, float intensity = 200f, Color? color = null, float hang = 5f)
        {
            var holder = new GameObject("CeilingCrystal").transform;
            holder.SetParent(inner, false);
            holder.localPosition = new Vector3(at.HasValue ? at.Value.x : 0f, ceil, at.HasValue ? at.Value.z : 0f);
            var art = Art("Hall_Crystal");
            if (art != null)
            {
                var c = Inst(art, holder, "Crystal");
                Vector3 ms = ModelSize(c);
                float k = hang / Mathf.Max(0.01f, ms.y);
                // 根元が天井に付くように、底ではなく上端を天井へ（底の中央を -hang に置く）
                FitBox(c, new Vector3(0f, -hang, 0f), Quaternion.identity, ms * k);
                foreach (var col in c.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                var mod = c.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
                mod.ignoreFromBuild = true; mod.applyToChildren = true;
            }
            var lg = new GameObject("CrystalLight");
            lg.transform.SetParent(holder, false);
            lg.transform.localPosition = new Vector3(0f, -hang * 0.7f, 0f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color ?? new Color(0.72f, 0.88f, 1f);
            l.range = 40f;
            // URP の点光源は距離の 2 乗で弱まる。床まで 12m・2 階の回廊まで 17m・角まで 25m 届かせるには 200 ほど要る（9 ではほぼ見えなかった）
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            lg.AddComponent<HallCrystalGlow>();

            // かすかなうなり音（近くだけ鳴る。松明の代わりに「音が途切れない」役。2026-11-09）
            var src = lg.AddComponent<AudioSource>();
            src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Project/RogueAI/Audio/Ambience/Dungeon/Props/Amb_Crystal_Hum_Loop.wav");
            src.loop = true; src.playOnAwake = false; src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 3f; src.maxDistance = 16f; src.dopplerLevel = 0f; src.pitch = 0.8f;
            var loop = lg.AddComponent<AmbientPropLoop>();
            var so = new SerializedObject(loop);
            so.FindProperty("volume").floatValue = 0.3f;
            so.FindProperty("flicker").floatValue = 0.12f;
            so.FindProperty("flickerSpeed").floatValue = 0.3f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static GameObject Inst(GameObject prefab, Transform parent, string name)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            return go;
        }

        /// <summary>モデルの見た目の大きさ（根の座標・伸ばす前）。</summary>
        static Vector3 ModelSize(GameObject go)
        {
            var keep = go.transform.localScale; var keepR = go.transform.localRotation;
            go.transform.localScale = Vector3.one; go.transform.localRotation = Quaternion.identity;
            Bounds lb = new Bounds(); bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var lp = go.transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { lb = new Bounds(lp, Vector3.zero); any = true; } else lb.Encapsulate(lp);
                }
            }
            go.transform.localScale = keep; go.transform.localRotation = keepR;
            return any ? lb.size : Vector3.one;
        }

        /// <summary>モデルの見た目の箱（ローカル）が size になるよう縦横別に伸ばし、底の中央を pos に置く。</summary>
        static void FitBox(GameObject go, Vector3 pos, Quaternion rot, Vector3 size)
        {
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            Bounds lb = new Bounds();
            bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                // 子の変換（Tripo のモデルは中の子が X に -90° 回って立っている）を含めて、箱の 8 隅を根の座標へ移して囲む
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var lp = go.transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { lb = new Bounds(lp, Vector3.zero); any = true; } else lb.Encapsulate(lp);
                }
            }
            if (!any) return;
            Vector3 k = new Vector3(size.x / Mathf.Max(0.01f, lb.size.x), size.y / Mathf.Max(0.01f, lb.size.y), size.z / Mathf.Max(0.01f, lb.size.z));
            go.transform.localScale = k;
            go.transform.localRotation = rot;
            Vector3 bottomCenter = Vector3.Scale(new Vector3(lb.center.x, lb.min.y, lb.center.z), k);
            go.transform.localPosition = pos - rot * bottomCenter;
        }

        /// <summary>石の階段のモデルを、上る向き up・長さ len・幅 wid・上端の高さ top に合わせる（モデルの高い端を up へ向ける）。</summary>
        static void PlaceStairArt(Transform parent, GameObject art, Vector3 baseCenter, Vector3 up, float len, float wid, float top, string tag)
        {
            var go = Inst(art, parent, "Tower_Stairs_" + tag);
            // モデルの長い向き（z）のどちらの端が高いか、頂点で調べる
            float hiSign = 1f;
            var mf = go.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable)
            {
                // 頂点を根の座標（Y が上・Z が長い向き）に直してから比べる
                go.transform.localRotation = Quaternion.identity;
                var v = mf.sharedMesh.vertices;
                var pts = new List<Vector3>(v.Length);
                float cz = 0f;
                foreach (var p in v) { var q = go.transform.InverseTransformPoint(mf.transform.TransformPoint(p)); pts.Add(q); cz += q.z; }
                cz /= Mathf.Max(1, pts.Count);
                float sumP = 0f, sumN = 0f; int nP = 0, nN = 0;
                foreach (var q in pts) { if (q.z > cz) { sumP += q.y; nP++; } else { sumN += q.y; nN++; } }
                hiSign = (nP > 0 ? sumP / nP : 0f) >= (nN > 0 ? sumN / nN : 0f) ? 1f : -1f;
            }
            Quaternion rot = Quaternion.LookRotation(up * hiSign);
            FitBox(go, baseCenter, rot, new Vector3(wid, top, len));
            // NavMesh から外す（段の箱が歩ける床）
            var mod = go.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            mod.ignoreFromBuild = true;
            mod.applyToChildren = true;
            // 見た目だけ。当たり判定は段の見えない坂
            foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        }

        // ── 部品 ──────────────

        static Material MatOf(Transform root, string childName)
        {
            var t = root.Find(childName);
            var r = t != null ? t.GetComponent<Renderer>() : null;
            return r != null ? r.sharedMaterial : null;
        }

        static GameObject Solid(Transform root, string name, Vector3 center, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.NavigationStatic);
            return go;
        }

        static void Slabs(Transform root, string name, Vector3 center, Vector3 size, Material mat) => Solid(root, name, center, size, mat);

        /// <summary>
        /// 階段。start は始まりの縁の中央（upward=false: 上の端＝高さ y1、dir へ進むほど下がる／upward=true: 下の端＝高さ y0、dir へ進むほど上がる）。
        /// 長さは段の数 × 0.8m。各段は床から立つ箱（名前に Floor＝NavMesh で歩ける。段差 0.32m は敵の登れる 0.75m 以内）。
        /// 主人公がつまずかないよう、段の当たり判定は消して、見えない坂の当たり判定を 1 枚かぶせる。
        /// </summary>
        static float Stairs(Transform root, string name, Vector3 start, Vector3 dir, float y0, float y1, Material mat, bool upward = false)
        {
            var holder = new GameObject(name).transform;
            holder.SetParent(root, false);
            float rise = y1 - y0;
            int n = Mathf.RoundToInt(rise / StepRise);
            float run = n * StepRun;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            int count = upward ? n : n - 1;   // 下りは最後の段が床そのもの
            for (int i = 0; i < count; i++)
            {
                float top = upward ? y0 + rise * (i + 1) / n : y1 - rise * (i + 1) / n;
                Vector3 c = start + dir * ((i + 0.5f) * StepRun);
                c.y = top * 0.5f;
                Vector3 sz = new Vector3(Mathf.Abs(side.x) * StairWidth + Mathf.Abs(dir.x) * StepRun, top,
                                         Mathf.Abs(side.z) * StairWidth + Mathf.Abs(dir.z) * StepRun);
                var step = Solid(holder, name + "Floor_Step" + i, c, sz, mat);
                Object.DestroyImmediate(step.GetComponent<Collider>());
            }
            var ramp = new GameObject(name + "_RampCollider");
            ramp.transform.SetParent(holder, false);
            var box = ramp.AddComponent<BoxCollider>();
            float slant = Mathf.Sqrt(run * run + rise * rise);
            float ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            Vector3 mid = start + dir * (run * 0.5f) + Vector3.up * ((y0 + y1) * 0.5f);
            Quaternion q = Quaternion.LookRotation(dir) * Quaternion.Euler(upward ? -ang : ang, 0f, 0f);
            ramp.transform.localRotation = q;
            ramp.transform.localPosition = mid - (q * Vector3.up) * 0.2f;
            box.size = new Vector3(StairWidth, 0.4f, slant);
            return run;
        }

        static void Rail(Transform root, string name, Vector3 a, Vector3 b, Material mat)
        {
            Vector3 d = b - a; d.y = 0f;
            float len = d.magnitude;
            if (len < 0.1f) return;
            var go = Solid(root, name, (a + b) * 0.5f + Vector3.up * 0.5f, new Vector3(0.35f, 1f, len), mat);
            go.transform.localRotation = Quaternion.LookRotation(d.normalized);
        }
    }
}
