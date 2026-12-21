using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using DungeonGen;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

/// <summary>
/// 雑魚用に「数値（旧 UnitStats）＋HP（<see cref="Health"/>）＋死亡処理＋剣ヒットスタン」を1コンポーネントにまとめたもの。
/// 他スクリプトの <c>GetComponent&lt;Health&gt;()</c> はそのまま動く（本クラスが Health を継承）。
/// </summary>
[DisallowMultipleComponent]
public class EnemyCombatVitality : Health, IUnitCombatStats
{
    [SerializeField] UnitStatsProfile profile;


    [Header("Runtime Bonus")]
    [SerializeField] float maxHpBonus;
    [SerializeField] float attackBonus;
    [SerializeField] float defenseBonus;
    [SerializeField] float moveSpeedBonus;

    [Header("装備ボーナス（EnemyEquipmentSync が上書き）")]
    [SerializeField] float equipmentAttackBonus;
    [SerializeField] float equipmentDefenseBonus;
    [SerializeField] float equipmentAttackMultiplier = 1f;
    [SerializeField] float equipmentPenetrationBonus;

    [Header("死亡アニメ")]
    [Tooltip("空なら自身または子から Animator を探す。")]
    [SerializeField] Animator deathAnimator;
    [SerializeField] bool useDeathTrigger;
    [SerializeField] string deathTriggerName = "Death";
    [SerializeField] string deathStateName = "Death";
    [SerializeField, Min(0)] int deathAnimatorLayer;
    [SerializeField, Min(0.5f)] float maxWaitDeathAnimationSeconds = 45f;
    [SerializeField, Min(0f)] float destroyIfNoAnimatorSeconds = 2f;

    [Header("剣ヒットスタン")]
    [SerializeField, Min(1)] int weight = 1;
    [SerializeField, Min(1)] int maxStunnableWeight = 1;
    [SerializeField] Animator hitStunAnimator;
    [SerializeField, Min(0)] int hitStunAnimatorLayer;
    [SerializeField] string stunStateName = "";
    [SerializeField] string stunTriggerName = "HitStun";
    [Tooltip("名前付きスタンの再生開始位置（0〜1）。やられクリップは最初のコマが普段の姿勢なので、当たった瞬間に「のけぞりの頂点」から始めるとヒットストップ中に効いた形で止まる（2026-10-25）。0 なら最初から。")]
    [SerializeField, Range(0f, 1f)] float stunStartNormalized = 0f;
    [SerializeField, Min(0.05f)] float fallbackStunDurationSeconds = 0.65f;
    [SerializeField, Min(0.1f)] float safetyMaxStunSeconds = 4f;
    [Tooltip("タイマー／トリガーのみスタン時の秒数倍率。名前付きスタンはアニメ終了で解除。")]
    [SerializeField, Min(0.25f)] float stunDurationMultiplier = 1f;
    [Tooltip("プレイヤーのパリィ成功時のひるみ秒数（タイマー／トリガー系スタン向け）。")]
    [SerializeField, Min(0.05f)] float parryStunDurationSeconds = 1.1f;
    [SerializeField] bool syncIsStunnedBoolToAnimator;
    [SerializeField] string isStunnedAnimatorBoolParameter = "IsStunned";
    [Tooltip("ON: TryBeginForcedTimedStun（壁激突・突進コンボ終了など、設計上必ず入れたい隙）だけ weight 判定を無視する。" +
             "プレイヤー剣ヒットによる通常のけぞりは従来どおり weight 判定に従う。" +
             "maxStunnableWeight を 0 にしてのけぞりを無効化しているボスで、演出上の強制スタンだけ通したいときに使う。")]
    [SerializeField] bool allowForcedTimedStunIgnoringWeight;
    [Tooltip("OFF: プレイヤーの魔法（構えで斬れる弾＝氷槍・火球など）では怯まない。ダメージは入る。剣では従来どおり怯む。\n"
             + "魔法の連打で怯みっぱなしにされる敵（バンジャ）向け。")]
    [SerializeField] bool staggerFromPlayerMagic = true;
    public bool StaggerFromPlayerMagic => staggerFromPlayerMagic;

    [Header("のけぞりの上限（2026-10-12）")]
    [Tooltip("ON: プレイヤーの攻撃でのけぞるのは続けて maxConsecutiveHitStuns 回まで。\n"
             + "そのあと hitStunImmunitySeconds 秒はのけぞらない（一方的に殴り続けられないように）。\n"
             + "凍結・壁への激突・パリィなどの強制スタンは数えない。ダウンも別。")]
    [SerializeField] bool limitHitStuns;
    [Tooltip("続けてのけぞる回数の上限。")]
    [SerializeField, Min(1)] int maxConsecutiveHitStuns = 2;
    [Tooltip("上限に達したあと、のけぞらない秒数。")]
    [SerializeField, Min(0f)] float hitStunImmunitySeconds = 3f;
    [Tooltip("この秒数のけぞらされなければ、回数を 0 に戻す。")]
    [SerializeField, Min(0f)] float hitStunChainResetSeconds = 1.5f;

    int _hitStunChain;
    float _lastHitStunClock = -999f;
    float _hitStunImmuneUntilClock = -999f;

    /// <summary>のけぞりの上限に達して、いまはのけぞらない。</summary>
    public bool HitStunImmune => limitHitStuns && CombatPresentationClock.Now < _hitStunImmuneUntilClock;

    [Header("剣ノックバック（雑魚用）")]
    [Tooltip("ON の敵だけ、プレイヤー剣ヒット時に少し後ろへ押される。ボスでは OFF のままにする。")]
    [SerializeField] bool enablePlayerSwordKnockback;
    [Tooltip("これ以下の重さの敵だけノックバックする。既定は weight=1 の雑魚のみ。")]
    [SerializeField, Min(1)] int maxKnockbackWeight = 1;
    [SerializeField, Min(0f)] float playerSwordKnockbackDistance = 0.45f;
    [SerializeField, Min(0.01f)] float playerSwordKnockbackDuration = 0.12f;
    [SerializeField, Min(0f)] float playerSwordKnockbackNavSampleRadius = 1f;

    [Header("剣ノックバック：3 段目フィニッシュ")]
    [Tooltip("ON: プレイヤー剣コンボ 3 段目のヒットだけ、下の強めの設定で押される。OFF なら全段が上の通常設定。")]
    [SerializeField] bool useFinisherKnockbackOverride = true;
    [Tooltip("3 段目で押される距離（m）。")]
    [SerializeField, Min(0f)] float finisherKnockbackDistance = 4f;
    [Tooltip("3 段目で押されている秒数。")]
    [SerializeField, Min(0.01f)] float finisherKnockbackDuration = 0.38f;
    [Tooltip("押し出しの減速の効き。1=等速、大きいほど出だしが速く後半で急に止まる＝踏ん張って耐えた感じになる。")]
    [SerializeField, Range(1f, 4f)] float finisherKnockbackDecel = 2.6f;

