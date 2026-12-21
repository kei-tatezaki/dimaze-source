using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Door = DungeonGen.PlainRoomVariantBuilder.Door;
using Side = DungeonGen.PlainRoomVariantBuilder.Side;

namespace DungeonGen
{
    /// <summary>
    /// コンセプト画に寄せた作り直し（2026-11-09 本人「小物を置いただけ感強くない？」「コンセプトアートとは全然違くない？」→「どっちも直していいよ」）。
    /// 直し方: 小物を散らすのではなく、骨組み（深さ・高さ・アーチ・柱）から作り、見せ場の物（シャンデリア・巨大な像）に光を集める。
    ///
    ///   A 崩れた吹き抜け v2: 穴を 2 層（10.4m）に。穴の壁は上下 2 段のアーチの回廊。途中に幅 3m の段（-5.2m）、階段で段へ・底へ。
    ///      穴を渡る橋（下に橋脚）。穴の上に結晶のシャンデリア。周りの床に台付きの火鉢・壁のくぼみの像・割れた巨大な頭・長い旗・高い柱。
    ///   E 棺の身廊 v2: 天井 20m・奥行き 48m の細長い身廊。両側に高い柱の列、その外の壁は頭蓋骨の棚で埋める。
    ///      通路の両側に浮き彫りの台座に乗った棺（蓋がずれている）。奥の 6 段の壇に岩に跪いて手を伸ばす 12m の像、段はろうそくで埋める。
    ///      像の上に天窓（冷たい光の柱）。床を這う霧。床は濡れて光る。
    /// </summary>
    public static partial class HandmadeRoomBuilder
    {
        // ════════════════════════════════════════════════
        // A v2
        // ════════════════════════════════════════════════
        public static string BuildAtriumV2()
        {
            return BuildConcept("Tower_CollapsedAtrium", 40, 40, new[]
            {
                new Door(Side.N, 4), new Door(Side.E, 8), new Door(Side.S, -8), new Door(Side.W, -12),
            }, 18f, false, c =>
            {
                const float h = 12f, depth = 10.4f, mid = -5.2f, band = 4.6f;   // 2026-11-10 本人「部屋の中の通路は最低でもごろつきが二体スポーンできる広さ」→ 通り道 4.4m 以上に広げた（段 3→4.6m・橋 4→5.6m・下の階段 3→4.6m）
                float inner = h - 0.5f;          // 穴の壁の面
                float front = inner - band;      // 段の縁（下の段の壁の面）
                Pit(c, -h, h, -h, h, depth);
                // 途中の段（-5.2m・幅 3m・4 方）
                Solid(c.inner, "PitLedgeFloor_N", new Vector3(0f, (mid - depth) * 0.5f, (inner + front) * 0.5f), new Vector3(inner * 2f, depth + mid, band), c.floor);
                Solid(c.inner, "PitLedgeFloor_S", new Vector3(0f, (mid - depth) * 0.5f, -(inner + front) * 0.5f), new Vector3(inner * 2f, depth + mid, band), c.floor);
                Solid(c.inner, "PitLedgeFloor_E", new Vector3((inner + front) * 0.5f, (mid - depth) * 0.5f, 0f), new Vector3(band, depth + mid, front * 2f), c.floor);
                Solid(c.inner, "PitLedgeFloor_W", new Vector3(-(inner + front) * 0.5f, (mid - depth) * 0.5f, 0f), new Vector3(band, depth + mid, front * 2f), c.floor);
                // 階段: 床（南西）→ 段（西の段の上を北から南へ上がる）／段（南）→ 底（東の段の縁に沿って北へ下りる）
                Flight(c.inner, "StairPitUpper", new Vector3(-(inner + front) * 0.5f, 0f, -inner + 16f * StepRun), Vector3.back, mid, 0f, band, c.floor, mid);
                Flight(c.inner, "StairPitLower", new Vector3(front - 2.3f, 0f, -front + 16f * StepRun), Vector3.back, -depth, mid, 4.6f, c.floor, -depth);
                // 橋（南北・幅 4・厚み 1）と橋脚
                Solid(c.inner, "BridgeFloor", new Vector3(0f, -0.5f, 0f), new Vector3(5.6f, 1f, h * 2f), c.floor);
                Solid(c.inner, "PitWall_Pier", new Vector3(0f, (-depth - 1f) * 0.5f, 0f), new Vector3(2.6f, depth - 1f, 2.6f), c.wall);
                Rail(c.inner, "BridgeWall_RailW", new Vector3(-2.6f, 0f, -h), new Vector3(-2.6f, 0f, h), c.wall);
                Rail(c.inner, "BridgeWall_RailE", new Vector3(2.6f, 0f, -h), new Vector3(2.6f, 0f, h), c.wall);
                // 穴の縁の手すり（橋のたもと・階段の口を空ける）
                Rail(c.inner, "PitWall_RailS1", new Vector3(-front, 0f, -h), new Vector3(-2.8f, 0f, -h), c.wall);
                Rail(c.inner, "PitWall_RailS2", new Vector3(2.8f, 0f, -h), new Vector3(h, 0f, -h), c.wall);
                Rail(c.inner, "PitWall_RailN1", new Vector3(-h, 0f, h), new Vector3(-2.8f, 0f, h), c.wall);
                Rail(c.inner, "PitWall_RailN2", new Vector3(2.8f, 0f, h), new Vector3(h, 0f, h), c.wall);
                Rail(c.inner, "PitWall_RailE", new Vector3(h, 0f, -h), new Vector3(h, 0f, h), c.wall);
                Rail(c.inner, "PitWall_RailW", new Vector3(-h, 0f, -h + 0.5f), new Vector3(-h, 0f, h), c.wall);
                // 段の縁の手すり（下の階段の口を空ける）
                Rail(c.inner, "LedgeWall_RailN", new Vector3(-front, mid, front), new Vector3(front, mid, front), c.wall);
                Rail(c.inner, "LedgeWall_RailW", new Vector3(-front, mid, -front), new Vector3(-front, mid, front), c.wall);
                Rail(c.inner, "LedgeWall_RailE", new Vector3(front, mid, -front + 0.5f), new Vector3(front, mid, front), c.wall);
                Rail(c.inner, "LedgeWall_RailS", new Vector3(-front, mid, -front), new Vector3(front - 4.8f, mid, -front), c.wall);

                // 穴の壁のアーチの回廊（上の段: 穴の壁の面／下の段: 段の縁の面）。見た目だけ
                for (int s = 0; s < 4; s++)
                {
                    float yaw = s * 90f;   // 0 = 北の壁（内向き -Z）… 回して 4 方
                    for (int k = -1; k <= 1; k++)
                    {
                        float t = k * 7.3f;
                        if (!(s == 3 && k <= 0))   // 西の上の段の南半分は階段
                            WallModule(c, "Tower_ArcadeWall", yaw, t, inner, mid, new Vector3(7f, 5f, 0.5f));
                        float t2 = k * 5.4f;
                        WallModule(c, "Tower_ArcadeWall", yaw, t2, front, -depth, new Vector3(5.2f, 5.0f, 0.7f));
                    }
                }
                // 穴の中の明かり（下の回廊の奥の火と、底の青白い光）
                foreach (var p in new[] { new Vector3(-7f, -8.6f, -7f), new Vector3(7f, -8.6f, 7f), new Vector3(-7f, -8.6f, 7f), new Vector3(7f, -3.4f, -10f), new Vector3(-10f, -3.4f, 4f), new Vector3(10f, -3.4f, 6f) })
                    PointLight(c, "ArcadeFire", p, Warm, 10f, 8f);
                PointLight(c, "PitBottomGlow", new Vector3(0f, -8f, 0f), new Color(0.5f, 0.75f, 1f), 40f, 18f);
                Prop(c, "Tower_Rubble", new Vector3(-4f, -depth, -4.5f), 40f, 3.2f);
                Prop(c, "Tower_Rubble", new Vector3(4.5f, -depth, 5f), 200f, 2.8f);
                LayDown(c, "Tower_CrackedColumn", new Vector3(-4f, -depth, 4f), 25f, 6f, 1.6f);

                // 北の回廊（6.4m）と西の壁沿いの階段（前と同じ）
                float g = 6.4f, gz0 = c.fz - 3.6f;   // 2026-11-10 幅 4.4m: 回廊を 6→3.6m にして柱を壁へ寄せる（穴の手すりとの間 2.2→4.6m）
                Solid(c.inner, "GalleryFloor_N", new Vector3(0f, g - 0.2f, (gz0 + c.fz) * 0.5f), new Vector3(c.fx * 2f, 0.4f, 3.6f), c.floor);
                Flight(c.inner, "StairGallery", new Vector3(-c.fx + 1.75f, 0f, gz0 - 16f), Vector3.forward, 0f, g, 3.5f, c.floor, 0f);   // 2026-11-10 幅 4.4m: 壁ぎわ 3.5m（横の床 3→4.5m）
                Rail(c.inner, "GalleryWall_RailN", new Vector3(-c.fx + 4f, g, gz0), new Vector3(c.fx, g, gz0), c.wall);
                foreach (float x in new[] { -6f, 2f, 10f })
                    Pillar(c, new Vector3(x, 0f, gz0 + 1.5f), g - 0.4f);

                // 天井まで届く柱（穴の 4 隅の外）
                foreach (var p in new[] { new Vector3(-18.6f, 0f, -18.6f), new Vector3(18.6f, 0f, -18.6f), new Vector3(18.6f, 0f, 12f) })   // 2026-11-10 幅 4.4m: 壁ぎわへ（手すりとの間 2.1m だった）
                    TallColumn(c, p, c.ceil, 2.4f);
                // 壁のくぼみの像
                WallModule(c, "Tower_StatueNiche", 0f, -12f, c.fz, 0f, new Vector3(4.5f, 5.8f, 1.6f), true);    // 北（回廊の下）x = -12
                WallModule(c, "Tower_StatueNiche", 180f, 8f, c.fz, 0f, new Vector3(4.5f, 7f, 1.6f), true);      // 南 x = -8（南の出入口は x = 3〜13）
                WallModule(c, "Tower_StatueNiche", 90f, -6f, c.fx, 0f, new Vector3(4.5f, 7f, 1.6f), true);      // 東 z = 6（東の出入口は z = -13〜-3）
                // 長い旗
                foreach (var b in new[] { (0f, 12f, c.fz, 11f), (0f, -2f, c.fz, 11f), (180f, 12f, c.fz, 9f), (90f, -12f, c.fx, 9f), (90f, 14f, c.fx, 9f), (270f, 12f, c.fx, 9f) })
                    TallBanner(c, b.Item1, b.Item2, b.Item3, b.Item4, 7f);
                // 台付きの火鉢（穴の周り）
                foreach (var p in new[] { new Vector3(18.6f, 0f, -1f), new Vector3(-6f, 0f, -18.6f), new Vector3(-6f, 0f, 18.6f), new Vector3(6f, 0f, 18.6f) })   // 2026-11-10 幅 4.4m: 火鉢は壁ぎわ
                {
                    Prop(c, "Tower_Brazier", p, 0f, 0f, 1.7f);
                    PointLight(c, "BrazierFire", p + Vector3.up * 2.2f, new Color(1f, 0.6f, 0.3f), 16f, 11f);
                }
                // 割れた巨大な頭と崩れ（南西の角）
                Prop(c, "Tower_StatueHead", new Vector3(18f, 0f, 18f), 215f, 3.2f);   // 北東の角（回廊の下）
                // 結晶のシャンデリア（穴の真上）
                Chandelier(c, new Vector3(0f, c.ceil, 0f), 9f, 6.5f);

                AddStake(c, new Vector3(inner, mid + 2.6f, 4f), Vector3.left);
                AddStake(c, new Vector3(-front, -depth + 2.8f, -2f), Vector3.right);
                AddStake(c, new Vector3(6f, g + 1.55f, c.fz), Vector3.back);
                Reward(c, new Vector3(0f, -depth, -6f));
            });
        }

        // ════════════════════════════════════════════════
        // E v2
        // ════════════════════════════════════════════════
        public static string BuildSarcophagusNaveV2()
        {
            return BuildConcept("Crypt_SarcophagusNave", 36, 48, new[]   // 2026-11-10 本人「部屋の中の通路は最低でもごろつきが二体スポーンできる広さ」→ 通り道 4.4m 以上に広げた（幅 24→32m、柱 ±7.5→±9、棺 ±4.6→±3.6、頭蓋骨の棚を薄く）
            {
                new Door(Side.S, 0), new Door(Side.E, 18), new Door(Side.W, -18),
            }, 20f, true, c =>
            {
                // 柱の列（x = ±9）
                foreach (float z in new[] { -15f, -9f, -3f, 3f, 9f })
                    foreach (float x in new[] { -10.5f, 10.5f })
                        TallColumn(c, new Vector3(x, 0f, z), c.ceil, 2.2f, "Gothic_Column");   // 2026-11-10 幅 4.4m: 幅 32→36・柱 ±9→±10.5（台座との間 3.5→5m・壁との間 5m）
                // 壁の頭蓋骨の棚（柱の間・両側）
                foreach (float z in new[] { -9f, -3f, 3f, 9f, 15f })
                {
                    WallModule(c, "Crypt_SkullShelf", 90f, -z, c.fx, 0f, new Vector3(5.2f, 8.5f, 0.8f));    // 東の壁: t = -z
                    WallModule(c, "Crypt_SkullShelf", 270f, z, c.fx, 0f, new Vector3(5.2f, 8.5f, 0.8f));    // 西の壁: t = z
                }
                // 長い旗（柱の上の方・通路向き）
                foreach (float z in new[] { -12f, 0f, 6f })
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        var go = Prop(c, "Crypt_BannerTall", new Vector3(sx * 9.5f, 8.5f, z), sx < 0 ? 90f : 270f, 0f, 8.5f, false);
                    }
                // 浮き彫りの台座に乗った棺（通路の両側）と、起き上がる骸骨の出る所
                foreach (float z in new[] { -12f, -6f, 0f, 6f })
                    foreach (float x in new[] { -3.6f, 3.6f })
                    {
                        // 台座（1.3m・霊廟の壁の材質）の上に棺。Tripo の「台座付きの棺」は縦に立った形で出てきたので使わない
                        Solid(c.inner, "PlinthWall", new Vector3(x, 0.65f, z), new Vector3(1.9f, 1.3f, 3.9f), c.wall);
                        Solid(c.inner, "PlinthWall_Cap", new Vector3(x, 1.36f, z), new Vector3(2.2f, 0.14f, 4.2f), c.wall);
                        PropAlong(c, "Crypt_Sarcophagus", new Vector3(x, 1.43f, z), Vector3.forward, 3.5f);
                        SpawnPoint(c, new Vector3(x * 0.6f, 0f, z + 2.2f));
                        Prop(c, "Crypt_CandleCluster", new Vector3(x > 0 ? 5.6f : -5.6f, 0f, z - 1.2f), (z * 37f) % 360f, 0.9f, 0f, false);
                    }
                foreach (float z in new[] { -12f, 0f })
                    foreach (float x in new[] { -5.6f, 5.6f })
                        PointLight(c, "AisleCandle", new Vector3(x, 1.1f, z - 1.2f), Warm, 7f, 7f);

                // 奥の壇（6 段・1.92m）と岩に跪く像
                float dz = c.fz - 11f, dh = 1.92f;
                Dais(c, -8f, 8f, dz, c.fz, dh, 7f);
                Prop(c, "Crypt_ClimberOnRock", new Vector3(0f, dh, c.fz - 5f), 180f, 0f, 12f);
                // 段と壇をろうそくで埋める
                foreach (var p in new[] { new Vector3(-2.6f, dh, dz + 1.4f), new Vector3(2.6f, dh, dz + 1.4f), new Vector3(-5.5f, dh, dz + 2.5f), new Vector3(5.5f, dh, dz + 2.5f),
                                          new Vector3(-3.9f, 0f, 9.6f), new Vector3(3.9f, 0f, 9.6f), new Vector3(-6.2f, dh, c.fz - 3f), new Vector3(6.2f, dh, c.fz - 3f) })
                    Prop(c, "Crypt_CandleCluster", p, p.x * 41f, 1.3f, 0f, false);
                foreach (var p in new[] { new Vector3(-3f, dh + 1.2f, dz + 1.6f), new Vector3(3f, dh + 1.2f, dz + 1.6f), new Vector3(0f, 1.4f, dz - 3f), new Vector3(-5.5f, dh + 1.2f, c.fz - 3f), new Vector3(5.5f, dh + 1.2f, c.fz - 3f) })
                    PointLight(c, "DaisCandles", p, Warm, 12f, 9f);

                // 天窓（像の上 8×8）と冷たい光
                CutCeil(c, -4f, 4f, c.fz - 9.5f, c.fz - 1.5f);
                float sz0 = c.fz - 9.5f, sz1 = c.fz - 1.5f;
                foreach (var w in new[] { ("N", new Vector3(0f, 0f, sz1 + 0.25f), new Vector3(9f, 0f, 0.5f)), ("S", new Vector3(0f, 0f, sz0 - 0.25f), new Vector3(9f, 0f, 0.5f)),
                                          ("E", new Vector3(4.25f, 0f, (sz0 + sz1) * 0.5f), new Vector3(0.5f, 0f, 9f)), ("W", new Vector3(-4.25f, 0f, (sz0 + sz1) * 0.5f), new Vector3(0.5f, 0f, 9f)) })
                    IgnoreNav(Solid(c.inner, "SkyWell_" + w.Item1, w.Item2 + Vector3.up * (c.ceil + 3f), w.Item3 + Vector3.up * 6f, c.wall));
                var sky = Solid(c.inner, "SkyWell_Moon", new Vector3(0f, c.ceil + 6f, (sz0 + sz1) * 0.5f), new Vector3(9f, 0.2f, 9f), EnsureSkyMaterial());
                IgnoreNav(sky);
                var moon = new GameObject("MoonLight");
                moon.transform.SetParent(c.inner, false);
                moon.transform.localPosition = new Vector3(0f, c.ceil + 4f, (sz0 + sz1) * 0.5f - 1.5f);
                moon.transform.localRotation = Quaternion.Euler(78f, 0f, 0f);
                var ml = moon.AddComponent<Light>();
                ml.type = LightType.Spot; ml.color = new Color(0.62f, 0.78f, 1f); ml.spotAngle = 44f; ml.range = 32f; ml.intensity = 320f; ml.shadows = LightShadows.None;
                LightShaft(c, new Vector3(0f, dh, c.fz - 5.5f), 3.6f, new Color(0.6f, 0.8f, 1f));

                // 床を這う霧・冷たい全体の明かり
                GroundFog(c, new Vector3(0f, 0.3f, -2f), new Vector2(20f, 40f));
                GroundFog(c, new Vector3(0f, 0.75f, -1f), new Vector2(18f, 38f));
                PointLight(c, "NaveCold", new Vector3(0f, 12f, -6f), new Color(0.5f, 0.65f, 0.9f), 45f, 30f);
                PointLight(c, "NaveColdFront", new Vector3(0f, 6f, -18f), new Color(0.5f, 0.65f, 0.9f), 18f, 16f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(-8f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(8f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Reward(c, new Vector3(0f, dh, dz + 3f));
            });
        }

        // ── 部品 ──────────────

        /// <summary>
        /// 壁ぎわの大きな部品（アーチ・くぼみ・棚）。yaw は「どの壁か」: 0 = 北（+Z の壁、内向き -Z）, 90 = 東, 180 = 南, 270 = 西。
        /// t は壁に沿う座標（北の壁なら x）、wallN は部屋の中心から壁の面までの距離、y は底の高さ。size は（幅・高さ・奥行き）にぴったり伸ばす。
        /// Tripo の部品は前が +Z なので、内向きにする向き = yaw + 180。
        /// </summary>
        static GameObject WallModule(Ctx c, string art, float yaw, float t, float wallN, float y, Vector3 size, bool keepCollider = false)
        {
            var a = Art(art);
            if (a == null) { Debug.LogWarning("[HandmadeRoomBuilder] 部品がまだ無い: " + art); return null; }
            var go = Inst(a, c.dress, art);
            Quaternion side = Quaternion.Euler(0f, yaw, 0f);
            Vector3 pos = side * new Vector3(t, 0f, wallN - size.z * 0.5f);
            pos.y = y;
            FitBox(go, pos, Quaternion.Euler(0f, yaw + 180f, 0f), size);
            if (!keepCollider)
            {
                foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                IgnoreNav(go);
            }
            return go;
        }

        /// <summary>天井まで届く柱（当たりは四角い箱・名前は Wall＝歩けない）。</summary>
        static void TallColumn(Ctx c, Vector3 basePos, float height, float width, string art = "Gothic_Column")
        {
            Solid(c.inner, "ColumnWall", basePos + Vector3.up * height * 0.5f, new Vector3(width * 0.7f, height, width * 0.7f), c.wall).GetComponent<Renderer>().enabled = Art(art) == null;
            var a = Art(art);
            if (a == null) return;
            var go = Inst(a, c.dress, art);
            FitBox(go, basePos, Quaternion.Euler(0f, (basePos.x * 13f + basePos.z * 7f) % 360f, 0f), new Vector3(width, height, width));
            foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            IgnoreNav(go);
        }

        static void TallBanner(Ctx c, float yaw, float t, float wallN, float y, float height)
        {
            var a = Art("Crypt_BannerTall");
            if (a == null) a = Art("Tower_Banner");
            if (a == null) return;
            var go = Inst(a, c.dress, "BannerTall");
            Vector3 ms = ModelSize(go);
            float k = height / Mathf.Max(0.01f, ms.y);
            Quaternion side = Quaternion.Euler(0f, yaw, 0f);
            Vector3 pos = side * new Vector3(t, 0f, wallN - 0.3f - ms.z * k * 0.5f);
            pos.y = y;
            FitBox(go, pos, Quaternion.Euler(0f, yaw + 180f, 0f), ms * k);
            foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            IgnoreNav(go);
        }

        /// <summary>結晶のシャンデリア（天井から鎖で吊る）＋強い青白い光とうなり音。</summary>
        static void Chandelier(Ctx c, Vector3 ceilPoint, float diameter, float hang)
        {
            var a = Art("Tower_Chandelier");
            if (a == null) { AddCeilingCrystal(c.inner, c.ceil, ceilPoint, 220f, null, hang); return; }
            var go = Inst(a, c.dress, "Tower_Chandelier");
            Vector3 ms = ModelSize(go);
            float k = diameter / Mathf.Max(ms.x, ms.z);
            Vector3 s = ms * k;
            float bodyTop = ceilPoint.y - hang + s.y;
            FitBox(go, new Vector3(ceilPoint.x, ceilPoint.y - hang, ceilPoint.z), Quaternion.identity, s);
            foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            IgnoreNav(go);
            // 天井までの鎖
            var chain = Art("Crypt_Chain");
            if (chain != null && bodyTop < ceilPoint.y)
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * 120f * Mathf.Deg2Rad;
                    Vector3 p = new Vector3(ceilPoint.x + Mathf.Cos(ang) * s.x * 0.3f, bodyTop - 0.2f, ceilPoint.z + Mathf.Sin(ang) * s.z * 0.3f);
                    var ch = Inst(chain, c.dress, "Chandelier_Chain");
                    FitBox(ch, p, Quaternion.Euler(0f, i * 50f, 0f), new Vector3(0.35f, ceilPoint.y - p.y, 0.35f));
                    foreach (var col in ch.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                    IgnoreNav(ch);
                }
            AddCeilingCrystal(c.inner, c.ceil, ceilPoint, 230f, null, 0.01f);   // 光と音だけ（結晶のモデルは小さく天井に隠れる）
            var holder = c.inner.Find("CeilingCrystal");
            if (holder != null)
            {
                var cr = holder.Find("Crystal"); if (cr != null) Object.DestroyImmediate(cr.gameObject);
                var lt = holder.Find("CrystalLight"); if (lt != null) lt.position = c.inner.TransformPoint(new Vector3(ceilPoint.x, ceilPoint.y - hang + s.y * 0.3f, ceilPoint.z));
            }
        }

        /// <summary>床を這う霧（ゆらぐ模様の半透明の板。影なし・当たり無し）。</summary>
        static void GroundFog(Ctx c, Vector3 center, Vector2 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "GroundFog";
            go.transform.SetParent(c.inner, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = EnsureGroundFogMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            IgnoreNav(go);
        }

        static Material EnsureGroundFogMaterial()
        {
            string path = SharedArt + "GroundFog_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            string texPath = SharedArt + "GroundFog_Noise.png";
            if (!File.Exists(texPath))
            {
                int n = 256;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        // つながる（タイルする）ノイズ: 円周上でサンプル
                        float u = x / (float)n * Mathf.PI * 2f, v = y / (float)n * Mathf.PI * 2f;
                        float a = 0f, amp = 0.6f, fq = 1f;
                        for (int o = 0; o < 4; o++)
                        {
                            a += amp * Mathf.PerlinNoise(Mathf.Cos(u) * fq * 1.3f + 10f + o * 7f, Mathf.Sin(u) * fq * 1.3f + Mathf.Cos(v) * fq * 1.3f + 20f + o * 3f) * (0.6f + 0.4f * Mathf.PerlinNoise(Mathf.Sin(v) * fq + 5f, o));
                            amp *= 0.5f; fq *= 2f;
                        }
                        a = Mathf.Clamp01((a - 0.35f) * 1.8f);
                        t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                t.Apply();
                File.WriteAllBytes(texPath, t.EncodeToPNG());
                Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(texPath);
            }
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            mat.SetTextureScale("_BaseMap", new Vector2(2f, 4f));
            mat.SetColor("_BaseColor", new Color(0.55f, 0.63f, 0.78f, 0.32f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static Material EnsureSkyMaterial()
        {
            string path = SharedArt + "MoonSky_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", new Color(0.62f, 0.76f, 0.95f));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
