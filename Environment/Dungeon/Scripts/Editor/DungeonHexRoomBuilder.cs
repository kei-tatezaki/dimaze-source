using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// 正六角形の部屋プレハブを組み立てるエディタツール。
    /// 床はこのツールが生成するメッシュ、壁とアーチは DungeonModularPack の既存プレハブを並べる。
    /// 南北の辺に開口を空けて DungeonSocket を置くので、そのまま ModularDungeonGenerator に食わせられる。
    ///
    /// Tools > Dungeon > Hex Room Builder
    /// </summary>
    public class DungeonHexRoomBuilder : EditorWindow
    {
        const string KitPrefabs = "Assets/_Project/RogueAI/Dungeonstagemodel/DungeonModularPack/Prefabs/";
        const string YogeMaterials = "Assets/Yoge/Textures/Stylized - Nature/Materials/";
        const string GrassRoomAssets = "Assets/_Project/RogueAI/Environment/GrassRoom/Prefabs/";

        [Header("形状")]
        public float apothem = 16f;          // 内接円半径 = 対辺距離の半分
        public float doorWidth = 4f;         // 南北の開口幅。PackCorridor の幅と合わせる
        public float wallThickness = 0.2f;
        public float floorThickness = 0.2f;
        public float floorUvScale = 4f;      // Tile_B が 4m で UV 1 周ぶんなので合わせる
        public bool placeCornerPillars = true;

        // 草
        public float corridorHalfWidth = 3f;
        public float grassSpacing = 1f;

        public string outputName = "PackRoom_HexGrass";
        public string outputFolder = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland";
        public string meshFolder = "Assets/_Project/RogueAI/Environment/Dungeon/Models/Grassland";

        public Material floorMaterial;
        public GameObject wallPrefab, archPrefab, pillarPrefab, chestPrefab;
        public readonly List<GameObject> grassPrefabs = new List<GameObject>();

        [MenuItem("Tools/Dungeon/Hex Room Builder")]
        static void Open() => GetWindow<DungeonHexRoomBuilder>("Hex Room Builder").minSize = new Vector2(420, 560);

        void OnEnable() => ResolveDefaults();

        void ResolveDefaults()
        {
            if (floorMaterial == null)
                floorMaterial = AssetDatabase.LoadAssetAtPath<Material>(YogeMaterials + "Texture_15_Diffuse2.mat");
            if (wallPrefab == null)
                wallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitPrefabs + "Wall_A.prefab");
            if (archPrefab == null)
                archPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitPrefabs + "Arch_A.prefab");
            if (pillarPrefab == null)
                pillarPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitPrefabs + "Pillar_A.prefab");

            if (grassPrefabs.Count == 0)
            {
                foreach (var n in new[] { "Grass_Tile_A", "Grass_Tile_B", "Grass_Tile_C" })
                {
                    var g = AssetDatabase.LoadAssetAtPath<GameObject>(GrassRoomAssets + n + ".prefab");
                    if (g != null) grassPrefabs.Add(g);
                }
            }

            if (chestPrefab == null)
                chestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/_Project/RogueAI/Items/Prefabs/P_GrassTreasureChest.prefab");
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("形状", EditorStyles.boldLabel);
            apothem = EditorGUILayout.FloatField(new GUIContent("内接円半径 (対辺の半分)"), apothem);
            EditorGUILayout.HelpBox(
                $"対辺 {apothem * 2f:0.##} m / 対角 {apothem * 4f / Mathf.Sqrt(3f):0.##} m / 辺の長さ {apothem * 2f / Mathf.Sqrt(3f):0.##} m\n" +
                $"床面積 約 {2f * Mathf.Sqrt(3f) * apothem * apothem:0} ㎡",
                MessageType.Info);
            doorWidth = EditorGUILayout.FloatField("南北の開口幅", doorWidth);
            placeCornerPillars = EditorGUILayout.Toggle("角に柱を立てる", placeCornerPillars);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("草", EditorStyles.boldLabel);
            corridorHalfWidth = EditorGUILayout.FloatField("中央通路の半幅", corridorHalfWidth);
            grassSpacing = EditorGUILayout.FloatField("草の間隔", grassSpacing);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("参照", EditorStyles.boldLabel);
            floorMaterial = (Material)EditorGUILayout.ObjectField("床マテリアル", floorMaterial, typeof(Material), false);
            wallPrefab = (GameObject)EditorGUILayout.ObjectField("壁", wallPrefab, typeof(GameObject), false);
            archPrefab = (GameObject)EditorGUILayout.ObjectField("アーチ", archPrefab, typeof(GameObject), false);
            pillarPrefab = (GameObject)EditorGUILayout.ObjectField("柱", pillarPrefab, typeof(GameObject), false);
            chestPrefab = (GameObject)EditorGUILayout.ObjectField("宝箱", chestPrefab, typeof(GameObject), false);
            EditorGUILayout.LabelField("草プレハブ", grassPrefabs.Count + " 件");

            EditorGUILayout.Space();
            outputName = EditorGUILayout.TextField("プレハブ名", outputName);
            outputFolder = EditorGUILayout.TextField("出力先", outputFolder);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(wallPrefab == null || archPrefab == null))
            {
                if (GUILayout.Button("Build", GUILayout.Height(32)))
                    Build();
            }
        }

        public void Build()
        {
            float radius = apothem * 2f / Mathf.Sqrt(3f);   // 外接円半径 = 辺の長さ
            float edgeLen = radius;

            var root = new GameObject(outputName);
            var module = root.AddComponent<DungeonModule>();
            module.kind = ModuleKind.Room;

            // ---- 床 ----
            Mesh floorMesh = BuildHexFloorMesh(radius, floorThickness, floorUvScale);
            Directory.CreateDirectory(meshFolder);
            string meshPath = $"{meshFolder}/{outputName}_Floor.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(floorMesh, meshPath);

            var floorGo = new GameObject("Floor_Hex");   // "floor" を含む名前が DungeonModule の床判定条件
            floorGo.transform.SetParent(root.transform, false);
            floorGo.AddComponent<MeshFilter>().sharedMesh = floorMesh;
            floorGo.AddComponent<MeshRenderer>().sharedMaterial = floorMaterial;
            var mc = floorGo.AddComponent<MeshCollider>();
            mc.sharedMesh = floorMesh;

            // ---- 辺ごとに壁 / 開口 ----
            // 辺 k の外向き法線は 60k+30 度。k=1 が北(+Z)、k=4 が南(-Z)。
            for (int k = 0; k < 6; k++)
            {
                float normalDeg = 60f * k + 30f;
                float rad = normalDeg * Mathf.Deg2Rad;
                var n = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                Vector3 t = Vector3.Cross(Vector3.up, n);           // 辺に沿った向き
                Quaternion rot = Quaternion.LookRotation(n, Vector3.up); // 規約: 壁の +Z が部屋の外向き
                Vector3 planeCenter = n * (apothem - wallThickness * 0.5f);

                bool isDoor = (k == 1 || k == 4);

                if (!isDoor)
                {
                    PlaceWallRun(root.transform, planeCenter, t, rot, -edgeLen * 0.5f, edgeLen, 5, $"Wall_{k}");
                }
                else
                {
                    float side = (edgeLen - doorWidth) * 0.5f;
                    PlaceWallRun(root.transform, planeCenter, t, rot, -edgeLen * 0.5f, side, 2, $"Wall_{k}a");
                    PlaceWallRun(root.transform, planeCenter, t, rot, doorWidth * 0.5f, side, 2, $"Wall_{k}b");

                    var arch = (GameObject)PrefabUtility.InstantiatePrefab(archPrefab, root.transform);
                    arch.name = "Arch";
                    arch.transform.localPosition = planeCenter;
                    arch.transform.localRotation = rot;

                    var socket = new GameObject(k == 1 ? "Socket_N" : "Socket_S");
                    socket.transform.SetParent(root.transform, false);
                    socket.transform.localPosition = n * apothem;
                    socket.transform.localRotation = rot;
                    socket.AddComponent<DungeonSocket>();
                }
            }

            // ---- 角の柱 ----
            if (placeCornerPillars && pillarPrefab != null)
            {
                for (int i = 0; i < 6; i++)
                {
                    float rad = 60f * i * Mathf.Deg2Rad;
                    var p = (GameObject)PrefabUtility.InstantiatePrefab(pillarPrefab, root.transform);
                    p.name = "Pillar";
                    p.transform.localPosition = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad)) * (radius - 0.3f);
                    p.transform.localRotation = Quaternion.Euler(0f, -60f * i, 0f);
                }
            }

            // ---- 草スキャッタ ----
            var field = root.AddComponent<DungeonGrassFieldRoom>();
            field.hexApothem = apothem;
            field.hexRotationDegrees = 0f;
            field.corridorHalfWidth = corridorHalfWidth;
            field.spacing = grassSpacing;
            field.grassPrefabs = new List<GameObject>(grassPrefabs);
            field.chestPrefab = chestPrefab;

            // ---- 保存 ----
            Directory.CreateDirectory(outputFolder);
            string prefabPath = $"{outputFolder}/{outputName}.prefab";
            AssetDatabase.DeleteAsset(prefabPath);
            var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = saved;
            EditorGUIUtility.PingObject(saved);
            Debug.Log($"[HexRoomBuilder] 生成: {prefabPath}");
        }

        /// <summary>辺に沿って壁を count 枚並べる。1 枚あたりの長さは length/count で、X スケールで詰める。</summary>
        void PlaceWallRun(Transform parent, Vector3 planeCenter, Vector3 tangent, Quaternion rot,
                          float startOffset, float length, int count, string label)
        {
            if (length <= 0.01f || count <= 0) return;

            float seg = length / count;
            float scaleX = seg / 4f;   // Wall_A の素の長さが 4m

            for (int i = 0; i < count; i++)
            {
                var w = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, parent);
                w.name = $"{label}_{i}";
                w.transform.localPosition = planeCenter + tangent * (startOffset + seg * i);
                w.transform.localRotation = rot;
                w.transform.localScale = new Vector3(scaleX, 1f, 1f);
            }
        }

        /// <summary>上面 y=0 の正六角形板。厚み分の側面と底面も張る。UV はワールド XZ / uvScale。</summary>
        static Mesh BuildHexFloorMesh(float radius, float thickness, float uvScale)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            Vector3[] top = new Vector3[6];
            Vector3[] bot = new Vector3[6];
            for (int i = 0; i < 6; i++)
            {
                float rad = 60f * i * Mathf.Deg2Rad;
                top[i] = new Vector3(Mathf.Cos(rad) * radius, 0f, Mathf.Sin(rad) * radius);
                bot[i] = top[i] + Vector3.down * thickness;
            }

            // 上面（中心からのファン）
            int centerTop = verts.Count;
            verts.Add(Vector3.zero); uvs.Add(Vector2.zero);
            for (int i = 0; i < 6; i++) { verts.Add(top[i]); uvs.Add(new Vector2(top[i].x / uvScale, top[i].z / uvScale)); }
            for (int i = 0; i < 6; i++)
            {
                tris.Add(centerTop);
                tris.Add(centerTop + 1 + ((i + 1) % 6));
                tris.Add(centerTop + 1 + i);
            }

            // 底面
            int centerBot = verts.Count;
            verts.Add(Vector3.down * thickness); uvs.Add(Vector2.zero);
            for (int i = 0; i < 6; i++) { verts.Add(bot[i]); uvs.Add(new Vector2(bot[i].x / uvScale, bot[i].z / uvScale)); }
            for (int i = 0; i < 6; i++)
            {
                tris.Add(centerBot);
                tris.Add(centerBot + 1 + i);
                tris.Add(centerBot + 1 + ((i + 1) % 6));
            }

            // 側面
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                int b = verts.Count;
                verts.Add(top[i]); verts.Add(top[j]); verts.Add(bot[j]); verts.Add(bot[i]);
                uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, thickness / uvScale)); uvs.Add(new Vector2(0f, thickness / uvScale));
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
            }

            var mesh = new Mesh { name = "HexFloor" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
