/// <summary>ゲームオーバーの原因分類。</summary>
public enum DeathCause
{
    /// <summary>敵に倒された。</summary>
    Enemy = 0,
    /// <summary>罠にかかった。</summary>
    Trap = 1,
    /// <summary>落下した。</summary>
    Fall = 2,
    /// <summary>毒・汚染など継続ダメージ。</summary>
    Environment = 3,
    /// <summary>解決できなかった。</summary>
    Unknown = 4,
}

/// <summary>
/// 死亡時点のラン情報のスナップショット。
///
/// <para>
/// <b>重要</b>: <c>GameSessionState.WipeActiveSlot()</c> はスロットのラン情報を破棄するため、
/// このスナップショットは必ず Wipe より前に確定させること。リザルト UI はこの型だけを参照する。
/// </para>
/// </summary>
public sealed class RunResultSnapshot
{
    public DeathCause Cause { get; }

    /// <summary>とどめを刺した相手の表示名。<see cref="DeathCause.Enemy"/> 以外は null。</summary>
    public string KillerDisplayName { get; }

    /// <summary>
    /// 死亡時の階層（表示用の 1 始まり。HUD の「第 N 層」と同じ数え方）。
    /// ダンジョン外で死亡した場合は 0。
    /// </summary>
    /// <remarks>
    /// <c>DungeonRunController.CurrentDepth</c> と <c>RunSaveData.dungeonDepth</c> は 0 始まりなので、
    /// ここへ入れる時点で +1 済みであること。
    /// </remarks>
    public int ReachedFloor { get; }

    /// <summary>そのランで到達した最高階層（1 始まり）。</summary>
    public int DeepestFloor { get; }

    /// <summary>スロットの経過時間（秒）。</summary>
    public float ElapsedSeconds { get; }

    /// <summary>死亡したシーン名。将来の文言分岐用。</summary>
    public string SceneName { get; }

    /// <summary>
    /// 死亡時のアクティブスロット番号。
    /// Wipe 後は <c>GameSessionState.ActiveSlotIndex</c> が無効化されるため、ここに控えておく。
    /// 未確立なら負値。
    /// </summary>
    public int SlotIndex { get; }

    /// <summary>スロット通算の最深層（1 始まり）。Wipe 前に控える。0 は不明。</summary>
    public int LifetimeDeepestFloor { get; }

    /// <summary><see cref="DeathCause.Environment"/> の細目。"poison" / "burn"。無ければ null。</summary>
    public string EnvironmentKey { get; }

    public RunResultSnapshot(
        DeathCause cause,
        string killerDisplayName,
        int reachedFloor,
        int deepestFloor,
        float elapsedSeconds,
        string sceneName,
        int slotIndex,
        int lifetimeDeepestFloor = 0,
        string environmentKey = null)
    {
        EnvironmentKey = environmentKey;
        LifetimeDeepestFloor = lifetimeDeepestFloor;
        Cause = cause;
        KillerDisplayName = killerDisplayName;
        ReachedFloor = reachedFloor;
        DeepestFloor = deepestFloor;
        ElapsedSeconds = elapsedSeconds;
        SceneName = sceneName;
        SlotIndex = slotIndex;
    }

    /// <summary>ダンジョン内で死亡したか（階層行を出すかどうかの判定）。</summary>
    public bool HasDepthInfo => ReachedFloor > 0;

    /// <summary>同スロットで新しいランを始められるか。</summary>
    public bool CanStartNewRun => SlotIndex >= 0;
}
