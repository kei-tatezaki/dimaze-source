using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// バンジャ（剣）の AI。<b>ゴロツキ・ウィザードと同じ「AI 1 本」の作り。</b>
///
/// 以前のバンジャは古い汎用部品（EnemyController＋EnemyNavMeshSimpleTwinDriver＋EnemyAlertOrbitMovement＋
/// 索敵トリガー alert range / attack range）の上に足さばき・構えを積んでいて、部品同士が移動を取り合い、
/// 索敵トリガーに弾が当たるなどの不具合が続いた。移動・攻撃・交戦判定はこの 1 本だけが決める。
///
/// <para><b>交戦判定</b>: <see cref="EnemyStance.EvaluateEngage"/>（視界）＋被弾。見失って数秒で徘徊へ戻る（ゴロツキと同じ）。</para>
///
/// <para><b>交戦中の足さばき</b>（プレイヤーは 5 m/s）</para>
/// <list type="bullet">
/// <item>詰める（<see cref="measureMaxDistance"/> より遠い）: <see cref="runSpeed"/> で走る</item>
/// <item>間合いを測る: 構え（魔法を斬る）＋横歩き。1〜2 秒ごとにすり足。ときどき突進</item>
/// <item>踏み込む: 測り始めて数秒か、<see cref="engageDistance"/> まで寄られたら踏み込んで斬る</item>
/// <item>下がる: 振り終わったら少し下がって、また測る</item>
/// <item>守る: 近くにウィザードがいれば、プレイヤーとの間に立って構える</item>
/// </list>
///
/// 付け足しの部品（狂化 <see cref="EnemyBerserkCaster"/>・ステップ回避 <see cref="EnemyStepDodge"/>・
/// 構え <see cref="EnemyMagicGuardStance"/>・突進 <see cref="EnemyTelegraphedSpinCharge"/>）は
/// <see cref="IEnemyEngagementSource"/> でこの AI の交戦状態を見る。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-55)]
public class BanjaCombatAI : MonoBehaviour, IEnemyEngagementSource, IEnemyAttackBusySource
{
    enum Mode { Roam, Chase, Measure, StepIn, Recover, Cover, Hold }

