using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using DungeonGen;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// 蜘蛛の巣部屋（列柱の神殿型の遺跡）のプレハブを組み立てる。
    ///
    /// 形:   _blender/KaidanDown.blend の SWR_* コレクション
    ///       → Assets/3D Assets/SpiderWebRoom.fbx
    ///
    /// **配置の数値は全部ここにある。** Blender 側には焼き込んでいない（ガイド §3-1）。
    /// 柱・梁・通路の数を変えたくなったら、この定数だけ触ればいい。
    /// Blender 側のプレビュー配置と同じ値を書いてあるので、両方を直すこと。
    ///
    /// 生成器に乗せるために必要なもの（ガイド §2）:
    /// ・ルートに <see cref="DungeonModule"/>
    /// ・出入口ごとに <see cref="DungeonSocket"/>（**forward = +Z が外向き**）
    /// ・名前に "floor" を含む Renderer（footprint・ミニマップ・在室判定に使われる）
    ///   → 通路にも床マーカーが要る。大広間の床だけだと 36.8 m 四方しか footprint に
    ///     ならず、24.4 m まで伸びた通路の上に別の部屋が置かれてしまう。
    ///
    /// **巣と蜘蛛はここでは作らない。** 取り付け座標だけ置く:
    /// ・WebAnchor_Low   … 採取できる巣。柱間の側廊側
    /// ・WebAnchor_High  … 取れない飾りの巣
    /// ・SpiderDropPoint … 必ず Low の真上。見ていない所から湧かせないため
    /// </summary>
    public static class SpiderWebRoomBuilder
    {
        const string RoomFbx   = "Assets/3D Assets/SpiderWebRoom.fbx";
        const string PackDir   = "Assets/_Project/RogueAI/Dungeonstagemodel/DungeonModularPack/";
        const string MatDir    = "Assets/_Project/RogueAI/Environment/Dungeon/Models/SpiderWebRoom/Materials";
        const string PrefabDir = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/SpiderWebRoom";
        const string OutPath   = PrefabDir + "/SpiderWebRoom.prefab";

        // ---- 寸法。Blender の SWR ビルドと同じ値であること ----
        const float HallOut  = 18.4f;   // 外壁の外面
        const float Ring     = 12.0f;   // 柱リング（中心線）
        const float AisleZ   = 14.0f;   // 側廊天井の下面
        const float TunSeg   = 2.0f;
        // 通路 2 セグメント = 4 m。フットプリント 44.8 m（つらら部屋 43.4 m とほぼ同じ）。
        // 3 セグメント（6 m）だと 48.8 m になり、ガイド §4 の「大きすぎて抽選から落ちる」に触れる。
        // 代償: 4 m だと外から中の高さが見える（目線 1.6 m → 開口上端 4.2 m の仰角が立つ）。
        //       完全に隠したいなら 3 に戻すか、大広間側の端にまぐさを足して開口を 3.2 m に下げる。
        const int   TunCount = 2;
        const float SocketR  = HallOut + TunSeg * TunCount;   // 22.4
        const float TunWidth = 4.4f;

        /// <summary>柱の位置（1辺）。**0 を含まない ＝ 入口の軸に柱を立てない。**</summary>
        static readonly float[] Bays = { -12.0f, -7.2f, -2.4f, 2.4f, 7.2f, 12.0f };

        /// <summary>巣を張る柱間の中心（1辺）。0（入口の軸）は含めない。</summary>
        static readonly float[] Gaps = { -9.6f, -4.8f, 4.8f, 9.6f };

        // (タグ, 外向き, 通路メッシュの yaw, ソケット/壁の yaw)
        static readonly string[]  Tags    = { "E", "N", "W", "S" };
        static readonly Vector3[] Outs    = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
        static readonly float[]   SegYaw  = { 0f, -90f, 180f, 90f };
        static readonly float[]   SockYaw = { 90f, 0f, 270f, 180f };

        // 辺の定義: 0=+Z, 1=-Z, 2=+X, 3=-X
        static Vector3 OnRing(int side, float a)
        {
            switch (side)
            {
                case 0:  return new Vector3(a, 0f, Ring);
                case 1:  return new Vector3(a, 0f, -Ring);
                case 2:  return new Vector3(Ring, 0f, a);
                default: return new Vector3(-Ring, 0f, a);
            }
        }

        static Vector3 SideOut(int side)
        {
            switch (side)
            {
                case 0:  return Vector3.forward;
                case 1:  return Vector3.back;
                case 2:  return Vector3.right;
                default: return Vector3.left;
            }
        }

        /// <summary>梁のヨー。Beam_Segment は +X に伸びる。</summary>
        static float BeamYaw(int side) { return (side < 2) ? 0f : -90f; }

        // ---- 遺跡の壊れ方。ここを変えると崩落の物語が変わる ----
        // 崩れた柱と、その柱が支えていた梁2スパンが対応している
        static readonly Vector2[] BrokenPillars  = { new Vector2(7.2f, -12.0f) };
        static readonly Vector2[] ChippedPillars = { new Vector2(-7.2f, 12.0f), new Vector2(12.0f, -2.4f), new Vector2(-12.0f, 7.2f) };
        static readonly Vector2   TiltedPillar   = new Vector2(-2.4f, -12.0f);
        const float TiltDeg = 2.2f;

        static readonly Vector2[] GoneBeams  = { new Vector2(1, 2.4f), new Vector2(1, 7.2f) };
        static readonly Vector2[] CrackBeams = { new Vector2(2, -12.0f), new Vector2(3, 2.4f), new Vector2(0, -7.2f) };

        [MenuItem("Tools/Dungeon/蜘蛛の巣部屋を組み立てる")]
        public static void Build()
        {
            if (!File.Exists(RoomFbx))
            {
                Debug.LogError("[SpiderWebRoomBuilder] FBX が無い: " + RoomFbx);
                return;
            }

            Material mFloor  = Mat("M_SWR_Floor");
            Material mWall   = Mat("M_SWR_Wall");
            Material mCeil   = Mat("M_SWR_Ceiling");
            Material mPillar = Mat("M_SWR_Pillar");
            Material mBeam   = Mat("M_SWR_Beam");
            Material mRubble = Mat("M_SWR_Rubble");

            var root = new GameObject("SpiderWebRoom");
            var module = root.AddComponent<DungeonModule>();
            module.kind = ModuleKind.Room;

            // ---------------- 殻 ----------------
            // 床・壁・天井を分けてあるのは、TopDown カメラのために独立に扱う必要があるから。
            // 1メッシュにまとめると詰む。
            AddMesh(root.transform, "Hall_Floor", mFloor, true);
            AddMesh(root.transform, "Hall_Ceiling_Aisle", mCeil, false);
            AddMesh(root.transform, "Hall_Clerestory", mWall, true);
            AddMesh(root.transform, "Hall_Ceiling_Nave", mCeil, false);

            // 外壁 4枚。ローカル +Z が外向き（DungeonRoomDresser の壁規約）
            for (int i = 0; i < 4; i++)
            {
                var w = AddMesh(root.transform, "Hall_Wall", mWall, true);
                w.name = "Wall_" + Tags[i];
                w.transform.localRotation = Quaternion.Euler(0f, SockYaw[i], 0f);
            }

            // ---------------- 列柱 ----------------
            // TopDown カメラ（高度 9.61 m）を柱（12.4 m）が貫く。**フェード対象**。
            // 消すのではなくフェードさせること（消すと巣が宙に浮く）。
            var colonnade = new GameObject("Colonnade_FadeInTopDown");
            colonnade.transform.SetParent(root.transform, false);

            var rnd = new System.Random(20260826);
            var ringPts = RingPoints();
            int nBroken = 0, nChipped = 0;
            for (int i = 0; i < ringPts.Count; i++)
            {
                Vector3 p = ringPts[i];
                var key = new Vector2(p.x, p.z);
                string src = "Pillar_Temple";
                if (Contains(BrokenPillars, key)) { src = "Pillar_Broken_B"; nBroken++; }
                else if (Contains(ChippedPillars, key)) { src = "Pillar_Chipped"; nChipped++; }

                var go = AddMesh(colonnade.transform, src, mPillar, true);
                go.name = "Pillar_" + i.ToString("00");
                go.transform.localPosition = p;
                float yaw = rnd.Next(4) * 90f;
                float tilt = Same(key, TiltedPillar) ? TiltDeg : 0f;
                go.transform.localRotation = Quaternion.Euler(tilt, yaw, 0f);
            }

            // ---------------- 梁 ----------------
            var arch = new GameObject("Architrave");
            arch.transform.SetParent(root.transform, false);
            int nBeam = 0, nGone = 0, nCrack = 0;
            for (int s = 0; s < 4; s++)
            {
                for (int k = 0; k < Bays.Length - 1; k++)
                {
                    float a = Bays[k];
                    var key = new Vector2(s, a);
                    if (Contains(GoneBeams, key)) { nGone++; continue; }   // 落ちたスパン
                    bool crack = Contains(CrackBeams, key);
                    var b = AddMesh(arch.transform, crack ? "Beam_Broken" : "Beam_Segment", mBeam, false);
                    b.name = "Beam_" + nBeam.ToString("00");
                    b.transform.localPosition = OnRing(s, a);
                    b.transform.localRotation = Quaternion.Euler(0f, BeamYaw(s), 0f);
                    if (crack) nCrack++;
                    nBeam++;
                }
            }

            // ---------------- 通路とソケット ----------------
            var tunnels = new GameObject("Tunnels");
            tunnels.transform.SetParent(root.transform, false);
            Mesh cube = PrimitiveMesh(PrimitiveType.Cube);

            for (int i = 0; i < 4; i++)
            {
                for (int k = 0; k < TunCount; k++)
                {
                    var seg = AddMesh(tunnels.transform, "Tunnel_Segment", mWall, true);
                    seg.name = "Tunnel_" + Tags[i] + "_" + k;
                    seg.transform.localPosition = Outs[i] * (HallOut + TunSeg * k);
                    seg.transform.localRotation = Quaternion.Euler(0f, SegYaw[i], 0f);
                }

                // 重なり判定用の床マーカー。**見えないが footprint には効く**（ガイド §2-3）
                float mid = HallOut + TunSeg * TunCount * 0.5f;
                var marker = new GameObject("Floor_Tunnel_" + Tags[i]);
                marker.transform.SetParent(tunnels.transform, false);
                marker.transform.localPosition = Outs[i] * mid + Vector3.up * 0.05f;
                marker.transform.localRotation = Quaternion.Euler(0f, SockYaw[i], 0f);
                marker.transform.localScale = new Vector3(TunWidth, 0.1f, TunSeg * TunCount);
                marker.AddComponent<MeshFilter>().sharedMesh = cube;
                var mr = marker.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mFloor;
                mr.enabled = false;   // 描画しない。bounds だけ使われる

                var sock = new GameObject("Socket_" + Tags[i]);
                sock.transform.SetParent(root.transform, false);
                sock.transform.localPosition = Outs[i] * SocketR;
                sock.transform.localRotation = Quaternion.Euler(0f, SockYaw[i], 0f);
                sock.AddComponent<DungeonSocket>();
            }

            // ---------------- 崩落の痕跡 ----------------
            // 落ちた柱の真下に、落ちた梁と瓦礫がある。**因果が絵で読める**ように置く
            var ruins = new GameObject("Ruins");
            ruins.transform.SetParent(root.transform, false);
            Ruin(ruins.transform, "Beam_Fallen",     mBeam,   new Vector3( 2.9f, 0f, -13.6f),  -8f);
            Ruin(ruins.transform, "Beam_Fallen",     mBeam,   new Vector3( 8.6f, 0f, -10.2f),  64f);
            Ruin(ruins.transform, "Rubble_Pile",     mRubble, new Vector3( 7.2f, 0f, -12.6f), -25f);
            Ruin(ruins.transform, "Rubble_Pile",     mRubble, new Vector3( 5.0f, 0f, -11.0f),  40f);
            Ruin(ruins.transform, "Pillar_Broken_A", mPillar, new Vector3(-15.2f, 0f,  6.0f), -20f);
            Ruin(ruins.transform, "Beam_Fallen",     mBeam,   new Vector3(-15.6f, 0f, -4.0f), -12f);
            Ruin(ruins.transform, "Rubble_Pile",     mRubble, new Vector3(-14.6f, 0f, 11.8f), -70f);

            string[] rubbleSet = { "Rubble_A", "Rubble_B", "Rubble_C" };
            for (int i = 0; i < 22; i++)   // 側廊
            {
                double t = rnd.NextDouble() * System.Math.PI * 2.0;
                double r = 12.8 + rnd.NextDouble() * 4.8;
                var go = Ruin(ruins.transform, rubbleSet[rnd.Next(3)], mRubble,
                    new Vector3((float)(System.Math.Cos(t) * r), 0f, (float)(System.Math.Sin(t) * r)),
                    (float)(rnd.NextDouble() * 360.0));
                if (go != null) go.name = "Rubble_" + i.ToString("00");
            }
            for (int i = 0; i < 10; i++)   // 身廊は少しだけ（走れる床を潰さない）
            {
                double t = rnd.NextDouble() * System.Math.PI * 2.0;
                double r = 4.0 + rnd.NextDouble() * 6.5;
                var go = Ruin(ruins.transform, rubbleSet[rnd.Next(2)], mRubble,
                    new Vector3((float)(System.Math.Cos(t) * r), 0f, (float)(System.Math.Sin(t) * r)),
                    (float)(rnd.NextDouble() * 360.0));
                if (go != null) go.name = "RubbleNave_" + i.ToString("00");
            }

            // ---------------- 明かり ----------------
            // 中央天井を閉じているので光源は自前で持つ。
            // **身廊＝明るい／側廊＝暗い** を作るのがこの2種の役目（巣は側廊にある）。
            var lights = new GameObject("Lights");
            lights.transform.SetParent(root.transform, false);

            var braziers = new GameObject("Braziers");
            braziers.transform.SetParent(lights.transform, false);
            float[] bx = { -6.4f, 6.4f };
            int nBrazier = 0;
            foreach (float x in bx)
                foreach (float z in bx)
                {
                    var b = AddMesh(braziers.transform, "Brazier", mPillar, true);
                    b.name = "Brazier_" + nBrazier.ToString("00");
                    b.transform.localPosition = new Vector3(x, 0f, z);
                    b.transform.localRotation = Quaternion.Euler(0f, (float)(rnd.NextDouble() * 90.0), 0f);
                    var lg = new GameObject("Light");
                    lg.transform.SetParent(b.transform, false);
                    lg.transform.localPosition = new Vector3(0f, 1.55f, 0f);
                    var li = lg.AddComponent<Light>();
                    li.type = LightType.Point;
                    li.color = new Color(1f, 0.60f, 0.26f, 1f);
                    li.intensity = 6.0f;
                    li.range = 16f;
                    // **影は焼かない。** ポイントライト1個で影マップ6枚使う。
                    // 火鉢4基だけで 2048 のシャドウアトラスが溢れる（実測）。
                    // 生成器が部屋を10個並べる前提なので、ここは最初から諦める。
                    li.shadows = LightShadows.None;
                    nBrazier++;
                }

            var torches = new GameObject("Torches");
            torches.transform.SetParent(lights.transform, false);
            Mesh torchMesh = FindMesh(PackDir + "Meshes/Torch_A.fbx", "Torch_A");
            Material mTorch = AssetDatabase.LoadAssetAtPath<Material>(PackDir + "Materials/M_Torch.mat");
            int nTorch = 0;
            for (int s = 0; s < 4; s++)
            {
                for (int k = 1; k < Bays.Length - 1; k++)   // 角の柱には付けない
                {
                    Vector3 outward = SideOut(s);
                    var t = new GameObject("Torch_" + nTorch.ToString("00"));
                    t.transform.SetParent(torches.transform, false);
                    t.transform.localPosition = OnRing(s, Bays[k]) + outward * 0.9f + Vector3.up * 3.0f;
                    t.transform.localRotation = Quaternion.LookRotation(outward, Vector3.up);
                    if (torchMesh != null)
                    {
                        var mo = new GameObject("Mesh");
                        mo.transform.SetParent(t.transform, false);
                        mo.AddComponent<MeshFilter>().sharedMesh = torchMesh;
                        var mr2 = mo.AddComponent<MeshRenderer>();
                        if (mTorch != null) mr2.sharedMaterial = mTorch;
                    }
                    var lg = new GameObject("Light");
                    lg.transform.SetParent(t.transform, false);
                    lg.transform.localPosition = new Vector3(0f, 0.45f, 0.25f);
                    var li = lg.AddComponent<Light>();
                    li.type = LightType.Point;
                    li.color = new Color(1f, 0.63f, 0.30f, 1f);
                    li.intensity = 2.0f;
                    li.range = 9f;
                    li.shadows = LightShadows.None;
                    nTorch++;
                }
            }

            // ---------------- 巣と蜘蛛の取り付け座標 ----------------
            var webs = new GameObject("WebAnchors");
            webs.transform.SetParent(root.transform, false);
            var drops = new GameObject("SpiderDropPoints");
            drops.transform.SetParent(root.transform, false);

            int low = 0, high = 0, gi = 0;
            for (int s = 0; s < 4; s++)
            {
                for (int k = 0; k < Gaps.Length; k++)
                {
                    Vector3 outward = SideOut(s);
                    // 巣は側廊側（狭い方）に寄せる。取る＝狭い所へ体を入れる
                    Vector3 baseP = OnRing(s, Gaps[k]) + outward * 0.9f;
                    var rot = Quaternion.LookRotation(-outward, Vector3.up);   // +Z が身廊向き

                    if (gi % 2 == 0)
                    {
                        var w = new GameObject("WebAnchor_Low_" + low.ToString("00"));
                        w.transform.SetParent(webs.transform, false);
                        w.transform.localPosition = baseP + Vector3.up * 1.8f;
                        w.transform.localRotation = rot;

                        // **必ず巣の真上。** 見ていない所から湧かせない
                        var d = new GameObject("SpiderDropPoint_" + low.ToString("00"));
                        d.transform.SetParent(drops.transform, false);
                        d.transform.localPosition = baseP + Vector3.up * (AisleZ - 0.2f);
                        d.transform.localRotation = rot;
                        low++;
                    }
                    else
                    {
                        var w = new GameObject("WebAnchor_High_" + high.ToString("00"));
                        w.transform.SetParent(webs.transform, false);
                        w.transform.localPosition = baseP + Vector3.up * 8.5f;
                        w.transform.localRotation = rot;
                        high++;
                    }
                    gi++;
                }
            }

            // ---------------- 保存 ----------------
            Directory.CreateDirectory(PrefabDir);
            AssetDatabase.DeleteAsset(OutPath);
            var saved = PrefabUtility.SaveAsPrefabAsset(root, OutPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = saved;
            EditorGUIUtility.PingObject(saved);
            Debug.Log("[SpiderWebRoomBuilder] 生成: " + OutPath
                + "\n  柱=" + ringPts.Count + "（折れ" + nBroken + " 欠け" + nChipped + "）"
                + " 梁=" + nBeam + "（落下" + nGone + " 折れ" + nCrack + "）"
                + " 火鉢=" + nBrazier + " 松明=" + nTorch
                + " 巣(取れる)=" + low + " 巣(飾り)=" + high
                + " ソケット半径=" + SocketR);
        }

        // ------------------------------------------------------------------
        static List<Vector3> RingPoints()
        {
            var pts = new List<Vector3>();
            for (int i = 0; i < Bays.Length; i++)
            {
                pts.Add(new Vector3(Bays[i], 0f,  Ring));
                pts.Add(new Vector3(Bays[i], 0f, -Ring));
            }
            for (int i = 1; i < Bays.Length - 1; i++)   // 角は上で入れてある
            {
                pts.Add(new Vector3( Ring, 0f, Bays[i]));
                pts.Add(new Vector3(-Ring, 0f, Bays[i]));
            }
            return pts;
        }

        static bool Same(Vector2 a, Vector2 b) => Mathf.Abs(a.x - b.x) < 0.05f && Mathf.Abs(a.y - b.y) < 0.05f;

        static bool Contains(Vector2[] set, Vector2 v)
        {
            for (int i = 0; i < set.Length; i++) if (Same(set[i], v)) return true;
            return false;
        }

        static GameObject Ruin(Transform parent, string meshName, Material mat, Vector3 pos, float yaw)
        {
            var go = AddMesh(parent, meshName, mat, true);
            if (go == null) return null;
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return go;
        }

        static GameObject AddMesh(Transform parent, string meshName, Material mat, bool addCollider)
        {
            Mesh mesh = FindMesh(RoomFbx, meshName);
            if (mesh == null)
            {
                Debug.LogWarning("[SpiderWebRoomBuilder] メッシュが無い: " + meshName);
                return null;
            }
            var go = new GameObject(meshName);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            if (addCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        static Mesh FindMesh(string fbx, string name)
        {
            Object[] all = AssetDatabase.LoadAllAssetsAtPath(fbx);
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i] as Mesh;
                if (m != null && m.name == name) return m;
            }
            return null;
        }

        static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/" + name + ".mat");
            if (m == null) Debug.LogWarning("[SpiderWebRoomBuilder] マテリアルが無い: " + name);
            return m;
        }

        static Mesh PrimitiveMesh(PrimitiveType type)
        {
            var tmp = GameObject.CreatePrimitive(type);
            Mesh m = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
            return m;
        }
    }
}
