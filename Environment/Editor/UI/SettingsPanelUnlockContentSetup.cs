#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ContentFrame 以下の Layout 系を外し、RectTransform を手で触れるようにする。
/// </summary>
public static class SettingsPanelUnlockContentSetup
{
    const string MenuPath = "RogueAI/UI/Unlock Settings Panel Content (手動編集)";
    const string MenuPathMainCanvas = "RogueAI/UI/Unlock Settings Panel Content (Main Canvas)";
    const string MenuPathColors = "RogueAI/UI/Apply Settings Panel Colors Only";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    [MenuItem(MenuPath)]
    static void UnlockFromSelection()
    {
        if (!TryGetSettingsPanelRoot(Selection.activeGameObject?.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog("Unlock Settings Panel", "SettingsPanel を選択してください。", "OK");
            return;
        }

        Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Unlock Settings Panel Content");
        UnlockContent(settingsRoot);
        ApplyColorsOnly(settingsRoot);
        EditorUtility.SetDirty(settingsRoot.gameObject);
        if (settingsRoot.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);

        EditorUtility.DisplayDialog(
            "Unlock Settings Panel",
            "ContentFrame 以下の LayoutElement / Layout Group / ContentSizeFitter を外しました。\n"
            + "SettingsDialog の色だけ Valorant 風に更新しました。\n"
            + "RectTransform は手置きのまま触れます。",
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool UnlockFromSelectionValidate() =>
        Selection.activeGameObject != null
        && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);

    [MenuItem(MenuPathMainCanvas)]
    static void UnlockMainCanvasPrefab()
    {
        int count = UnlockInPrefab(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog(
            "Unlock Settings Panel",
            count > 0
                ? "Main Canvas.prefab の Content を手動編集可能にしました。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    [MenuItem(MenuPathColors)]
    static void ApplyColorsFromSelection()
    {
        if (!TryGetSettingsPanelRoot(Selection.activeGameObject?.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog("Settings Panel Colors", "SettingsPanel を選択してください。", "OK");
            return;
        }

        Undo.RecordObject(settingsRoot.gameObject, "Apply Settings Panel Colors");
        ApplyColorsOnly(settingsRoot);
        EditorUtility.SetDirty(settingsRoot.gameObject);
    }

    static int UnlockInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        int count = 0;
        try
        {
            foreach (SettingsMenuPanel panel in prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true))
            {
                Transform settingsRoot = GetSettingsPanelRoot(panel.transform);
                if (settingsRoot == null)
                    continue;

                UnlockContent(settingsRoot);
                ApplyColorsOnly(settingsRoot);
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

    static void UnlockContent(Transform settingsRoot)
    {
        Transform contentFrame = settingsRoot.Find("SettingsDialog/ContentFrame")
            ?? FindDeep(settingsRoot, "ContentFrame");

        if (contentFrame == null)
            return;

        UnlockRecursive(contentFrame);
    }

    static void UnlockRecursive(Transform node)
    {
        if (node == null)
            return;

        RemoveLayoutComponents(node.gameObject);

        for (int i = 0; i < node.childCount; i++)
            UnlockRecursive(node.GetChild(i));
    }

    static void RemoveLayoutComponents(GameObject go)
    {
        foreach (LayoutElement element in go.GetComponents<LayoutElement>())
            Object.DestroyImmediate(element);

        foreach (LayoutGroup group in go.GetComponents<LayoutGroup>())
            Object.DestroyImmediate(group);

        foreach (ContentSizeFitter fitter in go.GetComponents<ContentSizeFitter>())
            Object.DestroyImmediate(fitter);
    }

    static void ApplyColorsOnly(Transform settingsRoot)
    {
        Image rootImage = settingsRoot.GetComponent<Image>();
        if (rootImage != null)
            rootImage.color = SettingsPanelTheme.DimOverlay;

        Transform dialog = settingsRoot.Find("SettingsDialog") ?? FindDeep(settingsRoot, "SettingsDialog");
        if (dialog == null)
            return;

        Image dialogImage = dialog.GetComponent<Image>();
        if (dialogImage != null)
            dialogImage.color = SettingsPanelTheme.DialogBackground;
    }

    static Transform GetSettingsPanelRoot(Transform start)
    {
        Transform t = start;
        while (t != null && t.name != "SettingsPanel")
            t = t.parent;

        return t;
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start != null ? GetSettingsPanelRoot(start) : null;
        return settingsRoot != null;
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
}
#endif
