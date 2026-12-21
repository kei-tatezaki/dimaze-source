using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.InputSystem;

/// <summary>
/// 左クリックで攻撃アニメを再生し、指定時間だけ当たり判定を有効にする。
/// 1〜3段コンボ: トリガー／ステート名を段ごとに設定（2・3段目が空なら1段目と同じ名前を使う）。
/// </summary>
[DefaultExecutionOrder(-40)]
public partial class SimpleSwordAttack : MonoBehaviour
{
    public static event System.Action GlobalAttackStarted;
    public static event System.Action<Collider> GlobalSwordHit;

    /// <summary>
    /// 単発武器（弓・杖）の攻撃モーションが始まった。引数は装備中の武器データ。
    /// これらの武器は近接ヒット判定を出さないので、実際の攻撃はこのイベントを受けた側が担当する。
    /// 入力・クールダウン・スタミナ・回避ロックは SimpleSwordAttack 側で完結しているため、
    /// 購読側は「いつ撃つか」と「何を撃つか」だけを考えればよい。
    /// </summary>
    public static event System.Action<ItemData> SingleWeaponAttackStarted;

    public static bool IsAttackMotionActive { get; private set; }

    [SerializeField] Animator animator;
    [SerializeField] string attackTriggerName = "Attack";
    [SerializeField] string attackStateName = "Attack";
    [SerializeField] Collider swordHitbox;
    [SerializeField] InputActionReference attackAction;
    [SerializeField] bool allowMouseFallback = true;
    [SerializeField, Min(0f)] float damagePerHit = 10f;
    [SerializeField] bool useUnitStatsAttackPower = true;
    [SerializeField] float attackPowerMultiplier = 1f;
    [Tooltip("素手（武器未装備）のダメージ倍率。攻撃力は素の値がそのまま乗るので、"
        + "ここを 1 のままにすると『拳が武器の 2/3』になり、初期装備の剣を配る意味が消える。")]
    [SerializeField, Range(0.05f, 1f)] float unarmedAttackPowerMultiplier = 0.3f;
    float equipmentAttackPowerMultiplier = 1f;
    [SerializeField] float attackCooldownSeconds = 0.55f;
    [SerializeField] float hitboxEnableDelay = 0.08f;
    [SerializeField] float hitboxEnableDuration = 0.22f;
    [SerializeField] string attackStateTag = "Attack";
    [SerializeField] int attackAnimatorLayer = 0;
    [SerializeField] bool preferDirectCrossFade = false;
    [SerializeField, Min(0f)] float directCrossFadeSeconds = 0.04f;
    [Tooltip("前の段から繋がずに、ためた段をいきなり出すときのブレンド時間。スキルの後や棒立ちから3段目が出る場合に使う。")]
    [SerializeField, Min(0f)] float carriedStageCrossFadeSeconds = 0.04f;
    [SerializeField] float attackStateEnterTimeout = 0.18f;
    [Tooltip("各段の攻撃（1〜3段目）で、この秒数が経過するまでコンボの打ち切りを受け付けず、攻撃モーションの解除も遅延する。")]
    [SerializeField, Min(0f)] float minAttackLockSeconds = 0.5f;
    [Tooltip("攻撃モーション判定が外れないときの安全解除（実時間秒）。")]
    [SerializeField, Min(0.5f)] float maxAttackMotionActiveSeconds = 2.6f;

    [Header("コンボ（2・3段目）")]
    [Tooltip("前段のモーションが終わってから、この秒以内に次入力で 2→3 段へ進む。0 以下で毎回 1 段目から。")]
    [SerializeField] float comboChainWindowSeconds = 0.75f;
    [Tooltip("コンボ有効時、1→2 段目へ繋ぐ正規化時間しきい値。")]
    [SerializeField, Range(0f, 1f)] float comboCancelAfterNormalizedTime = 0.5f;
    [Tooltip("2→3 段目へ繋ぐ正規化時間しきい値（大きいほど 3 段目が遅く出る）。")]
    [SerializeField, Range(0f, 1f)] float combo3ChainAfterNormalizedTime = 0.68f;
    [Tooltip("2・3段目を開始したときのクールダウン。0 以下なら attackCooldownSeconds と同じ。")]
    [SerializeField] float comboFollowupCooldownSeconds = 0.35f;
    [Tooltip("空なら 1 段目と同じトリガー名を使う。")]
    [SerializeField] string attackTrigger2Name = "";
    [SerializeField] string attackTrigger3Name = "";
    [Tooltip("CrossFade / コンボ中断の Play 用。空なら Attack2 トリガー名と同じ名前のステートを使う（空のまま 1 段目名に落ちると二段目が同じ Attack の巻き戻しになる）。")]
    [SerializeField] string attack2StateName = "";
    [SerializeField] string attack3StateName = "";
    [Tooltip("0 のとき 1 段目と同じ遅延／持続を使う。")]
    [SerializeField, Min(0f)] float hitboxEnableDelayCombo2;
    [SerializeField, Min(0f)] float hitboxEnableDurationCombo2;
    [SerializeField, Min(0f)] float hitboxEnableDelayCombo3;
    [SerializeField, Min(0f)] float hitboxEnableDurationCombo3;

    [Header("剣の音（空振り／ヒット）")]
    [SerializeField] PlayerSwordMissSfx missSfx = new PlayerSwordMissSfx();
    [SerializeField] PlayerSwordHitSfx hitSfx = new PlayerSwordHitSfx();
    [Header("素手の音（ヒット）")]
    [SerializeField] PlayerPunchHitSfx punchHitSfx = new PlayerPunchHitSfx();

    [Tooltip("攻撃がブロック中でも、この秒数（実時間）は入力を覚えておき、ロック解除後に自動で出す。Time.timeScale が下がっても壁時計で効く。")]
    [SerializeField, Min(0f)] float attackInputBufferSeconds = 0.28f;
    [Tooltip("ON のとき、攻撃ボタンを押し続けていればコンボ窓内で 2→3 段へ自動で進む（離してタップし直さなくてよい）。")]
    [SerializeField] bool allowThreeHitComboWhileAttackButtonHeld = true;

    [Header("当たり判定（アニメ正規化時間）")]
    [Tooltip("ON: 実時間ではなく各段ステートの normalizedTime でヒット窓を開く（Animator Speed 2 などとズレない）。")]
    [SerializeField] bool useNormalizedHitboxWindows = true;
    [SerializeField, Range(0f, 1f)] float combo1HitboxNormMin = 0.04f;
    [SerializeField, Range(0f, 1f)] float combo1HitboxNormMax = 0.88f;
    [SerializeField, Range(0f, 1f)] float combo2HitboxNormMin = 0f;
    [SerializeField, Range(0f, 1f)] float combo2HitboxNormMax = 0.88f;
    [Tooltip("OverlapBox / CapsuleSweep の余白（m）。薄い剣メッシュのすり抜け防止。範囲判定 ON のときは未使用。")]
    [SerializeField, Min(0f)] float hitboxOverlapPadding = 0.14f;
    [SerializeField, Min(0f)] float hitboxSweepMinDistance = 0.004f;

    [Header("範囲攻撃判定（武器の間合い・前方ボックス）")]
    [Tooltip("ON: 剣コライダーではなく、プレイヤー前方のボックス範囲に敵がいれば命中させる。")]
    [SerializeField] bool useRangeBasedMeleeHit = true;
    [Tooltip("素手（武器未装備）の攻撃距離＝ボックスの前方奥行き（m）。")]
    [SerializeField, Min(0.1f)] float unarmedAttackRange = 0.75f;
    [Tooltip("素手（武器未装備）のボックス横幅（m）。")]
    [SerializeField, Min(0.1f)] float unarmedAttackWidth = 0.9f;
    [Tooltip("素手1ヒットあたりのダウンポイント。")]
    [SerializeField, Min(0f)] float unarmedDownPoint = 12f;
    [Tooltip("武器装備時、ItemData の attackRange が 0 のときに使う既定の攻撃距離（m）。")]
    [SerializeField, Min(0.1f)] float defaultAttackRange = 2f;
    [Tooltip("武器装備時、ItemData の attackWidth が 0 のときに使う既定のボックス横幅（m）。")]
    [SerializeField, Min(0.1f)] float defaultAttackWidth = 2f;
    [Tooltip("攻撃ボックスの高さ（m）。")]
    [SerializeField, Min(0.1f)] float attackBoxHeight = 2f;
    [Tooltip("判定ボックスの中心の高さオフセット（プレイヤー原点からの m）。")]
    [SerializeField] float attackOriginHeight = 1f;
    [Tooltip("判定ボックスの手前端の前方オフセット（m）。")]
    [SerializeField] float attackOriginForwardOffset = 0.2f;
    [Tooltip("Scene ビューに攻撃範囲（前方ボックス）を緑のワイヤー枠で表示する。判定が出ている間は色が変わる。")]
    [SerializeField] bool drawAttackRangeGizmo = true;
    [Tooltip("Game ビュー（実際の画面）にも攻撃範囲を緑のワイヤー枠で表示する。LineRenderer で実描画するのでビルドでも見える。")]
    [SerializeField] bool showAttackRangeInGameView = true;
    [Tooltip("Game ビュー表示の枠線の太さ（m）。")]
    [SerializeField, Min(0.005f)] float attackRangeLineWidth = 0.04f;

    [Header("3 段目フィニッシュ")]
    [Tooltip("3 段目のモーションが終わるまで、コンボで次の入力を受け付けない（最後まで再生）。")]
    [SerializeField] bool holdFinisherUntilAttackAnimEnds = true;
    [Tooltip("3 段目: ステート正規化時間がこの範囲のときだけダメージ判定。")]
    [SerializeField, Range(0f, 1f)] float finisherDamageHitboxNormMin = 0.62f;
    [SerializeField, Range(0f, 1f)] float finisherDamageHitboxNormMax = 0.95f;
    [Tooltip("素手の3段目だけに使う窓。跳んでから落ちて殴るので、剣と打撃の位置が違う。負の値なら剣と同じ窓を使う。")]
    [SerializeField, Range(-1f, 1f)] float unarmedFinisherHitboxNormMin = 0.55f;
    [SerializeField, Range(-1f, 1f)] float unarmedFinisherHitboxNormMax = 0.74f;
    [Tooltip("ON: 敵ノックバック（EnemyCombatVitality 側で ON になっている敵のみ）を 3 段目のヒットだけに限定する。")]
    [SerializeField] bool knockbackOnlyOnFinisherStage = true;

    [Header("ヒットストップ（ダメージ成立時）")]
    [FormerlySerializedAs("enableFinisherHitStop")]
    [SerializeField] bool enableHitStopOnDamage = true;
    [SerializeField, Range(0.01f, 1f)] float hitStopTimeScale = 0.1f;
    [SerializeField, Min(0f)] float hitStopDurationUnscaled = 0.06f;
    [SerializeField, Min(0f)] float finisherHitStopDurationUnscaled = 0.07f;

    [Header("3 段目ヒット演出")]
    [Tooltip("3段目ヒット時に生成するエフェクトPrefab。ここにVFX prefabをドラッグ。")]
    public GameObject finisherHitEffectPrefab;
    [SerializeField] Vector3 finisherHitEffectEulerOffset;
    [SerializeField, Min(0f)] float finisherHitEffectScale = 1f;
    [SerializeField, Min(0f)] float finisherHitEffectLifetimeSeconds = 1.5f;

    [Header("血 VFX（Free Blood VFX 等）")]
    [Tooltip("剣ヒット成立時、当たり位置へ生成。Particles/Once の Directional 系を推奨。")]
    [SerializeField] GameObject bloodHitEffectPrefab;
    [Tooltip("3段目など強めのヒット用。未設定なら bloodHitEffectPrefab を使う。")]
    [SerializeField] GameObject bloodHitHeavyEffectPrefab;
    [SerializeField] Vector3 bloodHitEffectEulerOffset;
    [SerializeField, Min(0f)] float bloodHitEffectScale = 1f;
    [SerializeField, Min(0f)] float bloodHitEffectLifetimeSeconds = 4f;
    [Tooltip("当たり面から少し浮かせて Z-fighting を防ぐ（m）。")]
    [SerializeField, Min(0f)] float bloodHitSurfaceOffset = 0.03f;

    [Header("斬撃 VFX（剣の軌道エフェクト）")]
    [Tooltip("攻撃開始時に剣の位置へ生成。FX_Orange_Slash_1 等をセット。")]
    [SerializeField] GameObject swingVfxPrefab;
    [Tooltip("3段目用。未設定なら swingVfxPrefab を使う。")]
    [SerializeField] GameObject swingVfxHeavyPrefab;
    [Tooltip("剣ヒットボックス基準のローカルオフセット（位置）。")]
    [SerializeField] Vector3 swingVfxPositionOffset;
    [Tooltip("剣ヒットボックス基準のオイラー角オフセット（向き）。")]
    [SerializeField] Vector3 swingVfxEulerOffset = new Vector3(0f, 90f, 0f);
    [Tooltip("パーティクルを止めるまでの秒数（攻撃アニメの長さに合わせる）。")]
    [SerializeField, Min(0.05f)] float swingVfxLifetimeSeconds = 0.35f;
    [Tooltip("ON: 生成した VFX を剣にペアレントして追従させる。OFF: 生成位置に固定。")]
    [SerializeField] bool swingVfxFollowSword = true;

    [Header("剣残像（吸収と同方式）")]
    [SerializeField] Color swordGhostColor = new(0.45f, 0.82f, 1f, 0.32f);
    [SerializeField, Min(0.01f)] float swordGhostSpawnIntervalUnscaled = 0.07f;
    [SerializeField, Min(0.05f)] float swordGhostLifetimeUnscaled = 0.45f;
    [SerializeField, Range(1, 6)] int maxSwordGhostsPerSwing = 4;
    [Tooltip("残像を出す最小の段（0=1段目）。2 なら3段目だけ。刃のリボンを入れたので既定は 2。")]
    [SerializeField, Range(0, 2)] int ghostMinComboStageIndex = 2;
    [Tooltip("攻撃開始から何秒後に残像生成を始めるか。")]
    [SerializeField, Min(0f)] float trailEnableDelay = 0.05f;
    [Tooltip("攻撃終了から何秒後に残像生成を止めるか。")]
    [SerializeField, Min(0f)] float trailDisableDelay = 0.12f;

    [Header("武器別攻撃クリップ（Animator Override）")]
    [Tooltip("PlayerAnimator の Attack / Attack2 / Attack3 に割り当て済みの元クリップ。Item Data で差し替える基準。")]
    [SerializeField] AnimationClip baseAttackClip1;
    [SerializeField] AnimationClip baseAttackClip2;
    [SerializeField] AnimationClip baseAttackClip3;
    [SerializeField] AnimationClip baseLocomotionIdleClip;
    [SerializeField] AnimationClip baseLocomotionWalkClip;
    [SerializeField] AnimationClip baseLocomotionRunClip;

    [Header("素手の落下攻撃（2026-11-16）")]
    [Tooltip("素手・ナックルの時、落下攻撃（PlungeAir / PlungeGround）のモーションをこの拳のクリップに差し替える。空なら土台のまま（剣のモーション）")]
    [SerializeField] AnimationClip bareHandPlungeAirClip;
    [SerializeField] AnimationClip bareHandPlungeLandClip;
    /// <summary>false で前の動き（素手でも剣の落下攻撃モーション）。</summary>
    public static bool UseFistPlungeClips = true;
    bool _fistPlungeOverride;

    RuntimeAnimatorController _baseAnimatorController;
    AnimatorOverrideController _runtimeWeaponOverride;
    List<KeyValuePair<AnimationClip, AnimationClip>> _clipOverrideScratch;
    /// <summary>
    /// 単発武器（コンボなし・近接ヒット判定なし）。弓と杖がこれ。
    /// attackClip1 の1モーションだけを再生し、ヒット窓の当たり判定・剣閃・スイング VFX は出さない。
    /// </summary>
    bool _singleAttackWeapon;

    /// <summary>
    /// 唱えを上半身レイヤーに逃がす武器（＝杖）。単発武器のうち、これだけが特別扱い。
    ///
    /// Base Layer の Attack ステートを一切踏まない。踏むと <see cref="IsAnimatorInAttackState"/> が
    /// 真になり、<see cref="IsGroundedMeleeLocomotionLocked"/> で足が止まってしまう ――
    /// 「歩きながら撃てる」という杖の取り柄の真逆になる。
    /// 実際の唱えモーション再生は PlayerStaffCastMotion（StaffCast レイヤー）の担当。
    /// </summary>
    bool _upperBodyCastWeapon;

    /// <summary>近接武器を装備中（剣・斧など）。杖と弓は false。</summary>
    bool _meleeWeaponEquipped;

    /// <summary>いま装備している武器データ。未装備（素手）なら null。</summary>
    ItemData _equippedWeaponData;
    float _equippedWeaponAttackAnimSpeed = 1f;
    const float BaseAnimatorSpeed = 1f;
    bool _usingBasePunchAttacks = true;

    /// <summary>
    /// 殴りモーションで攻撃しているか（素手 or ナックル）。
    /// 見た目・音・3段目の判定窓はこちらで分ける。
    /// 素手のダメージ減衰だけは「武器を持っていない」<see cref="_usingBasePunchAttacks"/> で見る
    /// （ナックルまで弱くなるため）。
    /// </summary>
    bool _usingPunchMotions = true;
    float _weaponAttackRange;
    float _weaponAttackWidth;
    float _equippedDownPoint;

    LineRenderer _rangeLine;
    Material _rangeLineMaterial;
    readonly Vector3[] _rangeLinePoints = new Vector3[16];

    float cooldownTimer;
    float hitboxTimer;
    float hitboxOffAt;
    float attackEnterDeadline;
    float attackLockUntil;
    bool waitingToEnableHitbox;
    bool hitboxActive;
    bool attackRequested;
    bool attackStateEntered;
    bool trailActive;
    float trailDisableAt;
    readonly List<MeshRenderer> weaponGhostSources = new();
    Coroutine swingGhostRoutine;
    SwordHitboxRelay hitboxRelay;
    IPlayerAttackMovementGate attackMovementGate;
    bool npcCompanionMode;
    bool _companionAttackMotionActive;

    UnitCombatActionGate _combatGate;

    bool AttackMotionActiveNow => npcCompanionMode ? _companionAttackMotionActive : IsAttackMotionActive;

    /// <summary>プレイヤー本体の攻撃モーション中か（仲間用 static フラグは含まない）。</summary>
    public bool IsPlayerAttackMotionActive => !npcCompanionMode && AttackMotionActiveNow;

    /// <summary>攻撃モーション中か（テスト用コンパニオン設定・仲間 NPC を含む）。</summary>
    public bool IsMeleeAttackMotionActive => AttackMotionActiveNow;

    /// <summary>接地中に WASD を止めるロック。Attack ステート再生中のみ。</summary>
    public bool IsGroundedMeleeLocomotionLocked =>
        !_upperBodyCastWeapon && !UsesLayeredWeaponAttack && AttackMotionActiveNow
        && (attackStateEntered ? IsAnimatorInAttackState() : (_lockBeforeAttackStateEntered && attackRequested));

