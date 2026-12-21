#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 素材「ゴロツキの殻」（2026-11-13 夜・本人「武器とかごろつきの殻などの素材をアイテムにして、ちゃんと落ちるようにする」）。
/// DIMAZE > Items > Build Gorotsuki Shell Material で、落ちている見た目・アイコン・道具データを作る（作り直す）。
/// 形はゴロツキの殻の板そのまま（GorotsukiShellPlates.BakePlatesMesh）を手で持てる大きさに縮めた物。材質も殻と同じ。
/// 落とし方は <see cref="MaterialDropRules"/>。
/// </summary>
public static class GorotsukiShellMaterialBuilder
{
    public const string ItemId = MaterialDropRules.ShellItemId;
    const string GorotsukiPrefabPath = "Assets/_Project/RogueAI/Characters/Enemies/Gorotsuki/ゴロツキ.prefab";
    const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/GorotsukiShell";
    const string MeshPath = ArtFolder + "/GorotsukiShellPiece.mesh";
    const string IconPngPath = ArtFolder + "/GorotsukiShell_Icon.png";

    const string SrcDrop = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Knuckle.prefab";
    const string SrcIcon = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Knuckle.prefab";
    const string SrcItem = "Assets/_Project/RogueAI/Items/Data/Item_Pebble.asset";

    const string DropPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_GorotsukiShell.prefab";
    const string IconPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_GorotsukiShell.prefab";
    const string ItemPath = "Assets/_Project/RogueAI/Items/Resources/ItemDataExtra/Item_GorotsukiShell.asset";

    public static float PieceLength = 0.32f;   // 落ちている殻の長さ（m）。0.55 は籠手より大きく見えた
    public static int MaxStack = 20;
    public static int SellPrice = 15;