    [Header("参照（空なら自動取得）")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] Health health;
    [SerializeField] Animator animator;
    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] EnemyStance stance;
    [SerializeField] MeleeDamageHitbox meleeHitbox;
    [SerializeField] EnemyTelegraphedSpinCharge spinCharge;
    [SerializeField] EnemyBerserkCaster berserkCaster;
    [SerializeField] EnemyStepDodge stepDodge;
    [SerializeField] EnemyMagicGuardStance guard;
    [SerializeField] string playerTag = "Player";

    [Header("交戦")]
    [SerializeField, Min(0.5f)] float disengageAfterUnseenSeconds = 4f;

    [Header("間合い（プレイヤーとの水平距離）")]
    [SerializeField, Min(1f)] float measureMaxDistance = 8f;
    [SerializeField, Min(0.5f)] float engageDistance = 3.8f;
    [SerializeField, Min(1f)] float preferredDistance = 5.5f;
    [Tooltip("剣が届く距離。ここまで踏み込んで振る。")]
    [SerializeField, Min(0.5f)] float strikeDistance = 1.9f;

    [Header("速さ（m/s。プレイヤーは 5）")]
    [SerializeField, Min(0.5f)] float runSpeed = 5.5f;
    [SerializeField, Min(0.5f)] float strafeSpeed = 3.2f;
    [SerializeField, Min(0.1f)] float roamSpeed = 1.6f;
    [SerializeField, Min(1f)] float combatAcceleration = 24f;
    [SerializeField, Min(30f)] float turnSpeedDegrees = 540f;

    [Header("すり足（間合いを刻む）")]
    [SerializeField] Vector2 stepIntervalSeconds = new Vector2(1.0f, 2.0f);
    [SerializeField, Min(0.5f)] float stepDistance = 2.5f;
    [SerializeField, Min(0.05f)] float stepSeconds = 0.25f;
    [SerializeField, Range(0f, 1f)] float stepForwardBias = 0.35f;

    [Header("踏み込み・斬り")]
    [SerializeField] Vector2 measureBeforeStepInSeconds = new Vector2(2.2f, 3.8f);
    [SerializeField, Min(1f)] float stepInSpeed = 9f;
    [SerializeField, Min(0.2f)] float stepInMaxSeconds = 0.9f;
    [SerializeField, Min(0.05f)] float attackCooldownSeconds = 1.6f;
    [Tooltip("斬りのモーションの再生速度。ゴロツキと同じく、溜め（扇が満ちる間）をゆっくり見せるために落とす。\n"
        + "Attack Hit Delay Seconds ＝ クリップ上で刃が当たる時刻 ÷ この速度 にすると、扇が満ちた瞬間に刃が届く。")]
    [SerializeField, Range(0.2f, 1.5f)] float attackAnimationSpeed = 1f;
    [Header("斬りの緩急（構えは遅く、振りは速く）")]
    [Tooltip("ON: 斬りのクリップを時間で直接動かす。溜め＝クリップの 0〜Windup Clip End をゆっくり（終わり際で止まるように）、"
        + "振り＝そこから Swing Clip End までを Swing Seconds で一気に、振り抜き＝残りを Follow Through Speed で。")]
    [SerializeField] bool scrubAttackClip = true;
    [Tooltip("溜めの終わり＝剣を振りかぶりきった所（クリップ上の秒）。")]
    [SerializeField, Min(0f)] float attackWindupClipEnd = 0.33f;
    [Tooltip("振り下ろしきった所（クリップ上の秒）。刃先が一番前に出る所。")]
    [SerializeField, Min(0f)] float attackSwingClipEnd = 0.52f;
    [Tooltip("当たりを出し始めるクリップ上の秒。刃が頭の上から前へ降りてきた所（刃先が体の前 2m・肩の高さ）。"
        + "振りかぶっている間（頭の上・後ろ）は当たりを出さない。")]
    [SerializeField, Min(0f)] float attackHitClipStart = 0.43f;
    [Tooltip("振り下ろしきってから当たりを残す秒。")]
    [SerializeField, Min(0f)] float attackHitHoldAfterSwing = 0.04f;
    [Tooltip("1 フレームで溜め・振りを進めてよい最大秒。処理落ち（1 フレーム 0.1〜0.33 秒）で\n"
        + "溜めが一気に飛ばされ、赤い扇が満ちる前に斬られるのを防ぐ。")]
    [SerializeField, Range(0.01f, 0.1f)] float attackStepDtCap = 1f / 30f;
    [Tooltip("赤い扇が満ちきった状態を見せてから振る秒。『満ちた＝来る』が必ず目に入るように。")]
    [SerializeField, Min(0f)] float attackFullTelegraphHoldSeconds = 0.08f;
    [Tooltip("振り下ろしにかける秒。短いほど鋭い。")]
    [SerializeField, Min(0.02f)] float attackSwingSeconds = 0.08f;
    [Tooltip("振りかぶりの緩み。大きいほど早めに振りかぶって、残りは溜めて止まって見える。")]
    [SerializeField, Range(1f, 4f)] float attackWindupEase = 2.2f;
    [Tooltip("振り抜いた後の戻りの再生速度。")]
    [SerializeField, Range(0.5f, 3f)] float attackFollowThroughSpeed = 1.4f;
    [Tooltip("振り下ろしの瞬間に出す斬撃エフェクト（空なら出さない）。")]
    [SerializeField] GameObject attackSwingVfxPrefab;
    [SerializeField] Vector3 attackSwingVfxLocalOffset = new Vector3(0f, 1.3f, 1.2f);
    [SerializeField] Vector3 attackSwingVfxLocalEuler = new Vector3(0f, 0f, 0f);
    [SerializeField, Min(0.1f)] float attackSwingVfxScale = 1.3f;
    [SerializeField, Min(0.1f)] float attackSwingVfxLifetime = 1.5f;
    [Tooltip("Attack を出してから当たりが出るまで（秒）。剣を振り下ろす瞬間に合わせる。")]
    [SerializeField, Min(0f)] float attackHitDelaySeconds = 0.40f;
    [SerializeField, Min(0.05f)] float attackHitDurationSeconds = 0.18f;
    [SerializeField] string attackTrigger = "Attack";
    [SerializeField] string attackStateName = "Attack";
    [SerializeField, Min(0.2f)] float maxAttackAnimationWaitSeconds = 2.5f;
    [Tooltip("溜めの間の向き直り（度/秒）。小さいほど回り込みで避けられる。")]
    [SerializeField, Min(0f)] float attackWindupTurnDegreesPerSecond = 360f;
    [Tooltip("溜め中に魔法を払うため斬りをやめたとき、戻す Animator ステート（Base Layer）。")]
    [SerializeField] string parryReturnStateName = "StrafeLocomotion";
    [Tooltip("ON: 斬りの溜め（赤い扇）の間に魔法が来たら、斬りをやめて払う。OFF: 溜めの間は魔法が通る（撃ちどき）。")]
    [SerializeField] bool parryDuringAttackWindup;

    [Header("斬りの予兆（床の扇）")]
    [SerializeField] bool showMeleeTelegraph = true;
    [Tooltip("ON: 斬りの当たりは『赤い扇の中にいるか』で決める（剣のコライダーでは取らない）。\n"
        + "扇に入っていれば必ず食らい、外にいれば剣がかすっても食らわない。見た目の予兆と当たりが一致する。")]
    [SerializeField] bool slashDamageBySector = true;
    [Tooltip("扇の当たりの高さ（Banja の足元からの m）。これより上下にいるプレイヤーには当たらない。")]
    [SerializeField] Vector2 sectorHitHeightRange = new Vector2(-0.8f, 2.6f);
    [Tooltip("斬りクリップの本体。長さの取得に使う（実行時にクリップ情報が取れないフレームがあり、\n"
        + "長さ 0 になると溜めが飛んで振り始めに当たっていた）。")]
    [SerializeField] AnimationClip attackClip;
    float _knownAttackClipLength;
    Health _playerHealth;
    CharacterController _playerCc;
    [SerializeField, Min(0.5f)] float telegraphRadius = 2.2f;
    [SerializeField, Range(10f, 90f)] float telegraphHalfAngleDegrees = 45f;
    [SerializeField] Color telegraphOutlineColor = new Color(1f, 0.25f, 0.2f, 0.9f);
    [SerializeField] Color telegraphFillColor = new Color(1f, 0.2f, 0.15f, 0.35f);

    [Header("下がる")]
    [SerializeField, Min(0f)] float recoverBackDistance = 2.2f;
    [SerializeField, Min(0.1f)] float recoverSeconds = 0.55f;

    [Header("構えの切り替え（止まっている間だけ構える）")]
    [Tooltip("構えに入るとき、この秒だけ足を止めて構え直す。")]
    [SerializeField, Min(0f)] float guardSettleSeconds = 0.35f;
    [Tooltip("プレイヤーがこれより遠いと、走り続けずに『走る→止まって構える』を繰り返す。")]
    [SerializeField, Min(1f)] float longRangeGuardDistance = 9f;
    [Tooltip("遠いときに一度に走る秒（この間は構えない＝撃ちどき）。")]
    [SerializeField] Vector2 chaseRunBurstSeconds = new Vector2(1.2f, 1.8f);
    [Tooltip("遠いときに立ち止まって構える秒。")]
    [SerializeField] Vector2 holdGuardSeconds = new Vector2(1.6f, 2.4f);
    [Tooltip("立ち止まって構えている間、前へ詰める速さ（歩き）。")]
    [SerializeField, Min(0f)] float holdAdvanceSpeed = 0.9f;
    float _chaseBurst, _holdUntil;

    [Header("ジャンプ斬り（跳んで振り下ろす。地上の斬りより重い）")]
    [SerializeField] bool useJumpAttack = true;
    [Tooltip("この距離（プレイヤーとの水平距離）のとき、間合いを測っている最中に跳ぶ。")]
    [SerializeField] Vector2 jumpAttackRange = new Vector2(4.5f, 7.5f);
    [SerializeField, Range(0f, 1f)] float jumpAttackChancePerDecision = 0.5f;
    [Tooltip("判断する間隔（秒）。構えてからこの秒数以上たってから判断を始める。")]
    [SerializeField, Min(0.1f)] float jumpDecisionIntervalSeconds = 0.8f;
    [SerializeField, Min(0f)] float jumpMinGuardBeforeSeconds = 1.0f;
    [SerializeField, Min(0f)] float jumpAttackCooldownSeconds = 5f;
    [Header("ジャンプ斬り: 時間（赤い円は 溜め＋滞空 の合計で満ち、満ちた瞬間＝着地＝当たり）")]
    [Tooltip("しゃがんで溜める秒。この間は狙いがプレイヤーを追う。")]
    [SerializeField, Min(0.1f)] float jumpWindupSeconds = 0.55f;
    [SerializeField] string jumpCrouchStateName = "JumpCrouch";
    [Tooltip("しゃがみのクリップ（JumpStart）のどこまで使うか（秒）。一番沈んだ所。")]
    [SerializeField, Min(0f)] float jumpCrouchClipEnd = 0.13f;
    [Tooltip("跳んでから着地するまでの秒。跳んだ瞬間に着地点は固定（避けられる）。")]
    [SerializeField, Min(0.2f)] float jumpAirSeconds = 0.65f;
    [Tooltip("一番高い所の高さ（m）。")]
    [SerializeField, Min(0.2f)] float jumpApexHeight = 2.2f;
    [Tooltip("空中の最後のこの秒で剣を振り下ろす（上りの間は振りかぶる）。")]
    [SerializeField, Min(0.02f)] float jumpSlamSwingSeconds = 0.12f;
    [Header("ジャンプ斬り: 距離と当たり")]
    [Tooltip("着地点から、振り下ろした剣が当たる円の中心までの前方距離（m）。プレイヤーがこの円の中心に来るように跳ぶ距離を決める。")]
    [SerializeField, Min(0f)] float jumpSlamForward = 1.1f;
    [Tooltip("跳ぶ距離の下限・上限（m）。壁や NavMesh の縁があればその手前で止める。")]
    [SerializeField] Vector2 jumpTravelRange = new Vector2(1.5f, 6.5f);
    [Tooltip("当たりの円の半径（m）＝床の赤い円。")]
    [SerializeField, Min(0.3f)] float jumpSlamRadius = 1.9f;
    [SerializeField, Min(0.02f)] float jumpHitSeconds = 0.10f;
    [Tooltip("地上の斬りに対するダメージ倍率。")]
    [SerializeField, Min(1f)] float jumpDamageMultiplier = 1.6f;
    [Tooltip("着地後、剣を地面に叩きつけたまま動けない秒（撃ちどき・斬りどき）。")]
    [SerializeField, Min(0f)] float jumpRecoverSeconds = 1.0f;
    [SerializeField, Min(0f)] float jumpWindupTurnDegreesPerSecond = 240f;
    [Header("ジャンプ斬り: 演出")]
    [SerializeField] GameObject jumpLandingVfxPrefab;
    [SerializeField, Min(0.05f)] float jumpLandingVfxScale = 0.6f;
    [SerializeField] AudioClip[] jumpWindupSfx;
    [SerializeField] AudioClip[] jumpTakeoffSfx;
    [SerializeField] AudioClip[] jumpLandSfx;
    [SerializeField, Range(0f, 1f)] float jumpSfxVolume = 0.9f;
    [SerializeField, Range(0f, 0.6f)] float jumpLandShakeAmplitude = 0.22f;
    float _nextJumpAllowed, _nextJumpDecision;
    MeleeDamageHitbox _jumpHitbox;
    bool _jumpAirborne;

    [Header("突進（間合いを測っている間にときどき）")]
    [SerializeField] bool useSpinCharge = true;
    [SerializeField, Range(0f, 1f)] float chargeChancePerDecision = 0.35f;
    [SerializeField, Min(0f)] float chargeCooldownSeconds = 7f;

    [Header("守る")]
    [SerializeField, Min(0.5f)] float wardCoverDistance = 2.4f;
    [SerializeField, Min(0.1f)] float wardRescanSeconds = 0.5f;
    [Tooltip("ウィザードが近くにいるとき、守りに行く確率（判断のたび）。外れたら下の休みの間は守らずに攻める。")]
    [SerializeField, Range(0f, 1f)] float coverChance = 0.5f;
    [Tooltip("1 回守り続ける秒数（最小, 最大）。過ぎたら切り上げて攻めに行く。")]
    [SerializeField] Vector2 coverSecondsRange = new Vector2(3f, 5f);
    [Tooltip("守り終えた後・守らないと決めた後、次に守りを考えるまでの秒数（最小, 最大）。この間は普通に攻める。")]
    [SerializeField] Vector2 coverCooldownRange = new Vector2(6f, 10f);

    [Header("徘徊")]
    [SerializeField, Min(1f)] float roamRadius = 6f;
    [SerializeField] Vector2 roamIdleSeconds = new Vector2(1.5f, 3.5f);

    [Header("足（移動の速さとアニメの歩幅を合わせる）")]
    [Tooltip("ON: 横歩き・歩き・走りのクリップの再生速度を、実際に動いている速さに合わせる（足が滑らない・空回りしない）。"
        + "Animator に Float パラメータ Loco Speed Param があり、WalkRun / StrafeLocomotion の Speed Multiplier に繋がっていること。")]
    [SerializeField] bool matchFootSpeed = true;
    [SerializeField] string locoSpeedParam = "LocoSpeedMul";
    [Tooltip("各クリップが 1 倍速で進む速さ（m/s。体のスケール込み）。")]
    [SerializeField, Min(0.1f)] float clipWalkForwardSpeed = 0.8f;
    [SerializeField, Min(0.1f)] float clipWalkSideSpeed = 0.5f;
    [SerializeField, Min(0.1f)] float clipRunSpeed = 2.4f;
    [SerializeField] Vector2 locoSpeedMulRange = new Vector2(0.7f, 2.0f);
    [Tooltip("間合いを測る間のすり足（横へ一瞬で 2.5m）を出すか。足が追いつかず瞬間移動に見えるので既定 OFF。")]
    [SerializeField] bool useMeasureSideSteps;

    [Header("音")]
    [SerializeField] AudioClip[] attackWindupSfx;
    [SerializeField, Range(0f, 1f)] float attackWindupSfxVolume = 0.7f;
    [SerializeField] AudioClip[] attackSwingSfx;
    [SerializeField, Range(0f, 1f)] float attackSwingSfxVolume = 0.9f;

    [Header("刃の軌跡")]
    [SerializeField] EnemyBladeTrail bladeTrail;

    [Header("Animator")]
    [SerializeField] string strafeBoolParam = "IsStrafing";
    [SerializeField] string moveXParam = "MoveX";
    [SerializeField] string moveZParam = "MoveZ";
    [SerializeField] string speedParam = "Speed";
    [SerializeField] string moveBoolParam = "Move";
    [SerializeField] string runBoolParam = "IsRunning";
    [SerializeField, Min(0.1f)] float animatorSpeedScale = 2f;
    [SerializeField, Min(0f)] float animatorDampSeconds = 0.1f;

    [Header("デバッグ")]
    [SerializeField] bool logModes;

    Mode _mode = Mode.Roam;
    bool _engaged;
    float _lastSeen = float.NegativeInfinity;
    Transform _player;
    Transform _ward;
    float _nextWardScan;
    float _coverUntil;
    float _coverBlockedUntil;
    float _modeSince;
    float _nextStepAt, _stepUntil;
    Vector3 _stepVelocity;
    float _stepInAt;
    float _nextChargeAllowed;
    float _nextAttackTime;
    float _recoverUntil;
    Coroutine _attackRoutine;
    EnemyExpandingRangeTelegraph _telegraph;
    Vector3 _lastPos;
    float _roamIdleUntil;
    Vector3 _roamCenter;
    float _baseAccel;

    int _strafeH, _mxH, _mzH, _spdH, _moveH, _runH, _atkH, _locoH;

    public bool IsEngagedWithPlayer => _engaged;
    public bool IsAttackBusy => _attackRoutine != null;

    /// <summary>斬り終わって下がっている最中（隙）。番人の体幹が溜まりやすくなる（2026-10-19）。</summary>
    public bool IsInRecoverWindow => _mode == Mode.Recover;

    /// <summary>斬り終わりの隙の長さと、下がる距離（番人は下がらずにその場で隙を見せる）。</summary>
    public void SetRecover(float seconds, float backDistance)
    {
        recoverSeconds = Mathf.Max(0.1f, seconds);
        recoverBackDistance = Mathf.Max(0f, backDistance);
    }
    public string CurrentModeName => _mode.ToString();

    // ── 外から動かす（2026-10-15・静寂の層の番人 SilentWarden）──────────

    /// <summary>徘徊の中心と半径を差し替える。番人が部屋から部屋へ巡回するのに使う。</summary>
    public void SetRoamArea(Vector3 center, float radius)
    {
        _roamCenter = center;
        roamRadius = Mathf.Max(1f, radius);
        if (_mode == Mode.Roam && agent != null && agent.isOnNavMesh)
        {
            agent.ResetPath();
            _roamIdleUntil = Time.time;
        }
    }

    /// <summary>徘徊の歩く速さ（m/s）。物音を調べに行くときは速くする。</summary>
    public void SetRoamSpeed(float speed) => roamSpeed = Mathf.Max(0.1f, speed);

    public float RoamSpeed => roamSpeed;

    /// <summary>徘徊で立ち止まる秒数。</summary>
    public void SetRoamIdleSeconds(Vector2 range) => roamIdleSeconds = range;

    /// <summary>走る・横歩き・徘徊の速さをまとめて倍にする（番人は俊敏）。</summary>
    public void ScaleSpeeds(float multiplier)
    {
        multiplier = Mathf.Max(0.1f, multiplier);
        runSpeed *= multiplier;
        strafeSpeed *= multiplier;
        roamSpeed *= multiplier;
    }

    /// <summary>見失ってから徘徊へ戻るまでの秒数。</summary>
    public void SetDisengageSeconds(float seconds) => disengageAfterUnseenSeconds = Mathf.Max(0.5f, seconds);

    /// <summary>間合いを測ってから踏み込むまでの秒数（短いほど攻撃的）。</summary>
    public void SetMeasureBeforeStepIn(Vector2 range) => measureBeforeStepInSeconds = range;

    void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (health == null) health = GetComponent<Health>();
        if (animator == null) animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (vision == null) vision = GetComponent<EnemyVisionSensor>();
        if (stance == null) stance = EnemyStance.ResolveIn(this);
        if (meleeHitbox == null) meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
        if (meleeHitbox != null) meleeHitbox.SetContactDamageEnabled(!slashDamageBySector);
        if (spinCharge == null) spinCharge = GetComponent<EnemyTelegraphedSpinCharge>();
        if (berserkCaster == null) berserkCaster = GetComponent<EnemyBerserkCaster>();
        if (stepDodge == null) stepDodge = GetComponent<EnemyStepDodge>();
        if (guard == null) guard = GetComponent<EnemyMagicGuardStance>();
        if (guard != null) guard.SetExternalControl(true);
        if (bladeTrail == null) bladeTrail = GetComponent<EnemyBladeTrail>();
        if (agent != null) _baseAccel = agent.acceleration;
        _roamCenter = transform.position;
        _lastPos = transform.position;

        _strafeH = Hash(strafeBoolParam, AnimatorControllerParameterType.Bool);
        _mxH = Hash(moveXParam, AnimatorControllerParameterType.Float);
        _mzH = Hash(moveZParam, AnimatorControllerParameterType.Float);
        _spdH = Hash(speedParam, AnimatorControllerParameterType.Float);
        _moveH = Hash(moveBoolParam, AnimatorControllerParameterType.Bool);
        _runH = Hash(runBoolParam, AnimatorControllerParameterType.Bool);
        _atkH = Hash(attackTrigger, AnimatorControllerParameterType.Trigger);
        _locoH = Hash(locoSpeedParam, AnimatorControllerParameterType.Float);
    }

    void OnEnable()
    {
        if (health != null) health.DamageApplied += OnDamaged;
    }

    void OnDisable()
    {
        if (health != null) health.DamageApplied -= OnDamaged;
        AbortAttack();
        if (guard != null) guard.RequestStance(false);
    }

    void OnDamaged(float damage, DamageHitContext context)
    {
        if (damage <= 0f) return;
        _engaged = true;
        _lastSeen = Time.time;
    }

    // ── 毎フレーム ───────────────────────────────────

    void Update()
    {
        if (SceneTravelCombatSuspend.IsActive) return;
        if (agent == null || !agent.isActiveAndEnabled) return;

        if (health != null && health.IsDead)
        {
            AbortAttack();
            StopAgent();
            DriveAnimator(false);
            return;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            AbortAttack();
            StopAgent();
            if (guard != null) guard.RequestStance(false);
            DriveAnimator(false);
            _lastPos = transform.position;
            return;
        }

        if (!agent.isOnNavMesh && !NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, 12f, 48f))
            return;

        FindPlayer();
        UpdateEngagement();

        // 突進・ステップ回避の間は、それぞれの部品が体を動かす
        bool handsOff = (spinCharge != null && spinCharge.IsBusy) || (stepDodge != null && stepDodge.IsStepping);
        if (handsOff)
        {
            // 突進の一連（溜め・走り・硬直）は魔法を斬らない＝撃ちどき
            if (guard != null)
            {
                guard.RequestStance(false);
                guard.SetCutOnly(false);
            }
            if (bladeTrail != null)
                bladeTrail.SetEmitting(spinCharge != null && spinCharge.Phase == EnemyTelegraphedSpinCharge.ChargePhase.Dash);
            DriveAnimatorHandsOff();
            _lastPos = transform.position;
            return;
        }

        if (guard != null) guard.SetCutOnly(false);

        if (!_engaged)
        {
            if (_mode != Mode.Roam) EnterRoam();
            TickRoam();
        }
        else
        {
            if (_mode == Mode.Roam) EnterCombat();
            TickCombat();
        }

        _lastPos = transform.position;
    }

    void UpdateEngagement()
    {
        bool sees = EnemyStance.EvaluateEngage(stance, vision);
        if (sees)
        {
            _engaged = true;
            _lastSeen = Time.time;
        }
        else if (_engaged && Time.time - _lastSeen >= disengageAfterUnseenSeconds)
        {
            _engaged = false;
        }
    }

    // ── 徘徊 ─────────────────────────────────────────

    void EnterRoam()
    {
        AbortAttack();
        SetMode(Mode.Roam);
        if (guard != null) guard.RequestStance(false);
        agent.updateRotation = true;
        agent.acceleration = _baseAccel;
        agent.speed = roamSpeed;
        agent.stoppingDistance = 0.3f;
        agent.ResetPath();
        agent.isStopped = false;
        _roamIdleUntil = Time.time + Random.Range(roamIdleSeconds.x, roamIdleSeconds.y);
    }

    void TickRoam()
    {
        agent.updateRotation = true;
        agent.speed = roamSpeed;
        if (!agent.pathPending && (!agent.hasPath || agent.remainingDistance <= 0.4f))
        {
            if (Time.time >= _roamIdleUntil)
            {
                for (int i = 0; i < 12; i++)
                {
                    Vector2 r = Random.insideUnitCircle * roamRadius;
                    Vector3 c = _roamCenter + new Vector3(r.x, 0f, r.y);
                    if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 2f, agent.areaMask)) continue;
                    if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(hit.position, awareOfPlayer: false)) continue;
                    agent.isStopped = false;
                    agent.SetDestination(hit.position);
                    break;
                }
                _roamIdleUntil = Time.time + Random.Range(roamIdleSeconds.x, roamIdleSeconds.y) + 2f;
            }
        }
        DriveAnimator(false);
    }

    // ── 交戦 ─────────────────────────────────────────

    void EnterCombat()
    {
        agent.updateRotation = false;
        agent.acceleration = combatAcceleration;
        agent.stoppingDistance = 0.1f;
        agent.isStopped = false;
        SetMode(PlanarDistance() > measureMaxDistance ? Mode.Chase : Mode.Measure);
    }

    void SetMode(Mode m)
    {
        if (logModes && m != _mode)
            Debug.Log($"[BanjaCombatAI] {name}: {_mode} → {m}", this);
        _mode = m;
        _modeSince = Time.time;
        if (m == Mode.Measure || m == Mode.Cover)
        {
            _nextStepAt = Time.time + Random.Range(stepIntervalSeconds.x, stepIntervalSeconds.y);
            _stepInAt = Time.time + Random.Range(measureBeforeStepInSeconds.x, measureBeforeStepInSeconds.y);
        }
        if (m == Mode.Recover) _recoverUntil = Time.time + recoverSeconds;
        if (m == Mode.Chase) _chaseBurst = Random.Range(chaseRunBurstSeconds.x, chaseRunBurstSeconds.y);
        if (m == Mode.Hold) _holdUntil = Time.time + guardSettleSeconds + Random.Range(holdGuardSeconds.x, holdGuardSeconds.y);
        if (m == Mode.Measure) _stepInAt += guardSettleSeconds;
    }

    void TickCombat()
    {
        if (_player == null) return;
        agent.updateRotation = false;
        float dist = PlanarDistance();
        Vector3 toP = FlatTo(_player.position, transform.position);

        if (Time.time >= _nextWardScan)
        {
            _ward = guard != null ? guard.FindWardPublic() : null;
            _nextWardScan = Time.time + wardRescanSeconds;
        }

        // 外から止められている間（番人の第 2 段階の咆哮など）は、その場でプレイヤーを向いて構える
        if (Time.time < _pausedUntil && _attackRoutine == null)
        {
            StopAgent();
            if (!_pauseFreezeFacing) Face(toP, _pauseLowersGuard ? 0.25f : 0.6f);
            if (_pauseLowersGuard && guard != null)
            {
                // 咆哮の体の動きを構え（上半身の層）で隠さない
                guard.RequestStance(false);
                guard.SetReactiveAllowed(false);
            }
            DriveAnimator(true);
            return;
        }

        bool busy = _attackRoutine != null
            || (berserkCaster != null && (berserkCaster.IsCasting || berserkCaster.IsExhausted));
        if (guard != null) guard.SetReactiveAllowed(!busy && IsGuardMode());
        if (busy)
        {
            if (_attackRoutine == null) Face(toP, 0.5f);
            StopAgent();
            if (guard != null)
            {
                // 斬り・狂化の詠唱の間は構えない＝撃ちどき
                guard.RequestStance(false);
                guard.SetCutOnly(false);
            }
            DriveAnimator(false);
            return;
        }

        switch (_mode)
        {
            case Mode.Chase: TickChase(dist, toP); break;
            case Mode.Measure: TickMeasure(dist, toP); break;
            case Mode.Cover: TickCover(dist, toP); break;
            case Mode.StepIn: TickStepIn(dist, toP); break;
            case Mode.Recover: TickRecover(dist, toP); break;
            case Mode.Hold: TickHold(dist, toP); break;
            default: SetMode(Mode.Measure); break;
        }

        // 構えは距離に関係なく出す。魔法が通る隙は決め打ち:
        //   ・斬った直後の戻り（構えの部品側で 0.7 秒）
        //   ・自分の斬り（当たりが出てから）〜下がり終わるまで（Recover）
        //   ・突進を外した後の硬直 ／ 狂化の詠唱
        // 構えるのは『止まっている／ゆっくり歩いている』間だけ（走りながらは構えない）:
        //   ・間合いを測る（Measure）… 攻めの流れの中で毎回 2〜4 秒。止まって構え直してから横歩き
        //   ・遠くで立ち止まる（Hold）… 遠いときは『走る→止まって構える』を繰り返して寄る（遠くから一方的に削られないため）
        //   ・守る（Cover）で立ち位置に着いた後
        // 走る（Chase）・踏み込む（StepIn）・下がる（Recover）・斬り・突進の間は構えない＝撃ちどき
        if (guard != null) guard.RequestStance(IsGuardMode());
    }

    bool IsGuardMode()
    {
        if (_mode == Mode.Measure || _mode == Mode.Hold) return true;
        if (_mode == Mode.Cover && _ward != null)
            return FlatTo(CoverGoal(), transform.position).magnitude <= 1.5f; // 走って向かう間は構えない
        return false;
    }

    Vector3 CoverGoal()
    {
        if (_ward == null || _player == null) return transform.position;
        Vector3 wardToP = FlatTo(_player.position, _ward.position);
        return wardToP.sqrMagnitude > 1e-4f ? _ward.position + wardToP.normalized * wardCoverDistance : transform.position;
    }

    // 構えに入った直後は足を止めて構え直す（走ったまま構えない）。止まった＝構えた、と読める
    bool SettleIntoGuard(Vector3 toP)
    {
        if (Time.time - _modeSince >= guardSettleSeconds) return false;
        StopAgent();
        Face(toP, 1f);
        DriveAnimator(true);
        return true;
    }

    void TickHold(float dist, Vector3 toP)
    {
        if (TryEnterCover()) return;
        if (dist <= measureMaxDistance - 0.5f) { SetMode(Mode.Measure); return; }
        if (SettleIntoGuard(toP)) return;
        if (Time.time >= _holdUntil) { SetMode(Mode.Chase); return; }
        // 構えたまま、ゆっくり前へ（歩きの速さ）
        DriveVelocity(toP.normalized * holdAdvanceSpeed);
        Face(toP, 1f);
        DriveAnimator(true);
    }

    void TickChase(float dist, Vector3 toP)
    {
        if (TryEnterCover()) return;
        if (dist <= measureMaxDistance - 0.5f) { SetMode(Mode.Measure); return; }
        // 遠いときは走り続けない。一定時間走ったら立ち止まって構える（Hold）
        if (dist > longRangeGuardDistance && Time.time - _modeSince >= _chaseBurst) { SetMode(Mode.Hold); return; }
        MoveTo(_player.position, runSpeed);
        Vector3 v = Velocity();
        Face(v.sqrMagnitude > 0.25f ? v : toP, 1f);
        DriveAnimator(false);
    }

    void TickMeasure(float dist, Vector3 toP)
    {
        if (TryEnterCover()) return;
        if (dist > measureMaxDistance + 0.5f) { SetMode(Mode.Chase); return; }
        if (dist <= engageDistance || Time.time >= _stepInAt)
        {
            // 外から別の技に差し替える（番人の掴みなど）。true なら今回は斬りに行かない
            if (StepInOverride != null && StepInOverride()) return;
            SetMode(Mode.StepIn);
            return;
        }
        if (SettleIntoGuard(toP)) return;

        // ジャンプ斬り: 構えてしばらくしてから、届く距離なら確率で跳ぶ
        if (useJumpAttack && Time.time >= _nextJumpAllowed && Time.time >= _nextJumpDecision
            && Time.time - _modeSince >= jumpMinGuardBeforeSeconds
            && dist >= jumpAttackRange.x && dist <= jumpAttackRange.y)
        {
            _nextJumpDecision = Time.time + jumpDecisionIntervalSeconds;
            if (Random.value < jumpAttackChancePerDecision)
            {
                _nextJumpAllowed = Time.time + jumpAttackCooldownSeconds;
                StopAgent();
                _attackRoutine = StartCoroutine(JumpAttackRoutine());
                return;
            }
        }

        if (useSpinCharge && spinCharge != null && spinCharge.isActiveAndEnabled && Time.time >= _nextChargeAllowed
            && dist >= spinCharge.CommitMinDistance && dist <= spinCharge.CommitMaxDistance
            && Time.time >= _nextStepAt && Random.value < chargeChancePerDecision)
        {
            _nextChargeAllowed = Time.time + chargeCooldownSeconds;
            StopAgent();
            if (spinCharge.TryBeginCharge(_player))
                return;
        }

        if (Time.time < _stepUntil)
        {
            DriveVelocity(_stepVelocity);
        }
        else if (useMeasureSideSteps && Time.time >= _nextStepAt)
        {
            Vector3 side = Vector3.Cross(Vector3.up, toP.normalized) * (Random.value < 0.5f ? 1f : -1f);
            float fwd = dist > preferredDistance ? stepForwardBias : (dist < preferredDistance - 1f ? -stepForwardBias : 0f);
            Vector3 dir = (side + toP.normalized * fwd).normalized;
            if (!CanMove(dir, stepDistance)) dir = -side;
            _stepVelocity = dir * (stepDistance / stepSeconds);
            _stepUntil = Time.time + stepSeconds;
            _nextStepAt = _stepUntil + Random.Range(stepIntervalSeconds.x, stepIntervalSeconds.y);
            DriveVelocity(_stepVelocity);
        }
        else
        {
            Vector3 side = Vector3.Cross(Vector3.up, toP.normalized) * (Mathf.Sin(Time.time * 0.7f + GetInstanceID()) >= 0f ? 1f : -1f);
            float radial = Mathf.Clamp(dist - preferredDistance, -1f, 1f);
            DriveVelocity((side * 0.6f + toP.normalized * radial).normalized * strafeSpeed * 0.6f);
        }
        Face(toP, 1f);
        DriveAnimator(true);
    }

    /// <summary>
    /// ウィザードを守りに行くかを決める。守るのは行動の 1 つで、いつもではない:
    /// 休み中は守らない／確率で外れたら休みに入る／守ると決めたら一定時間だけ守る。
    /// </summary>
    bool TryEnterCover()
    {
        if (_ward == null || Time.time < _coverBlockedUntil) return false;
        if (Random.value > coverChance) { BlockCoverForAWhile(); return false; }
        _coverUntil = Time.time + RandomIn(coverSecondsRange);
        SetMode(Mode.Cover);
        return true;
    }

    void BlockCoverForAWhile() => _coverBlockedUntil = Time.time + RandomIn(coverCooldownRange);

    static float RandomIn(Vector2 range) => Random.Range(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y));

    void TickCover(float dist, Vector3 toP)
    {
        // 守りは行動の 1 つ。時間が来たら（またはウィザードがいなくなったら）切り上げて攻めに行く
        if (_ward == null || Time.time >= _coverUntil)
        {
            BlockCoverForAWhile();
            SetMode(dist > measureMaxDistance ? Mode.Chase : Mode.StepIn);
            return;
        }
        if (dist <= engageDistance) { BlockCoverForAWhile(); SetMode(Mode.StepIn); return; }
        Vector3 wardToP = FlatTo(_player.position, _ward.position);
        Vector3 goal = wardToP.sqrMagnitude > 1e-4f ? _ward.position + wardToP.normalized * wardCoverDistance : transform.position;
        float gap = FlatTo(goal, transform.position).magnitude;
        MoveTo(goal, gap > 1.5f ? runSpeed : strafeSpeed);
        Vector3 v = Velocity();
        Face(gap > 3f && v.sqrMagnitude > 0.25f ? v : toP, 1f);
        DriveAnimator(gap <= 3f);
    }

    float _stepInBlockedFor;

    void TickStepIn(float dist, Vector3 toP)
    {
        if (dist <= strikeDistance)
        {
            StopAgent();
            Face(toP, 1f);
            if (Time.time >= _nextAttackTime && Vector3.Angle(FlatForward(), toP) < 30f)
            {
                // 振りかぶる直前にも聞く（間合いの内側で渦を張られたら、斬りより掴みを選ぶなど）
                if (StepInOverride != null && StepInOverride()) return;
                _attackRoutine = StartCoroutine(AttackRoutine());
                return;
            }
            DriveAnimator(false);
            if (Time.time - _modeSince > stepInMaxSeconds + 0.8f) SetMode(Mode.Recover);
            return;
        }
        if (Time.time - _modeSince > stepInMaxSeconds)
        {
            SetMode(dist > measureMaxDistance ? Mode.Chase : Mode.Measure);
            return;
        }
        Vector3 stepDir = toP.normalized;
        // プレイヤーがナビメッシュの外（壁際・段差の上など）にいて、これ以上近づけないときは、その場から振る。
        // 何もしないと「近づく→間合いを測る」を毎フレーム繰り返して固まる（2026-10-19 夕方に見つけた）
        if (Mathf.Abs(_player.position.y - transform.position.y) < 1.2f
            && NavMesh.Raycast(transform.position, transform.position + stepDir * 0.35f, out NavMeshHit edge, agent.areaMask) && edge.distance < 0.08f)
        {
            _stepInBlockedFor += Time.deltaTime;
            StopAgent();
            Face(toP, 1f);
            DriveAnimator(false);
            if (_stepInBlockedFor > 0.3f && Time.time >= _nextAttackTime && Vector3.Angle(FlatForward(), toP) < 30f)
            {
                _stepInBlockedFor = 0f;
                _attackRoutine = StartCoroutine(AttackRoutine());
            }
            return;
        }
        _stepInBlockedFor = 0f;
        float speed = stepInSpeed;
        if (_punishLunge)
        {
            // 斜めから詰める（渦の正面に飛び込まない）。近づくほど真っ直ぐに戻す
            float side = Mathf.Clamp01((dist - strikeDistance) / 4f) * 0.6f;
            stepDir = (stepDir + Vector3.Cross(Vector3.up, stepDir) * _punishSideSign * side).normalized;
            speed *= _punishSpeedMul;
        }
        DriveVelocity(stepDir * speed);
        Face(toP, 1f);
        DriveAnimator(false);
    }

    void TickRecover(float dist, Vector3 toP)
    {
        if (Time.time >= _recoverUntil)
        {
            if (dist > measureMaxDistance) SetMode(Mode.Chase);
            else if (!TryEnterCover()) SetMode(Mode.Measure);
            return;
        }
        Vector3 back = -toP.normalized;
        if (CanMove(back, recoverBackDistance))
            DriveVelocity(back * (recoverBackDistance / recoverSeconds));
        else
            StopAgent();
        Face(toP, 1f);
        DriveAnimator(true);
    }

    // ── 斬り ─────────────────────────────────────────

    // ── 連撃（2026-10-19・静寂の番人） ─────────────────────

    [System.Serializable]
    public sealed class ComboSwing
    {
        public AnimationClip clip;
        [Tooltip("溜めの秒数（扇が満ちるまで）。短い＝速い振り、長い＝溜めてから振る（ディレイ）。")]
        public float windupSeconds = 0.3f;
        [Tooltip("ディレイ版の溜め（この確率で使う）。")]
        public float delayedWindupSeconds = 0f;
        [Range(0f, 1f)] public float delayedChance = 0f;
        [Tooltip("クリップの秒: 振りかぶりきる所／当たりが出る所／振り抜く所。")]
        public float windupClipEnd = 0.6f;
        public float hitClipStart = 0.7f;
        public float swingClipEnd = 0.9f;
        [Tooltip("振る前に踏み込む距離（m）。")]
        public float lungeDistance = 1.2f;
        public float telegraphRadius = 2.2f;
    }

    [Header("連撃（OFF で 1 回斬るだけ）")]
    [SerializeField] bool useCombo;
    [Tooltip("1 振り目の後に続く振り。")]
    [SerializeField] ComboSwing[] comboSwings;
    [Tooltip("連撃の長さの重み（1 振り・2 振り・3 振り…）。")]
    [SerializeField] float[] comboLengthWeights = { 0.3f, 0.35f, 0.35f };
    [Tooltip("つなぎで振り抜きを打ち切る秒数（次の振りへ早く移る）。")]
    [SerializeField, Min(0.05f)] float comboFollowThroughSeconds = 0.18f;
    [Tooltip("プレイヤーがこれより遠ければ、連撃を続けない。")]
    [SerializeField, Min(1f)] float comboContinueDistance = 4.5f;

    [Header("連撃の読み合い（2026-10-19 午後・番人）")]
    [Tooltip("連撃の途中・後にプレイヤーが跳び斬りの届く距離まで下がっていたら、跳び斬りで追う。"
             + "後ろへ避け続けるだけでは逃げ切れなくなる（エルデンリングの追い打ち）。")]
    [SerializeField] bool comboJumpFollowUp;
    [SerializeField, Range(0f, 1f)] float comboJumpFollowUpChance = 0.7f;
    [Tooltip("1 振り目を、扇が満ちてからさらに溜めて振る確率（ディレイ）。扇が満ちた瞬間に反射で避けると斬られる。")]
    [SerializeField, Range(0f, 1f)] float firstSwingDelayChance;
    [SerializeField, Min(0f)] float firstSwingDelaySeconds = 0.38f;

    /// <summary>跳び斬りの着地で剣を叩きつけたまま固まっている間（体幹 3 倍の撃ちどき）。</summary>
    public bool IsInJumpLandingRecover { get; private set; }

    /// <summary>外から連撃の読み合いを設定する（番人）。</summary>
    public void ConfigureComboMindGames(bool jumpFollowUp, float jumpChance, float delayChance, float delaySeconds)
    {
        comboJumpFollowUp = jumpFollowUp;
        comboJumpFollowUpChance = Mathf.Clamp01(jumpChance);
        firstSwingDelayChance = Mathf.Clamp01(delayChance);
        firstSwingDelaySeconds = Mathf.Max(0f, delaySeconds);
    }

    float _extraFullHold;
    float _windupOverride;
    float _pausedUntil;

    /// <summary>この秒数だけ、攻めずにその場で構えさせる（攻撃の途中には効かない＝途中で動きを変えない）。</summary>
    bool _pauseLowersGuard;
    public void PauseCombat(float seconds) => PauseCombat(seconds, false);
    /// <summary>lowerGuard=true なら止まっている間は構えを解く（咆哮など体全体の動きを見せたいとき）。</summary>
    public void PauseCombat(float seconds, bool lowerGuard) => PauseCombat(seconds, lowerGuard, false);
    /// <summary>freezeFacing=true なら止まっている間はプレイヤーの方へ向き直らない（掴んで持ち上げている間など）。</summary>
    public void PauseCombat(float seconds, bool lowerGuard, bool freezeFacing)
    {
        _pausedUntil = Mathf.Max(_pausedUntil, Time.time + Mathf.Max(0f, seconds));
        _pauseLowersGuard = lowerGuard;
        _pauseFreezeFacing = freezeFacing;
    }
    bool _pauseFreezeFacing;
    /// <summary>構えから斬りに行く瞬間に呼ぶ。true を返したら斬りに行かない（その技が代わりに動く）。</summary>
    public System.Func<bool> StepInOverride;

    /// <summary>PauseCombat を今すぐ解く。</summary>
    public void ResumeCombat() { _pausedUntil = 0f; _pauseLowersGuard = false; _pauseFreezeFacing = false; }
    /// <summary>止まっている最中か（外から PauseCombat された）。</summary>
    public bool IsCombatPaused => Time.time < _pausedUntil;

    /// <summary>跳び斬りの着地で出す衝撃の絵（番人の第 2 段階の咆哮でも使う）。</summary>
    public GameObject LandingVfxPrefab => jumpLandingVfxPrefab;
    public AudioClip[] LandSfx => jumpLandSfx;

    // ── 吸おうとした瞬間の踏み込み（2026-10-19 午後・番人） ─────────
    bool _punishLunge;
    float _punishSpeedMul = 1.7f;
    float _punishWindup = 0.5f;
    float _punishSideSign;

    /// <summary>構えている（何もしていない）か。新しい技はここからだけ出す（自分の動きを途中で変えない）。</summary>
    public bool IsNeutral => _attackRoutine == null && (_mode == Mode.Measure || _mode == Mode.Hold || _mode == Mode.Chase);

    /// <summary>
    /// プレイヤーが渦（吸い込み）を出した瞬間の踏み込み。構えているときだけ受け付ける。
    /// 渦の正面を避けて斜めから詰め、短い溜めで斬る。
    /// </summary>
    public bool TryPunishLunge(Vector3 netForward, float speedMultiplier, float windupSeconds)
    {
        if (!IsNeutral || _player == null) return false;
        _punishLunge = true;
        _punishSpeedMul = Mathf.Max(1f, speedMultiplier);
        _punishWindup = Mathf.Max(0.2f, windupSeconds);
        // 渦の進む向きの左右どちら側から回り込むか（今いる側）
        Vector3 toMe = FlatTo(transform.position, _player.position);
        _punishSideSign = Mathf.Sign(Vector3.Cross(netForward, toMe).y);
        if (_punishSideSign == 0f) _punishSideSign = 1f;
        _nextAttackTime = 0f;
        SetMode(Mode.StepIn);
        if (logModes) Debug.Log($"[BanjaCombatAI] {name}: 渦を見て踏み込む", this);
        return true;
    }
    bool _swingCompleted;
    bool _chainAfterSwing;
    AnimatorOverrideController _comboOverride;
    AnimationClip _comboKey;
    AnimationClip _baseAttackClip;

    public void ConfigureCombo(bool use, ComboSwing[] swings, float[] lengthWeights)
    {
        useCombo = use;
        if (swings != null) comboSwings = swings;
        if (lengthWeights != null && lengthWeights.Length > 0) comboLengthWeights = lengthWeights;
    }

    int PickComboLength()
    {
        if (!useCombo || comboSwings == null || comboSwings.Length == 0 || comboLengthWeights == null) return 1;
        int max = Mathf.Min(comboLengthWeights.Length, comboSwings.Length + 1);
        float sum = 0f; for (int i = 0; i < max; i++) sum += Mathf.Max(0f, comboLengthWeights[i]);
        float r = Random.value * sum;
        for (int i = 0; i < max; i++) { r -= Mathf.Max(0f, comboLengthWeights[i]); if (r <= 0f) return i + 1; }
        return max;
    }

    bool EnsureComboOverride()
    {
        if (_comboOverride != null) return _comboKey != null;
        _comboOverride = animator != null ? animator.runtimeAnimatorController as AnimatorOverrideController : null;
        if (_comboOverride == null) return false;
        var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>>();
        _comboOverride.GetOverrides(list);
        AnimationClip current = attackClip;
        foreach (var kv in list)
        {
            if (kv.Key == null) continue;
            if ((kv.Value != null && current != null && kv.Value == current) || (current != null && kv.Key == current))
            { _comboKey = kv.Key; break; }
        }
        if (_comboKey == null)
            foreach (var kv in list)
                if (kv.Key != null && kv.Key.name.ToLowerInvariant().Contains("attack") && kv.Value != null && kv.Value.name.Contains("SwordAttack1")) { _comboKey = kv.Key; break; }
        return _comboKey != null;
    }

    // 1 振りぶんの値（溜め・クリップの位置・扇）を差し替え、終わったら戻す
    float _b_hitDelay, _b_windEnd, _b_hitStart, _b_swingEnd, _b_teleR;
    void SaveBaseSwing() { _b_hitDelay = attackHitDelaySeconds; _b_windEnd = attackWindupClipEnd; _b_hitStart = attackHitClipStart; _b_swingEnd = attackSwingClipEnd; _b_teleR = telegraphRadius; _baseAttackClip = attackClip; }
    void RestoreBaseSwing()
    {
        attackHitDelaySeconds = _b_hitDelay; attackWindupClipEnd = _b_windEnd; attackHitClipStart = _b_hitStart; attackSwingClipEnd = _b_swingEnd; telegraphRadius = _b_teleR;
        if (_comboOverride != null && _comboKey != null && _baseAttackClip != null) _comboOverride[_comboKey] = _baseAttackClip;
        attackClip = _baseAttackClip;
        _knownAttackClipLength = 0f;
    }
    void ApplyComboSwing(ComboSwing c)
    {
        float wind = c.windupSeconds;
        if (c.delayedChance > 0f && c.delayedWindupSeconds > 0f && Random.value < c.delayedChance) wind = c.delayedWindupSeconds;
        attackHitDelaySeconds = wind;
        attackWindupClipEnd = c.windupClipEnd; attackHitClipStart = c.hitClipStart; attackSwingClipEnd = c.swingClipEnd;
        telegraphRadius = c.telegraphRadius;
        if (c.clip != null && EnsureComboOverride())
        {
            _comboOverride[_comboKey] = c.clip;
            attackClip = c.clip;
            _knownAttackClipLength = 0f;
        }
    }

    IEnumerator AttackRoutine()
    {
        // 連撃を使う個体（番人）は、倒れている・起き上がり中のプレイヤーには斬りかからない。
        // 見下ろして待ち、起き上がってから振る（倒れた所への追い打ちでハメない）
        if (useCombo)
        {
            float waitT = 0f;
            while (PlayerKnockbackController.IsKnockbackLockActive && waitT < 2.5f)
            {
                waitT += Time.deltaTime;
                StopAgent();
                if (_player != null) FaceTarget(_player.position, 360f);
                DriveAnimator(false);
                yield return null;
            }
        }
        int swings = PickComboLength();
        bool punishSwing = _punishLunge;
        _punishLunge = false;
        if (punishSwing) swings = 1;
        _windupOverride = punishSwing ? _punishWindup : 0f;
        if (swings > 1) SaveBaseSwing();
        _extraFullHold = !punishSwing && useCombo && firstSwingDelayChance > 0f && Random.value < firstSwingDelayChance ? firstSwingDelaySeconds : 0f;
        for (int i = 0; i < swings; i++)
        {
            if (i > 0)
            {
                ComboSwing c = comboSwings[i - 1];
                ApplyComboSwing(c);
                // 振る前に踏み込む（プレイヤーへ向いて、短く前へ）
                float lt = 0f, ldur = 0.14f;
                while (lt < ldur)
                {
                    lt += Time.deltaTime;
                    if (_player != null) FaceTarget(_player.position, 900f);
                    Vector3 fwd = FlatForward();
                    if (c.lungeDistance > 0f && CanMove(fwd, c.lungeDistance * 0.5f)) DriveVelocity(fwd * (c.lungeDistance / ldur));
                    else StopAgent();
                    yield return null;
                }
                StopAgent();
            }
            _chainAfterSwing = i < swings - 1;
            _swingCompleted = false;
            IEnumerator body = SwingBody();
            while (body.MoveNext()) yield return body.Current;
            if (!_swingCompleted)
            {
                if (swings > 1) RestoreBaseSwing();
                yield break;
            }
            // 当たって吹っ飛んだ・倒れたプレイヤーには続けない（倒れた所への追い打ちはしない）。
            // 続きが来るのは、前の振りを避けたとき＝避け方を読んでくる連撃
            if (i < swings - 1 && (_player == null || PlanarDistance() > comboContinueDistance || PlayerKnockbackController.IsKnockbackLockActive)) { swings = i + 1; break; }
        }
        if (swings > 1) RestoreBaseSwing();
        _chainAfterSwing = false;

        // 後ろへ逃げたプレイヤーを跳び斬りで追う（届く距離のときだけ。倒れている相手には追わない）
        if (comboJumpFollowUp && useJumpAttack && _player != null && !PlayerKnockbackController.IsKnockbackLockActive
            && Time.time >= _nextJumpAllowed)
        {
            float d = PlanarDistance();
            if (d >= jumpAttackRange.x * 0.8f && d <= jumpAttackRange.y && Random.value < comboJumpFollowUpChance)
            {
                _nextJumpAllowed = Time.time + jumpAttackCooldownSeconds;
                RestoreAttackAnimSpeed();
                StopAgent();
                if (logModes) Debug.Log($"[BanjaCombatAI] {name}: 連撃の後、下がった相手を跳び斬りで追う（{d:0.0}m）", this);
                IEnumerator jump = JumpAttackRoutine();
                while (jump.MoveNext()) yield return jump.Current;
                yield break;
            }
        }

        RestoreAttackAnimSpeed();
        _attackRoutine = null;
        SetMode(Mode.Recover);
    }

    IEnumerator SwingBody()
    {
        _nextAttackTime = Time.time + attackCooldownSeconds;
        if (animator != null && animator.isActiveAndEnabled)
        {
            // トリガーではなく直接入れる。トリガーは遷移の途中だと待たされ、
            // 扇（＝溜めの時計）と振りの絵がずれる（振りが遅れて始まり、扇が満ちる前に斬られる）
            if (animator.HasState(0, Animator.StringToHash(attackStateName)))
            {
                if (scrubAttackClip)
                {
                    animator.Play(attackStateName, 0, 0f);
                    animator.speed = 0f;
                    animator.Update(0f);
                    _attackClipLength = ResolveAttackClipLength();
                }
                else
                {
                    animator.CrossFadeInFixedTime(attackStateName, 0.06f, 0, 0f);
                    animator.speed = attackAnimationSpeed;
                }
            }
            else if (_atkH != 0)
            {
                animator.SetTrigger(_atkH);
                animator.speed = attackAnimationSpeed;
            }
            _attackAnimSlowed = true;
        }
        bool scrub = scrubAttackClip && _attackClipLength > 0.05f;

        PlaySfx(attackWindupSfx, attackWindupSfxVolume);
        if (showMeleeTelegraph)
            _telegraph = EnemyExpandingRangeTelegraph.SpawnSector(transform.position, transform.forward,
                telegraphRadius, telegraphHalfAngleDegrees, telegraphOutlineColor, telegraphFillColor);

        float windup = _windupOverride > 0f ? _windupOverride : attackHitDelaySeconds;
        _windupOverride = 0f;
        float t = 0f;
        while (t < windup)
        {
            // 溜めの間に魔法が来たら、斬りをやめて構えで斬り落とす（OFF なら赤い扇の間は撃ちどき）
            if (parryDuringAttackWindup && guard != null && guard.CanCutNow && guard.IsMagicIncomingNow)
            {
                CancelAttackForParry();
                yield break;
            }
            if (_player != null) FaceTarget(_player.position, attackWindupTurnDegreesPerSecond);
            float k = windup > 0.001f ? Mathf.Clamp01(t / windup) : 1f;
            if (_telegraph != null)
            {
                _telegraph.SetWorldPose(transform.position, transform.forward);
                _telegraph.SetFill01(k);
            }
            // 振りかぶり: 早めに持ち上げて、あとは振りかぶった形で溜める（ease-out）
            if (scrub) ScrubAttackClip(attackWindupClipEnd * (1f - Mathf.Pow(1f - k, attackWindupEase)));
            // 処理落ちの 1 フレームで溜めを飛ばさない（飛ぶと扇が 6〜7 割のまま消えて斬られる）
            t += Mathf.Min(Time.deltaTime, attackStepDtCap);
            yield return null;
        }
        // 扇が満ちきった絵を必ず見せてから振る
        if (_telegraph != null)
        {
            _telegraph.SetWorldPose(transform.position, transform.forward);
            _telegraph.SetFill01(1f);
        }
        if (scrub) ScrubAttackClip(attackWindupClipEnd);
        float fullHold = 0f;
        float holdTarget = attackFullTelegraphHoldSeconds + _extraFullHold;
        do
        {
            yield return null;
            fullHold += Mathf.Min(Time.deltaTime, attackStepDtCap);
            // ディレイ中は満ちた扇を脈打たせる（「まだ来る」の合図。消えたら振る）。向きはプレイヤーを追い続ける
            if (_extraFullHold > 0f && _telegraph != null)
            {
                if (_player != null) FaceTarget(_player.position, attackWindupTurnDegreesPerSecond * 0.5f);
                _telegraph.SetWorldPose(transform.position, transform.forward);
                _telegraph.SetFill01(0.82f + 0.18f * Mathf.Abs(Mathf.Sin(fullHold * 18f)));
            }
        } while (fullHold < holdTarget);
        _extraFullHold = 0f;
        DisposeTelegraph();

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (health != null && health.IsDead))
        {
            RestoreAttackAnimSpeed();
            _attackRoutine = null;
            yield break;
        }

        // 振りのモーションが出ていないのに当たりだけ出すことはしない（何に斬られたか分からなくなる）
        if (animator != null && animator.isActiveAndEnabled)
        {
            bool swinging = animator.GetCurrentAnimatorStateInfo(0).IsName(attackStateName)
                || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsName(attackStateName));
            if (!swinging)
            {
                if (logModes)
                    Debug.LogWarning($"[BanjaCombatAI] {name}: 斬りのモーションが出ていないので当たりを出さずに中止", this);
                RestoreAttackAnimSpeed();
                _attackRoutine = null;
                SetMode(Mode.Recover);
                yield break;
            }
        }

        // 溜めだけをゆっくり見せ、振り下ろしは一気に（タメ→一閃）
        SpawnSwingVfx();
        PlaySfx(attackSwingSfx, attackSwingSfxVolume);
        EnemySlashArc arc = scrub ? BuildSlashArc() : null;
        if (bladeTrail != null && arc == null) bladeTrail.SetEmitting(true);
        if (scrub)
        {
            // 当たりはクリップの位置で開ける（秒数で開けると、振りかぶった形のまま当たる回が出る）
            float swingT = 0f;
            bool opened = false;
            int swingFrames = 0;
            while (swingT < attackSwingSeconds)
            {
                // 処理落ちで振りが 1 フレームに潰れないよう、1 フレームに進める量を抑える
                swingT += Mathf.Min(Time.deltaTime, attackStepDtCap);
                float u = Mathf.Clamp01(swingT / attackSwingSeconds);
                float su = u * u * (3f - 2f * u);
                float clipT = Mathf.Lerp(attackWindupClipEnd, attackSwingClipEnd, su);
                ScrubAttackClip(clipT);
                if (arc != null) arc.SetReveal(Mathf.InverseLerp(_slashArcStart, attackSwingClipEnd, clipT));
                // 振りの絵を最低 1 フレーム見せてから当たりを出す（振り始めと同時に当たらない）
                if (!opened && swingFrames >= 1 && clipT >= attackHitClipStart)
                {
                    // 骨の位置を今の姿勢に合わせてから当たりを出す
                    animator.Update(0f);
                    meleeHitbox?.BeginMeleeHitWindow();
                    opened = true;
                }
                if (opened) TrySectorSlashHit();
                yield return null;
                swingFrames++;
            }
            if (!opened) { animator.Update(0f); meleeHitbox?.BeginMeleeHitWindow(); }
            float hold = 0f;
            TrySectorSlashHit();
            while (hold < attackHitHoldAfterSwing) { hold += Mathf.Min(Time.deltaTime, attackStepDtCap); TrySectorSlashHit(); yield return null; }
            meleeHitbox?.EndMeleeHitWindow();
            if (arc != null) arc.Release();
            if (bladeTrail != null) bladeTrail.SetEmitting(false);
        }
        else
        {
            RestoreAttackAnimSpeed();
            meleeHitbox?.BeginMeleeHitWindow();
            float h = 0f;
            while (h < attackHitDurationSeconds) { h += Time.deltaTime; TrySectorSlashHit(); yield return null; }
            meleeHitbox?.EndMeleeHitWindow();
            if (bladeTrail != null) bladeTrail.SetEmitting(false);
        }
        if (scrub && animator != null)
        {
            // 振り抜きは普通に再生（少し速め）
            animator.speed = attackFollowThroughSpeed;
        }

        // 振り終わるまで動かない（ステートを見て待つ。秒数だけで持つと滑る）
        // 連撃のつなぎでは振り抜きを短く打ち切って、次の振りへ
        float guardT = 0f;
        float waitMax = _chainAfterSwing ? comboFollowThroughSeconds : maxAttackAnimationWaitSeconds;
        while (animator != null && animator.isActiveAndEnabled && guardT < waitMax)
        {
            AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
            if (!st.IsName(attackStateName) && !animator.IsInTransition(0)) break;
            guardT += Time.deltaTime;
            yield return null;
        }
        _swingCompleted = true;
    }

    bool _attackAnimSlowed;

    // ── ジャンプ斬り ─────────────────────────────────

    // プレイヤーが振り下ろしの円の中心に来るように、跳ぶ距離を決める（壁・縁の手前で止める）
    void ComputeJumpTarget(out Vector3 land, out Vector3 slam, out Vector3 dir)
    {
        Vector3 toP = _player != null ? FlatTo(_player.position, transform.position) : FlatForward();
        float d = toP.magnitude;
        dir = d > 0.01f ? toP / d : FlatForward();
        float travel = Mathf.Clamp(d - jumpSlamForward, jumpTravelRange.x, jumpTravelRange.y);
        Vector3 want = transform.position + dir * travel;
        if (NavMesh.Raycast(transform.position, want, out NavMeshHit edge, agent.areaMask))
            want = transform.position + dir * Mathf.Max(0f, edge.distance - 0.3f);
        if (NavMesh.SamplePosition(want, out NavMeshHit onMesh, 1.0f, agent.areaMask))
            want = onMesh.position;
        land = want;
        slam = land + dir * jumpSlamForward;
        slam.y = land.y;
    }

    void EnsureJumpHitbox()
    {
        if (_jumpHitbox != null) return;
        var go = new GameObject("JumpSlamHitbox");
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;
        var sc = go.AddComponent<SphereCollider>();
        sc.isTrigger = true;
        float scale = Mathf.Max(1e-3f, Mathf.Abs(transform.lossyScale.x));
        sc.radius = jumpSlamRadius / scale;
        _jumpHitbox = go.AddComponent<MeleeDamageHitbox>();
        _jumpHitbox.ConfigureDealerRoot(transform);
        float baseMul = meleeHitbox != null ? meleeHitbox.AttackPowerMultiplier : 1f;
        _jumpHitbox.SetAttackPowerMultiplier(baseMul * jumpDamageMultiplier);
        _jumpHitbox.EndMeleeHitWindow();
    }

    void EndJumpAirborne()
    {
        if (!_jumpAirborne) return;
        _jumpAirborne = false;
        if (agent != null && agent.isActiveAndEnabled)
        {
            Vector3 p = transform.position;
            if (NavMesh.SamplePosition(p, out NavMeshHit h, 3f, agent.areaMask)) p = h.position;
            agent.Warp(p);
            agent.updatePosition = true;
        }
    }

    IEnumerator JumpAttackRoutine()
    {
        _nextAttackTime = Time.time + attackCooldownSeconds;
        EnsureJumpHitbox();
        int crouchHash = Animator.StringToHash(jumpCrouchStateName);
        bool hasCrouch = animator != null && animator.HasState(0, crouchHash);
        float crouchLen = 0f;
        if (animator != null)
        {
            animator.speed = 0f;
            _attackAnimSlowed = true;
            if (hasCrouch) { animator.Play(crouchHash, 0, 0f); animator.Update(0f); crouchLen = ResolveCurrentClipLength(); }
        }
        PlaySfx(jumpWindupSfx, jumpSfxVolume);

        ComputeJumpTarget(out Vector3 land, out Vector3 slam, out Vector3 dir);
        float total = jumpWindupSeconds + jumpAirSeconds;
        if (showMeleeTelegraph)
            _telegraph = EnemyExpandingRangeTelegraph.SpawnCircle(slam, jumpSlamRadius, telegraphOutlineColor, telegraphFillColor, 0.03f);

        // 1) しゃがんで溜める（狙いはプレイヤーを追う）
        float t = 0f;
        while (t < jumpWindupSeconds)
        {
            if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (health != null && health.IsDead))
            {
                DisposeTelegraph(); RestoreAttackAnimSpeed(); _attackRoutine = null; yield break;
            }
            if (_player != null) FaceTarget(_player.position, jumpWindupTurnDegreesPerSecond);
            ComputeJumpTarget(out land, out slam, out dir);
            if (_telegraph != null) { _telegraph.SetWorldCenter(slam); _telegraph.SetFill01(t / total); }
            if (hasCrouch && crouchLen > 0.01f)
            {
                float k = Mathf.Clamp01(t / (jumpWindupSeconds * 0.6f));
                animator.Play(crouchHash, 0, Mathf.Clamp01(jumpCrouchClipEnd * (1f - (1f - k) * (1f - k)) / crouchLen));
            }
            t += Mathf.Min(Time.deltaTime, attackStepDtCap);
            yield return null;
        }

        // 2) 跳ぶ。着地点はここで固定（跳んだ後に横へ逃げれば避けられる）
        ComputeJumpTarget(out land, out slam, out dir);
        if (_telegraph != null) _telegraph.SetWorldCenter(slam);
        transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 start = transform.position;
        agent.updatePosition = false;
        _jumpAirborne = true;
        PlaySfx(jumpTakeoffSfx, jumpSfxVolume);
        if (animator != null && animator.HasState(0, Animator.StringToHash(attackStateName)))
        {
            animator.Play(attackStateName, 0, 0f); animator.Update(0f);
            _attackClipLength = ResolveAttackClipLength();
        }
        EnemySlashArc arc = null;
        float air = 0f;
        float swingStart = Mathf.Max(0.01f, jumpAirSeconds - jumpSlamSwingSeconds);
        while (air < jumpAirSeconds)
        {
            air = Mathf.Min(jumpAirSeconds, air + Mathf.Min(Time.deltaTime, attackStepDtCap));
            float u = air / jumpAirSeconds;
            Vector3 p = Vector3.Lerp(start, land, u);
            p.y += 4f * jumpApexHeight * u * (1f - u);
            transform.position = p;
            agent.nextPosition = new Vector3(p.x, agent.nextPosition.y, p.z);
            if (_telegraph != null) _telegraph.SetFill01((jumpWindupSeconds + air) / total);
            if (air < swingStart)
                ScrubAttackClip(Mathf.Lerp(0.12f, attackWindupClipEnd, Mathf.Clamp01(air / (swingStart * 0.6f))));
            else
            {
                if (arc == null && bladeTrail != null) bladeTrail.SetEmitting(true);
                float su = Mathf.Clamp01((air - swingStart) / Mathf.Max(0.01f, jumpSlamSwingSeconds));
                ScrubAttackClip(Mathf.Lerp(attackWindupClipEnd, attackSwingClipEnd, su * su));
            }
            if (air >= jumpAirSeconds) break;
            yield return null;
        }
        transform.position = land;
        EndJumpAirborne();
        DisposeTelegraph();
        ScrubAttackClip(attackSwingClipEnd);
        if (bladeTrail != null) bladeTrail.SetEmitting(false);

        // 3) 着地＝当たり（床の円と同じ場所・同じ大きさ）
        _jumpHitbox.transform.position = slam + Vector3.up * 0.6f;
        _jumpHitbox.BeginMeleeHitWindow();
        _jumpHitbox.PollPlayerOverlapNow();
        PlaySfx(jumpLandSfx, jumpSfxVolume);
        if (jumpLandingVfxPrefab != null)
        {
            GameObject vfx = VfxPrefabUtility.Instantiate(jumpLandingVfxPrefab, slam + Vector3.up * 0.05f, Quaternion.identity);
            if (vfx != null) { vfx.transform.localScale *= jumpLandingVfxScale; Destroy(vfx, 2f); }
        }
        if (jumpLandShakeAmplitude > 0f && _player != null && FlatTo(_player.position, slam).magnitude < 8f)
            GameplayCameraShake.Impulse(jumpLandShakeAmplitude, 0.25f, 30f, 1.2f);
        float h = 0f;
        while (h < jumpHitSeconds) { h += Time.deltaTime; _jumpHitbox.PollPlayerOverlapNow(); yield return null; }
        _jumpHitbox.EndMeleeHitWindow();

        // 4) 剣を叩きつけたまま硬直（撃ちどき・斬りどき）→ ゆっくり起き上がる
        float r = 0f;
        IsInJumpLandingRecover = true;
        while (r < jumpRecoverSeconds)
        {
            if (r >= jumpRecoverSeconds * 0.6f && animator != null && animator.speed == 0f) animator.speed = 0.8f;
            r += Time.deltaTime;
            yield return null;
        }
        IsInJumpLandingRecover = false;
        RestoreAttackAnimSpeed();
        _attackRoutine = null;
        SetMode(Mode.Recover);
    }
    float _attackClipLength;

    /// <summary>
    /// 斬りクリップの長さ。割り当てたクリップ → 今のクリップ情報（一番重いもの）→ 前に取れた値、の順。
    /// 0 を返すと溜めのスクラブが止まり、構えずに振り始めで当たりが出る（2026-09-23 に実測）ので、絶対に 0 にしない。
    /// </summary>
    float ResolveAttackClipLength()
    {
        if (attackClip != null && attackClip.length > 0.05f)
            return _knownAttackClipLength = attackClip.length;
        float best = 0f, bestW = -1f;
        if (animator != null)
        {
            AnimatorClipInfo[] infos = animator.GetCurrentAnimatorClipInfo(0);
            for (int i = 0; i < infos.Length; i++)
                if (infos[i].clip != null && infos[i].weight > bestW) { bestW = infos[i].weight; best = infos[i].clip.length; }
            if (best > 0.05f && animator.GetCurrentAnimatorStateInfo(0).IsName(attackStateName))
                _knownAttackClipLength = best;
        }
        return _knownAttackClipLength > 0.05f ? _knownAttackClipLength : 1.13f;
    }

    /// <summary>
    /// 斬りの当たり: 今この瞬間、プレイヤーが赤い扇（telegraphRadius / telegraphHalfAngleDegrees）の中にいるか。
    /// 扇は溜めの最後の向きのまま振るので、同じ位置・向きで判定すれば見た目と一致する。
    /// </summary>
    void TrySectorSlashHit()
    {
        if (!slashDamageBySector || meleeHitbox == null || _player == null)
            return;
        if (_playerHealth == null || _playerHealth.transform != _player)
        {
            _playerHealth = _player.GetComponentOrNull<Health>() ?? _player.GetComponentInParent<Health>();
            _playerCc = _player.GetComponent<CharacterController>();
        }
        if (_playerHealth == null || _playerHealth.IsDead)
            return;

        Vector3 origin = transform.position;
        float dy = _player.position.y - origin.y;
        if (dy < sectorHitHeightRange.x || dy > sectorHitHeightRange.y)
            return;
        Vector3 to = FlatTo(_player.position, origin);
        float d = to.magnitude;
        float bodyR = _playerCc != null ? _playerCc.radius : 0.3f;
        if (d - bodyR > telegraphRadius)
            return;
        if (d > 0.05f)
        {
            // 体の半径ぶん、扇の縁にかかっていれば当たり
            float slack = Mathf.Atan2(bodyR, d) * Mathf.Rad2Deg;
            if (Vector3.Angle(FlatForward(), to) > telegraphHalfAngleDegrees + slack)
                return;
        }
        meleeHitbox.TryApplyToPlayerExternally(_playerHealth, _player);
    }

    float ResolveCurrentClipLength()
    {
        if (animator == null) return 0f;
        AnimatorClipInfo[] infos = animator.GetCurrentAnimatorClipInfo(0);
        for (int i = 0; i < infos.Length; i++)
            if (infos[i].clip != null) return infos[i].clip.length;
        return 0f;
    }

    void ScrubAttackClip(float clipSeconds)
    {
        if (animator == null || !animator.isActiveAndEnabled || _attackClipLength <= 0f) return;
        animator.Play(attackStateName, 0, Mathf.Clamp01(clipSeconds / _attackClipLength));
    }

    [Header("斬りの三日月（刃の通り道）")]
    [SerializeField] bool showSlashArc = true;
    [SerializeField] Material slashArcMaterial;
    [SerializeField] Color slashArcCoreColor = new Color(1f, 0.85f, 0.7f, 0.75f);
    [SerializeField] Color slashArcEdgeColor = new Color(1f, 0.2f, 0.08f, 0.5f);
    [SerializeField, Min(0.02f)] float slashArcFadeSeconds = 0.22f;
    [SerializeField, Range(4, 40)] int slashArcSamples = 18;
    Transform _slashBlade; Vector3 _slashBladeRootLocal, _slashBladeTipLocal; float _slashArcStart;

    // 振りを始める前に、クリップを細かくなぞって刃の通り道を集める（同じフレームの中で戻す）
    EnemySlashArc BuildSlashArc()
    {
        if (!showSlashArc || slashArcMaterial == null || animator == null) return null;
        if (_slashBlade == null)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == "banja_blade") { _slashBlade = t; break; }
            if (_slashBlade == null) return null;
            MeshFilter mf = _slashBlade.GetComponent<MeshFilter>();
            Bounds b = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.up * 0.5f, Vector3.one);
            _slashBladeTipLocal = b.center + Vector3.up * b.extents.y;
            _slashBladeRootLocal = b.center + Vector3.up * (b.extents.y * 0.25f);
        }
        // 振りかぶり（頭の上・後ろ）は描かない。刃が前へ降りてくる所から
        _slashArcStart = Mathf.Max(attackWindupClipEnd, attackHitClipStart - 0.04f);
        var roots = new System.Collections.Generic.List<Vector3>(slashArcSamples + 1);
        var tips = new System.Collections.Generic.List<Vector3>(slashArcSamples + 1);
        for (int i = 0; i <= slashArcSamples; i++)
        {
            float u = (float)i / slashArcSamples;
            ScrubAttackClip(Mathf.Lerp(_slashArcStart, attackSwingClipEnd, u));
            animator.Update(0f);
            roots.Add(_slashBlade.TransformPoint(_slashBladeRootLocal));
            tips.Add(_slashBlade.TransformPoint(_slashBladeTipLocal));
        }
        ScrubAttackClip(attackWindupClipEnd);
        animator.Update(0f);
        return EnemySlashArc.Create(roots, tips, slashArcMaterial, slashArcCoreColor, slashArcEdgeColor, slashArcFadeSeconds);
    }

    void SpawnSwingVfx()
    {
        if (attackSwingVfxPrefab == null) return;
        Vector3 pos = transform.TransformPoint(attackSwingVfxLocalOffset);
        Quaternion rot = transform.rotation * Quaternion.Euler(attackSwingVfxLocalEuler);
        GameObject vfx = VfxPrefabUtility.Instantiate(attackSwingVfxPrefab, pos, rot);
        if (vfx == null) return;
        vfx.transform.localScale *= attackSwingVfxScale;
        // 素材の多くは Play On Awake が OFF（デモ側のスクリプトが鳴らす）
        ParticleSystem ps = vfx.GetComponent<ParticleSystem>();
        if (ps != null) ps.Play(true);
        else foreach (ParticleSystem c in vfx.GetComponentsInChildren<ParticleSystem>()) c.Play(false);
        Destroy(vfx, attackSwingVfxLifetime);
    }

    void RestoreAttackAnimSpeed()
    {
        if (!_attackAnimSlowed) return;
        _attackAnimSlowed = false;
        if (animator != null) animator.speed = 1f;
    }

    void CancelAttackForParry()
    {
        RestoreAttackAnimSpeed();
        DisposeTelegraph();
        meleeHitbox?.EndMeleeHitWindow();
        if (animator != null && animator.isActiveAndEnabled)
        {
            if (_atkH != 0) animator.ResetTrigger(_atkH);
            if (!string.IsNullOrEmpty(parryReturnStateName))
                animator.CrossFadeInFixedTime(parryReturnStateName, 0.08f, 0);
        }
        _attackRoutine = null;
        _nextAttackTime = Time.time + 0.6f;
        SetMode(Mode.StepIn);
        if (guard != null)
            guard.GuardAndCutNow();
        if (logModes)
            Debug.Log($"[BanjaCombatAI] {name}: 斬りの溜め中に魔法 → 構えで払う", this);
    }

    void PlaySfx(AudioClip[] clips, float volume)
    {
        if (clips == null || clips.Length == 0) return;
        AudioClip c = clips[Random.Range(0, clips.Length)];
        if (c != null) CombatOneShotAudio.PlayAtPoint(c, transform.position + Vector3.up * 1.2f, volume, 0.95f, 1.05f);
    }

    void AbortAttack()
    {
        EndJumpAirborne();
        if (_jumpHitbox != null) _jumpHitbox.EndMeleeHitWindow();
        if (bladeTrail != null) bladeTrail.SetEmitting(false);
        RestoreAttackAnimSpeed();
        if (_attackRoutine != null)
        {
            StopCoroutine(_attackRoutine);
            _attackRoutine = null;
        }
        meleeHitbox?.EndMeleeHitWindow();
        DisposeTelegraph();
    }

    void DisposeTelegraph()
    {
        if (_telegraph != null)
        {
            _telegraph.Dispose();
            _telegraph = null;
        }
    }

    // ── 動かす ───────────────────────────────────────

    void MoveTo(Vector3 goal, float speed)
    {
        agent.isStopped = false;
        agent.speed = speed;
        if (NavMesh.SamplePosition(goal, out NavMeshHit hit, 2f, agent.areaMask)
            && (!agent.hasPath || (agent.destination - hit.position).sqrMagnitude > 0.25f))
            agent.SetDestination(hit.position);
    }

    void DriveVelocity(Vector3 v)
    {
        if (agent.hasPath) agent.ResetPath();
        agent.isStopped = false;
        Vector3 step = v * Time.deltaTime;
        if (NavMesh.Raycast(transform.position, transform.position + step, out NavMeshHit block, agent.areaMask))
            step = (block.position - transform.position) * 0.9f;
        agent.Move(step);
    }

    void StopAgent()
    {
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return;
        if (agent.hasPath) agent.ResetPath();
        agent.velocity = Vector3.zero;
    }

    bool CanMove(Vector3 dir, float dist) =>
        !NavMesh.Raycast(transform.position, transform.position + dir.normalized * dist, out _, agent.areaMask);

    void Face(Vector3 dir, float weight)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation,
            Quaternion.LookRotation(dir.normalized, Vector3.up), turnSpeedDegrees * weight * Time.deltaTime);
    }

    void FaceTarget(Vector3 worldPos, float degreesPerSecond)
    {
        Vector3 to = FlatTo(worldPos, transform.position);
        if (to.sqrMagnitude < 1e-6f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation,
            Quaternion.LookRotation(to.normalized, Vector3.up), degreesPerSecond * Time.deltaTime);
    }

    void DriveAnimator(bool strafing)
    {
        if (animator == null || !animator.isActiveAndEnabled) return;
        Vector3 v = Velocity();
        float spd = v.magnitude;
        _smoothSpeed = Mathf.Lerp(_smoothSpeed, spd, 1f - Mathf.Exp(-10f * Time.deltaTime));
        bool moving = _smoothSpeed > 0.15f;
        SetBool(_strafeH, strafing);
        SetBool(_moveH, moving);
        Vector3 local = transform.InverseTransformDirection(v);
        local.y = 0f;
        float mul = 1f;
        if (!matchFootSpeed)
        {
            SetBool(_runH, !strafing && spd > 3.5f);
            if (_spdH != 0) animator.SetFloat(_spdH, spd * animatorSpeedScale, animatorDampSeconds, Time.deltaTime);
            float norm = Mathf.Max(0.5f, strafeSpeed);
            if (_mxH != 0) animator.SetFloat(_mxH, Mathf.Clamp(local.x / norm, -1f, 1f), animatorDampSeconds, Time.deltaTime);
            if (_mzH != 0) animator.SetFloat(_mzH, Mathf.Clamp(local.z / norm, -1f, 1f), animatorDampSeconds, Time.deltaTime);
            return;
        }

        if (strafing)
        {
            // 向きは単位ベクトル（歩きのクリップを重みいっぱいで使う）。速さは再生速度で合わせる
            Vector3 dir = local.sqrMagnitude > 1e-4f ? local.normalized : Vector3.zero;
            float w = Mathf.Clamp01(_smoothSpeed / 0.3f);
            if (_mxH != 0) animator.SetFloat(_mxH, dir.x * w, 0.15f, Time.deltaTime);
            if (_mzH != 0) animator.SetFloat(_mzH, dir.z * w, 0.15f, Time.deltaTime);
            float clipSpeed = Mathf.Lerp(clipWalkSideSpeed, clipWalkForwardSpeed, Mathf.Abs(dir.z));
            if (moving) mul = _smoothSpeed / clipSpeed;
            SetBool(_runH, false);
        }
        else
        {
            // WalkRun: Speed 0＝歩き / 10＝走り
            float blend01 = Mathf.Clamp01((_smoothSpeed - clipWalkForwardSpeed) / Mathf.Max(0.1f, clipRunSpeed - clipWalkForwardSpeed));
            if (_spdH != 0) animator.SetFloat(_spdH, blend01 * 10f, 0.1f, Time.deltaTime);
            SetBool(_runH, blend01 > 0.5f);
            float clipSpeed = Mathf.Lerp(clipWalkForwardSpeed, clipRunSpeed, blend01);
            if (moving) mul = _smoothSpeed / clipSpeed;
        }
        if (_locoH != 0)
            animator.SetFloat(_locoH, Mathf.Clamp(mul, locoSpeedMulRange.x, locoSpeedMulRange.y));
    }

    float _smoothSpeed;

    // 突進・ステップの最中（体は別の部品が動かす）の足。
    // 前の横歩きの値が残ったままだと、止まっているのに足だけ歩き続ける（溜め中）／
    // 横歩きのまま走る（突進中）。溜めは立ち止まり、走りは走りクリップを速さに合わせて回す。
    void DriveAnimatorHandsOff()
    {
        if (animator == null || !animator.isActiveAndEnabled) return;
        Vector3 v = Velocity();
        float spd = v.magnitude;
        _smoothSpeed = spd;
        bool moving = spd > 0.5f;
        SetBool(_strafeH, false);
        SetBool(_moveH, moving);
        SetBool(_runH, moving);
        if (_mxH != 0) animator.SetFloat(_mxH, 0f);
        if (_mzH != 0) animator.SetFloat(_mzH, 0f);
        if (_spdH != 0) animator.SetFloat(_spdH, moving ? 10f : 0f);
        if (_locoH != 0)
            animator.SetFloat(_locoH, moving ? Mathf.Clamp(spd / Mathf.Max(0.1f, clipRunSpeed), locoSpeedMulRange.x, locoSpeedMulRange.y) : 1f);
    }

    // ── 小物 ─────────────────────────────────────────

    Vector3 Velocity()
    {
        Vector3 v = Time.deltaTime > 1e-5f ? (transform.position - _lastPos) / Time.deltaTime : Vector3.zero;
        v.y = 0f;
        return v;
    }

    void FindPlayer()
    {
        if (_player != null) return;
        GameObject p = GameObject.FindGameObjectWithTag(playerTag);
        if (p != null) _player = p.transform;
    }

    float PlanarDistance() => _player == null ? float.PositiveInfinity : FlatTo(_player.position, transform.position).magnitude;
    static Vector3 FlatTo(Vector3 p, Vector3 from) { Vector3 d = p - from; d.y = 0f; return d; }
    Vector3 FlatForward() { Vector3 f = transform.forward; f.y = 0f; return f.sqrMagnitude < 1e-6f ? Vector3.forward : f.normalized; }

    int Hash(string p, AnimatorControllerParameterType t)
    {
        if (animator == null || string.IsNullOrEmpty(p) || animator.runtimeAnimatorController == null) return 0;
        foreach (var x in animator.parameters) if (x.type == t && x.name == p) return x.nameHash;
        return 0;
    }

    void SetBool(int h, bool v)
    {
        if (h != 0 && animator != null && animator.isActiveAndEnabled) animator.SetBool(h, v);
    }
}
