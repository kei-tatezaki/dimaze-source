using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 武器種別ごとの攻撃スタミナ倍率。<see cref="PlayerLocomotionStamina"/> の
/// attackStaminaCost / dashAttackStaminaCost に掛けて実効コストを出す。
/// </summary>
[Serializable]
public class WeaponAttackStaminaCostEntry
{
    public WeaponKind weaponKind = WeaponKind.None;

    [Tooltip("通常攻撃コスト倍率。1 = attackStaminaCost そのまま。")]
    [Min(0f)] public float attackCostMultiplier = 1f;

    [Tooltip("ダッシュ攻撃コスト倍率。1 = dashAttackStaminaCost そのまま。")]
    [Min(0f)] public float dashAttackCostMultiplier = 1f;
}

/// <summary>
/// Shift ブースト・攻撃・回避のスタミナ消費と回復。UI は <see cref="Normalized"/> を参照する。
/// Guild Upgrade 購入ボーナスは <see cref="ApplyMetaUpgrades"/> で反映する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerLocomotionStamina : MonoBehaviour
{
    const float IdleRegenMultiplier = 2.5f;

    [FormerlySerializedAs("maxStamina")]
    [SerializeField, Min(1f)] float baseMaxStamina = 100f;
    [SerializeField, Min(0f)] float boostDrainPerSecond = 20f;
    [FormerlySerializedAs("regenPerSecond")]
    [SerializeField, Min(0f)] float baseRegenPerSecond = 40f;
    [Tooltip("移動・スプリント・攻撃などの入力が無いときの回復速度。")]
    [FormerlySerializedAs("idleRegenPerSecond")]
    [SerializeField, Min(0f)] float baseIdleRegenPerSecond = 55f;
    [SerializeField, Min(0f)] float regenDelayAfterBoostSeconds = 0.4f;
    [Tooltip("この値未満では走行・ブースト開始不可。回復してこの値以上で再開。")]
    [SerializeField, Min(0f)] float minStaminaToStartBoost = 10f;
    [SerializeField, Min(0f)] float attackStaminaCost = 2f;
    [Tooltip("ダッシュ攻撃（スプリント中の攻撃）の消費。通常攻撃より重くして連発を抑える。")]
    [SerializeField, Min(0f)] float dashAttackStaminaCost = 9f;
    [SerializeField, Min(0f)] float dodgeStaminaCost = 10f;
    [Tooltip("落下攻撃開始時の消費。回避より重くして連打を抑える。")]
    [SerializeField, Min(0f)] float plungeStaminaCost = 28f;

    [Tooltip("ドレインホール・ディムデコイの吸収に成功したときの回復量。\n\n"
        + "<b>既定は 0（回復しない）。プレハブ側も 0 に揃えること。</b>\n"
        + "吸うたびに回復させると、連射してくる敵の前では構えが実質無限に続き、"
        + "『押しっぱなしにしているだけ』が最適解になる。\n"
        + "回復を切ると維持は最大スタミナで決まる固定予算になり、"
        + "吸えた本数そのものが報酬（奪ったスキル）として返る形に整理される。\n\n"
        + "以前はここが<b>全回復</b>で、1回吸うだけで維持コストが帳消しになっていた。\n"
        + "その後プレハブだけ 25 のまま残っており、維持 28/秒 に対して 1 本吸うごとに"
        + "約 0.9 秒ぶんが戻る＝実質無限維持になっていた（2026-09 に 0 へ修正）。")]
    [FormerlySerializedAs("justDodgeStaminaReward")]
    [SerializeField, Min(0f)] float absorbStaminaReward;

    [Header("武器種別の攻撃コスト")]
    [Tooltip("装備武器の種類ごとに攻撃スタミナ消費を変える。杖（魔法）は重く、剣は軽く。\n"
             + "未登録の武器種は組み込みの既定倍率にフォールバックする。")]
    [SerializeField]
    WeaponAttackStaminaCostEntry[] weaponAttackStaminaCosts =
    {
        new WeaponAttackStaminaCostEntry
        {
            weaponKind = WeaponKind.None,
            attackCostMultiplier = 0.8f,
            dashAttackCostMultiplier = 0.8f,
        },
        new WeaponAttackStaminaCostEntry
        {
            weaponKind = WeaponKind.Sword,
            attackCostMultiplier = 1f,
            dashAttackCostMultiplier = 1f,
        },
        new WeaponAttackStaminaCostEntry
        {
            weaponKind = WeaponKind.Axe,
            attackCostMultiplier = 2.4f,
            dashAttackCostMultiplier = 1.8f,
        },
        new WeaponAttackStaminaCostEntry
        {
            weaponKind = WeaponKind.Bow,
            attackCostMultiplier = 1.8f,
            dashAttackCostMultiplier = 1.5f,
        },
        // 杖は「1発が重く、連発できない」。剣が撃破報酬(+5)で自給自足できるのに対し、
        // 杖は 1 体あたり収支 -1 になる重さ。damagePercent 200 とセットで調整すること。
        new WeaponAttackStaminaCostEntry
        {
            weaponKind = WeaponKind.Staff,
            attackCostMultiplier = 3f,
            dashAttackCostMultiplier = 2.5f,
        },
    };

    float _metaMaxStaminaBonus;
    float _metaRegenBonus;
    float _statMaxStaminaBonus;
    float _statRegenBonus;
    float _current;
    float _regenBlockedUntilUnscaled;

    /// <summary>ステータス割り振り・ギルド強化を全部足した回復ボーナス。</summary>
    float TotalRegenBonus => _metaRegenBonus + _statRegenBonus;

    public float BaseMaxStamina => baseMaxStamina;
    public float BaseRegenPerSecond => baseRegenPerSecond;
    public float BaseIdleRegenPerSecond => baseIdleRegenPerSecond;
    public float MaxStamina =>
        Mathf.Max(1f, baseMaxStamina + _metaMaxStaminaBonus + _statMaxStaminaBonus);
    public float Current => _current;

    /// <summary>
    /// テスト用: スタミナを減らさない（デバッグキーで切り替える。<see cref="PlayerStaminaDebugToggle"/>）。
    ///
    /// 消費の入口（単発・払えるだけ・押しっぱなし・ダッシュ）をそれぞれ止めて、現在値を満タンに保つ。
    /// 入口を一つずつ止めるのは、現在値だけを毎フレーム満タンに戻す方式だと、
    /// 同じフレームの中で「払った直後の残量」を読む処理（溜め中の自動発射など）が空を見てしまうため。
    /// </summary>
    public bool InfiniteStamina { get; private set; }

    /// <summary>無限を切り替える。入れたときは満タンにする（切ったときは満タンのまま普通の消費に戻る）。</summary>
    public void SetInfiniteStamina(bool infinite)
    {
        InfiniteStamina = infinite;
        if (infinite)
            _current = MaxStamina;
    }
    public float Normalized => MaxStamina > 0.01f ? Mathf.Clamp01(_current / MaxStamina) : 0f;
    public float EffectiveRegenPerSecond => Mathf.Max(0f, baseRegenPerSecond + TotalRegenBonus);
    public float EffectiveIdleRegenPerSecond =>
        Mathf.Max(0f, baseIdleRegenPerSecond + TotalRegenBonus * IdleRegenMultiplier);
    public bool HasStaminaForBoost => _current >= minStaminaToStartBoost;
    public bool CanSustainBoost => _current > 0.001f;
    public bool HasStaminaForAttack => HasStaminaFor(attackStaminaCost);
    public bool HasStaminaForDashAttack => HasStaminaFor(dashAttackStaminaCost);
    public bool HasStaminaForDodge => HasStaminaFor(dodgeStaminaCost);
    public bool HasStaminaForPlunge => HasStaminaFor(plungeStaminaCost);

    void Awake()
    {
        SyncBaseMaxFromUnitStatsProfile();
        SyncAllocatedStatBonusesFromUnitStats();
        ResetToFull();
    }

    void Start() => StaminaUpgradeRuntime.ApplyFromActiveSave();

    void OnEnable() => PlayerAbsorbState.OnAbsorbSuccess += HandleAbsorbSuccess;

    void OnDisable() => PlayerAbsorbState.OnAbsorbSuccess -= HandleAbsorbSuccess;

    public static PlayerLocomotionStamina FindPlayerInstance()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return null;
        return player.GetComponentOrNull<PlayerLocomotionStamina>()
            ?? player.GetComponentInChildren<PlayerLocomotionStamina>(true);
    }

    /// <summary>Guild Upgrade 購入ボーナスを反映する。</summary>
    public void ApplyMetaUpgrades(float maxStaminaBonus, float regenBonus)
    {
        _metaMaxStaminaBonus = Mathf.Max(0f, maxStaminaBonus);
        _metaRegenBonus = Mathf.Max(0f, regenBonus);
        _current = Mathf.Clamp(_current, 0f, MaxStamina);
    }

    /// <summary>
    /// ステータス割り振り（<see cref="UnitStats"/> の Runtime Bonus）を実際のスタミナへ反映する。
    ///
    /// これが無いと「スタミナに振ったのにステータス画面の数字しか変わらない」状態になる。
    /// 上限が増えた分は現在値にもそのまま足す（振った瞬間に体感できるように）。
    /// </summary>
    public void ApplyAllocatedStatBonuses(float maxStaminaBonus, float regenBonus)
    {
        float nextMaxBonus = Mathf.Max(0f, maxStaminaBonus);
        float delta = nextMaxBonus - _statMaxStaminaBonus;

        _statMaxStaminaBonus = nextMaxBonus;
        _statRegenBonus = Mathf.Max(0f, regenBonus);

        if (delta > 0f)
            _current += delta;

        _current = Mathf.Clamp(_current, 0f, MaxStamina);
    }

    /// <summary>同一 GameObject の <see cref="UnitStats"/> から割り振りボーナスを読み直す。</summary>
    public void SyncAllocatedStatBonusesFromUnitStats()
    {
        UnitStats unitStats = this.GetComponentOrNull<UnitStats>() ?? GetComponentInParent<UnitStats>();
        if (unitStats == null)
            return;

        ApplyAllocatedStatBonuses(
            unitStats.MaxStaminaWithoutEquipment - unitStats.BaseMaxStaminaValue,
            unitStats.StaminaRegenBonus);
    }

    public void ResetToFull() => _current = MaxStamina;

    public bool HasStaminaFor(float cost) => cost <= 0f || InfiniteStamina || _current >= cost;

    public bool TrySpendAttack() => TrySpend(attackStaminaCost);

    /// <summary>ダッシュ攻撃の消費。通常攻撃より重い。</summary>
    public bool TrySpendDashAttack() => TrySpend(dashAttackStaminaCost);

    /// <summary>装備武器の種類を考慮した通常攻撃の実効コスト。</summary>
    public float ResolveAttackCost(WeaponKind weaponKind) =>
        attackStaminaCost * ResolveAttackMultiplier(weaponKind, dashAttack: false);

    /// <summary>装備武器の種類を考慮したダッシュ攻撃の実効コスト。</summary>
    public float ResolveDashAttackCost(WeaponKind weaponKind) =>
        dashAttackStaminaCost * ResolveAttackMultiplier(weaponKind, dashAttack: true);

    public bool HasStaminaForAttackWith(WeaponKind weaponKind) =>
        HasStaminaFor(ResolveAttackCost(weaponKind));

    public bool HasStaminaForDashAttackWith(WeaponKind weaponKind) =>
        HasStaminaFor(ResolveDashAttackCost(weaponKind));

    /// <summary>武器種別コスト込みの通常攻撃消費。足りなければ false（攻撃不可）。</summary>
    public bool TrySpendAttack(WeaponKind weaponKind) => TrySpend(ResolveAttackCost(weaponKind));

    /// <summary>武器種別コスト込みのダッシュ攻撃消費。足りなければ false（攻撃不可）。</summary>
    public bool TrySpendDashAttack(WeaponKind weaponKind) =>
        TrySpend(ResolveDashAttackCost(weaponKind));

    float ResolveAttackMultiplier(WeaponKind weaponKind, bool dashAttack)
    {
        if (weaponAttackStaminaCosts != null)
        {
            for (int i = 0; i < weaponAttackStaminaCosts.Length; i++)
            {
                WeaponAttackStaminaCostEntry entry = weaponAttackStaminaCosts[i];
                if (entry == null || entry.weaponKind != weaponKind)
                    continue;

                return Mathf.Max(
                    0f,
                    dashAttack ? entry.dashAttackCostMultiplier : entry.attackCostMultiplier);
            }
        }

        return DefaultAttackMultiplier(weaponKind, dashAttack);
    }

    /// <summary>テーブル未登録時のフォールバック。既存プレハブでも武器差が出るようにする。</summary>
    static float DefaultAttackMultiplier(WeaponKind weaponKind, bool dashAttack)
    {
        switch (weaponKind)
        {
            case WeaponKind.Staff:
                return dashAttack ? 2.5f : 3f;
            case WeaponKind.Axe:
                return dashAttack ? 1.8f : 2.4f;
            case WeaponKind.Bow:
                return dashAttack ? 1.5f : 1.8f;
            case WeaponKind.Sword:
                return 1f;
            // ナックルは素手と同じ軽さ。連打で押し込む武器なので、1発のコストで縛らない。
            case WeaponKind.Knuckle:
                return dashAttack ? 1.2f : 0.8f; // ダッシュ攻撃は裂爪ラッシュ（6 連撃）なので重め
            default:
                return 0.8f;
        }
    }

    public bool TrySpendDodge() => TrySpend(dodgeStaminaCost);

    public bool TrySpendPlunge() => TrySpend(plungeStaminaCost);

    /// <summary>
    /// 単発の消費（攻撃・回避・スキル発動など）。
    ///
    /// 払えたら<b>回復ディレイも張る</b>。これが無いと、剣の攻撃コスト 2 が
    /// 通常回復 40/秒 で 0.05 秒で埋まってしまい、コンボ中の消費が実質ゼロになる。
    /// </summary>
    public bool TrySpend(float cost)
    {
        if (cost <= 0f)
            return true;

        // 無限: 払えたことにして、減らさない。
        if (InfiniteStamina)
        {
            _current = MaxStamina;
            return true;
        }

        if (_current < cost)
            return false;

        _current -= cost;
        BlockRegenAfterSpend();
        return true;
    }

    /// <summary>
    /// 払えるだけ払う。<b>足りなくても失敗しない</b>のが <see cref="TrySpend"/> との違い。
    ///
    /// 既に始まってしまった行動の追加コストを取るための口。
    /// 攻撃モーションが動き出したあとで「足りないので中止」を返すと、
    /// 入力は消えたのに何も起きないという一番読めない失敗になる ――
    /// そこは削り切って続行するほうが、息切れとして正しく伝わる。
    /// </summary>
    /// <returns>実際に払えた量。</returns>
    public float SpendUpTo(float cost)
    {
        if (cost <= 0f)
            return 0f;

        // 無限: 満額を払えたことにして、減らさない。
        if (InfiniteStamina)
        {
            _current = MaxStamina;
            return cost;
        }

        float paid = Mathf.Min(_current, cost);
        if (paid <= 0f)
            return 0f;

        _current -= paid;
        BlockRegenAfterSpend();
        return paid;
    }

    /// <summary>消費直後の自然回復を <see cref="regenDelayAfterBoostSeconds"/> だけ止める。</summary>
    void BlockRegenAfterSpend() =>
        _regenBlockedUntilUnscaled = Time.unscaledTime + regenDelayAfterBoostSeconds;

    public void Restore(float amount)
    {
        if (amount <= 0f)
            return;
        _current = Mathf.Min(MaxStamina, _current + amount);
    }

    /// <summary>プレイヤーが敵を倒したときに呼ぶ。危険度カテゴリに応じて回復量が変わる。</summary>
    public static void RestoreOnEnemyKill(Health victim)
    {
        if (victim == null || victim.CompareTag("Player"))
            return;

        PlayerLocomotionStamina stamina = FindPlayerInstance();
        if (stamina == null || !stamina.isActiveAndEnabled)
            return;

        stamina.Restore(DungeonGen.EnemyDangerMetadata.ResolveStaminaReward(victim));
    }

    // ギリギリ吸いのときだけ上乗せ（2026-10-20）。段は OnAbsorbSuccess の前に AbsorbFeel.Classify で決まっている。
    void HandleAbsorbSuccess() => Restore(absorbStaminaReward
        + (AbsorbFeel.Last == AbsorbFeelTier.Just && AbsorbFeelSettings.Active != null ? AbsorbFeelSettings.Active.justStaminaBonus : 0f));

    /// <summary>
    /// 押しっぱなしで払い続ける消費（ドレインホールの維持など）。
    ///
    /// TrySpend と違って<b>足りなくても弾かない</b>。0 まで削って false を返すだけ。
    /// 途中で急に何も起きなくなるより、削り切ってから切れるほうが「息切れした」と分かる。
    ///
    /// 払っている間は自然回復も止める（ダッシュと同じ扱い）。
    /// これが無いと通常回復 40/秒 に負けて、28/秒 の消費が実質 +12/秒 の回復になる。
    /// </summary>
    /// <returns>まだ払えていれば true。0 まで削り切ったら false（呼び出し側で打ち切る）。</returns>
    public bool TrySpendSustained(float perSecond, float deltaTime)
    {
        if (perSecond <= 0f || deltaTime <= 0f)
            return _current > 0.001f;

        // 無限: 払い続けられたことにして、減らさない。
        if (InfiniteStamina)
        {
            _current = MaxStamina;
            return true;
        }

        _current = Mathf.Max(0f, _current - perSecond * deltaTime);
        BlockRegenAfterSpend();
        return _current > 0.001f;
    }

    /// <param name="actionBlocksRegen">
    /// 攻撃モーション中・回避ロック中・スキルロック中なら true。
    /// この間は自然回復を<b>完全に止める</b>（速度を落とすのではなく 0 にする）。
    /// 回復しながら殴れると、消費を重くしても「振り続けたほうが得」になってしまう。
    /// </param>
    public void TickBoostDrain(
        bool boostActive,
        float deltaTime,
        bool idleForRegen = false,
        bool actionBlocksRegen = false)
    {
        if (deltaTime <= 0f)
            return;

        // 無限: ダッシュでも減らさず、満タンに保つ。
        if (InfiniteStamina)
        {
            _current = MaxStamina;
            return;
        }

        if (boostActive && boostDrainPerSecond > 0f)
        {
            _current = Mathf.Max(0f, _current - boostDrainPerSecond * deltaTime);
            BlockRegenAfterSpend();
            return;
        }

        if (actionBlocksRegen)
            return;

        if (Time.unscaledTime < _regenBlockedUntilUnscaled)
            return;

        float rate = idleForRegen ? EffectiveIdleRegenPerSecond : EffectiveRegenPerSecond;
        if (rate <= 0f)
            return;

        _current = Mathf.Min(MaxStamina, _current + rate * deltaTime);
    }

    void SyncBaseMaxFromUnitStatsProfile()
    {
        UnitStats unitStats = this.GetComponentOrNull<UnitStats>() ?? GetComponentInParent<UnitStats>();
        if (unitStats?.Profile == null)
            return;

        baseMaxStamina = Mathf.Max(1f, unitStats.Profile.BaseMaxStamina);
    }
}
