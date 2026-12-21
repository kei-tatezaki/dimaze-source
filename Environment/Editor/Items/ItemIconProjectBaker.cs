#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// iconPrefab / 装備 3D モデルを Items/Icons に PNG として書き出し、ItemData.icon に割り当てる。
/// </summary>
public static class ItemIconProjectBaker
{
    const int TextureSize = 256;
    const int BakeLayer = 31;
    const string IconsFolder = "Assets/_Project/RogueAI/Items/Icons";

    static GameObject _root;
    static Transform _stage;
    static Camera _camera;
    static Light _light;
    static RenderTexture _renderTexture;
    static Texture2D _readTexture;

    [MenuItem("Tools/Items/Bake Missing Weapon Icons")]
    public static void BakeMissingWeaponIconsMenu()
    {
        BakeMissingWeaponIcons();
    }

    [MenuItem("Tools/Items/Bake Healing Mushroom Icon")]
    public static void BakeHealingMushroomIconMenu()
    {
        BakeHealingMushroomIcon();
    }

    /// <summary>Unity -batchmode -executeMethod ItemIconProjectBaker.BakeHealingMushroomIcon</summary>
    public static void BakeHealingMushroomIcon()
    {
        const string itemPath = "Assets/_Project/RogueAI/Items/Data/Item_HealingMushroom.asset";
        var itemData = AssetDatabase.LoadAssetAtPath<ItemData>(itemPath);
        if (itemData == null)
        {
            Debug.LogError($"[ItemIconProjectBaker] ItemData が見つかりません: {itemPath}");
            return;
        }

        if (BakeAndAssign(itemData))
            AssetDatabase.SaveAssets();
    }

    /// <summary>Unity -batchmode -executeMethod ItemIconProjectBaker.BakeMissingWeaponIcons</summary>
    public static void BakeMissingWeaponIcons()
    {
        int baked = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:ItemData"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var itemData = AssetDatabase.LoadAssetAtPath<ItemData>(path);
            if (itemData == null || itemData.itemCategory != ItemCategory.Weapon)
                continue;
            if (itemData.icon != null)
                continue;
            if (ResolveBakePrefab(itemData) == null)
                continue;

            if (BakeAndAssign(itemData))
                baked++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[ItemIconProjectBaker] Baked {baked} weapon icon(s).");
    }

    public static bool BakeAndAssign(ItemData itemData)
    {
        if (itemData == null)
            return false;

        string fileStem = SanitizeFileName(string.IsNullOrEmpty(itemData.itemId) ? itemData.name : itemData.itemId);
        string assetPath = $"{IconsFolder}/{fileStem}_Icon.png";
        return BakeAndAssign(itemData, assetPath);
    }

    public static bool BakeAndAssign(ItemData itemData, string assetPath)
    {
        if (itemData == null)
            return false;

        GameObject prefab = ResolveBakePrefab(itemData);
        if (prefab == null)
        {
            Debug.LogWarning($"[ItemIconProjectBaker] {itemData.name}: iconPrefab / weaponBodyPrefab がありません。");
            return false;
        }

        ItemIconBakeProfile profile = prefab.GetComponent<ItemIconBakeProfile>();
        Texture2D baked = BakePrefab(prefab, profile);
        if (baked == null)
        {
            Debug.LogWarning($"[ItemIconProjectBaker] {itemData.name}: ベイクに失敗しました。");
            return false;
        }

        Directory.CreateDirectory(Path.GetFullPath(IconsFolder));

        byte[] png = baked.EncodeToPNG();
        File.WriteAllBytes(assetPath, png);
        Object.DestroyImmediate(baked);

        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        ConfigureSpriteImport(assetPath);

        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        if (sprite == null)
        {
            Debug.LogWarning($"[ItemIconProjectBaker] {itemData.name}: Sprite の読み込みに失敗: {assetPath}");
            return false;
        }

        itemData.icon = sprite;
        EditorUtility.SetDirty(itemData);
        Debug.Log($"[ItemIconProjectBaker] {itemData.name} → {assetPath}");
        return true;
    }

    static GameObject ResolveBakePrefab(ItemData itemData)
    {
        if (itemData == null)
            return null;

        if (itemData.iconPrefab != null)
            return itemData.iconPrefab;

        return itemData.weaponBodyPrefab;
    }

