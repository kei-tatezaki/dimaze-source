#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 手置きで育った設定パネルのタブバーを、SettingsPanelTheme の寸法に合わせ直す。
///
/// 手置きの結果、実体は以下のようにズレていた:
///   - タブバーが中央アンカーの 100x100 の箱。中に 272x100 のタブを 4 つ詰めている
///   - HorizontalLayoutGroup が spacing=180 / childControlWidth=false で子を制御していない
///   - 箱がダイアログ上端から 94px 食い込み、ContentFrame（上端から 50px）と重なる
///   - オブジェクト名が "tabbar" / "normal" / "オーディオ" … で、整形ツールが素通りする
///
/// ここでやること（見た目を変えるのはレイアウト側。ここは構造を揃えるだけ）:
///   1. "tabbar" → "TabBar"、タブを正規名へリネーム
///   2. CloseButton をタブバーの先頭の子へ移動（設計書のワイヤーどおり）
///   3. TabDivider（2px の下線）を用意
///   4. SettingsPanelLayout.Apply で寸法・体裁を一括適用
///
/// メニュー: RogueAI / UI / Normalize Settings Tab Bar (Title + Main Canvas)
/// </summary>
public static class SettingsPanelTabBarNormalizeSetup
{
    const string Menu = "RogueAI/UI/Normalize Settings Tab Bar (Title + Main Canvas)";
    const string SelectionMenu = "RogueAI/UI/Normalize Settings Tab Bar (Selection)";
    /// <summary>設定パネルの唯一の実体。Main Canvas / TitleScene はこれのインスタンス。</summary>
    const string SettingsPanelPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/SettingsPanel.prefab";
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";

    /// <summary>タブバー内の並び順。SettingsMenuPanel の TabIndex* と同じ順序。</summary>
    static readonly (string Canonical, string[] Aliases)[] TabOrder =
    {
        ("CloseButton", new[] { "CloseButton", "閉じる", "Close" }),
        ("BackButton", new[] { "BackButton", "戻る", "Back" }),
        ("GeneralTabButton", new[] { "GeneralTabButton", "PlayTabButton", "normal", "一般", "General" }),
        ("AudioButton", new[] { "AudioButton", "AudioTabButton", "オーディオ", "音量", "Volume" }),
        ("KeyMouseTabButton", new[] { "KeyMouseTabButton", "マウスキーボード", "マウス/キーボード", "Mouse/Keyboard" }),
        ("ControllerTabButton", new[] { "ControllerTabButton", "コントローラー", "Controller" }),
        ("VideoTabButton", new[] { "VideoTabButton", "ビデオ", "Video" }),
    };

