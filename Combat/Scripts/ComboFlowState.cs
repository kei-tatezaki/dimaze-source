using System;
using UnityEngine;

/// <summary>
/// 流れ（コンボ）のいまの状態。点数・段・合計ダメージ・会心率を持つ。
/// 表示（HUD）も攻撃側もここだけを見る。
/// </summary>
public static class ComboFlowState
{
    /// <summary>点・合計・段のどれかが動いた。</summary>
    public static event Action Changed;

    /// <summary>段が上がった（新しい段 1〜3）。</summary>
    public static event Action<int> StageRaised;

    /// <summary>被弾で途切れた。</summary>
    public static event Action Broke;

    /// <summary>猶予が切れて自然に終わった。</summary>
    public static event Action Expired;

    /// <summary>一発当たった。段の％(80/100/140)と、3段目かどうか。％が0なら表示しない（スキルなど）。</summary>
    public static event Action<float, bool> HitLanded;

    static ComboFlowSettings settings;

    public static ComboFlowSettings Settings
    {
        get
        {
            if (settings == null)
            {
                settings = Resources.Load<ComboFlowSettings>("ComboFlowSettings");
                if (settings == null)
                    settings = ScriptableObject.CreateInstance<ComboFlowSettings>();
            }
            return settings;
        }
    }

    public static int Points { get; private set; }
    public static int Stage { get; private set; }
    public static float TotalDamage { get; private set; }

    /// <summary>猶予の期限（<see cref="ComboFlowClock"/> の時刻）。</summary>
    public static float Deadline { get; private set; } = float.MaxValue;

    public static bool IsActive => Points > 0 || TotalDamage > 0f;
    public static bool HasExpired => ComboFlowClock.Now > Deadline;
    public static float RemainingSeconds => Mathf.Max(0f, Deadline - ComboFlowClock.Now);
    public static float RemainingRatio =>
        Settings.GraceSeconds > 0f ? Mathf.Clamp01(RemainingSeconds / Settings.GraceSeconds) : 0f;

    /// <summary>
    /// 2026-10-12 から流れでは火力は増えない（常に 1）。呼んでいる側を壊さないために残している。
    /// 流れで増えるのは <see cref="CritChance"/> だけ。火力を増やすのは装備の役目。
    /// </summary>
    public static float DamageMultiplier => 1f;

    /// <summary>いまの会心率（0〜1）。剣の近接ヒットが当てる前に引く。</summary>
    public static float CritChance => Settings.ResolveCritChance(Points);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        settings = null;
        Points = 0;
        Stage = 0;
        TotalDamage = 0f;
        Deadline = float.MaxValue;
        Changed = null;
        StageRaised = null;
        Broke = null;
        Expired = null;
        HitLanded = null;
    }

    /// <summary>振っただけ（空振りを含む）。点は増えないが、猶予は入れ直す。</summary>
    public static void TouchFromSwing()
    {
        if (!IsActive)
            return;
        RefreshDeadline();
    }

    /// <summary>プレイヤーが与えたダメージ。点を足し、合計に積む。</summary>
    public static void AddHit(float damage, float stagePercent = 0f, bool isFinisher = false)
    {
        AddPoints(Settings.PointsPerHit, damage);
        HitLanded?.Invoke(stagePercent, isFinisher);
    }

    /// <summary>吸収に成功した。</summary>
    public static void AddAbsorb()
    {
        AddPoints(Settings.PointsPerAbsorb, 0f);
    }

    static void AddPoints(int points, float damage)
    {
        Points += Mathf.Max(0, points);
        TotalDamage += Mathf.Max(0f, damage);
        RefreshDeadline();

        int newStage = Settings.ResolveStage(Points);
        if (newStage > Stage)
        {
            Stage = newStage;
            StageRaised?.Invoke(newStage);
        }
        else
        {
            Stage = newStage;
        }

        Changed?.Invoke();
    }

    static void RefreshDeadline()
    {
        Deadline = ComboFlowClock.Now + Settings.GraceSeconds;
    }

    /// <summary>被弾。0 に戻す。</summary>
    public static void Break()
    {
        if (!IsActive)
        {
            Clear();
            return;
        }

        Clear();
        Broke?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>猶予切れ。<see cref="ComboFlowRuntime"/> が毎フレーム見て呼ぶ。</summary>
    public static void EndByTimeout()
    {
        if (!IsActive)
        {
            Clear();
            return;
        }

        Clear();
        Expired?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>層の移動や死亡など、演出なしで消したいとき。</summary>
    public static void ClearSilently()
    {
        Clear();
        Changed?.Invoke();
    }

    static void Clear()
    {
        Points = 0;
        Stage = 0;
        TotalDamage = 0f;
        Deadline = float.MaxValue;
    }
}
