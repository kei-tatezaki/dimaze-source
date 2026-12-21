#if UNITY_EDITOR
using RockBuilder;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Rock Builder で魔石ビジュアルを生成し、DropItem_MagicStone_Faint に適用する。
/// 形状をいじりたい場合は Tools → RockBuilder → Gemstones から調整後、再度 Bake する。
/// </summary>
public static class MagicStoneRockBuilderBake
{
    const string MeshPath = "Assets/_Project/RogueAI/Items/Art/MagicStone/MagicStone_Faint.mesh";
    const string MaterialPath = "Assets/Rock Builder/Assets/Materials/RB_MAT_Pulsing_Gem.mat";
    const string DropItemPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_MagicStone_Faint.prefab";

    [MenuItem("RogueAI/Items/Bake Magic Stone Visual (Rock Builder)")]
    public static void BakeAndApply()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            EditorUtility.DisplayDialog(
                "Magic Stone Bake",
                "Rock Builder マテリアルが見つかりません:\n" + MaterialPath,
                "OK");
            return;
        }

        Mesh mesh = BakeMesh();
        if (mesh == null)
            return;

        if (!ApplyToDropItem(mesh, material))
            return;

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog(
            "Magic Stone Bake",
            "微かな魔石の見た目を更新しました。\n"
            + "形状を変える場合は Tools → RockBuilder → Gemstones で調整し、再度このメニューを実行してください。",
            "OK");
    }

    [MenuItem("Tools/RockBuilder/Open Rock Builder Window")]
    static void OpenRockBuilder()
    {
        EditorApplication.ExecuteMenuItem("Tools/RockBuilder");
    }

    static Mesh BakeMesh()
    {
        EnsureFolder("Assets/_Project/RogueAI/Items/Art");
        EnsureFolder("Assets/_Project/RogueAI/Items/Art/MagicStone");

        var temp = new GameObject("MagicStone_Faint_BakeTemp");
        try
        {
            Crystal crystal = temp.AddComponent<Crystal>();
            crystal.radius = 0.22f;
            crystal.height = 0.38f;
            crystal.heightPeak = 0.12f;
            crystal.edges = 6;
            crystal.smoothFlag = true;
            crystal.colliderFlag = false;
            crystal.lodCount = 0;
            temp.transform.position = Vector3.zero;

            crystal.vertexPositions = CrystalMeshGenerator.Instance.CreateVertexPositions(crystal);
            crystal.mesh = CrystalMeshGenerator.Instance.CreateMesh(crystal);

            Mesh source = crystal.GetComponent<MeshFilter>().sharedMesh;
            if (source == null)
            {
                EditorUtility.DisplayDialog("Magic Stone Bake", "メッシュ生成に失敗しました。", "OK");
                return null;
            }

            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (existing != null)
                AssetDatabase.DeleteAsset(MeshPath);

            Mesh assetMesh = Object.Instantiate(source);
            assetMesh.name = "MagicStone_Faint";
            AssetDatabase.CreateAsset(assetMesh, MeshPath);
            return assetMesh;
        }
        finally
        {
            Object.DestroyImmediate(temp);
        }
    }

    static bool ApplyToDropItem(Mesh mesh, Material material)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(DropItemPath);
        if (root == null)
        {
            EditorUtility.DisplayDialog("Magic Stone Bake", "DropItem Prefab が見つかりません:\n" + DropItemPath, "OK");
            return false;
        }

        try
        {
            Transform visual = root.transform.Find("Visual");
            if (visual == null)
            {
                EditorUtility.DisplayDialog("Magic Stone Bake", "DropItem 内に Visual がありません。", "OK");
                return false;
            }

            MeshFilter filter = visual.GetComponent<MeshFilter>();
            MeshRenderer renderer = visual.GetComponent<MeshRenderer>();
            if (filter == null || renderer == null)
            {
                EditorUtility.DisplayDialog("Magic Stone Bake", "Visual に MeshFilter / MeshRenderer がありません。", "OK");
                return false;
            }

            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;

            PrefabUtility.SaveAsPrefabAsset(root, DropItemPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;

        string parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
        string name = System.IO.Path.GetFileName(path);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
#endif