    // 2026-10-10 刀: 待機から出す 1 撃目が前へ出なかった。攻撃はコントローラーの移動のあと（LateUpdate）に始まり、
    // Animator がステートを切り替えるのは次のフレームのアニメ更新。その前の移動で「まだ攻撃ステートに入っていない＝ロックなし」
    // と見なされ、踏み込みがその場で打ち切られていた（2 撃目以降は前の攻撃ステートにいるので起きない）。
    // 入る前の 1〜2 フレームもロック扱いにする（入れなければ attackEnterDeadline で解ける）。最初は刀だけ → 22:48 自分「お願い」で全武器（鉄剣・拳も）
    bool _lockBeforeAttackStateEntered = true;
    public void SetLockBeforeAttackStateEntered(bool on) => _lockBeforeAttackStateEntered = on;

    // ---- 2026-10-10 武器の攻撃を上半身レイヤーで出す（刀）。コントローラーに "WeaponAttack" レイヤーがあれば使う。
    //      脚は移動（待機・歩き・走り）のまま、上半身だけ振る → 歩きながら攻撃・納刀できる
    const string WeaponAttackLayerName = "WeaponAttack";
    static readonly int WeaponAttackSpeedHash = Animator.StringToHash("WeaponAttackSpeed");
    static readonly int WeaponAttackEmptyHash = Animator.StringToHash("Empty");
    int _defaultAttackAnimatorLayer = -1;
    bool _layeredWeaponAttack;
    [Tooltip("上半身レイヤーで攻撃するとき（刀）、攻撃中の歩きの速さの倍率。")]
    [SerializeField, Range(0f, 1f)] float layeredAttackWalkScale = 0.6f;

    /// <summary>上半身レイヤーで攻撃している（脚は移動のまま）。</summary>
    public bool UsesLayeredWeaponAttack => _layeredWeaponAttack;
    public int AttackAnimatorLayer => Mathf.Clamp(attackAnimatorLayer, 0, animator != null ? Mathf.Max(0, animator.layerCount - 1) : 0);

    void ResolveWeaponAttackLayer()
    {
        if (_defaultAttackAnimatorLayer < 0)
            _defaultAttackAnimatorLayer = attackAnimatorLayer;
        int idx = animator != null && animator.runtimeAnimatorController != null ? animator.GetLayerIndex(WeaponAttackLayerName) : -1;
        _layeredWeaponAttack = idx > 0;
        attackAnimatorLayer = _layeredWeaponAttack ? idx : _defaultAttackAnimatorLayer;
        if (_layeredWeaponAttack)
            animator.SetLayerWeight(idx, 1f);
        OptionalPlayerCombatBridge.AttackWalkScale = _layeredWeaponAttack ? layeredAttackWalkScale : 1f;
    }

    /// <summary>上半身レイヤーを空に戻す（振りを途中で畳んだとき。脚のレイヤーは移動のまま）。</summary>
    void ReturnWeaponAttackLayerToEmpty(float fade)
    {
        if (!_layeredWeaponAttack || animator == null || !animator.isActiveAndEnabled)
            return;
        int layer = AttackAnimatorLayer;
        if (animator.HasState(layer, WeaponAttackEmptyHash))
            animator.CrossFadeInFixedTime(WeaponAttackEmptyHash, fade, layer);
    }
    bool _suppressLayerEmptyOnForceEnd;

    void SetAttackMotionActiveFlag(bool active)
    {
        if (npcCompanionMode)
            _companionAttackMotionActive = active;
        else
            IsAttackMotionActive = active;
    }

    static bool RegistersPlayerCombatBridge(MonoBehaviour behaviour)
    {
        if (behaviour == null)
            return false;

        if (behaviour.CompareTag("Player"))
            return true;

        SimplePlayerController mover = behaviour.GetComponentOrNull<SimplePlayerController>()
            ?? behaviour.GetComponentInParent<SimplePlayerController>();
        return mover != null && mover.enabled;
    }
    UnitStats unitStats;
    PlayerCombatDamageVariance damageVariance;
    Health playerHealth;
    PlayerLocomotionStamina locomotionStamina;

    /// <summary>現在のコンボ段（0=1段目…2=3段目）。ダメージ％ロール用。</summary>
    public int ActiveComboStageIndex =>
        IsClawRushSwing ? ClawRushFeedbackStage
        : activeComboStageIndex >= 0 ? activeComboStageIndex : 0;

    /// <summary>素手パンチ攻撃モーションを使用中か（武器未装備）。</summary>
    public bool IsUsingUnarmedPunchAttacks => _usingPunchMotions;

    /// <summary>本当に何も持っていない（素手）。ナックルは false。</summary>
    public bool IsBareHanded => _usingBasePunchAttacks;

    /// <summary>いま装備している武器データ（素手なら null）。読み取り専用。</summary>
    public ItemData EquippedWeaponData => _equippedWeaponData;

    /// <summary>現在段の攻撃ステート正規化時間。前段ステートのときは -1。</summary>
    public float ActiveAttackNormalizedTime => GetAttackNormalizedTimeForComboGate();

    /// <summary>テストシーン用。指定段の素手攻撃を即再生する（コンパニオン設定時向け）。</summary>
    /// <summary>
    /// 武器の演出から段を直接始める（刀の納刀の構え → 居合いなど）。今の振りは打ち切って、指定の段から振る。
    /// </summary>
    public bool TryStartComboStage(int comboStageIndex) => TryFireModelTestAttack(comboStageIndex);

    float _attackAnimHoldScale = 1f;

    /// <summary>
    /// 攻撃モーションの再生速度に掛ける倍率（1 = ふつう）。刀の納刀の構えで、居合いの溜めの姿勢で止めるのに使う。
    /// アニメの速さだけを変える。ロックやコンボ猶予の秒数には掛けない（極小値で割ると猶予が伸びすぎるため）。
    /// 0 = 完全に止める（構え。ほぼ 0 の値だと、構えている間に少しずつ進んで抜刀の動きに入ってしまった）。
    /// </summary>
    public void SetAttackAnimHoldScale(float scale)
    {
        float next = Mathf.Clamp(scale, 0f, 4f);
        // 止めていた所から動かし始めたら、攻撃の長さの上限はそこから数え直す（止めていた時間で即座に切られないように）
        if (_attackAnimHoldScale <= 0f && next > 0f)
            attackMotionActiveSinceUnscaled = Time.unscaledTime;
        _attackAnimHoldScale = next;
    }

    public float AttackAnimHoldScale => _attackAnimHoldScale;

    /// <summary>
    /// 構えなどで攻撃モーションを意図して長く止めている間、毎フレーム呼ぶ。
    /// 攻撃の長さの上限（maxAttackMotionActiveSeconds、詰まり防止の安全装置）で切られないようにする。
    /// </summary>
    public void KeepAttackMotionAlive()
    {
        if (AttackMotionActiveNow)
            attackMotionActiveSinceUnscaled = Time.unscaledTime;
    }

    public bool TryFireModelTestAttack(int comboStageIndex)
    {
        comboStageIndex = Mathf.Clamp(comboStageIndex, 0, 2);
        if (AttackMotionActiveNow || attackRequested)
        {
            _suppressLayerEmptyOnForceEnd = true;   // すぐ次の段を出すので、上半身を空に戻さない
            ForceEndAttackMotion(clearComboDeadline: true);
            _suppressLayerEmptyOnForceEnd = false;
        }

        comboStep = comboStageIndex;
        cooldownTimer = 0f;
        hasBufferedMeleeAttack = false;
        _combatGate?.ForceReset();
        return TryBeginAttackAfterGatePassed(comboStageIndex, forceInterruptFromComboChain: false);
    }
    readonly HashSet<int> hitTargetIdsThisSwing = new HashSet<int>();
    bool hitboxWindowOpenedThisSwing;
    bool swingMissSoundPlayed;
    bool wasHitboxWindowActive;
    readonly Collider[] overlapProbeBuffer = new Collider[24];
    bool hasLastHitboxProbePose;
    Vector3 lastHitboxProbeCenter;
    float lastHitboxProbeRadius;

    int comboStep;
    float comboChainDeadline = float.MaxValue;
    float hitboxEnableDelayThisSwing;
    bool hasBufferedMeleeAttack;
    float meleeAttackBufferExpireUnscaled;
    bool _attackMotionActivePreviousFrame;
    /// <summary>現在再生中の攻撃段（0=1段目…2=3段目）。モーション終了で -1。</summary>
    int activeComboStageIndex = -1;
    bool normalizedHitboxDrive;
    bool hitboxWindowClosedThisSwing;
    float attackMotionActiveSinceUnscaled;
    Coroutine hitStopRoutine;
    float hitStopSavedTimeScale = 1f;
    float hitStopSavedFixedDeltaTime = 0.02f;

    void Awake()
    {
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        attackMovementGate = GetComponent<IPlayerAttackMovementGate>();
        unitStats = GetComponent<UnitStats>();
        damageVariance = this.GetComponentOrNull<PlayerCombatDamageVariance>()
            ?? GetComponentInParent<PlayerCombatDamageVariance>(true);
        if (damageVariance == null)
            damageVariance = gameObject.AddComponent<PlayerCombatDamageVariance>();
        // 武器の剣筋（ItemData.slashArcProfile がある武器だけ出る。2026-10-11）
        if (GetComponent<WeaponSlashArcDriver>() == null)
            gameObject.AddComponent<WeaponSlashArcDriver>();
        // 武器に付く血（ItemData.bloodProfile がある武器だけ。2026-10-11）
        _weaponBlood = this.GetComponentOrNull<WeaponBloodDriver>() ?? gameObject.AddComponent<WeaponBloodDriver>();
        playerHealth = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        locomotionStamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
            ?? GetComponentInParent<PlayerLocomotionStamina>(true);

        _combatGate = UnitCombatActionGate.EnsureOn(transform.root);

        if (swordHitbox == null)
            swordHitbox = TryResolveSwordHitboxFromHierarchy();

        if (swordHitbox != null)
        {
            swordHitbox.enabled = false;
            EnsureKinematicRigidbodyOnHitboxObject(swordHitbox.gameObject);
            hitboxRelay = swordHitbox.GetComponent<SwordHitboxRelay>();
            if (hitboxRelay == null)
                hitboxRelay = swordHitbox.gameObject.AddComponent<SwordHitboxRelay>();
            hitboxRelay.Initialize(this);
        }
        else
        {
            if (!npcCompanionMode)
            {
                Debug.LogWarning(
                    "[SimpleSwordAttack] swordHitbox が未設定で、子からも Trigger Collider を特定できませんでした。攻撃の当たり判定が動きません。",
                    this);
            }
        }

        CacheBaseAnimatorController();
    }

    void OnDestroy()
    {
        CancelHitStop();
        StopSwingGhostRoutine();
        DestroyFollowSayaProxy();
        if (_runtimeWeaponOverride != null)
            Destroy(_runtimeWeaponOverride);
        if (_rangeLineMaterial != null)
            Destroy(_rangeLineMaterial);
    }

    /// <summary>武器ヒットボックスが無い状態へ戻す（素手・装備解除時）。</summary>
    public void ClearWeaponHitbox()
    {
        if (swordHitbox != null)
            swordHitbox.enabled = false;
        swordHitbox = null;
        hitboxRelay = null;
    }

    /// <summary>ItemBox 装備変更時に当たり判定コライダーを差し替える。</summary>
    public void ConfigureWeaponHitbox(Collider hitbox)
    {
        if (hitbox == null)
        {
            ClearWeaponHitbox();
            return;
        }

        swordHitbox = hitbox;
        swordHitbox.isTrigger = true;
        swordHitbox.enabled = false;
        EnsureKinematicRigidbodyOnHitboxObject(swordHitbox.gameObject);

        hitboxRelay = swordHitbox.GetComponent<SwordHitboxRelay>();
        if (hitboxRelay == null)
            hitboxRelay = swordHitbox.gameObject.AddComponent<SwordHitboxRelay>();
        hitboxRelay.Initialize(this);
    }

