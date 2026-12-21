using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Unity.AI.Navigation;
using Door = DungeonGen.PlainRoomVariantBuilder.Door;
using Side = DungeonGen.PlainRoomVariantBuilder.Side;

namespace DungeonGen
{
    /// <summary>
    /// コンセプト画の 7 部屋（2026-11-09 本人「全部作ってもいいかも。これが一つ目のマップかな？じゃあ亡者の墓のほうも同時に作っちゃってよ」）。
    /// 設計: design/ダンジョンの種類と手作りの部屋_設計.md
    ///
    ///   古い塔（1 つ目のマップ）   A 崩れた吹き抜け / B 螺旋の塔の間 / C 柱の森 / D 次元の裂け目の間
    ///   亡者の霊廟（2 つ目のマップ） E 棺の身廊 / F 骨の井戸 / G 登攀者の礼拝堂
    ///
    /// 骨組みは大広間と同じ（PlainRoom_A の部品で壁・出入口・トンネルを組み、天井を上げる）。
    /// 中は箱（名前に Floor＝歩ける床、それ以外は歩けない）で形を作り、Tripo の部品をかぶせる。
    /// 部屋は DungeonTheme.extraRoomPrefabs に入れて、その種類の層だけに出す。
    ///
    /// 座標: 部屋の中心が原点。壁の面は 半幅 - 0.5。出入口の t は辺に沿う座標
    ///   N: x = t / E: z = -t / S: x = -t / W: z = t
    /// </summary>
    public static partial class HandmadeRoomBuilder
    {
        sealed class Ctx
        {
            public Transform root, inner, dress;
            public float hx, hz, fx, fz, ceil;
            public Material floor, wall;
            public bool crypt;
            public HandmadeStakePoints stakes;
        }

        const string ThemeArt = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Themes/";
        const string SharedArt = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Shared/";

        static readonly Color Warm = new Color(1f, 0.72f, 0.42f);
        static readonly Color Cyan = new Color(0.45f, 0.95f, 1f);
        static readonly Color RiftPurple = new Color(0.72f, 0.42f, 1f);

        [MenuItem("Tools/Dungeon/Build Concept Rooms (A-G)")]
        public static void BuildConceptMenu()
        {
            foreach (var p in BuildAllConcepts()) Debug.Log("[HandmadeRoomBuilder] " + p);
        }

        public static List<string> BuildAllConcepts()
        {
            return new List<string>
            {
                BuildAtriumV2(), BuildSpiralShaft(), BuildPillarForest(), BuildRift(),
                BuildSarcophagusNaveV2(), BuildOssuaryWell(), BuildClimbersChapel(),
            };
        }

        public static string BuildOne(string key)
        {
            switch (key)
            {
                case "A": return BuildAtriumV2();   // 2026-11-09 コンセプト画に寄せて作り直し（v1 は BuildAtrium）
                case "B": return BuildSpiralShaft();
                case "C": return BuildPillarForest();
                case "D": return BuildRift();
                case "E": return BuildSarcophagusNaveV2();
                case "F": return BuildOssuaryWell();
                case "G": return BuildClimbersChapel();
            }
            return null;
        }

        // ════════════════════════════════════════════════
        // A 崩れた吹き抜け（40×40・天井 16）
        //   真ん中が 4.8m 沈んだ穴。穴の中の階段で上り下り。穴を南北に渡る橋。
        //   北の壁沿いに 2 階の回廊（6.4m）、西の壁沿いの階段で上がる。穴の真上に光る結晶。
        // ════════════════════════════════════════════════
        public static string BuildAtrium()
        {
            return BuildConcept("Tower_CollapsedAtrium", 40, 40, new[]
            {
                new Door(Side.N, 4), new Door(Side.E, 8), new Door(Side.S, -8), new Door(Side.W, -12),
            }, 16f, false, c =>
            {
                const float depth = 4.8f;
                Pit(c, -8f, 8f, -8f, 8f, depth);
                // 穴の中の階段（西の穴の壁沿い。南から北へ上がって穴の縁に出る）
                Flight(c.inner, "StairPit", new Vector3(-5.75f, 0f, 7.5f - 12f), Vector3.forward, -depth, 0f, 3.5f, c.floor, -depth);
                // 橋（南北・幅 4）と真ん中の橋脚
                Solid(c.inner, "BridgeFloor", new Vector3(2f, -0.3f, 0f), new Vector3(4f, 0.6f, 16f), c.floor);
                Solid(c.inner, "PitWall_Pier", new Vector3(2f, -depth * 0.5f - 0.3f, 0f), new Vector3(2f, depth - 0.6f, 2f), c.wall);
                Rail(c.inner, "BridgeWall_RailW", new Vector3(0.2f, 0f, -8f), new Vector3(0.2f, 0f, 8f), c.wall);
                Rail(c.inner, "BridgeWall_RailE", new Vector3(3.8f, 0f, -8f), new Vector3(3.8f, 0f, 8f), c.wall);
                // 穴の縁の手すり（橋のたもとと階段の口は空ける）
                Rail(c.inner, "PitWall_RailN1", new Vector3(-4f, 0f, 8f), new Vector3(0f, 0f, 8f), c.wall);
                Rail(c.inner, "PitWall_RailN2", new Vector3(4f, 0f, 8f), new Vector3(8f, 0f, 8f), c.wall);
                Rail(c.inner, "PitWall_RailS1", new Vector3(-8f, 0f, -8f), new Vector3(0f, 0f, -8f), c.wall);
                Rail(c.inner, "PitWall_RailS2", new Vector3(4f, 0f, -8f), new Vector3(8f, 0f, -8f), c.wall);
                Rail(c.inner, "PitWall_RailE", new Vector3(8f, 0f, -8f), new Vector3(8f, 0f, 8f), c.wall);
                Rail(c.inner, "PitWall_RailW", new Vector3(-8f, 0f, -8f), new Vector3(-8f, 0f, 8f), c.wall);

                // 北の回廊（奥行き 6・高さ 6.4）と西の壁沿いの階段
                float g = 6.4f, gz0 = c.fz - 6f;
                Solid(c.inner, "GalleryFloor_N", new Vector3(0f, g - 0.2f, (gz0 + c.fz) * 0.5f), new Vector3(c.fx * 2f, 0.4f, 6f), c.floor);
                Flight(c.inner, "StairGallery", new Vector3(-c.fx + 2f, 0f, gz0 - 16f), Vector3.forward, 0f, g, 4f, c.floor, 0f);
                Rail(c.inner, "GalleryWall_RailN", new Vector3(-c.fx + 4f, g, gz0), new Vector3(c.fx, g, gz0), c.wall);
                foreach (float x in new[] { -12f, -3f, 12f })
                    Pillar(c, new Vector3(x, 0f, gz0 + 0.7f), g - 0.4f);

                // 穴の底の崩れた石・倒れた柱
                Prop(c, "Tower_Rubble", new Vector3(5f, -depth, -4.5f), 40f, 3.4f);
                Prop(c, "Tower_Rubble", new Vector3(-1.5f, -depth, 4f), 200f, 2.6f);
                LayDown(c, "Tower_CrackedColumn", new Vector3(5.5f, -depth, 3.5f), 25f, 6f, 1.6f);
                // 床の崩れ・旗
                Prop(c, "Tower_Rubble", new Vector3(-16f, 0f, -16f), 10f, 3.6f);
                Prop(c, "Tower_Rubble", new Vector3(16f, 0f, 12f), 120f, 3f);
                Banner(c, new Vector3(-14f, 8.6f, -c.fz + 0.3f), 0f);
                Banner(c, new Vector3(-3f, 8.6f, -c.fz + 0.3f), 0f);
                Banner(c, new Vector3(c.fx - 0.3f, 8.6f, 2f), 270f);
                Banner(c, new Vector3(-10f, g + 3.6f, c.fz - 0.3f), 180f);
                Banner(c, new Vector3(10f, g + 3.6f, c.fz - 0.3f), 180f);

                AddCeilingCrystal(c.inner, c.ceil);
                PointLight(c, "PitGlow", new Vector3(0f, -2.5f, 0f), new Color(0.6f, 0.75f, 1f), 18f, 14f);

                // 杭: 穴の壁（底から上へ戻る近道）・回廊の奥の壁
                AddStake(c, new Vector3(7.5f, -2.4f, -3f), Vector3.left);
                AddStake(c, new Vector3(-7.5f, -2.4f, -5f), Vector3.right);
                AddStake(c, new Vector3(6f, g + 1.55f, c.fz), Vector3.back);
                Reward(c, new Vector3(c.fx - 3f, g, c.fz - 3f));
            });
        }

