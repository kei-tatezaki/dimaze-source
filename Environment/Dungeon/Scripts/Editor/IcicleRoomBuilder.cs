using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using DungeonGen;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// つらら部屋のプレハブを組み立てる。
    ///
    /// 形は Blender で作ってあり（_blender/IcicleRoom.blend）、
    /// **岩棚とつららの配置も Blender 側で詰めてある**ので、そのレイアウトを
    /// JSON で受け取ってここで組み直す。手で 87 個並べ直すのは現実的でない。
    ///
    /// 座標変換: Blender(x, y, z) → Unity(x, z, y)。Blender は Z が上。
    ///
    /// 生成器に乗せるために必要なもの（Docs/DungeonRoom_AuthoringGuide.md §2）:
    /// ・ルートに <see cref="DungeonModule"/>
    /// ・出入口ごとに <see cref="DungeonSocket"/>（**forward = +Z が外向き**）
    /// ・名前に "floor" を含む Renderer（重なり判定とミニマップの footprint に使われる）
    ///   → **通路にも床マーカーが要る。** 洞窟の床だけだと 32m 四方しか footprint に
    ///     ならず、21.7m まで伸びた通路の上に別の部屋が置かれてしまう。
    /// </summary>
    public static class IcicleRoomBuilder
    {
        const string LayoutJson = "Assets/3D Assets/IcicleRoom_Layout.json";
        const string RoomFbx    = "Assets/3D Assets/IcicleRoom.fbx";
        const string IcicleFbx  = "Assets/3D Assets/Icicle_Set.fbx";
        const string MatDir     = "Assets/_Project/RogueAI/Environment/Dungeon/Models/IcicleRoom/Materials";
        const string PrefabDir  = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/IcicleRoom";
        const string OutPath    = PrefabDir + "/IcicleRoom.prefab";

        // 通路の寸法。Blender 側と同じ値であること。
        const float TunnelStart = 15.7f;
        const float SegLen      = 2.0f;
        const int   SegCount    = 3;
        const float SocketR     = TunnelStart + SegLen * SegCount;   // 21.7
        const float TunnelWidth = 4.0f;

        [System.Serializable] public class Entry
        {
            public string name;
            public string src;
            public float[] pos;
            public float rotY;
            public float[] scale;

            /// <summary>Blender(x,y,z) → Unity(x,z,y)</summary>
            public Vector3 UnityPos() { return new Vector3(pos[0], pos[2], pos[1]); }

            /// <summary>
            /// Blender の Z 回転は XY 平面での回転。Unity では XZ 平面 ＝ Y 軸回転。
            /// 軸の向きが反転するので符号を反転する。
            /// </summary>
            public Quaternion UnityRot() { return Quaternion.Euler(0f, -rotY, 0f); }

            /// <summary>Blender のスケール (sx, sy, sz) → Unity (sx, sz, sy)</summary>
            public Vector3 UnityScale()
            {
                if (scale == null || scale.Length < 3) return Vector3.one;
                return new Vector3(scale[0], scale[2], scale[1]);
            }
        }

        [System.Serializable] public class Layout
        {
            public List<Entry> shelves;
            public List<Entry> stems;
            public List<Entry> icicles;
            public List<Entry> bgIcicles;
        }

        [MenuItem("Tools/Dungeon/つらら部屋を組み立てる")]
        public static void Build()
        {
            if (!File.Exists(LayoutJson))
            {
                Debug.LogError("[IcicleRoomBuilder] レイアウト JSON が無い: " + LayoutJson +
                               "\nBlender 側で書き出してから実行すること。");
                return;
            }

            Layout layout = JsonUtility.FromJson<Layout>(File.ReadAllText(LayoutJson));
            if (layout == null) { Debug.LogError("[IcicleRoomBuilder] JSON の解釈に失敗"); return; }

            Material mRock  = LoadOrRock();
            Material mWater = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/M_CaveWater.mat");
            Material mIceBg = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/M_Icicle_Ice_BG.mat");

            var root = new GameObject("IcicleRoom");
            var module = root.AddComponent<DungeonModule>();
            module.kind = ModuleKind.Room;

            // ---------------- 洞窟の殻 ----------------
            // 床・壁・天井を**別オブジェクトに分けてある**のは、TopDown カメラのために
            // 岩棚と天井を独立に消せる必要があるから（設計書 §7-6）。1メッシュにまとめると詰む。
            AddMeshChild(root.transform, RoomFbx, "Cave_Floor",   mRock, true);
            AddMeshChild(root.transform, RoomFbx, "Cave_Wall",    mRock, true);
            AddMeshChild(root.transform, RoomFbx, "Cave_Ceiling", mRock, false);
            var water = AddMeshChild(root.transform, RoomFbx, "Cave_Water", mWater, false);
            if (water != null) water.name = "Cave_Water";   // "floor" を含めない（footprint に混ぜない）

            // ---------------- 通路 4方向 ----------------
            var tunnels = new GameObject("Tunnels");
            tunnels.transform.SetParent(root.transform, false);

            // (タグ, 外向きベクトル, 通路メッシュの yaw, ソケットの yaw)
            string[] tags   = { "E", "N", "W", "S" };
            Vector3[] outs  = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            float[] segYaw  = { 0f, -90f, 180f, 90f };    // Tunnel_Segment は +X に伸びる
            float[] sockYaw = { 90f, 0f, 270f, 180f };    // ソケットは +Z が外向き

            Mesh cube = PrimitiveMesh(PrimitiveType.Cube);

            for (int i = 0; i < 4; i++)
            {
                for (int k = 0; k < SegCount; k++)
                {
                    float d = TunnelStart + SegLen * k;
                    var seg = AddMeshChild(tunnels.transform, RoomFbx, "Tunnel_Segment", mRock, true);
                    seg.name = "Tunnel_" + tags[i] + "_" + k;
                    seg.transform.localPosition = outs[i] * d;
                    seg.transform.localRotation = Quaternion.Euler(0f, segYaw[i], 0f);
                }

                // 重なり判定用の床マーカー。**見えないが footprint には効く。**
                float mid = TunnelStart + SegLen * SegCount * 0.5f;
                var marker = new GameObject("Floor_Tunnel_" + tags[i]);
                marker.transform.SetParent(tunnels.transform, false);
                marker.transform.localPosition = outs[i] * mid + Vector3.up * 0.05f;
                marker.transform.localRotation = Quaternion.Euler(0f, sockYaw[i], 0f);
                marker.transform.localScale = new Vector3(TunnelWidth, 0.1f, SegLen * SegCount);
                marker.AddComponent<MeshFilter>().sharedMesh = cube;
                var mr = marker.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mRock;
                mr.enabled = false;   // 描画しない。bounds だけ使われる

                // ソケット
                var sock = new GameObject("Socket_" + tags[i]);
                sock.transform.SetParent(root.transform, false);
                sock.transform.localPosition = outs[i] * SocketR;
                sock.transform.localRotation = Quaternion.Euler(0f, sockYaw[i], 0f);
                sock.AddComponent<DungeonSocket>();
            }

            // ---------------- 岩棚と岩の柱 ----------------
            // TopDown カメラで**フェードさせる対象**なので、まとめて1つの親にぶら下げる。
            var shelves = new GameObject("Shelves_FadeInTopDown");
            shelves.transform.SetParent(root.transform, false);
            PlaceAll(layout.shelves, shelves.transform, RoomFbx, mRock, true);
            PlaceAll(layout.stems,   shelves.transform, RoomFbx, mRock, true);

            // ---------------- 背景の巨大つらら（落ちない） ----------------
            var bg = new GameObject("BackgroundIcicles_FadeInTopDown");
            bg.transform.SetParent(root.transform, false);
            PlaceAll(layout.bgIcicles, bg.transform, IcicleFbx, mIceBg, false);

            // ---------------- 落ちるつらら ----------------
            var icicles = new GameObject("Icicles");
            icicles.transform.SetParent(root.transform, false);
            int placed = 0;
            for (int i = 0; i < layout.icicles.Count; i++)
            {
                Entry e = layout.icicles[i];
                string variant = StripSuffix(e.src);                    // "Icicle_S_A"
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/" + variant + ".prefab");
                if (src == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(src, icicles.transform);
                go.transform.localPosition = e.UnityPos();
                go.transform.localRotation = e.UnityRot();
                go.transform.localScale    = e.UnityScale();
                go.name = "Icicle_" + placed.ToString("00");
                placed++;
            }

            Directory.CreateDirectory(PrefabDir);
            AssetDatabase.DeleteAsset(OutPath);
            var saved = PrefabUtility.SaveAsPrefabAsset(root, OutPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = saved;
            EditorGUIUtility.PingObject(saved);
            Debug.Log("[IcicleRoomBuilder] 生成: " + OutPath +
                      "  岩棚=" + layout.shelves.Count +
                      " 柱=" + layout.stems.Count +
                      " 落ちるつらら=" + placed +
                      " 背景つらら=" + layout.bgIcicles.Count);
        }

        // ------------------------------------------------------------------
        static void PlaceAll(List<Entry> list, Transform parent, string fbx, Material mat, bool collider)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                Entry e = list[i];
                var go = AddMeshChild(parent, fbx, StripSuffix(e.src), mat, collider);
                if (go == null) continue;
                go.name = e.name.Replace("asm_", "");
                go.transform.localPosition = e.UnityPos();
                go.transform.localRotation = e.UnityRot();
                go.transform.localScale    = e.UnityScale();
            }
        }

        /// <summary>Blender のメッシュ名は複製で ".001" が付く。FBX 側の名前に戻す。</summary>
        static string StripSuffix(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            int dot = s.LastIndexOf('.');
            if (dot > 0 && s.Length - dot == 4) return s.Substring(0, dot);
            return s;
        }

        static GameObject AddMeshChild(Transform parent, string fbx, string meshName,
                                       Material mat, bool addCollider)
        {
            Mesh mesh = FindMesh(fbx, meshName);
            if (mesh == null)
            {
                Debug.LogWarning("[IcicleRoomBuilder] メッシュが見つからない: " + meshName + " in " + fbx);
                return null;
            }
            var go = new GameObject(meshName);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            if (addCollider)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
            }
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

        static Material LoadOrRock()
        {
            string p = MatDir + "/M_CaveRock.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m != null) return m;
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", new Color(0.10f, 0.13f, 0.18f, 1f));
            m.SetFloat("_Smoothness", 0.12f);
            AssetDatabase.CreateAsset(m, p);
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
