using UnityEngine;

/// <summary>
/// ロードオーバーレイ中の入力・被ダメ遮断。Time.timeScale はロード完了後の演出区間だけ止める。
/// （オーバーレイ表示中に timeScale=0 にすると LoadSceneAsync / 生成コルーチンが進まない）
/// </summary>
public static class WorldSimulationPause
{
    static int _loadHoldDepth;
    static int _timeFreezeDepth;
    static float _savedTimeScale = 1f;
    static float _savedFixedDeltaTime = 0.02f;

    public static bool IsLoadHoldActive => _loadHoldDepth > 0;

    /// <summary>
    /// ロード側が Time.timeScale を握っている区間。
    /// この間に他所（メニューポーズ等）が timeScale を書き換えると復帰値が壊れる。
    /// </summary>
    public static bool IsTimeFrozen => _timeFreezeDepth > 0;

    /// <summary>互換: ロードホールド中（被ダメ遮断など）。</summary>
    public static bool IsPaused => IsLoadHoldActive;

    public static void EnterLoadHold()
    {
        if (_loadHoldDepth == 0)
            PlayerInputModeState.SetEntryLoadingBlock(true);

        _loadHoldDepth++;

        if (_loadHoldDepth == 1)
            UiPanelBlockState.NotifyLoadingChanged();
    }

    public static void ExitLoadHold()
    {
        if (_loadHoldDepth <= 0)
            return;

        _loadHoldDepth--;
        if (_loadHoldDepth > 0)
            return;

        PlayerInputModeState.SetEntryLoadingBlock(false);
        UiPanelBlockState.NotifyLoadingChanged();
    }

    /// <summary>
    /// タイトルへ戻ったときの保険。ロードやフリーズの途中でシーンが畳まれると
    /// Exit 側が呼ばれず depth が残り、次のプレイまで入力ロックと timeScale = 0 を
    /// 持ち越してしまう（static はビルドではプロセス寿命で生き続ける）。ここで全部ゼロに戻す。
    /// </summary>
    public static void ForceResetForTitle()
    {
        bool hadTimeFreeze = _timeFreezeDepth > 0;

        _loadHoldDepth = 0;
        _timeFreezeDepth = 0;

        if (hadTimeFreeze)
        {
            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            Time.fixedDeltaTime = _savedFixedDeltaTime > 0f ? _savedFixedDeltaTime : 0.02f;
        }

        _savedTimeScale = 1f;
        _savedFixedDeltaTime = 0.02f;

        PlayerInputModeState.SetEntryLoadingBlock(false);
        UiPanelBlockState.NotifyLoadingChanged();
    }

    /// <summary>生成完了後〜明転前など、短い演出中だけ世界時間を止める。</summary>
    public static void EnterTimeFreeze()
    {
        if (_timeFreezeDepth == 0)
        {
            CombatHitStop.Cancel();
            PlayerAbsorbState.CancelSlowdownHoldAndRestore();

            _savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            _savedFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            Time.timeScale = 0f;
        }

        _timeFreezeDepth++;

        if (_timeFreezeDepth == 1)
            UiPanelBlockState.NotifyLoadingChanged();
    }

    public static void ExitTimeFreeze()
    {
        if (_timeFreezeDepth <= 0)
            return;

        _timeFreezeDepth--;
        if (_timeFreezeDepth > 0)
            return;

        Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
        Time.fixedDeltaTime = _savedFixedDeltaTime > 0f ? _savedFixedDeltaTime : 0.02f;

        // 解除を知らせてから返す。メニューが開いたままなら、ここで改めてポーズが掛かり直す。
        UiPanelBlockState.NotifyLoadingChanged();
    }
}
