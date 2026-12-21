using UnityEngine;

/// <summary>
/// バックパック / システムメニュー（設定含む）表示中の時間停止。
///
/// <para>
/// ロード中（<see cref="UiPanelBlockState.IsLoading"/>）は時間を止めない。
/// timeScale=0 のままだと LoadSceneAsync や生成コルーチンが進まず、ロードが終わらなくなる。
/// パネルが開いたままロードへ入ったら一旦ポーズを外し、ロード明けの通知で掛け直す。
/// </para>
/// </summary>
public static class GameplayMenuPause
{
    static float savedTimeScale = 1f;
    static float savedFixedDeltaTime = 0.02f;
    static bool isActive;

    public static bool IsPaused => isActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Initialize()
    {
        isActive = false;
        GameplayWorldPause.Resume();
        savedTimeScale = 1f;
        savedFixedDeltaTime = 0.02f;
        UiPanelStack.Changed -= Reevaluate;
        UiPanelStack.Changed += Reevaluate;
        UiPanelBlockState.LoadingChanged -= Reevaluate;
        UiPanelBlockState.LoadingChanged += Reevaluate;
    }

    static void Reevaluate()
    {
        bool panelWantsPause = UiPanelStack.IsLayerOpen(UiPanelStack.Layer.Inventory)
            || UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SystemMenu)
            || UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SkillSwap);

        // ロード中は絶対に timeScale=0 にしない。LoadSceneAsync や生成コルーチンが進まなくなる。
        // パネルが開いたままロードに入った場合はここで一旦ポーズを外し、ロード明けに掛け直す。
        bool shouldPause = panelWantsPause && !UiPanelBlockState.IsLoading;

        if (shouldPause == isActive)
            return;

        isActive = shouldPause;
        if (shouldPause)
            ApplyPause();
        else
            RestoreTime();
    }

    static void ApplyPause()
    {
        CombatHitStop.Cancel();
        PlayerAbsorbState.CancelSlowdownHoldAndRestore();

        savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        savedFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
        Time.timeScale = 0f;

        // timeScale では止まらない音・実時間の粒子とアニメーター・実時間で動く見た目も止める
        GameplayWorldPause.Pause();
    }

    static void RestoreTime()
    {
        GameplayWorldPause.Resume();

        if (GameplayGuidePause.IsPaused)
        {
            Time.timeScale = 0f;
            return;
        }

        // ロード側が timeScale を握っている区間では触らない。復帰は WorldSimulationPause.ExitTimeFreeze が行う。
        if (WorldSimulationPause.IsTimeFrozen)
        {
            savedTimeScale = 1f;
            savedFixedDeltaTime = 0.02f;
            return;
        }

        Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        Time.fixedDeltaTime = savedFixedDeltaTime > 0f ? savedFixedDeltaTime : 0.02f;
        savedTimeScale = 1f;
        savedFixedDeltaTime = 0.02f;
    }
}