        // ════════════════════════════════════════════════
        // B 螺旋の塔の間（28×28・天井 24）
        //   壁沿いに 3 本の階段が角の踊り場でつながって回りながら上がる（6.4 → 12.8 → 19.2）。
        //   真ん中に天井まで届く太い柱（歯車）。柱の杭で近道。一番上の踊り場にご褒美。
        // ════════════════════════════════════════════════
        public static string BuildSpiralShaft()
        {
            return BuildConcept("Tower_SpiralShaft", 28, 28, new[]
            {
                new Door(Side.N, 0), new Door(Side.E, 0), new Door(Side.W, -6),
            }, 24f, false, c =>
            {
                float f = c.fx;   // 13.5
                // 1 本目: 南の壁沿い、西から東へ 0 → 6.4（下は埋める）
                Flight(c.inner, "StairSpiral1", new Vector3(-f + 4f, 0f, -f + 2f), Vector3.right, 0f, 6.4f, 4f, c.floor, 0f);
                Landing(c, "LandingFloor_SE", f - 7f, f, -f, -f + 7f, 6.4f);
                Pillar(c, new Vector3(f - 3.5f, 0f, -f + 3.5f), 5.6f);
                // 2 本目: 東の壁沿い、南から北へ 6.4 → 12.8（宙に浮く。下を出入口が通る）
                Flight(c.inner, "StairSpiral2", new Vector3(f - 2f, 0f, -f + 7f), Vector3.forward, 6.4f, 12.8f, 4f, c.floor);
                Landing(c, "LandingFloor_NE", f - 7f, f, f - 4f, f, 12.8f);
                // 3 本目: 北の壁沿い、東から西へ 12.8 → 19.2
                Flight(c.inner, "StairSpiral3", new Vector3(f - 7f, 0f, f - 2f), Vector3.left, 12.8f, 19.2f, 4f, c.floor);
                Landing(c, "LandingFloor_Top", -f, -f + 4f, 0f, f, 19.2f);

                // 踊り場の手すり（階段の口は空ける）
                Rail(c.inner, "LandingWall_RailSE1", new Vector3(f - 7f, 6.4f, -f + 4f), new Vector3(f - 7f, 6.4f, -f + 7f), c.wall);
                Rail(c.inner, "LandingWall_RailSE2", new Vector3(f - 7f, 6.4f, -f + 7f), new Vector3(f - 4f, 6.4f, -f + 7f), c.wall);
                Rail(c.inner, "LandingWall_RailNE", new Vector3(f - 7f, 12.8f, f - 4f), new Vector3(f - 4f, 12.8f, f - 4f), c.wall);
                Rail(c.inner, "LandingWall_RailTop1", new Vector3(-f + 4f, 19.2f, 0f), new Vector3(-f + 4f, 19.2f, f - 4f), c.wall);
                Rail(c.inner, "LandingWall_RailTop2", new Vector3(-f, 19.2f, 0f), new Vector3(-f + 4f, 19.2f, 0f), c.wall);

                // 真ん中の柱（4×4・天井まで）
                Solid(c.inner, "CoreWall", new Vector3(0f, c.ceil * 0.5f, 0f), new Vector3(4f, c.ceil, 4f), c.wall);
                var colArt = Art("Tower_CrackedColumn");
                if (colArt != null)
                    for (int i = 0; i < 3; i++)
                    {
                        var go = Inst(colArt, c.dress, "Tower_CoreColumn_" + i);
                        FitBox(go, new Vector3(0f, i * 8f, 0f), Quaternion.Euler(0f, i * 120f, 0f), new Vector3(5f, 8f, 5f));
                        foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
                        IgnoreNav(go);
                    }
                // 歯車（柱の 3 面・高さ違い）
                Gear(c, new Vector3(0f, 7f, -2.3f), 0f, 4.5f);
                Gear(c, new Vector3(2.3f, 13f, 0f), 90f, 3.6f);
                Gear(c, new Vector3(0f, 18.5f, 2.3f), 180f, 5f);
                Gear(c, new Vector3(-2.3f, 10f, 0f), 270f, 3f);

                // 明かり: 踊り場ごとの火、一番上の結晶
                PointLight(c, "LandingFire_SE", new Vector3(f - 3f, 8.4f, -f + 3f), Warm, 30f, 14f);
                PointLight(c, "LandingFire_NE", new Vector3(f - 3f, 14.8f, f - 2f), Warm, 30f, 14f);
                PointLight(c, "FloorFire", new Vector3(-6f, 2.5f, -6f), Warm, 26f, 14f);
                AddCeilingCrystal(c.inner, c.ceil, new Vector3(-f + 2f, 0f, 7f), 35f, null, 2.5f);   // 踊り場まで 2.3m しかないので弱く
                Banner(c, new Vector3(-f + 0.3f, 6f, -8f), 90f);
                Banner(c, new Vector3(0f, 10f, -f + 0.3f), 0f);
                Banner(c, new Vector3(f - 0.3f, 16f, 0f), 270f);
                Prop(c, "Tower_Rubble", new Vector3(-9f, 0f, 8f), 60f, 3.2f);

                // 杭: 真ん中の柱（床から 1 段目・2 段目へ）、一番上の踊り場の上
                AddStake(c, new Vector3(-2f, 7.9f, 0f), Vector3.left);
                AddStake(c, new Vector3(0f, 14.3f, -2f), Vector3.back);
                AddStake(c, new Vector3(2f, 20.5f, 0f), Vector3.right);
                Reward(c, new Vector3(-f + 2f, 19.2f, 9f));
            });
        }