    [MenuItem("DIMAZE/Items/Build Gorotsuki Shell Material")]
    public static void BuildAll()
    {
        EnsureFolder(ArtFolder);
        Mesh mesh = BuildMesh(out Material shellMat);
        if (mesh == null) { Debug.LogError("[GorotsukiShell] 殻のメッシュが取れなかった"); return; }
        var mats = new[] { shellMat };
        CopyIfMissing(SrcDrop, DropPath);
        CopyIfMissing(SrcIcon, IconPath);
        CopyIfMissing(SrcItem, ItemPath);
        AssetDatabase.SaveAssets();
        var item = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPath);
        BuildDrop(mesh, mats, item);
        BuildIcon(mesh, mats);
        Sprite icon = BakeIconSprite(mesh, shellMat);
        UpdateItem(item, icon);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[GorotsukiShell] 作った: 頂点 {mesh.vertexCount}・{ItemPath}");
    }

    static Mesh BuildMesh(out Material shellMat)
    {
        shellMat = null;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GorotsukiPrefabPath);
        if (prefab == null) return null;
        var srcPlates = prefab.GetComponentInChildren<GorotsukiShellPlates>(true);
        if (srcPlates != null) shellMat = new SerializedObject(srcPlates).FindProperty("shellMaterial").objectReferenceValue as Material;
        Mesh baked = null; Vector3 bodyCenter = Vector3.zero;
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var plates = go.GetComponentInChildren<GorotsukiShellPlates>(true);
            if (plates != null) baked = plates.BakePlatesMesh(out bodyCenter);
            if (shellMat == null)
            {
                var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null) shellMat = smr.sharedMaterial;
            }
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
        if (baked == null) return null;

        // 殻の真ん中を原点に、いちばん長い向きが PieceLength になるよう縮める（形はそのまま）
        Vector3[] v = baked.vertices;
        Bounds b = new Bounds(v[0], Vector3.zero);
        foreach (var p in v) b.Encapsulate(p);
        float s = PieceLength / Mathf.Max(1e-5f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
        float floorY = b.min.y;
        for (int i = 0; i < v.Length; i++) { Vector3 p = v[i] - b.center; p.y = v[i].y - floorY; v[i] = p * s; }

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool isNew = mesh == null;
        if (isNew) mesh = new Mesh();
        mesh.Clear();
        mesh.name = "GorotsukiShellPiece";
        if (v.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = v; mesh.normals = baked.normals; mesh.uv = baked.uv; mesh.triangles = baked.triangles;
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        Object.DestroyImmediate(baked);
        if (isNew) AssetDatabase.CreateAsset(mesh, MeshPath); else EditorUtility.SetDirty(mesh);
        return mesh;
    }

    static void BuildDrop(Mesh mesh, Material[] mats, ItemData item)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(DropPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                vis.GetComponent<MeshFilter>().sharedMesh = mesh;
                vis.GetComponent<MeshRenderer>().sharedMaterials = mats;
                foreach (var fx in vis.GetComponentsInChildren<ClawGauntletFx>(true)) Object.DestroyImmediate(fx);
                vis.localRotation = Quaternion.identity;   // 背（棘）を上に
                vis.localPosition = new Vector3(0f, 0.05f, 0f);
                vis.localScale = Vector3.one;
            }
            var w = root.GetComponentInChildren<WorldDroppedItem>(true);
            if (w != null)
            {
                var so = new SerializedObject(w);
                so.FindProperty("itemId").stringValue = ItemId;
                so.FindProperty("itemData").objectReferenceValue = item;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            root.name = "DropItem_GorotsukiShell";
            PrefabUtility.SaveAsPrefabAsset(root, DropPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void BuildIcon(Mesh mesh, Material[] mats)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(IconPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                vis.GetComponent<MeshFilter>().sharedMesh = mesh;
                vis.GetComponent<MeshRenderer>().sharedMaterials = mats;
                vis.localRotation = Quaternion.Euler(-30f, 35f, 0f);
                vis.localScale = Vector3.one * 2.2f;
            }
            root.name = "Icon_GorotsukiShell";
            PrefabUtility.SaveAsPrefabAsset(root, IconPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static Sprite BakeIconSprite(Mesh mesh, Material mat)
    {
        const int size = 256;
        var scene = EditorSceneManager.NewPreviewScene();
        var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
        try
        {
            var go = new GameObject("Shell");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.transform.rotation = Quaternion.Euler(-35f, 40f, 0f);   // 斜め上から、棘の並びが見える向き
            var lg = new GameObject("Light");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lg, scene);
            var light = lg.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.6f;
            lg.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var cg = new GameObject("Cam");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cg, scene);
            var cam = cg.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = true;
            Bounds b = go.GetComponent<MeshRenderer>().bounds;
            cam.orthographicSize = Mathf.Max(b.extents.x, b.extents.y) * 1.1f;
            cam.transform.position = b.center - Vector3.forward * (b.extents.magnitude + 1f);
            cam.transform.rotation = Quaternion.identity;
            cam.nearClipPlane = 0.01f; cam.farClipPlane = b.extents.magnitude * 2f + 3f;
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            System.IO.File.WriteAllBytes(IconPngPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(rt);
        }
        AssetDatabase.ImportAsset(IconPngPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(IconPngPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(IconPngPath);
    }

    static void UpdateItem(ItemData d, Sprite icon)
    {
        if (d == null) return;
        d.itemId = ItemId;
        d.displayName = "ゴロツキの殻";
        d.description = "倒れたゴロツキの背から剥がれた殻の板。棘がまだ硬い。籠手や防具の材料になる（合成はまだ）。";
        d.itemCategory = ItemCategory.None;
        d.rarityDisplayNames = new string[0];
        d.iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(IconPath);
        d.icon = icon;
        d.maxStack = MaxStack;
        d.baseSellPrice = SellPrice;
        d.baseBuyPrice = 0;
        var so = new SerializedObject(d);
        so.FindProperty("worldDropPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(DropPath);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(d);
    }

    static void CopyIfMissing(string src, string dst)
    {
        if (AssetDatabase.LoadMainAssetAtPath(dst) != null) return;
        EnsureFolder(System.IO.Path.GetDirectoryName(dst).Replace('\\', '/'));
        if (!AssetDatabase.CopyAsset(src, dst)) Debug.LogError($"[GorotsukiShell] 写せなかった: {src} → {dst}");
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif
