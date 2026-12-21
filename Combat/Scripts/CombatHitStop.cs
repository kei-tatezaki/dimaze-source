using System.Collections;
using UnityEngine;

/// <summary>
/// 敵撃破時などのヒットストップ（Time.timeScale 演出）。
/// </summary>
public static class CombatHitStop
{
    public static bool Enabled { get; set; } = true;

    public static float KillDurationUnscaled { get; set; } = 0.14f;
    public static float FinisherKillDurationUnscaled { get; set; } = 0.18f;
    public static float KillTimeScale { get; set; } = 0.05f;

    static CombatHitStopRunner runner;

    /// <summary>止め（またはそのあとのスロー）の最中か。重ねて別の止めを掛けると戻り先が壊れるので、他はこれを見て譲る。</summary>
    public static bool IsActive => runner != null && runner.IsRunning;

    /// <summary>プレイヤー側が敵を倒したときのヒットストップ。</summary>
    public static void TryOnEnemyKilled(Health victim, Transform damageSource, int comboStageIndex)
    {
        if (victim == null || victim.CompareTag("Player"))
            return;

        if (!IsEnemy(victim))
            return;

        if (!IsPlayerTeamDamageSource(damageSource))
            return;

        // ヒットストップ OFF でも撃破時スタミナ回復は行う。
        // 撃破スキル永久習得・撃破ソウル付与は廃止（各サービスは残置・Enabled=false）。
        PlayerLocomotionStamina.RestoreOnEnemyKill(victim);

        if (!Enabled)
            return;

        // 撃破の演出（ズームパンチ・インパクトフレーム・音を引く）
        HitImpactPresentation.Play(HitImpactPresentation.Weight.Kill, victim.transform,
            victim.transform.position + Vector3.up * 1.1f);

        // スピードアクション化（2026-10-25）: 撃破は「一瞬止める → スロー → 戻す」。
        float freeze = comboStageIndex >= 2 ? ActionSpeedTuning.KillFinisherFreezeSeconds : ActionSpeedTuning.KillFreezeSeconds;
        RequestFreezeThenSlow(
            freeze,
            Mathf.Min(KillTimeScale, ActionSpeedTuning.AttackHitStopTimeScale),
            ActionSpeedTuning.KillSlowSeconds,
            ActionSpeedTuning.KillSlowTimeScale,
            ActionSpeedTuning.SlowRecoverSeconds);
    }

    public static void Request(float durationUnscaled, float timeScale) =>
        Request(durationUnscaled, timeScale, 0f);

    /// <summary>
    /// 止めたあと、いきなり等速に戻さず短いスローを挟んで戻す。
    /// 止まったことは、戻る過程でもう一度伝わる。被弾の手応えで使っている。
    /// </summary>
    public static void Request(float durationUnscaled, float timeScale, float recoverSecondsUnscaled)
    {
        if (!Enabled || durationUnscaled <= 0f)
            return;

        EnsureRunner().Request(durationUnscaled, timeScale, recoverSecondsUnscaled);
    }

    /// <summary>
    /// 一瞬止めて（freeze）→ slowScale のスローを slowSeconds 保つ → recoverSeconds で元の速さへ（2026-10-25）。
    /// フィニッシュ・撃破用。普通の当たりで使うとテンポが落ちる。
    /// </summary>
    public static void RequestFreezeThenSlow(float freezeSeconds, float freezeScale,
        float slowSeconds, float slowScale, float recoverSeconds)
    {
        if (!Enabled || freezeSeconds + slowSeconds <= 0f)
            return;

        EnsureRunner().Request(freezeSeconds, freezeScale, recoverSeconds, slowSeconds, slowScale);
    }

    public static void Cancel()
    {
        if (runner != null)
            runner.Cancel();
    }

    static bool IsEnemy(Health health)
    {
        if (health == null || health.CompareTag("Player"))
            return false;

        if (health.CompareTag("Enemy"))
            return true;

        if (health is EnemyCombatVitality)
            return true;

        return health.GetComponent<EnemyDeathHandler>() != null;
    }

    static bool IsPlayerTeamDamageSource(Transform source)
    {
        if (source == null)
            return false;

        Transform root = source.root;
        if (root.CompareTag("Player"))
            return true;

        if (root.CompareTag(CompanionCombatBody.CompanionTag))
            return true;

        return source.GetComponentInParent<SimplePlayerController>(true) != null;
    }

    static CombatHitStopRunner EnsureRunner()
    {
        if (runner != null)
            return runner;

        var host = new GameObject(nameof(CombatHitStopRunner));
        Object.DontDestroyOnLoad(host);
        runner = host.AddComponent<CombatHitStopRunner>();
        return runner;
    }

    sealed class CombatHitStopRunner : MonoBehaviour
    {
        Coroutine activeRoutine;
        public bool IsRunning => activeRoutine != null;
        // 残りの停止時間（HitStopClock で減らす。録画のコマ撮り中も止まって見えるように 2026-10-25）
        float remainingSeconds;
        float savedTimeScale = 1f;
        float savedFixedDeltaTime = 0.02f;
        float stopTimeScale = 0.05f;
        float recoverSeconds;
        float slowHoldSeconds;
        float slowHoldScale = 1f;

        public void Request(float durationUnscaled, float timeScale, float recoverSecondsUnscaled) =>
            Request(durationUnscaled, timeScale, recoverSecondsUnscaled, 0f, 1f);

        public void Request(float durationUnscaled, float timeScale, float recoverSecondsUnscaled,
            float slowSeconds, float slowScale)
        {
            if (activeRoutine != null && durationUnscaled <= remainingSeconds)
                return;

            if (activeRoutine == null)
            {
                // 別システム（吸収スロー等）が既に timeScale を下げている場合、
                // その値をベースラインとして保存すると復帰時にスローが残ってしまう。
                // 通常速度のときだけ基準として保存し、それ以外は通常速度(1)を基準にする。
                float current = Time.timeScale;
                bool atNormalSpeed = current >= 0.9f;
                savedTimeScale = atNormalSpeed ? current : 1f;
                savedFixedDeltaTime = (atNormalSpeed && Time.fixedDeltaTime > 0f) ? Time.fixedDeltaTime : 0.02f;
            }
            else
            {
                StopCoroutine(activeRoutine);
            }

            remainingSeconds = durationUnscaled;
            stopTimeScale = Mathf.Clamp(timeScale, 0.01f, 1f);
            recoverSeconds = Mathf.Max(0f, recoverSecondsUnscaled);
            slowHoldSeconds = Mathf.Max(0f, slowSeconds);
            slowHoldScale = Mathf.Clamp(slowScale, 0.01f, 1f);
            ApplyTimeScale(stopTimeScale);
            activeRoutine = StartCoroutine(CoRestoreWhenDone());
        }

        public void Cancel()
        {
            if (activeRoutine == null)
                return;

            StopCoroutine(activeRoutine);
            activeRoutine = null;
            RestoreSavedTime();
        }

        IEnumerator CoRestoreWhenDone()
        {
            while (remainingSeconds > 0f)
            {
                yield return null;
                remainingSeconds -= HitStopClock.Delta;
            }

            // 止めのあとのスロー（フィニッシュ・撃破）。止めた事実を、動いて見せる時間で伝える。
            if (slowHoldSeconds > 0f)
            {
                ApplyTimeScale(slowHoldScale);
                stopTimeScale = slowHoldScale;   // 戻りはスローの値から
                float held = 0f;
                while (held < slowHoldSeconds)
                {
                    yield return null;
                    held += HitStopClock.Delta;
                }
            }

            // 戻りのスロー。止めた値から等速へ、遅いところを長めに舐めて戻す。
            // ここが無いと、止まっていた事実が一瞬で上書きされて気づかれない。
            if (recoverSeconds > 0f)
            {
                float target = savedTimeScale >= 0.9f ? savedTimeScale : 1f;
                float elapsed = 0f;
                while (elapsed < recoverSeconds)
                {
                    elapsed += HitStopClock.Delta;
                    float k = Mathf.Clamp01(elapsed / recoverSeconds);
                    ApplyTimeScale(Mathf.Lerp(stopTimeScale, target, k * k));
                    yield return null;
                }
            }

            activeRoutine = null;
            RestoreSavedTime();
        }

        void ApplyTimeScale(float timeScale)
        {
            Time.timeScale = timeScale;
            Time.fixedDeltaTime = savedFixedDeltaTime * timeScale / savedTimeScale;
        }

        void RestoreSavedTime()
        {
            // スロー値を基準に戻すと固定されるため、通常速度未満なら 1 に戻す。
            Time.timeScale = savedTimeScale >= 0.9f ? savedTimeScale : 1f;
            Time.fixedDeltaTime = savedFixedDeltaTime > 0f ? savedFixedDeltaTime : 0.02f;
        }
    }
}