    [MenuItem(Menu, false, 20)]
    static void NormalizeAll()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Tab Bar", "プレイモードを終了してから実行してください。", "OK");
            return;
        }

        // 直すのは SettingsPanel.prefab **だけ**。Main Canvas / TitleScene はそのインスタンスなので、
        // インスタンス側でリネームや再親子付けをすると、Unity が親子付けを黙って拒否したうえ
        // リネームだけがオーバーライドとして残り、元プレハブと食い違う。
        int count = NormalizeInPrefab(SettingsPanelPrefabPath);

        int reverted = RevertNestedInstancesInPrefab(MainCanvasPrefabPath);
        if (SceneNeedsSeparateOpen(TitleScenePath))
            reverted += RevertNestedInstancesInScene(TitleScenePath);

        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog(
            "Tab Bar",
            count > 0
                ? $"SettingsPanel.prefab のタブバーを正規化し、インスタンス {reverted} 件を元プレハブに揃えました。"
                : "SettingsPanel.prefab が見つかりませんでした。",
            "OK");
    }

    /// <summary>
    /// 過去の整形ツールが積んだインスタンス側オーバーライドを捨て、元プレハブへ揃える。
    /// 揃えないと、直したはずのタブバーが古い寸法で上書きされ続ける。
    /// </summary>
    static int RevertNestedInstancesInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        int count = 0;
        try
        {
            foreach (GameObject instance in FindSettingsPanelInstances(prefabRoot.transform))
            {
                PrefabUtility.RevertPrefabInstance(instance, InteractionMode.AutomatedAction);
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

    static int RevertNestedInstancesInScene(string scenePath)
    {
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        int count = 0;
        foreach (GameObject sceneRoot in scene.GetRootGameObjects())
        {
            foreach (GameObject instance in FindSettingsPanelInstances(sceneRoot.transform))
            {
                PrefabUtility.RevertPrefabInstance(instance, InteractionMode.AutomatedAction);
                count++;
            }
        }

        if (count > 0)
            EditorSceneManager.SaveScene(scene);

        EditorSceneManager.CloseScene(scene, true);
        return count;
    }

    static List<GameObject> FindSettingsPanelInstances(Transform root)
    {
        var found = new List<GameObject>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "SettingsPanel" || !PrefabUtility.IsPartOfPrefabInstance(t.gameObject))
                continue;

            GameObject instanceRoot = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject);
            if (instanceRoot == null || found.Contains(instanceRoot))
                continue;

            if (AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot)) != SettingsPanelPrefabPath)
                continue;

            found.Add(instanceRoot);
        }

        return found;
    }

    [MenuItem(SelectionMenu, false, 21)]
    static void NormalizeSelection()
    {
        Transform root = Selection.activeGameObject != null
            ? GetSettingsPanelRoot(Selection.activeGameObject.transform)
            : null;

        if (root == null)
        {
            EditorUtility.DisplayDialog("Tab Bar", "SettingsPanel（またはその子）を選択してください。", "OK");
            return;
        }

        Undo.RegisterFullObjectHierarchyUndo(root.gameObject, "Normalize Settings Tab Bar");
        Normalize(root);
        EditorUtility.SetDirty(root.gameObject);
        if (root.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
    }

    /// <summary>Unity -batchmode -executeMethod SettingsPanelTabBarNormalizeSetup.RunBatch</summary>
    public static void RunBatch()
    {
        NormalizeInPrefab(SettingsPanelPrefabPath);
        RevertNestedInstancesInPrefab(MainCanvasPrefabPath);
        RevertNestedInstancesInScene(TitleScenePath);
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    public static void Normalize(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        Transform dialog = FindDeep(settingsRoot, "SettingsDialog");
        if (dialog == null)
            return;

        Transform tabBar = EnsureTabBar(dialog);
        MoveTabsIntoBar(settingsRoot, dialog, tabBar);
        EnsureTabDivider(dialog, tabBar);

        // 寸法・色・ラベル体裁は Layout / Theme が正。ここでは呼ぶだけ。
        SettingsPanelLayout.Apply(settingsRoot);
    }

    static Transform EnsureTabBar(Transform dialog)
    {
        Transform tabBar = SettingsPanelLayout.FindTabBar(dialog);
        if (tabBar == null)
        {
            var go = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.layer = dialog.gameObject.layer;
            go.transform.SetParent(dialog, false);
            tabBar = go.transform;
        }

        if (tabBar.name != "TabBar")
            tabBar.name = "TabBar";

        if (tabBar.GetComponent<HorizontalLayoutGroup>() == null)
            tabBar.gameObject.AddComponent<HorizontalLayoutGroup>();

        tabBar.SetSiblingIndex(0);
        return tabBar;
    }

    static void MoveTabsIntoBar(Transform settingsRoot, Transform dialog, Transform tabBar)
    {
        int order = 0;
        foreach ((string canonical, string[] aliases) in TabOrder)
        {
            Transform tab = FindByAliases(tabBar, aliases)
                ?? FindByAliases(dialog, aliases)
                ?? FindByAliasesDeep(settingsRoot, aliases);

            if (tab == null)
                continue;

            // タブ以外（設定行の Label など）を巻き込まないよう Button 必須。
            if (tab.GetComponent<Button>() == null)
                continue;

            if (tab.name != canonical)
                tab.name = canonical;

            if (tab.parent != tabBar)
                tab.SetParent(tabBar, false);

            tab.SetSiblingIndex(order);
            order++;
        }
    }

    static void EnsureTabDivider(Transform dialog, Transform tabBar)
    {
        Transform divider = dialog.Find("TabDivider");
        if (divider == null)
        {
            var go = new GameObject("TabDivider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = dialog.gameObject.layer;
            go.transform.SetParent(dialog, false);
            divider = go.transform;
        }

        Image image = divider.GetComponentOrNull<Image>() ?? divider.gameObject.AddComponent<Image>();
        image.color = SettingsPanelTheme.TabDivider;
        image.raycastTarget = false;

        divider.SetSiblingIndex(tabBar.GetSiblingIndex() + 1);
    }

    static Transform FindByAliases(Transform parent, string[] aliases)
    {
        if (parent == null)
            return null;

        foreach (string alias in aliases)
        {
            Transform found = parent.Find(alias);
            if (found != null)
                return found;
        }

        return null;
    }

    static Transform FindByAliasesDeep(Transform parent, string[] aliases)
    {
        foreach (string alias in aliases)
        {
            Transform found = FindDeep(parent, alias);
            if (found != null)
                return found;
        }

        return null;
    }

    static int NormalizeInPrefab(string prefabPath)
    {
        GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
        if (prefabRoot == null)
            return 0;

        int count = 0;
        try
        {
            foreach (SettingsMenuPanel panel in prefabRoot.GetComponentsInChildren<SettingsMenuPanel>(true))
            {
                Transform root = GetSettingsPanelRoot(panel.transform);
                if (root == null)
                    continue;

                Normalize(root);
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

    static bool SceneNeedsSeparateOpen(string scenePath)
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path == scenePath)
                return false;
        }

        return System.IO.File.Exists(scenePath);
    }

    static Transform GetSettingsPanelRoot(Transform start)
    {
        Transform t = start;
        while (t != null && t.name != "SettingsPanel")
            t = t.parent;

        return t;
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
