using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// DIM DECOY のクールダウン HUD を Main Canvas.prefab の中に実体として組み立てる。
///
/// 実行時生成をやめて本物の GameObject にしてあるので、
/// 再生前から Scene / Game ビューに出るし、位置も色も Inspector で直接いじれる。
///
/// 一度組み立てたら、このスクリプトは基本的に使わない。
/// 作り直したいときだけ メニューから実行する（既存を消して作り直す）。
/// </summary>
[InitializeOnLoad]
static class PlayerDimDecoyCooldownHudBuilder
{
    const string RanKey = "DIMAZE.DimDecoyHudBuilder.Ran";

    static PlayerDimDecoyCooldownHudBuilder()
    {
        // まだ無いときだけ1回置く。以降は触らない（手で動かした位置を壊さないため）。
        if (SessionState.GetBool(RanKey, false))
            return;

        SessionState.SetBool(RanKey, true);
        EditorApplication.delayCall += () => BuildInternal(rebuild: false, auto: true);
    }

    const string MainCanvasPrefabPath =
        "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    const string PlaceholderIconPath =
        "Assets/_Project/RogueAI/UI/Textures/DimDecoyPlaceholderIcon.png";

    const string HudObjectName = "DimDecoyCooldownHud";
    const string PlayerPanelName = "PlayerPanel";

    /// <summary>
    /// 四角の一辺（px, 1920x1080 基準）。
    /// 72 は小さすぎたので 120。ここを変えて「組み立て直す」と、
    /// 枠の太さも文字サイズもこれに追従して作り直される。
    /// </summary>
    const float BoxSize = 120f;

    /// <summary>枠線の太さ。箱の大きさに対する比で決める。</summary>
    static float BorderThickness => Mathf.Max(2f, BoxSize * 0.03f);

    /// <summary>アイコンの内側余白。</summary>
    static float IconPadding => BoxSize * 0.14f;

    // アイテム取得フィードは (24, -240) から下へ最大 348px。既定はその下。
    static readonly Vector2 DefaultAnchoredPosition = new(24f, -610f);

    [MenuItem("DIMAZE/DIM Decoy/クールダウンHUDを組み立てる")]
    static void Build() => BuildInternal(rebuild: false, auto: false);

    [MenuItem("DIMAZE/DIM Decoy/クールダウンHUDを組み立て直す")]
    static void Rebuild() => BuildInternal(rebuild: true, auto: false);

