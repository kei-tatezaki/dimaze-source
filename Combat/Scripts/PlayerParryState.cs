using System;

/// <summary>
/// パリィの押下窓・ガード構え・あと隙（実時間ベース）。
/// </summary>
public static class PlayerParryState
{
    public static event Action OnParrySuccess;

    public static float ParryEdgeWindowSeconds { get; set; } = 0.14f;
    public static float ParryRecoverySeconds { get; set; } = 0.65f;

    static float pressWindowEndUnscaled;
    static float parryResolveLockoutUntilUnscaled;
    static float inputLockoutUntilUnscaled;
    static bool guardHeld;

    public static bool IsParryGuardHeld => guardHeld;

    /// <summary>パリィ開始直後〜あと隙中。この間は新規入力を受け付けない。</summary>
    public static bool IsParryInputLocked()
    {
        return UnityEngine.Time.unscaledTime < inputLockoutUntilUnscaled;
    }

    public static bool IsParryWindowActive()
    {
        float now = UnityEngine.Time.unscaledTime;
        return now < pressWindowEndUnscaled;
    }

    public static void SetGuardHeld(bool held) => guardHeld = held;

    public static void ArmPressParryWindow()
    {
        float now = UnityEngine.Time.unscaledTime;
        float duration = UnityEngine.Mathf.Max(0.03f, ParryEdgeWindowSeconds);
        pressWindowEndUnscaled = now + duration;

        float recovery = UnityEngine.Mathf.Max(duration, ParryRecoverySeconds);
        inputLockoutUntilUnscaled = now + recovery;
    }

    public static void NotifyParrySuccess()
    {
        CombatHitStop.Request(0.07f, 0.12f);
        OnParrySuccess?.Invoke();
    }

    public static bool TryBeginParryResolve()
    {
        float now = UnityEngine.Time.unscaledTime;
        if (now < parryResolveLockoutUntilUnscaled)
            return false;

        parryResolveLockoutUntilUnscaled = now + 0.2f;
        return true;
    }

    public static void ClearForDisable()
    {
        pressWindowEndUnscaled = 0f;
        parryResolveLockoutUntilUnscaled = 0f;
        inputLockoutUntilUnscaled = 0f;
        guardHeld = false;
    }
}
