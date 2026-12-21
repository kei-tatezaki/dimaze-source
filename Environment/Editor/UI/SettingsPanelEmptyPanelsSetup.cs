#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 手置き SettingsPanel に空の ContentFrame / 4 パネルだけ追加する（VideoPanel なし）。
/// TabBar や Row は触らない。
/// </summary>
public static class SettingsPanelEmptyPanelsSetup
{
    const string MenuPath = "RogueAI/UI/Ensure Settings Empty Panels";
    const string MenuPathMainCanvas = "RogueAI/UI/Ensure Settings Empty Panels (Main Canvas)";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    static readonly string[] PanelNames = { "GeneralPanel", "KeyMousePanel", "ControllerPanel", "AudioPanel" };

    [MenuItem(MenuPath)]
    static void EnsureFromSelection()
    {
        GameObject target = Selection.activeGameObject;
        if (target == null || !TryGetSettingsPanelRoot(target.transform, out Transform settingsRoot))
        {
            EditorUtility.DisplayDialog(
                "Settings Empty Panels",
                "SettingsPanel（またはその子）を選択してから実行してください。",
                "OK");
            return;
        }

        Undo.RegisterFullObjectHierarchyUndo(settingsRoot.gameObject, "Ensure Settings Empty Panels");
        if (!TryEnsureEmptyPanels(settingsRoot, out string error))
        {
            EditorUtility.DisplayDialog("Settings Empty Panels", error, "OK");
            return;
        }

        EditorUtility.SetDirty(settingsRoot.gameObject);
        if (settingsRoot.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(settingsRoot.gameObject.scene);

        EditorUtility.DisplayDialog(
            "Settings Empty Panels",
            "ContentFrame と 4 パネル（General / KeyMouse / Controller / Audio）を追加しました。\n"
            + "SettingsMenuPanel のパネル参照も配線済みです。",
            "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool EnsureFromSelectionValidate() =>
        Selection.activeGameObject != null
        && TryGetSettingsPanelRoot(Selection.activeGameObject.transform, out _);

    [MenuItem(MenuPathMainCanvas)]
    static void EnsureMainCanvasPrefab()
    {
        int count = EnsureInPrefabAsset(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog(
            "Settings Empty Panels",
            count > 0
                ? "Main Canvas.prefab に空パネルを追加しました。"
                : "SettingsPanel が見つかりませんでした。",
            "OK");
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelEmptyPanelsSetup.RunBatchMainCanvas</summary>
    public static void RunBatchMainCanvas()
    {
        EnsureInPrefabAsset(MainCanvasPrefabPath);
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    static int EnsureInPrefabAsset(string prefabPath)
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

                if (TryEnsureEmptyPanels(settingsRoot, out _))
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

    static bool TryEnsureEmptyPanels(Transform settingsRoot, out string error)
    {
        error = null;

        Transform dialog = settingsRoot.Find("SettingsDialog");
        if (dialog == null)
        {
            error = "SettingsDialog がありません。";
            return false;
        }

        Transform contentFrame = EnsureContentFrame(dialog);
        var panels = new GameObject[PanelNames.Length];

        for (int i = 0; i < PanelNames.Length; i++)
        {
            panels[i] = EnsureEmptyPanel(contentFrame, PanelNames[i]);
            panels[i].SetActive(i == 0);
        }

        WirePanelReferences(settingsRoot.GetComponent<SettingsMenuPanel>(), panels);
        SettingsPanelRowsSetup.EnsureGeneralPanelRows(settingsRoot);
        return true;
    }

    static Transform EnsureContentFrame(Transform dialog)
    {
        Transform contentFrame = dialog.Find("ContentFrame");
        if (contentFrame == null)
        {
            GameObject go = CreateUiObject("ContentFrame", dialog);
            contentFrame = go.transform;
        }

        Stretch(contentFrame as RectTransform);
        contentFrame.SetAsLastSibling();
        return contentFrame;
    }

    static GameObject EnsureEmptyPanel(Transform contentFrame, string panelName)
    {
        Transform existing = contentFrame.Find(panelName);
        if (existing != null)
            return existing.gameObject;

        GameObject panelGo = CreateUiObject(panelName, contentFrame);
        Stretch(panelGo.GetComponent<RectTransform>());

        Image legacyImage = panelGo.GetComponent<Image>();
        if (legacyImage != null)
            UnityEngine.Object.DestroyImmediate(legacyImage);

        return panelGo;
    }

    static void WirePanelReferences(SettingsMenuPanel menuPanel, GameObject[] panels)
    {
        if (menuPanel == null)
            return;

        SerializedObject so = new SerializedObject(menuPanel);
        so.FindProperty("generalPanel").objectReferenceValue = panels[0];
        so.FindProperty("keyMousePanel").objectReferenceValue = panels[1];
        so.FindProperty("controllerPanel").objectReferenceValue = panels[2];
        so.FindProperty("videoPanel").objectReferenceValue = null;
        so.FindProperty("audioPanel").objectReferenceValue = panels[3];
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static bool TryGetSettingsPanelRoot(Transform start, out Transform settingsRoot)
    {
        settingsRoot = start;
        while (settingsRoot != null && settingsRoot.name != "SettingsPanel")
            settingsRoot = settingsRoot.parent;

        return settingsRoot != null;
    }

    static GameObject CreateUiObject(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.AddComponent<CanvasRenderer>();
        return go;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }
}
#endif