    [Header("踏ん張り演出（足元の接地面）")]
    [Tooltip("ON: ノックバック中、足元の床の材質に応じた擦れ音と土煙を SurfaceImpactSystem から出す。")]
    [SerializeField] bool enableBraceSurfaceImpact = true;
    [Tooltip("床を探す下向き Raycast の開始高さ（足元からの m）。")]
    [SerializeField, Min(0f)] float braceGroundProbeHeight = 0.6f;
    [Tooltip("床を探す下向き Raycast の長さ（m）。")]
    [SerializeField, Min(0.1f)] float braceGroundProbeDistance = 1.6f;
    [Tooltip("足元エフェクトを出す移動間隔（m）。SurfaceImpactLibrary の同一コライダー最小距離（既定 0.35m）より大きくしないとスパムガードに弾かれる。")]
    [SerializeField, Min(0.05f)] float braceSurfaceImpactStrideMeters = 0.7f;

    [Header("被弾ボイス（プレイヤー剣ヒット）")]
    [Tooltip("プレイヤー剣コンボ（ComboStageIndex 0〜）でダメージを受けたときに再生。空なら無音。")]
    [SerializeField] AudioClip[] playerSwordHitVoiceClips;
    [SerializeField, Range(0f, 1f)] float playerSwordHitVoiceVolume = 0.88f;
    [SerializeField, Min(0f)] float playerSwordHitVoiceCooldownSeconds = 0.2f;
    [SerializeField, Range(0.85f, 1.15f)] float playerSwordHitVoicePitchMin = 0.94f;
    [SerializeField, Range(0.85f, 1.15f)] float playerSwordHitVoicePitchMax = 1.06f;
    [SerializeField] Vector3 playerSwordHitVoiceWorldOffset = new Vector3(0f, 1.4f, 0f);

    public bool IsStunned { get; private set; }
    public int Weight => weight;
    public bool CanReceivePlayerHitStun => weight <= maxStunnableWeight;

    float stunSuppressedUntilClock;
    /// <summary>スキル発動中など、スタン（のけぞり）を一時的に無効化している間 true。</summary>
    public bool StunSuppressed => CombatPresentationClock.Now < stunSuppressedUntilClock;

    float hitReactionSuppressedUntilClock;
    /// <summary>突進中など、のけぞり・スタン・押し戻しを全部受けない間 true（ダメージと死亡は通る）。2026-10-19</summary>
    public bool HitReactionSuppressed => CombatPresentationClock.Now < hitReactionSuppressedUntilClock;

    /// <summary>指定秒数だけ、のけぞり・スタン・押し戻しを受けない（スーパーアーマー）。死亡は止めない。</summary>
    public void SuppressHitReactionFor(float seconds)
    {
        if (seconds <= 0f)
            return;
        hitReactionSuppressedUntilClock = Mathf.Max(hitReactionSuppressedUntilClock, CombatPresentationClock.Now + seconds);
        if (IsStunned)
            CancelStunImmediately();
    }

    /// <summary>SuppressHitReactionFor をすぐ切る（突進が終わった直後に、壁激突などの自前のスタンを入れるため）。</summary>
    public void EndHitReactionSuppression() => hitReactionSuppressedUntilClock = 0f;

    /// <summary>指定秒数だけスタンを禁止する。実行中のスタンは即座に打ち切る。</summary>
    public void SuppressStunFor(float seconds)
    {
        if (seconds <= 0f)
            return;
        stunSuppressedUntilClock = Mathf.Max(stunSuppressedUntilClock, CombatPresentationClock.Now + seconds);
        if (IsStunned)
            CancelStunImmediately();
    }

    /// <summary>
    /// レベル機能は廃止したので倍率は常に 1.0。
    /// 深さによる強さの差は EnemyRarity（個体レア度）で付ける。
    /// </summary>
    const float StatMultiplier = 1f;

    public float MaxHp => Mathf.Max(1f, GetBaseMaxHp() * StatMultiplier + maxHpBonus);
    public float Attack =>
        (GetBaseAttack() * StatMultiplier + attackBonus + equipmentAttackBonus)
        * Mathf.Max(0f, equipmentAttackMultiplier);
    public float Defense => GetBaseDefense() * StatMultiplier + defenseBonus + equipmentDefenseBonus;
    public float MoveSpeed => Mathf.Max(0f, GetBaseMoveSpeed() * StatMultiplier + moveSpeedBonus);

    /// <summary>貫通力。現状は装備武器のみが供給源。</summary>
    public float Penetration => Mathf.Max(0f, equipmentPenetrationBonus);

    float GetBaseMaxHp() => profile != null ? profile.BaseMaxHp : 100f;
    float GetBaseAttack() => profile != null ? profile.BaseAttack : 10f;
    float GetBaseDefense() => profile != null ? profile.BaseDefense : 0f;
    float GetBaseMoveSpeed() => profile != null ? profile.BaseMoveSpeed : 4f;

    public float GetDamageAfterDefense(float incomingDamage) =>
        GetDamageAfterDefense(incomingDamage, 0f);

    public float GetDamageAfterDefense(float incomingDamage, float penetration)
    {
        // 貫通は防御を「削る」だけ。マイナス防御にはしない（＝ダメージ増幅はしない）。
        float effectiveDefense = Mathf.Max(0f, Defense - Mathf.Max(0f, penetration));
        float afterDefense = Mathf.Max(0f, incomingDamage - effectiveDefense);

        // 一時被ダメージ軽減（プレイヤーと共通の仕組み）を敵にも適用する。
        PlayerTemporaryDamageReductionController reduction =
            GetComponent<PlayerTemporaryDamageReductionController>();
        if (reduction != null)
            afterDefense *= reduction.GetIncomingDamageMultiplier();

        // バーサーク中は多く食らう。プレイヤー側（UnitStats）と同じ順序・同じ式で掛ける。
        // ここが噛み合っていないと「Banja がバーサークに入った瞬間が攻め時」という
        // 読みが敵味方で非対称になる。
        afterDefense *= BerserkState.ResolveIncomingDamageMultiplier(this);

        return afterDefense;
    }

    /// <summary>武器装備ボーナス。プレイヤー同型: (素攻+weaponPower)×weaponAttackMultiplier。</summary>
    public void SetEquipmentBonuses(float attackPower, float defense, float attackMultiplier = 1f)
    {
        equipmentAttackBonus = attackPower;
        equipmentDefenseBonus = defense;
        equipmentAttackMultiplier = Mathf.Max(0f, attackMultiplier);
    }

    /// <summary>装備武器の貫通力。武器を外したら 0 を渡すこと。</summary>
    public void SetEquipmentPenetrationBonus(float penetration) =>
        equipmentPenetrationBonus = Mathf.Max(0f, penetration);

    public void AddAttackBonus(float delta) => attackBonus += delta;
    public void AddMaxHpBonus(float delta) => maxHpBonus += delta;
    public void AddDefenseBonus(float delta) => defenseBonus += delta;
    public void AddMoveSpeedBonus(float delta) => moveSpeedBonus += delta;

    Coroutine destroyRoutine;
    Coroutine activeStunRoutine;
    Coroutine activeKnockbackRoutine;
    bool enteredStunAnimatorState;
    float stunRealtimeDeadline;
    float activeStunFallbackSeconds = -1f;
    AudioSource hitVoiceAudioSource;
    float nextPlayerSwordHitVoiceAt;

    enum StunPlayMode
    {
        TimerOnly,
        NamedState,
        TriggerWithoutTrackedState,
    }

    protected override void Awake()
    {
        ApplyLegacyDeathNamesFromOldDefaults();
        base.Awake();
        EnsureDamagePopupListener();
        EnsureHitVoiceAudioSource();
        if (hitStunAnimator == null)
            hitStunAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
    }

    void OnEnable()
    {
        DamageApplied += OnDamageAppliedPlayPlayerSwordHitVoice;
    }

    void EnsureDamagePopupListener()
    {
        EnemyDamagePopupListener listener = GetComponent<EnemyDamagePopupListener>();
        if (listener == null)
            listener = gameObject.AddComponent<EnemyDamagePopupListener>();

        listener.Bind(this);
    }

    void Start()
    {
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        SyncMaxHealthFromCombatStats();
        ApplyLegacyDeathNamesFromOldDefaults();
    }
#endif





    void ApplyLegacyDeathNamesFromOldDefaults()
    {
        if (string.Equals(deathStateName, "Dead", StringComparison.Ordinal))
            deathStateName = "Death";
        if (string.Equals(deathTriggerName, "Dead", StringComparison.Ordinal))
            deathTriggerName = "Death";
    }

    /// <summary>どの敵でも、倒れた瞬間に 1 回。通算の記録（SlotLifetimeStatsRecorder）が数える。2026-10-14</summary>
    public static event Action<EnemyCombatVitality> AnyEnemyDied;

    protected override void OnBecameDead()
    {
        OnEnemyDeathInternal();
        AnyEnemyDied?.Invoke(this);
    }

    void OnDisable()
    {
        DamageApplied -= OnDamageAppliedPlayPlayerSwordHitVoice;
        CancelStunImmediately();
        CancelKnockbackImmediately();
    }

    void EnsureHitVoiceAudioSource()
    {
        if (hitVoiceAudioSource != null)
            return;

        // 声は打点の位置で鳴らすため、毎回この AudioSource を打点へ動かす。
        // 敵本体の GameObject に付けると体ごと打点（＝プレイヤーの拳）へ瞬間移動してしまい、
        // ノックバックが消えて張り付く（2026-09-24 Banja）。必ず専用の子に置く。
        var voiceGo = new GameObject("HitVoiceAudio");
        voiceGo.transform.SetParent(transform, false);
        hitVoiceAudioSource = voiceGo.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(hitVoiceAudioSource);
        hitVoiceAudioSource.playOnAwake = false;
        hitVoiceAudioSource.spatialBlend = 1f;
        hitVoiceAudioSource.dopplerLevel = 0.15f;
        hitVoiceAudioSource.minDistance = 1f;
        hitVoiceAudioSource.maxDistance = 24f;
        hitVoiceAudioSource.rolloffMode = AudioRolloffMode.Linear;
    }

    void OnDamageAppliedPlayPlayerSwordHitVoice(float actualDamage, DamageHitContext context)
    {
        if (actualDamage <= 0f || context.SuppressFloatingNumber || context.ComboStageIndex < 0)
            return;

        if (playerSwordHitVoiceClips == null || playerSwordHitVoiceClips.Length == 0)
            return;

        if (Time.unscaledTime < nextPlayerSwordHitVoiceAt)
            return;

        AudioClip clip = playerSwordHitVoiceClips[UnityEngine.Random.Range(0, playerSwordHitVoiceClips.Length)];
        if (clip == null)
            return;

        nextPlayerSwordHitVoiceAt = Time.unscaledTime + playerSwordHitVoiceCooldownSeconds;
        EnsureHitVoiceAudioSource();

        Vector3 pos = context.WorldHitPoint ?? transform.position + playerSwordHitVoiceWorldOffset;
        if (hitVoiceAudioSource != null)
        {
            hitVoiceAudioSource.transform.position = pos;
            CombatOneShotAudio.PlayOnSource(
                hitVoiceAudioSource,
                clip,
                playerSwordHitVoiceVolume,
                playerSwordHitVoicePitchMin,
                playerSwordHitVoicePitchMax);
            return;
        }

        CombatOneShotAudio.PlayAtPoint(
            clip,
            pos,
            playerSwordHitVoiceVolume,
            playerSwordHitVoicePitchMin,
            playerSwordHitVoicePitchMax);
    }

    void OnEnemyDeathInternal()
    {
        if (destroyRoutine != null)
            return;

        // 突進で倒されたか（死亡は突進の当たり処理の中で同期的に起きるので、ここで拾える）（2026-11-19）
        _rushKill = RushKillTuning.Enabled && PlayerSpinChargeSkill.RushHitInProgress;
        _rushKillDir = PlayerSpinChargeSkill.RushHitDirection;
        _rushKillDamage = PlayerSpinChargeSkill.RushHitDamage;

        CancelStunImmediately();
        CancelAllHitStunOnHierarchy();
        EnemyCombatDriverShutdown.Apply(transform);

        Collider rootCol = GetComponent<Collider>();
        if (rootCol != null)
            rootCol.enabled = false;

        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            if (c != null)
                c.enabled = false;
        }

        if (deathAnimator == null)
            deathAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        destroyRoutine = StartCoroutine(CoDeathAnimationThenDestroy());
    }

    void CancelAllHitStunOnHierarchy()
    {
        foreach (EnemyCombatVitality v in GetComponentsInChildren<EnemyCombatVitality>(true))
        {
            if (v != null && v != this)
                v.CancelStunImmediately();
        }
    }

    /// <summary>
    /// true: 死亡モーションを流さず、死んだ瞬間の姿のまま固まって灰になる（2026-11-10 本人「死んだら固まって灰になる様にしよう」）。
    /// ゴロツキの死亡モーションは丸まる動きで「固くなった」ように見えたため。
    /// </summary>
    public bool FreezeAndAshOnDeath { get; set; }

    // 突進で倒された死体の打ち上げ用（2026-11-19）
    bool _rushKill;
    Vector3 _rushKillDir;
    float _rushKillDamage;
    static readonly Collider[] RushBowlBuffer = new Collider[8];
    static readonly RaycastHit[] RushCastBuffer = new RaycastHit[8];

    /// <summary>
    /// 突進で倒した死体を、突進の向きへ弧を描いて吹き飛ばし、ぶつかった所で弾けさせて灰にする（2026-11-19）。
    /// 飛んでいる間に他の敵に当たったら軽くダメージを入れて、そこで止まる（ボウリング）。
    /// </summary>
    /// <summary>この敵は、突進で倒されて今から吹き飛ぶ（重い敵・ボスは飛ばない）。</summary>
    public bool WillRushLaunch => _rushKill && RushKillTuning.LaunchEnabled && enablePlayerSwordKnockback
        && weight <= maxKnockbackWeight && _rushKillDir.sqrMagnitude > 1e-6f;

    IEnumerator CoRushKillLaunch()
    {
        // 1. 止める（アニメ・ナビ・物理）。コライダーは死亡時に切ってある
        foreach (Animator a in GetComponentsInChildren<Animator>(true))
            if (a != null) a.speed = 0f;
        foreach (NavMeshAgent agent in GetComponentsInChildren<NavMeshAgent>(true))
            if (agent != null && agent.enabled) agent.enabled = false;
        foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>(true))
        {
            if (rb == null || rb.isKinematic)
                continue;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        if (RushKillTuning.LaunchStartDelay > 0f)
        {
            yield return new WaitForSeconds(RushKillTuning.LaunchStartDelay);
            if (this == null)
                yield break;
        }

        // 体に付いた HP バーなどは、回りながら飛ぶと目障りなので先に隠す
        foreach (Canvas cv in GetComponentsInChildren<Canvas>(true))
            if (cv != null) cv.enabled = false;

        // 1 フレーム待つ: ここはまだ突進のダメージ処理の中（RushHitInProgress が立っている・落とし物や殻の処理の前）。
        // 待たずに動かすと、落とし物が飛んだ先に出る・ぶつけた敵まで「突進で倒した」扱いになる
        yield return null;
        if (this == null)
            yield break;

        // 2. 向き・距離・時間
        Vector3 flat = _rushKillDir;
        flat.y = 0f;
        flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : transform.forward;
        float side = UnityEngine.Random.Range(RushKillTuning.LaunchSideAngleMin, RushKillTuning.LaunchSideAngleMax)
            * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
        Vector3 dir = Quaternion.AngleAxis(side, Vector3.up) * flat;
        float distance = Mathf.Max(0.5f, Mathf.Min(RushKillTuning.LaunchDistance, RushKillTuning.LaunchDistanceMax));
        float duration = Mathf.Max(0.05f, distance / Mathf.Max(1f, RushKillTuning.LaunchSpeed));
        Vector3 p0 = transform.position;
        Vector3 spinAxis = Vector3.Cross(Vector3.up, dir).normalized;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        Transform source = registry != null ? registry.transform : transform;

        Vector3 landPoint = p0;
        Vector3 landNormal = Vector3.up;
        bool onFloor = false;
        bool endedByObstacle = false;
        var victims = new HashSet<int>();
        float u = 0f;

        // 3. 飛ぶ。時間は Time.deltaTime（ヒットストップ・スローでそのまま遅くなる）
        while (u < 1f && !endedByObstacle)
        {
            float dt = Time.deltaTime;
            u = Mathf.Min(1f, u + dt / duration);

            Vector3 cur = transform.position;
            Vector3 next = p0 + dir * (distance * u);
            next.y = p0.y + RushKillTuning.LaunchApex * 4f * u * (1f - u);

            // 壁：体の高さから球を飛ばして、敵ではない最初の当たりを探す
            Vector3 flatStep = next - cur;
            flatStep.y = 0f;
            float stepLen = flatStep.magnitude;
            if (stepLen > 1e-4f)
            {
                int n = Physics.SphereCastNonAlloc(cur + Vector3.up * 0.6f, 0.3f, dir, RushCastBuffer, stepLen + 0.05f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                int best = -1;
                float bestDist = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    Collider c = RushCastBuffer[i].collider;
                    if (c == null || c.transform.IsChildOf(transform))
                        continue;
                    if (c.GetComponentInParent<Health>() != null || c.CompareTag("Player") || c.CompareTag("Enemy"))
                        continue;
                    // 落とし物・壊れ物など、動く物では止まらない（倒した場所から出たコインに当たって止まっていた）
                    if (c.attachedRigidbody != null)
                        continue;
                    if (RushCastBuffer[i].distance < bestDist)
                    {
                        bestDist = RushCastBuffer[i].distance;
                        best = i;
                    }
                }

                if (best >= 0)
                {
                    RaycastHit wall = RushCastBuffer[best];
                    if (RushKillTuning.DebugLog)
                        Debug.Log($"[RushKill] 壁で止まった: {wall.collider.name} u={u:F2}", wall.collider);
                    landPoint = wall.point.sqrMagnitude > 1e-6f ? wall.point : cur + Vector3.up * 0.6f;
                    landNormal = wall.normal.sqrMagnitude > 1e-6f ? wall.normal : -dir;
                    onFloor = false;
                    endedByObstacle = true;
                    break;
                }
            }

            // 戦闘部屋の外へは出さない。大きく押し戻されたら壁扱い
            if (DungeonCombatRoomContainment.HasActiveRoom)
            {
                Vector3 clamped = DungeonCombatRoomContainment.ClampPosition(next, 0.5f);
                Vector3 diff = clamped - next;
                diff.y = 0f;
                if (diff.magnitude > 0.05f)
                {
                    if (RushKillTuning.DebugLog)
                        Debug.Log($"[RushKill] 部屋の端で止まった u={u:F2}");
                    transform.position = new Vector3(clamped.x, next.y, clamped.z);
                    landPoint = transform.position + Vector3.up * 0.5f;
                    landNormal = -dir;
                    onFloor = false;
                    endedByObstacle = true;
                    break;
                }
                next = new Vector3(clamped.x, next.y, clamped.z);
            }

            transform.position = next;
            transform.Rotate(spinAxis, RushKillTuning.LaunchSpinDegPerSec * dt, Space.World);

            // ボウリング：飛んでいる死体が別の敵に当たったら、軽く削って押し、そこで止まる
            int count = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.8f, RushKillTuning.BowlingRadius,
                RushBowlBuffer, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                Collider c = RushBowlBuffer[i];
                if (c == null || c.transform.IsChildOf(transform))
                    continue;
                // 当たりとして数えるのは「やられ判定」だけ（気づく範囲などの大きなトリガーを拾わない）
                if (EnemySolidBody.IsBlockingCollider(c))
                    continue;
                if (!EnemyHurtVolume.IsWeaponDamageTarget(c) && !CombatHitTagRules.PlayerAttackHitValidOnCollider(c))
                    continue;
                Health victim = c.GetComponentInParent<Health>();
                if (victim == null || victim == this || victim.IsDead || victim.CompareTag("Player")
                    || victim.transform.IsChildOf(transform) || victims.Contains(victim.GetInstanceID()))
                    continue;
                if (victims.Count >= 3)
                    break;

                victims.Add(victim.GetInstanceID());
                if (RushKillTuning.DebugLog)
                    Debug.Log($"[RushKill] 敵に当たって止まった: {victim.name} u={u:F2}", victim);
                DamageHitContext ctx = DamageHitContext.AtPoint(c.bounds.center, -1, source).AsSkillDamage();
                // この時点では RushHitInProgress が false なので、ここで倒れた敵は普通に死ぬ（連鎖しない）
                CombatHit.Apply(victim, _rushKillDamage * RushKillTuning.BowlingDamageRatio, in ctx, HitFeedback.Melee);
                if (!victim.IsDead)
                {
                    EnemyCombatVitality other = victim.GetComponentInParent<EnemyCombatVitality>();
                    if (other != null)
                        other.TryApplyPlayerMagicKnockback(dir, RushKillTuning.BowlingPushMeters, 0.2f);
                }

                landPoint = transform.position + Vector3.up * 0.8f;
                landNormal = -dir;
                onFloor = false;
                endedByObstacle = true;
                break;
            }

            yield return null;
            if (this == null)
                yield break;
        }

        // 4. 着地点。何にも当たらず飛びきったら床へ降ろす
        float floorY = p0.y;
        Vector3 pos = transform.position;
        if (!endedByObstacle)
        {
            if (Physics.Raycast(pos + Vector3.up * 1f, Vector3.down, out RaycastHit floorHit, 4f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                landPoint = floorHit.point;
                landNormal = floorHit.normal;
                onFloor = true;
                floorY = floorHit.point.y;
            }
            else
            {
                landPoint = pos;
                landNormal = Vector3.up;
                onFloor = false;
            }
            transform.position = new Vector3(pos.x, onFloor ? floorY : p0.y, pos.z);
        }
        else if (Physics.Raycast(pos + Vector3.up * 1f, Vector3.down, out RaycastHit belowHit, 4f,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            floorY = belowHit.point.y;
        }

        // 5. 弾ける：当たり絵と、体の色の破片
        Color tint = Color.white;
        EnemyAshDissolveEffect ash = GetComponent<EnemyAshDissolveEffect>();
        if (ash != null)
            tint = ash.AshColor;

        Material bodyMat = null;
        Renderer firstOther = null;
        bool hasBounds = false;
        Bounds bodyBounds = new Bounds(transform.position + Vector3.up, Vector3.zero);
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;
            if (r is SkinnedMeshRenderer && bodyMat == null && r.sharedMaterial != null)
                bodyMat = r.sharedMaterial;
            if (firstOther == null)
                firstOther = r;
            if (!hasBounds)
            {
                bodyBounds = r.bounds;
                hasBounds = true;
            }
            else
                bodyBounds.Encapsulate(r.bounds);
        }
        if (bodyMat == null && firstOther != null)
            bodyMat = firstOther.sharedMaterial;

        RushKillFx.PlayLanding(landPoint, dir, PlayerSpinChargeSkill.RushHitTint, onFloor, landNormal);   // 光・煙・ひびは突進の属性の色（破片は体の色のまま）
        RushKillFx.SpawnChunks(bodyBounds.center, dir, bodyMat, tint, floorY);

        // 6. 速く灰にして消す
        yield return EnemyAshDissolveEffect.CoPlayAndDestroy(gameObject, RushKillTuning.AshDurationScale);
    }

    IEnumerator CoDeathAnimationThenDestroy()
    {
        // 突進で倒したら、死亡モーションの代わりに吹き飛ばす（飛ばせない敵は今まで通り）（2026-11-19）
        if (WillRushLaunch)
        {
            yield return CoRushKillLaunch();
            yield break;
        }

        Animator anim = deathAnimator ?? this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (FreezeAndAshOnDeath)
        {
            foreach (Animator a in GetComponentsInChildren<Animator>(true))
                if (a != null) a.speed = 0f;   // その場の姿で止める（灰の演出が Animator を切る）
            yield return new WaitForSecondsRealtime(0.12f);
            yield return EnemyAshDissolveEffect.CoPlayAndDestroy(gameObject);
            yield break;
        }
        if (anim != null && anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
        {
            int deadHash = Animator.StringToHash(deathStateName);
            bool resolved = TryResolveAnimatorAndLayerForDeath(ref anim, deadHash, out int layer);

            // 死亡ステートが特定できるなら常にハードカットする。
            // トリガ経由（useDeathTrigger）だと攻撃ステートへの遷移が終わるまで Death に入れず、
            // 攻撃モーションを最後まで再生してから死ぬ。
            bool forcedHardCut = false;
            if (resolved)
            {
                EnemyDeathAnimatorForce.PlayDeathStateNow(anim, deadHash, layer);
                forcedHardCut = true;
            }
            else
            {
                bool startedWithTrigger = useDeathTrigger
                    && !string.IsNullOrEmpty(deathTriggerName)
                    && TrySetDeathTriggerIfPresent(anim, deathTriggerName);

                if (!startedWithTrigger && !string.IsNullOrEmpty(deathStateName))
                    Debug.LogWarning(
                        $"EnemyCombatVitality: ステート '{deathStateName}' がどの Animator にも見つかりません ({name})。",
                        this);
            }

            yield return null;

            float waited = 0f;
            bool sawDeadState = false;
            // 死亡ステートに入れたらクリップ長＋余裕で打ち切る（ループや normalizedTime 未到達で固まるのを防ぐ）
            const float deathClipFallbackSeconds = 1.6f;
            // 死亡ステートに入れないケース（他の演出に上書きされた等）で maxWait 全部待つと死体が長く残る
            const float deathStateEnterGraceSeconds = 1f;
            float deathStateSeenAt = -1f;
            // 死亡ステートから引き戻されたときの戻し直し。止め忘れたドライバがいても死体は死亡モーションを維持する
            int deathReforceCount = 0;
            float lastDeathNormalizedTime = 0f;

            while (waited < maxWaitDeathAnimationSeconds)
            {
                if (anim == null || !anim.isActiveAndEnabled)
                    break;

                if (anim.IsInTransition(layer))
                {
                    AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(layer);
                    if (next.shortNameHash == deadHash || next.IsName(deathStateName) || next.IsName(anim.GetLayerName(layer) + "." + deathStateName))
                    {
                        sawDeadState = true;
                        if (deathStateSeenAt < 0f)
                            deathStateSeenAt = waited;
                    }
                }
                else
                {
                    AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(layer);
                    if (cur.shortNameHash == deadHash || cur.IsName(deathStateName) || cur.IsName(anim.GetLayerName(layer) + "." + deathStateName))
                    {
                        sawDeadState = true;
                        if (deathStateSeenAt < 0f)
                            deathStateSeenAt = waited;
                        lastDeathNormalizedTime = cur.normalizedTime;
                        if (cur.normalizedTime >= 0.95f)
                            break;
                    }
                    else if (forcedHardCut)
                    {
                        // 死亡ステートから外に出された（止め忘れた攻撃ドライバ、未消化トリガの AnyState 再入など）。
                        // 進行度を保ったまま毎フレーム戻す。
                        deathReforceCount++;
                        if (deathReforceCount == 10)
                            Debug.LogWarning(
                                $"死亡モーションが繰り返し奪われています ({name})。奪っているクリップ: "
                                + EnemyDeathAnimatorForce.DescribeCurrentClip(anim, layer)
                                + "。EnemyCombatDriverShutdown に停止漏れのドライバがあります。",
                                this);

                        EnemyDeathAnimatorForce.PlayDeathStateNow(anim, deadHash, layer, lastDeathNormalizedTime);
                    }
                }

                if (sawDeadState && deathStateSeenAt >= 0f && waited - deathStateSeenAt >= deathClipFallbackSeconds)
                    break;

                if (!sawDeadState && waited >= deathStateEnterGraceSeconds)
                    break;

                waited += GameplayWorldPause.DeltaTime;
                yield return null;
            }

            if (!sawDeadState && destroyIfNoAnimatorSeconds > 0f)
                yield return new WaitForSecondsRealtime(destroyIfNoAnimatorSeconds);
        }
        else if (destroyIfNoAnimatorSeconds > 0f)
            yield return new WaitForSecondsRealtime(destroyIfNoAnimatorSeconds);

        yield return EnemyAshDissolveEffect.CoPlayAndDestroy(gameObject);
    }

    static bool TrySetDeathTriggerIfPresent(Animator anim, string triggerName)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
            return false;

        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
            {
                anim.SetTrigger(triggerName);
                return true;
            }
        }

        return false;
    }

    bool TryResolveAnimatorAndLayerForDeath(ref Animator anim, int deathShortNameHash, out int resolvedLayer)
    {
        resolvedLayer = 0;
        if (string.IsNullOrEmpty(deathStateName))
            return false;

        var candidates = new List<Animator>(8);

        if (deathAnimator != null)
            candidates.Add(deathAnimator);

        Animator rootAnim = GetComponent<Animator>();
        if (rootAnim != null && !candidates.Contains(rootAnim))
            candidates.Add(rootAnim);

        foreach (Animator a in GetComponentsInChildren<Animator>(true))
        {
            if (a != null && !candidates.Contains(a))
                candidates.Add(a);
        }

        int preferredLayer = Mathf.Clamp(deathAnimatorLayer, 0, int.MaxValue);

        foreach (Animator candidate in candidates)
        {
            if (candidate == null || candidate.runtimeAnimatorController == null)
                continue;

            int maxLayer = candidate.layerCount;
            if (maxLayer <= 0)
                continue;

            int pref = Mathf.Clamp(preferredLayer, 0, maxLayer - 1);
            if (candidate.HasState(pref, deathShortNameHash))
            {
                anim = candidate;
                resolvedLayer = pref;
                return true;
            }

            for (int i = 0; i < maxLayer; i++)
            {
                if (candidate.HasState(i, deathShortNameHash))
                {
                    anim = candidate;
                    resolvedLayer = i;
                    return true;
                }
            }
        }

        anim = deathAnimator ?? this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (anim != null && anim.layerCount > 0)
            resolvedLayer = Mathf.Clamp(preferredLayer, 0, anim.layerCount - 1);
        return false;
    }

    /// <summary>プレイヤー剣からダメージが入った直後に呼ぶ。</summary>
    public void TryBeginFromPlayerSwordHit()
    {
        if (limitHitStuns && CanReceivePlayerHitStun && !IsDead && !StunSuppressed)
        {
            float now = CombatPresentationClock.Now;
            if (now < _hitStunImmuneUntilClock)
                return;

            if (now - _lastHitStunClock > hitStunChainResetSeconds)
                _hitStunChain = 0;

            _lastHitStunClock = now;
            _hitStunChain++;
            if (_hitStunChain >= maxConsecutiveHitStuns)
            {
                // この回はのけぞる。次から hitStunImmunitySeconds 秒はのけぞらない
                _hitStunImmuneUntilClock = now + hitStunImmunitySeconds;
                _hitStunChain = 0;
            }
        }

        TryBeginStun(fallbackStunDurationSeconds);
    }

    /// <summary>プレイヤーのパリィ成功時に呼ぶ。</summary>
    public void TryBeginFromParryStagger() => TryBeginStun(parryStunDurationSeconds);

    /// <summary>外部から任意秒のスタンを強制的に掛ける（壁激突など）。</summary>
    public void TryBeginForcedTimedStun(float seconds)
    {
        if (!isActiveAndEnabled || IsDead)
            return;

        TryBeginStun(Mathf.Max(0.1f, seconds), allowForcedTimedStunIgnoringWeight);
    }

    void TryBeginStun(float fallbackSeconds, bool ignoreWeightGate = false)
    {
        if (!isActiveAndEnabled)
            return;

        if (!ignoreWeightGate && !CanReceivePlayerHitStun)
            return;

        if (IsDead)
            return;

        if (StunSuppressed || HitReactionSuppressed)
            return;

        if (activeStunRoutine != null)
        {
            StopCoroutine(activeStunRoutine);
            activeStunRoutine = null;
        }

        IsStunned = true;
        enteredStunAnimatorState = false;
        activeStunFallbackSeconds = Mathf.Max(0.05f, fallbackSeconds);
        float mult = Mathf.Max(0.25f, stunDurationMultiplier);
        stunRealtimeDeadline = CombatPresentationClock.Now + Mathf.Max(0.2f, safetyMaxStunSeconds * mult);
        RefreshIsStunnedAnimatorBool();

        StunPlayMode mode = TryBeginStunPlayback();
        activeStunRoutine = StartCoroutine(CoStunRoutine(mode));
    }

    /// <summary>
    /// 溜まっている「のけぞり」トリガーを捨てる。凍結中は Animator が止まっているので、
    /// 凍結中に掛け直されたトリガーが解けた瞬間に消費され、被弾モーションが最初から再生されてしまう。
    /// </summary>
    public void ClearPendingStunTrigger()
    {
        if (hitStunAnimator == null || !hitStunAnimator.isActiveAndEnabled || hitStunAnimator.runtimeAnimatorController == null)
            return;
        if (!string.IsNullOrEmpty(stunTriggerName) && HasAnimatorTrigger(hitStunAnimator, stunTriggerName))
            hitStunAnimator.ResetTrigger(stunTriggerName);
    }

    public void CancelStunImmediately()
    {
        IsStunned = false;
        activeStunFallbackSeconds = -1f;
        RefreshIsStunnedAnimatorBool();
        enteredStunAnimatorState = false;
        if (activeStunRoutine != null)
        {
            StopCoroutine(activeStunRoutine);
            activeStunRoutine = null;
        }
    }

    /// <summary>
    /// プレイヤーの剣ヒットで少し後ろへ押す。
    /// <paramref name="comboStageIndex"/> が 2（3 段目フィニッシュ）のときだけ、
    /// 強めの距離・時間・減速カーブを使う。-1 なら従来どおりの通常ノックバック。
    /// </summary>
    public void TryApplyPlayerSwordKnockback(Vector3 attackerPosition, int comboStageIndex = -1)
    {
        if (!enablePlayerSwordKnockback || IsDead || weight > maxKnockbackWeight || HitReactionSuppressed)
            return;

        Vector3 direction = transform.position - attackerPosition;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            direction = -transform.forward;
        direction.Normalize();

        bool finisher = useFinisherKnockbackOverride && comboStageIndex >= 2;
        float distance = finisher ? finisherKnockbackDistance : playerSwordKnockbackDistance;
        float duration = finisher ? finisherKnockbackDuration : playerSwordKnockbackDuration;
        float decel = finisher ? Mathf.Max(1f, finisherKnockbackDecel) : 1f;

        if (activeKnockbackRoutine != null)
            StopCoroutine(activeKnockbackRoutine);
        activeKnockbackRoutine = StartCoroutine(
            CoPlayerSwordKnockback(direction, distance, duration, decel, finisher));
    }

    /// <summary>
    /// プレイヤーの魔法の弾で、弾の向きへ押す（のけぞり）。剣の押し戻しと同じ仕組み（押されて、踏ん張って止まる）。
    /// 剣で押せる敵（enablePlayerSwordKnockback）だけ・重すぎる敵は押さない。
    /// 小さな押し（連射の 1 発）は、前の押しの最中なら重ねない ―― 足音が毎発鳴って騒がしくなるのを防ぐ。
    /// </summary>
    public void TryApplyPlayerMagicKnockback(Vector3 pushDirection, float distance, float duration)
    {
        if (!enablePlayerSwordKnockback || IsDead || weight > maxKnockbackWeight || distance <= 0.001f || HitReactionSuppressed)
            return;
        if (distance < 0.2f && activeKnockbackRoutine != null)
            return;

        Vector3 direction = pushDirection;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            direction = -transform.forward;
        direction.Normalize();

        if (activeKnockbackRoutine != null)
            StopCoroutine(activeKnockbackRoutine);
        activeKnockbackRoutine = StartCoroutine(
            CoPlayerSwordKnockback(direction, distance, Mathf.Max(0.04f, duration), 1.6f, false));
    }

    void CancelKnockbackImmediately()
    {
        if (activeKnockbackRoutine == null)
            return;
        StopCoroutine(activeKnockbackRoutine);
        activeKnockbackRoutine = null;
    }

    IEnumerator CoPlayerSwordKnockback(
        Vector3 direction,
        float totalDistance,
        float totalDuration,
        float decelPower,
        bool finisher)
    {
        float duration = Mathf.Max(0.01f, totalDuration);
        float distance = Mathf.Max(0f, totalDistance);
        float power = Mathf.Max(1f, decelPower);
        float elapsed = 0f;
        float easedPrev = 0f;
        float traveled = 0f;
        NavMeshAgent agent = GetComponent<NavMeshAgent>();

        SurfaceImpactStrength braceStrength = finisher
            ? SurfaceImpactStrength.Heavy
            : SurfaceImpactStrength.Normal;

        // 押され始めの一発目。ここで足元が鳴ると「踏ん張り始めた」瞬間になる。
        TryPlayBraceSurfaceImpact(braceStrength);
        float nextBraceAt = Mathf.Max(0.05f, braceSurfaceImpactStrideMeters);

        while (elapsed < duration && distance > 0f && !IsDead)
        {
            float dt = Time.deltaTime;
            elapsed += dt;

            // 出だしが速く、終わりへ向かって急に減速する（＝踏ん張って止まる）。
            // power = 1 なら従来どおりの等速。
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - Mathf.Pow(1f - t, power);
            float step = (eased - easedPrev) * distance;
            easedPrev = eased;

            if (step <= 0.0001f)
            {
                yield return null;
                continue;
            }

            Vector3 origin = transform.position + Vector3.up * 0.5f;
            float probeRadius = agent != null ? Mathf.Max(0.25f, agent.radius) : 0.25f;
            if (Physics.SphereCast(origin, probeRadius, direction, out RaycastHit wallHit,
                    step + 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (wallHit.collider.GetComponentInParent<Health>() == null
                    && !wallHit.collider.CompareTag("Player")
                    && !wallHit.collider.CompareTag("Enemy"))
                {
                    // 壁で止まった＝完全に踏ん張った。その瞬間の足元を鳴らす。
                    TryPlayBraceSurfaceImpact(braceStrength);
                    break;
                }
            }

            Vector3 next = transform.position + direction * step;
            float agentRadius = agent != null ? agent.radius : 0.5f;
            if (DungeonCombatRoomContainment.HasActiveRoom)
                next = DungeonCombatRoomContainment.ClampPosition(next, agentRadius);

            // ナビメッシュ境界（＝壁の裏）へワープすると壁を貫通する。
            // 現在地から next までの直線がナビメッシュの縁を越えるなら、その手前で止める。
            bool stopAtNavEdge = false;
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh
                && NavMesh.Raycast(transform.position, next, out NavMeshHit navEdgeHit, agent.areaMask))
            {
                next = navEdgeHit.position - direction * Mathf.Min(step, 0.05f);
                stopAtNavEdge = true;
            }

            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
            {
                if (!TryResolveKnockbackWarpPosition(agent, next, agentRadius, out Vector3 warpPos))
                    break;

                agent.Warp(warpPos);
            }
            else
            {
                transform.position = next;
            }

            traveled += step;
            if (traveled >= nextBraceAt)
            {
                TryPlayBraceSurfaceImpact(braceStrength);
                nextBraceAt = traveled + Mathf.Max(0.05f, braceSurfaceImpactStrideMeters);
            }

            if (stopAtNavEdge)
            {
                TryPlayBraceSurfaceImpact(braceStrength);
                break;
            }

            yield return null;
        }

        NavMeshAgent agentAfterKnockback = GetComponent<NavMeshAgent>();
        if (agentAfterKnockback != null)
        {
            NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agentAfterKnockback, 8f, 32f);
            if (DungeonCombatRoomContainment.HasActiveRoom)
            {
                Vector3 clamped = DungeonCombatRoomContainment.ClampPosition(
                    agentAfterKnockback.transform.position,
                    agentAfterKnockback.radius);
                if ((clamped - agentAfterKnockback.transform.position).sqrMagnitude > 0.0001f)
                {
                    agentAfterKnockback.Warp(clamped);
                    agentAfterKnockback.velocity = Vector3.zero;
                }
            }
        }

        activeKnockbackRoutine = null;
    }

    /// <summary>
    /// 足元の床へ下向き Raycast して、その材質のヒット SE / 土煙を出す。
    /// 押されている最中に鳴らすことで「踏ん張って擦っている」感を作る。
    /// 材質判定・レイヤー除外・連発の抑制は SurfaceImpactSystem 側に任せる。
    /// </summary>
    void TryPlayBraceSurfaceImpact(SurfaceImpactStrength strength)
    {
        if (!enableBraceSurfaceImpact)
            return;

        Vector3 origin = transform.position + Vector3.up * Mathf.Max(0.05f, braceGroundProbeHeight);
        if (!Physics.Raycast(
                origin,
                Vector3.down,
                out RaycastHit hit,
                Mathf.Max(0.1f, braceGroundProbeDistance),
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return;

        // 自分の当たり判定を拾うと床ではなく体で鳴ってしまう。
        if (hit.collider == null || hit.collider.transform.root == transform.root)
            return;

        SurfaceImpactSystem.TryPlayBraceAtHit(hit, strength, transform.root);
    }

    bool TryResolveKnockbackWarpPosition(NavMeshAgent agent, Vector3 target, float agentRadius, out Vector3 warpPos)
    {
        warpPos = target;

        if (!NavMesh.SamplePosition(target, out NavMeshHit hit, playerSwordKnockbackNavSampleRadius, agent.areaMask)
            && !NavMesh.SamplePosition(target, out hit, 0.35f, agent.areaMask))
        {
            return false;
        }

        warpPos = hit.position;
        if (DungeonCombatRoomContainment.HasActiveRoom
            && !DungeonCombatRoomContainment.IsInsideAnyRoomXZ(warpPos, agentRadius))
        {
            if (!NavMesh.SamplePosition(target, out hit, 0.35f, agent.areaMask))
                return false;

            warpPos = hit.position;
        }

        if (DungeonCombatRoomContainment.HasActiveRoom)
            warpPos = DungeonCombatRoomContainment.ClampPosition(warpPos, agentRadius);

        return true;
    }

    float ScaledFallbackSeconds()
    {
        float baseSeconds = activeStunFallbackSeconds > 0f
            ? activeStunFallbackSeconds
            : fallbackStunDurationSeconds;
        return Mathf.Max(0.05f, baseSeconds * Mathf.Max(0.25f, stunDurationMultiplier));
    }

    StunPlayMode TryBeginStunPlayback()
    {
        if (hitStunAnimator == null || !hitStunAnimator.isActiveAndEnabled)
            return StunPlayMode.TimerOnly;

        if (!string.IsNullOrEmpty(stunStateName))
        {
            int hash = Animator.StringToHash(stunStateName);
            if (hitStunAnimator.layerCount > hitStunAnimatorLayer && hitStunAnimator.HasState(hitStunAnimatorLayer, hash))
            {
                hitStunAnimator.Play(hash, hitStunAnimatorLayer, Mathf.Clamp(stunStartNormalized, 0f, 0.9f));
                return StunPlayMode.NamedState;
            }
        }

        if (!string.IsNullOrEmpty(stunTriggerName) && HasAnimatorTrigger(hitStunAnimator, stunTriggerName))
        {
            hitStunAnimator.ResetTrigger(stunTriggerName);
            hitStunAnimator.SetTrigger(stunTriggerName);
            return StunPlayMode.TriggerWithoutTrackedState;
        }

        return StunPlayMode.TimerOnly;
    }

    static bool HasAnimatorTrigger(Animator anim, string triggerName)
    {
        if (anim == null || string.IsNullOrEmpty(triggerName))
            return false;
        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
                return true;
        }
        return false;
    }

    IEnumerator CoStunRoutine(StunPlayMode mode)
    {
        if (mode == StunPlayMode.TimerOnly)
        {
            yield return CombatPresentationClock.WaitSeconds(ScaledFallbackSeconds());
            EndStun();
            yield break;
        }

        if (mode == StunPlayMode.TriggerWithoutTrackedState)
        {
            yield return CombatPresentationClock.WaitSeconds(ScaledFallbackSeconds());
            EndStun();
            yield break;
        }

        float stunClockStart = CombatPresentationClock.Now;
        yield return null;

        float clipSeconds = Mathf.Max(0.05f, fallbackStunDurationSeconds);
        float settleUntil = stunClockStart + 0.25f;
        while (CombatPresentationClock.Now < settleUntil && CombatPresentationClock.Now < stunRealtimeDeadline)
        {
            if (hitStunAnimator != null && hitStunAnimator.isActiveAndEnabled && hitStunAnimator.layerCount > hitStunAnimatorLayer)
            {
                AnimatorStateInfo s0 = hitStunAnimator.GetCurrentAnimatorStateInfo(hitStunAnimatorLayer);
                if (s0.IsName(stunStateName) && s0.length > 0.01f)
                {
                    clipSeconds = s0.length / Mathf.Max(0.01f, Mathf.Abs(s0.speed));
                    break;
                }
            }

            yield return null;
        }

        float animMissingFallbackEnd = stunClockStart + ScaledFallbackSeconds();
        float safetyEnd = stunClockStart + clipSeconds + 0.1f;

        enteredStunAnimatorState = false;

        while (IsStunned && CombatPresentationClock.Now < stunRealtimeDeadline)
        {
            if (hitStunAnimator == null || !hitStunAnimator.isActiveAndEnabled)
                break;

            bool inStun = IsInConfiguredStunState();
            if (inStun)
            {
                enteredStunAnimatorState = true;
                if (hitStunAnimator.layerCount > hitStunAnimatorLayer)
                {
                    AnimatorStateInfo cur = hitStunAnimator.GetCurrentAnimatorStateInfo(hitStunAnimatorLayer);
                    if (cur.IsName(stunStateName)
                        && cur.normalizedTime >= 0.99f
                        && !hitStunAnimator.IsInTransition(hitStunAnimatorLayer))
                    {
                        yield return null;
                        if (!IsInConfiguredStunState())
                            break;
                    }
                }
            }
            else if (enteredStunAnimatorState)
            {
                break;
            }
            else if (CombatPresentationClock.Now >= animMissingFallbackEnd)
            {
                break;
            }

            if (enteredStunAnimatorState && CombatPresentationClock.Now >= safetyEnd)
                break;

            yield return null;
        }

        EndStun();
    }

    bool IsInConfiguredStunState()
    {
        if (hitStunAnimator == null || !hitStunAnimator.isActiveAndEnabled || string.IsNullOrEmpty(stunStateName))
            return false;
        if (hitStunAnimator.layerCount <= hitStunAnimatorLayer)
            return false;

        AnimatorStateInfo cur = hitStunAnimator.GetCurrentAnimatorStateInfo(hitStunAnimatorLayer);
        if (cur.IsName(stunStateName))
            return true;
        if (hitStunAnimator.IsInTransition(hitStunAnimatorLayer))
        {
            AnimatorStateInfo next = hitStunAnimator.GetNextAnimatorStateInfo(hitStunAnimatorLayer);
            if (next.IsName(stunStateName))
                return true;
        }
        return false;
    }

    void EndStun()
    {
        if (!IsStunned)
            return;
        CancelStunImmediately();
    }

    void RefreshIsStunnedAnimatorBool()
    {
        if (!syncIsStunnedBoolToAnimator || hitStunAnimator == null || !hitStunAnimator.isActiveAndEnabled || hitStunAnimator.runtimeAnimatorController == null)
            return;
        if (string.IsNullOrEmpty(isStunnedAnimatorBoolParameter))
            return;
        foreach (AnimatorControllerParameter p in hitStunAnimator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Bool && p.name == isStunnedAnimatorBoolParameter)
            {
                hitStunAnimator.SetBool(isStunnedAnimatorBoolParameter, IsStunned);
                return;
            }
        }
    }
}
