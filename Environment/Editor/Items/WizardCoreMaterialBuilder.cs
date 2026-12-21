#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 素材「虚ろの核」（2026-11-13 夜・本人 20:41「別にウィザードの素材をドロップする様にしたい」）。
/// DIMAZE > Items > Build Wizard Core Material で、落ちている見た目・アイコン・道具データを作る（作り直す）。
/// 形はウィザードの頭の中で渦巻いている虚ろ（VoidHead の球と、その中の VoidCore の球）を、手で持てる大きさにした物。材質もウィザードと同じ。
/// 落とし方は <see cref="MaterialDropRules"/>。
/// </summary>
public static class WizardCoreMaterialBuilder
{
    public const string ItemId = MaterialDropRules.WizardCoreItemId;
    const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/WizardCore";
    const string IconPngPath = ArtFolder + "/WizardCore_Icon.png";
    const string SrcDrop = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Knuckle.prefab";
    const string SrcIcon = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Knuckle.prefab";
    const string SrcItem = "Assets/_Project/RogueAI/Items/Data/Item_Pebble.asset";
    const string DropPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_WizardCore.prefab";
    const string IconPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_WizardCore.prefab";
    const string ItemPath = "Assets/_Project/RogueAI/Items/Resources/ItemDataExtra/Item_WizardCore.asset";

    public static float OuterSize = 0.22f;   // 外の球の直径（m）
    public static float InnerRatio = 0.55f;  // 中の核の大きさ（外に対して）

    [MenuItem("DIMAZE/Items/Build Wizard Core Material")]
    public static void BuildAll()
    {
        EnsureFolder(ArtFolder);
        Material head = FindMat("Mat_WizardVoidHead"), core = FindMat("Mat_WizardVoidCore");
        Mesh sphere = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx") ?? Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        if (sphere == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
        }
        if (head == null || core == null || sphere == null) { Debug.LogError("[WizardCore] 材質か球が見つからない"); return; }
        CopyIfMissing(SrcDrop, DropPath);
        CopyIfMissing(SrcIcon, IconPath);
        CopyIfMissing(SrcItem, ItemPath);
        AssetDatabase.SaveAssets();
        var item = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPath);
        BuildVisualPrefab(DropPath, "DropItem_WizardCore", sphere, head, core, OuterSize, new Vector3(0f, OuterSize * 0.5f + 0.02f, 0f), item, true);
        BuildVisualPrefab(IconPath, "Icon_WizardCore", sphere, head, core, OuterSize * 3f, Vector3.zero, null, false);
        // アイコンは手で描いた物（渦巻く紫の核）を使う。ウィザードの霧のシェーダーは撮ると黒い塊にしか写らなかった。無い時だけ撮る
        Sprite icon = System.IO.File.Exists(IconPngPath) && KeepHandIcon ? LoadIconSprite() : BakeIcon(sphere, head, core);
        if (item != null)
        {
            item.itemId = ItemId;
            item.displayName = "虚ろの核";
            item.description = "ウィザードの頭の中で渦巻いていた黒い核。持つと指先が冷える。杖や魔法の道具の材料になる（合成はまだ）。";
            item.itemCategory = ItemCategory.None;
            item.rarityDisplayNames = new string[0];
            item.iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(IconPath);
            item.icon = icon;
            item.maxStack = 20;
            item.baseSellPrice = 20;
            item.baseBuyPrice = 0;
            var so = new SerializedObject(item);
            so.FindProperty("worldDropPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(DropPath);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(item);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[WizardCore] 作った: {ItemPath}");
    }

    static void BuildVisualPrefab(string path, string name, Mesh sphere, Material head, Material core, float size, Vector3 pos, ItemData item, bool isDrop)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                foreach (var fx in vis.GetComponentsInChildren<ClawGauntletFx>(true)) Object.DestroyImmediate(fx);
                for (int i = vis.childCount - 1; i >= 0; i--) Object.DestroyImmediate(vis.GetChild(i).gameObject);
                vis.GetComponent<MeshFilter>().sharedMesh = sphere;
                vis.GetComponent<MeshRenderer>().sharedMaterials = new[] { head };
                vis.localRotation = Quaternion.identity;
                vis.localPosition = pos;
                vis.localScale = Vector3.one * size;
                var c = new GameObject("Core");
                c.transform.SetParent(vis, false);
                c.transform.localScale = Vector3.one * InnerRatio;
                c.AddComponent<MeshFilter>().sharedMesh = sphere;
                c.AddComponent<MeshRenderer>().sharedMaterial = core;
                c.layer = vis.gameObject.layer;
            }
            if (isDrop)
            {
                var w = root.GetComponentInChildren<WorldDroppedItem>(true);
                if (w != null)
                {
                    var so = new SerializedObject(w);
                    so.FindProperty("itemId").stringValue = ItemId;
                    so.FindProperty("itemData").objectReferenceValue = item;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            root.name = name;
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static Sprite BakeIcon(Mesh sphere, Material head, Material core)
    {
        const int size = 256;
        var scene = EditorSceneManager.NewPreviewScene();
        var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
        try
        {
            var go = new GameObject("Core");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<MeshFilter>().sharedMesh = sphere;
            go.AddComponent<MeshRenderer>().sharedMaterial = head;
            var inner = new GameObject("Inner");
            inner.transform.SetParent(go.transform, false);
            inner.transform.localScale = Vector3.one * InnerRatio;
            inner.AddComponent<MeshFilter>().sharedMesh = sphere;
            inner.AddComponent<MeshRenderer>().sharedMaterial = core;
            var lg = new GameObject("Light");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lg, scene);
            var light = lg.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.4f;
            lg.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var cg = new GameObject("Cam");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cg, scene);
            var cam = cg.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = true; cam.orthographicSize = 0.6f;
            cam.transform.position = new Vector3(0f, 0f, -3f);
            cam.nearClipPlane = 0.01f; cam.farClipPlane = 10f;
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

    public static bool KeepHandIcon = true;

    static Sprite LoadIconSprite()
    {
        AssetDatabase.ImportAsset(IconPngPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(IconPngPath) as TextureImporter;
        if (imp != null && imp.textureType != TextureImporterType.Sprite)
        {
            imp.textureType = TextureImporterType.Sprite; imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true; imp.mipmapEnabled = false; imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(IconPngPath);
    }

    static Material FindMat(string name)
    {
        foreach (var g in AssetDatabase.FindAssets(name + " t:Material"))
        {
            var p = AssetDatabase.GUIDToAssetPath(g);
            if (System.IO.Path.GetFileNameWithoutExtension(p) == name) return AssetDatabase.LoadAssetAtPath<Material>(p);
        }
        return null;
    }

    static void CopyIfMissing(string src, string dst)
    {
        if (AssetDatabase.LoadMainAssetAtPath(dst) != null) return;
        if (!AssetDatabase.CopyAsset(src, dst)) Debug.LogError($"[WizardCore] 写せなかった: {src} → {dst}");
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
