#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 設定行（セグメント / スライダー）を Editor 上でのみ配置する。
/// メニュー: RogueAI / UI / Add Settings Play Rows | Add Settings Audio Rows
/// </summary>
public static class SettingsPanelRowsSetup
{
    const string GeneralMenu = "RogueAI/UI/Add Settings General Rows";
    const string GeneralMainCanvasMenu = "RogueAI/UI/Add Settings General Rows (Main Canvas)";
    const string PlayMenu = "RogueAI/UI/Add Settings Play Rows (All)";
    const string AudioMenu = "RogueAI/UI/Add Settings Audio Rows";
    const string RestoreAllMenu = "RogueAI/UI/Restore Settings Rows (Title + Main Canvas)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    [MenuItem(GeneralMenu)]
    static void AddGeneralRows()
    {
        GameObject target = Selection.activeGameObject;
        Transform settingsRoot = target != null ? GetSettingsPanelRoot(target.transform) : null;
        if (settingsRoot != null)
        {
            Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Add Settings General Rows");
            EnsureGeneralPanelRows(settingsRoot);
            EditorUtility.SetDirty(settingsRoot.gameObject);
            if (settingsRoot.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);
            EditorUtility.DisplayDialog("Settings Rows", "一般タブに言語・感度行を追加しました。", "OK");
            return;
        }

        AddRows(FindGeneralContent(), SettingsRowSet.General);
    }

