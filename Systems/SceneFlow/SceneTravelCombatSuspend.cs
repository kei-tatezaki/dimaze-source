/// <summary>
/// シーン遷移・ロードオーバーレイ中は敵 AI / 近接判定を止める（被ダメ遮断だけでは音・モーションが残る）。
/// </summary>
public static class SceneTravelCombatSuspend
{
    public static bool IsActive =>
        WorldSimulationPause.IsLoadHoldActive
        || SceneFlowCoordinator.IsTransitionActive;
}
