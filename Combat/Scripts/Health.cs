using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// Player / Enemy ????? HP ????B
/// </summary>
public class Health : MonoBehaviour
{
    [Min(1f)] public float maxHealth = 100f;

    /// <summary>true の間だけ、0 ダメージでも当たりとして処理する（攻撃力 0 の拳。SimpleSwordAttack が当てる直前だけ立てる）。</summary>
    public static bool ZeroDamageHitAllowed;
    public Slider hpSlider;
    public UnityEvent OnDeath;
    /// <summary> Revive / ?`?F?b?N?|?C???g?????????B???S???o???????A?p???X?i?[?iInspector ??????\?j?B </summary>
    public UnityEvent OnRevive = new UnityEvent();
    [Header("HP Bar Visual")]
    [SerializeField] bool useHpBarGradient = true;
    [SerializeField] bool useHpBarColorByRatio;
    [SerializeField] Color hpHighColor = new Color(0.18f, 0.82f, 0.26f, 1f);
    [SerializeField] Color hpMidColor = new Color(1f, 0.82f, 0.12f, 1f);
    [SerializeField] Color hpLowColor = new Color(0.9f, 0.2f, 0.2f, 1f);
    [SerializeField, Range(0.05f, 0.95f)] float midHpThreshold = 0.55f;
    [SerializeField, Range(0.05f, 0.5f)] float lowHpThreshold = 0.25f;
    [SerializeField] bool lowHpBlink = true;
    [SerializeField] float lowHpBlinkSpeed = 6f;
    [Header("HP Bar Animation")]
    [Tooltip("ダメージで減るとき、表示ゲージが追いつくまでの目安（最大 HP 分がこの秒数）。")]
    [SerializeField, Min(0.05f)] float hpDisplayDecreaseDuration = 1f;
    [Tooltip("回復で増えるときの追従速度（最大 HP 分がこの秒数）。")]
    [SerializeField, Min(0.01f)] float hpDisplayIncreaseDuration = 0.14f;

    float currentHealth;
    float displayedHealth;
    bool dead;
    Image hpFillImage;
    ShapedGradientGaugeImage hpGaugeImage;
    float nextResolveAttemptAt;
    int hpSliderResolveAttempts;
    const int MaxHpSliderResolveAttempts = 8;
    IUnitCombatStats combatStats;
    IDamageIntakeGuard[] damageGuards;

    public float CurrentHealth => currentHealth;
    public bool IsDead => dead;

    bool hpBarShowsActualHealth;
    /// <summary>
    /// ON: HP バー本体は実 HP を即座に表示する（じわっと減る演出は <see cref="EnemyHpBarFeedback"/> の残像帯が担当）。
    /// OFF（既定）: 従来どおり表示値を hpDisplayDecreaseDuration かけて減らす。
    /// </summary>
    public bool HpBarShowsActualHealth
    {
        get => hpBarShowsActualHealth;
        set
        {
            if (hpBarShowsActualHealth == value)
                return;
            hpBarShowsActualHealth = value;
            UpdateHpUI();
        }
    }
    public float HealthRatio01
    {
        get
        {
            float safeMax = Mathf.Max(1f, maxHealth);
            return Mathf.Clamp01(currentHealth / safeMax);
        }
    }

    /// <summary>HP バー表示用（ダメージ時は徐々に actual へ追従）。</summary>
    public float DisplayedHealthRatio01
    {
        get
        {
            float safeMax = Mathf.Max(1f, maxHealth);
            return Mathf.Clamp01(displayedHealth / safeMax);
        }
    }

    /// <summary>
    /// 最後に有効ダメージを与えてきた側の Transform（<see cref="DamageHitContext.DamageSource"/>）。
    /// 死亡リザルトの死因表示が参照する。攻撃コライダーやプロジェクタイル自身が入りうるので、
    /// 表示名を解決するときは親を辿ること（<see cref="CombatDisplayName"/> 参照）。
    /// </summary>
    public Transform LastDamageSource { get; private set; }

