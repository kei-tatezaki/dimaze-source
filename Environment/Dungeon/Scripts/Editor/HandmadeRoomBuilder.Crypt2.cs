using UnityEditor;
using UnityEngine;
using Door = DungeonGen.PlainRoomVariantBuilder.Door;
using Side = DungeonGen.PlainRoomVariantBuilder.Side;

namespace DungeonGen
{
    /// <summary>
    /// 亡者の墓を古い塔と同じ構成（大広間 1＋見せ場 4＋普通の部屋）にそろえる 2 部屋（2026-11-09 本人「ダンジョンごとに同じ構成にしよう」）。
    ///   H 墓の大広間 Crypt_GreatHall: 大広間と同じ形（踊り場・3 方の回廊・階段）を霊廟の材質と飾りで
    ///   I 鎖の吊り牢 Crypt_ChainCages: 天井から鎖で吊られた檻の屋根を跳んで渡る。下の床には敵。落ちると高い落下攻撃（3.2m）になる
    /// </summary>
    public static partial class HandmadeRoomBuilder
    {
        [MenuItem("Tools/Dungeon/Build Crypt Rooms (H-I)")]
        public static void BuildCrypt2Menu()
        {
            Debug.Log("[HandmadeRoomBuilder] " + BuildCryptHall());
            Debug.Log("[HandmadeRoomBuilder] " + BuildChainCages());
        }