        // ════════════════════════════════════════════════
        // C 柱の森（24×48・天井 12）
        //   2 列の太い柱。倒れた柱が東の壁沿いの高台（3.2m）への坂と、床の盾になる。天井の割れ目から光の柱。
        // ════════════════════════════════════════════════
        public static string BuildPillarForest()
        {
            return BuildConcept("Tower_PillarForest", 24, 48, new[]
            {
                new Door(Side.N, -4), new Door(Side.S, -4), new Door(Side.W, 12),
            }, 12f, false, c =>
            {
                // 柱 2 列（x = ±3.2、z = -18 〜 18 を 6m おき）。// 2026-11-10 本人「部屋の中の通路は最低でもごろつきが二体スポーンできる広さ」→ 通り道 4.4m 以上に広げた（前は ±4.5 で東の高台との間が 2.1m）
                for (int i = 0; i < 6; i++)   // 2026-11-10 幅 4.4m: 7 本 6m おき→6 本 6.6m おき（柱の間 4.2→4.8m）
                    foreach (float x in new[] { -3.2f, 3.2f })
                    {
                        float z = -16.5f + i * 6.6f;   // 南北の壁の柱との間も 4.4m 以上
                        if (x > 0f && (i == 3)) { LayDown(c, "Tower_CrackedColumn", new Vector3(-10.3f, 0f, z), 90f, 6.5f, 1.8f); continue; }   // 1 本は倒れて西の壁ぎわ（通り道をふさがない）
                        Solid(c.inner, "ForestWall_Column", new Vector3(x, c.ceil * 0.5f, z), new Vector3(1.8f, c.ceil, 1.8f), c.wall);
                        var colArt = Art("Tower_CrackedColumn");
                        if (colArt != null)
                        {
                            var go = Inst(colArt, c.dress, "Tower_Column");
                            FitBox(go, new Vector3(x, 0f, z), Quaternion.Euler(0f, i * 53f, 0f), new Vector3(2.7f, c.ceil, 2.7f));
                            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
                            IgnoreNav(go);
                        }
                    }

                // 東の高台（3.2m）
                float lx0 = c.fx - 3f;   // 2026-11-10 幅 4.4m: 高台 3.5→3m（柱との間を広げる）
                Solid(c.inner, "LedgeFloor_E", new Vector3((lx0 + c.fx) * 0.5f, 1.6f, (-4f + c.fz) * 0.5f), new Vector3(3f, 3.2f, c.fz + 4f), c.floor);
                Rail(c.inner, "LedgeWall_Rail", new Vector3(lx0, 3.2f, -4f), new Vector3(lx0, 3.2f, c.fz), c.wall);
                // 倒れた柱の坂（床 → 高台）
                Ramp(c, "FallenColumn_RampFloor", new Vector3((lx0 + c.fx) * 0.5f, 0f, -14f), new Vector3((lx0 + c.fx) * 0.5f, 3.2f, -4f), 2.8f, true);

                // 床の盾になる倒れた柱・崩れた石
                LayDown(c, "Tower_CrackedColumn", new Vector3(-10.4f, 0f, -9f), 90f, 5f, 1.5f);   // 2026-11-10 幅 4.4m: 倒れた柱・石は西の壁ぎわ
                Prop(c, "Tower_Rubble", new Vector3(-10.5f, 0f, 13f), 30f, 2.4f);
                Prop(c, "Tower_Rubble", new Vector3(-10.6f, 0f, -16f), 140f, 2f);
                Prop(c, "Tower_Rubble", new Vector3(10.6f, 3.2f, 14f), 80f, 2f);

                // 光の柱（天井の割れ目から）
                LightShaft(c, new Vector3(0f, 0f, -15f), 2.2f, new Color(1f, 0.86f, 0.62f));
                LightShaft(c, new Vector3(-1f, 0f, 3f), 1.8f, new Color(1f, 0.86f, 0.62f));
                LightShaft(c, new Vector3(1f, 0f, 17f), 2.4f, new Color(1f, 0.86f, 0.62f));

                // 旗
                Banner(c, new Vector3(-c.fx + 0.3f, 6.5f, -16f), 90f, 5f);
                Banner(c, new Vector3(-c.fx + 0.3f, 6.5f, -4f), 90f, 5f);
                Banner(c, new Vector3(-c.fx + 0.3f, 6.5f, 21f), 90f, 5f);
                Banner(c, new Vector3(c.fx - 0.3f, 8f, 8f), 270f, 4.5f);
                Banner(c, new Vector3(c.fx - 0.3f, 8f, 18f), 270f, 4.5f);

                AddStake(c, new Vector3(-c.fx, 5f, 0f), Vector3.right);
                AddStake(c, new Vector3(4f, 6f, c.fz), Vector3.back);
                Reward(c, new Vector3(c.fx - 2.2f, 3.2f, c.fz - 2.5f));
            });
        }

        // ════════════════════════════════════════════════
        // D 次元の裂け目の間（32×32・天井 16）
        //   床の真ん中 24×24 が奈落。縁（幅 3.5m）を敵と歩く。浮き岩を跳んで真ん中の高い岩へ。
        //   落ちても死なない（RiftFallReturn が最後に立った所へ戻す。本人「落ちたら即死の穴は作らない」）。
        //   天井にも裂け目。上と下に紫の渦が見える。
        // ════════════════════════════════════════════════
        public static string BuildRift()
        {
            return BuildConcept("Tower_DimensionalRift", 32, 32, new[]
            {
                new Door(Side.N, -6), new Door(Side.S, -6), new Door(Side.E, -6),
            }, 16f, false, c =>
            {
                const float h = 10f, voidDepth = 20f;   // 2026-11-10 縁の通り道 4→6m（本人「ゴロツキ 2 体が並べる広さ」）。前は 12
                CutFloor(c, -h, h, -h, h);
                foreach (var w in new[] { ("N", new Vector3(0f, 0f, h - 0.25f), new Vector3(h * 2f, 0f, 0.5f)), ("S", new Vector3(0f, 0f, -h + 0.25f), new Vector3(h * 2f, 0f, 0.5f)),
                                          ("E", new Vector3(h - 0.25f, 0f, 0f), new Vector3(0.5f, 0f, h * 2f)), ("W", new Vector3(-h + 0.25f, 0f, 0f), new Vector3(0.5f, 0f, h * 2f)) })
                    Solid(c.inner, "VoidWall_" + w.Item1, w.Item2 + Vector3.down * (voidDepth * 0.5f), w.Item3 + Vector3.up * voidDepth, c.wall);
                var riftMat = EnsureRiftMaterial();
                var bottom = Solid(c.inner, "VoidWall_Bottom", new Vector3(0f, -voidDepth, 0f), new Vector3(h * 2f, 0.2f, h * 2f), riftMat);
                bottom.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                PointLight(c, "VoidGlow", new Vector3(0f, -8f, 0f), RiftPurple, 90f, 26f);

                // 縁の手すり（跳び出す所は空ける）
                Rail(c.inner, "RimWall_RailS1", new Vector3(-10.00f, 0f, -10.00f), new Vector3(-7.92f, 0f, -10.00f), c.wall);
                Rail(c.inner, "RimWall_RailS2", new Vector3(-3.75f, 0f, -10.00f), new Vector3(10.00f, 0f, -10.00f), c.wall);
                Rail(c.inner, "RimWall_RailN1", new Vector3(-10.00f, 0f, 10.00f), new Vector3(-2.92f, 0f, 10.00f), c.wall);
                Rail(c.inner, "RimWall_RailN2", new Vector3(2.92f, 0f, 10.00f), new Vector3(10.00f, 0f, 10.00f), c.wall);
                Rail(c.inner, "RimWall_RailE", new Vector3(10.00f, 0f, -10.00f), new Vector3(10.00f, 0f, 10.00f), c.wall);
                Rail(c.inner, "RimWall_RailW1", new Vector3(-10.00f, 0f, -10.00f), new Vector3(-10.00f, 0f, 1.25f), c.wall);
                Rail(c.inner, "RimWall_RailW2", new Vector3(-10.00f, 0f, 5.42f), new Vector3(-10.00f, 0f, 10.00f), c.wall);

                // 浮き岩（上の面の高さ・大きさ）。隙間は走って 1〜2m、上りは 0.6m ずつ（ジャンプは約 1.2m 上がる）
                Rock(c, 1, new Vector3(-5.83f, 0f, -6.67f), 4.5f);
                Rock(c, 2, new Vector3(-1.25f, 0.6f, -4.58f), 4.5f);
                Rock(c, 3, new Vector3(3.75f, 1.2f, 0.00f), 4.5f);
                Rock(c, 4, new Vector3(0.00f, 1.8f, 5.00f), 6f);       // 真ん中の高い岩（ご褒美）
                Rock(c, 5, new Vector3(-6.67f, 0.6f, 3.33f), 4.5f);    // 帰り道（西の縁へ）
                Reward(c, new Vector3(0.00f, 1.8f, 5.42f));

                // 天井の裂け目（8×8 を抜いて、上に渦の板）
                CutCeil(c, -6f, 6f, -6f, 6f);
                float top = c.ceil + 4f;
                foreach (var w in new[] { ("N", new Vector3(0f, 0f, 8.25f), new Vector3(17f, 0f, 0.5f)), ("S", new Vector3(0f, 0f, -8.25f), new Vector3(17f, 0f, 0.5f)),
                                          ("E", new Vector3(8.25f, 0f, 0f), new Vector3(0.5f, 0f, 17f)), ("W", new Vector3(-8.25f, 0f, 0f), new Vector3(0.5f, 0f, 17f)) })
                {
                    var sw = Solid(c.inner, "SkyWell_" + w.Item1, w.Item2 + Vector3.up * (c.ceil + 2f), w.Item3 + Vector3.up * 4f, c.wall);
                    IgnoreNav(sw);
                }
                var sky = Solid(c.inner, "SkyWell_Rift", new Vector3(0f, top, 0f), new Vector3(17f, 0.2f, 17f), riftMat);
                IgnoreNav(sky);
                PointLight(c, "SkyGlow", new Vector3(0f, c.ceil - 1f, 0f), RiftPurple, 70f, 24f);

                var ret = c.inner.gameObject.AddComponent<RiftFallReturn>();
                ret.halfExtents = new Vector2(c.hx, c.hz);
                ret.dropBelow = 5f;

                Prop(c, "Tower_Rubble", new Vector3(14.3f, 0f, -14.3f), 20f, 1.6f, 0f, false);   // 縁の角をふさがない（当たり無し・小さく）
                Prop(c, "Tower_Rubble", new Vector3(-14.3f, 0f, 14.3f), 220f, 1.6f, 0f, false);
                AddStake(c, new Vector3(c.fx, 4f, 6f), Vector3.left);
            });
        }