    [MenuItem(GeneralMainCanvasMenu)]
    static void AddGeneralRowsMainCanvas()
    {
        int count = EnsureGeneralRowsInPrefab(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog(
            "Settings Rows",
            count > 0
                ? "Main Canvas.prefab の GeneralPanel に言語・感度行を追加しました。"
                : "SettingsPanel / GeneralPanel が見つかりませんでした。",
            "OK");
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelRowsSetup.RunBatchGeneralRowsMainCanvas</summary>
    public static void RunBatchGeneralRowsMainCanvas()
    {
        EnsureGeneralRowsInPrefab(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    [MenuItem(PlayMenu)]
    static void AddPlayRows() => AddRows(FindGeneralContent(), SettingsRowSet.GeneralAll);

    [MenuItem(AudioMenu)]
    static void AddAudioRows() => AddRows(FindGeneralContent(fromSelection: true, panelName: "AudioPanel"), SettingsRowSet.Audio);

    [MenuItem(RestoreAllMenu)]
    static void RestoreAllRows()
    {
        int count = 0;
        count += RestoreRowsInOpenScenes();
        count += RestoreRowsInPrefab("Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab");

        string openScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        if (openScene != "Assets/_Project/RogueAI/Scenes/TitleScene.unity")
            count += RestoreRowsInScene("Assets/_Project/RogueAI/Scenes/TitleScene.unity");

        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog(
            "Settings Rows",
            count > 0
                ? $"設定行を {count} 件の SettingsPanel に復元しました。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    enum SettingsRowSet
    {
        General,
        GeneralAll,
        Audio,
    }

    /// <summary>GeneralPanel に Scroll View を確保し、言語・感度行を追加。</summary>
    public static void EnsureGeneralPanelRows(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        ReparentOrphanedSettingRows(settingsRoot);

        Transform generalPanel = FindDeep(settingsRoot, "GeneralPanel") ?? FindDeep(settingsRoot, "PlayPanel");
        if (generalPanel == null)
            return;

        EnsureScrollView(generalPanel);
        Transform content = FindScrollContent(generalPanel);
        if (content != null)
            AddGeneralRowsToContent(content);

        SettingsPanelLayout.ApplyContentVisuals(settingsRoot);
    }

    /// <summary>AudioPanel に Scroll View を確保し、マスター／BGM／効果音の 3 行を追加。</summary>
    public static void EnsureAudioPanelRows(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        Transform audioPanel = FindDeep(settingsRoot, "AudioPanel");
        if (audioPanel == null)
            return;

        EnsureScrollView(audioPanel);
        Transform content = FindScrollContent(audioPanel);
        if (content != null)
            AddAudioRowsToContent(content);

        SettingsPanelLayout.ApplyContentVisuals(settingsRoot);
    }

    /// <summary>Shell 構築後。一般タブは言語・感度のみ（段階的に拡張）。</summary>
    public static void EnsureDefaultRows(Transform settingsRoot) => EnsureGeneralPanelRows(settingsRoot);

    static int EnsureGeneralRowsInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        int count = 0;
        try
        {
            foreach (SettingsMenuPanel panel in prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true))
            {
                Transform settingsRoot = panel.transform;
                while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                    settingsRoot = settingsRoot.parent;

                if (settingsRoot == null)
                    continue;

                EnsureGeneralPanelRows(settingsRoot);
                count++;
            }

            if (count > 0)
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefabRoot);
        }

        return count;
    }

    static Transform GetSettingsPanelRoot(Transform start)
    {
        Transform t = start;
        while (t != null && t.name != "SettingsPanel")
            t = t.parent;

        return t;
    }

    static void EnsureScrollView(Transform panel)
    {
        if (panel.Find("Scroll View") != null)
            return;

        GameObject scrollGo = CreateUiObject("Scroll View", panel, typeof(Image), typeof(ScrollRect));
        Stretch(scrollGo.GetComponent<RectTransform>());
        Image scrollImage = scrollGo.GetComponent<Image>();
        scrollImage.color = new Color(0f, 0f, 0f, 0f);
        scrollImage.raycastTarget = false;

        GameObject viewportGo = CreateUiObject("Viewport", scrollGo.transform, typeof(Image), typeof(Mask));
        Stretch(viewportGo.GetComponent<RectTransform>());
        Image viewportImage = viewportGo.GetComponent<Image>();
        viewportImage.color = Color.white;
        viewportImage.raycastTarget = true;
        viewportGo.GetComponent<Mask>().showMaskGraphic = false;

        GameObject contentGo = CreateUiObject("Content", viewportGo.transform, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        RectTransform contentRt = contentGo.GetComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot = new Vector2(0.5f, 1f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = Vector2.zero;

        VerticalLayoutGroup layout = contentGo.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(32, 32, 20, 20);
        layout.spacing = SettingsPanelTheme.RowSpacing;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.content = contentRt;
        scrollRect.viewport = viewportGo.GetComponent<RectTransform>();
        scrollRect.horizontal = false;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
    }

    static int RestoreRowsInOpenScenes()
    {
        int count = 0;
        SettingsMenuPanel[] panels = UnityEngine.Object.FindObjectsByType<SettingsMenuPanel>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        foreach (SettingsMenuPanel panel in panels)
        {
            Transform settingsRoot = panel.transform;
            while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                settingsRoot = settingsRoot.parent;

            if (settingsRoot == null)
                continue;

            Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Restore Settings Rows");
            EnsureDefaultRows(settingsRoot);
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);
            count++;
        }

        return count;
    }

    static int RestoreRowsInScene(string scenePath)
    {
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int count = RestoreRowsInOpenScenes();
        if (count > 0)
            EditorSceneManager.SaveScene(scene);

        return count;
    }

    static int RestoreRowsInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        int count = 0;
        foreach (SettingsMenuPanel panel in prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true))
        {
            Transform settingsRoot = panel.transform;
            while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                settingsRoot = settingsRoot.parent;

            if (settingsRoot == null)
                continue;

            EnsureDefaultRows(settingsRoot);
            count++;
        }

        if (count > 0)
            PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);

        PrefabUtility.UnloadPrefabContents(prefabRoot);
        return count;
    }

    static void ReparentOrphanedSettingRows(Transform settingsRoot)
    {
        Transform generalContent = FindPanelScrollContent(settingsRoot, "GeneralPanel")
            ?? FindPanelScrollContent(settingsRoot, "PlayPanel");
        Transform audioContent = FindPanelScrollContent(settingsRoot, "AudioPanel");
        List<Transform> orphans = new List<Transform>();

        CollectSettingRows(settingsRoot, orphans);
        foreach (Transform row in orphans)
        {
            if (generalContent != null && row.IsChildOf(generalContent))
                continue;
            if (audioContent != null && row.IsChildOf(audioContent))
                continue;

            Transform target = row.name == "SettingRow_MasterVolume" ? audioContent : generalContent;
            if (target != null)
                row.SetParent(target, false);
        }
    }

    static void CollectSettingRows(Transform parent, List<Transform> rows)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name.StartsWith("SettingRow_"))
                rows.Add(child);