        // ════════════════════════════════════════════════
        // H 墓の大広間（40×40・天井 16）
        // ════════════════════════════════════════════════
        public static string BuildCryptHall()
        {
            return BuildConcept("Crypt_GreatHall", 40, 40, new[]
            {
                new Door(Side.S, -8), new Door(Side.N, -4), new Door(Side.E, -8), new Door(Side.W, 8),
            }, 16f, true, c =>
            {
                BuildGreatHallInterior(c.inner, 20f, c.floor, c.wall);
                AddCeilingCrystal(c.inner, c.ceil, null, 170f, Cyan);

                // 真ん中の壇（2 段）に大きな棺と像
                float dz0 = -6f, dz1 = 4f;
                Solid(c.inner, "DaisFloor", new Vector3(0f, 0.32f, (dz0 + dz1) * 0.5f), new Vector3(8f, 0.64f, dz1 - dz0), c.floor);
                Flight(c.inner, "DaisSteps", new Vector3(0f, 0f, dz0 - 1.6f), Vector3.forward, 0f, 0.64f, 6f, c.floor, 0f);
                PropAlong(c, "Crypt_Sarcophagus", new Vector3(0f, 0.64f, -1.5f), Vector3.forward, 4.2f);
                Prop(c, "Chapel_ClimberStatue", new Vector3(0f, 0.64f, dz1 - 1.2f), 180f, 0f, 5.5f);
                foreach (var p in new[] { new Vector3(-3f, 0.64f, -4.5f), new Vector3(3f, 0.64f, -4.5f), new Vector3(-3f, 0.64f, 2f), new Vector3(3f, 0.64f, 2f) })
                {
                    Prop(c, "Crypt_Candles", p, 0f, 1f, 0f, false);
                    PointLight(c, "DaisCandle", p + Vector3.up * 1.3f, Warm, 10f, 8f);
                }
                LightShaft(c, new Vector3(0f, 0.64f, -1.5f), 2.6f, new Color(0.6f, 0.9f, 1f));

                // 壁ぎわ: 骨の棚・鉄の門・骨の山・倒れた騎士
                Prop(c, "Crypt_OssuaryWall", new Vector3(-3f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(17f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(-c.fx + 0.5f, 0f, 2f), 90f, 4.5f);
                Prop(c, "Crypt_IronGate", new Vector3(c.fx - 0.4f, 0f, 12f), 270f, 4f);
                Prop(c, "Crypt_BonePile", new Vector3(-6f, 0f, -16f), 30f, 2f);
                Prop(c, "Crypt_BonePile", new Vector3(14f, 0f, 9f), 150f, 1.8f);
                Prop(c, "Crypt_FallenKnight", new Vector3(8f, 0f, -12f), 40f, 2.6f);
                foreach (var p in new[] { new Vector3(-16f, 6.4f, 10f), new Vector3(0f, 6.4f, 16.5f), new Vector3(16f, 6.4f, 4f), new Vector3(-15f, 3.2f, -15f) })
                {
                    Prop(c, "Crypt_Candles", p, 0f, 1.1f, 0f, false);
                    PointLight(c, "GalleryCandle", p + Vector3.up * 1.4f, Warm, 12f, 9f);
                }
                Prop(c, "Crypt_Sarcophagus", new Vector3(10f, 6.4f, 16.5f), 90f, 3f);
                Prop(c, "Crypt_Sarcophagus", new Vector3(-10f, 6.4f, 16.5f), 90f, 3f);
                PointLight(c, "HallFill", new Vector3(0f, 9f, -10f), new Color(0.55f, 0.7f, 0.9f), 35f, 26f);
                Reward(c, new Vector3(0f, 6.4f, 16.5f));
            });
        }

        // ════════════════════════════════════════════════
        // I 鎖の吊り牢（28×36・天井 16）
        //   南北の壁沿いに高さ 3.2m の台。檻の屋根 5 つ（3.2m 四方・高さ 3.2m）が台から台へ互い違いに並ぶ（隙間 2.2m）。
        //   台へは壁沿いの階段で上がる。出入口は東西（床の高さ）。檻の体は床から 1m 浮いて、床の敵には柱のような障害物になる
        // ════════════════════════════════════════════════
        public static string BuildChainCages()
        {
            return BuildConcept("Crypt_ChainCages", 28, 36, new[]
            {
                new Door(Side.E, 6), new Door(Side.W, 4),
            }, 16f, true, c =>
            {
                const float top = 3.2f;
                float f = c.fx, fz = c.fz;
                // 台（南・北）と階段
                Solid(c.inner, "LedgeFloor_S", new Vector3(0f, top * 0.5f, -fz + 2f), new Vector3(f * 2f, top, 4f), c.floor);
                Solid(c.inner, "LedgeFloor_N", new Vector3(0f, top * 0.5f, fz - 2f), new Vector3(f * 2f, top, 4f), c.floor);
                Flight(c.inner, "LedgeSteps_S", new Vector3(-f + 2f, 0f, -fz + 4f + 8f), Vector3.back, 0f, top, 4f, c.floor, 0f);
                Flight(c.inner, "LedgeSteps_N", new Vector3(f - 2f, 0f, fz - 4f - 8f), Vector3.forward, 0f, top, 4f, c.floor, 0f);
                // 台の縁の低い壁（檻へ跳ぶ所と階段の口は空ける）
                Ledge(c, "LedgeWall_S1", new Vector3(-f + 4f, top, -fz + 4f), new Vector3(-3.6f, top, -fz + 4f));
                Ledge(c, "LedgeWall_S2", new Vector3(0.6f, top, -fz + 4f), new Vector3(f, top, -fz + 4f));
                Ledge(c, "LedgeWall_N1", new Vector3(-f, top, fz - 4f), new Vector3(-3.6f, top, fz - 4f));
                Ledge(c, "LedgeWall_N2", new Vector3(0.6f, top, fz - 4f), new Vector3(f - 4f, top, fz - 4f));

                // 檻（屋根の上を跳んで渡る）
                float[] zs = { -10f, -4.6f, 0.8f, 6.2f, 11.6f };
                for (int i = 0; i < zs.Length; i++)
                    Cage(c, i, new Vector3(i % 2 == 0 ? -1.5f : 1.5f, top + 0.8f, zs[i]), 3.2f, i % 2 == 0, 1.3f);   // 2026-11-10 幅 4.4m: 檻を 0.8m 上げて体を短く（下端 0.7→2.4m・下をごろつきが通れる）
                // 床にも少し吊った檻（届かない高さ。飾りと障害物）
                Cage(c, 9, new Vector3(-8f, 6.5f, -3f), 2.6f, true);
                Cage(c, 10, new Vector3(8.5f, 7.5f, 4f), 2.6f, false);

                // 床の敵の出る所
                foreach (var p in new[] { new Vector3(-7f, 0f, -8f), new Vector3(6f, 0f, -7f), new Vector3(-6f, 0f, 3f), new Vector3(7f, 0f, 9f), new Vector3(0f, 0f, -1f), new Vector3(-2f, 0f, 9f) })
                    SpawnPoint(c, p);

                // 床と壁の飾り
                Prop(c, "Crypt_BonePile", new Vector3(-9f, 0f, -11f), 20f, 2.2f);
                Prop(c, "Crypt_BonePile", new Vector3(9.5f, 0f, -2f), 120f, 1.8f);
                Prop(c, "Crypt_FallenKnight", new Vector3(5f, 0f, 3.5f), 100f, 2.6f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(-f + 0.5f, 0f, -6f), 90f, 4f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(f - 0.5f, 0f, 10f), 270f, 4f);
                foreach (var p in new[] { new Vector3(-10f, top, -fz + 1.2f), new Vector3(10f, top, -fz + 1.2f), new Vector3(-10f, top, fz - 1.2f), new Vector3(8f, top, fz - 1.2f) })
                {
                    Prop(c, "Crypt_Candles", p, 0f, 1.1f, 0f, false);
                    PointLight(c, "LedgeCandle", p + Vector3.up * 1.4f, Warm, 12f, 9f);
                }
                AddCeilingCrystal(c.inner, c.ceil, null, 120f, Cyan, 4f);
                PointLight(c, "PitFill", new Vector3(0f, 2f, 0f), new Color(0.5f, 0.65f, 0.85f), 20f, 18f);

                // 杭: 東西の壁（床から台の高さへ）
                AddStake(c, new Vector3(-f, top + 1.6f, -9f), Vector3.right);
                AddStake(c, new Vector3(f, top + 1.6f, 9f), Vector3.left);
                Reward(c, new Vector3(-f + 2f, top, fz - 2f));
            });
        }

        /// <summary>吊り檻。屋根の上面が topCenter（名前に Floor＝歩ける）。体は屋根から下へ 2.2m（当たり判定の箱）。鎖 2 本で天井へ。</summary>
        static void Cage(Ctx c, int i, Vector3 topCenter, float size, bool lantern, float bodyH = 2.2f)
        {
            var roof = Solid(c.inner, "CageFloor_" + i, topCenter + Vector3.down * 0.15f, new Vector3(size, 0.3f, size), c.wall);
            var body = Solid(c.inner, "CageWall_" + i, topCenter + Vector3.down * (0.3f + bodyH * 0.5f), new Vector3(size - 0.1f, bodyH, size - 0.1f), c.wall);
            var art = Art("Crypt_HangingCage");
            if (art != null)
            {
                // 屋根の板は見せたまま（檻のモデルの上は格子なので、乗る面を鉄の板として見せる）
                body.GetComponent<Renderer>().enabled = false;
                var go = Inst(art, c.dress, "Crypt_HangingCage_" + i);
                FitBox(go, topCenter + Vector3.down * (bodyH + 0.3f), Quaternion.Euler(0f, i * 23f, 0f), new Vector3(size + 0.1f, bodyH + 0.35f, size + 0.1f));
                Bounds b = WorldBoundsOf(go);
                go.transform.position += Vector3.up * (topCenter.y + 0.02f - b.max.y);
                foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                IgnoreNav(go);
            }
            var chain = Art("Crypt_Chain");
            float len = c.ceil - topCenter.y;
            foreach (var off in new[] { new Vector3(-size * 0.38f, 0f, -size * 0.38f), new Vector3(size * 0.38f, 0f, size * 0.38f) })
            {
                Vector3 p = topCenter + off;
                if (chain != null)
                {
                    var ch = Inst(chain, c.dress, "Crypt_Chain");
                    FitBox(ch, p, Quaternion.Euler(0f, i * 41f, 0f), new Vector3(0.35f, len, 0.35f));
                    foreach (var col in ch.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                    IgnoreNav(ch);
                }
                else
                {
                    var bar = Solid(c.inner, "CageChain", p + Vector3.up * len * 0.5f, new Vector3(0.12f, len, 0.12f), c.wall);
                    Object.DestroyImmediate(bar.GetComponent<Collider>());
                    IgnoreNav(bar);
                }
            }
            if (lantern)
                PointLight(c, "CageLantern", topCenter + Vector3.down * 1.4f, Warm, 9f, 8f);
        }
    }
}