    /// <summary>武器が動的生成された後に PlayerEquipmentSync から呼ぶ。</summary>
    public void ConfigureWeaponGhostSources(GameObject weaponRoot)
    {
        weaponGhostSources.Clear();
        if (weaponRoot == null)
            return;

        foreach (MeshRenderer renderer in weaponRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null || !renderer.enabled)
                continue;

            string objectName = renderer.gameObject.name ?? string.Empty;
            if (objectName.IndexOf("Trail", System.StringComparison.OrdinalIgnoreCase) >= 0)
                continue;

            MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
                continue;

            weaponGhostSources.Add(renderer);
        }
    }

    public void SetEquipmentAttackPowerMultiplier(float multiplier)
    {
        equipmentAttackPowerMultiplier = Mathf.Max(0f, multiplier);
    }

    /// <summary>
    /// 今の一振りのアニメ速度。武器固有の速さ × 一時バフ（バーサーク等）。
    ///
    /// ここは <see cref="SyncWeaponAttackAnimatorSpeed"/> と
    /// <c>attackLockUntil</c> の割り算の両方から読まれる。
    /// 片方だけに掛けるとロックがモーションより長く残るので、必ずここに集約すること。
    /// </summary>
    float ResolveActiveAttackAnimSpeed() =>
        Mathf.Max(0.1f, _equippedWeaponAttackAnimSpeed * ResolveTemporaryAttackSpeedMultiplier());

    PlayerTemporaryAttackSpeedController _attackSpeedBuff;
    bool _attackSpeedBuffResolved;

    /// <summary>一時的な近接攻撃速度バフの倍率。無ければ 1。</summary>
    float ResolveTemporaryAttackSpeedMultiplier()
    {
        if (!_attackSpeedBuffResolved)
        {
            _attackSpeedBuffResolved = true;
            _attackSpeedBuff = this.GetComponentOrNull<PlayerTemporaryAttackSpeedController>()
                ?? GetComponentInParent<PlayerTemporaryAttackSpeedController>();
        }

        return _attackSpeedBuff != null ? _attackSpeedBuff.CurrentMultiplier : 1f;
    }

    PlayerKnockbackController _knockbackForAnimSpeed;
    bool _knockbackForAnimSpeedResolved;

    /// <summary>ダウン中の起き上がりスロー倍率。ノックバック制御が無ければ 1。</summary>
    float ResolveKnockbackAnimatorSpeedScale()
    {
        if (!_knockbackForAnimSpeedResolved)
        {
            _knockbackForAnimSpeedResolved = true;
            _knockbackForAnimSpeed = this.GetComponentOrNull<PlayerKnockbackController>()
                ?? GetComponentInParent<PlayerKnockbackController>();
        }

        return _knockbackForAnimSpeed != null ? _knockbackForAnimSpeed.AnimatorSpeedScale : 1f;
    }

    void SyncWeaponAttackAnimatorSpeed()
    {
        if (animator == null)
            return;

        // 近接なら素手も含める。弓・杖（_singleAttackWeapon / _upperBodyCastWeapon）だけを外す。
        // 素手は _meleeWeaponEquipped が false なので、以前はバフが乗らなかった。
        // バーサークで拳が速くならないのは筋が通らないのでここを広げてある。
        // 弓と杖はそもそもこの攻撃ステートを通らない（杖は StaffCast レイヤーの専用 float）。
        bool meleeMotion = !_singleAttackWeapon && !_upperBodyCastWeapon;

        bool boostAttackState = meleeMotion
            && AttackMotionActiveNow
            && attackStateEntered
            && IsAnimatorInAttackState();

        float desiredSpeed = boostAttackState
            ? BaseAnimatorSpeed * ResolveActiveAttackAnimSpeed() * _attackAnimHoldScale
            : BaseAnimatorSpeed;
        if (_layeredWeaponAttack)
        {
            // 上半身レイヤーだけ速くする（止める）。Animator 全体の速さを変えると脚の歩きまで速く／止まる
            animator.SetFloat(WeaponAttackSpeedHash, boostAttackState ? ResolveActiveAttackAnimSpeed() * _attackAnimHoldScale : 1f);
            desiredSpeed = BaseAnimatorSpeed;
        }

        // ダウン中は PlayerKnockbackController が Animator を遅回しにしている。
        // ここで毎フレーム 1 に戻すと起き上がりスローが即座に潰されるので、掛け合わせる。
        desiredSpeed *= ResolveKnockbackAnimatorSpeedScale();

        if (!Mathf.Approximately(animator.speed, desiredSpeed))
            animator.speed = desiredSpeed;
    }

    /// <summary>ItemBox 装備変更時。攻撃・移動クリップとコンボ挙動を武器データに合わせる。</summary>
    public void ApplyWeaponAttackClips(ItemData weapon)
    {
        // 杖は「殴らない武器」。弓と同じく単発扱いにして近接ヒット判定を出さず、
        // attackClip1 に入れた唱えモーションだけを再生する（命中処理は呪文側の担当）。
        bool nonMeleeWeapon = weapon != null && weapon.IsWeapon
            && (weapon.weaponKind == WeaponKind.Bow || weapon.weaponKind == WeaponKind.Staff);

        _singleAttackWeapon = nonMeleeWeapon;
        _upperBodyCastWeapon = weapon != null && weapon.IsWeapon && weapon.weaponKind == WeaponKind.Staff;
        _meleeWeaponEquipped = weapon != null && weapon.IsWeapon && !nonMeleeWeapon;
        _usingBasePunchAttacks = weapon == null || !weapon.IsWeapon;
        _usingPunchMotions = _usingBasePunchAttacks || weapon.IsPunchWeapon;
        _equippedWeaponData = weapon != null && weapon.IsWeapon ? weapon : null;
        RefreshWeaponComboTiming();   // 武器のデータの攻撃のタイミング（WeaponComboTiming。2026-10-11）

        if (_meleeWeaponEquipped)
        {
            _weaponAttackRange = weapon.attackRange;
            _weaponAttackWidth = weapon.attackWidth;
            _equippedDownPoint = Mathf.Max(0f, weapon.downPoint);
            _equippedWeaponAttackAnimSpeed = weapon.ResolveWeaponAttackAnimSpeed();
        }
        else
        {
            _weaponAttackRange = 0f;
            _weaponAttackWidth = 0f;
            _equippedDownPoint = 0f;
            _equippedWeaponAttackAnimSpeed = 1f;
        }

        if (weapon == null || !weapon.IsWeapon)
        {
            SyncWeaponAttackAnimatorSpeed();
            // 素手: 攻撃は土台（殴り）のまま。落下攻撃だけ拳のモーションに差し替える
            if (WantsFistPlunge(null))
                ApplyWeaponAttackClips(null, null, null, null);
            else
                RestoreBaseAttackAnimatorController();
            return;
        }

        AnimationClip attack1 = weapon.attackClip1;
        AnimationClip attack2 = _singleAttackWeapon ? attack1 : weapon.attackClip2;
        AnimationClip attack3 = _singleAttackWeapon ? attack1 : weapon.attackClip3;
        ApplyWeaponAttackClips(attack1, attack2, attack3, weapon);
    }

    public void ApplyWeaponAttackClips(AnimationClip clip1, AnimationClip clip2, AnimationClip clip3)
    {
        ApplyWeaponAttackClips(clip1, clip2, clip3, null);
    }

    void ApplyWeaponAttackClips(AnimationClip clip1, AnimationClip clip2, AnimationClip clip3, ItemData weapon)
    {
        if (animator == null)
            return;

        CacheBaseAnimatorController();
        if (_baseAnimatorController == null)
            return;

        TryResolveBaseAttackClipsFromController();
        TryResolveBaseLocomotionClipsFromController();

        _fistPlungeOverride = WantsFistPlunge(weapon);
        AnimationClip resolved1 = clip1 != null ? clip1 : baseAttackClip1;
        AnimationClip resolved2 = clip2 != null ? clip2 : baseAttackClip2;
        AnimationClip resolved3 = clip3 != null ? clip3 : baseAttackClip3;
        AnimationClip locoIdle = weapon != null && weapon.weaponKind != WeaponKind.Bow ? weapon.locomotionIdleClip : null;
        AnimationClip locoWalk = weapon != null && weapon.weaponKind != WeaponKind.Bow ? weapon.locomotionWalkClip : null;
        AnimationClip locoRun = weapon != null && weapon.weaponKind != WeaponKind.Bow ? weapon.locomotionRunClip : null;

        if (resolved1 == null && resolved2 == null && resolved3 == null
            && locoIdle == null && locoWalk == null && locoRun == null && !_fistPlungeOverride)
        {
            RestoreBaseAttackAnimatorController();
            return;
        }

        if (!NeedsWeaponClipOverride(resolved1, resolved2, resolved3, locoIdle, locoWalk, locoRun) && !_fistPlungeOverride)
        {
            RestoreBaseAttackAnimatorController();
            return;
        }

        // 武器ごとの土台（刀: 攻撃の抜けを遅くして納刀まで見せる）。同じ状態・同じクリップを持つ複製であること
        RuntimeAnimatorController weaponBase = weapon != null && weapon.attackBaseController != null
            ? weapon.attackBaseController : _baseAnimatorController;
        if (_runtimeWeaponOverride == null)
        {
            _runtimeWeaponOverride = new AnimatorOverrideController(weaponBase)
            {
                name = $"{name}_WeaponAttackOverride"
            };
        }
        else if (_runtimeWeaponOverride.runtimeAnimatorController != weaponBase)
        {
            _runtimeWeaponOverride.runtimeAnimatorController = weaponBase;
        }

        List<KeyValuePair<AnimationClip, AnimationClip>> overrides = GetClipOverrideScratch(_runtimeWeaponOverride);
        for (int i = 0; i < overrides.Count; i++)
        {
            AnimationClip key = overrides[i].Key;
            AnimationClip fist = _fistPlungeOverride ? ResolveFistPlungeClip(key) : null;
            if (fist != null)
            {
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, fist);
                continue;
            }
            if (_fistPlungeOverride && weapon == null)
            {
                // 素手は落下攻撃だけ差し替える。殴り・歩きは土台のまま（baseAttackClip は v2 と別のクリップのことがある）
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, null);
                continue;
            }
            AnimationClip replacement = ResolveReplacementClip(key, resolved1, resolved2, resolved3, locoIdle, locoWalk, locoRun);
            if (replacement != null && replacement != key)
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, replacement);
            else if (replacement == key)
                // 土台と同じクリップ（ナックル＝素手の殴り）: 前の武器の置き換えが残らないように外す
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, null);
        }

        _runtimeWeaponOverride.ApplyOverrides(overrides);
        if (animator.runtimeAnimatorController != _runtimeWeaponOverride)
            animator.runtimeAnimatorController = _runtimeWeaponOverride;
        ResolveWeaponAttackLayer();
    }

    /// <summary>素手かナックルで、拳の落下クリップが入っている時。</summary>
    bool WantsFistPlunge(ItemData weapon)
    {
        if (!UseFistPlungeClips || (bareHandPlungeAirClip == null && bareHandPlungeLandClip == null))
            return false;
        return weapon == null || !weapon.IsWeapon || weapon.weaponKind == WeaponKind.Knuckle;
    }

    /// <summary>土台の落下攻撃のクリップ（名前に plungeAir / plungeLand）なら拳のクリップを返す。</summary>
    AnimationClip ResolveFistPlungeClip(AnimationClip key)
    {
        if (key == null)
            return null;
        string n = key.name;
        if (bareHandPlungeAirClip != null && n.IndexOf("plungeAir", StringComparison.OrdinalIgnoreCase) >= 0)
            return bareHandPlungeAirClip;
        if (bareHandPlungeLandClip != null && n.IndexOf("plungeLand", StringComparison.OrdinalIgnoreCase) >= 0)
            return bareHandPlungeLandClip;
        return null;
    }

    void CacheBaseAnimatorController()
    {
        if (animator == null)
            return;

        RuntimeAnimatorController current = animator.runtimeAnimatorController;
        if (current == null)
            return;

        if (current is AnimatorOverrideController existingOverride)
        {
            if (_runtimeWeaponOverride == null && existingOverride != _runtimeWeaponOverride)
            {
                // プレハブ上の Override は基準コントローラー取得のみに使う
                _baseAnimatorController = existingOverride.runtimeAnimatorController;
                return;
            }

            if (existingOverride == _runtimeWeaponOverride)
            {
                if (_baseAnimatorController == null)
                    _baseAnimatorController = existingOverride.runtimeAnimatorController;
                return;
            }
        }

        if (_baseAnimatorController == null)
            _baseAnimatorController = current;
    }

    void TryResolveBaseAttackClipsFromController()
    {
        if (_baseAnimatorController == null)
            return;
        if (baseAttackClip1 != null && baseAttackClip2 != null && baseAttackClip3 != null)
            return;

        AnimatorOverrideController probe = new AnimatorOverrideController(_baseAnimatorController);
        List<KeyValuePair<AnimationClip, AnimationClip>> pairs = GetClipOverrideScratch(probe);
        for (int i = 0; i < pairs.Count; i++)
        {
            AnimationClip key = pairs[i].Key;
            if (key == null)
                continue;

            string clipName = key.name;
            if (baseAttackClip1 == null
                && clipName.IndexOf("attackHitA", StringComparison.OrdinalIgnoreCase) >= 0)
                baseAttackClip1 = key;
            else if (baseAttackClip2 == null
                && clipName.IndexOf("attackHitB", StringComparison.OrdinalIgnoreCase) >= 0)
                baseAttackClip2 = key;
            else if (baseAttackClip3 == null
                && clipName.IndexOf("Finish", StringComparison.OrdinalIgnoreCase) >= 0)
                baseAttackClip3 = key;
        }

        if (Application.isPlaying)
            Destroy(probe);
    }

    List<KeyValuePair<AnimationClip, AnimationClip>> GetClipOverrideScratch(AnimatorOverrideController controller)
    {
        int count = controller.overridesCount;
        if (_clipOverrideScratch == null)
            _clipOverrideScratch = new List<KeyValuePair<AnimationClip, AnimationClip>>(count);
        else if (_clipOverrideScratch.Capacity < count)
            _clipOverrideScratch.Capacity = count;

        _clipOverrideScratch.Clear();
        controller.GetOverrides(_clipOverrideScratch);
        return _clipOverrideScratch;
    }

    void TryResolveBaseLocomotionClipsFromController()
    {
        if (_baseAnimatorController == null)
            return;
        if (baseLocomotionIdleClip != null && baseLocomotionWalkClip != null && baseLocomotionRunClip != null)
            return;

        AnimatorOverrideController probe = new AnimatorOverrideController(_baseAnimatorController);
        List<KeyValuePair<AnimationClip, AnimationClip>> pairs = GetClipOverrideScratch(probe);
        for (int i = 0; i < pairs.Count; i++)
        {
            AnimationClip key = pairs[i].Key;
            if (key == null)
                continue;

            string clipName = key.name;
            if (baseLocomotionIdleClip == null
                && clipName.IndexOf("hero_idle", StringComparison.OrdinalIgnoreCase) >= 0)
                baseLocomotionIdleClip = key;
            else if (baseLocomotionWalkClip == null
                && clipName.IndexOf("hero_walk", StringComparison.OrdinalIgnoreCase) >= 0)
                baseLocomotionWalkClip = key;
            else if (baseLocomotionRunClip == null
                && clipName.IndexOf("hero_run", StringComparison.OrdinalIgnoreCase) >= 0)
                baseLocomotionRunClip = key;
        }

        if (Application.isPlaying)
            Destroy(probe);
    }

    bool NeedsWeaponClipOverride(
        AnimationClip clip1,
        AnimationClip clip2,
        AnimationClip clip3,
        AnimationClip locoIdle,
        AnimationClip locoWalk,
        AnimationClip locoRun)
    {
        if (NeedsAttackClipOverride(clip1, clip2, clip3))
            return true;
        if (baseLocomotionIdleClip != null && locoIdle != null && locoIdle != baseLocomotionIdleClip)
            return true;
        if (baseLocomotionWalkClip != null && locoWalk != null && locoWalk != baseLocomotionWalkClip)
            return true;
        if (baseLocomotionRunClip != null && locoRun != null && locoRun != baseLocomotionRunClip)
            return true;
        return false;
    }

    bool NeedsAttackClipOverride(AnimationClip clip1, AnimationClip clip2, AnimationClip clip3)
    {
        if (baseAttackClip1 != null && clip1 != null && clip1 != baseAttackClip1)
            return true;
        if (baseAttackClip2 != null && clip2 != null && clip2 != baseAttackClip2)
            return true;
        if (baseAttackClip3 != null && clip3 != null && clip3 != baseAttackClip3)
            return true;
        return false;
    }

    /// <summary>
    /// 土台の攻撃クリップと同じ枠か。2026-10-25 に PlayerAnimator の素手の攻撃を hero_punchA_v2 などへ差し替えたが、
    /// baseAttackClip（Player プレハブ）は元の hero_punchA のままで、武器のクリップへの置き換えが一致せず
    /// <b>剣を持っても殴りモーションが出ていた</b>（2026-10-26 本人の報告）。
    /// 刀の土台（PlayerAnimator_Katana）は元のクリップのままなので、名前の「_v2」違いも同じ枠として扱う。
    /// </summary>
    static bool SameAttackSlot(AnimationClip original, AnimationClip baseClip)
    {
        if (original == null || baseClip == null)
            return false;
        if (original == baseClip)
            return true;
        string a = original.name, b = baseClip.name;
        return a == b + "_v2" || b == a + "_v2";
    }

    AnimationClip ResolveReplacementClip(
        AnimationClip original,
        AnimationClip clip1,
        AnimationClip clip2,
        AnimationClip clip3,
        AnimationClip locoIdle,
        AnimationClip locoWalk,
        AnimationClip locoRun)
    {
        if (original == null)
            return null;

        if (clip1 != null && SameAttackSlot(original, baseAttackClip1))
            return clip1;
        if (clip2 != null && SameAttackSlot(original, baseAttackClip2))
            return clip2;
        if (clip3 != null && SameAttackSlot(original, baseAttackClip3))
            return clip3;
        if (baseLocomotionIdleClip != null && original == baseLocomotionIdleClip && locoIdle != null)
            return locoIdle;
        if (baseLocomotionWalkClip != null && original == baseLocomotionWalkClip && locoWalk != null)
            return locoWalk;
        if (baseLocomotionRunClip != null && original == baseLocomotionRunClip && locoRun != null)
            return locoRun;

        return null;
    }

    void RestoreBaseAttackAnimatorController()
    {
        if (animator == null || _baseAnimatorController == null)
            return;

        if (animator.runtimeAnimatorController != _baseAnimatorController)
            animator.runtimeAnimatorController = _baseAnimatorController;
        ResolveWeaponAttackLayer();
    }

    /// <summary>
    /// ML-Agent やNPC用コントローラーから攻撃入力を注入する。
    /// </summary>
    public void RequestAttack(bool respectInputBlock = false)
    {
        if (respectInputBlock && PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return;

        hasBufferedMeleeAttack = true;
        meleeAttackBufferExpireUnscaled = Time.unscaledTime + Mathf.Max(0.05f, attackInputBufferSeconds);
    }

    /// <summary>仲間 NPC 用。移動ゲートなしで攻撃を即試行する。</summary>
    public bool RequestNpcAttack()
    {
        if (playerHealth != null && playerHealth.IsDead)
            return false;

        if (NpcCompanionKnockbackReceiver.IsBlockingAllActionsOn(transform))
            return false;

        NpcActivityCoordinator coordinator = NpcActivityCoordinator.FindForTransform(transform.root);
        if (coordinator != null && !coordinator.CanMelee())
            return false;

        hasBufferedMeleeAttack = true;
        meleeAttackBufferExpireUnscaled = Time.unscaledTime + Mathf.Max(0.05f, attackInputBufferSeconds);
        return TryStartAttack();
    }

    /// <summary>被弾ノックバック開始時に <see cref="NpcCompanionKnockbackReceiver"/> から呼ぶ。</summary>
    public void InterruptForHitReaction()
    {
        hasBufferedMeleeAttack = false;
        if (AttackMotionActiveNow || attackRequested)
            ForceEndAttackMotion(clearComboDeadline: true);
    }

    /// <summary>Player コピー仲間化時に呼ぶ。入力と移動ゲートを無効化する。</summary>
    public void ConfigureForNpcCompanion()
    {
        npcCompanionMode = true;
        attackMovementGate = null;
        allowMouseFallback = false;
        if (attackAction != null && attackAction.action != null)
            attackAction.action.Disable();

        if (locomotionStamina != null)
            locomotionStamina.enabled = false;

        enableHitStopOnDamage = false;
    }

    /// <summary>
    /// 武器メッシュ等に Health は付かない。Trigger + 親 CC だけだと検出が抜けることがあるため、無ければ Kinematic RB を付ける。
    /// </summary>
    static void EnsureKinematicRigidbodyOnHitboxObject(GameObject hitboxObject)
    {
        if (hitboxObject == null)
            return;
        if (hitboxObject.GetComponent<Rigidbody>() != null)
            return;
        Rigidbody rb = hitboxObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.None;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }

    Collider TryResolveSwordHitboxFromHierarchy()
    {
        Collider fallback = null;
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            if (c == null || !c.isTrigger)
                continue;
            if (c.transform == transform)
                continue;
            string n = c.gameObject.name;
            if (n.IndexOf("Axe", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Sword", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Weapon", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Hitbox", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Blade", StringComparison.OrdinalIgnoreCase) >= 0)
                return c;
            if (fallback == null)
                fallback = c;
        }
        return fallback;
    }

    void OnEnable()
    {
        if (attackAction != null && attackAction.action != null && !npcCompanionMode)
            attackAction.action.Enable();

        if (!npcCompanionMode)
        {
            ComboFlowState.Broke += ResetComboStack;
            ComboFlowState.Expired += ResetComboStack;
        }

        if (npcCompanionMode || !RegistersPlayerCombatBridge(this))
            return;

        OptionalPlayerCombatBridge.SetAttackMotionActiveProvider(() => IsAttackMotionActive);
        OptionalPlayerCombatBridge.SetAttackLocomotionLockProvider(() => IsGroundedMeleeLocomotionLocked);
        OptionalPlayerCombatBridge.SetProcessBufferedMeleeAfterLocomotion(ProcessBufferedMeleeAfterLocomotion);
    }

    void OnDisable()
    {
        if (attackAction != null && attackAction.action != null)
            attackAction.action.Disable();

        ComboFlowState.Broke -= ResetComboStack;
        ComboFlowState.Expired -= ResetComboStack;

        ForceEndAttackMotion(clearComboDeadline: true);
        CancelHitStop();

        if (npcCompanionMode || !RegistersPlayerCombatBridge(this))
            return;

        OptionalPlayerCombatBridge.ClearAttackMotionActiveProvider();
        OptionalPlayerCombatBridge.ClearAttackLocomotionLockProvider();
        OptionalPlayerCombatBridge.ClearProcessBufferedMeleeAfterLocomotion();
    }

    void Update()
    {
        TickDashAttackGroundDust();
        TickNormalAttackStepDust();

        if (playerHealth != null && playerHealth.IsDead)
            return;

        if (npcCompanionMode && NpcCompanionKnockbackReceiver.IsBlockingAllActionsOn(transform))
        {
            hasBufferedMeleeAttack = false;
            if (AttackMotionActiveNow || attackRequested)
                ForceEndAttackMotion(clearComboDeadline: true);
            return;
        }

        if (cooldownTimer > 0f)
            cooldownTimer -= PlayerAbsorbState.PlayerMotionDeltaTime;

        TickAttackMotionLock();
        TickUpperBodyFollow();   // 当たったあと動いたら、上半身だけ攻撃を続ける（SimpleSwordAttack.AttackFollow.cs）
        TickPendingSwingFx();
        SyncWeaponAttackAnimatorSpeed();
        TickSwordTrail();

        if (attackRequested && !AttackMotionActiveNow && PlayerAbsorbState.PlayerClockTime >= attackEnterDeadline)
            ForceEndAttackMotion(clearComboDeadline: false);

        bool attackActiveNow = AttackMotionActiveNow;

        if (!npcCompanionMode)
        {
            if (PlayerGameplayGates.DodgeLockActive)
            {
                hasBufferedMeleeAttack = false;
            }
            else
            {
                if (WasAttackPressedThisFrame())
                    RequestAttack();

                if (allowThreeHitComboWhileAttackButtonHeld
                    && comboChainWindowSeconds > 0f
                    && IsAttackHeld()
                    && CanAcceptComboInputDuringCurrentAttack())
                    RequestAttack();

                // 3 段目完走後も押し続けていれば 1 段目から再開（離してタップし直し不要）。
                if (allowThreeHitComboWhileAttackButtonHeld
                    && IsAttackHeld()
                    && _attackMotionActivePreviousFrame
                    && !attackActiveNow
                    && !hasBufferedMeleeAttack)
                    RequestAttack();
            }
        }

        _attackMotionActivePreviousFrame = attackActiveNow;

        // スキルを撃ったら段は捨てる。中断すると3段目が出ない＝相手がのけぞらない、を小技として残す。
        DropComboStackWhileSkillCasting();

        if (!hasBufferedMeleeAttack)
            return;

        if (Time.unscaledTime > meleeAttackBufferExpireUnscaled)
            hasBufferedMeleeAttack = false;
    }

    void LateUpdate()
    {
        ApplyUpperBodyFollowSaya();   // 上半身だけ攻撃を続けている間、鞘を上半身の基準で置く
        if (playerHealth == null || !playerHealth.IsDead)
        {
            TickHitbox();
            SyncSwordHitboxCollider();
        }

        UpdateAttackRangeGameViewLine();

        if (npcCompanionMode && attackMovementGate == null)
            ProcessBufferedMeleeAfterLocomotion();

        if (swordHitbox != null && swordHitbox.enabled)
            Physics.SyncTransforms();

        if (npcCompanionMode)
        {
            Transform body = CompanionMotorUtility.ResolveMovementBody(transform);
            CompanionEnemyBodySeparation separation = this.GetComponentOrNull<CompanionEnemyBodySeparation>()
                ?? GetComponentInChildren<CompanionEnemyBodySeparation>(true);
            if (separation != null && body != null)
                CompanionEnemyBodySeparation.ResolveEnemyDepenetration(body, separation.BodyRadius);
        }

        if (!AttackMotionActiveNow || swordHitbox == null || !swordHitbox.enabled)
            return;

        SimplePlayerController mover = this.GetComponentOrNull<SimplePlayerController>()
            ?? GetComponentInParent<SimplePlayerController>();
        mover?.ResolveWeaponAgainstEnemySolidBodies(swordHitbox);
    }
    /// <summary>
    /// スキルの詠唱が始まったら、ためていた段を捨てる。
    ///
    /// <para>
    /// 通常攻撃の途中にスキルを挟む理由はほとんどない。それより「中断すると3段目が出ない」ことを
    /// 使えるようにしたい。3段目だけがノックバックを起こすので、わざと途中で止めれば相手をのけぞらせずに済む。
    /// 段を持ち越さないから、この選択に意味が生まれる。
    /// </para>
    /// </summary>
    void DropComboStackWhileSkillCasting()
    {
        if (npcCompanionMode || comboStep <= 0)
            return;
        if (_combatGate == null || !_combatGate.IsSkillCasting)
            return;

        comboStep = 0;
    }

    /// <summary>移動側の接地更新直後（着地と同フレーム）に攻撃を試す。</summary>
    void ProcessBufferedMeleeAfterLocomotion()
    {
        if (playerHealth != null && playerHealth.IsDead)
            return;
        if (npcCompanionMode && NpcCompanionKnockbackReceiver.IsBlockingAllActionsOn(transform))
        {
            hasBufferedMeleeAttack = false;
            return;
        }
        if (!hasBufferedMeleeAttack)
            return;
        if (Time.unscaledTime > meleeAttackBufferExpireUnscaled)
        {
            hasBufferedMeleeAttack = false;
            return;
        }

        if (TryStartAttack())
            hasBufferedMeleeAttack = false;
    }

    bool TryStartAttack()
    {
        if (!npcCompanionMode && PlayerGameplayGates.KnockbackLockActive)
            return false;
        if (!npcCompanionMode && PlayerGameplayGates.DodgeLockActive)
            return false;

        if (npcCompanionMode && NpcCompanionKnockbackReceiver.IsBlockingAllActionsOn(transform))
            return false;

        if (_combatGate != null && _combatGate.BlocksMelee && !TryCancelSkillRecoveryForMelee())
            return false;

        // ドレインホール（構え・溜め・展開中）は剣を出さない。Animator が Skill 側に入っていて振りは見えないのに、
        // 判定だけが走って「振っていないのに当たる」状態になるのを防ぐ。
        if (DrainHoleBlocksMelee)
            return false;

        // 期限切れで 0 に戻すのは「攻撃モーションが終わっているとき」だけ。
        // 古い deadline が過去のままだと、1 段目再生中も毎フレーム comboStep=0 になり一段目が繰り返される。
        // 段はためない。前の振りから 0.75 秒で切れる（時計はメニュー・持ち物の間は止まる）。
        if (comboChainWindowSeconds > 0f && ComboFlowClock.Now > comboChainDeadline && !AttackMotionActiveNow)
            comboStep = 0;

        bool midComboCancel = CanAcceptComboInputDuringCurrentAttack();

        if (!midComboCancel)
        {
            if (cooldownTimer > 0f)
                return false;
            if (AttackMotionActiveNow)
                return false;
        }

        // SimplePlayerController.CanStartAttackNow は OptionalPlayerCombatBridge.IsAttackMotionActive で
        // 攻撃中は常に false になるため、コンボ継続（midComboCancel）のときはゲートを通さない。
        if (attackMovementGate != null && !attackMovementGate.CanStartAttackNow && !midComboCancel)
            return false;

        return TryBeginAttackAfterGatePassed(Mathf.Clamp(comboStep, 0, 2), midComboCancel);
    }

    /// <summary>
    /// コンボ有効時、正規化時間がしきい値以上なら次段へ。minAttackLockSeconds 経過後に有効。
    /// </summary>
    bool CanAcceptComboInputDuringCurrentAttack()
    {
        if (_singleAttackWeapon)
            return false;
        // ダッシュ攻撃は打ち切り。踏ん張りの硬直中にコンボへは繋がない。
        if (_dashAttackResolvedThisSwing)
            return false;
        if (comboChainWindowSeconds <= 0f)
            return false;
        if (holdFinisherUntilAttackAnimEnds && activeComboStageIndex >= 2)
            return false;
        if (!AttackMotionActiveNow || !attackRequested)
            return false;
        if (PlayerAbsorbState.PlayerClockTime < attackLockUntil)
            return false;
        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return false;
        if (!IsAnimatorInAttackState())
            return false;

        // 2・3 段目: 当たり判定が出る前に次段へ進まない（押しっぱなし自動コンボ対策）
        if (activeComboStageIndex >= 0 && activeComboStageIndex < 2)
        {
            if (normalizedHitboxDrive)
            {
                GetHitboxNormWindow(activeComboStageIndex, out float normLo, out _);
                if (GetAttackNormalizedTimeForComboGate() < normLo)
                    return false;
            }
            else if (hitboxTimer < hitboxEnableDelayThisSwing)
            {
                return false;
            }
        }

        float n = GetAttackNormalizedTimeForComboGate();
        if (n < 0f)
            return false;

        float need;
        if (activeComboStageIndex >= 0 && activeComboStageIndex < 3 && _stageComboGate[activeComboStageIndex] >= 0f)
            need = _stageComboGate[activeComboStageIndex];   // 武器側の段ごとの受付（刀: 当たった直後から）
        else if (activeComboStageIndex == 1)
        {
            // ヒット窓開始（normLo）は上で別チェック済み。normHi+0.02 と max すると
            // 2 段目終盤（例: 0.88+0.02=0.90）まで待ち、長押し 2→3 が窓外になる。
            need = Mathf.Clamp01(combo3ChainAfterNormalizedTime);
        }
        else
            need = Mathf.Clamp01(comboCancelAfterNormalizedTime);
        return n >= need;
    }

    /// <summary>
    /// 現在再生中の段（<see cref="activeComboStageIndex"/>）のステート正規化時間のみを返す。
    /// 旧実装のように「いずれかの攻撃ステート」で先にマッチすると、1→2 遷移直後に 1 段目の 50% 超えで 3 段目へ飛ぶ。
    /// </summary>
    float GetAttackNormalizedTimeForComboGate()
    {
        if (activeComboStageIndex < 0 || animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return 0f;

        string expectedState = ResolveStateNameForStage(activeComboStageIndex);
        if (string.IsNullOrEmpty(expectedState))
            return 0f;

        int layer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);

        if (animator.IsInTransition(layer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
            if (StateInfoMatchesResolvedName(next, expectedState))
                return NormalizedTimeForCombo(next);
        }

        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(layer);
        if (StateInfoMatchesResolvedName(cur, expectedState))
            return NormalizedTimeForCombo(cur);

        // 前段ステートのときは -1（0 だと 2 段目ヒット窓 min=0 が誤って開く）
        return -1f;
    }

    /// <summary>ヒット窓用。前段ステートの正規化時間を次段判定に使わない。</summary>
    float GetActiveStageNormalizedTimeForHitbox()
    {
        if (activeComboStageIndex < 0)
            return -1f;

        float strict = GetAttackNormalizedTimeForComboGate();
        if (strict >= 0f)
            return strict;

        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return -1f;

        int layer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
        string expectedState = ResolveStateNameForStage(activeComboStageIndex);

        if (animator.IsInTransition(layer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
            if (StateInfoMatchesResolvedName(next, expectedState))
                return NormalizedTimeForCombo(next);
        }

        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(layer);
        if (IsPriorComboStageState(cur, activeComboStageIndex))
            return -1f;

        if (!IsAnimatorInAttackState())
            return -1f;

        float tagged = GetSwingNormalizedTime();
        return tagged >= 0f ? tagged : -1f;
    }

    bool IsPriorComboStageState(AnimatorStateInfo info, int stageIndex)
    {
        if (stageIndex <= 0)
            return false;

        for (int i = 0; i < stageIndex; i++)
        {
            string priorState = ResolveStateNameForStage(i);
            if (StateInfoMatchesResolvedName(info, priorState))
                return true;
        }

        return false;
    }

    /// <summary>Attack タグ／コンボステートの正規化時間（段名の厳密一致は不要）。</summary>
    float GetSwingNormalizedTime()
    {
        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return -1f;

        int layer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);

        if (animator.IsInTransition(layer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
            if (next.IsTag(attackStateTag) || StateNameMatchesComboState(next))
                return NormalizedTimeForCombo(next);
        }

        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(layer);
        if (cur.IsTag(attackStateTag) || StateNameMatchesComboState(cur))
            return NormalizedTimeForCombo(cur);

        return -1f;
    }

    static bool StateInfoMatchesResolvedName(AnimatorStateInfo info, string stateName)
    {
        if (string.IsNullOrEmpty(stateName))
            return false;
        if (info.IsName(stateName))
            return true;
        return info.shortNameHash == Animator.StringToHash(stateName);
    }

    /// <summary>
    /// 段の再生位置（0〜1）。ループしない攻撃は 1 で止める（2026-10-11）。
    /// 前は 1 を越えると 0 に戻していた（Repeat）。攻撃の終わりから移動へ溶かす間も攻撃ステートのままなので、
    /// 戻った値が「当たり判定の窓・剣筋の始まり・居合いの巻き戻り判定」などをもう一度通り、二度出る原因になっていた。
    /// ループする攻撃ステートだけは今までどおり繰り返す。
    /// </summary>
    static float NormalizedTimeForCombo(AnimatorStateInfo st) =>
        st.loop ? Mathf.Repeat(st.normalizedTime, 1f) : Mathf.Clamp01(st.normalizedTime);

    /// <summary>
    /// 攻撃アニメを実際に再生できたときだけヒット窓・<see cref="IsAttackMotionActive"/> を有効にする。
    /// </summary>
    /// <param name="forceInterruptFromComboChain">コンボ中の再入力時 true。Animator.Play で前段を中断して次段へ。</param>
    bool TryGetWeaponDashAttackStage(out int stage)
    {
        stage = 0;
        IWeaponDashAttackOverride o = GetComponentInChildren<IWeaponDashAttackOverride>(false);
        if (o == null || !o.TryGetDashAttackComboStage(out stage))
            return false;
        stage = Mathf.Clamp(stage, 0, 2);
        return true;
    }

    bool TryBeginAttackAfterGatePassed(int comboStageIndex, bool forceInterruptFromComboChain)
    {
        if (_singleAttackWeapon)
        {
            comboStageIndex = 0;
            forceInterruptFromComboChain = false;
        }

        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return false;

        // 1 段目モーション中に同じ 1 段目だけをもう一度掛けない（コンボ用の再入力は midCombo で別処理）
        if (comboStageIndex == 0 && AttackMotionActiveNow && !forceInterruptFromComboChain)
            return false;

        // ダッシュ（スプリント）中の初撃はダッシュ攻撃になる。アニメ名の解決より前に確定させる。
        // ただし杖は殴らない武器なので、走っていても踏み込み突きにはしない。
        bool useDashAttack = !_upperBodyCastWeapon && EvaluateDashAttackForStage(comboStageIndex);
        // 武器がダッシュ攻撃をコンボの段に置き換えるなら、その段を普通に振る（刀 → 3 撃目の居合い。2026-10-12）
        if (useDashAttack && TryGetWeaponDashAttackStage(out int dashStage))
        {
            comboStageIndex = dashStage;
            useDashAttack = false;
            DashAttackController?.CancelLocomotionBoostForDashAttack();   // 走りは止める（ダッシュ攻撃と同じ）
        }
        MarkDashAttackResolvedForSwing(useDashAttack);

        if (!npcCompanionMode && !TrySpendAttackStaminaForSwing(useDashAttack))
        {
            MarkDashAttackResolvedForSwing(false);
            return false;
        }

        // 杖だけは Base Layer を触らない。唱えは上半身レイヤー（StaffCast）に逃がし、
        // 下半身は歩行・走行のまま残す。ここで Base Layer の Attack を再生してしまうと
        // 足が止まり、「歩きながら撃てる」という杖の取り柄がそのまま消える。
        if (!_upperBodyCastWeapon)
        {
            CancelUpperBodyFollowForNewAttack();
            int layer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
            string triggerName = ResolveTriggerNameForStage(comboStageIndex);
            string stateName = ResolveStateNameForStage(comboStageIndex);
            int stateHash = Animator.StringToHash(stateName);
            bool canCrossFade = preferDirectCrossFade &&
                                !string.IsNullOrEmpty(stateName) &&
                                animator.HasState(layer, stateHash);

            if (forceInterruptFromComboChain
                && !string.IsNullOrEmpty(stateName)
                && animator.HasState(layer, stateHash))
            {
                animator.Play(stateHash, layer, 0f);
            }
            else if (canCrossFade)
            {
                // 前の振りから繋いだのではなく、ためた段をそのまま出すとき（スキルの後など）は少し長く溶かす。
                // 0.04 秒だと、構えていない姿勢から振りかぶりの途中へ飛んで見える。
                float fadeSeconds = (!forceInterruptFromComboChain && comboStageIndex >= 1)
                    ? Mathf.Max(directCrossFadeSeconds, carriedStageCrossFadeSeconds)
                    : directCrossFadeSeconds;
                animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0f, fadeSeconds), layer);
            }
            else if (!string.IsNullOrEmpty(triggerName))
            {
                animator.ResetTrigger(triggerName);
                animator.SetTrigger(triggerName);
            }
            else
                return false;
        }

        // クールダウンは絶対秒なので、アニメ速度で割らないと手数が増えない。
        // 振りだけ速くなって次を受け付ける時刻が変わらないと、
        // 「速くなった気がするのに DPS が上がらない」という一番わかりにくい嘘になる。
        float attackSpeed = ResolveActiveAttackAnimSpeed();

        if (comboStageIndex >= 1 && comboFollowupCooldownSeconds > 0f)
            cooldownTimer = comboFollowupCooldownSeconds / attackSpeed;
        else
            cooldownTimer = attackCooldownSeconds / attackSpeed;

        ResolveHitboxTimingForStage(comboStageIndex, out float delay, out float duration);
        hitboxEnableDelayThisSwing = delay;
        hitTargetIdsThisSwing.Clear();
        surfaceImpactIdsThisSwing.Clear();
        hitboxRelay?.ReleaseSuppressedHurtVolumes();
        ResetHitboxProbeSweep();
        hitboxWindowOpenedThisSwing = false;
        hitboxWindowClosedThisSwing = false;
        swingMissSoundPlayed = false;
        wasHitboxWindowActive = false;
        // 杖はヒット窓そのものを持たない。正規化窓は Base Layer の Attack ステートの
        // 再生位置から窓を引くので、そこへ入らない杖では出鱈目な値を読むことになる。
        normalizedHitboxDrive = !_upperBodyCastWeapon && useNormalizedHitboxWindows;
        if (_upperBodyCastWeapon)
        {
            waitingToEnableHitbox = false;
            hitboxActive = false;
            hitboxTimer = 0f;
            hitboxOffAt = float.PositiveInfinity;
            DisableSwordHitboxCollider();
        }
        else if (normalizedHitboxDrive)
        {
            waitingToEnableHitbox = false;
            hitboxActive = false;
            hitboxTimer = 0f;
            hitboxOffAt = float.PositiveInfinity;
            DisableSwordHitboxCollider();
        }
        else
        {
            waitingToEnableHitbox = true;
            hitboxActive = false;
            hitboxTimer = 0f;
            hitboxOffAt = delay + duration;
        }
        attackRequested = true;
        // 杖は Base Layer の Attack に入らないので「入場待ち」をしない。false のままだと
        // attackEnterDeadline 経過で唱えが即キャンセルされる。
        attackStateEntered = _upperBodyCastWeapon;
        attackEnterDeadline = PlayerAbsorbState.PlayerClockTime + Mathf.Max(0.01f, attackStateEnterTimeout);
        attackLockUntil = PlayerAbsorbState.PlayerClockTime
            + Mathf.Max(0f, ResolveMinAttackLockSecondsForSwing(useDashAttack)) / ResolveActiveAttackAnimSpeed();

        if (_combatGate != null && !_combatGate.TryBeginMelee())
        {
            attackRequested = false;
            attackStateEntered = false;
            MarkDashAttackResolvedForSwing(false);
            return false;
        }

        // 上半身レイヤーの起動とクールダウン差し替え。
        // SetAttackMotionActiveFlag が「移動をロックする攻撃か」をここの結果で判定するので必ず先に呼ぶ。
        BeginDashAttackSwing(useDashAttack, comboStageIndex);

        SetAttackMotionActiveFlag(true);
        attackMotionActiveSinceUnscaled = Time.unscaledTime;

        // ダッシュ攻撃はコンボに乗せない（次の入力も走ったまま突きにする）。
        comboStep = (_singleAttackWeapon || useDashAttack) ? 0 : (comboStageIndex + 1) % 3;
        activeComboStageIndex = comboStageIndex;

        NotifyMeleeAttackMotionBegan();
        GlobalAttackStarted?.Invoke();

        // 弓・杖はここから先のヒット判定を出さないので、実弾は購読側に任せる。
        if (_singleAttackWeapon)
            SingleWeaponAttackStarted?.Invoke(_equippedWeaponData);

        // 武器側が「振り始め」の時間を決めているとき（刀）は、構え・予備動作の間は出さずに、刃が走り出すコマで出す
        if (comboStageIndex >= 0 && comboStageIndex < 3 && _stageSwingStartN[comboStageIndex] > 0f)
        {
            _pendingSwingFxStage = comboStageIndex;
            return true;
        }
        _pendingSwingFxStage = -1;
        PlaySwordSwingSoundAtAttackStart();
        BeginSwordTrail(comboStageIndex);
        SpawnSwingVfx(comboStageIndex);
        return true;
    }

    void NotifyMeleeAttackMotionBegan()
    {
        // 杖はここを通さない。OnMeleeAttackMotionBegan は horizontalVelocity と
        // 入力スムージングを 0 に落とす ―― 唱え始めた瞬間に足が地面に張り付く。
        // 近接の踏み込み補正（QueueAttackFacingAssist）もカーソル照準とは噛み合わない。
        if (_upperBodyCastWeapon)
            return;

        SimplePlayerController p = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>();
        p?.OnMeleeAttackMotionBegan();
        p?.QueueAttackFacingAssistFromMeleeInput();
    }

    void NotifyMeleeAttackMotionEnded()
    {
        EndDashAttackSwing();

        // Began を通していないので End も対で通さない（stepOffset の退避が対応していない）。
        if (_upperBodyCastWeapon)
            return;

        SimplePlayerController p = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>();
        p?.OnMeleeAttackMotionEnded();
    }

    /// <summary>
    /// 杖の唱えが終わる（＝弾が出る）まで攻撃モーション扱いを引き延ばす。
    ///
    /// SimpleSwordAttack 側は「呪文がいつ出るか」を知らない。それを持っているのは
    /// 杖が連れてきた PlayerStaffSpell なので、SingleWeaponAttackStarted を受けた
    /// PlayerStaffSpellCaster が発射までの秒数を測ってここへ差し戻す。
    /// この窓のあいだ IsAttackMotionActive が立ち続け、回避と再攻撃が塞がる。
    /// </summary>
    public void ExtendSingleWeaponCastLock(float seconds)
    {
        if (!_singleAttackWeapon || !attackRequested)
            return;

        attackLockUntil = Mathf.Max(
            attackLockUntil,
            PlayerAbsorbState.PlayerClockTime + Mathf.Max(0f, seconds));
    }

    /// <summary>
    /// 唱えが潰れた／撃ち終わったので攻撃モーションを即座に畳む。
    /// 被弾キャンセル時と、弾が出た瞬間の両方から呼ばれる。
    /// 撃った後の後隙は取らない設計なので、発射＝即解放でよい。
    /// </summary>
    public void EndSingleWeaponCastMotion()
    {
        if (!attackRequested && !AttackMotionActiveNow)
            return;

        ForceEndAttackMotion(clearComboDeadline: true);
    }

    string ResolveTriggerNameForStage(int stage)
    {
        if (TryResolveDashAttackTriggerName(stage, out string dashTrigger))
            return dashTrigger;
        if (stage <= 0)
            return attackTriggerName;
        if (stage == 1)
            return string.IsNullOrEmpty(attackTrigger2Name) ? attackTriggerName : attackTrigger2Name;
        return string.IsNullOrEmpty(attackTrigger3Name)
            ? (string.IsNullOrEmpty(attackTrigger2Name) ? attackTriggerName : attackTrigger2Name)
            : attackTrigger3Name;
    }

    string ResolveStateNameForStage(int stage)
    {
        if (TryResolveDashAttackStateName(stage, out string dashState))
            return dashState;
        if (stage <= 0)
            return attackStateName;
        if (stage == 1)
        {
            if (!string.IsNullOrEmpty(attack2StateName))
                return attack2StateName;
            // 空のとき 1 段目と同じ名前に落ちると Animator.Play が同じ Attack を巻き戻すだけになる。
            // 多くのコントローラはトリガー名とステート短名が一致（Attack2 など）。
            if (!string.IsNullOrEmpty(attackTrigger2Name) && attackTrigger2Name != attackTriggerName)
                return attackTrigger2Name;
            return attackStateName;
        }

        if (!string.IsNullOrEmpty(attack3StateName))
            return attack3StateName;
        if (!string.IsNullOrEmpty(attackTrigger3Name))
            return attackTrigger3Name;
        if (!string.IsNullOrEmpty(attack2StateName))
            return attack2StateName;
        if (!string.IsNullOrEmpty(attackTrigger2Name) && attackTrigger2Name != attackTriggerName)
            return attackTrigger2Name;
        return attackStateName;
    }

    void ResolveHitboxTimingForStage(int stage, out float delay, out float duration)
    {
        delay = hitboxEnableDelay;
        duration = hitboxEnableDuration;
        if (stage == 1)
        {
            if (hitboxEnableDelayCombo2 > 0f)
                delay = hitboxEnableDelayCombo2;
            if (hitboxEnableDurationCombo2 > 0f)
                duration = hitboxEnableDurationCombo2;
        }
        else if (stage == 2)
        {
            if (hitboxEnableDelayCombo3 > 0f)
                delay = hitboxEnableDelayCombo3;
            if (hitboxEnableDurationCombo3 > 0f)
                duration = hitboxEnableDurationCombo3;
        }
    }

    void TickHitbox()
    {
        if (normalizedHitboxDrive)
        {
            TickNormalizedHitboxFromAnimatorTime();
            return;
        }

        if (!waitingToEnableHitbox && !hitboxActive)
            return;

        hitboxTimer += PlayerAbsorbState.PlayerMotionDeltaTime;

        if (waitingToEnableHitbox && hitboxTimer >= hitboxEnableDelayThisSwing)
        {
            waitingToEnableHitbox = false;
            hitboxActive = true;
        }

        if (hitboxActive)
        {
            hitboxWindowOpenedThisSwing = true;
            if (!_singleAttackWeapon)
                ProbeHitboxOverlaps();
            if (hitboxTimer >= hitboxOffAt)
            {
                hitboxActive = false;
                TryPlaySwingMissSound();
            }
        }
    }

    void TickNormalizedHitboxFromAnimatorTime()
    {
        if (!AttackMotionActiveNow || activeComboStageIndex < 0)
        {
            normalizedHitboxDrive = false;
            hitboxActive = false;
            DisableSwordHitboxCollider();
            return;
        }

        GetHitboxNormWindow(activeComboStageIndex, out float lo, out float hi);
        float n = GetActiveStageNormalizedTimeForHitbox();
        bool inWindow = n >= 0f && n >= lo && n <= hi;
        // フレームが重くて窓（刀の 2 撃目は 0.1 秒）を 1 フレームで飛び越えたとき: 1 回だけ判定を出し、窓は開いたことにする。
        // これが無いと「窓が開いていない＝後隙ではない」扱いになり、回避で納刀を切れなかった（2026-10-10）
        bool skippedWindow = !hitboxWindowOpenedThisSwing && n >= 0f && n > hi;
        if (skippedWindow)
            inWindow = true;
        // 1 回の振りで窓は 1 回だけ（開いて閉じたら、次の振りまで開かない）。再生位置がどう動いても二度当たらない（2026-10-11）
        if (hitboxWindowClosedThisSwing)
            inWindow = false;
        if (inWindow)
            hitboxWindowOpenedThisSwing = true;
        else if (hitboxWindowOpenedThisSwing && n > hi)
            hitboxWindowClosedThisSwing = true;

        if (wasHitboxWindowActive && !inWindow)
            TryPlaySwingMissSound();

        // 裂爪ラッシュ: 全体の窓の中に小さな窓が 6 つ。窓が変わるたびに同じ相手へまた当たる
        if (IsClawRushSwing)
            inWindow = TickClawRushWindow(n) && inWindow;

        wasHitboxWindowActive = inWindow;
        hitboxActive = inWindow;

        if (inWindow)
        {
            if (!_singleAttackWeapon)
            {
                if (useRangeBasedMeleeHit)
                    ProbeMeleeRangeOverlaps();
                else
                    ProbeHitboxOverlaps();
            }
        }
    }

    // 範囲判定 ON のときは剣コライダーでの検出（Relay の OnTrigger）を使わないので有効化しない。
    bool ShouldKeepSwordHitboxColliderEnabled() => !_singleAttackWeapon && !useRangeBasedMeleeHit && hitboxActive;

    void SyncSwordHitboxCollider()
    {
        if (swordHitbox == null)
            return;

        bool want = ShouldKeepSwordHitboxColliderEnabled();
        if (swordHitbox.enabled == want)
            return;

        swordHitbox.enabled = want;
        if (want)
            Physics.SyncTransforms();
    }

    void ProbeHitboxOverlaps()
    {
        if (!hitboxActive || swordHitbox == null || !swordHitbox.enabled)
            return;

        Physics.SyncTransforms();

        Bounds b = swordHitbox.bounds;
        Vector3 halfExtents = b.extents + Vector3.one * hitboxOverlapPadding;
        if (halfExtents.sqrMagnitude < 1e-8f)
            return;

        Vector3 center = b.center;
        float radius = Mathf.Max(
            Mathf.Max(halfExtents.x, halfExtents.y),
            halfExtents.z);
        radius = Mathf.Max(radius, 0.05f);

        int count = Physics.OverlapBoxNonAlloc(
            center,
            halfExtents,
            overlapProbeBuffer,
            swordHitbox.transform.rotation,
            ~0,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
            NotifySwordHit(overlapProbeBuffer[i]);

        if (hasLastHitboxProbePose)
        {
            float sweepDistance = Vector3.Distance(lastHitboxProbeCenter, center);
            if (sweepDistance >= hitboxSweepMinDistance)
            {
                int sweepCount = Physics.OverlapCapsuleNonAlloc(
                    lastHitboxProbeCenter,
                    center,
                    radius,
                    overlapProbeBuffer,
                    ~0,
                    QueryTriggerInteraction.Collide);

                for (int i = 0; i < sweepCount; i++)
                    NotifySwordHit(overlapProbeBuffer[i]);
            }
        }

        lastHitboxProbeCenter = center;
        lastHitboxProbeRadius = radius;
        hasLastHitboxProbePose = true;
    }

    void ResetHitboxProbeSweep()
    {
        hasLastHitboxProbePose = false;
    }

    /// <summary>
    /// 範囲攻撃判定の前方ボックス形状を解決する（当たり判定と Gizmos で共有）。
    /// 奥行き＝attackRange、横幅＝attackWidth（0 は既定値）。box の手前端は attackOriginForwardOffset。
    /// </summary>
    void ResolveMeleeBoxShape(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation)
    {
        Vector3 flatForward = transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
            flatForward = Vector3.forward;
        flatForward.Normalize();

        float depth;
        float width;
        if (!_meleeWeaponEquipped)
        {
            depth = unarmedAttackRange;
            width = unarmedAttackWidth;
        }
        else
        {
            depth = _weaponAttackRange > 0f ? _weaponAttackRange : defaultAttackRange;
            width = _weaponAttackWidth > 0f ? _weaponAttackWidth : defaultAttackWidth;
        }
        float height = Mathf.Max(0.1f, attackBoxHeight);

        Vector3 nearEdge = transform.position
            + Vector3.up * attackOriginHeight
            + flatForward * attackOriginForwardOffset;

        // 手前端から前方へ depth ぶん伸ばした箱。中心は手前端＋前方 depth/2。
        center = nearEdge + flatForward * (depth * 0.5f);
        halfExtents = new Vector3(width * 0.5f, height * 0.5f, depth * 0.5f);
        rotation = Quaternion.LookRotation(flatForward, Vector3.up);
    }

    void ProbeMeleeRangeOverlaps()
    {
        if (!hitboxActive)
            return;

        ResolveMeleeBoxShape(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation);

        Physics.SyncTransforms();

        int count = Physics.OverlapBoxNonAlloc(
            center,
            halfExtents,
            overlapProbeBuffer,
            rotation,
            ~0,
            QueryTriggerInteraction.Collide);

        bool appliedRecoil = false;
        for (int i = 0; i < count; i++)
        {
            Collider col = overlapProbeBuffer[i];
            if (col == null || col.transform.root == transform.root)
                continue;

            if (NotifySwordHit(col) && !appliedRecoil)
            {
                appliedRecoil = true;
                TryApplyMeleeHitRecoil(col.bounds.center);
            }
        }
    }

    /// <summary>Game ビュー（実画面）に緑のワイヤー枠を LineRenderer で描画・更新する。</summary>
    void UpdateAttackRangeGameViewLine()
    {
        if (!showAttackRangeInGameView || !useRangeBasedMeleeHit || !hitboxActive)
        {
            if (_rangeLine != null && _rangeLine.enabled)
                _rangeLine.enabled = false;
            return;
        }

        EnsureAttackRangeLine();
        if (_rangeLine == null)
            return;

        ResolveMeleeBoxShape(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation);
        BuildBoxWireStrip(center, halfExtents, rotation, _rangeLinePoints);

        _rangeLine.enabled = true;
        _rangeLine.widthMultiplier = attackRangeLineWidth;
        _rangeLine.positionCount = _rangeLinePoints.Length;
        _rangeLine.SetPositions(_rangeLinePoints);

        Color c = new Color(0.35f, 1f, 0.35f, 1f);
        _rangeLine.startColor = c;
        _rangeLine.endColor = c;
    }

    void EnsureAttackRangeLine()
    {
        if (_rangeLine != null)
            return;

        var go = new GameObject("MeleeAttackRangeGizmo");
        go.transform.SetParent(transform, false);
        go.hideFlags = HideFlags.DontSave;

        _rangeLine = go.AddComponent<LineRenderer>();
        _rangeLine.useWorldSpace = true;
        _rangeLine.loop = false;
        _rangeLine.numCapVertices = 0;
        _rangeLine.numCornerVertices = 0;
        _rangeLine.textureMode = LineTextureMode.Stretch;
        _rangeLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _rangeLine.receiveShadows = false;
        _rangeLine.alignment = LineAlignment.View;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Unlit/Color");
        if (shader != null)
        {
            _rangeLineMaterial = new Material(shader) { name = "MeleeAttackRangeLine" };
            _rangeLine.material = _rangeLineMaterial;
        }
    }

    /// <summary>ボックス 12 辺を 1 本のライン（一部の辺を再トレース）で描くための頂点列を生成する。</summary>
    static void BuildBoxWireStrip(Vector3 center, Vector3 halfExtents, Quaternion rotation, Vector3[] outPoints)
    {
        Vector3 he = halfExtents;
        Vector3 c0 = center + rotation * new Vector3(-he.x, -he.y, -he.z);
        Vector3 c1 = center + rotation * new Vector3(he.x, -he.y, -he.z);
        Vector3 c2 = center + rotation * new Vector3(he.x, -he.y, he.z);
        Vector3 c3 = center + rotation * new Vector3(-he.x, -he.y, he.z);
        Vector3 c4 = center + rotation * new Vector3(-he.x, he.y, -he.z);
        Vector3 c5 = center + rotation * new Vector3(he.x, he.y, -he.z);
        Vector3 c6 = center + rotation * new Vector3(he.x, he.y, he.z);
        Vector3 c7 = center + rotation * new Vector3(-he.x, he.y, he.z);

        // 底面ループ→垂直→上面ループ→残り垂直（再トレースあり）で全 12 辺を通る。
        outPoints[0] = c0;
        outPoints[1] = c1;
        outPoints[2] = c2;
        outPoints[3] = c3;
        outPoints[4] = c0;
        outPoints[5] = c4;
        outPoints[6] = c5;
        outPoints[7] = c6;
        outPoints[8] = c7;
        outPoints[9] = c4;
        outPoints[10] = c5;
        outPoints[11] = c1;
        outPoints[12] = c2;
        outPoints[13] = c6;
        outPoints[14] = c7;
        outPoints[15] = c3;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (!drawAttackRangeGizmo || !useRangeBasedMeleeHit)
            return;
        if (!Application.isPlaying || !hitboxActive)
            return;

        ResolveMeleeBoxShape(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation);

        Gizmos.color = new Color(0.3f, 1f, 0.3f, 1f);

        Matrix4x4 prevMatrix = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(center, rotation, Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, halfExtents * 2f);
        Gizmos.matrix = prevMatrix;
    }
#endif

    void GetHitboxNormWindow(int stage, out float lo, out float hi)
    {
        float min;
        float max;
        if (_dashAttackResolvedThisSwing && stage <= 0)
        {
            GetDashAttackHitboxNormWindow(out min, out max);
        }
        else if (stage >= 0 && stage < 3 && _stageHitWindowMin[stage] >= 0f)
        {
            // 武器側が段ごとに当たり窓を決めたとき（刀: クリップの斬りのコマに合わせる。ナックルも 2026-10-25 から）
            min = _stageHitWindowMin[stage];
            max = _stageHitWindowMax[stage];
        }
        else if (stage <= 0)
        {
            min = combo1HitboxNormMin;
            max = combo1HitboxNormMax;
        }
        else if (stage == 1)
        {
            min = combo2HitboxNormMin;
            max = combo2HitboxNormMax;
        }
        else
        {
            // 素手の3段目は落ちながら殴るので、打撃が剣より後ろ（正規化0.63）にある。
            if (_usingPunchMotions && unarmedFinisherHitboxNormMin >= 0f && unarmedFinisherHitboxNormMax >= 0f)
            {
                min = unarmedFinisherHitboxNormMin;
                max = unarmedFinisherHitboxNormMax;
            }
            else if (_finisherWindowOverrideMin >= 0f && _finisherWindowOverrideMax >= 0f)
            {
                // 武器側が 3 段目のクリップを差し替えたとき（バンジャの長刀の叩きつけ等）
                min = _finisherWindowOverrideMin;
                max = _finisherWindowOverrideMax;
            }
            else
            {
                min = finisherDamageHitboxNormMin;
                max = finisherDamageHitboxNormMax;
            }
        }

        lo = Mathf.Min(min, max);
        hi = Mathf.Max(min, max);
    }

    void DisableSwordHitboxCollider()
    {
        ResetHitboxProbeSweep();
        if (swordHitbox != null)
            swordHitbox.enabled = false;
    }

    void TickAttackMotionLock()
    {
        if (!AttackMotionActiveNow)
            return;

        // 刀の構えのように、意図してアニメを完全に止めている間（_attackAnimHoldScale == 0）は安全装置を外す。
        // 止めている側（KatanaFx）が毎フレーム KeepAttackMotionAlive を呼ぶが、こちらの Update が先に走ると
        // 一瞬の引っかかり（2.6 秒以上フレームが来ない）で構えが勝手に解けた。
        if (maxAttackMotionActiveSeconds > 0f
            && _attackAnimHoldScale > 0f
            && Time.unscaledTime - attackMotionActiveSinceUnscaled >= maxAttackMotionActiveSeconds)
        {
            ForceEndAttackMotion(clearComboDeadline: false);
            return;
        }

        if (animator == null || !animator.isActiveAndEnabled)
        {
            if (PlayerAbsorbState.PlayerClockTime >= attackLockUntil)
                ForceEndAttackMotion(clearComboDeadline: false);
            return;
        }

        bool inAttack = IsAnimatorInAttackState();
        if (inAttack)
        {
            attackStateEntered = true;
            return;
        }

        // Attack ステートに入れないまま移動だけ止まるのを防ぐ（着地バッファ攻撃で起きやすい）
        if (attackRequested && !attackStateEntered)
        {
            if (PlayerAbsorbState.PlayerClockTime < attackEnterDeadline)
                return;
            ForceEndAttackMotion(clearComboDeadline: false);
            return;
        }

        // Attack を抜けたらロック解除（ただし最小ロック時間は保証）
        if (PlayerAbsorbState.PlayerClockTime >= attackLockUntil)
            ForceEndAttackMotion(clearComboDeadline: false);
    }

    void ForceEndAttackMotion(bool clearComboDeadline)
    {
        // 刀の構えで止めた再生速度は、振りが終わったら必ず戻す
        _attackAnimHoldScale = 1f;
        if (!_suppressLayerEmptyOnForceEnd && IsAnimatorInAttackState())
            ReturnWeaponAttackLayerToEmpty(0.1f);
        if (hitboxWindowOpenedThisSwing || wasHitboxWindowActive || hitboxActive)
            TryPlaySwingMissSound();

        ScheduleSwordTrailDisable();
        hitboxRelay?.ReleaseSuppressedHurtVolumes();
        SetAttackMotionActiveFlag(false);
        _combatGate?.EndMelee();
        attackRequested = false;
        attackStateEntered = false;
        NotifyMeleeAttackMotionEnded();
        if (!npcCompanionMode)
            ComboFlowState.TouchFromSwing();
        activeComboStageIndex = -1;
        normalizedHitboxDrive = false;
        hitboxActive = false;
        wasHitboxWindowActive = false;
        waitingToEnableHitbox = false;
        DisableSwordHitboxCollider();
        if (clearComboDeadline)
        {
            comboChainDeadline = float.MaxValue;
            comboStep = 0;
            hasBufferedMeleeAttack = false;
        }
        else if (comboChainWindowSeconds > 0f)
        {
            // コンボ再入力の猶予も絶対秒。振りが速いほど早く終わるモーションに合わせて詰める。
            // ここを詰めないと、速いほど「モーションは終わったのに猶予だけ長く残る」ことになる。
            comboChainDeadline = ComboFlowClock.Now
                + comboChainWindowSeconds / ResolveActiveAttackAnimSpeed();
        }
        else
        {
            comboChainDeadline = float.MaxValue;
            comboStep = 0;
        }

    }

    bool IsAnimatorInAttackState()
    {
        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return false;

        int layer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(layer);
        if (st.IsTag(attackStateTag) || StateNameMatchesComboState(st))
            return true;
        AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
        if (next.IsTag(attackStateTag) || StateNameMatchesComboState(next))
            return true;
        return false;
    }

    bool StateNameMatchesComboState(AnimatorStateInfo info)
    {
        if (!string.IsNullOrEmpty(attackStateName) && info.IsName(attackStateName))
            return true;
        if (!string.IsNullOrEmpty(attack2StateName) && info.IsName(attack2StateName))
            return true;
        if (string.IsNullOrEmpty(attack2StateName)
            && !string.IsNullOrEmpty(attackTrigger2Name)
            && attackTrigger2Name != attackTriggerName
            && info.IsName(attackTrigger2Name))
            return true;
        if (!string.IsNullOrEmpty(attack3StateName) && info.IsName(attack3StateName))
            return true;
        if (!string.IsNullOrEmpty(attackTrigger3Name) && info.IsName(attackTrigger3Name))
            return true;
        return false;
    }

    bool WasAttackPressedThisFrame()
    {
        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return false;

        if (attackAction != null && attackAction.action != null
            && attackAction.action.WasPressedThisFrame())
            return true;

        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Attack))
            return true;

        if (!allowMouseFallback)
            return false;

        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.wasPressedThisFrame;
    }

    /// <summary>
    /// 攻撃ボタンを押し続けているか（外向け）。
    ///
    /// 杖の「押し続けて溜める」は入力の持続を見ないと成立しないが、入力の所在は
    /// このクラスにまとまっている（アクション参照・マウスのフォールバック・
    /// 入力を塞ぐゲートの3つを1か所で解いている）。杖側が自前で Mouse を読むと、
    /// ゲートを無視して溜め続ける経路が静かに生える ―― 読み口だけ開ける。
    /// </summary>
    public bool IsAttackButtonHeld => IsAttackHeld();

    bool IsAttackHeld()
    {
        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return false;

        if (attackAction != null && attackAction.action != null
            && attackAction.action.IsPressed())
            return true;

        if (ProjectInputActions.IsPressed(ProjectInputActions.Attack))
            return true;

        if (!allowMouseFallback)
            return false;

        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.isPressed;
    }

    void TryApplyMeleeHitRecoil(Vector3 enemyCenter)
    {
        if (hitboxRelay != null)
        {
            hitboxRelay.ApplyRecoilFromEnemyCenter(enemyCenter);
            return;
        }

        SimplePlayerController mover = this.GetComponentOrNull<SimplePlayerController>()
            ?? GetComponentInParent<SimplePlayerController>();
        if (mover == null)
            return;

        Vector3 dir = transform.root.position - enemyCenter;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f)
            dir = -transform.forward;
        else
            dir.Normalize();

        mover.ApplySwordHitRecoil(dir, 1.2f);
    }

    public bool NotifySwordHit(Collider other)
    {
        if (!hitboxActive || other == null)
            return false;

        Collider damageCollider = ResolvePlayerWeaponDamageCollider(other);
        if (damageCollider == null)
        {
            // 敵ではない＝壁・地形・置物。材質に応じたヒットエフェクトだけ出す。
            TrySpawnSurfaceImpact(other);
            return false;
        }

        if (!ApplyDamageIfNeeded(damageCollider))
            return false;

        GlobalSwordHit?.Invoke(damageCollider);
        return true;
    }

    /// <summary>
    /// 武器トリガーが触れたコライダーから、ダメージ対象だけを返す（固体・警戒ボックスは除外）。
    /// </summary>
    static Collider ResolvePlayerWeaponDamageCollider(Collider other)
    {
        if (other == null)
            return null;

        if (other.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
            return other;

        // 属性鉱石も壺と同じく「壊せる置物」として通す。
        if (other.GetComponentInParent<IOreHittable>() != null)
            return other;

        if (EnemyHurtVolume.TryGetFromCollider(other, out _, out Collider hurtCol))
            return hurtCol;

        if (EnemySolidBody.IsBlockingCollider(other))
        {
            EnemyHurtVolume hurtOnBody = other.GetComponentInParent<EnemyHurtVolume>();
            if (hurtOnBody != null
                && hurtOnBody.HurtCollider != null
                && EnemyHurtVolume.TryGetFromCollider(hurtOnBody.HurtCollider, out _, out Collider resolved))
                return resolved;

            return null;
        }

        if (EnemySwordDamageExclusionVolume.ShouldIgnoreColliderForPlayerWeaponDamage(other))
            return null;

        if (other.GetComponent<BodyPart>() != null || other.GetComponentInParent<BodyPart>() != null)
            return other;

        return null;
    }

    [Header("スキルキャンセル")]
    [Tooltip("ON: 近接の後隙（判定窓が閉じたあと）にスキル入力で割り込める。スキル後隙→近接も同じ設定で切る。")]
    [SerializeField] bool allowSkillCancel = true;

    PlayerDrainHoleSkill _drainHoleForGate;
    bool _drainHoleResolved;

    bool DrainHoleBlocksMelee
    {
        get
        {
            if (npcCompanionMode)
                return false;
            if (!_drainHoleResolved)
            {
                _drainHoleForGate = GetComponentInChildren<PlayerDrainHoleSkill>(true);
                _drainHoleResolved = true;
            }
            return _drainHoleForGate != null && _drainHoleForGate.IsBusyForMelee;
        }
    }

    PlayerSwordQiSkill _swordQiForCancel;
    static readonly int LocomotionStateHash = Animator.StringToHash("Idle Walk Run Blend");

    /// <summary>近接の後隙をスキルで切ってよいか。回避キャンセルと同じ条件（当てたあとだけ）。</summary>
    public bool CanCancelIntoSkill =>
        allowSkillCancel
        && !npcCompanionMode
        && !_singleAttackWeapon
        && !_upperBodyCastWeapon
        && !_dashAttackSwingActive
        && !IsClawRushSwing
        && AttackMotionActiveNow
        && !ActiveStageIsDodgeOnlyCancel
        && hitboxWindowOpenedThisSwing
        && !hitboxActive;

    /// <summary>スキルが始まると決まったあとに呼ぶ。近接を畳み、段は捨てる（スキルは段を持ち越さない設計）。</summary>
    public void CancelAttackForSkill()
    {
        if (!AttackMotionActiveNow && !attackRequested)
            return;

        hasBufferedMeleeAttack = false;
        ResetAttackTriggers();
        ForceEndAttackMotion(clearComboDeadline: true);

        // 全身の攻撃ステートに残ると、下半身が剣を振り続けたままスキルの上半身だけ重なる。移動ステートへ戻す。
        if (animator != null && animator.HasState(0, LocomotionStateHash))
            animator.CrossFadeInFixedTime(LocomotionStateHash, 0.06f, 0);
    }

    /// <summary>スキルの後隙を近接で切る。切れたら true（このあと通常どおり攻撃を始める）。</summary>
    bool TryCancelSkillRecoveryForMelee()
    {
        if (!allowSkillCancel || npcCompanionMode)
            return false;
        if (_swordQiForCancel == null)
            _swordQiForCancel = GetComponent<PlayerSwordQiSkill>();
        return _swordQiForCancel != null && _swordQiForCancel.TryCancelRecoveryForMelee();
    }

    /// <summary>被弾・時間切れで段を 0 に戻す。ComboFlowState から呼ばれる。</summary>
    public void ResetComboStack()
    {
        comboStep = 0;
    }

    /// <summary>次に出る段（0=1 段目…2=3 段目）。表示用。</summary>
    public int PendingComboStageIndex => Mathf.Clamp(comboStep, 0, 2);

    [Header("回避キャンセル")]
    [Tooltip("ON: 攻撃の後隙（判定窓が閉じたあと）に回避を割り込ませられる。")]
    [SerializeField] bool allowDodgeCancel = true;
    [Tooltip("ON: 回避で切ったあとも、猶予内なら続きの段から出す。OFF: 1段目に戻る。")]
    [SerializeField] bool keepComboStageOnDodgeCancel = true;

    /// <summary>
    /// いま回避に割り込ませてよいか。判定窓が一度開いて閉じたあと（＝あとは戻るだけの後隙）だけ true。
    /// 当たる前に切れて空打ちになるのを防ぐ。窓が複数ある技（裂爪ラッシュ）とダッシュ攻撃は対象外。
    /// </summary>
    public bool CanCancelIntoDodge =>
        allowDodgeCancel
        && !npcCompanionMode
        && !_singleAttackWeapon
        && !_upperBodyCastWeapon
        && !_dashAttackSwingActive
        && !IsClawRushSwing
        && AttackMotionActiveNow
        && ((hitboxWindowOpenedThisSwing && !hitboxActive) || _attackAnimHoldScale <= 0f);   // 刀の構え（止めている間）も回避で解ける

    /// <summary>
    /// 回避が始まると決まったあとに呼ぶ。攻撃モーションを畳み、段は設定に応じて残す。
    /// 後始末は被弾キャンセルと同じ <see cref="ForceEndAttackMotion"/> を通す。
    /// </summary>
    public void CancelAttackForDodge()
    {
        if (!AttackMotionActiveNow && !attackRequested)
            return;

        hasBufferedMeleeAttack = false;
        ResetAttackTriggers();
        ForceEndAttackMotion(clearComboDeadline: !keepComboStageOnDodgeCancel);
    }

    /// <summary>
    /// 残った攻撃トリガーを消す。残ると回避から戻った直後に勝手に振り出す。
    /// </summary>
    void ResetAttackTriggers()
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        if (!string.IsNullOrEmpty(attackTriggerName))
            animator.ResetTrigger(attackTriggerName);
        if (!string.IsNullOrEmpty(attackTrigger2Name))
            animator.ResetTrigger(attackTrigger2Name);
        if (!string.IsNullOrEmpty(attackTrigger3Name))
            animator.ResetTrigger(attackTrigger3Name);
    }

    float _finisherWindowOverrideMin = -1f;
    float _finisherWindowOverrideMax = -1f;
    readonly float[] _stageHitWindowMin = { -1f, -1f, -1f };
    readonly float[] _stageHitWindowMax = { -1f, -1f, -1f };
    readonly float[] _stageComboGate = { -1f, -1f, -1f };

    /// <summary>
    /// 段（0〜2）ごとの当たり窓と、次の攻撃を受け付け始める時間（どちらも正規化時間）を武器側から決める。
    /// 負の値はその段を既定に戻す。刀（KatanaFx）が新しいクリップの斬りのコマに合わせるのに使う。2026-10-10
    /// </summary>
    public void SetStageTiming(int stage, float hitMin, float hitMax, float comboGate)
    {
        if (stage < 0 || stage > 2) return;
        if (hitMin < 0f || hitMax < 0f) { _stageHitWindowMin[stage] = -1f; _stageHitWindowMax[stage] = -1f; }
        else { _stageHitWindowMin[stage] = Mathf.Clamp01(Mathf.Min(hitMin, hitMax)); _stageHitWindowMax[stage] = Mathf.Clamp01(Mathf.Max(hitMin, hitMax)); }
        _stageComboGate[stage] = comboGate < 0f ? -1f : Mathf.Clamp01(comboGate);
    }

    readonly bool[] _stageDodgeOnlyCancel = new bool[3];

    /// <summary>この段は回避でしか切れない（スキルでは切れない。攻撃は受付時間で決める）。刀の 2 撃目の納刀 2026-10-10</summary>
    public void SetStageDodgeOnlyCancel(int stage, bool on)
    {
        if (stage < 0 || stage > 2) return;
        _stageDodgeOnlyCancel[stage] = on;
    }

    bool ActiveStageIsDodgeOnlyCancel =>
        activeComboStageIndex >= 0 && activeComboStageIndex < 3 && _stageDodgeOnlyCancel[activeComboStageIndex];

    /// <summary>押されて覚えている次の攻撃を捨てる（刀: 構えを解いたクリップが、そのまま 1 撃目に繋がらないように）。</summary>
    public void ClearBufferedMeleeAttack()
    {
        hasBufferedMeleeAttack = false;
    }

    bool _weaponSuppressSwordGhost;

    /// <summary>刀の残像（刀のメッシュの写し）を出さない。武器が自分で剣閃を描くとき（刀の居合い 2026-10-11）。</summary>
    public void SetSwordGhostSuppressed(bool on) => _weaponSuppressSwordGhost = on;

    bool _comboTimingFromData;

    /// <summary>
    /// 装備中の武器の <see cref="ItemData.comboTiming"/> を段ごとの値へ入れ直す（2026-10-11）。
    /// 武器のスクリプトが <see cref="IWeaponComboTimingOverride"/> を持っていれば、その上書きも足す。
    /// データが無い武器では何もしない（前の武器がデータで入れた値だけは消す）。武器のスクリプトが自分の都合で呼んでもよい。
    /// </summary>
    public void RefreshWeaponComboTiming()
    {
        WeaponComboTiming t = _equippedWeaponData != null ? _equippedWeaponData.comboTiming : null;
        if (t == null)
        {
            if (_comboTimingFromData)
                ResetStageTimingValues();
            _comboTimingFromData = false;
            return;
        }
        ResetStageTimingValues();
        _comboTimingFromData = true;
        IWeaponComboTimingOverride[] overrides = GetComponentsInChildren<IWeaponComboTimingOverride>(false);
        for (int i = 0; i < 3; i++)
        {
            WeaponComboTiming.Stage s = t.Get(i);
            if (s == null)
                continue;
            float lo = s.hitWindow.x, hi = s.hitWindow.y, gate = s.comboGate;
            for (int k = 0; k < overrides.Length; k++)
                overrides[k].ModifyStageTiming(i, ref lo, ref hi, ref gate);
            SetStageTiming(i, lo, hi, gate);
            SetStageSwingStart(i, s.swingStart);
            SetStageLungeScale(i, s.lungeScale);
            SetStageLungeAccelerationScale(i, s.lungeAccelScale);
            SetStageLungeDurationScale(i, s.lungeDurationScale);
            SetStageStepDustDisabled(i, s.disableStepDust);
            SetStageDodgeOnlyCancel(i, s.dodgeOnlyCancel);
        }
    }

    void ResetStageTimingValues()
    {
        for (int i = 0; i < 3; i++) { _stageHitWindowMin[i] = -1f; _stageHitWindowMax[i] = -1f; _stageComboGate[i] = -1f; _stageSwingStartN[i] = -1f; _stageDodgeOnlyCancel[i] = false; _stageLungeScale[i] = 1f; _stageLungeAccelScale[i] = 1f; _stageLungeDurScale[i] = 1f; _stageStepDustOff[i] = false; }
    }

    public void ClearStageTiming()
    {
        _weaponSuppressSwordGhost = false;
        for (int i = 0; i < 3; i++) { _stageHitWindowMin[i] = -1f; _stageHitWindowMax[i] = -1f; _stageComboGate[i] = -1f; _stageSwingStartN[i] = -1f; _stageDodgeOnlyCancel[i] = false; _stageLungeScale[i] = 1f; _stageLungeAccelScale[i] = 1f; _stageLungeDurScale[i] = 1f; _stageStepDustOff[i] = false; }
        _pendingSwingFxStage = -1;
    }

    readonly float[] _stageSwingStartN = { -1f, -1f, -1f };
    // 2026-10-10 武器側から段ごとに: 踏み込みの距離の倍率（段別テーブルの値に掛ける）・踏み込みの埃を出さない
    readonly float[] _stageLungeScale = { 1f, 1f, 1f };
    readonly float[] _stageLungeAccelScale = { 1f, 1f, 1f };
    readonly float[] _stageLungeDurScale = { 1f, 1f, 1f };
    readonly bool[] _stageStepDustOff = { false, false, false };

    /// <summary>段ごとの踏み込み距離の倍率（武器側。刀はもっと前へ出る）。1 で既定。</summary>
    public void SetStageLungeScale(int stage, float scale)
    {
        if (stage < 0 || stage > 2) return;
        _stageLungeScale[stage] = Mathf.Max(0f, scale);
    }
    float ResolveWeaponStageLungeScale(int stage) => stage >= 0 && stage < 3 ? _stageLungeScale[stage] : 1f;

    /// <summary>段ごとの踏み込みの加速の倍率（武器側。刀は斬りに合わせて一気に出る）。1 で既定。</summary>
    public void SetStageLungeAccelerationScale(int stage, float scale)
    {
        if (stage < 0 || stage > 2) return;
        _stageLungeAccelScale[stage] = Mathf.Max(0.1f, scale);
    }
    float ResolveWeaponStageLungeAccelScale(int stage) => stage >= 0 && stage < 3 ? _stageLungeAccelScale[stage] : 1f;

    /// <summary>段ごとの踏み込みの時間の倍率（武器側。段別テーブルの値に掛ける。小さいほど速く踏み込む。刀の居合い 2026-10-11）。1 で既定。</summary>
    public void SetStageLungeDurationScale(int stage, float scale)
    {
        if (stage < 0 || stage > 2) return;
        _stageLungeDurScale[stage] = Mathf.Clamp(scale, 0.1f, 4f);
    }
    float ResolveWeaponStageLungeDurationScale(int stage) => stage >= 0 && stage < 3 ? _stageLungeDurScale[stage] : 1f;

    /// <summary>段ごとの踏み込みの埃を止める（武器側。刀の 3 段目は跳び斬りではないので床に埃を出さない）。</summary>
    public void SetStageStepDustDisabled(int stage, bool off)
    {
        if (stage < 0 || stage > 2) return;
        _stageStepDustOff[stage] = off;
    }
    bool IsWeaponStageStepDustDisabled(int stage) => stage >= 0 && stage < 3 && _stageStepDustOff[stage];
    int _pendingSwingFxStage = -1;

    /// <summary>段ごとの「刃が走り出す」正規化時間。ここで振りの音・軌跡・弧を出す。0 以下で既定（攻撃の出だし）。</summary>
    public void SetStageSwingStart(int stage, float normalized)
    {
        if (stage < 0 || stage > 2) return;
        _stageSwingStartN[stage] = normalized;
    }

    void TickPendingSwingFx()
    {
        int st = _pendingSwingFxStage;
        if (st < 0)
            return;
        if (!AttackMotionActiveNow || activeComboStageIndex != st)
        {
            _pendingSwingFxStage = -1;
            return;
        }
        float n = GetActiveStageNormalizedTimeForHitbox();
        if (n < _stageSwingStartN[st])
            return;
        _pendingSwingFxStage = -1;
        PlaySwordSwingSoundAtAttackStart();
        BeginSwordTrail(st);
        SpawnSwingVfx(st);
    }

    /// <summary>
    /// 3 段目の当たり窓（正規化時間）を武器側から上書きする。3 段目のクリップを差し替えた武器が、
    /// 打撃の位置に窓を合わせるために使う（例: <see cref="BanjaBladeFx"/>）。外すときは <see cref="ClearFinisherHitWindowOverride"/>。
    /// </summary>
    public void SetFinisherHitWindowOverride(float normMin, float normMax)
    {
        _finisherWindowOverrideMin = Mathf.Clamp01(Mathf.Min(normMin, normMax));
        _finisherWindowOverrideMax = Mathf.Clamp01(Mathf.Max(normMin, normMax));
    }

    public void ClearFinisherHitWindowOverride()
    {
        _finisherWindowOverrideMin = -1f;
        _finisherWindowOverrideMax = -1f;
    }

    /// <summary>いま当たり判定の窓が開いているか。刃のリボン用。</summary>
    public bool IsHitboxWindowOpen => hitboxActive;

    /// <summary>いま使っている武器の当たり判定。刃のリボンの取り付け先。</summary>
    public Collider CurrentWeaponHitbox => swordHitbox;

    /// <summary>流れが続くほど伸びる倍率。仲間コピーには掛けない。</summary>
    /// <summary>
    /// 流れの会心率で抽選し、当たれば会心の印を付ける（2026-10-12）。倍率は Health が 1 回だけ掛ける。
    /// 仲間（NPC）は流れを持たないので引かない。
    /// </summary>
    DamageHitContext RollFlowCritical(DamageHitContext context)
    {
        if (npcCompanionMode || context.IsCritical)
            return context;
        // 流れの会心率 ＋ 武器のオプションの会心率（2026-10-12）。合計に上限を置く。
        // 2026-11-18 素の会心率（PlayerCritRules.BaseChance）も足す。計算は PlayerCritRules に一本化
        float chance = PlayerCritRules.CurrentChance();
        if (chance > 0f && UnityEngine.Random.value < chance)
            return context.WithCritical(true);
        return context;
    }

    /// <summary>
    /// 武器のオプション（2026-10-12）を当てた後に効かせる: 与えたダメージの吸収（回復）と毒。
    /// 実際に減った HP で数える（防御・ダウン・会心の後の値）。仲間は持たない。
    /// </summary>
    void ApplyWeaponAffixesAfterHit(Health target, float hpBefore)
    {
        if (npcCompanionMode || target == null)
            return;

        WeaponAffixSet affixes = PlayerWeaponAffixState.Current;
        if (affixes.IsEmpty)
            return;

        float dealt = Mathf.Max(0f, hpBefore - target.CurrentHealth);
        if (affixes.LifeStealRatio > 0f && dealt > 0f)
        {
            Health self = GetComponentInParent<Health>();
            if (self != null && self != target && !self.IsDead)
                self.Heal(dealt * affixes.LifeStealRatio);
        }

        if (affixes.PoisonChance > 0f && !target.IsDead && UnityEngine.Random.value < affixes.PoisonChance)
        {
            ElementCatalog.Entry poison = ElementCatalog.Instance.Get(ElementKind.Poison);
            if (poison != null)
                EnemyElementStatus.ApplyPoison(
                    target, transform.root, poison.poisonMaxHpRatio, poison.poisonTickInterval,
                    poison.poisonSeconds, poison.poisonBossScale);
        }
    }

    float ResolveComboFlowDamageMultiplier()
    {
        return npcCompanionMode ? 1f : ComboFlowState.DamageMultiplier;
    }

    /// <summary>素手（武器なし）の当たりを処理している最中。ゴロツキの殻が拳を止めるのに使う（2026-11-14）。</summary>
    public static bool BareHandHitInProgress { get; private set; }

    bool ApplyDamageIfNeeded(Collider other)
    {
        // 属性鉱石。ダメージ量ではなく武器種で削る（剣 2 / 拳 1 / 杖 0）。SimpleSwordAttack.Elements.cs
        IOreHittable ore = other.GetComponentInParent<IOreHittable>();
        if (ore != null)
            return ApplyOreHitIfNeeded(ore, other);

        // 最小版（2026-11-12 本人「拳ではダメージはないけど、攻撃してる時と変わらない処理の仕方で、ただ攻撃力を 0 に」）:
        // 素手は攻撃力 0。当たりの処理（手応え・のけぞり・押し戻し）は普段どおり通す
        // → 2026-11-14 素手もふつうにダメージを計算する（BareHandZeroPower は false）。殻が割れていないゴロツキだけ 0（GorotsukiShellPlates）
        bool zeroPowerFist = _usingBasePunchAttacks && SpellEaterMinimalRules.BareHandZeroPower && !npcCompanionMode;
        bool bareFist = _usingBasePunchAttacks && !npcCompanionMode;
        // 0 ダメージでも「当たった」として通して、数字の「0」を出す（2026-11-14 本人「ちゃんと 0 ダメージの時も 0 にしたい」）
        bool allowZero = !npcCompanionMode;

        // ダッシュ攻撃はここで倍率を掛ける（ばらつき計算より前なので、振れ幅も倍率に追従する）。
        float baseDamage = zeroPowerFist ? 0f : ResolveDamagePerHit() * DashAttackDamageMultiplierNow;
        if (baseDamage <= 0f && !zeroPowerFist)
            return false;

        float damage = zeroPowerFist ? 0f : RollDamageForCurrentComboStage(baseDamage);
        if (damage <= 0f && !zeroPowerFist)
            return false;

        if (other.transform.root == transform.root)
            return false;

        PotCrusherCore.PotBreakable pot = other.GetComponentInParent<PotCrusherCore.PotBreakable>();
        if (pot != null)
        {
            int potId = pot.GetInstanceID();
            if (!hitTargetIdsThisSwing.Add(potId))
                return false;

            Vector3 hitPoint = ResolveMeleeHitPoint(other);
            Vector3 impactDirection = hitPoint - transform.root.position;
            if (impactDirection.sqrMagnitude < 0.0001f)
                impactDirection = transform.root.forward;

            float impactStrength = Mathf.Clamp(1f + ActiveComboStageIndex * 0.2f, 1f, 1.4f);
            pot.ApplyDamage(damage, hitPoint, impactDirection.normalized, impactStrength);
            return true;
        }

        BodyPart bodyPart = other.GetComponentOrNull<BodyPart>() ?? other.GetComponentInParent<BodyPart>();
        if (bodyPart != null)
        {
            int bodyId = bodyPart.GetInstanceID();
            if (!hitTargetIdsThisSwing.Add(bodyId))
                return false;

            var hitContext = DamageHitContext.AtPoint(
                ResolveMeleeHitPoint(other),
                ActiveComboStageIndex,
                transform).WithPenetration(ResolvePenetrationPerHit());
            // 属性鉱石のバフ × 武器の対応属性（雷なら会心）。スキル・魔法はここを通らないので乗らない。
            hitContext = RollFlowCritical(hitContext);
            ElementMask partElements = ResolveWeaponElements();
            hitContext = hitContext.WithElements(partElements);
            float partDamage = ElementWeaponEnchant.ModifyDamage(partElements, damage, ref hitContext);
            Health partHealthBefore = bodyPart.GetComponentInParent<Health>();
            float partHpBefore = partHealthBefore != null ? partHealthBefore.CurrentHealth : 0f;
            Health.ZeroDamageHitAllowed = allowZero;
            BareHandHitInProgress = bareFist;
            try { bodyPart.OnHit(partDamage, in hitContext); }
            finally { Health.ZeroDamageHitAllowed = false; BareHandHitInProgress = false; }
            Health linkedHealth = bodyPart.GetComponentInParent<Health>();
            if (linkedHealth != null && !linkedHealth.WouldBlockIncomingDamage(in hitContext))
            {
                _hitElements = partElements;
                ApplyHitFeedbackAfterDamage(linkedHealth, partDamage, hitContext);
                _hitElements = ElementMask.None;
                ElementWeaponEnchant.ApplyAfterHit(linkedHealth, partElements, transform, hitContext.WorldHitPoint ?? linkedHealth.transform.position);
                ApplyWeaponAffixesAfterHit(linkedHealth, partHpBefore);
            }
            if (!npcCompanionMode)
                PlayerCombatEngagementTracker.NotifyPlayerHitEnemy();
            return true;
        }

        Health health = other.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return false;

        int targetId = health.GetInstanceID();
        if (!hitTargetIdsThisSwing.Add(targetId))
            return false;

        var context = DamageHitContext.AtPoint(
            ResolveMeleeHitPoint(other),
            ActiveComboStageIndex,
            transform).WithPenetration(ResolvePenetrationPerHit());
        // 属性鉱石のバフ × 武器の対応属性（雷なら会心）。スキル・魔法はここを通らないので乗らない。
        context = RollFlowCritical(context);
        ElementMask elements = ResolveWeaponElements();
        context = context.WithElements(elements);
        damage = ElementWeaponEnchant.ModifyDamage(elements, damage, ref context);
        float hpBefore = health.CurrentHealth;
        // スキルでしか倒せない敵（幽霊系）に通常攻撃が弾かれたときは、
        // 血・ダウンゲージ・のけぞり・ヒットストップなどの手応え演出を出さない（無効の×だけ表示）。
        // 「効いたか」は Health 自身に聞く（2026-10-16）。以前はガードだけを別に問い合わせていたので、
        // 無敵・演出中などで弾かれたときにも手応えが出ていた。
        Health.ZeroDamageHitAllowed = allowZero;   // 0 ダメージ（殻に止められた拳など）も「当たった」として処理して「0」を出す
        BareHandHitInProgress = bareFist;
        bool applied;
        try { applied = health.TryTakeDamage(damage, in context); }
        finally { Health.ZeroDamageHitAllowed = false; BareHandHitInProgress = false; }
        if (applied)
        {
            _hitElements = elements;
            ApplyHitFeedbackAfterDamage(health, damage, context);
            _hitElements = ElementMask.None;
            ElementWeaponEnchant.ApplyAfterHit(health, elements, transform, context.WorldHitPoint ?? health.transform.position);
            ApplyWeaponAffixesAfterHit(health, hpBefore);
        }
        if (!npcCompanionMode)
            PlayerCombatEngagementTracker.NotifyPlayerHitEnemy();
        return true;
    }

    void ApplyHitFeedbackAfterDamage(Health health, float damage, DamageHitContext hitContext)
    {
        // 大技の溜め中の敵は剣では止まらない（ダメージは通る）。止めるなら吸うかスキル。2026-10-21
        if (!EnemySwordPoise.TryAbsorbSwordHit(health))
        {
            EnemyPlayerSwordHitReaction.ApplyAfterPlayerMeleeHit(health, ResolveDownPointPerHit());
            ApplyEnemyKnockbackIfEnabled(health);
        }
        Vector3 hitPoint = hitContext.WorldHitPoint ?? health.transform.position;
        PlayMeleeHitFeedback(hitPoint, ActiveComboStageIndex, health.transform);
        PlayMeleeHitSound(hitPoint, ActiveComboStageIndex);
        GamepadHaptics.PulseMeleeHit(ActiveComboStageIndex >= 2);
    }

    WeaponBloodDriver _weaponBlood;

    /// <summary>今の一撃に乗っている属性（ヒットエフェクトを属性の見た目にする。2026-10-12）。当たりの演出の間だけ入る。</summary>
    ElementMask _hitElements;

    void PlayMeleeHitFeedback(Vector3 hitPoint, int comboStageIndex, Transform victim = null)
    {
        // 2026-10-03: 血しぶきもヒットエフェクトと同じ『敵の体の、こちらを向いた面』から出す
        // 2026-10-11: ヒットエフェクト・強いヒットエフェクトも、血しぶきとまったく同じ点に出す（自分「血のエフェクトと同じ場所に出るようにすれば？」）。
        //             点は 1 回だけ求めて全部に渡す（別々に求めると、武器ごとの当たり判定の違いでずれて、ヒットエフェクトだけ顔に出ていた）
        Vector3 fxPoint = ResolveImpactVfxPoint(hitPoint, victim);
        SpawnBloodHitEffect(fxPoint, comboStageIndex, victim);
        if (_weaponBlood != null)
            _weaponBlood.NotifyHit(victim, comboStageIndex);
        SpawnStageImpactVfx(comboStageIndex, fxPoint, victim, pointResolved: true);

        if (comboStageIndex >= 2)
            SpawnFinisherHitEffect(fxPoint);

        bool killedEnemy = victim != null
            && victim.TryGetComponent(out Health health)
            && health.IsDead;
        if (killedEnemy)
            return;

        // 撃破していないときだけ。撃破は CombatHitStop 側が担当する。
        PlayStageImpactCamera(comboStageIndex, hitPoint);
        float stageStop = ResolveStageHitStop(comboStageIndex) * ClawRushHitStopScale;
        // 2026-10-25: 3 段目（フィニッシュ）は「一瞬止める → スロー → 戻す」。1・2 段目は短く止めるだけ。
        bool finisher = comboStageIndex >= 2 && ClawRushHitStopScale >= 0.999f;
        // 止まっている間の演出（敵だけ固めて震わせる・ズームパンチ・インパクトフレーム・音を引く）
        if (!npcCompanionMode)
            HitImpactPresentation.Play(
                finisher ? HitImpactPresentation.Weight.Finisher : HitImpactPresentation.Weight.Normal,
                victim, fxPoint);
        if (CombatHitStop.IsActive)
        {
            // ダウンなど、もっと長い止めが既に掛かっている。剣の短い止めで上書きすると途中で解けるので譲る。
        }
        else if (finisher && !npcCompanionMode && enableHitStopOnDamage)
        {
            CancelHitStop();
            CombatHitStop.RequestFreezeThenSlow(
                ActionSpeedTuning.FinisherFreezeSeconds,
                ActionSpeedTuning.AttackHitStopTimeScale,
                ActionSpeedTuning.FinisherSlowSeconds,
                ActionSpeedTuning.FinisherSlowTimeScale,
                ActionSpeedTuning.SlowRecoverSeconds);
        }
        else
        {
            StartHitStop(stageStop);
        }
    }

    void SpawnBloodHitEffect(Vector3 hitPoint, int comboStageIndex, Transform victim = null)
    {
        if (victim != null && victim.TryGetComponent(out Health health) && health.IsDead)
            return;
        if (!EnemyBloodProfile.TryResolveBlood(victim, out _))
            return;   // 血を出さない敵（2026-10-11）

        if (BloodSplatterSystem.EnsureExists() != null)
        {
            BloodSplatterSystem.Instance.PlayHitBurst(hitPoint, ResolveSlashDirection(hitPoint), comboStageIndex, victim);
            return;
        }

        GameObject prefab = comboStageIndex >= 2 && bloodHitHeavyEffectPrefab != null
            ? bloodHitHeavyEffectPrefab
            : bloodHitEffectPrefab;
        if (prefab == null)
            return;

        Vector3 slashDir = ResolveSlashDirection(hitPoint);
        Vector3 spawnPoint = hitPoint;
        Vector3 surfaceNormal = Vector3.up;

        Vector3 rayOrigin = transform.position + Vector3.up * 1.1f;
        Vector3 rayDir = hitPoint - rayOrigin;
        if (rayDir.sqrMagnitude > 1e-6f
            && Physics.Raycast(
                rayOrigin,
                rayDir.normalized,
                out RaycastHit surfaceHit,
                rayDir.magnitude + 0.4f,
                ~0,
                QueryTriggerInteraction.Collide))
        {
            surfaceNormal = surfaceHit.normal;
            spawnPoint = surfaceHit.point + surfaceNormal * bloodHitSurfaceOffset;
        }
        else
        {
            spawnPoint = hitPoint + Vector3.up * bloodHitSurfaceOffset;
        }

        Quaternion rotation = Quaternion.LookRotation(slashDir, surfaceNormal)
            * Quaternion.Euler(bloodHitEffectEulerOffset);

        GameObject effect = VfxPrefabUtility.Instantiate(prefab, spawnPoint, rotation);
        if (effect == null)
            return;
        VfxFollowTarget.Attach(effect, victim);

        if (bloodHitEffectScale > 0f)
            effect.transform.localScale *= bloodHitEffectScale;
        if (bloodHitEffectLifetimeSeconds > 0f)
            Destroy(effect, bloodHitEffectLifetimeSeconds);
    }

    void BeginSwordTrail(int comboStageIndex)
    {
        if (_singleAttackWeapon)
            return;

        trailActive = true;
        trailDisableAt = float.PositiveInfinity;
        StopSwingGhostRoutine();

        // 残像は3段目だけ。毎回出すと安く見えるし、刃のリボンと二重になる。
        if (comboStageIndex < ghostMinComboStageIndex)
            return;
        // 武器が自分で振りの光を描く（刀の居合いの剣閃）ときは出さない
        if (_weaponSuppressSwordGhost)
            return;

        if (trailEnableDelay <= 0f)
            swingGhostRoutine = StartCoroutine(CoSpawnSwingGhosts());
        else
            swingGhostRoutine = StartCoroutine(CoBeginSwingGhostsAfterDelay(trailEnableDelay));
    }

    IEnumerator CoBeginSwingGhostsAfterDelay(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (!trailActive)
            yield break;

        yield return CoSpawnSwingGhosts();
    }

    IEnumerator CoSpawnSwingGhosts()
    {
        float nextSpawnAt = 0f;
        int spawned = 0;
        int maxSpawns = Mathf.Clamp(maxSwordGhostsPerSwing, 1, 6);

        while (trailActive && spawned < maxSpawns)
        {
            if (Time.unscaledTime >= nextSpawnAt)
            {
                SpawnSwingGhostSnapshot();
                spawned++;
                nextSpawnAt = Time.unscaledTime + swordGhostSpawnIntervalUnscaled;
            }

            yield return null;
        }

        swingGhostRoutine = null;
    }

    void SpawnSwingGhostSnapshot()
    {
        if (weaponGhostSources.Count == 0)
            TryResolveWeaponGhostSourcesFromHitbox();

        for (int i = 0; i < weaponGhostSources.Count; i++)
        {
            MeshRenderer renderer = weaponGhostSources[i];
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;

            CombatGhostAfterimageSpawner.SpawnFromMeshRenderer(
                renderer,
                swordGhostColor,
                swordGhostLifetimeUnscaled,
                this);
        }
    }

    void TryResolveWeaponGhostSourcesFromHitbox()
    {
        if (swordHitbox == null)
            return;

        Transform weaponRoot = swordHitbox.transform;
        while (weaponRoot.parent != null && weaponRoot.parent.name.IndexOf("WeaponPosition", System.StringComparison.OrdinalIgnoreCase) < 0)
            weaponRoot = weaponRoot.parent;

        ConfigureWeaponGhostSources(weaponRoot.gameObject);
    }

    void StopSwingGhostRoutine()
    {
        if (swingGhostRoutine == null)
            return;

        StopCoroutine(swingGhostRoutine);
        swingGhostRoutine = null;
    }

    void ScheduleSwordTrailDisable()
    {
        if (!trailActive)
            return;

        trailDisableAt = PlayerAbsorbState.PlayerClockTime + trailDisableDelay;
    }

    void TickSwordTrail()
    {
        if (!trailActive)
            return;

        if (PlayerAbsorbState.PlayerClockTime >= trailDisableAt)
        {
            trailActive = false;
            StopSwingGhostRoutine();
        }
    }

    void SpawnSwingVfx(int comboStageIndex)
    {
        if (_singleAttackWeapon)
            return;

        // 段別の軌跡＋カメラ（SimpleSwordAttack.ImpactFeedback.cs）。
        // 出せたら以降の従来処理はしない。従来処理は swordHitbox 未設定時に
        // プレイヤーの足元へ VFX を出してしまう。
        if (TryPlayStageSwing(comboStageIndex))
            return;

        GameObject prefab = comboStageIndex >= 2 && swingVfxHeavyPrefab != null
            ? swingVfxHeavyPrefab
            : swingVfxPrefab;
        if (prefab == null)
            return;

        Transform spawnRoot = swordHitbox != null ? swordHitbox.transform : transform;
        Vector3 pos = spawnRoot.TransformPoint(swingVfxPositionOffset);
        Quaternion rot = spawnRoot.rotation * Quaternion.Euler(swingVfxEulerOffset);

        GameObject vfx = VfxPrefabUtility.Instantiate(prefab, pos, rot);
        if (vfx == null)
            return;

        if (swingVfxFollowSword)
            vfx.transform.SetParent(spawnRoot, true);

        var ps = vfx.GetComponent<ParticleSystem>();
        if (ps != null)
            StartCoroutine(CoStopSwingVfx(vfx, ps));
        else
            Destroy(vfx, swingVfxLifetimeSeconds + 1.5f);
    }

    System.Collections.IEnumerator CoStopSwingVfx(GameObject vfx, ParticleSystem ps)
    {
        yield return new WaitForSeconds(swingVfxLifetimeSeconds);
        if (ps != null)
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (vfx != null)
        {
            if (swingVfxFollowSword)
                vfx.transform.SetParent(null);
            Destroy(vfx, 1.5f);
        }
    }

    Vector3 ResolveSlashDirection(Vector3 hitPoint)
    {
        Vector3 dir = swordHitbox != null ? swordHitbox.transform.forward : transform.forward;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
        {
            dir = hitPoint - transform.position;
            dir.y = 0f;
        }

        return dir.sqrMagnitude > 1e-6f ? dir.normalized : transform.forward;
    }

    void SpawnFinisherHitEffect(Vector3 hitPoint)
    {
        if (finisherHitEffectPrefab == null)
            return;

        Vector3 dir = hitPoint - transform.position;
        dir.y = 0f;
        Quaternion rotation = dir.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(dir.normalized, Vector3.up)
            : Quaternion.identity;
        rotation *= Quaternion.Euler(finisherHitEffectEulerOffset);

        GameObject effect = VfxPrefabUtility.Instantiate(finisherHitEffectPrefab, hitPoint, rotation);
        if (effect == null)
            return;

        if (finisherHitEffectScale > 0f)
            effect.transform.localScale *= finisherHitEffectScale;
        if (finisherHitEffectLifetimeSeconds > 0f)
            Destroy(effect, finisherHitEffectLifetimeSeconds);
    }

    void StartHitStop(float durationUnscaled)
    {
        if (npcCompanionMode || !enableHitStopOnDamage || durationUnscaled <= 0f)
            return;

        // スピードアクション化（2026-10-25）: 当てた瞬間だけ長く・深く止める。ActionSpeedTuning で調整。
        // 普通の当たりは短く（連打のテンポを落とさない）。フィニッシュは別口（止め＋スロー）。
        durationUnscaled = Mathf.Clamp(durationUnscaled,
            ActionSpeedTuning.NormalHitStopMinSeconds, ActionSpeedTuning.NormalHitStopMaxSeconds);

        if (hitStopRoutine != null)
            CancelHitStop();
        hitStopRoutine = StartCoroutine(CoHitStop(durationUnscaled));
    }

    IEnumerator CoHitStop(float durationUnscaled)
    {
        // 基準値は「通常速度のときだけ」保存する。
        // 被弾ヒットストップ（PlayerHitImpact → CombatHitStop）や吸収スローで
        // 既に timeScale が落ちている最中にここへ入ると、そのスロー値を「通常速度」として
        // 保存してしまい、復帰時に 0.04 などへ戻ってゲーム全体がスローのまま固定される。
        // CombatHitStop / PlayerAbsorbState と同じガードを掛ける。
        float current = Time.timeScale;
        bool atNormalSpeed = current >= 0.9f;
        hitStopSavedTimeScale = atNormalSpeed ? current : 1f;
        hitStopSavedFixedDeltaTime = (atNormalSpeed && Time.fixedDeltaTime > 0f)
            ? Time.fixedDeltaTime
            : 0.02f;

        // 段別演出が有効なら、その段の timeScale を使う（ResolveStageHitStop が予約する）。
        float targetTimeScale = _stageHitStopTimeScale >= 0f ? _stageHitStopTimeScale : hitStopTimeScale;
        targetTimeScale = Mathf.Min(targetTimeScale, ActionSpeedTuning.AttackHitStopTimeScale);
        Time.timeScale = Mathf.Clamp(targetTimeScale, 0.01f, 1f);
        Time.fixedDeltaTime = hitStopSavedFixedDeltaTime * Time.timeScale / hitStopSavedTimeScale;

        // 録画のコマ撮り中も止まって見えるよう、専用の時計で数える（2026-10-25）
        yield return HitStopClock.Wait(durationUnscaled);

        RestoreTimeScaleFromHitStop();
        hitStopRoutine = null;
    }

    void CancelHitStop()
    {
        if (hitStopRoutine == null)
            return;

        StopCoroutine(hitStopRoutine);
        hitStopRoutine = null;
        RestoreTimeScaleFromHitStop();
    }

    void RestoreTimeScaleFromHitStop()
    {
        // 保存値がスロー値に汚染されていても必ず通常速度へ戻す（スロー固定バグ防止）。
        Time.timeScale = hitStopSavedTimeScale >= 0.9f ? hitStopSavedTimeScale : 1f;
        Time.fixedDeltaTime = hitStopSavedFixedDeltaTime > 0f ? hitStopSavedFixedDeltaTime : 0.02f;
    }

    void ApplyEnemyKnockbackIfEnabled(Health health)
    {
        if (health == null || health.IsDead)
            return;

        // 3 段目（フィニッシュ）だけ押す。1・2 段目は今までどおりその場でのけぞらせる。
        if (knockbackOnlyOnFinisherStage && ActiveComboStageIndex < 2)
            return;

        EnemyCombatVitality vitality = health.GetComponentOrNull<EnemyCombatVitality>()
            ?? health.GetComponentInParent<EnemyCombatVitality>(true)
            ?? health.GetComponentInChildren<EnemyCombatVitality>(true);
        if (vitality != null)
            vitality.TryApplyPlayerSwordKnockback(transform.position, ActiveComboStageIndex);
    }

    void PlayMeleeHitSound(Vector3 worldPoint, int comboStageIndex)
    {
        swingMissSoundPlayed = true;

        // 武器ごとの当たり音があればそれだけを鳴らす（何枚も重ねると濁って弱く聞こえるため 1 本にまとめてある）。
        if (TryPlayWeaponSpecificHitSound(worldPoint, comboStageIndex))
            return;

        if (_usingPunchMotions && punchHitSfx != null && punchHitSfx.HasClips)
        {
            AudioClip punchClip = punchHitSfx.GetClipForComboStage(comboStageIndex);
            if (punchClip == null)
                return;

            // 素手も剣と同じ鳴らし方（2D・敵位置）にそろえる。以前は素手だけプレイヤー位置の3Dで、
            // 剣と左右・距離の聞こえ方が違っていた。3Dの距離減衰ぶん小さかったので 0.8 倍で釣り合わせる。
            CombatOneShotAudio.PlayAtPoint(
                punchClip,
                worldPoint,
                punchHitSfx.volume * 0.8f,
                punchHitSfx.pitchMin,
                punchHitSfx.pitchMax,
                GameSfxBus.Sfx,
                true,
                hitSfx.spatialBlend);
            return;
        }

        // レイヤー1: 当たった対象の音（肉）。段別。
        AudioClip clip = hitSfx.PickFleshClipForStage(comboStageIndex);
        if (clip == null)
            return;

        // 敵の位置で鳴らすと、カメラから数m離れた分だけ距離減衰で小さくなる。
        // 命中音は手応えの報酬なので、ほぼ平らに鳴らし、素材の音圧の低さは loudnessGain で補う。
        CombatOneShotAudio.PlayAtPoint(
            clip,
            worldPoint,
            hitSfx.volume * hitSfx.loudnessGain,
            hitSfx.pitchMin,
            hitSfx.pitchMax,
            GameSfxBus.Sfx,
            true,
            hitSfx.spatialBlend);

        // レイヤー0: 衝撃（低音の厚み）。素手の殴り音の手応えを剣にも足す。段が上がるほど重い。
        // 尾を切って重ねる（長い素材をそのまま重ねると濁る）。
        AudioClip impactClip = hitSfx.PickImpactLayerClip();
        if (impactClip != null)
        {
            CombatOneShotAudio.PlayTrimmed(
                impactClip, worldPoint, hitSfx.ImpactLayerVolume(comboStageIndex),
                hitSfx.impactLayerPitch, GameSfxBus.Sfx, hitSfx.spatialBlend, hitSfx.layerTrimSeconds);
        }

        // レイヤー2: 刃自体の鳴り。肉に重ねると厚みが出る。長い素材は尾を切る。
        AudioClip bladeClip = hitSfx.PickBladeLayerClip();
        if (bladeClip == null)
            return;

        float bladeVolume = comboStageIndex >= 2
            ? hitSfx.bladeLayerFinisherVolume
            : hitSfx.bladeLayerVolume;

        CombatOneShotAudio.PlayTrimmed(
            bladeClip, worldPoint, bladeVolume * hitSfx.loudnessGain,
            UnityEngine.Random.Range(hitSfx.pitchMin, hitSfx.pitchMax), GameSfxBus.Sfx, hitSfx.spatialBlend,
            hitSfx.layerTrimSeconds);
    }

    /// <summary>
    /// 装備武器が当たり音を持っていれば鳴らす。素手と同じく 2D・敵位置で鳴らす。
    /// 3 撃目は hitSfxFinisherClips（無ければ通常の音を 1.15 倍）。
    /// </summary>
    bool TryPlayWeaponSpecificHitSound(Vector3 worldPoint, int comboStageIndex)
    {
        ItemData w = _equippedWeaponData;
        if (w == null || w.hitSfxClips == null || w.hitSfxClips.Length == 0)
            return false;

        bool finisher = comboStageIndex >= 2;
        AudioClip[] pool = finisher && w.hitSfxFinisherClips != null && w.hitSfxFinisherClips.Length > 0
            ? w.hitSfxFinisherClips
            : w.hitSfxClips;
        AudioClip clip = pool[UnityEngine.Random.Range(0, pool.Length)];
        if (clip == null)
            return false;

        float volume = Mathf.Max(0f, w.hitSfxVolume);
        if (finisher && pool == w.hitSfxClips)
            volume *= 1.15f;

        CombatOneShotAudio.PlayAtPoint(
            clip, worldPoint, volume,
            hitSfx.pitchMin, hitSfx.pitchMax,
            GameSfxBus.Sfx, true, hitSfx.spatialBlend);
        return true;
    }

    /// <summary>
    /// 判定窓が閉じて誰にも当たらなかったときの音。
    ///
    /// 振り抜き音（<see cref="PlaySwordSwingSoundAtAttackStart"/>）とは別物。
    /// 以前は振り抜き音が <c>swingMissSoundPlayed</c> を立てていたので、この経路は
    /// 永久に素通りしていた（＝空振り専用の音が一度も鳴っていなかった）。
    /// </summary>
    void TryPlaySwingMissSound()
    {
        if (swingMissSoundPlayed || !hitboxWindowOpenedThisSwing || hitTargetIdsThisSwing.Count > 0)
            return;

        swingMissSoundPlayed = true;

        if (missSfx == null || missSfx.missOnlyClips == null || missSfx.missOnlyClips.Length == 0)
            return;

        AudioClip clip = missSfx.missOnlyClips[UnityEngine.Random.Range(0, missSfx.missOnlyClips.Length)];
        if (clip == null)
            return;

        CombatOneShotAudio.PlayAtPoint(
            clip,
            transform.position,
            missSfx.missOnlyVolume,
            missSfx.pitchMin,
            missSfx.pitchMax);
    }

    /// <summary>
    /// 振り抜き音。攻撃を始めた瞬間に鳴る。当たっても当たらなくても鳴る。
    /// ここで <c>swingMissSoundPlayed</c> を立ててはいけない（空振り音を潰す）。
    /// </summary>
    void PlaySwordSwingSoundAtAttackStart()
    {
        // 武器固有の音があるなら、既定クリップが空でも鳴らす。
        bool hasWeaponSwing = _equippedWeaponData != null
            && _equippedWeaponData.swingSfxClips != null
            && _equippedWeaponData.swingSfxClips.Length > 0;

        bool hasSwingVariants = missSfx != null
            && missSfx.swingVariants != null
            && missSfx.swingVariants.Length > 0;

        if (missSfx.clip == null && !hasWeaponSwing && !hasSwingVariants)
            return;

        PlaySwordSwingMissSound();
    }

    /// <summary>
    /// 素振り音。装備武器が固有の音を持っていればそれを優先する（杖を振って剣の音が鳴るのを防ぐ）。
    /// 複数クリップならランダムで選び、ピッチも揺らす。
    /// </summary>
    bool TryPlayWeaponSpecificSwingSound()
    {
        AudioClip[] clips = _equippedWeaponData != null ? _equippedWeaponData.swingSfxClips : null;
        if (clips == null || clips.Length == 0)
            return false;

        AudioClip clip = clips.Length == 1 ? clips[0] : clips[UnityEngine.Random.Range(0, clips.Length)];
        if (clip == null)
            return false;

        float volume = _equippedWeaponData.swingSfxVolume > 0f
            ? _equippedWeaponData.swingSfxVolume
            : missSfx.volume;

        if (missSfx.audioSource != null)
            CombatOneShotAudio.PlayOnSource(missSfx.audioSource, clip, volume, 0.95f, 1.05f);
        else
            CombatOneShotAudio.PlayAtPoint(clip, transform.position, volume, 0.95f, 1.05f);

        WorldCombatSound.Emit(transform.position, 14f, WorldCombatSound.Kind.WeaponSwing, transform);
        return true;
    }

    void PlaySwordSwingMissSound()
    {
        if (TryPlayWeaponSpecificSwingSound())
            return;

        // バリエーションがあればそこから選ぶ。1本きりだと連打で耳につく。
        AudioClip swingClip = missSfx.clip;
        if (missSfx.swingVariants != null && missSfx.swingVariants.Length > 0)
        {
            AudioClip picked = missSfx.swingVariants[UnityEngine.Random.Range(0, missSfx.swingVariants.Length)];
            if (picked != null)
                swingClip = picked;
        }

        if (swingClip == null)
            return;

        if (missSfx.audioSource != null)
        {
            CombatOneShotAudio.PlayOnSource(
                missSfx.audioSource,
                swingClip,
                missSfx.volume,
                missSfx.pitchMin,
                missSfx.pitchMax);
            WorldCombatSound.Emit(transform.position, 14f, WorldCombatSound.Kind.WeaponSwing, transform);
            return;
        }

        CombatOneShotAudio.PlayAtPoint(
            swingClip,
            transform.position,
            missSfx.volume,
            missSfx.pitchMin,
            missSfx.pitchMax);
        WorldCombatSound.Emit(transform.position, 14f, WorldCombatSound.Kind.WeaponSwing, transform);
    }

    float RollDamageForCurrentComboStage(float baseAttack)
    {
        if (damageVariance == null || !damageVariance.UseVariance)
            return baseAttack * ResolveComboFlowDamageMultiplier();

        float rolled = damageVariance.Roll(baseAttack, ActiveComboStageIndex);
        return rolled * ResolveComboFlowDamageMultiplier();
    }

    float ResolveDamagePerHit()
    {
        if (!useUnitStatsAttackPower || unitStats == null)
            return damagePerHit;

        float mult = Mathf.Max(0f, attackPowerMultiplier) * Mathf.Max(0f, equipmentAttackPowerMultiplier);

        // 素手には別倍率を掛ける。
        //
        // UnitStats.Attack は「素の攻撃力 + 装備ボーナス」なので、何も持っていなくても
        // 素の攻撃力（現在 10）がまるごとダメージになる。鉄の剣（+5）を足しても 15 にしか
        // ならず、拳が剣の 2/3 という状態だった。初期装備を配る以上、拳は明確に劣る必要がある。
        //
        // 杖・弓は「殴らない武器」で _meleeWeaponEquipped が false になるため、
        // 判定には「そもそも武器を持っていない」を表す _usingBasePunchAttacks を使う。
        if (_usingBasePunchAttacks)
            mult *= Mathf.Max(0f, unarmedAttackPowerMultiplier);

        return Mathf.Max(0f, unitStats.Attack * mult);
    }

    /// <summary>
    /// このヒットの貫通力。装備武器の weaponPenetration（レア度・個体値解決済み）が UnitStats 経由で入る。
    /// 素手やステータス未参照時は 0＝従来どおり相手の防御がそのまま効く。
    /// </summary>
    float ResolvePenetrationPerHit()
    {
        if (!useUnitStatsAttackPower || unitStats == null)
            return 0f;

        return Mathf.Max(0f, unitStats.Penetration);
    }

    float ResolveDownPointPerHit()
    {
        float basePoint = _meleeWeaponEquipped ? _equippedDownPoint : Mathf.Max(0f, unarmedDownPoint);
        return Mathf.Max(0f, basePoint * DashAttackDownPointMultiplierNow);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (finisherDamageHitboxNormMin > finisherDamageHitboxNormMax)
        {
            float t = finisherDamageHitboxNormMin;
            finisherDamageHitboxNormMin = finisherDamageHitboxNormMax;
            finisherDamageHitboxNormMax = t;
        }
    }
#endif
}