        // ════════════════════════════════════════════════
        // E 棺の身廊（24×44・天井 12・霊廟）
        //   真ん中の通路の両側に棺が 2 列。北の奥に 3 段の壇、祭壇と像とろうそく。棺のそばから骸骨が起きる（敵の出る所）。
        // ════════════════════════════════════════════════
        public static string BuildSarcophagusNave()
        {
            return BuildConcept("Crypt_SarcophagusNave", 24, 44, new[]
            {
                new Door(Side.S, 0), new Door(Side.E, 16), new Door(Side.W, -14),
            }, 12f, true, c =>
            {
                float dz = c.fz - 8f;
                Dais(c, -8f, 8f, dz, c.fz, 0.96f, 8f);
                Prop(c, "Chapel_Altar", new Vector3(0f, 0.96f, dz + 3f), 0f, 3.6f);
                Prop(c, "Chapel_ClimberStatue", new Vector3(0f, 0.96f, c.fz - 2.2f), 180f, 0f, 6.5f);
                foreach (float x in new[] { -3.2f, 3.2f })
                {
                    Prop(c, "Crypt_Candles", new Vector3(x, 0.96f, dz + 2.6f), 0f, 1.2f, 0f, false);
                    PointLight(c, "AltarCandle", new Vector3(x, 2.4f, dz + 2.6f), Warm, 14f, 9f);
                }
                LightShaft(c, new Vector3(0f, 0.96f, c.fz - 2.2f), 2.2f, new Color(0.7f, 0.9f, 1f));

                // 棺 2 列（通路は x = -3〜3）。棺のそばに敵の出る所
                int k = 0;
                for (int i = 0; i < 5; i++)
                {
                    float z = -12f + i * 5f;
                    foreach (float x in new[] { -6f, 6f })
                    {
                        var s = PropAlong(c, "Crypt_Sarcophagus", new Vector3(x, 0f, z), Vector3.forward, 3.2f);
                        if (s != null && (k % 3 == 0))
                        {
                            Bounds b = WorldBoundsOf(s);
                            Prop(c, "Crypt_Candles", new Vector3(x, b.max.y, z + 0.6f), 30f, 0.8f, 0f, false);
                            PointLight(c, "LidCandle", new Vector3(x, b.max.y + 1.2f, z + 0.6f), Warm, 8f, 7f);
                        }
                        SpawnPoint(c, new Vector3(x * 0.55f, 0f, z + 1.6f));
                        k++;
                    }
                }
                // 骨の棚（東西の壁）・骨の山
                foreach (float z in new[] { -8f, 2f, 12f })
                {
                    Prop(c, "Crypt_OssuaryWall", new Vector3(-c.fx + 0.5f, 0f, z), 90f, 4.5f);
                    Prop(c, "Crypt_OssuaryWall", new Vector3(c.fx - 0.5f, 0f, z), 270f, 4.5f);
                }
                Prop(c, "Crypt_BonePile", new Vector3(-9.5f, 0f, -19f), 30f, 2f);
                Prop(c, "Crypt_BonePile", new Vector3(9.5f, 0.96f, c.fz - 1.6f), 200f, 1.8f);
                Prop(c, "Crypt_FallenKnight", new Vector3(-2f, 0f, -17f), 70f, 2.6f);
                PointLight(c, "NaveFill", new Vector3(0f, 8f, -4f), new Color(0.55f, 0.7f, 0.9f), 30f, 22f);
            });
        }

