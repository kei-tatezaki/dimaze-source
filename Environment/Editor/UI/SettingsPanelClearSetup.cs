#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 設定パネルの Hierarchy 中身を削除し、ルートのスクリプトだけ残す。
/// 作り直し前のクリーン状態に戻す。
/// メニュー: RogueAI / UI / Clear Settings Panel Contents
/// </summary>
public static class SettingsPanelClearSetup
{
    const string MenuPath = "RogueAI/UI/Clear Settings Panel Contents";
    const string MenuPathAll = "RogueAI/UI/Clear Settings Panel Contents (Title + Main Canvas)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";

    [MenuItem(MenuPath)]
    static void ClearFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Clear Settings Panel",
                "Hierarchy で SettingsPanel（またはその子）を選択してから実行してください。",
                "OK");
            return;
        }

        if (!ConfirmClear())
            return;

        Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Clear Settings Panel Contents");
        ClearSettingsPanel(settingsRoot);
        EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);

        EditorUtility.DisplayDialog(
            "Clear Settings Panel",
            "SettingsPanel の子オブジェクトを削除しました。\n"
            + "ルートの Image / 各スクリプトのみ残しています。\n\n"
            + "再構築: RogueAI/UI/Setup Settings Panel Shell",
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool ClearFromSelectionValidate() =>
        Selection.activeGameObject != null
        && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);

    [MenuItem(MenuPathAll)]
    static void ClearTitleAndMainCanvas()
    {
        if (!ConfirmClear())
            return;

        int cleared = RunBatchClearAll(saveAssets: true, includeOpenScenes: true);

        EditorUtility.DisplayDialog(
            "Clear Settings Panel",
            cleared > 0
                ? $"SettingsPanel を {cleared} 件クリアしました。\n子 Hierarchy は空です。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelClearSetup.RunBatchClearAll</summary>
    public static void RunBatchClearAll()
    {
        RunBatchClearAll(saveAssets: true, includeOpenScenes: false);
        EditorApplication.Exit(0);
    }

    public static int RunBatchClearAll(bool saveAssets, bool includeOpenScenes)
    {
        int cleared = 0;

        if (includeOpenScenes)
            cleared += ClearSettingsPanelsInOpenScenes();

        string openScenePath = SceneManager.GetActiveScene().path;
        if (openScenePath != TitleScenePath)
            cleared += ClearSettingsPanelInSceneAsset(TitleScenePath);

        cleared += ClearSettingsPanelInPrefab(MainCanvasPrefabPath);

        if (saveAssets)
            AssetDatabase.SaveAssets();

        return cleared;
    }

    static int ClearSettingsPanelsInOpenScenes()
    {
        int count = 0;
        SettingsMenuPanel[] panels = Object.FindObjectsByType<SettingsMenuPanel>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        foreach (SettingsMenuPanel panel in panels)
        {
            if (!TryGetSettingsPanelRoot(panel.transform, out Transform settingsRoot))
                continue;

            Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Clear Settings Panel Contents");
            ClearSettingsPanel(settingsRoot);
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);
            count++;
        }

        return count;
    }

    static int ClearSettingsPanelInSceneAsset(string scenePath)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int count = ClearSettingsPanelsInOpenScenes();
        if (count > 0)
            EditorSceneManager.SaveScene(scene);

        return count;
    }

    static int ClearSettingsPanelInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        SettingsMenuPanel[] panels = prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true);
        int count = 0;

        foreach (SettingsMenuPanel panel in panels)
        {
            if (!TryGetSettingsPanelRoot(panel.transform, out Transform settingsRoot))
                continue;

            ClearSettingsPanel(settingsRoot);
            count++;
        }

        if (count > 0)
            PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);

        PrefabUtility.UnloadPrefabContents(prefabRoot);
        return count;
    }

    public static void ClearSettingsPanel(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        for (int i = settingsRoot.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(settingsRoot.GetChild(i).gameObject);

        EnsureRootShell(settingsRoot);
        ClearPanelComponentReferences(settingsRoot);
        ClearTitleSettingsCloseButton(settingsRoot);

        settingsRoot.gameObject.SetActive(false);
        EditorUtility.SetDirty(settingsRoot.gameObject);
    }

    static void EnsureRootShell(Transform settingsRoot)
    {
        settingsRoot.gameObject.layer = 5;

        if (settingsRoot is RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
        }

        Image dim = settingsRoot.GetComponentOrNull<Image>() ?? settingsRoot.gameObject.AddComponent<Image>();
        dim.color = SettingsPanelTheme.DimOverlay;
        dim.raycastTarget = true;

        if (settingsRoot.GetComponent<SettingsMenuPanel>() == null)
            settingsRoot.gameObject.AddComponent<SettingsMenuPanel>();
        if (settingsRoot.GetComponent<SettingsPanelController>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelController>();
        if (settingsRoot.GetComponent<SettingsPanelChrome>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelChrome>();
        if (settingsRoot.GetComponent<SettingsPanelPadInput>() == null)
            settingsRoot.gameObject.AddComponent<SettingsPanelPadInput>();
    }

    static void ClearPanelComponentReferences(Transform settingsRoot)
    {
        Image dim = settingsRoot.GetComponent<Image>();
        SettingsMenuPanel menuPanel = settingsRoot.GetComponent<SettingsMenuPanel>();

        ClearObjectReferenceFields(settingsRoot.GetComponent<SettingsMenuPanel>());
        ClearObjectReferenceFields(settingsRoot.GetComponent<SettingsPanelChrome>());
        ClearObjectReferenceFields(settingsRoot.GetComponent<SettingsPanelPadInput>());

        SettingsPanelController controller = settingsRoot.GetComponent<SettingsPanelController>();
        if (controller != null)
        {
            SerializedObject controllerSo = new SerializedObject(controller);
            controllerSo.FindProperty("menuPanel").objectReferenceValue = menuPanel;
            controllerSo.ApplyModifiedPropertiesWithoutUndo();
        }

        SettingsPanelChrome chrome = settingsRoot.GetComponent<SettingsPanelChrome>();
        if (chrome != null)
        {
            SerializedObject chromeSo = new SerializedObject(chrome);
            chromeSo.FindProperty("dimOverlay").objectReferenceValue = dim;
            chromeSo.FindProperty("settingsDialog").objectReferenceValue = null;
            chromeSo.FindProperty("backButton").objectReferenceValue = null;
            chromeSo.ApplyModifiedPropertiesWithoutUndo();
        }

        SettingsPanelPadInput padInput = settingsRoot.GetComponent<SettingsPanelPadInput>();
        if (padInput != null)
        {
            SerializedObject padSo = new SerializedObject(padInput);
            padSo.FindProperty("menuPanel").objectReferenceValue = menuPanel;
            padSo.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    static void ClearTitleSettingsCloseButton(Transform settingsRoot)
    {
        TitleSettingsPanelUI titleUi = settingsRoot.GetComponent<TitleSettingsPanelUI>();
        if (titleUi == null)
            return;

        SerializedObject so = new SerializedObject(titleUi);
        SerializedProperty closeButton = so.FindProperty("closeButton");
        if (closeButton != null)
            closeButton.objectReferenceValue = null;

        SerializedProperty panelRoot = so.FindProperty("panelRoot");
        if (panelRoot != null && panelRoot.objectReferenceValue == null)
            panelRoot.objectReferenceValue = settingsRoot.gameObject;

        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void ClearObjectReferenceFields(Object component)
    {
        if (component == null)
            return;

        SerializedObject so = new SerializedObject(component);
        SerializedProperty prop = so.GetIterator();
        if (!prop.NextVisible(true))
            return;

        do
        {
            if (prop.propertyType == SerializedPropertyType.ObjectReference)
                prop.objectReferenceValue = null;
        } while (prop.NextVisible(false));

        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start;
        while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
            settingsRoot = settingsRoot.parent;

        return settingsRoot != null;
    }

    static bool ConfirmClear() =>
        EditorUtility.DisplayDialog(
            "Clear Settings Panel",
            "SettingsPanel の子オブジェクトをすべて削除します。\n"
            + "（ルートの Image / スクリプトは残します）\n\n"
            + "この操作は Undo できます。続行しますか？",
            "削除する",
            "キャンセル");
}
#endif
