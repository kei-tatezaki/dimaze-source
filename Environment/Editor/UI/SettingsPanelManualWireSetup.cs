#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 手置き SettingsPanel（TabBar / CloseButton）をコードに接続する。
/// レイアウトは変更せず、リネーム・コンポーネント追加・Inspector 配線のみ。
/// </summary>
public static class SettingsPanelManualWireSetup
{
    const string MenuPath = "RogueAI/UI/Wire Manual Settings Panel";
    const string MenuPathMainCanvas = "RogueAI/UI/Wire Manual Settings Panel (Main Canvas)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    static readonly (string canonical, string[] aliases)[] TabCanonicalNames =
    {
        ("GeneralTabButton", new[] { "normal", "一般", "GeneralTabButton", "PlayTabButton" }),
        ("KeyMouseTabButton", new[] { "マウスキーボード", "マウス/キーボード", "KeyMouseTabButton" }),
        ("ControllerTabButton", new[] { "コントローラー", "ControllerTabButton" }),
        ("VideoTabButton", new[] { "ビデオ", "VideoTabButton" }),
        ("AudioButton", new[] { "オーディオ", "AudioButton", "AudioTabButton" }),
    };

    [MenuItem(MenuPath)]
    static void WireFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Wire Manual Settings Panel",
                "SettingsPanel（またはその子）を選択してから実行してください。",
                "OK");
            return;
        }

        if (!TryWireSettingsPanel(settingsRoot, out string detail, out string error))
        {
            EditorUtility.DisplayDialog("Wire Manual Settings Panel", error, "OK");
            return;
        }

        EditorUtility.DisplayDialog(
            "Wire Manual Settings Panel",
            "手置き設定パネルを接続しました。\n" + detail,
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool WireFromSelectionValidate() =>
        Selection.activeGameObject != null
        && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);

    [MenuItem(MenuPathMainCanvas)]
    static void WireMainCanvasPrefab()
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(MainCanvasPrefabPath);
        if (prefabRoot == null)
        {
            EditorUtility.DisplayDialog("Wire Manual Settings Panel", "Main Canvas.prefab を開けませんでした。", "OK");
            return;
        }

        try
        {
            SettingsMenuPanel[] panels = prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true);
            int count = 0;
            string lastDetail = string.Empty;

            foreach (SettingsMenuPanel panel in panels)
            {
                Transform settingsRoot = panel.transform;
                while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                    settingsRoot = settingsRoot.parent;

                if (settingsRoot == null)
                    continue;

                if (!TryWireSettingsPanelInternal(settingsRoot, out lastDetail, out string error))
                {
                    EditorUtility.DisplayDialog("Wire Manual Settings Panel", error, "OK");
                    return;
                }

                count++;
            }

            if (count == 0)
            {
                EditorUtility.DisplayDialog("Wire Manual Settings Panel", "Main Canvas 内に SettingsPanel が見つかりません。", "OK");
                return;
            }

            PrefabUtility.SaveAsPrefabAsset(prefabRoot, MainCanvasPrefabPath);
            AssetDatabase.SaveAssets();

            EditorUtility.DisplayDialog(
                "Wire Manual Settings Panel",
                $"Main Canvas.prefab を更新しました（{count} 件）。\n{lastDetail}",
                "OK");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefabRoot);
        }
    }

    static bool TryWireSettingsPanel(Transform settingsRoot, out string detail, out string error)
    {
        Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Wire Manual Settings Panel");
        if (!TryWireSettingsPanelInternal(settingsRoot, out detail, out error))
            return false;

        EditorUtility.SetDirty(settingsRoot.gameObject);
        if (settingsRoot.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);

        return true;
    }

    static bool TryWireSettingsPanelInternal(Transform settingsRoot, out string detail, out string error)
    {
        error = null;
        detail = string.Empty;

        try
        {
            Transform dialog = settingsRoot.Find("SettingsDialog");
            if (dialog == null)
            {
                error = "SettingsDialog がありません。";
                return false;
            }

            Transform tabBar = FindTabBar(dialog);
            if (tabBar == null)
            {
                error = "TabBar（tabbar）がありません。";
                return false;
            }

            if (!string.Equals(tabBar.name, "TabBar", StringComparison.Ordinal))
                tabBar.name = "TabBar";

            EnsureRootComponents(settingsRoot);
            Dictionary<string, Button> tabs = NormalizeTabButtons(tabBar);
            Button closeButton = FindCloseButton(dialog);
            if (closeButton == null)
            {
                error = "CloseButton がありません。SettingsDialog 直下に CloseButton を置いてください。";
                return false;
            }

            Transform contentFrame = EnsureContentFrame(dialog, tabBar);
            GameObject generalPanel = EnsurePanel(contentFrame, "GeneralPanel");
            GameObject keyMousePanel = EnsurePanel(contentFrame, "KeyMousePanel");
            GameObject controllerPanel = EnsurePanel(contentFrame, "ControllerPanel");
            GameObject videoPanel = EnsurePanel(contentFrame, "VideoPanel");
            GameObject audioPanel = EnsurePanel(contentFrame, "AudioPanel");

            generalPanel.SetActive(true);
            keyMousePanel.SetActive(false);
            controllerPanel.SetActive(false);
            if (videoPanel != null)
                videoPanel.SetActive(false);
            audioPanel.SetActive(false);

            WireMenuPanel(
                settingsRoot.GetComponent<SettingsMenuPanel>(),
                generalPanel,
                keyMousePanel,
                controllerPanel,
                videoPanel,
                audioPanel,
                tabs,
                closeButton);

            EnsureCloseButton(closeButton);
            WireChrome(settingsRoot.GetComponent<SettingsPanelChrome>(), settingsRoot, dialog);
            SettingsPanelRowsSetup.EnsureDefaultRows(settingsRoot);

            detail =
                "・タブ名をコード用に統一（GeneralTabButton 等）\n"
                + "・LocalizedText + SettingsTabButtonUI を付与\n"
                + "・ContentFrame + 各パネルを確保\n"
                + "・一般タブに言語・感度行を追加（未作成時）\n"
                + "・SettingsMenuPanel / CloseButton を配線\n\n"
                + "Play で ESC → 設定 → タブ切替・言語変更を確認してください。";

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    static void EnsureRootComponents(Transform settingsRoot)
    {
        if (settingsRoot.GetComponent<SettingsMenuPanel>() == null)
            settingsRoot.gameObject.AddComponent<SettingsMenuPanel>();

        if (settingsRoot.GetComponent<SettingsPanelController>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelController>();

        if (settingsRoot.GetComponent<SettingsPanelChrome>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelChrome>();

        if (settingsRoot.GetComponent<SettingsPanelPadInput>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelPadInput>();
    }

    static Dictionary<string, Button> NormalizeTabButtons(Transform tabBar)
    {
        var result = new Dictionary<string, Button>();
        var claimed = new HashSet<Transform>();

        for (int i = 0; i < TabCanonicalNames.Length; i++)
        {
            (string canonical, string[] aliases) = TabCanonicalNames[i];
            Transform tab = FindTabTransform(tabBar, canonical, aliases);
            if (tab == null && i < tabBar.childCount)
            {
                Transform candidate = tabBar.GetChild(i);
                if (!claimed.Contains(candidate) && candidate.GetComponent<Button>() != null)
                    tab = candidate;
            }

            if (tab == null)
                continue;

            claimed.Add(tab);
            if (!string.Equals(tab.name, canonical, StringComparison.Ordinal))
                tab.name = canonical;

            ApplyTabLocalization(tab, canonical);
            result[canonical] = tab.GetComponent<Button>();
        }

        return result;
    }

    static Transform FindTabTransform(Transform tabBar, string canonical, string[] aliases)
    {
        Transform direct = tabBar.Find(canonical);
        if (direct != null)
            return direct;

        for (int i = 0; i < tabBar.childCount; i++)
        {
            Transform child = tabBar.GetChild(i);
            string name = child.name;
            if (name == canonical)
                return child;

            for (int a = 0; a < aliases.Length; a++)
            {
                if (name == aliases[a])
                    return child;
            }
        }

        return null;
    }

    static void ApplyTabLocalization(Transform tab, string canonicalName)
    {
        SettingsPanelTabStyle.ApplyTitleStyle(tab);

        TextMeshProUGUI label = tab.Find("Label")?.GetComponentOrNull<TextMeshProUGUI>()
            ?? tab.GetComponentInChildren<TextMeshProUGUI>(true);

        if (label == null)
            return;

        string stringKey = SettingsPanelTheme.GetTabStringKey(canonicalName);
        if (string.IsNullOrEmpty(stringKey))
            return;

        LocalizedText localized = label.GetComponent<LocalizedText>();
        if (localized == null)
            localized = label.gameObject.AddComponent<LocalizedText>();

        localized.SetKey(stringKey);
    }

    static Button FindCloseButton(Transform dialog)
    {
        Transform close = dialog.Find("CloseButton");
        if (close == null)
        {
            foreach (Transform child in dialog)
            {
                if (string.Equals(child.name, "CloseButton", StringComparison.OrdinalIgnoreCase))
                {
                    close = child;
                    break;
                }
            }
        }

        if (close == null)
            return null;

        if (!string.Equals(close.name, "CloseButton", StringComparison.Ordinal))
            close.name = "CloseButton";

        return close.GetComponent<Button>();
    }

    static Transform EnsureContentFrame(Transform dialog, Transform tabBar)
    {
        Transform contentFrame = dialog.Find("ContentFrame");
        if (contentFrame == null)
        {
            GameObject frameGo = CreateUiObject("ContentFrame", dialog);
            contentFrame = frameGo.transform;
        }

        RectTransform rt = contentFrame as RectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        contentFrame.SetSiblingIndex(Mathf.Max(tabBar.GetSiblingIndex(), 0) + 1);
        return contentFrame;
    }

    static GameObject EnsurePanel(Transform contentFrame, string panelName)
    {
        Transform existing = contentFrame.Find(panelName);
        if (existing != null)
            return EnsureScrollView(existing);

        GameObject panelGo = CreateUiObject(panelName, contentFrame);
        Stretch(panelGo.GetComponent<RectTransform>());
        return EnsureScrollView(panelGo.transform);
    }

    static GameObject EnsureScrollView(Transform panel)
    {
        Transform scroll = panel.Find("Scroll View");
        if (scroll != null)
            return panel.gameObject;

        GameObject scrollGo = CreateUiObject("Scroll View", panel, typeof(Image), typeof(ScrollRect));
        Stretch(scrollGo.GetComponent<RectTransform>());
        scrollGo.GetComponent<Image>().raycastTarget = false;

        GameObject viewportGo = CreateUiObject("Viewport", scrollGo.transform, typeof(Image), typeof(Mask));
        Stretch(viewportGo.GetComponent<RectTransform>());
        viewportGo.GetComponent<Image>().raycastTarget = true;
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

        return panel.gameObject;
    }

    static void WireMenuPanel(
        SettingsMenuPanel menuPanel,
        GameObject generalPanel,
        GameObject keyMousePanel,
        GameObject controllerPanel,
        GameObject videoPanel,
        GameObject audioPanel,
        Dictionary<string, Button> tabs,
        Button closeButton)
    {
        if (menuPanel == null)
            return;

        SerializedObject so = new SerializedObject(menuPanel);
        so.FindProperty("generalPanel").objectReferenceValue = generalPanel;
        so.FindProperty("keyMousePanel").objectReferenceValue = keyMousePanel;
        so.FindProperty("controllerPanel").objectReferenceValue = controllerPanel;
        so.FindProperty("videoPanel").objectReferenceValue = videoPanel;
        so.FindProperty("audioPanel").objectReferenceValue = audioPanel;
        so.FindProperty("generalTabButton").objectReferenceValue = GetTab(tabs, "GeneralTabButton");
        so.FindProperty("keyMouseTabButton").objectReferenceValue = GetTab(tabs, "KeyMouseTabButton");
        so.FindProperty("controllerTabButton").objectReferenceValue = GetTab(tabs, "ControllerTabButton");
        so.FindProperty("videoTabButton").objectReferenceValue = GetTab(tabs, "VideoTabButton");
        so.FindProperty("audioButton").objectReferenceValue = GetTab(tabs, "AudioButton");
        so.FindProperty("backButton").objectReferenceValue = null;
        so.FindProperty("closeButton").objectReferenceValue = closeButton;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void WireChrome(SettingsPanelChrome chrome, Transform settingsRoot, Transform dialog)
    {
        if (chrome == null)
            return;

        Image dimOverlay = settingsRoot.GetComponent<Image>();
        SerializedObject so = new SerializedObject(chrome);
        so.FindProperty("dimOverlay").objectReferenceValue = dimOverlay;
        so.FindProperty("settingsDialog").objectReferenceValue = dialog as RectTransform;
        so.FindProperty("backButton").objectReferenceValue = null;
        so.FindProperty("enforceRuntimeLayout").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static Button GetTab(Dictionary<string, Button> tabs, string key) =>
        tabs.TryGetValue(key, out Button button) ? button : null;

    static void EnsureCloseButton(Button closeButton)
    {
        if (closeButton == null)
            return;

        closeButton.transition = Selectable.Transition.None;

        if (closeButton.GetComponent<SettingsPanelCloseButtonUI>() == null)
            closeButton.gameObject.AddComponent<SettingsPanelCloseButtonUI>();
    }

    static Transform FindTabBar(Transform dialog)
    {
        Transform direct = dialog.Find("TabBar");
        if (direct != null)
            return direct;

        for (int i = 0; i < dialog.childCount; i++)
        {
            Transform child = dialog.childCount > i ? dialog.GetChild(i) : null;
            if (child != null && string.Equals(child.name, "tabbar", StringComparison.OrdinalIgnoreCase))
                return child;
        }

        return null;
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start;
        while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
            settingsRoot = settingsRoot.parent;

        return settingsRoot != null;
    }

    static GameObject CreateUiObject(string name, Transform parent, params Type[] components)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);

        foreach (Type type in components)
        {
            if (type != typeof(RectTransform) && go.GetComponent(type) == null)
                go.AddComponent(type);
        }

        if (go.GetComponent<CanvasRenderer>() == null)
            go.AddComponent<CanvasRenderer>();

        return go;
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
