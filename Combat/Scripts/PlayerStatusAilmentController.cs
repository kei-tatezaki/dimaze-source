using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーの燃焼・毒など、時間経過ダメージの状態異常を管理する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerStatusAilmentController : MonoBehaviour
{
    sealed class ActiveAilment
    {
        public PlayerStatusAilmentKind Kind;
        public int Level;
        public float TickDamage;
        public float TickIntervalSeconds;
        public float ExpiresAt;

        /// <summary>今かかっている分の全体の長さ。HUD が残り割合を出すのに使う。</summary>
        public float TotalSeconds;
        public float NextTickAt;
        public bool BypassDefense;
        public bool SuppressFloatingNumbers;
    }

    [SerializeField] Health health;
    [SerializeField] PlayerStatusAilmentCatalog catalog;
    [SerializeField] bool clearOnRevive = true;

    readonly Dictionary<PlayerStatusAilmentKind, ActiveAilment> activeByKind = new();
    readonly List<PlayerStatusAilmentKind> scratchKinds = new();

    public event Action<PlayerStatusAilmentKind, int> AilmentApplied;
    public event Action<PlayerStatusAilmentKind> AilmentRemoved;
    public event Action<PlayerStatusAilmentKind, int, float> AilmentTickDamage;

    public IReadOnlyCollection<PlayerStatusAilmentKind> ActiveKinds => activeByKind.Keys;

    /// <summary>
    /// 継続ダメージを当てている最中か（死因表示用 static）。TakeDamage 内で同期的に OnDeath が走るため、
    /// 当てる前に立てて finally で下ろす。
    /// </summary>
    public static bool IsApplyingDot { get; private set; }
    public static PlayerStatusAilmentKind ApplyingKind { get; private set; }

    /// <summary>ラン開始・復活・次の命で記録を消す。</summary>
    public static void ClearLethalRecord() => IsApplyingDot = false;

    void Awake()
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
    }

    void OnEnable()
    {
        if (clearOnRevive && health != null)
            health.OnRevive.AddListener(ClearAll);
        if (health != null)
            health.OnRevive.AddListener(ClearLethalRecord);
    }

    void OnDisable()
    {
        if (health != null)
            health.OnRevive.RemoveListener(ClearAll);
        if (health != null)
            health.OnRevive.RemoveListener(ClearLethalRecord);
    }

    void Update()
    {
        if (activeByKind.Count == 0)
            return;

        if (health == null || health.IsDead)
        {
            ClearAll();
            return;
        }

        float now = Time.time;
        scratchKinds.Clear();
        foreach (KeyValuePair<PlayerStatusAilmentKind, ActiveAilment> pair in activeByKind)
            scratchKinds.Add(pair.Key);

        for (int i = 0; i < scratchKinds.Count; i++)
        {
            PlayerStatusAilmentKind kind = scratchKinds[i];
            if (!activeByKind.TryGetValue(kind, out ActiveAilment ailment))
                continue;

            if (now >= ailment.ExpiresAt)
            {
                RemoveInternal(kind);
                continue;
            }

            float interval = Mathf.Max(0.05f, ailment.TickIntervalSeconds);
            while (now >= ailment.NextTickAt && now < ailment.ExpiresAt)
            {
                ApplyTick(ailment);
                ailment.NextTickAt += interval;
            }
        }
    }

    public bool Apply(PlayerStatusAilmentDefinition definition, int level = 1)
    {
        if (definition == null || !definition.TryResolveLevel(level, out PlayerStatusAilmentLevelSpec spec))
            return false;

        return ApplyResolved(
            definition.Kind,
            level,
            ResolveTickDamage(spec.maxHpPercentPerTick),
            spec.tickIntervalSeconds,
            spec.durationSeconds,
            definition.BypassDefense,
            definition.SuppressFloatingNumbers);
    }

    public bool Apply(PlayerStatusAilmentKind kind, int level = 1)
    {
        if (catalog != null)
        {
            PlayerStatusAilmentDefinition definition = catalog.Resolve(kind);
            if (definition != null)
                return Apply(definition, level);
        }

        if (!TryGetBuiltin(kind, level, out BuiltinAilment builtin))
            return false;

        return ApplyResolved(
            kind,
            level,
            ResolveTickDamage(builtin.MaxHpPercentPerTick),
            builtin.TickIntervalSeconds,
            builtin.DurationSeconds,
            builtin.BypassDefense,
            builtin.SuppressFloatingNumbers);
    }

    public bool Remove(PlayerStatusAilmentKind kind)
    {
        if (!activeByKind.ContainsKey(kind))
            return false;

        RemoveInternal(kind);
        return true;
    }

    public void ClearAll()
    {
        if (activeByKind.Count == 0)
            return;

        scratchKinds.Clear();
        foreach (PlayerStatusAilmentKind kind in activeByKind.Keys)
            scratchKinds.Add(kind);

        for (int i = 0; i < scratchKinds.Count; i++)
            RemoveInternal(scratchKinds[i]);
    }

    public bool IsActive(PlayerStatusAilmentKind kind) => activeByKind.ContainsKey(kind);

    public int GetLevel(PlayerStatusAilmentKind kind)
    {
        return activeByKind.TryGetValue(kind, out ActiveAilment ailment) ? ailment.Level : 0;
    }

    public float GetRemainingSeconds(PlayerStatusAilmentKind kind)
    {
        if (!activeByKind.TryGetValue(kind, out ActiveAilment ailment))
            return 0f;

        return Mathf.Max(0f, ailment.ExpiresAt - Time.time);
    }

    /// <summary>今かかっている分の全体の長さ。かかっていなければ 0。HUD の残りリング用。</summary>
    public float GetTotalSeconds(PlayerStatusAilmentKind kind)
    {
        return activeByKind.TryGetValue(kind, out ActiveAilment ailment) ? ailment.TotalSeconds : 0f;
    }

    public bool TryGetState(PlayerStatusAilmentKind kind, out PlayerStatusAilmentState state)
    {
        if (!activeByKind.TryGetValue(kind, out ActiveAilment ailment))
        {
            state = default;
            return false;
        }

        state = new PlayerStatusAilmentState(kind, ailment.Level, GetRemainingSeconds(kind));
        return true;
    }

    float ResolveTickDamage(float maxHpPercentPerTick)
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
        if (health == null || maxHpPercentPerTick <= 0f)
            return 0f;

        return health.maxHealth * (maxHpPercentPerTick / 100f);
    }

    bool ApplyResolved(
        PlayerStatusAilmentKind kind,
        int level,
        float tickDamage,
        float tickIntervalSeconds,
        float durationSeconds,
        bool bypassDefense,
        bool suppressFloatingNumbers)
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
        if (health == null || health.IsDead || tickDamage <= 0f || durationSeconds <= 0f)
            return false;

        float now = Time.time;
        float interval = Mathf.Max(0.05f, tickIntervalSeconds);
        bool wasActive = activeByKind.TryGetValue(kind, out ActiveAilment ailment);
        int previousLevel = wasActive ? ailment.Level : 0;

        if (!wasActive)
        {
            ailment = new ActiveAilment { Kind = kind };
            activeByKind[kind] = ailment;
        }

        ailment.Level = Mathf.Max(wasActive ? ailment.Level : 0, level);
        ailment.TickDamage = tickDamage;
        ailment.TickIntervalSeconds = interval;
        ailment.BypassDefense = bypassDefense;
        ailment.SuppressFloatingNumbers = suppressFloatingNumbers;
        float duration = Mathf.Max(0.1f, durationSeconds);
        ailment.ExpiresAt = now + duration;

        // 掛け直しで伸びた分も含めた「今の満タン」。
        // かけ直された瞬間にリングが満タンへ戻るのが正しい ―― 減り方が途中で速くなると嘘になる。
        ailment.TotalSeconds = Mathf.Max(duration, ailment.ExpiresAt - now);

        if (!wasActive)
            ailment.NextTickAt = now + interval;
        else if (now >= ailment.NextTickAt)
            ailment.NextTickAt = now + interval;

        if (!wasActive || ailment.Level > previousLevel)
            AilmentApplied?.Invoke(kind, ailment.Level);

        return true;
    }

    void ApplyTick(ActiveAilment ailment)
    {
        if (health == null || health.IsDead || ailment.TickDamage <= 0f)
            return;

        float tickDamage = ResolveTickDamageFromActive(ailment);
        if (tickDamage <= 0f)
            return;

        // どちらの分岐でも IsDamageOverTime を立てる。数字を出す設定にしていても、
        // 「殴られた」用の赤フラッシュや画面揺れまで巻き込むのは間違い。
        // 数字を出すかどうかと、被弾演出かどうかは別の判断。
        DamageHitContext context =
            DamageHitContext.DamageOverTime(transform.position, ailment.SuppressFloatingNumbers);

        // 当てる前に印を立てる（TakeDamage 内の OnDeath → 死因記録が同期で走るため）
        ApplyingKind = ailment.Kind;
        IsApplyingDot = true;
        try
        {
            if (ailment.BypassDefense)
                health.TakeDamageIgnoringDefense(tickDamage, in context);
            else
                health.TakeDamage(tickDamage, in context);
        }
        finally
        {
            IsApplyingDot = false;
        }

        AilmentTickDamage?.Invoke(ailment.Kind, ailment.Level, tickDamage);
    }

    float ResolveTickDamageFromActive(ActiveAilment ailment)
    {
        if (catalog != null)
        {
            PlayerStatusAilmentDefinition definition = catalog.Resolve(ailment.Kind);
            if (definition != null
                && definition.TryResolveLevel(ailment.Level, out PlayerStatusAilmentLevelSpec spec))
            {
                return ResolveTickDamage(spec.maxHpPercentPerTick);
            }
        }

        if (TryGetBuiltin(ailment.Kind, ailment.Level, out BuiltinAilment builtin))
            return ResolveTickDamage(builtin.MaxHpPercentPerTick);

        return ailment.TickDamage;
    }

    void RemoveInternal(PlayerStatusAilmentKind kind)
    {
        if (!activeByKind.Remove(kind))
            return;

        AilmentRemoved?.Invoke(kind);
    }

    static bool TryGetBuiltin(PlayerStatusAilmentKind kind, int level, out BuiltinAilment ailment)
    {
        ailment = default;
        switch (kind)
        {
            case PlayerStatusAilmentKind.Burn:
                ailment = level >= 3
                    ? new BuiltinAilment { MaxHpPercentPerTick = 3f, TickIntervalSeconds = 0.8f, DurationSeconds = 10f, BypassDefense = true, SuppressFloatingNumbers = true }
                    : level >= 2
                        ? new BuiltinAilment { MaxHpPercentPerTick = 2f, TickIntervalSeconds = 1f, DurationSeconds = 7f, BypassDefense = true, SuppressFloatingNumbers = true }
                        : new BuiltinAilment { MaxHpPercentPerTick = 1f, TickIntervalSeconds = 1f, DurationSeconds = 5f, BypassDefense = true, SuppressFloatingNumbers = true };
                return true;
            case PlayerStatusAilmentKind.Poison:
                ailment = level >= 2
                    ? new BuiltinAilment { MaxHpPercentPerTick = 2.5f, TickIntervalSeconds = 0.8f, DurationSeconds = 10f, BypassDefense = true, SuppressFloatingNumbers = true }
                    : new BuiltinAilment { MaxHpPercentPerTick = 1.5f, TickIntervalSeconds = 0.8f, DurationSeconds = 8f, BypassDefense = true, SuppressFloatingNumbers = true };
                return true;
            default:
                return false;
        }
    }

    struct BuiltinAilment
    {
        public float MaxHpPercentPerTick;
        public float TickIntervalSeconds;
        public float DurationSeconds;
        public bool BypassDefense;
        public bool SuppressFloatingNumbers;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
    }
#endif
}
