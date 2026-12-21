using UnityEngine;

/// <summary>
/// 流れ（コンボ）専用の時計。
///
/// <para>
/// <see cref="Time.unscaledTime"/> をそのまま使うと、持ち物やメニューを開いているあいだも
/// 猶予が減ってしまう。プレイヤーは何もしていないのに段が消えることになるので、
/// 「ゲームが止まっているあいだ」と「スキル・吸収のモーション中」は、この時計も止める。
/// </para>
/// </summary>
public static class ComboFlowClock
{
    static float now;
    static float lastUnscaled;

    /// <summary>止まっているあいだは進まない時刻（秒）。</summary>
    public static float Now => now;

    /// <summary>いま止まっているか。</summary>
    public static bool IsHeld { get; private set; }

    /// <summary>止まっている理由。動いていれば null。デバッグ表示用。</summary>
    public static string HoldReason { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        now = 0f;
        lastUnscaled = 0f;
        IsHeld = false;
        HoldReason = null;
    }

    /// <summary><see cref="ComboFlowRuntime"/> から毎フレーム呼ぶ。</summary>
    public static void Tick()
    {
        float t = Time.unscaledTime;
        float dt = Mathf.Clamp(t - lastUnscaled, 0f, 0.25f);
        lastUnscaled = t;

        HoldReason = ResolveHoldReason();
        IsHeld = HoldReason != null;
        if (!IsHeld)
            now += dt;
    }

    static string ResolveHoldReason()
    {
        // ゲームが止まっている
        if (GameplayMenuPause.IsPaused)
            return "メニュー";
        if (GameplayGuidePause.IsPaused)
            return "ガイド";
        if (SystemMenuOverlay.IsMenuOpen)
            return "システムメニュー";
        if (ItemBoxUI.IsInventoryOpen)
            return "持ち物";
        if (QuitConfirmDialog.IsOpen)
            return "終了確認";
        if (WorldSimulationPause.IsPaused)
            return "読み込み";
        if (PlayerInputModeState.IsCinematicBlockActive)
            return "演出";
        if (SceneFlowCoordinator.IsTransitionActive)
            return "シーン移動";

        // 自分の意思で撃っている・飲んでいるあいだ（段は残す）
        if (PlayerSkillLocomotionLock.IsActive)
            return "スキル";
        if (PlayerAbsorbState.IsWorldSlowdownActive)
            return "吸収";

        // 取りこぼし防止。ヒットストップは 0.01 までしか落とさないのでここには掛からない。
        if (Time.timeScale <= 0f)
            return "停止中";

        return null;
    }
}
