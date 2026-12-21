#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Valorant 風 SettingsPanel シェルを Editor 上で構築する。
/// メニュー: RogueAI / UI / Setup Settings Panel Shell
/// </summary>
public static class SettingsPanelShellSetup
{
    const string MenuPath = "RogueAI/UI/Setup Settings Panel Shell";
    const string MenuPathAll = "RogueAI/UI/Setup Settings Panel Shell (Title + Main Canvas)";
    const string MenuPathUnlock = "RogueAI/UI/Unlock Settings Panel Tabs (手動移動用)";
    const string MenuPathRestyleTabs = "RogueAI/UI/Restyle Settings Panel Tabs (Title Style)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";

    static bool s_recordUndo = true;

    [MenuItem(MenuPath)]
    static void SetupFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Settings Panel Shell",
                "Hierarchy で SettingsPanel（またはその子）を選択してから実行してください。",
                "OK");
            return;
        }

        if (!TryExecuteOnSettingsPanel(
                settingsRoot,
                "Setup Settings Panel Shell",
                BuildValorantShell,
                out string errorMessage,
                out string successDetail))
        {
            EditorUtility.DisplayDialog("Settings Panel Shell", errorMessage, "OK");
            return;
        }

        EditorUtility.DisplayDialog(
            "Settings Panel Shell",
            "Valorant 風設定パネルを構築しました。\n"
            + successDetail
            + "・旧 Header / Body / TabColumn は削除されます\n"
            + "・タブ: 一般 / マウス/キーボード / コントローラー / ビデオ / オーディオ\n"
            + "・L1/R1 でタブ切替できます\n"
            + "・一般タブに言語・感度行を追加します",
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool SetupFromSelectionValidate()
    {
        return Selection.activeGameObject != null
            && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);
    }

    [MenuItem(MenuPathUnlock)]
    static void UnlockTabsForManualEdit()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Settings Panel",
                "Hierarchy で SettingsPanel（またはその子）を選択してから実行してください。",
                "OK");
            return;
        }

        if (!TryExecuteOnSettingsPanel(
                settingsRoot,
                "Unlock Settings Panel Tabs",
                UnlockLegacyTabLayout,
                out string errorMessage,
                out _))
        {
            EditorUtility.DisplayDialog("Settings Panel", errorMessage, "OK");
            return;
        }

        EditorUtility.DisplayDialog(
            "Settings Panel",
            "TabColumn / Body / Header の Layout Group を外しました。\n"
            + "タブボタンを Scene ビューでドラッグできるようになります。\n\n"
            + "横並びに自動整列したい場合は\n"
            + "「Setup Settings Panel Shell」を実行してください。",
            "OK");
    }

    [MenuItem(MenuPathUnlock, true)]
    static bool UnlockTabsForManualEditValidate() => SetupFromSelectionValidate();

    [MenuItem(MenuPathRestyleTabs)]
    static void RestyleTabsFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Settings Panel",
                "SettingsPanel を選択してから実行してください。",
                "OK");
            return;
        }

        Transform tabBar = settingsRoot.Find("SettingsDialog/TabBar");
        if (tabBar == null)
        {
            EditorUtility.DisplayDialog(
                "Settings Panel",
                "TabBar がありません。\n先に Setup Settings Panel Shell を実行してください。",
                "OK");
            return;
        }

        if (!TryExecuteOnSettingsPanel(
                settingsRoot,
                "Restyle Settings Panel Tabs",
                root =>
                {
                    Transform tabBar = root.Find("SettingsDialog/TabBar");
                    if (tabBar == null)
                        throw new InvalidOperationException("TabBar がありません。先に Setup Settings Panel Shell を実行してください。");

                    NormalizeAllTabBarChildren(tabBar);
                    SettingsPanelLayout.ApplyShell(root);
                },
                out string errorMessage,
                out _))
        {
            EditorUtility.DisplayDialog("Settings Panel", errorMessage, "OK");
            return;
        }

        EditorUtility.DisplayDialog(
            "Settings Panel",
            "タブを TitleScene 基準（200×48 / 間隔24）に整えました。",
            "OK");
    }

    [MenuItem(MenuPathRestyleTabs, true)]
    static bool RestyleTabsFromSelectionValidate() => SetupFromSelectionValidate();

    static void UnlockLegacyTabLayout(Transform settingsRoot)
    {
        Transform dialog = settingsRoot.Find("SettingsDialog");
        if (dialog != null)
        {
            UnlockLayoutContainer(dialog.Find("Header"));
            UnlockLayoutContainer(dialog.Find("Body"));
            UnlockLayoutContainer(dialog.Find("TabColumn"));
            UnlockLayoutContainer(dialog.Find("TabBar"));
            return;
        }

        UnlockLayoutContainer(settingsRoot);
    }

    static void UnlockLayoutContainer(Transform container)
    {
        if (container == null)
            return;

        RemoveLayoutComponents(container.gameObject);

        for (int i = 0; i < container.childCount; i++)
        {
            Transform child = container.GetChild(i);
            if (IsTabObjectName(child.name))
                SetIgnoreLayout(child, true);
        }
    }

    static void RemoveLayoutComponents(GameObject go)
    {
        foreach (LayoutGroup layoutGroup in go.GetComponents<LayoutGroup>())
            DestroyObjectSafe(layoutGroup);

        foreach (ContentSizeFitter fitter in go.GetComponents<ContentSizeFitter>())
            DestroyObjectSafe(fitter);
    }

    static void SetIgnoreLayout(Transform target, bool ignore)
    {
        if (target == null)
            return;

        LayoutElement element = target.GetComponent<LayoutElement>();
        if (element == null)
            element = Undo.AddComponent<LayoutElement>(target.gameObject);

        element.ignoreLayout = ignore;
    }

    [MenuItem(MenuPathAll)]
    static void SetupTitleAndMainCanvas()
    {
        int fixedCount = RunBatchFixAll(saveAssets: true, includeOpenScenes: true);

        EditorUtility.DisplayDialog(
            "Settings Panel Shell",
            fixedCount > 0
                ? $"SettingsPanel を {fixedCount} 件整理しました。\nPlay でタブが横並びになるか確認してください。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelShellSetup.RunBatchFixAll</summary>
    public static void RunBatchFixAll()
    {
        RunBatchFixAll(saveAssets: true, includeOpenScenes: false);
        EditorApplication.Exit(0);
    }

    static int RunBatchFixAll(bool saveAssets, bool includeOpenScenes)
    {
        int fixedCount = 0;

        if (includeOpenScenes)
            fixedCount += FixSettingsPanelsInOpenScenes();

        string openScenePath = SceneManager.GetActiveScene().path;
        if (openScenePath != TitleScenePath)
            fixedCount += FixSettingsPanelInSceneAsset(TitleScenePath);

        fixedCount += FixSettingsPanelInPrefab(MainCanvasPrefabPath);

        if (saveAssets)
            AssetDatabase.SaveAssets();

        return fixedCount;
    }

    static int FixSettingsPanelsInOpenScenes()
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

            Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Setup Settings Panel Shell");
            BuildValorantShell(settingsRoot);
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);
            count++;
        }

        return count;
    }

    static int FixSettingsPanelInSceneAsset(string scenePath)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int count = FixSettingsPanelsInOpenScenes();
        if (count > 0)
            EditorSceneManager.SaveScene(scene);

        return count;
    }

    static int FixSettingsPanelInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        SettingsMenuPanel[] panels = prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true);
        int count = 0;

        foreach (SettingsMenuPanel panel in panels)
        {
            Transform settingsRoot = panel.transform;
            while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                settingsRoot = settingsRoot.parent;

            if (settingsRoot == null)
                continue;

            s_recordUndo = false;
            BuildValorantShell(settingsRoot);
            s_recordUndo = true;
            count++;
        }

        if (count > 0)
            PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);

        PrefabUtility.UnloadPrefabContents(prefabRoot);
        return count;
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start;
        while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
            settingsRoot = settingsRoot.parent;

        return settingsRoot != null;
    }

    static bool TryExecuteOnSettingsPanel(
        Transform settingsRoot,
        string undoName,
        Action<Transform> action,
        out string errorMessage,
        out string successDetail)
    {
        errorMessage = null;
        successDetail = string.Empty;

        try
        {
            if (IsScenePrefabInstance(settingsRoot))
            {
                string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(settingsRoot.gameObject);
                if (string.IsNullOrEmpty(prefabPath))
                {
                    errorMessage =
                        "Prefab インスタンス上では Hierarchy の変更ができません。\n"
                        + "Main Canvas を Prefab Mode で開くか、\n"
                        + "「Setup Settings Panel Shell (Title + Main Canvas)」を実行してください。";
                    return false;
                }

                GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    if (!TryFindSettingsPanelInHierarchy(prefabRoot.transform, out Transform editableRoot))
                    {
                        errorMessage = $"Prefab 内に SettingsPanel が見つかりません:\n{prefabPath}";
                        return false;
                    }

                    s_recordUndo = false;
                    action(editableRoot);
                    PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
                    successDetail = $"・Prefab を更新しました: {prefabPath}\n";
                }
                finally
                {
                    s_recordUndo = true;
                    PrefabUtility.UnloadPrefabContents(prefabRoot);
                }

                AssetDatabase.SaveAssets();
                return true;
            }

            if (s_recordUndo)
                Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, undoName);

            action(settingsRoot);
            MarkSettingsRootDirty(settingsRoot);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    static bool IsScenePrefabInstance(Transform settingsRoot)
    {
        if (!PrefabUtility.IsPartOfPrefabInstance(settingsRoot.gameObject))
            return false;

        PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && settingsRoot.gameObject.scene == stage.scene)
            return false;

        return true;
    }

    static bool TryFindSettingsPanelInHierarchy(Transform root, out Transform settingsPanel)
    {
        settingsPanel = null;
        SettingsMenuPanel[] panels = root.GetComponentsInChildren<SettingsMenuPanel>(true);
        foreach (SettingsMenuPanel panel in panels)
        {
            Transform candidate = panel.transform;
            while (candidate != null && candidate.name != "SettingsPanel")
                candidate = candidate.parent;

            if (candidate != null)
            {
                settingsPanel = candidate;
                return true;
            }
        }

        return false;
    }

    static void MarkSettingsRootDirty(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        EditorUtility.SetDirty(settingsRoot.gameObject);
        if (settingsRoot.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);
    }

    static void DestroyObjectSafe(UnityEngine.Object obj)
    {
        if (obj == null)
            return;

        if (s_recordUndo)
            Undo.DestroyObjectImmediate(obj);
        else
            UnityEngine.Object.DestroyImmediate(obj);
    }

    static bool TryReparent(Transform child, Transform parent)
    {
        if (child == null || parent == null || child.parent == parent)
            return child != null;

        child.SetParent(parent, false);
        return true;
    }

    static void BuildValorantShell(Transform settingsRoot)
    {
        EnsureLayer(settingsRoot, 5);

        Image dimOverlay = settingsRoot.GetComponentOrNull<Image>() ?? settingsRoot.gameObject.AddComponent<Image>();
        dimOverlay.color = SettingsPanelTheme.DimOverlay;
        dimOverlay.raycastTarget = true;
        StretchFullScreen(dimOverlay.rectTransform);

        SettingsMenuPanel menuPanel = settingsRoot.GetComponentOrNull<SettingsMenuPanel>()
            ?? settingsRoot.gameObject.AddComponent<SettingsMenuPanel>();

        if (settingsRoot.GetComponent<SettingsPanelController>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelController>();

        SettingsPanelChrome chrome = settingsRoot.GetComponentOrNull<SettingsPanelChrome>()
            ?? settingsRoot.gameObject.AddComponent<SettingsPanelChrome>();

        if (settingsRoot.GetComponent<SettingsPanelPadInput>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelPadInput>();

        Transform dialog = EnsureDialog(settingsRoot);
        Transform tabBar = EnsureChild(dialog, "TabBar");
        Transform tabDivider = EnsureTabDivider(dialog);
        Transform contentFrame = EnsureContentFrameAtDialog(dialog, settingsRoot);

        ConfigureTabBar(tabBar);
        ConfigureContentFrame(contentFrame);

        MigrateFlatTab(settingsRoot, tabBar, "BackButton");
        MigrateFlatTab(settingsRoot, tabBar, "GeneralTabButton");
        MigrateFlatTab(settingsRoot, tabBar, "PlayTabButton");
        MigrateFlatTab(settingsRoot, tabBar, "KeyMouseTabButton");
        MigrateFlatTab(settingsRoot, tabBar, "ControllerTabButton");
        MigrateFlatTab(settingsRoot, tabBar, "VideoTabButton");
        MigrateFlatTab(settingsRoot, tabBar, "AudioButton");
        MigrateFlatTab(settingsRoot, tabBar, "AudioTabButton");

        GameObject generalPanel = EnsureContentPanel(contentFrame, "GeneralPanel", settingsRoot);
        GameObject keyMousePanel = EnsureContentPanel(contentFrame, "KeyMousePanel", settingsRoot);
        GameObject controllerPanel = EnsureContentPanel(contentFrame, "ControllerPanel", settingsRoot);
        GameObject videoPanel = EnsureContentPanel(contentFrame, "VideoPanel", settingsRoot);
        GameObject audioPanel = EnsureContentPanel(contentFrame, "AudioPanel", settingsRoot);

        RemoveCanvasGroupsUnder(settingsRoot);
        DestroyLegacyShell(dialog, contentFrame);
        EnsureDialogChildOrder(dialog, tabBar, tabDivider, contentFrame);
        ConsolidateTabsIntoTabBar(settingsRoot, tabBar);
        RemoveDuplicateTabs(settingsRoot, tabBar);
        NormalizeAllTabBarChildren(tabBar);

        Button backButton = EnsureValorantTab(tabBar, "BackButton", GameStrings.Get("settings.back"), SettingsPanelTheme.BackButtonWidth);
        Button generalTab = EnsureValorantTab(tabBar, "GeneralTabButton", GameStrings.Get("settings.general_tab"));
        Button keyMouseTab = EnsureValorantTab(tabBar, "KeyMouseTabButton", GameStrings.Get("settings.tab_keymouse"));
        Button controllerTab = EnsureValorantTab(tabBar, "ControllerTabButton", GameStrings.Get("settings.tab_controller"));
        Button videoTab = EnsureValorantTab(tabBar, "VideoTabButton", GameStrings.Get("settings.video_tab"));
        Button audioTab = EnsureValorantTab(tabBar, "AudioButton", GameStrings.Get("settings.audio_tab"));

        generalPanel.SetActive(true);
        keyMousePanel.SetActive(false);
        controllerPanel.SetActive(false);
        videoPanel.SetActive(false);
        audioPanel.SetActive(false);

        WireChrome(chrome, dimOverlay, dialog as RectTransform, backButton);
        WireMenuPanel(menuPanel, generalPanel, keyMousePanel, controllerPanel, videoPanel, audioPanel,
            generalTab, keyMouseTab, controllerTab, videoTab, audioTab, backButton);

        RemoveLegacyFlatChildren(settingsRoot, dialog);
        ReparentOperationGuide(settingsRoot, dialog);
        NormalizeAllTabBarChildren(tabBar);
        LayoutRebuilder.ForceRebuildLayoutImmediate(tabBar as RectTransform);
        SettingsPanelLayout.ApplyShell(settingsRoot);
        SettingsPanelRowsSetup.EnsureDefaultRows(settingsRoot);
        EditorUtility.SetDirty(settingsRoot.gameObject);
    }

    static Transform EnsureDialog(Transform settingsRoot)
    {
        Transform dialog = settingsRoot.Find("SettingsDialog");
        if (dialog != null)
        {
            StretchDialog(dialog as RectTransform);
            Image dialogImage = dialog.GetComponent<Image>();
            if (dialogImage != null)
                dialogImage.color = SettingsPanelTheme.DialogBackground;
            return dialog;
        }

        GameObject dialogGo = CreateUiObject("SettingsDialog", settingsRoot, typeof(Image));
        Image image = dialogGo.GetComponent<Image>();
        image.color = SettingsPanelTheme.DialogBackground;
        image.raycastTarget = true;
        StretchDialog(dialogGo.GetComponent<RectTransform>());
        return dialogGo.transform;
    }

    static void StretchDialog(RectTransform dialogRt)
    {
        dialogRt.anchorMin = Vector2.zero;
        dialogRt.anchorMax = Vector2.one;
        dialogRt.offsetMin = new Vector2(
            SettingsPanelTheme.DialogMarginLeft,
            SettingsPanelTheme.DialogMarginBottom);
        dialogRt.offsetMax = new Vector2(
            -SettingsPanelTheme.DialogMarginRight,
            -SettingsPanelTheme.DialogMarginTop);
    }

    static Transform EnsureTabDivider(Transform dialog)
    {
        Transform divider = dialog.Find("TabDivider");
        if (divider == null)
        {
            GameObject dividerGo = CreateUiObject("TabDivider", dialog, typeof(Image));
            divider = dividerGo.transform;
        }

        Image image = divider.GetComponent<Image>();
        image.color = SettingsPanelTheme.TabDivider;
        image.raycastTarget = false;

        RectTransform rt = divider as RectTransform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -SettingsPanelLayout.TabBarHeight);
        rt.sizeDelta = new Vector2(-48f, SettingsPanelLayout.TabDividerHeight);
        return divider;
    }

    static void ConfigureTabBar(Transform tabBar)
    {
        RectTransform rt = tabBar as RectTransform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0f, SettingsPanelLayout.TabBarHeight);

        HorizontalLayoutGroup layout = tabBar.GetComponentOrNull<HorizontalLayoutGroup>()
            ?? tabBar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(
            (int)SettingsPanelTheme.TabBarPaddingH,
            (int)SettingsPanelTheme.TabBarPaddingH,
            0,
            0);
        layout.spacing = SettingsPanelTheme.TabBarSpacing;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
    }

    static Transform EnsureContentFrameAtDialog(Transform dialog, Transform settingsRoot)
    {
        Transform contentFrame = dialog.Find("ContentFrame");
        if (contentFrame == null)
        {
            Transform legacyBody = dialog.Find("Body");
            if (legacyBody != null)
                contentFrame = legacyBody.Find("ContentFrame");
        }

        if (contentFrame == null)
        {
            foreach (Transform child in EnumerateAllDescendants(settingsRoot))
            {
                if (child.name == "ContentFrame")
                {
                    contentFrame = child;
                    break;
                }
            }
        }

        if (contentFrame == null)
            contentFrame = CreateUiObject("ContentFrame", dialog).transform;
        else if (contentFrame.parent != dialog)
            TryReparent(contentFrame, dialog);

        return contentFrame;
    }

    static void ConfigureContentFrame(Transform contentFrame)
    {
        float topInset = SettingsPanelLayout.TabBarHeight + SettingsPanelLayout.TabDividerHeight;
        RectTransform rt = contentFrame as RectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = new Vector2(0f, -topInset);
    }

    static void DestroyLegacyShell(Transform dialog, Transform contentFrame)
    {
        Transform body = dialog.Find("Body");
        if (body != null && contentFrame != null && contentFrame.IsChildOf(body))
        {
            Debug.LogWarning(
                "[SettingsPanelShellSetup] ContentFrame が Body 内に残っているため Body は削除しません。"
                + " Prefab Mode で Shell 構築を実行してください。",
                dialog);
            DestroyChildIfExists(dialog, "Header");
            return;
        }

        DestroyChildIfExists(dialog, "Body");
        DestroyChildIfExists(dialog, "Header");
        DestroyChildIfExists(dialog, "TabColumn");
    }

    static void DestroyChildIfExists(Transform parent, string childName)
    {
        Transform child = parent.Find(childName);
        if (child != null)
            DestroyObjectSafe(child.gameObject);
    }

    static void EnsureDialogChildOrder(Transform dialog, Transform tabBar, Transform tabDivider, Transform contentFrame)
    {
        if (tabBar != null)
            tabBar.SetSiblingIndex(0);

        if (tabDivider != null)
            tabDivider.SetSiblingIndex(1);

        if (contentFrame != null)
            contentFrame.SetSiblingIndex(2);
    }

    static void RemoveCanvasGroupsUnder(Transform root)
    {
        foreach (CanvasGroup group in root.GetComponentsInChildren<CanvasGroup>(true))
        {
            if (group == null)
                continue;

            DestroyObjectSafe(group);
        }
    }

    static void ConsolidateTabsIntoTabBar(Transform settingsRoot, Transform tabBar)
    {
        Dictionary<string, Transform> canonical = new Dictionary<string, Transform>();

        foreach (Transform child in EnumerateAllDescendants(settingsRoot))
        {
            if (child == null || child == tabBar)
                continue;

            if (!IsTabObjectName(child.name))
                continue;

            string canonicalName = CanonicalTabName(child.name);
            if (!canonical.TryGetValue(canonicalName, out Transform keeper))
            {
                canonical[canonicalName] = child;
                continue;
            }

            bool keepExisting = keeper.IsChildOf(tabBar);
            bool keepNew = child.IsChildOf(tabBar);
            if (keepNew && !keepExisting)
            {
                DestroyObjectSafe(keeper.gameObject);
                canonical[canonicalName] = child;
            }
            else
            {
                DestroyObjectSafe(child.gameObject);
            }
        }
    }

    static void RemoveDuplicateTabs(Transform settingsRoot, Transform tabBar)
    {
        HashSet<string> seenInTabBar = new HashSet<string>();

        for (int i = tabBar.childCount - 1; i >= 0; i--)
        {
            Transform child = tabBar.GetChild(i);
            string canonicalName = CanonicalTabName(child.name);
            if (seenInTabBar.Add(canonicalName))
                continue;

            DestroyObjectSafe(child.gameObject);
        }

        foreach (Transform child in EnumerateAllDescendants(settingsRoot))
        {
            if (child == null || child.parent == tabBar || !IsTabObjectName(child.name))
                continue;

            DestroyObjectSafe(child.gameObject);
        }
    }

    static IEnumerable<Transform> EnumerateAllDescendants(Transform root)
    {
        if (root == null)
            yield break;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            yield return child;

            foreach (Transform nested in EnumerateAllDescendants(child))
                yield return nested;
        }
    }

    static bool IsTabObjectName(string name) =>
        name is "BackButton"
            or "GeneralTabButton"
            or "PlayTabButton"
            or "KeyMouseTabButton"
            or "ControllerTabButton"
            or "VideoTabButton"
            or "AudioButton"
            or "AudioTabButton";

    static string CanonicalTabName(string name) =>
        name == "AudioTabButton" ? "AudioButton" : name;

    static void NormalizeAllTabBarChildren(Transform tabBar)
    {
        if (tabBar == null)
            return;

        for (int i = 0; i < tabBar.childCount; i++)
        {
            Transform child = tabBar.GetChild(i);
            NormalizeTabForLayout(child as RectTransform, SettingsPanelTheme.GetTabWidth(child.name));
            SettingsPanelTabStyle.ApplyTitleStyle(child);
        }
    }

    static void NormalizeTabForLayout(RectTransform tabRt, float minWidth)
    {
        if (tabRt == null)
            return;

        tabRt.localScale = Vector3.one;
        tabRt.localRotation = Quaternion.identity;
        tabRt.anchorMin = new Vector2(0f, 0f);
        tabRt.anchorMax = new Vector2(0f, 1f);
        tabRt.pivot = new Vector2(0f, 0.5f);
        tabRt.anchoredPosition = Vector2.zero;
        tabRt.sizeDelta = new Vector2(minWidth, 0f);

        LayoutElement element = tabRt.GetComponentOrNull<LayoutElement>() ?? tabRt.gameObject.AddComponent<LayoutElement>();
        element.ignoreLayout = false;
        element.minWidth = minWidth;
        element.preferredWidth = minWidth;
        element.minHeight = SettingsPanelLayout.TabBarHeight;
        element.preferredHeight = SettingsPanelLayout.TabBarHeight;
        element.flexibleWidth = 0f;
        element.flexibleHeight = 0f;
    }

    static Button EnsureValorantTab(Transform tabBar, string name, string labelText, float minWidth = -1f)
    {
        if (minWidth < 0f)
            minWidth = SettingsPanelTheme.GetTabWidth(name);

        Transform existing = tabBar.Find(name);
        GameObject buttonGo;
        if (existing != null)
        {
            buttonGo = existing.gameObject;
        }
        else
        {
            buttonGo = CreateUiObject(name, tabBar, typeof(Image), typeof(Button));
            Image buttonImage = buttonGo.GetComponent<Image>();
            buttonImage.color = new Color(0.12f, 0.13f, 0.16f, 0f);
            buttonImage.raycastTarget = true;

            Button button = buttonGo.GetComponent<Button>();
            button.transition = Selectable.Transition.None;

            GameObject labelGo = CreateUiObject("Label", buttonGo.transform, typeof(TextMeshProUGUI));
            RectTransform labelRt = labelGo.GetComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(SettingsPanelTheme.TabLabelPaddingH, 0f);
            labelRt.offsetMax = new Vector2(-SettingsPanelTheme.TabLabelPaddingH, 0f);

            TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
            label.text = labelText;
            label.fontSize = SettingsPanelTheme.TabFontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.color = SettingsPanelTheme.TabInactive;

            string stringKey = SettingsPanelTheme.GetTabStringKey(name);
            if (!string.IsNullOrEmpty(stringKey))
            {
                LocalizedText localized = labelGo.AddComponent<LocalizedText>();
                localized.SetKey(stringKey);
            }

            GameObject underlineGo = CreateUiObject("Underline", buttonGo.transform, typeof(Image));
            RectTransform underlineRt = underlineGo.GetComponent<RectTransform>();
            underlineRt.anchorMin = new Vector2(0f, 0f);
            underlineRt.anchorMax = new Vector2(1f, 0f);
            underlineRt.pivot = new Vector2(0.5f, 0f);
            underlineRt.anchoredPosition = Vector2.zero;
            underlineRt.sizeDelta = new Vector2(0f, 3f);
            Image underline = underlineGo.GetComponent<Image>();
            underline.color = SettingsPanelTheme.TabActive;
            underline.enabled = false;
            underline.raycastTarget = false;
        }

        NormalizeTabForLayout(buttonGo.GetComponent<RectTransform>(), minWidth);
        SettingsPanelTabStyle.ApplyTitleStyle(buttonGo.transform);

        if (buttonGo.GetComponent<SettingsTabButtonUI>() == null)
            buttonGo.AddComponent<SettingsTabButtonUI>();

        TextMeshProUGUI existingLabel = buttonGo.GetComponentInChildren<TextMeshProUGUI>();
        if (existingLabel != null && string.IsNullOrEmpty(SettingsPanelTheme.GetTabStringKey(name)))
            existingLabel.text = labelText;

        return buttonGo.GetComponent<Button>();
    }

    static void WireChrome(SettingsPanelChrome chrome, Image dimOverlay, RectTransform dialog, Button backButton)
    {
        SerializedObject so = new SerializedObject(chrome);
        so.FindProperty("dimOverlay").objectReferenceValue = dimOverlay;
        so.FindProperty("settingsDialog").objectReferenceValue = dialog;
        so.FindProperty("backButton").objectReferenceValue = backButton;
        so.FindProperty("enforceRuntimeLayout").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void WireMenuPanel(
        SettingsMenuPanel menuPanel,
        GameObject generalPanel,
        GameObject keyMousePanel,
        GameObject controllerPanel,
        GameObject videoPanel,
        GameObject audioPanel,
        Button generalTab,
        Button keyMouseTab,
        Button controllerTab,
        Button videoTab,
        Button audioTab,
        Button backButton)
    {
        SerializedObject so = new SerializedObject(menuPanel);
        so.FindProperty("generalPanel").objectReferenceValue = generalPanel;
        so.FindProperty("keyMousePanel").objectReferenceValue = keyMousePanel;
        so.FindProperty("controllerPanel").objectReferenceValue = controllerPanel;
        so.FindProperty("videoPanel").objectReferenceValue = videoPanel;
        so.FindProperty("audioPanel").objectReferenceValue = audioPanel;
        so.FindProperty("generalTabButton").objectReferenceValue = generalTab;
        so.FindProperty("keyMouseTabButton").objectReferenceValue = keyMouseTab;
        so.FindProperty("controllerTabButton").objectReferenceValue = controllerTab;
        so.FindProperty("videoTabButton").objectReferenceValue = videoTab;
        so.FindProperty("audioButton").objectReferenceValue = audioTab;
        so.FindProperty("backButton").objectReferenceValue = backButton;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static GameObject EnsureContentPanel(Transform contentFrame, string panelName, Transform settingsRoot)
    {
        Transform existing = contentFrame.Find(panelName);
        if (existing == null)
            existing = settingsRoot.Find(panelName);

        if (existing != null)
        {
            if (existing.parent != contentFrame)
            {
                TryReparent(existing, contentFrame);
                StretchFullScreen(existing as RectTransform);
            }

            EnsureScrollView(existing);
            return existing.gameObject;
        }

        GameObject panelGo = CreateUiObject(panelName, contentFrame);
        StretchFullScreen(panelGo.GetComponent<RectTransform>());
        EnsureScrollView(panelGo.transform);
        return panelGo;
    }

    static void EnsureScrollView(Transform panel)
    {
        Transform scroll = panel.Find("Scroll View");
        if (scroll != null)
            return;

        GameObject scrollGo = CreateUiObject("Scroll View", panel, typeof(Image), typeof(ScrollRect));
        StretchFullScreen(scrollGo.GetComponent<RectTransform>());

        Image scrollImage = scrollGo.GetComponent<Image>();
        scrollImage.color = new Color(0f, 0f, 0f, 0f);
        scrollImage.raycastTarget = false;

        GameObject viewportGo = CreateUiObject("Viewport", scrollGo.transform, typeof(Image), typeof(Mask));
        StretchFullScreen(viewportGo.GetComponent<RectTransform>());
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

        VerticalLayoutGroup contentLayout = contentGo.GetComponent<VerticalLayoutGroup>();
        contentLayout.padding = new RectOffset(32, 32, 20, 20);
        contentLayout.spacing = SettingsPanelTheme.RowSpacing;
        contentLayout.childAlignment = TextAnchor.UpperLeft;
        contentLayout.childControlWidth = true;
        contentLayout.childControlHeight = true;
        contentLayout.childForceExpandWidth = true;
        contentLayout.childForceExpandHeight = false;

        ContentSizeFitter fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.content = contentRt;
        scrollRect.viewport = viewportGo.GetComponent<RectTransform>();
        scrollRect.horizontal = false;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
    }

    static void MigrateFlatTab(Transform settingsRoot, Transform tabBar, string name)
    {
        Transform flat = FindTabCandidate(settingsRoot, tabBar, name);
        if (flat == null)
            return;

        if (flat.parent == tabBar)
        {
            float tabWidth = SettingsPanelTheme.GetTabWidth(name == "AudioTabButton" ? "AudioButton" : name);
            NormalizeTabForLayout(flat as RectTransform, tabWidth);
            SettingsPanelTabStyle.ApplyTitleStyle(flat);
            return;
        }

        TryReparent(flat, tabBar);
        float width = SettingsPanelTheme.GetTabWidth(name == "AudioTabButton" ? "AudioButton" : name);
        NormalizeTabForLayout(flat as RectTransform, width);
        SettingsPanelTabStyle.ApplyTitleStyle(flat);
    }

    static Transform FindTabCandidate(Transform settingsRoot, Transform tabBar, string name)
    {
        string[] aliases = name == "AudioButton"
            ? new[] { "AudioButton", "AudioTabButton" }
            : new[] { name };

        foreach (Transform child in EnumerateAllDescendants(settingsRoot))
        {
            if (child == null || child.parent == tabBar)
                continue;

            foreach (string alias in aliases)
            {
                if (child.name == alias)
                    return child;
            }
        }

        return null;
    }

    static void RemoveLegacyFlatChildren(Transform settingsRoot, Transform dialog)
    {
        for (int i = settingsRoot.childCount - 1; i >= 0; i--)
        {
            Transform child = settingsRoot.GetChild(i);
            if (child == dialog)
                continue;

            string n = child.name;
            if (n is "BackButton" or "GeneralTabButton" or "PlayTabButton" or "KeyMouseTabButton"
                or "ControllerTabButton" or "VideoTabButton" or "AudioButton" or "AudioTabButton")
            {
                DestroyObjectSafe(child.gameObject);
            }
        }
    }

    static void ReparentOperationGuide(Transform settingsRoot, Transform dialog)
    {
        Transform guide = settingsRoot.Find("MenuOperationGuide");
        if (guide == null || guide.parent == dialog)
            return;

        TryReparent(guide, dialog);
    }

    static Transform EnsureChild(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        if (child != null)
            return child;

        return CreateUiObject(name, parent).transform;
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

    static void StretchFullScreen(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    static void EnsureLayer(Transform root, int layer) => SetLayerRecursive(root, layer);

    static void SetLayerRecursive(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        for (int i = 0; i < t.childCount; i++)
            SetLayerRecursive(t.GetChild(i), layer);
    }

    public static void BuildShell(Transform settingsRoot) => BuildValorantShell(settingsRoot);

    public static void UnlockTabs(Transform settingsRoot) => UnlockLegacyTabLayout(settingsRoot);

    public static bool TryBuildShell(Transform settingsRoot, out string errorMessage, out string successDetail) =>
        TryExecuteOnSettingsPanel(settingsRoot, "Setup Settings Panel Shell", BuildValorantShell, out errorMessage, out successDetail);

    public static bool TryUnlockTabs(Transform settingsRoot, out string errorMessage) =>
        TryExecuteOnSettingsPanel(settingsRoot, "Unlock Settings Panel Tabs", UnlockLegacyTabLayout, out errorMessage, out _);
}

[CustomEditor(typeof(SettingsPanelChrome))]
public sealed class SettingsPanelChromeEditor : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox(
            "Valorant 風シェル\n" +
            "・暗幕 + 全画面に近い SettingsDialog\n" +
            "・上部 TabBar（横並び）\n" +
            "・L1/R1 タブ切替（SettingsPanelPadInput）\n\n" +
            "未構築: RogueAI / UI / Setup Settings Panel Shell",
            MessageType.Info);
        DrawDefaultInspector();
    }
}

[CustomEditor(typeof(SettingsMenuPanel))]
public sealed class SettingsMenuPanelEditor : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox(
            "パッド操作\n" +
            "・L1 / R1: タブ切替\n" +
            "・↑ ↓: 設定行\n" +
            "・← →: タブ内横移動 / オンオフ切替\n" +
            "・B: 閉じる（タイトル/メニュー側）",
            MessageType.Info);
        DrawDefaultInspector();

        var panel = (SettingsMenuPanel)target;

        if (GUILayout.Button("重なりを修正 (Shell 構築)"))
        {
            Transform settingsRoot = panel.transform;
            while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                settingsRoot = settingsRoot.parent;

            if (settingsRoot != null)
            {
                if (!SettingsPanelShellSetup.TryBuildShell(settingsRoot, out string errorMessage, out _))
                    Debug.LogError($"[SettingsMenuPanel] Shell 構築失敗: {errorMessage}");
            }
        }

        if (GUILayout.Button("タブの固定を解除 (手動移動)"))
        {
            Transform settingsRoot = panel.transform;
            while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
                settingsRoot = settingsRoot.parent;

            if (settingsRoot != null)
            {
                if (!SettingsPanelShellSetup.TryUnlockTabs(settingsRoot, out string errorMessage))
                    Debug.LogError($"[SettingsMenuPanel] 固定解除失敗: {errorMessage}");
            }
        }

        if (GUILayout.Button("参照を検証"))
            ((SettingsMenuPanel)target).ValidateReferences(logErrors: true);
    }
}
#endif