    static void BuildInternal(bool rebuild, bool auto)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainCanvasPrefabPath);
        if (prefab == null)
        {
            if (!auto)
                Debug.LogError($"[DimDecoyHudBuilder] Main Canvas プレハブが見つからない: {MainCanvasPrefabPath}");
            return;
        }

        // プレハブモードで開いている最中に外から保存すると編集内容とぶつかる。
        var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && stage.assetPath == MainCanvasPrefabPath)
        {
            Debug.LogWarning(
                "[DimDecoyHudBuilder] Main Canvas をプレハブモードで開いている間は組み立てません。"
                + " 閉じてから メニュー DIMAZE/DIM Decoy/クールダウンHUDを組み立てる を実行してください。");
            return;
        }

        Sprite icon = EnsurePlaceholderIcon();
        Sprite solid = GetBuiltinUiSprite();

        GameObject contents = PrefabUtility.LoadPrefabContents(MainCanvasPrefabPath);
        try
        {
            Transform playerPanel = FindChildRecursive(contents.transform, PlayerPanelName);
            if (playerPanel == null)
            {
                Debug.LogError(
                    $"[DimDecoyHudBuilder] Main Canvas の中に '{PlayerPanelName}' が見つからない。");
                return;
            }

            Transform existing = FindChildRecursive(playerPanel, HudObjectName);
            if (existing != null)
            {
                if (!rebuild)
                {
                    Debug.Log(
                        "[DimDecoyHudBuilder] すでに組み立て済み。"
                        + " 作り直すなら「クールダウンHUDを組み立て直す」を実行。");
                    return;
                }

                Object.DestroyImmediate(existing.gameObject);
            }

            CreateHud(playerPanel, icon, solid);
            PrefabUtility.SaveAsPrefabAsset(contents, MainCanvasPrefabPath);
            Debug.Log(
                $"[DimDecoyHudBuilder] Main Canvas / {PlayerPanelName} / {HudObjectName} を作成した。"
                + " 位置や色は Main Canvas.prefab を開いて調整できる。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static void CreateHud(Transform parent, Sprite icon, Sprite solid)
    {
        var root = new GameObject(HudObjectName, typeof(RectTransform), typeof(CanvasGroup));
        root.transform.SetParent(parent, false);

        var rootRect = root.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0f, 1f);
        rootRect.anchorMax = new Vector2(0f, 1f);
        rootRect.pivot = new Vector2(0f, 1f);
        rootRect.anchoredPosition = DefaultAnchoredPosition;
        rootRect.sizeDelta = new Vector2(BoxSize, BoxSize);

        var canvasGroup = root.GetComponent<CanvasGroup>();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        canvasGroup.alpha = 1f;

        float b = BorderThickness;
        Vector4 insideBorder = new(b, b, b, b);
        float p = IconPadding;

        // 外枠。クールダウン中は暗く、明けたら光る。
        Image border = CreateImage(rootRect, "Border", Vector4.zero, solid);
        border.color = new Color(0.55f, 0.85f, 1f, 1f);

        // 内側の面。枠の太さぶんだけ外枠を見せる。
        Image frame = CreateImage(rootRect, "Frame", insideBorder, solid);
        frame.color = new Color(0.05f, 0.07f, 0.09f, 0.86f);

        Image iconImage = CreateImage(rootRect, "Icon", new Vector4(p, p, p, p), icon);
        iconImage.preserveAspect = true;
        iconImage.color = new Color(0.82f, 0.94f, 1f, 1f);

        Image overlay = CreateImage(rootRect, "CooldownOverlay", insideBorder, solid);
        overlay.color = new Color(0f, 0f, 0f, 0.72f);
        overlay.type = Image.Type.Filled;
        overlay.fillMethod = Image.FillMethod.Radial360;
        overlay.fillOrigin = (int)Image.Origin360.Top;
        overlay.fillClockwise = false;
        overlay.fillAmount = 0f;
        overlay.enabled = false;

        Image flash = CreateImage(rootRect, "ReadyFlash", insideBorder, solid);
        flash.color = new Color(1f, 1f, 1f, 0f);
        flash.enabled = false;

        TextMeshProUGUI seconds = CreateLabel(
            rootRect, "SecondsLabel", BoxSize * 0.46f, TextAlignmentOptions.Center);
        seconds.color = Color.white;

        TextMeshProUGUI key = CreateLabel(
            rootRect, "KeyLabel", BoxSize * 0.24f, TextAlignmentOptions.BottomRight);
        key.text = "R";   // 実行時に PlayerDimDecoyCooldownHud が今のデバイスの刻印へ貼り替える。
        key.color = new Color(1f, 1f, 1f, 0.75f);
        key.rectTransform.offsetMin = new Vector2(0f, b + 3f);
        key.rectTransform.offsetMax = new Vector2(-(b + 5f), 0f);

        var hud = root.AddComponent<PlayerDimDecoyCooldownHud>();
        WireReferences(hud, canvasGroup, border, iconImage, overlay, flash, seconds, key);
    }

    /// <summary>private な [SerializeField] を SerializedObject 経由で埋める。</summary>
    static void WireReferences(
        PlayerDimDecoyCooldownHud hud,
        CanvasGroup canvasGroup,
        Image border,
        Image icon,
        Image overlay,
        Image flash,
        TextMeshProUGUI seconds,
        TextMeshProUGUI key)
    {
        var so = new SerializedObject(hud);
        so.FindProperty("canvasGroup").objectReferenceValue = canvasGroup;
        so.FindProperty("borderImage").objectReferenceValue = border;
        so.FindProperty("iconImage").objectReferenceValue = icon;
        so.FindProperty("cooldownOverlay").objectReferenceValue = overlay;
        so.FindProperty("readyFlash").objectReferenceValue = flash;
        so.FindProperty("secondsLabel").objectReferenceValue = seconds;
        so.FindProperty("keyLabel").objectReferenceValue = key;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static Image CreateImage(RectTransform parent, string objectName, Vector4 padding, Sprite sprite)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding.x, padding.w);
        rect.offsetMax = new Vector2(-padding.z, -padding.y);

        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        image.sprite = sprite;
        return image;
    }

    static TextMeshProUGUI CreateLabel(
        RectTransform parent, string objectName, float fontSize, TextAlignmentOptions alignment)
    {
        var go = new GameObject(
            objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var label = go.GetComponent<TextMeshProUGUI>();
        label.fontSize = fontSize;
        label.alignment = alignment;
        label.raycastTarget = false;
        label.text = string.Empty;
        if (TMP_Settings.defaultFontAsset != null)
            label.font = TMP_Settings.defaultFontAsset;

        return label;
    }

    /// <summary>Unity 組み込みの UI スプライト（角丸の白）。塗り用。</summary>
    static Sprite GetBuiltinUiSprite() =>
        AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

    /// <summary>
    /// 仮アイコンを実ファイルとして書き出す。「ずれて重なった2つの四角」＝本体と囮、というだけの記号。
    /// 本番アイコンができたら、この png を差し替えるか Icon の Sprite を差し替える。
    /// </summary>
    static Sprite EnsurePlaceholderIcon()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Sprite>(PlaceholderIconPath);
        if (existing != null)
            return existing;

        const int size = 64;
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(0, 0, 0, 0);

        DrawSquare(pixels, size, 6, 6, 40, 40, new Color32(120, 200, 255, 150), filled: false);
        DrawSquare(pixels, size, 18, 18, 40, 40, new Color32(220, 245, 255, 255), filled: true);

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.SetPixels32(pixels);
        texture.Apply();

        string directory = Path.GetDirectoryName(PlaceholderIconPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllBytes(PlaceholderIconPath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);

        AssetDatabase.ImportAsset(PlaceholderIconPath, ImportAssetOptions.ForceUpdate);

        var importer = AssetImporter.GetAtPath(PlaceholderIconPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(PlaceholderIconPath);
    }

    static void DrawSquare(
        Color32[] pixels, int size, int x0, int y0, int width, int height, Color32 color, bool filled)
    {
        const int border = 3;
        for (int y = y0; y < y0 + height; y++)
        {
            if (y < 0 || y >= size)
                continue;

            for (int x = x0; x < x0 + width; x++)
            {
                if (x < 0 || x >= size)
                    continue;

                bool onBorder = x < x0 + border || x >= x0 + width - border
                                || y < y0 + border || y >= y0 + height - border;
                if (!filled && !onBorder)
                    continue;

                pixels[y * size + x] = color;
            }
        }
    }

    static Transform FindChildRecursive(Transform root, string objectName)
    {
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindChildRecursive(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }
}