    static Texture2D BakePrefab(GameObject prefab, ItemIconBakeProfile profile)
    {
        if (prefab.GetComponentInChildren<MeshRenderer>(true) == null
            && prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
            return null;

        EnsureStage();

        GameObject instance = Object.Instantiate(prefab, _stage);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;

        try
        {
            PrepareIconBakeInstance(instance);
            SetLayerRecursive(instance, BakeLayer);

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return null;

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            float maxExtent = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z) * 2f;
            if (maxExtent < 0.001f)
                maxExtent = 1f;

            ConfigureCameraForBounds(bounds, maxExtent, profile);

            var previousMask = _camera.cullingMask;
            _camera.cullingMask = 1 << BakeLayer;
            _light.enabled = true;
            _camera.Render();
            _light.enabled = false;
            _camera.cullingMask = previousMask;

            RenderTexture previousActive = RenderTexture.active;
            RenderTexture.active = _renderTexture;
            _readTexture.ReadPixels(new Rect(0, 0, TextureSize, TextureSize), 0, 0);
            _readTexture.Apply();
            RenderTexture.active = previousActive;

            var bakedTexture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
            bakedTexture.SetPixels(_readTexture.GetPixels());
            bakedTexture.Apply();
            return bakedTexture;
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    static void ConfigureCameraForBounds(Bounds bounds, float maxExtent, ItemIconBakeProfile profile)
    {
        Vector3 size = bounds.size;
        float horizontal = Mathf.Max(size.x, size.z);
        float vertical = size.y;
        bool verticalBlade = vertical > horizontal * 1.12f;

        float zoomScale = profile != null
            ? profile.zoom
            : verticalBlade ? 0.15f : 0.42f;
        _camera.orthographicSize = maxExtent * zoomScale;

        float tipFocus = profile != null ? profile.tipFocus : 0.85f;
        Vector3 focus = bounds.center;
        if (verticalBlade || tipFocus > 0.001f)
        {
            Vector3 tip = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            focus = Vector3.Lerp(bounds.center, tip, tipFocus);
        }

        Vector3 viewDir = profile != null
            ? Quaternion.Euler(profile.viewEuler) * Vector3.back
            : verticalBlade
                ? new Vector3(0.32f, 0.12f, -1f).normalized
                : new Vector3(0.35f, 0.45f, -1f).normalized;

        float distance = profile != null ? profile.cameraDistance : 0.55f;
        _camera.transform.position = focus + viewDir.normalized * (maxExtent + distance);
        _camera.transform.LookAt(focus);
    }

    static void ConfigureSpriteImport(string assetPath)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
            return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Compressed;
        importer.SaveAndReimport();
    }

    static string SanitizeFileName(string value)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        return value.Replace(' ', '_');
    }

    static void EnsureStage()
    {
        if (_root != null)
            return;

        _root = new GameObject("ItemIconProjectBaker");
        _root.hideFlags = HideFlags.HideAndDontSave;

        _stage = new GameObject("Stage").transform;
        _stage.SetParent(_root.transform, false);
        _stage.position = new Vector3(10000f, 10000f, 10000f);

        var cameraGo = new GameObject("Camera");
        cameraGo.transform.SetParent(_root.transform, false);
        _camera = cameraGo.AddComponent<Camera>();
        _camera.enabled = false;
        _camera.orthographic = true;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _camera.nearClipPlane = 0.01f;
        _camera.farClipPlane = 32f;
        _camera.allowMSAA = false;
        _camera.allowHDR = false;

        var lightGo = new GameObject("Light");
        lightGo.transform.SetParent(_root.transform, false);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Directional;
        _light.intensity = 1.15f;
        _light.cullingMask = 1 << BakeLayer;
        _light.enabled = false;
        _light.transform.rotation = Quaternion.Euler(42f, -35f, 0f);

        _renderTexture = new RenderTexture(TextureSize, TextureSize, 16, RenderTextureFormat.ARGB32)
        {
            antiAliasing = 1
        };
        _renderTexture.Create();
        _camera.targetTexture = _renderTexture;

        _readTexture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
    }

    static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        Transform root = go.transform;
        for (int i = 0; i < root.childCount; i++)
            SetLayerRecursive(root.GetChild(i).gameObject, layer);
    }

    static void PrepareIconBakeInstance(GameObject instance)
    {
        if (instance == null)
            return;

        WeaponEquipAnchor.StripDropOnlyVisualChildrenForHandAttach(instance.transform);

        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
        {
            if (collider != null)
                collider.enabled = false;
        }

        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null)
                continue;

            string objectName = renderer.gameObject.name ?? string.Empty;
            if (objectName.IndexOf("Trail", System.StringComparison.OrdinalIgnoreCase) >= 0)
                renderer.gameObject.SetActive(false);
        }
    }
}
#endif
