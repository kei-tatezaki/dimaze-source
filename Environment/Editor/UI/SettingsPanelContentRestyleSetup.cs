#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 手置き SettingsPanel の Content エリアを Valorant 風に整える（TabBar 位置は維持）。
/// </summary>
public static class SettingsPanelContentRestyleSetup
{
    const string MenuPath = "RogueAI/UI/Restyle Settings Panel Content";
    const string MenuPathMainCanvas = "RogueAI/UI/Restyle Settings Panel Content (Main Canvas)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    [MenuItem(MenuPath)]
    static void RestyleFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Restyle Settings Panel",
                "SettingsPanel を選択してから実行してください。",
                "OK");
            return;
        }

        ApplyRestyle(settingsRoot);
        EditorUtility.SetDirty(settingsRoot.gameObject);
        EditorUtility.DisplayDialog(
            "Restyle Settings Panel",
            "背景色・Scroll 全幅・行サイズを Valorant 風に更新しました。",
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool RestyleFromSelectionValidate() =>
        Selection.activeGameObject != null
        && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);

    [MenuItem(MenuPathMainCanvas)]
    static void RestyleMainCanvasPrefab()
    {
        int count = RestyleInPrefab(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog(
            "Restyle Settings Panel",
            count > 0
                ? "Main Canvas.prefab を Valorant 風 Content に更新しました。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelContentRestyleSetup.RunBatchMainCanvas</summary>
    public static void RunBatchMainCanvas()
    {
        RestyleInPrefab(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    static int RestyleInPrefab(string prefabPath)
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

                ApplyRestyle(settingsRoot);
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

    static void ApplyRestyle(Transform settingsRoot)
    {
        SettingsPanelLayout.ApplyContentVisuals(settingsRoot);
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start;
        while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
            settingsRoot = settingsRoot.parent;

        return settingsRoot != null;
    }
}
#endif