        // ════════════════════════════════════════════════
        // F 骨の井戸（32×32・天井 16・霊廟）
        //   真ん中に 5.76m の井戸。井戸の壁は骨の棚、底から青白い光。井戸の中の階段で底へ。
        //   北と東の壁沿いに 2 階の回廊（6.4m）、西の壁沿いの階段で上がる。
        // ════════════════════════════════════════════════
        public static string BuildOssuaryWell()
        {
            return BuildConcept("Crypt_OssuaryWell", 36, 36, new[]   // 2026-11-10 幅 4.4m: 32→36（井戸の縁と回廊の柱の間 3→5m）
            {
                new Door(Side.N, -6), new Door(Side.E, 6), new Door(Side.S, 0),
            }, 16f, true, c =>
            {
                const float depth = 5.76f;
                Pit(c, -8f, 8f, -8f, 8f, depth);
                Flight(c.inner, "WellSteps", new Vector3(-5.75f, 0f, 7.5f - 14.4f), Vector3.forward, -depth, 0f, 3.5f, c.floor, -depth);
                // 井戸の縁の低い壁（階段の口は空ける）
                Ledge(c, "WellLedge_N", new Vector3(-4f, 0f, 8f), new Vector3(8f, 0f, 8f));
                Ledge(c, "WellLedge_S", new Vector3(-8f, 0f, -8f), new Vector3(8f, 0f, -8f));
                Ledge(c, "WellLedge_E", new Vector3(8f, 0f, -8f), new Vector3(8f, 0f, 8f));
                Ledge(c, "WellLedge_W", new Vector3(-8f, 0f, -8f), new Vector3(-8f, 0f, 8f));
                // 井戸の壁の骨の棚
                Prop(c, "Crypt_OssuaryWall", new Vector3(7.4f, -depth, -3f), 270f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(7.4f, -depth, 3f), 270f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(-1f, -depth, -7.4f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(4.5f, -depth, -7.4f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(1.5f, -depth, 7.4f), 180f, 4.5f);
                // 底: 光る結晶と骨
                foreach (var p in new[] { new Vector3(2.5f, -depth, 1f), new Vector3(4.5f, -depth, -2f), new Vector3(1f, -depth, -4f) })
                    UprightCrystal(c, p, 1.8f);
                Prop(c, "Crypt_BonePile", new Vector3(-1.5f, -depth, 3.5f), 40f, 2.2f);
                Prop(c, "Crypt_BonePile", new Vector3(5f, -depth, 5f), 160f, 1.8f);
                PointLight(c, "WellGlow", new Vector3(2.5f, -3.5f, -1.5f), Cyan, 120f, 24f);
                PointLight(c, "WellGlowHigh", new Vector3(0f, 2f, 0f), Cyan, 25f, 14f);

                // 2 階の回廊（北・東）と西の階段
                float g = 6.4f, d = 5f;
                Solid(c.inner, "GalleryFloor_N", new Vector3(0f, g - 0.2f, c.fz - d * 0.5f), new Vector3(c.fx * 2f, 0.4f, d), c.floor);
                Solid(c.inner, "GalleryFloor_E", new Vector3(c.fx - d * 0.5f, g - 0.2f, (-c.fz + c.fz - d) * 0.5f), new Vector3(d, 0.4f, c.fz * 2f - d), c.floor);
                Flight(c.inner, "GallerySteps", new Vector3(-c.fx + 2f, 0f, c.fz - d - 16f), Vector3.forward, 0f, g, 4f, c.floor, 0f);
                Ledge(c, "GalleryLedge_N", new Vector3(-c.fx + 4f, g, c.fz - d), new Vector3(c.fx - d, g, c.fz - d));
                Ledge(c, "GalleryLedge_E", new Vector3(c.fx - d, g, -c.fz), new Vector3(c.fx - d, g, c.fz - d));
                foreach (var p in new[] { new Vector3(-3f, 0f, c.fz - d + 0.5f), new Vector3(3f, 0f, c.fz - d + 0.5f), new Vector3(c.fx - d + 0.5f, 0f, -1f), new Vector3(c.fx - d + 0.5f, 0f, -11f) })
                    Solid(c.inner, "CryptWall_Pillar", p + Vector3.up * (g - 0.4f) * 0.5f, new Vector3(1f, g - 0.4f, 1f), c.wall);
                foreach (var p in new[] { new Vector3(-6f, g, c.fz - 1f), new Vector3(c.fx - 1f, g, -6f), new Vector3(8f, g, c.fz - 1f) })
                {
                    Prop(c, "Crypt_Candles", p, 0f, 1.1f, 0f, false);
                    PointLight(c, "GalleryCandle", p + Vector3.up * 1.4f, Warm, 12f, 9f);
                }
                Prop(c, "Crypt_OssuaryWall", new Vector3(-10f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(9f, 0f, -c.fz + 0.5f), 0f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(-c.fx + 0.5f, 0f, -12f), 90f, 4.5f);
                Prop(c, "Crypt_Sarcophagus", new Vector3(c.fx - 2.5f, g, c.fz - 2.5f), 90f, 3f);
                Prop(c, "Crypt_BonePile", new Vector3(-c.fx + 3f, 0f, c.fz - 3f), 10f, 2f);

                AddStake(c, new Vector3(-7.5f, -2.8f, -4f), Vector3.right);
                AddStake(c, new Vector3(0f, g + 1.55f, c.fz), Vector3.back);
                Reward(c, new Vector3(4f, -depth, 4f));
            });
        }

        // ════════════════════════════════════════════════
        // G 登攀者の礼拝堂（24×36・天井 14・霊廟・敵なし）
        //   長椅子の列の先に 3 段の壇。祭壇と、上へ手を伸ばす頭巾の像。像に上から光。戦わずに一息つく部屋。
        // ════════════════════════════════════════════════
        public static string BuildClimbersChapel()
        {
            return BuildConcept("Crypt_ClimbersChapel", 24, 36, new[]
            {
                new Door(Side.S, 0), new Door(Side.E, 10),
            }, 14f, true, c =>
            {
                c.root.gameObject.AddComponent<DungeonQuietRoom>();
                float dz = c.fz - 8f;
                Dais(c, -8f, 8f, dz, c.fz, 0.96f, 8f);
                Prop(c, "Chapel_Altar", new Vector3(0f, 0.96f, dz + 2.6f), 0f, 3.6f);
                Prop(c, "Chapel_ClimberStatue", new Vector3(0f, 0.96f, c.fz - 2.6f), 180f, 0f, 7.5f);
                LightShaft(c, new Vector3(0f, 0.96f, c.fz - 2.6f), 2.6f, new Color(1f, 0.93f, 0.78f));
                PointLight(c, "StatueLight", new Vector3(0f, 6f, c.fz - 5f), new Color(1f, 0.9f, 0.75f), 40f, 16f);
                foreach (float x in new[] { -6.5f, -3.5f, 3.5f, 6.5f })
                {
                    Prop(c, "Crypt_Candles", new Vector3(x, 0.96f, dz + 0.6f), 0f, 1.1f, 0f, false);
                    PointLight(c, "DaisCandle", new Vector3(x, 2.4f, dz + 0.6f), Warm, 10f, 8f);
                }
                Reward(c, new Vector3(0f, 0.96f, dz + 2.6f));

                // 長椅子 2 列 × 4 段（// 2026-11-10 本人「部屋の中の通路は最低でもごろつきが二体スポーンできる広さ」→ 通り道 4.4m 以上に広げた。前は 6 段・間 2.8m・真ん中の通路 3.6m）
                for (int i = 0; i < 3; i++)   // 2026-11-10 幅 4.4m: 4 列 5.4m おき→3 列 7m おき・長さ 4.0（列の間・横の通路を 4.4m 以上に）
                {
                    float z = -11f + i * 7f;
                    foreach (float x in new[] { -4.8f, 4.8f })
                        PropAcross(c, "Chapel_Pew", new Vector3(x, 0f, z), 4.0f);
                }
                Prop(c, "Crypt_OssuaryWall", new Vector3(-c.fx + 0.5f, 0f, -4f), 90f, 4.5f);
                Prop(c, "Crypt_OssuaryWall", new Vector3(c.fx - 0.5f, 0f, 2f), 270f, 4.5f);
                Prop(c, "Crypt_BonePile", new Vector3(-9.8f, 0f, -15.5f), 30f, 1.6f);
                PointLight(c, "ChapelFill", new Vector3(0f, 9f, -6f), new Color(0.6f, 0.7f, 0.85f), 26f, 20f);
            });
        }

        // ════════════════════════════════════════════════
        // 組み立ての共通部分
        // ════════════════════════════════════════════════

        static string BuildConcept(string name, int w, int d, Door[] doors, float ceil, bool crypt, Action<Ctx> build)
        {
            var spec = new PlainRoomVariantBuilder.RoomSpec { name = name, width = w, depth = d, doors = doors };
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            string basePath = PlainRoomVariantBuilder.Build(source, spec, OutputFolder);
            if (basePath == null) return null;
            GameObject root = PrefabUtility.LoadPrefabContents(basePath);
            try
            {
                RaiseShell(root.transform, w * 0.5f, ceil);
                if (crypt) ApplyCryptMaterials(root.transform);
                var c = new Ctx
                {
                    root = root.transform, hx = w * 0.5f, hz = d * 0.5f, fx = w * 0.5f - 0.5f, fz = d * 0.5f - 0.5f, ceil = ceil, crypt = crypt,
                    floor = MatOf(root.transform, "Floor_0_0"), wall = FirstWallMat(root.transform),
                };
                c.inner = new GameObject("Handmade").transform;
                c.inner.SetParent(root.transform, false);
                c.dress = new GameObject("Dress").transform;
                c.dress.SetParent(c.inner, false);
                build(c);
                DressStructure(c.inner, c.dress);
                RemoveBuriedTorches(c);
                return PrefabUtility.SaveAsPrefabAsset(root, basePath) != null ? basePath : null;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static Material FirstWallMat(Transform root)
        {
            foreach (Transform t in root)
                if (t.name.StartsWith("Wall_") && !t.name.StartsWith("Wall_Corr") && !t.name.StartsWith("Wall_DoorMouth"))
                {
                    var r = t.GetComponent<Renderer>();
                    if (r != null) return r.sharedMaterial;
                }
            return null;
        }

        /// <summary>霊廟の材質を骨組みに塗る（DungeonThemeDresser.ApplyMaterials と同じ決まり）。</summary>
        static void ApplyCryptMaterials(Transform root)
        {
            var wallM = AssetDatabase.LoadAssetAtPath<Material>(ThemeArt + "Crypt_Wall_Mat.mat");
            var floorM = AssetDatabase.LoadAssetAtPath<Material>(ThemeArt + "Crypt_Floor_Mat.mat");
            var ceilM = AssetDatabase.LoadAssetAtPath<Material>(ThemeArt + "Crypt_Ceil_Mat.mat");
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                Transform top = r.transform;
                while (top.parent != null && top.parent != root) top = top.parent;
                if (top.parent != root) continue;
                string n = top.name;
                Material mat = null;
                if (n.StartsWith("Floor_") && !n.StartsWith("Floor_PlainRoom") && !n.StartsWith("Floor_Tunnel")) mat = floorM;
                else if (n.StartsWith("Ceil_") || n.StartsWith("Beam_")) mat = ceilM;
                else if (n.StartsWith("Wall_") || n.StartsWith("Corner_") || n.StartsWith("Jamb_") || n.StartsWith("Header_")) mat = wallM;
                if (mat == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        /// <summary>箱に埋まった・穴の上に浮いた骨組みの松明を外す。</summary>
        static void RemoveBuriedTorches(Ctx c)
        {
            var solids = new List<Bounds>();
            foreach (var r in c.inner.GetComponentsInChildren<Renderer>(true))
                if (!r.transform.IsChildOf(c.dress)) solids.Add(r.bounds);
            var torches = new List<Transform>();
            foreach (Transform t in c.root) if (t.name.StartsWith("Torch_") || t.name.StartsWith("Sconce_Crystal")) torches.Add(t);
            foreach (var t in torches)
            {
                var tr = t.GetComponentInChildren<Renderer>();
                Vector3 p = tr != null ? tr.bounds.center : t.position;
                foreach (var b in solids)
                {
                    var bb = b; bb.Expand(0.3f);
                    if (bb.Contains(p)) { UnityEngine.Object.DestroyImmediate(t.gameObject); break; }
                }
            }
        }

        /// <summary>床のタイル（4m）のうち中心が範囲に入る物を消す。部屋全体の見えない床（Floor_PlainRoom）は NavMesh から外す（穴の上を歩けてしまうため）。</summary>
        static void CutFloor(Ctx c, float x0, float x1, float z0, float z1)
        {
            var kill = new List<GameObject>();
            foreach (Transform t in c.root)
            {
                string n = t.name;
                if (!n.StartsWith("Floor_") || n.StartsWith("Floor_PlainRoom") || n.StartsWith("Floor_Tunnel")) continue;
                Vector3 p = t.localPosition;
                if (p.x > x0 && p.x < x1 && p.z > z0 && p.z < z1) kill.Add(t.gameObject);
            }
            foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);
            var marker = c.root.Find("Floor_PlainRoom");
            if (marker != null && marker.GetComponent<NavMeshModifier>() == null)
                marker.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        }

        static void CutCeil(Ctx c, float x0, float x1, float z0, float z1)
        {
            var kill = new List<GameObject>();
            foreach (Transform t in c.root)
            {
                string n = t.name;
                if (!(n.StartsWith("Ceil_") && !n.StartsWith("Ceil_Corr")) && !n.StartsWith("Beam_")) continue;
                var r = t.GetComponent<Renderer>();
                Vector3 p = r != null ? r.bounds.center : t.localPosition;
                if (p.x > x0 && p.x < x1 && p.z > z0 && p.z < z1) kill.Add(t.gameObject);
            }
            foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);
        }

        /// <summary>沈んだ穴。床を抜いて、底（歩ける）と 4 方の壁（厚み 0.5・穴の内側）を置く。</summary>
        static void Pit(Ctx c, float x0, float x1, float z0, float z1, float depth)
        {
            CutFloor(c, x0, x1, z0, z1);
            float w = x1 - x0, d = z1 - z0, cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
            Solid(c.inner, "PitFloor", new Vector3(cx, -depth - 0.2f, cz), new Vector3(w, 0.4f, d), c.floor);
            // 壁の上端は 0.3m 下げ、上に歩ける縁の板（名前に Floor）を載せる。
            // 壁（歩けない）の上面が床と同じ高さにあると、穴の縁に幅 0.5m の歩けない帯ができて、橋のたもとと階段の口で NavMesh が切れた（11/9 Play で確認）
            float wh = depth - 0.3f, wy = -0.3f - wh * 0.5f;
            Solid(c.inner, "PitWall_N", new Vector3(cx, wy, z1 - 0.25f), new Vector3(w, wh, 0.5f), c.wall);
            Solid(c.inner, "PitWall_S", new Vector3(cx, wy, z0 + 0.25f), new Vector3(w, wh, 0.5f), c.wall);
            Solid(c.inner, "PitWall_E", new Vector3(x1 - 0.25f, wy, cz), new Vector3(0.5f, wh, d - 1f), c.wall);
            Solid(c.inner, "PitWall_W", new Vector3(x0 + 0.25f, wy, cz), new Vector3(0.5f, wh, d - 1f), c.wall);
            Solid(c.inner, "PitRimFloor_N", new Vector3(cx, -0.15f, z1 - 0.25f), new Vector3(w, 0.3f, 0.5f), c.floor);
            Solid(c.inner, "PitRimFloor_S", new Vector3(cx, -0.15f, z0 + 0.25f), new Vector3(w, 0.3f, 0.5f), c.floor);
            Solid(c.inner, "PitRimFloor_E", new Vector3(x1 - 0.25f, -0.15f, cz), new Vector3(0.5f, 0.3f, d - 1f), c.floor);
            Solid(c.inner, "PitRimFloor_W", new Vector3(x0 + 0.25f, -0.15f, cz), new Vector3(0.5f, 0.3f, d - 1f), c.floor);
        }

        /// <summary>
        /// 上り階段。lowEdge は下の端の縁の中央（x,z）、dir へ進むほど y0 → y1 へ上がる。
        /// baseY を渡すと各段はそこから立つ箱、渡さなければ宙に浮いた段（厚み 0.6）。名前に Floor の段＋見えない坂の当たり判定。
        /// </summary>
        static void Flight(Transform root, string name, Vector3 lowEdge, Vector3 dir, float y0, float y1, float width, Material mat, float baseY = float.NaN)
        {
            var holder = new GameObject(name).transform;
            holder.SetParent(root, false);
            float rise = y1 - y0;
            int n = Mathf.Max(1, Mathf.RoundToInt(rise / StepRise));
            float run = n * StepRun;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            lowEdge.y = 0f;
            for (int i = 0; i < n; i++)
            {
                float top = y0 + rise * (i + 1) / n;
                float bottom = float.IsNaN(baseY) ? top - 0.6f - StepRise : baseY;
                Vector3 cp = lowEdge + dir * ((i + 0.5f) * StepRun);
                cp.y = (top + bottom) * 0.5f;
                Vector3 sz = new Vector3(Mathf.Abs(side.x) * width + Mathf.Abs(dir.x) * StepRun, top - bottom,
                                         Mathf.Abs(side.z) * width + Mathf.Abs(dir.z) * StepRun);
                var step = Solid(holder, name + "Floor_Step" + i, cp, sz, mat);
                UnityEngine.Object.DestroyImmediate(step.GetComponent<Collider>());
            }
            var ramp = new GameObject(name + "_RampCollider");
            ramp.transform.SetParent(holder, false);
            var box = ramp.AddComponent<BoxCollider>();
            float slant = Mathf.Sqrt(run * run + rise * rise);
            float ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            Vector3 mid = lowEdge + dir * (run * 0.5f) + Vector3.up * ((y0 + y1) * 0.5f);
            Quaternion q = Quaternion.LookRotation(dir) * Quaternion.Euler(-ang, 0f, 0f);
            ramp.transform.localRotation = q;
            ramp.transform.localPosition = mid - (q * Vector3.up) * 0.2f;
            box.size = new Vector3(width, 0.4f, slant);
        }

        /// <summary>踊り場の板（厚み 0.8）。上面 = top。</summary>
        static void Landing(Ctx c, string name, float x0, float x1, float z0, float z1, float top)
        {
            Solid(c.inner, name, new Vector3((x0 + x1) * 0.5f, top - 0.4f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, 0.8f, z1 - z0), c.floor);
        }

        /// <summary>坂（名前に Floor＝歩ける）。a（低い端の中央）→ b（高い端の中央）。倒れた柱をかぶせる。</summary>
        static void Ramp(Ctx c, string name, Vector3 a, Vector3 b, float width, bool columnArt)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            Quaternion q = Quaternion.LookRotation(d.normalized);
            var go = Solid(c.inner, name, (a + b) * 0.5f - (q * Vector3.up) * 0.4f, new Vector3(width, 0.8f, len + 0.6f), c.floor);
            go.transform.localRotation = q;
            if (!columnArt) return;
            go.GetComponent<Renderer>().enabled = false;
            var art = Art("Tower_CrackedColumn");
            if (art == null) { go.GetComponent<Renderer>().enabled = true; return; }
            var col = Inst(art, c.dress, "Tower_FallenColumn_Ramp");
            // 柱のモデルの長い向き（y）を坂の向きへ寝かせる
            Quaternion rot = q * Quaternion.Euler(90f, 0f, 0f);
            FitBox(col, Vector3.zero, Quaternion.identity, new Vector3(width + 0.2f, len + 1.2f, width + 0.2f));
            col.transform.localRotation = rot * col.transform.localRotation;
            Bounds bb = WorldBoundsOf(col);
            Vector3 want = (a + b) * 0.5f - (q * Vector3.up) * (width * 0.5f - 0.15f);
            col.transform.position += want - bb.center;
            foreach (var cc in col.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(cc);
            IgnoreNav(col);
        }

        /// <summary>3 段の壇（高さ h）と前の段。段は霊廟の床の箱のまま（塔の石段のモデルはかぶせない）。</summary>
        static void Dais(Ctx c, float x0, float x1, float z0, float z1, float h, float stepWidth)
        {
            Solid(c.inner, "DaisFloor", new Vector3((x0 + x1) * 0.5f, h * 0.5f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, h, z1 - z0), c.floor);
            int n = Mathf.RoundToInt(h / StepRise);
            Flight(c.inner, "DaisSteps", new Vector3((x0 + x1) * 0.5f, 0f, z0 - n * StepRun), Vector3.forward, 0f, h, stepWidth, c.floor, 0f);
        }

        /// <summary>回廊を支える柱（大広間と同じ名前＝DressStructure が石の柱をかぶせる）。</summary>
        static void Pillar(Ctx c, Vector3 basePos, float height)
        {
            Solid(c.inner, "HallWall_Pillar", basePos + Vector3.up * height * 0.5f, new Vector3(1.4f, height, 1.4f), c.wall);
        }

        /// <summary>霊廟の低い壁（手すりの代わり。高さ 1m・霊廟の壁の材質）。</summary>
        static void Ledge(Ctx c, string name, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a; d.y = 0f;
            float len = d.magnitude;
            if (len < 0.1f) return;
            var go = Solid(c.inner, name, (a + b) * 0.5f + Vector3.up * 0.5f, new Vector3(0.5f, 1f, len), c.wall);
            go.transform.localRotation = Quaternion.LookRotation(d.normalized);
        }

        static void AddStake(Ctx c, Vector3 p, Vector3 inward)
        {
            if (c.stakes == null)
            {
                c.stakes = new GameObject("StakePoints").AddComponent<HandmadeStakePoints>();
                c.stakes.transform.SetParent(c.inner, false);
            }
            var m = new GameObject("StakePoint").transform;
            m.SetParent(c.stakes.transform, false);
            m.localPosition = p;
            m.localRotation = Quaternion.LookRotation(inward);
        }

        /// <summary>ご褒美の置き場の目印（宝箱は宝物庫だけの決まりがあるので、今は目印だけ。何を置くかは本人と決める）。</summary>
        static void Reward(Ctx c, Vector3 p)
        {
            var m = new GameObject("RewardSpot").transform;
            m.SetParent(c.inner, false);
            m.localPosition = p;
        }

        static void SpawnPoint(Ctx c, Vector3 p)
        {
            var go = new GameObject("EnemySpawn_Coffin");
            go.transform.SetParent(c.inner, false);
            go.transform.localPosition = p;
            go.AddComponent<DungeonEnemySpawnPoint>();
        }

        static Light PointLight(Ctx c, string name, Vector3 p, Color col, float intensity, float range)
        {
            var lg = new GameObject(name);
            lg.transform.SetParent(c.inner, false);
            lg.transform.localPosition = p;
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            return l;
        }

        static void IgnoreNav(GameObject go)
        {
            var mod = go.GetComponent<NavMeshModifier>();
            if (mod == null) mod = go.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;
            mod.applyToChildren = true;
        }

        static Bounds WorldBoundsOf(GameObject go)
        {
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// <summary>部品を置く。sizeLongest（横の長い辺）か height（高さ）で大きさを決め、縦横比はそのまま。底の中央を pos に。</summary>
        static GameObject Prop(Ctx c, string art, Vector3 pos, float yaw, float sizeLongest, float height = 0f, bool keepCollider = true)
        {
            var a = Art(art);
            if (a == null) { Debug.LogWarning("[HandmadeRoomBuilder] 部品がまだ無い: " + art); return null; }
            var go = Inst(a, c.dress, art);
            Vector3 ms = ModelSize(go);
            float k = height > 0f ? height / Mathf.Max(0.01f, ms.y) : sizeLongest / Mathf.Max(0.01f, Mathf.Max(ms.x, ms.z));
            FitBox(go, pos, Quaternion.Euler(0f, yaw, 0f), ms * k);
            if (!keepCollider)
            {
                foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
                IgnoreNav(go);
            }
            return go;
        }

        /// <summary>長い辺を along の向きにそろえて置く（棺）。</summary>
        static GameObject PropAlong(Ctx c, string art, Vector3 pos, Vector3 along, float length)
        {
            var a = Art(art);
            if (a == null) return null;
            var tmp = Inst(a, c.dress, art);
            Vector3 ms = ModelSize(tmp);
            UnityEngine.Object.DestroyImmediate(tmp);
            float yaw = Quaternion.LookRotation(along).eulerAngles.y + (ms.x > ms.z ? 90f : 0f);
            return Prop(c, art, pos, yaw, length);
        }

        /// <summary>長い辺を x（横）にそろえ、正面を +z（北・祭壇の向き）へ（長椅子）。</summary>
        static GameObject PropAcross(Ctx c, string art, Vector3 pos, float length)
        {
            var a = Art(art);
            if (a == null) return null;
            var tmp = Inst(a, c.dress, art);
            Vector3 ms = ModelSize(tmp);
            UnityEngine.Object.DestroyImmediate(tmp);
            float yaw = ms.z > ms.x ? 90f : 0f;
            return Prop(c, art, pos, yaw, length);
        }

        /// <summary>柱のモデルを寝かせて置く（盾・崩れ）。当たり判定は箱で付け直す。</summary>
        static void LayDown(Ctx c, string art, Vector3 pos, float yaw, float length, float diameter)
        {
            var a = Art(art);
            if (a == null) return;
            var go = Inst(a, c.dress, art.Replace("Cracked", "Fallen"));
            FitBox(go, Vector3.zero, Quaternion.identity, new Vector3(diameter, length, diameter));
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, 90f) * go.transform.localRotation;
            Bounds b = WorldBoundsOf(go);
            go.transform.position += new Vector3(pos.x - b.center.x, pos.y - b.min.y, pos.z - b.center.z);
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            IgnoreNav(go);
            var box = Solid(c.inner, "FallenWall_Column", new Vector3(pos.x, pos.y + diameter * 0.4f, pos.z), new Vector3(length * 0.92f, diameter * 0.8f, diameter * 0.8f), c.wall);
            box.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            box.GetComponent<Renderer>().enabled = false;
        }

        static void Banner(Ctx c, Vector3 pos, float yaw, float height = 6.5f)
        {
            var art = Art("Tower_Banner");
            if (art == null) return;
            var go = Inst(art, c.dress, "Tower_Banner");
            Vector3 bs = ModelSize(go);
            float k = height / Mathf.Max(0.01f, bs.y);
            FitBox(go, pos, Quaternion.Euler(0f, yaw, 0f), bs * k);
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            IgnoreNav(go);
        }

        static void Gear(Ctx c, Vector3 center, float yaw, float diameter)
        {
            var art = Art("Tower_Gear");
            if (art == null) return;
            var go = Inst(art, c.dress, "Tower_Gear");
            Vector3 ms = ModelSize(go);
            // 一番薄い向きを壁から外へ（顔を外に向ける）
            Quaternion face = Quaternion.identity;
            if (ms.y <= ms.x && ms.y <= ms.z) face = Quaternion.Euler(90f, 0f, 0f);
            else if (ms.x <= ms.z) face = Quaternion.Euler(0f, 90f, 0f);
            float k = diameter / Mathf.Max(ms.x, ms.y, ms.z);
            FitBox(go, Vector3.zero, Quaternion.identity, ms * k);
            go.transform.localRotation = Quaternion.Euler(0f, yaw + 180f, 0f) * face * go.transform.localRotation;
            Bounds b = WorldBoundsOf(go);
            go.transform.position += center - b.center;
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            IgnoreNav(go);
            go.AddComponent<SlowSpin>().axis = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        }

        static void UprightCrystal(Ctx c, Vector3 pos, float height)
        {
            var art = Art("Hall_Crystal");
            if (art == null) return;
            var go = Inst(art, c.dress, "Well_Crystal");
            Vector3 ms = ModelSize(go);
            float k = height / Mathf.Max(0.01f, ms.y);
            // 結晶は根元が上（吊るす向き）なので逆さに立てる
            FitBox(go, Vector3.zero, Quaternion.identity, ms * k);
            go.transform.localRotation = Quaternion.Euler(180f, UnityEngine.Random.Range(0f, 360f), 0f) * go.transform.localRotation;
            Bounds b = WorldBoundsOf(go);
            go.transform.position += new Vector3(pos.x - b.center.x, pos.y - b.min.y, pos.z - b.center.z);
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            IgnoreNav(go);
        }

        /// <summary>浮き岩。上の面（見えない箱・名前に Floor）＋岩のモデル（なければ箱のまま見せる）。</summary>
        static void Rock(Ctx c, int i, Vector3 topCenter, float size)
        {
            var top = Solid(c.inner, "RockFloor_" + i, topCenter + Vector3.down * 0.3f, new Vector3(size, 0.6f, size), c.floor);
            var art = Art("Rift_FloatingRock");
            if (art == null) return;
            top.GetComponent<Renderer>().enabled = false;
            var go = Inst(art, c.dress, "Rift_FloatingRock_" + i);
            Vector3 ms = ModelSize(go);
            float k = size * 1.12f / Mathf.Max(ms.x, ms.z);
            Vector3 s = ms * k;
            FitBox(go, topCenter + Vector3.down * s.y, Quaternion.Euler(0f, i * 67f, 0f), s);
            // 上の面が平らな高さに来るよう、モデルの上端を合わせる
            Bounds b = WorldBoundsOf(go);
            go.transform.position += Vector3.up * (topCenter.y + 0.05f - b.max.y);
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            IgnoreNav(go);
            go.AddComponent<SlowBob>();
        }

        // ── 光の柱 ──────────────

        static void LightShaft(Ctx c, Vector3 floorPos, float radius, Color col)
        {
            var sp = new GameObject("ShaftLight");
            sp.transform.SetParent(c.inner, false);
            sp.transform.localPosition = new Vector3(floorPos.x, c.ceil - 0.6f, floorPos.z);
            sp.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var l = sp.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = col;
            float h = c.ceil - 0.6f - floorPos.y;
            l.spotAngle = Mathf.Clamp(Mathf.Atan2(radius * 1.6f, h) * Mathf.Rad2Deg * 2f, 15f, 70f);
            l.range = h + 4f;
            l.intensity = 12f * h;
            l.shadows = LightShadows.None;

            var mesh = EnsureShaftMesh();
            var mat = EnsureShaftMaterial();
            var go = new GameObject("LightShaft");
            go.transform.SetParent(c.inner, false);
            go.transform.localPosition = new Vector3(floorPos.x, floorPos.y, floorPos.z);
            go.transform.localScale = new Vector3(radius, h, radius);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_BaseColor", new Color(col.r * 0.22f, col.g * 0.22f, col.b * 0.22f, 1f));
            mr.SetPropertyBlock(mpb);
            IgnoreNav(go);
        }

        /// <summary>上がすぼまった筒（底の半径 1・上の半径 0.55・高さ 1。ふたは無し）。</summary>
        static Mesh EnsureShaftMesh()
        {
            string path = SharedArt + "LightShaft_Mesh.asset";
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (m != null) return m;
            m = new Mesh { name = "LightShaft_Mesh" };
            int seg = 20;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(dir); uv.Add(new Vector2(i / (float)seg, 0f));
                v.Add(dir * 0.55f + Vector3.up); uv.Add(new Vector2(i / (float)seg, 1f));
            }
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2;
                tri.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
            }
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>足し算で光る半透明（URP Unlit・両面）。縦の濃淡のテクスチャ（上が明るく、下と床の近くで消える）。</summary>
        static Material EnsureShaftMaterial()
        {
            string path = SharedArt + "LightShaft_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            string texPath = SharedArt + "LightShaft_Grad.png";
            if (!File.Exists(texPath))
            {
                var t = new Texture2D(4, 128, TextureFormat.RGBA32, false);
                for (int y = 0; y < 128; y++)
                {
                    float f = y / 127f;                       // 0 = 床、1 = 天井
                    float a = Mathf.SmoothStep(0f, 1f, f / 0.35f) * Mathf.Lerp(0.55f, 1f, f);
                    for (int x = 0; x < 4; x++) t.SetPixel(x, y, new Color(a, a, a, a));
                }
                t.Apply();
                File.WriteAllBytes(texPath, t.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(texPath);
                var imp = (TextureImporter)AssetImporter.GetAtPath(texPath);
                imp.wrapMode = TextureWrapMode.Clamp; imp.mipmapEnabled = false; imp.SaveAndReimport();
            }
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            mat.SetColor("_BaseColor", new Color(0.22f, 0.2f, 0.16f, 1f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);   // Additive
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>裂け目の渦（紫の渦巻き模様を焼いたテクスチャ・URP Unlit）。</summary>
        static Material EnsureRiftMaterial()
        {
            string path = SharedArt + "Rift_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            string texPath = SharedArt + "Rift_Swirl.png";
            if (!File.Exists(texPath))
            {
                int n = 512;
                var t = new Texture2D(n, n, TextureFormat.RGB24, false);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float u = x / (float)n - 0.5f, v = y / (float)n - 0.5f;
                        float r = Mathf.Sqrt(u * u + v * v);
                        float a = Mathf.Atan2(v, u);
                        float sw = a * 3f + r * 18f;
                        float noise = Mathf.PerlinNoise(Mathf.Cos(sw) * 2f + r * 6f + 10f, Mathf.Sin(sw) * 2f + r * 6f + 10f);
                        float band = 0.5f + 0.5f * Mathf.Sin(sw + noise * 4f);
                        float core = Mathf.Clamp01(1f - r * 2.2f);
                        float lum = Mathf.Clamp01(band * 0.6f * (0.3f + noise) + core * core * 0.9f);
                        Color col = Color.Lerp(new Color(0.05f, 0.01f, 0.12f), new Color(0.75f, 0.35f, 1f), lum);
                        col = Color.Lerp(col, new Color(1f, 0.85f, 1f), Mathf.Pow(core, 4f));
                        t.SetPixel(x, y, col);
                    }
                t.Apply();
                File.WriteAllBytes(texPath, t.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(texPath);
            }
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            mat.SetColor("_BaseColor", Color.white);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