            CollectSettingRows(child, rows);
        }
    }

    static Transform FindPanelScrollContent(Transform settingsRoot, string panelName)
    {
        Transform panel = FindDeep(settingsRoot, panelName);
        return FindScrollContent(panel);
    }

    static void AddGeneralRowsToContent(Transform content) =>
        AddRows(content, SettingsRowSet.General, showDialog: false);

    static void AddGeneralAllRowsToContent(Transform content) =>
        AddRows(content, SettingsRowSet.GeneralAll, showDialog: false);

    static void AddAudioRowsToContent(Transform content) =>
        AddRows(content, SettingsRowSet.Audio, showDialog: false);

    [MenuItem(GeneralMenu, true)]
    static bool ValidateGeneralRows() =>
        FindGeneralContent() != null
        || (Selection.activeGameObject != null && GetSettingsPanelRoot(Selection.activeGameObject.transform) != null);

    [MenuItem(PlayMenu, true)]
    static bool ValidatePlayRows() => FindGeneralContent() != null;

    [MenuItem(AudioMenu, true)]
    static bool ValidateAudioRows() => FindGeneralContent(fromSelection: true, panelName: "AudioPanel") != null;

    static Transform FindGeneralContent(bool fromSelection = true, string panelName = "GeneralPanel")
    {
        if (fromSelection && Selection.activeGameObject != null)
        {
            Transform content = FindScrollContent(Selection.activeGameObject.transform);
            if (content != null)
                return content;
        }

        SettingsMenuPanel[] panels = UnityEngine.Object.FindObjectsByType<SettingsMenuPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < panels.Length; i++)
        {
            Transform root = panels[i].transform;
            Transform panel = FindDeep(root, panelName) ?? FindDeep(root, "PlayPanel");
            Transform content = FindScrollContent(panel);
            if (content != null)
                return content;
        }

        return null;
    }

    static void AddRows(Transform content, SettingsRowSet rowSet, bool showDialog = true)
    {
        if (content == null)
        {
            if (showDialog)
                EditorUtility.DisplayDialog("Settings Rows", "GeneralPanel の Content を選択するか、SettingsPanel を開いて実行してください。", "OK");
            return;
        }

        if (showDialog)
            Undo.RegisterFullObjectHierarchyUndo(content.gameObject, "Add Settings Rows");

        switch (rowSet)
        {
            case SettingsRowSet.General:
                EnsureSegmentRow<LanguageSettingsUI>(content, "SettingRow_Language", "settings.language",
                    "settings.language.ja", "settings.language.en");
                EnsureSegmentRow<InteractionDeviceSettingsUI>(content, "SettingRow_Interaction", "settings.interaction_device",
                    "settings.interaction_keyboard", "settings.interaction_gamepad");
                EnsureSliderRow(content, "SettingRow_LookSensitivity", "settings.look_sensitivity",
                    GameSettingsSliderUI.SettingKind.LookSensitivity);
                break;
            case SettingsRowSet.GeneralAll:
                EnsureSegmentRow<LanguageSettingsUI>(content, "SettingRow_Language", "settings.language",
                    "settings.language.ja", "settings.language.en");
                EnsureSegmentRow<SprintModeSettingsUI>(content, "SettingRow_Dash", "settings.dash_mode",
                    "settings.dash_hold", "settings.dash_toggle");
                EnsureSegmentRow<InteractionDeviceSettingsUI>(content, "SettingRow_Interaction", "settings.interaction_device",
                    "settings.interaction_keyboard", "settings.interaction_gamepad");
                // カメラ構図切替は廃止（背面三人称のみ）。行も出さない。

                break;
            case SettingsRowSet.Audio:
                EnsureSliderRow(content, "SettingRow_MasterVolume", "settings.master_volume",
                    GameSettingsSliderUI.SettingKind.MasterVolume);
                EnsureSliderRow(content, "SettingRow_BgmVolume", "settings.bgm_volume",
                    GameSettingsSliderUI.SettingKind.BgmVolume);
                EnsureSliderRow(content, "SettingRow_SfxVolume", "settings.sfx_volume",
                    GameSettingsSliderUI.SettingKind.SfxVolume);
                break;
        }

        EditorUtility.SetDirty(content.gameObject);
        if (showDialog)
            EditorUtility.DisplayDialog("Settings Rows", "設定行を追加しました（既存行はスキップ）。", "OK");
    }

    static void EnsureSegmentRow<TLogic>(
        Transform content,
        string rowName,
        string labelKey,
        string optionKeyA,
        string optionKeyB) where TLogic : MonoBehaviour
    {
        if (content.Find(rowName) != null)
            return;

        GameObject rowGo = CreateRowShell(content, rowName);
        CreateRowLabel(rowGo.transform, labelKey);

        GameObject segmentGo = CreateUiObject("SegmentGroup", rowGo.transform, typeof(HorizontalLayoutGroup));

        HorizontalLayoutGroup segmentLayout = segmentGo.GetComponent<HorizontalLayoutGroup>();
        segmentLayout.spacing = SettingsPanelTheme.SegmentSpacing;
        segmentLayout.childAlignment = TextAnchor.MiddleRight;
        segmentLayout.childControlWidth = true;
        segmentLayout.childControlHeight = true;
        segmentLayout.childForceExpandWidth = false;
        segmentLayout.childForceExpandHeight = true;

        LayoutElement segmentElement = segmentGo.AddComponent<LayoutElement>();
        segmentElement.flexibleWidth = 1f;
        segmentElement.minHeight = SettingsPanelTheme.RowHeight;

        Button optionA = CreateButtonOption(segmentGo.transform, "Button", GameStrings.Get(optionKeyA));
        Button optionB = CreateButtonOption(segmentGo.transform, "Button (1)", GameStrings.Get(optionKeyB));

        // Let the scripts' own ResolveReferencesIfNeeded find the buttons.
        TLogic logic = rowGo.GetComponentOrNull<TLogic>() ?? rowGo.AddComponent<TLogic>();
    }

    static void EnsureSliderRow(
        Transform content,
        string rowName,
        string labelKey,
        GameSettingsSliderUI.SettingKind kind)
    {
        if (content.Find(rowName) != null)
            return;

        GameObject rowGo = CreateRowShell(content, rowName);
        CreateRowLabel(rowGo.transform, labelKey);

        GameObject sliderGo = CreateUiObject("Slider", rowGo.transform, typeof(Slider));
        LayoutElement sliderElement = sliderGo.AddComponent<LayoutElement>();
        sliderElement.flexibleWidth = 1f;
        sliderElement.minHeight = SettingsPanelTheme.SliderHeight;
        sliderElement.preferredHeight = SettingsPanelTheme.SliderHeight;

        RectTransform sliderRt = sliderGo.GetComponent<RectTransform>();
        sliderRt.sizeDelta = new Vector2(0f, SettingsPanelTheme.SliderHeight);

        Slider slider = sliderGo.GetComponent<Slider>();
        if (kind == GameSettingsSliderUI.SettingKind.LookSensitivity) {
            slider.minValue = GameSettings.LookSensitivityMin;
            slider.maxValue = GameSettings.LookSensitivityMax;
            slider.value = 1f;
        } else {
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 1f;
        }

        BuildSliderVisuals(slider);

        GameObject valueGo = CreateUiObject("ValueLabel", rowGo.transform, typeof(TextMeshProUGUI));
        LayoutElement valueElement = valueGo.AddComponent<LayoutElement>();
        valueElement.minWidth = 96f;
        valueElement.preferredWidth = 96f;
        TextMeshProUGUI valueLabel = valueGo.GetComponent<TextMeshProUGUI>();
        valueLabel.fontSize = SettingsPanelTheme.RowControlFontSize;
        valueLabel.alignment = TextAlignmentOptions.MidlineRight;
        valueLabel.color = SettingsPanelTheme.RowLabel;
        if (kind == GameSettingsSliderUI.SettingKind.LookSensitivity)
            valueLabel.text = "100%（標準）";
        else
            valueLabel.text = "100%";

        SettingsRowNav row = rowGo.GetComponent<SettingsRowNav>();
        row.EditorBind(null, slider);

        GameSettingsSliderUI ui = rowGo.AddComponent<GameSettingsSliderUI>();
        SerializedObject so = new SerializedObject(ui);
        so.FindProperty("setting").enumValueIndex = (int)kind;
        so.FindProperty("slider").objectReferenceValue = slider;
        so.FindProperty("valueLabel").objectReferenceValue = valueLabel;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    const string ControlsMenu = "RogueAI/UI/Setup Controls Rows (Main Canvas)";

    [MenuItem(ControlsMenu, false, 25)]
    static void AddControlsRowsMainCanvas()
    {
        string prefabPath = MainCanvasPrefabPath;
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null) return;

        try
        {
            Transform settingsRoot = GetSettingsPanelRoot(prefabRoot.transform);
            if (settingsRoot != null)
            {
                EnsureControlsRows(settingsRoot);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
                Debug.Log("Controls Setup completed for Main Canvas Prefab.");
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefabRoot);
        }
    }

    static void EnsureControlsRows(Transform settingsRoot)
    {
        InputActionAsset asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
        if (asset == null) {
            Debug.LogError("InputSystem_Actions.inputactions not found!");
            return;
        }

        Transform keyMousePanel = FindDeep(settingsRoot, "KeyMousePanel");
        if (keyMousePanel != null) {
            EnsureScrollView(keyMousePanel);
            Transform keyMouseContent = FindScrollContent(keyMousePanel);
            if (keyMouseContent != null) {
                EnsureControlPanel(keyMousePanel, keyMouseContent, asset, "Keyboard&Mouse");
            }
        }

        Transform controllerPanel = FindDeep(settingsRoot, "ControllerPanel");
        if (controllerPanel != null) {
            EnsureScrollView(controllerPanel);
            Transform controllerContent = FindScrollContent(controllerPanel);
            if (controllerContent != null) {
                EnsureControlPanel(controllerPanel, controllerContent, asset, "Gamepad");
            }
        }
    }

    static void EnsureControlPanel(Transform panel, Transform content, InputActionAsset asset, string controlScheme)
    {
        SettingsControlsPanelUI panelUI = panel.GetComponentOrNull<SettingsControlsPanelUI>() ?? panel.gameObject.AddComponent<SettingsControlsPanelUI>();
        SerializedObject so = new SerializedObject(panelUI);
        so.FindProperty("inputActionAsset").objectReferenceValue = asset;
        so.ApplyModifiedPropertiesWithoutUndo();

        string currentSection = null;
        int rowIndex = 0;

        foreach (InputRebindCatalog.Entry entry in InputRebindCatalog.Entries)
        {
            InputAction action = asset.FindAction(entry.ActionPath, throwIfNotFound: false);
            if (action == null)
                continue;

            // そのスキームに割当が無いアクション（Skill2-4 のパッドなど）は行を作らない。
            if (InputRebindCatalog.FindBindingIndex(action, controlScheme, entry.CompositePart) < 0)
                continue;

            if (entry.SectionKey != currentSection)
            {
                currentSection = entry.SectionKey;
                EnsureSectionHeader(content, currentSection);
                rowIndex = 0;
            }

            EnsureRebindRow(content, entry, action, controlScheme, rowIndex);
            rowIndex++;
        }

        EnsureControlsFooter(panel, controlScheme);
        EditorUtility.SetDirty(panel.gameObject);
    }

    /// <summary>「移動」「戦闘」などのグループ見出し。行ではないので押せない。</summary>
    static void EnsureSectionHeader(Transform content, string sectionKey)
    {
        string headerName = "SectionHeader_" + sectionKey.Replace("controls.section_", string.Empty);
        if (content.Find(headerName) != null)
            return;

        bool isFirst = content.childCount == 0;

        GameObject headerGo = CreateUiObject(headerName, content, typeof(TextMeshProUGUI), typeof(LayoutElement));
        LayoutElement element = headerGo.GetComponent<LayoutElement>();
        // 先頭の見出しは上の余白が要らない（タブバー直下に来るため）。
        float height = isFirst ? 56f : 84f;
        element.minHeight = height;
        element.preferredHeight = height;
        element.flexibleWidth = 1f;

        TextMeshProUGUI text = headerGo.GetComponent<TextMeshProUGUI>();
        text.text = GameStrings.Get(sectionKey);
        text.fontSize = 24f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.BottomLeft;
        text.characterSpacing = 8f;
        text.color = new Color(0.96f, 0.78f, 0.28f, 1f);
        text.margin = new Vector4(20f, 0f, 0f, 12f);

        headerGo.AddComponent<LocalizedText>().SetKey(sectionKey);
    }

    static void EnsureRebindRow(
        Transform content, InputRebindCatalog.Entry entry, InputAction action, string controlScheme, int rowIndex)
    {
        string suffix = string.IsNullOrEmpty(entry.CompositePart) ? string.Empty : "_" + entry.CompositePart;
        string rowName = "SettingRow_" + action.name + suffix;
        if (content.Find(rowName) != null)
            return;

        GameObject rowGo = CreateUiObject(rowName, content, typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));

        // 一行おきに背景を変えて、どこまでが 1 行か分かるようにする。
        Image rowBackground = rowGo.GetComponent<Image>();
        rowBackground.color = rowIndex % 2 == 0
            ? new Color(1f, 1f, 1f, 0.028f)
            : new Color(1f, 1f, 1f, 0.065f);
        rowBackground.raycastTarget = false;

        HorizontalLayoutGroup layout = rowGo.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 16f;
        layout.padding = new RectOffset(20, 20, 0, 0);
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        LayoutElement rowElement = rowGo.GetComponent<LayoutElement>();
        rowElement.minHeight = RebindRowHeight;
        rowElement.preferredHeight = RebindRowHeight;
        rowElement.flexibleWidth = 1f;

        // 左：アクション名
        GameObject labelGo = CreateUiObject("Label", rowGo.transform, typeof(TextMeshProUGUI));
        LayoutElement labelElement = labelGo.AddComponent<LayoutElement>();
        labelElement.flexibleWidth = 1f;

        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        label.text = GameStrings.Get(entry.LabelKey);
        label.fontSize = SettingsPanelTheme.RowLabelFontSize;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.color = SettingsPanelTheme.RowLabel;
        labelGo.AddComponent<LocalizedText>().SetKey(entry.LabelKey);

        // 右：キーのセル。これ自体がボタン。
        GameObject cellGo = CreateUiObject("KeyCell", rowGo.transform, typeof(Image), typeof(Button));
        LayoutElement cellElement = cellGo.AddComponent<LayoutElement>();
        cellElement.minWidth = RebindCellWidth;
        cellElement.preferredWidth = RebindCellWidth;
        cellElement.minHeight = RebindCellHeight;
        cellElement.preferredHeight = RebindCellHeight;
        cellElement.flexibleWidth = 0f;
        cellElement.flexibleHeight = 0f;

        Image cellImage = cellGo.GetComponent<Image>();
        cellImage.sprite = BuiltinSprite("UI/Skin/UISprite.psd");
        cellImage.type = Image.Type.Sliced;
        cellImage.color = new Color(0.21f, 0.27f, 0.34f, 1f);

        Button cellButton = cellGo.GetComponent<Button>();
        cellButton.transition = Selectable.Transition.ColorTint;
        cellButton.targetGraphic = cellImage;
        ColorBlock cb = cellButton.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
        cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        cb.selectedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
        cb.fadeDuration = 0.08f;
        cellButton.colors = cb;

        GameObject cellTextGo = CreateUiObject("KeyLabel", cellGo.transform, typeof(TextMeshProUGUI));
        Stretch(cellTextGo.GetComponent<RectTransform>());
        TextMeshProUGUI cellText = cellTextGo.GetComponent<TextMeshProUGUI>();
        cellText.text = "—";
        cellText.fontSize = SettingsPanelTheme.RowControlFontSize;
        cellText.alignment = TextAlignmentOptions.Midline;
        cellText.color = SettingsPanelTheme.RowLabel;
        cellText.enableAutoSizing = true;
        cellText.fontSizeMin = 12f;
        cellText.fontSizeMax = SettingsPanelTheme.RowControlFontSize;
        cellText.raycastTarget = false;

        InputRebindRow rebindLogic = rowGo.AddComponent<InputRebindRow>();
        rebindLogic.EditorSetup(
            entry.ActionPath,
            controlScheme,
            entry.CompositePart,
            entry.LabelKey,
            label,
            cellButton,
            cellImage,
            cellText);
    }

    const float RebindRowHeight = 52f;
    const float RebindCellWidth = 240f;
    const float RebindCellHeight = 38f;
    const float ControlsFooterHeight = 84f;

    /// <summary>パネル下部の操作説明と「すべて既定に戻す」。</summary>
    static void EnsureControlsFooter(Transform panel, string controlScheme)
    {
        // フッターに重ならないよう Scroll View の下端を上げる。
        Transform scrollView = panel.Find("Scroll View");
        if (scrollView is RectTransform scrollRt)
            scrollRt.offsetMin = new Vector2(scrollRt.offsetMin.x, ControlsFooterHeight);

        if (panel.Find("Footer") != null)
            return;

        GameObject footerGo = CreateUiObject("Footer", panel, typeof(HorizontalLayoutGroup));
        RectTransform footerRt = footerGo.GetComponent<RectTransform>();
        footerRt.anchorMin = new Vector2(0f, 0f);
        footerRt.anchorMax = new Vector2(1f, 0f);
        footerRt.pivot = new Vector2(0.5f, 0f);
        footerRt.offsetMin = new Vector2(0f, 0f);
        footerRt.offsetMax = new Vector2(0f, ControlsFooterHeight);

        HorizontalLayoutGroup footerLayout = footerGo.GetComponent<HorizontalLayoutGroup>();
        footerLayout.spacing = 24f;
        footerLayout.padding = new RectOffset(20, 20, 16, 16);
        footerLayout.childAlignment = TextAnchor.MiddleLeft;
        footerLayout.childControlWidth = true;
        footerLayout.childControlHeight = true;
        footerLayout.childForceExpandWidth = false;
        footerLayout.childForceExpandHeight = false;

        string hintKey = controlScheme == "Gamepad" ? "controls.rebind_hint_pad" : "controls.rebind_hint";

        GameObject hintGo = CreateUiObject("Hint", footerGo.transform, typeof(TextMeshProUGUI));
        LayoutElement hintElement = hintGo.AddComponent<LayoutElement>();
        hintElement.flexibleWidth = 1f;
        TextMeshProUGUI hint = hintGo.GetComponent<TextMeshProUGUI>();
        hint.text = GameStrings.Get(hintKey);
        hint.fontSize = 18f;
        hint.alignment = TextAlignmentOptions.MidlineLeft;
        hint.color = new Color(0.55f, 0.62f, 0.70f, 1f);
        hintGo.AddComponent<LocalizedText>().SetKey(hintKey);

        Button resetButton = CreateButtonOption(footerGo.transform, "ResetAllButton", GameStrings.Get("controls.reset_all"));
        LayoutElement resetElement = resetButton.GetComponent<LayoutElement>();
        resetElement.minWidth = 260f;
        resetElement.preferredWidth = 260f;
        resetButton.gameObject.AddComponent<InputRebindResetAllButton>();

        TMP_Text resetText = resetButton.GetComponentInChildren<TMP_Text>(true);
        if (resetText != null)
            resetText.gameObject.AddComponent<LocalizedText>().SetKey("controls.reset_all");
    }

    /// <summary>
    /// Slider の見た目（溝・ゲージ・つまみ）を組む。
    /// アンカー値は Unity 標準の Slider プレハブと同じ。ここを崩すと白い箱になる。
    /// </summary>
    static void BuildSliderVisuals(Slider slider)
    {
        Transform sliderTr = slider.transform;

        GameObject background = CreateUiObject("Background", sliderTr, typeof(Image));
        SetAnchors(background.GetComponent<RectTransform>(), new Vector2(0f, 0.25f), new Vector2(1f, 0.75f), Vector2.zero, Vector2.zero);
        Image backgroundImage = background.GetComponent<Image>();
        backgroundImage.sprite = BuiltinSprite("UI/Skin/Background.psd");
        backgroundImage.type = Image.Type.Sliced;
        backgroundImage.color = SettingsPanelTheme.RowControlBg;

        GameObject fillArea = CreateUiObject("Fill Area", sliderTr);
        SetAnchors(fillArea.GetComponent<RectTransform>(), new Vector2(0f, 0.25f), new Vector2(1f, 0.75f), new Vector2(5f, 0f), new Vector2(-15f, 0f));

        GameObject fill = CreateUiObject("Fill", fillArea.transform, typeof(Image));
        RectTransform fillRt = fill.GetComponent<RectTransform>();
        SetAnchors(fillRt, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-5f, 0f), new Vector2(5f, 0f));
        Image fillImage = fill.GetComponent<Image>();
        fillImage.sprite = BuiltinSprite("UI/Skin/UISprite.psd");
        fillImage.type = Image.Type.Sliced;
        fillImage.color = SettingsPanelTheme.TabActive;

        GameObject handleArea = CreateUiObject("Handle Slide Area", sliderTr);
        SetAnchors(handleArea.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-10f, 0f));

        GameObject handle = CreateUiObject("Handle", handleArea.transform, typeof(Image));
        RectTransform handleRt = handle.GetComponent<RectTransform>();
        SetAnchors(handleRt, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-10f, 0f), new Vector2(10f, 0f));
        Image handleImage = handle.GetComponent<Image>();
        handleImage.sprite = BuiltinSprite("UI/Skin/Knob.psd");
        handleImage.type = Image.Type.Simple;
        handleImage.color = Color.white;

        slider.fillRect = fillRt;
        slider.handleRect = handleRt;
        slider.targetGraphic = handleImage;
        slider.direction = Slider.Direction.LeftToRight;
    }

    static void SetAnchors(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    /// <summary>
    /// UI/Skin の組み込みスプライトは extra resources 側にあるため
    /// Resources.GetBuiltinResource では取れない。AssetDatabase 経由で取得する。
    /// </summary>
    static Sprite BuiltinSprite(string path)
    {
        Sprite sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>(path);
        if (sprite == null)
            Debug.LogWarning($"[SettingsPanelRowsSetup] 組み込みスプライトが見つかりません: {path}");

        return sprite;
    }

    static GameObject CreateRowShell(Transform parent, string rowName)
    {
        GameObject rowGo = CreateUiObject(rowName, parent, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        HorizontalLayoutGroup layout = rowGo.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 24f;
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        LayoutElement element = rowGo.GetComponent<LayoutElement>();
        element.minHeight = SettingsPanelTheme.RowHeight;
        element.preferredHeight = SettingsPanelTheme.RowHeight;
        element.flexibleWidth = 1f;

        rowGo.AddComponent<SettingsRowNav>();
        return rowGo;
    }

    static void CreateRowLabel(Transform row, string labelKey)
    {
        GameObject labelGo = CreateUiObject("Label", row, typeof(TextMeshProUGUI));
        LayoutElement labelElement = labelGo.AddComponent<LayoutElement>();
        labelElement.minWidth = SettingsPanelLayout.LabelWidth;
        labelElement.preferredWidth = SettingsPanelLayout.LabelWidth;

        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        label.text = GameStrings.Get(labelKey);
        label.fontSize = SettingsPanelTheme.RowLabelFontSize;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.color = SettingsPanelTheme.RowLabel;

        LocalizedText localized = labelGo.AddComponent<LocalizedText>();
        localized.SetKey(labelKey);
    }

    static Button CreateButtonOption(Transform parent, string name, string text)
    {
        GameObject buttonGo = CreateUiObject(name, parent, typeof(Image), typeof(Button));
        LayoutElement element = buttonGo.AddComponent<LayoutElement>();
        element.minWidth = SettingsPanelTheme.SegmentButtonWidth;
        element.preferredWidth = SettingsPanelTheme.SegmentButtonWidth;
        element.minHeight = SettingsPanelTheme.SegmentButtonHeight;
        element.preferredHeight = SettingsPanelTheme.SegmentButtonHeight;

        Image image = buttonGo.GetComponent<Image>();
        image.color = SettingsPanelTheme.RowControlBg; // default normal color

        Button button = buttonGo.GetComponent<Button>();
        button.transition = Selectable.Transition.ColorTint;
        button.targetGraphic = image;

        ColorBlock cb = button.colors;
        cb.normalColor = SettingsPanelTheme.RowControlBg;
        cb.highlightedColor = new Color(0.28f, 0.34f, 0.40f, 0.95f);
        cb.pressedColor = SettingsPanelTheme.RowControlSelected;
        cb.selectedColor = SettingsPanelTheme.RowControlSelected;
        button.colors = cb;

        GameObject labelGo = CreateUiObject("Label", buttonGo.transform, typeof(TextMeshProUGUI));
        Stretch(labelGo.GetComponent<RectTransform>());
        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = SettingsPanelTheme.RowControlFontSize;
        label.alignment = TextAlignmentOptions.Midline;
        label.color = Color.white;

        return button;
    }

    static Transform FindScrollContent(Transform start)
    {
        if (start == null)
            return null;

        if (start.name == "Content")
            return start;

        Transform content = start.Find("Scroll View/Viewport/Content")
            ?? start.Find("Scroll View /Viewport/Content");

        if (content == null)
        {
            Transform scroll = start.Find("Scroll View") ?? start.Find("Scroll View ");
            Transform viewport = scroll != null ? scroll.Find("Viewport") : null;
            content = viewport != null ? viewport.Find("Content") : null;
        }

        if (content != null)
            return content;

        return FindDeep(start, "Content");
    }

    static Transform FindDeep(Transform parent, string objectName)
    {
        if (parent == null)
            return null;

        if (parent.name == objectName)
            return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform found = FindDeep(parent.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static GameObject CreateUiObject(string name, Transform parent, params System.Type[] components)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);

        foreach (System.Type type in components)
        {
            if (type != typeof(RectTransform) && go.GetComponent(type) == null)
                go.AddComponent(type);
        }

        if (go.GetComponent<CanvasRenderer>() == null && NeedsCanvasRenderer(components))
            go.AddComponent<CanvasRenderer>();

        return go;
    }

    static bool NeedsCanvasRenderer(System.Type[] components)
    {
        foreach (System.Type type in components)
        {
            if (type == typeof(Image) || type == typeof(TextMeshProUGUI) || type == typeof(Mask))
                return true;
        }

        return false;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
#endif