    /// <summary>最後に有効ダメージを受けた時刻（Time.time）。</summary>
    public float LastDamageTime { get; private set; }

    /// <summary>HP または最大 HP が変わったとき（ダメージ・回復・上限同期）。</summary>
    public event Action HealthChanged;

    /// <summary>ダメージが実際に通ったときだけ死因情報を更新する（0 ダメージやガードでは上書きしない）。</summary>
    /// <remarks>
    /// DamageSource が null のダメージ（遠距離弾・毒などの継続ダメージ・自傷）は珍しくない。
    /// null で上書きすると「敵に殴られた直後に毒 tick が 1 回入っただけで死因が消える」ので、
    /// 解決済みの加害者は保持し続ける。
    /// </remarks>
    void RecordLastDamageSource(in DamageHitContext context)
    {
        LastDamageTime = Time.time;

        if (context.DamageSource != null)
            LastDamageSource = context.DamageSource;
    }

    /// <summary>防御など適用後の実ダメージ量とヒット文脈。UI 表示用。</summary>
    public event Action<float, DamageHitContext> DamageApplied;

    /// <summary>
    /// どの Health でもダメージが通ったときに飛ぶ。購読側は自分で相手を選ぶ。
    /// コンボ（流れ）のように「全部の被ダメージを一箇所で見たい」用途のために置く。
    /// </summary>
    public static event Action<Health, float, DamageHitContext> AnyDamageApplied;

    /// <summary>HP が 0 になり死亡フラグが立った直後、<see cref="OnDeath"/> の UnityEvent より先に呼ばれる。派生で死亡演出を確実に始めたいときに使う。</summary>
    protected virtual void OnBecameDead()
    {
    }

    /// <summary>
    /// <see cref="IUnitCombatStats"/>（Profile 等）があるとき、実行時 HP 上限をそちらへ合わせる。
    /// Inspector の <see cref="maxHealth"/> は Profile 未設定時のフォールバックのみ。
    /// </summary>
    protected void SyncMaxHealthFromCombatStats()
    {
        if (combatStats == null)
            combatStats = GetComponent<IUnitCombatStats>();
        if (combatStats != null)
            maxHealth = combatStats.MaxHp;
    }

    /// <summary>外部（レベルアップ等）から MaxHp を戦闘ステータスへ合わせ直す。</summary>
    public void SyncMaxHealthFromCombatStatsPublic()
    {
        SyncMaxHealthFromCombatStats();
        if (!dead)
            currentHealth = Mathf.Min(currentHealth, maxHealth);
        displayedHealth = Mathf.Min(displayedHealth, maxHealth);
        if (displayedHealth > currentHealth)
            displayedHealth = currentHealth;
        UpdateHpUI();
        NotifyHealthChanged();
    }

    protected virtual void Awake()
    {
        SyncMaxHealthFromCombatStats();
        damageGuards = GetComponents<IDamageIntakeGuard>();
        damageModifiers = GetComponents<IDamageAmountModifier>();
        EnemyWeaknessRules.EnsureOn(this);   // 2026-11-18 夜 弱点の部品を先に付ける（下のキャッシュに含めるため）
        guaranteedCriticalSources = GetComponents<IGuaranteedCriticalSource>();

        if (hpSlider == null)
            TryResolveHpSliderFromScene();
        CacheHpFillImage();
        ResetHealthToMax();
    }

#if UNITY_EDITOR
    protected virtual void OnValidate()
    {
        SyncMaxHealthFromCombatStats();
    }
#endif

    void Update()
    {
        // UI????????s???? Awake ??????????????????????A???s???????????B
        if (hpSlider == null
            && hpSliderResolveAttempts < MaxHpSliderResolveAttempts
            && Time.time >= nextResolveAttemptAt)
        {
            TryResolveHpSliderFromScene();
            hpSliderResolveAttempts++;
            nextResolveAttemptAt = Time.time + 0.5f;
            if (hpSlider != null)
                UpdateHpUI();
        }

        if (AnimateDisplayedHealth())
            UpdateHpUI();

        if (!lowHpBlink || hpFillImage == null || dead)
            return;

        float ratio = GetHpBarRatio();
        if (ratio > lowHpThreshold)
            return;

        // ?m?????????y???_????????????`????B
        Color c = hpFillImage.color;
        c.a = Mathf.Lerp(0.45f, 1f, (Mathf.Sin(Time.time * Mathf.Max(0.1f, lowHpBlinkSpeed)) + 1f) * 0.5f);
        hpFillImage.color = c;
    }

    public void ResetHealthToMax()
    {
        dead = false;
        currentHealth = Mathf.Max(1f, maxHealth);
        displayedHealth = currentHealth;
        UpdateHpUI();
        NotifyHealthChanged();
    }

    /// <summary>ランタイムでガードを追加・削除した後に呼ぶと参照を取り直す。</summary>
    public void ReresolveDamageGuards()
    {
        damageGuards = GetComponents<IDamageIntakeGuard>();
        damageModifiers = GetComponents<IDamageAmountModifier>();
        guaranteedCriticalSources = GetComponents<IGuaranteedCriticalSource>();
    }

    IDamageAmountModifier[] damageModifiers;
    IGuaranteedCriticalSource[] guaranteedCriticalSources;

    /// <summary>
    /// このヒット文脈のダメージがガードで弾かれるか（副作用なしの判定）。
    /// 攻撃側が「無効なら血・ダウンゲージ・のけぞりなどの演出を出さない」判断に使う。
    /// </summary>
    public bool WouldBlockIncomingDamage(in DamageHitContext context)
    {
        if (damageGuards == null || damageGuards.Length == 0)
            return false;

        for (int i = 0; i < damageGuards.Length; i++)
        {
            IDamageIntakeGuard guard = damageGuards[i];
            if (guard != null && guard.ShouldBlockDamage(0f, in context))
                return true;
        }

        return false;
    }

    /// <summary>被ダメージガードのいずれかがこのダメージを弾くなら true。</summary>
    bool IsDamageBlockedByGuards(float amount, in DamageHitContext context)
    {
        if (damageGuards == null || damageGuards.Length == 0)
            return false;

        for (int i = 0; i < damageGuards.Length; i++)
        {
            IDamageIntakeGuard guard = damageGuards[i];
            if (guard == null)
                continue;

            if (guard.ShouldBlockDamage(amount, in context))
            {
                guard.OnDamageBlocked(amount, in context);
                return true;
            }
        }

        return false;
    }

    public void TakeDamage(float amount) => TakeDamage(amount, default);

    /// <summary>
    /// この一撃がプレイヤー由来か。仲間（Companion タグ）・敵・罠は false。
    /// <see cref="DamageHitContext.DamageSource"/> は近接なら振った本人、
    /// 投射物・技なら撮ち手のルートが入っている。
    /// </summary>
    static bool IsDealtByPlayer(in DamageHitContext context)
    {
        for (Transform t = context.DamageSource; t != null; t = t.parent)
        {
            if (t.CompareTag("Player"))
                return true;
        }

        return false;
    }


    /// <summary>
    /// この一撃が会心か（2026-11-18 本人「クリティカルは確率にして、ごろつきだと殻が割れるとクリティカル。弱点属性で攻撃されるとクリティカル。条件は敵ごとに違う。ない敵もいる」）。
    /// 持続ダメージは会心にしない。既に印がある（近接の抽選・雷）／敵の「必ず会心」条件を満たす／技なら確率に当たる、のどれか。
    /// </summary>
    bool IsCriticalHit(in DamageHitContext context)
    {
        if (context.IsDamageOverTime)
            return false;
        if (context.IsCritical)
            return true;
        if (guaranteedCriticalSources != null)
            for (int i = 0; i < guaranteedCriticalSources.Length; i++)
                if (guaranteedCriticalSources[i] != null && guaranteedCriticalSources[i].GuaranteesCritical(in context))
                    return true;
        // 近接は剣の側で抽選済み。技・魔法はここで抽選する（出口が多いので Health 1 か所）
        return context.IsSkillDamage && UnityEngine.Random.value < PlayerCritRules.CurrentChance();
    }

    public void TakeDamage(float amount, in DamageHitContext contextIn) =>
        ApplyDamageCore(amount, in contextIn, ignoreDefense: false);

    /// <summary>
    /// 防御・軽減を通さずに HP を減らす（演出用の確定ダメージなど）。
    /// </summary>
    public void TakeDamageIgnoringDefense(float amount) =>
        TakeDamageIgnoringDefense(amount, default);

    public void TakeDamageIgnoringDefense(float amount, in DamageHitContext contextIn) =>
        ApplyDamageCore(amount, in contextIn, ignoreDefense: true);

    /// <summary>
    /// ダメージを与えて、実際に HP が減ったかを返す（2026-10-16）。
    /// 弾かれた（ガード・無敵・演出中・死亡済み・防御で 0）なら false。
    /// 当たった側の反応（のけぞり・血など）は、これが true のときだけ出すこと（<see cref="CombatHit"/>）。
    /// </summary>
    public bool TryTakeDamage(float amount, in DamageHitContext contextIn, bool ignoreDefense = false) =>
        ApplyDamageCore(amount, in contextIn, ignoreDefense);

    /// <summary>
    /// ダメージ処理の芯（2026-10-16 に 1 本化）。
    /// 以前は TakeDamage と TakeDamageIgnoringDefense が同じ処理を写して持っていた。片方だけ直すと食い違うので、ここ 1 か所にする。
    /// 違いは「防御を通すか」だけ。
    /// </summary>
    bool ApplyDamageCore(float amount, in DamageHitContext contextIn, bool ignoreDefense)
    {
        DamageHitContext context = contextIn;
        if (dead)
            return false;

        // 層の修飾（ディムグリフ「狂乱」など）。プレイヤーの被ダメージだけに掛ける
        if (LayerRunState.IncomingDamageMultiplier != 1f && CompareTag("Player"))
            amount *= LayerRunState.IncomingDamageMultiplier;

        // 恵み「厚い皮」: プレイヤーの被ダメージだけ（敵には掛けない。継続ダメージも通る）
        if (CompareTag("Player"))
            amount *= RunBoons.DamageTakenMul();

        // 与ダメージの修飾（ディムグリフ「攻撃 2倍」）。プレイヤーが与えた一撃にだけ掛ける。
        // ここ 1 か所に置く ―― 剣・杖・技・投射物と出口が多く、出す側ごとに足すと必ず取りこぼす
        //（実際に杖が丸ごと抜けていた）。仲間の攻撃や罠から敵に入るダメージは、
        // DamageSource がプレイヤーではないので素通りする。
        if (LayerRunState.OutgoingDamageMultiplier != 1f
            && !CompareTag("Player")
            && IsDealtByPlayer(in context))
            amount *= LayerRunState.OutgoingDamageMultiplier;

        // 会心（2026-10-12 統一）: 倍率は 1 回だけ掛ける（重ねて 4 倍にはしない）。ダメージ数字も同じ見た目になるよう、印を付けて流す。
        // 2026-11-18 本人「クリティカルは確率にして、ごろつきだと殻が割れるとクリティカル。弱点属性で攻撃されるとクリティカル。条件は敵ごとに違う。ない敵もいる」
        // → ダウン中の一律 2 倍はやめ、確率 ＋ 敵ごとの「必ず会心」条件（IGuaranteedCriticalSource）にした。
        if (!CompareTag("Player") && IsDealtByPlayer(in context))
        {
            if (IsCriticalHit(in context))
            {
                amount *= DamageHitContext.CriticalMultiplier;
                context = context.WithCritical(true);
            }
        }

        // 最小版の魔法陣ボーナス（2026-11-12）: 敵への技のダメージは、その属性の魔法陣を食べた数だけ強くなる
        if (SpellEaterMinimalRules.Enabled && context.IsSkillDamage && !CompareTag("Player"))
        {
            ElementMask em = context.Elements != ElementMask.None ? context.Elements : PlayerSkillElementScope.Current;
            if (em != ElementMask.None)
                amount *= SpellEaterGrowth.ElementDamageMultiplier(em) * RunBoons.ElementMul(em);   // 恵み「火・氷・草の舌」
        }

        if ((WorldSimulationPause.IsPaused || SceneTravelCombatSuspend.IsActive) && CompareTag("Player"))
            return false;

        if (PlayerInputModeState.IsCinematicBlockActive && CompareTag("Player"))
            return false;

        // ダウン中（起き上がるまで）は無敵（10/16）
        if (PlayerKnockbackController.IsDownInvulnerable && CompareTag("Player"))
            return false;

        if (IsDamageBlockedByGuards(amount, in context))
            return false;

        // 属性の鎧など、受けるダメージの倍率（2026-10-21）
        if (damageModifiers != null)
            for (int i = 0; i < damageModifiers.Length; i++)
                if (damageModifiers[i] != null)
                    amount = damageModifiers[i].ModifyIncomingDamage(amount, in context);

        float damage = Mathf.Max(0f, amount);
        if (!ignoreDefense && combatStats != null)
            damage = combatStats.GetDamageAfterDefense(damage, context.Penetration);
        // 攻撃力 0 の拳（最小版 2026-11-12）だけは、0 でも当たりとして通す（手応え・のけぞりのため）。プレイヤーは対象外
        if (damage <= 0f && !(ZeroDamageHitAllowed && !CompareTag("Player")))
            return false;

        RecordLastDamageSource(in context);
        currentHealth = Mathf.Max(0f, currentHealth - damage);
        UpdateHpUI();
        NotifyHealthChanged();
        DamageApplied?.Invoke(damage, context);
        AnyDamageApplied?.Invoke(this, damage, context);
        EmitCombatImpactSound(this, in context);

        if (!dead && currentHealth <= 0f)
        {
            dead = true;
            OnBecameDead();
            CombatHitStop.TryOnEnemyKilled(this, context.DamageSource, context.ComboStageIndex);
            OnDeath?.Invoke();
        }
        return true;
    }

    static void EmitCombatImpactSound(MonoBehaviour victim, in DamageHitContext context)
    {
        Vector3 soundPos = context.WorldHitPoint ?? (victim.transform.position + Vector3.up * 1f);
        WorldCombatSound.Emit(
            soundPos,
            22f,
            WorldCombatSound.Kind.WeaponHit,
            context.DamageSource);
    }

    public void Heal(float amount)
    {
        if (dead)
            return;

        float heal = Mathf.Max(0f, amount);
        if (heal <= 0f)
            return;

        currentHealth = Mathf.Min(Mathf.Max(1f, maxHealth), currentHealth + heal);
        UpdateHpUI();
        NotifyHealthChanged();
    }

    /// <summary>
    /// ???R?[?h???: HP?S?????????????B
    /// </summary>
    public void Revive()
    {
        ResetHealthToMax();
        if (OnRevive != null)
            OnRevive.Invoke();
    }

    /// <summary>
    /// 復活アイテム用。最大 HP に対する割合（0..1）で蘇生する。
    /// <see cref="Revive"/> と同じく <see cref="OnRevive"/> を発火させ、死亡演出側の復帰処理を走らせる。
    /// </summary>
    public void ReviveWithHealthRatio(float ratio01)
    {
        float safeMax = Mathf.Max(1f, maxHealth);
        dead = false;
        currentHealth = Mathf.Clamp(safeMax * Mathf.Clamp01(ratio01), 1f, safeMax);
        displayedHealth = currentHealth;
        UpdateHpUI();
        NotifyHealthChanged();

        if (OnRevive != null)
            OnRevive.Invoke();
    }


    /// <summary>??????JHP??Z?[?u???????Bcurrent ?? 0 ??? dead ?????????B </summary>
    public void SetVitality(float current, float maxOverride)
    {
        maxHealth = Mathf.Max(1f, maxOverride);
        currentHealth = Mathf.Clamp(current, 0f, maxHealth);
        displayedHealth = currentHealth;
        bool wasDead = dead;
        dead = currentHealth <= 0f;
        UpdateHpUI();
        NotifyHealthChanged();

        if (!wasDead && dead)
        {
            OnBecameDead();
            OnDeath?.Invoke();
        }
    }

    /// <summary>
    /// ?????^?C???????? UI?i??: <see cref="EnemyWorldHealthBar"/>?j????X???C?_?[?????????????A?\?????X?V????B
    /// </summary>
    public void BindHpSlider(Slider slider)
    {
        if (slider != null && slider.name == "DownSlider")
        {
            Debug.LogWarning(
                $"[Health] {name}: DownSlider は HP バーに使えません。BindHpSlider を無視します。",
                this);
            return;
        }

        hpSlider = slider;
        hpSliderResolveAttempts = MaxHpSliderResolveAttempts;
        CacheHpFillImage();
        UpdateHpUI();
    }

    bool UsesDedicatedPlayerHpHud => CompareTag("Player");

    void UpdateHpUI()
    {
        if (UsesDedicatedPlayerHpHud)
            return;

        float ratio = GetHpBarRatio();

        if (hpSlider != null)
        {
            if (hpGaugeImage != null)
            {
                hpSlider.minValue = 0f;
                hpSlider.maxValue = 1f;
                hpSlider.value = ratio;
            }
            else
            {
                hpSlider.maxValue = Mathf.Max(1f, maxHealth);
                hpSlider.value = hpBarShowsActualHealth ? currentHealth : displayedHealth;
            }
        }

        if (hpFillImage == null)
            CacheHpFillImage();

        if (hpGaugeImage == null && hpFillImage != null && UsesShapedSpriteFill(hpFillImage))
            hpFillImage.fillAmount = ratio;

        UpdateHpBarVisual();
    }

    void TryResolveHpSliderFromScene()
    {
        // プレイヤー HP は PlayerHpGaugeHud、敵 HP は BindHpSlider / EnemyWorldHealthBar が担当。
    }

    void CacheHpFillImage()
    {
        if (hpSlider == null)
            return;

        NormalizeHpSliderVisual();

        if (hpSlider.fillRect != null)
            hpFillImage = hpSlider.fillRect.GetComponent<Image>();
        else
            hpFillImage = FindGaugeFillImage(hpSlider.transform);

        hpGaugeImage = hpFillImage != null
            ? hpFillImage.GetComponent<ShapedGradientGaugeImage>()
            : ShapedGradientGaugeImage.FindOnSlider(hpSlider.transform, "HpGauge", "HpMask");

        if (hpGaugeImage != null)
            hpFillImage = hpGaugeImage.Image;

        ConfigureShapedGaugeFill(hpFillImage);
    }

    static Image FindGaugeFillImage(Transform sliderRoot)
    {
        if (sliderRoot == null)
            return null;

        Transform gauge = sliderRoot.Find("HpGauge") ?? sliderRoot.Find("HpMask");
        if (gauge != null)
            return gauge.GetComponent<Image>();

        gauge = sliderRoot.Find("MpGauge") ?? sliderRoot.Find("MpMask");
        if (gauge != null)
            return gauge.GetComponent<Image>();

        return sliderRoot.Find("Fill")?.GetComponent<Image>();
    }

    static void ConfigureShapedGaugeFill(Image image)
    {
        if (image == null || !UsesShapedSpriteFill(image))
            return;

        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Horizontal;
        image.fillOrigin = (int)Image.OriginHorizontal.Left;
    }

    static bool UsesShapedSpriteFill(Image image)
    {
        if (image == null || image.sprite == null)
            return false;

        if (image.GetComponent<ShapedGradientGaugeImage>() != null)
            return false;

        return image.type == Image.Type.Filled
            || image.sprite.name.IndexOf("GaugeMask", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>true の間、HP ゲージの表示値を実時間で追従させる（timeScale 0 の演出中に回復を見せるため）。</summary>
    public static bool AnimateDisplayInRealTime;

    float GetHealthRatio()
    {
        float safeMax = Mathf.Max(1f, maxHealth);
        return Mathf.Clamp01(currentHealth / safeMax);
    }

    float GetDisplayedHealthRatio()
    {
        float safeMax = Mathf.Max(1f, maxHealth);
        return Mathf.Clamp01(displayedHealth / safeMax);
    }

    float GetHpBarRatio() => hpBarShowsActualHealth ? GetHealthRatio() : GetDisplayedHealthRatio();

    bool AnimateDisplayedHealth()
    {
        if (Mathf.Approximately(displayedHealth, currentHealth))
            return false;

        float duration = displayedHealth > currentHealth
            ? hpDisplayDecreaseDuration
            : hpDisplayIncreaseDuration;
        // 取得演出の間（世界の時間を止めている）も、回復していくゲージを見せる
        float dt = AnimateDisplayInRealTime ? GameplayWorldPause.DeltaTime : Time.deltaTime;
        float maxDelta = (Mathf.Max(1f, maxHealth) / Mathf.Max(0.01f, duration)) * dt;
        float previous = displayedHealth;
        displayedHealth = Mathf.MoveTowards(displayedHealth, currentHealth, maxDelta);
        return !Mathf.Approximately(previous, displayedHealth);
    }

    void UpdateHpBarVisual()
    {
        if (hpFillImage == null)
            CacheHpFillImage();
        if (hpFillImage == null)
            return;

        float ratio = GetHpBarRatio();
        Color tone = ResolveHpToneColor(ratio);

        if (hpGaugeImage != null)
        {
            if (useHpBarGradient)
                hpGaugeImage.SetVisual(ratio, tone);
            else if (useHpBarColorByRatio)
                hpGaugeImage.SetVisual(ratio, tone);
            return;
        }

        if (useHpBarGradient)
        {
            if (UsesShapedSpriteFill(hpFillImage))
            {
                hpFillImage.color = tone;
                return;
            }

            HpBarGradientFill.ApplyToneGradient(hpFillImage, tone);
            return;
        }

        if (!useHpBarColorByRatio)
            return;

        hpFillImage.color = tone;
    }

    Color ResolveHpToneColor(float ratio)
    {
        if (ratio <= lowHpThreshold)
            return hpLowColor;

        if (ratio <= midHpThreshold)
        {
            float t = Mathf.InverseLerp(lowHpThreshold, midHpThreshold, ratio);
            return Color.Lerp(hpLowColor, hpMidColor, t);
        }

        float highT = Mathf.InverseLerp(midHpThreshold, 1f, ratio);
        return Color.Lerp(hpMidColor, hpHighColor, highT);
    }

    void NormalizeHpSliderVisual()
    {
        if (hpSlider == null)
            return;

        // ?n???h????\?????BFill ??A???J?[??M??? Slider ???l??????? Fill ???????????i?????^?????????j?B
        if (hpSlider.handleRect != null)
        {
            hpSlider.handleRect.gameObject.SetActive(false);
            hpSlider.handleRect = null;
        }
    }

    void NotifyHealthChanged() => HealthChanged?.Invoke();

}
