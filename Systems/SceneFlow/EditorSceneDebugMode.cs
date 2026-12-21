using UnityEngine;
using UnityEngine.SceneManagement;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Editor: PersistentBootstrap + コンテンツシーンを同時に開いて Play するときの検証モード。
/// インフラシーンをコンテンツとして誤認しない／スロット未選択時の最小ラン／スポーン fallback 等。
/// </summary>
public static class EditorSceneDebugMode
{
    const string PrefsKey = "RogueAI.EditorSceneDebugMode";

    public static readonly string[] InfrastructureSceneNames =
    {
        "PersistentBootstrap",
        "TGS_PersistentBootstrap",
        "DontDestroyOnLoad",
        "TitleScene",
    };

    public static bool IsEnabled
    {
        get
        {
#if UNITY_EDITOR
            return EditorPrefs.GetBool(PrefsKey, true);
#else
            return false;
#endif
        }
        set
        {
#if UNITY_EDITOR
            EditorPrefs.SetBool(PrefsKey, value);
#endif
        }
    }

    /// <summary>Play 中かつ Editor デバッグモード ON。</summary>
    public static bool IsActive =>
#if UNITY_EDITOR
        Application.isPlaying && IsEnabled;
#else
        false;
#endif

    public static bool SuppressOptionalUiWarnings => IsActive;

    public static bool IsInfrastructureScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
            return true;

        for (int i = 0; i < InfrastructureSceneNames.Length; i++)
        {
            if (sceneName == InfrastructureSceneNames[i])
                return true;
        }

        return false;
    }

    public static bool IsInfrastructureScene(Scene scene) =>
        !scene.IsValid() || IsInfrastructureScene(scene.name);

    /// <summary>
    /// タイトル経由の BootIntent が無く、スロットも未選択のとき最小ランを用意する。
    /// </summary>
    public static bool TryApplyMinimalSession(GameSessionState session, string contentSceneName)
    {
        if (!IsActive || session == null || session.HasActiveSlot)
            return false;

        // 旧テスト用スキル付与などで汚れた sidecar を引き継がない。
        PlayerSlotLearnedSkillsStore.Delete(0);

        // 所持金はデバッグキーで増やせるので、初期付与はしない。
        // エディタの即プレイは従来どおり拠点・ガイド記録などを残す（全消しの「はじめから」ではない）
        if (!session.StartNewGame(0, startingGold: 0f))
            return false;

        if (session.ActiveSave != null)
        {
            if (session.ActiveSave.persistentLearnedSkillIds == null)
                session.ActiveSave.persistentLearnedSkillIds = new System.Collections.Generic.List<string>();
            else
                session.ActiveSave.persistentLearnedSkillIds.Clear();
        }

        RunSaveData run = session.ActiveSave?.run;
        if (run != null)
        {
            run.lastSceneName = contentSceneName ?? string.Empty;

            // StartNewGame は InDungeon で始まるため、拠点シーンを直接 Play すると
            // 取引・就寝・出撃が phase 判定で全て弾かれる。シーン種別に phase を合わせる。
            if (GameSessionState.IsContinueHubScene(contentSceneName))
                run.phase = RunPhase.AtGuildHub;
            else if (!string.IsNullOrEmpty(contentSceneName)
                && contentSceneName.IndexOf("Dungeon", System.StringComparison.OrdinalIgnoreCase) >= 0)
                run.phase = RunPhase.InDungeon;
        }

        session.FlushActiveSlot();
        Debug.Log(
            "[EditorSceneDebugMode] スロット 0 にデバッグランを開始しました。"
            + " scene=" + (contentSceneName ?? "(none)")
            + " （メニュー RogueAI/Editor/Toggle Scene Debug Play Mode で OFF）");
        return true;
    }

#if UNITY_EDITOR
    const string MenuPath = "RogueAI/Editor/Toggle Scene Debug Play Mode";

    [MenuItem(MenuPath)]
    static void ToggleMenu()
    {
        IsEnabled = !IsEnabled;
        Debug.Log("[EditorSceneDebugMode] Enabled = " + IsEnabled);
    }

    [MenuItem(MenuPath, true)]
    static bool ToggleMenuValidate()
    {
        Menu.SetChecked(MenuPath, IsEnabled);
        return true;
    }
#endif
}
