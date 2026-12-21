/// <summary>
/// 演出中・ロード中は UI パネル（ESC メニュー / バックパック / ギルド / ダイアログ）を開かせない。
///
/// <para>
/// 演出やロードの「進行中」フラグはあちこちに散っているので、開いてよいかの判断だけを
/// ここに集約する。判定を足したいときはこのファイルだけを触ること。
/// </para>
/// <para>
/// 例外は <see cref="UiPanelStack.Layer.GameOver"/> と <see cref="UiPanelStack.Layer.SkillSwap"/>。
/// ゲームオーバーは演出そのものなので必ず割り込めなければならないし、
/// 奪取スキルの入れ替えは選択しないと操作不能で詰む。
/// </para>
/// </summary>
public static class UiPanelBlockState
{
    /// <summary>
    /// <see cref="IsLoading"/> が切り替わったときに発火する。
    /// ロード中はメニューポーズを掛けてはいけない（timeScale=0 だと LoadSceneAsync が進まない）ので、
    /// <see cref="GameplayMenuPause"/> がこれを見てポーズを付け外しする。
    /// </summary>
    public static event System.Action LoadingChanged;

    /// <summary>ロード状態を変えた側から呼ぶ。多少空振りしても構わない（購読側で差分を見ている）。</summary>
    public static void NotifyLoadingChanged() => LoadingChanged?.Invoke();

    /// <summary>シーン遷移・ロードホールド・ロードオーバーレイ表示中・ロード側の時間停止中。</summary>
    public static bool IsLoading
    {
        get
        {
            if (SceneTravelCombatSuspend.IsActive || WorldSimulationPause.IsTimeFrozen)
                return true;

            SceneLoadOverlay overlay = SceneLoadOverlay.Instance;
            return overlay != null && overlay.IsVisible;
        }
    }

    /// <summary>カメラ演出・ガイド演出・シーケンス演出の再生中。</summary>
    public static bool IsPresentationPlaying =>
        PlayerInputModeState.IsCinematicBlockActive
        || GameplayGuidePresentation.IsLocked
        || GameplayGuideDirector.IsPlaying
        || GameOverSequenceController.IsPlaying
        || DemoEndingSequenceController.IsPlaying
        || DungeonWakeUpSequence.IsPlaying
        || DungeonPortalArrivalSequence.IsPlaying
        || ItemUsePresentationRunner.IsPlaying;

    /// <summary>いま何らかの演出・ロードで塞がっているか。HUD 側の抑制などにも使える。</summary>
    public static bool IsBlocked => IsLoading || IsPresentationPlaying;

    /// <summary>指定レイヤーを演出・ロードの理由で開かせないか。</summary>
    public static bool Blocks(UiPanelStack.Layer layer)
    {
        if (layer == UiPanelStack.Layer.GameOver || layer == UiPanelStack.Layer.SkillSwap)
            return false;

        return IsBlocked;
    }
}
