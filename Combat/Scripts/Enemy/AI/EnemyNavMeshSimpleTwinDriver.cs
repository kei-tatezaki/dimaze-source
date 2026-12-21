using System;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

/// <summary>
/// TwinTap 敵向けの最小 NavMesh 追跡: 遠方はプレイヤーへ直進リパス。プレイヤーから一定距離以上離れている間は走行速度・アニメ上限を上げる。
/// 警告範囲トリガー内の外周では Nav を止めて様子見（アイドル）。攻撃射程内では詰め／攻撃のため停止しない。
/// 警告用 <see cref="Collider"/> が無い場合のみ XZ 距離で入退する。
/// 攻撃は既定で「攻撃命令」フロー: 交戦リング内でランダム抽選 → 命令後は警戒を上書きして接近 → 射程で <see cref="EnemyController.TryDispatchAnimatorAttack"/>。
/// <see cref="EnemyController.chasePlayer"/> や CharacterController 並進とは併用しない。
/// 接敵中の移動モードは毎フレームどれか一つだけ: NavApproach / OrbitStrafe（Move） / AttackCommandChase。攻撃モーション中は移動しない。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
[DefaultExecutionOrder(-35)]
public class EnemyNavMeshSimpleTwinDriver : MonoBehaviour
{
    const string MotionRootNameSuffix = "_MotionRoot";

    public enum TwinEngagementLocomotionKind
    {
        None,
        NavApproach,
        OrbitStrafe,
        AttackCommandChase,
    }

    [SerializeField] Transform chaseTarget;
    [SerializeField] string playerTag = "Player";
    [SerializeField] NavMeshAgent agent;
    [SerializeField] EnemyController enemyController;
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyCombatRangeTrigger combatRangeTrigger;
    [SerializeField] EnemyAlertOrbitMovement alertOrbitMovement;
    [SerializeField] Health health;

    [Header("追跡ゲート")]
    [Tooltip("ON: 接敵モード（EnemyEngagementBrain）以外は Nav 追跡しない。脳が無い敵も追わない（どこからでも追うのを防ぐ）。")]
    [SerializeField] bool requireEngagementBrainForNavChase = true;
    [Tooltip("ON かつ VisionSensor があるとき、視界外では Nav 追跡を止める。")]
    [SerializeField] bool stopNavChaseWhenPlayerNotVisible = true;
    [Tooltip("0 なら VisionSensor の viewDistance を上限にする。正のとき XZ 距離の上限（m）。")]
    [SerializeField, Min(0f)] float maxNavChaseDistanceXZ;

    [SerializeField, Min(0.02f)] float repathIntervalSeconds = 0.25f;
    [SerializeField, Min(0.01f)] float agentSpeed = 3.5f;
    [Tooltip("NavMeshAgent の到着判定距離。EnemyController があるとき attackRange より大きいと射程外で止まるため、実行時に attackRange 未満へ抑える。")]
    [SerializeField, Min(0.05f)] float stoppingDistance = 1.6f;
    [Tooltip("EnemyController が無いときのみ、攻撃距離のフォールバック（XZ m）。付いていれば EnemyController.attackRange を使う。")]
    [SerializeField, Min(0.05f)] float attackTriggerDistanceXZ = 1.4f;
    [Tooltip("脳の Alert 中: 視界があれば低速でプレイヤーへ近づく。")]
    [SerializeField] bool approachDuringBrainAlert = true;
    [Tooltip("Alert 中の NavMeshAgent.speed（接敵前の様子見。小さいほどプレイヤーが詰めやすい）。")]
    [SerializeField, Min(0.1f)] float brainAlertApproachSpeed = 1.65f;
    [Tooltip("脳の警戒（Alert）フェーズでプレイヤーから保つ目標 XZ 距離（m）。")]
    [SerializeField, Min(1f)] float brainAlertStandoffDistanceMeters = 5f;
    [Tooltip("目標距離の許容幅（m）。この帯内では Nav 前進を止める。")]
    [SerializeField, Min(0.1f)] float brainAlertStandoffToleranceMeters = 0.55f;
    [Tooltip("攻撃命令後: プレイヤー Transform へ直追い（距離リングで止めない）。")]
    [SerializeField] bool attackCommandChasePlayerDirectly = true;
    [Tooltip("攻撃命令の直追い時の NavMesh stoppingDistance（0 でプレイヤーまで詰める）。")]
    [SerializeField, Min(0f)] float attackCommandChaseStoppingDistance;
    [Tooltip("Alert 中のリパス間隔（秒）。接敵追跡より長くするとプレイヤー移動への反応が鈍くなる。")]
    [SerializeField, Min(0.05f)] float brainAlertRepathIntervalSeconds = 0.65f;
    [Tooltip("Alert 中: プレイヤーがこの距離以上動いたときだけ目的地を更新（0 で毎回更新）。")]
    [SerializeField, Min(0f)] float brainAlertMinPlayerMoveBeforeRepath = 0.5f;

    [Header("攻撃命令")]
    [Tooltip("ON: 交戦リング内でランダムに「攻撃命令」→ 命令後は警戒より優先して接近 → 射程内で TryDispatchAnimatorAttack。OFF: 攻撃トリガー内なら間隔で攻撃（Banja 推奨）。")]
    [SerializeField] bool requireAttackCommandToDispatch;
    [Tooltip("ON: Attack 送出は真正面・手前距離のみ（attackRange より reachInset 手前）。")]
    [SerializeField] bool requireStrictMeleeDispatchRange = true;
    [Tooltip("attackRange から引く手前距離（m）。Banja 1.75 なら 0.38 → 約 1.37m 以内で振る。")]
    [SerializeField, Min(0f)] float strikeDispatchReachInsetMeters = 0.38f;
    [SerializeField, Range(5f, 89f)] float strikeDispatchMaxAngleDegrees = 42f;
    [SerializeField, Min(0.05f)] float strikeDispatchMaxLateralOffsetMeters = 0.55f;
    [Tooltip("0 より大きいとき: この XZ 距離以内で攻撃命令の抽選（PreviewRoot 基準）。0 のときは attackEngageMaxDistance が正ならそれ、どちらも無効なら自動（約12m）。")]
    [SerializeField, Min(0f)] float attackCommandIssueMaxDistance;
    [Tooltip("0 以下で無効。正のとき、抽選はこの距離より内側のプレイヤーのみ。")]
    [SerializeField, Min(0f)] float attackEngageMaxDistance = 10f;
    [Tooltip("攻撃命令を試すまでの待ち秒（この範囲で毎回ランダム）。")]
    [SerializeField, Min(0.05f)] float attackCommandRandomIssueMinDelay = 0.22f;
    [SerializeField, Min(0.05f)] float attackCommandRandomIssueMaxDelay = 0.85f;
    [Tooltip("待ち時間が来たフレームで、この確率で攻撃命令を1回立てる。1 で必ず通る。")]
    [SerializeField, Range(0f, 1f)] float attackCommandRandomIssueProbability = 0.62f;
    [Tooltip("未設定なら上記の個別値を使用。設定時は Awake で上書き（Banja 等で共通調整）。")]
    [SerializeField] EnemyAttackCommandTuning attackCommandTuning;
    [Tooltip("攻撃成功後、次の攻撃命令抽選までの最短〜最長秒（Time.time）。")]
    [SerializeField, Min(0.2f)] float attackCommandReRollAfterStrikeMinSeconds = 1.3f;
    [SerializeField, Min(0.2f)] float attackCommandReRollAfterStrikeMaxSeconds = 2.6f;
    [Tooltip("未設定なら視界チェックなし（常に見えている扱い）。")]
    [SerializeField] EnemyVisionSensor visionSensor;
    [SerializeField] EnemyNavMeshFreeRoam freeRoam;
    [SerializeField, Min(0f)] float unlatchAttackCommandAfterUnseenSeconds = 2f;

    [Header("警戒（様子見）")]
    [FormerlySerializedAs("enableVigilOrbit")]
    [Tooltip("ON: 警告範囲の状態を有効（Animator Vigil Bool 等）。")]
    [SerializeField] bool enableVigilHold = true;
    [Tooltip("ON のときだけ、警告範囲内かつ攻撃射程外で Nav 前進を止める。OFF 推奨（Orbit 横歩き／接近に任せる）。")]
    [SerializeField] bool vigilStopsNavAdvance;
    [Tooltip("敵の子などに置いた警告用トリガー（Is Trigger ON）。空なら子から名前に「alert」を含むトリガーを自動検索。")]
    [SerializeField] Collider vigilAlertZoneCollider;
    [Tooltip("ClosestPoint 判定の余白（メートル）。")]
    [SerializeField, Min(1e-4f)] float vigilAlertZoneSlackMeters = 0.06f;
    [Tooltip("警告 Collider が無いときのみ: この XZ 距離以下で警戒（停止）に入る。")]
    [SerializeField, Min(0.5f)] float vigilEnterDistanceXZ = 6.5f;
    [Tooltip("警告 Collider が無いときのみ: この距離より離れたら警戒解除。")]
    [SerializeField, Min(0.5f)] float vigilExitDistanceXZ = 8.5f;
    [Tooltip("空でなければ警戒中に Animator.SetBool（Animator にパラメータが必要）。")]
    [SerializeField] string animatorVigilBoolParam = "";

    [Header("Animator（任意）")]
    [SerializeField] bool driveLocomotionAnimator = true;
    [SerializeField] Animator locomotionAnimator;
    [SerializeField] string animatorSpeedParam = "Speed";
    [Tooltip("Banja 等: Idle→Walk の遷移に使うブール。空なら書き込まない。")]
    [SerializeField] string animatorMoveParam = "Move";
    [SerializeField] string animatorMoveXParam = "MoveX";
    [SerializeField] string animatorMoveZParam = "MoveZ";
    [SerializeField] string animatorIsStrafingParam = "IsStrafing";
    [SerializeField, Min(0f)] float animatorSpeedScale = 2f;
    [Tooltip("Speed を上げるときだけ掛ける係数（大きいほど加速時にアニメが追いつき、スライド感が減る）。")]
    [SerializeField, Min(1f)] float animatorSpeedRampUpMultiplier = 1.85f;
    [SerializeField, Min(0.01f)] float animatorMoveSpeedSmoothing = 12f;
    [SerializeField, Min(0.01f)] float animatorStrafeDirectionSmoothing = 12f;

    [Header("距離に応じた走り")]
    [SerializeField] bool enableDistanceBasedRun = true;
    [Tooltip("プレイヤー（chaseTarget）との XZ 距離がこの値以上で走行モードへ。解除はヒステリシスでより近い距離まで。")]
    [SerializeField, Min(0.5f)] float runEnterDistanceXZ = 6f;
    [SerializeField, Min(0.1f)] float runExitHysteresisMeters = 1.25f;
    [Tooltip("走行中の NavMeshAgent.speed。ごく小さいときは歩き速度の約 1.7 倍を使う。")]
    [SerializeField, Min(0.01f)] float runAgentSpeed = 4.9f;
    [Tooltip("走行中に Animator Speed の上限（Banja WalkRun Blend は 0..10）。")]
    [SerializeField, Min(0.1f)] float animatorRunSpeedScale = 5.5f;
    [Tooltip("空なら書き込まない。走行モードかつ実際にパス意図で動くとき true。")]
    [SerializeField] string animatorRunBoolParam = "IsRunning";

    [Header("接敵時の向き")]
    [Tooltip("ON: Nav 停止中・警戒様子見中もプレイヤーへ Yaw を向ける（Banja 等 facePlayer=OFF でも目線が追える）。")]
    [SerializeField] bool facePlayerDuringEngagement = true;
    [Tooltip("横歩き（Orbit）中の Nav agent.speed 上限。0 なら alertOrbitMovement.orbitStrafeSpeed に合わせる。")]
    [SerializeField, Min(0f)] float orbitStrafeCapAgentSpeed = 0f;
    [Tooltip("横歩き中の Animator Speed（0 なら animatorSpeedScale × 下の倍率）。")]
    [SerializeField, Min(0f)] float orbitStrafeAnimatorSpeed = 0f;
    [Tooltip("横歩き中に通常ロコモ Speed へ掛ける倍率（Banja の WalkRun 上限 10 想定）。")]
    [SerializeField, Min(0.5f)] float orbitStrafeAnimatorSpeedMultiplier = 2.75f;
    [SerializeField, Min(0f)] float facePlayerTurnSpeed = 540f;
    [Tooltip("接敵Yawの絶対上限（度/秒）。0 なら facePlayerTurnSpeed（および EnemyController.turnSpeed）を上限にする。")]
    [SerializeField, Min(0f)] float maxEngagementYawTurnSpeed = 0f;
    [Tooltip("Attack 送出直後、この秒数は向き追従の優先度を上げる（回転速度は上限を超えない）。")]
    [SerializeField, Min(0.05f)] float facingBoostSecondsAfterAttackDispatch = 0.28f;
    [Tooltip("非推奨: 上限を超えるブーストには使わない。互換のため残置。")]
    [SerializeField, Min(90f)] float facingBoostTurnSpeed = 540f;

    [Header("デバッグ")]
    [Tooltip("ON: TryDispatchAnimatorAttack 失敗時に理由を LogWarning（間引きあり）。")]
    [SerializeField] bool debugLogAttackDispatchFailures;
    [SerializeField, Min(0.1f)] float debugAttackDispatchLogIntervalSeconds = 0.75f;

    [Header("回転突進（任意）")]
    [Tooltip("設定時、攻撃命令の近接振りを予兆付き回転突進に差し替える。")]
    [SerializeField] EnemyTelegraphedSpinCharge spinCharge;
    [Tooltip("突進命令中は直進追いより横歩き寄りで接近する。")]
    [SerializeField] bool preferOrbitApproachWhileSpinChargeIntent = true;

    [Tooltip("ON: 突進が撃てない距離（近すぎる・遠すぎる）では通常の近接振りに落とす。\n\n"
        + "突進には助走が要るので最短距離があり、密着した相手には撃てない。"
        + " そこはちょうどプレイヤーが詰めたい距離なので、OFF のままだと"
        + "『予兆を見て前に踏み込めば何もされない』という抜け道になる。\n\n"
        + "ON にすると、離れていれば突進・密着すれば斬り、と距離で手が分かれる。")]
    [SerializeField] bool allowMeleeFallbackWhenSpinChargeRefused = true;

    float _nextRepathUnscaled;
    float _nextAttackDispatchFailLogTime;
    float _attackFacingBoostUntilUnscaled;
    float _animSpeedSmoothed;
    float _smoothedAnimMoveX;
    float _smoothedAnimMoveZ;
    int _speedHash;
    int _moveHash;
    int _moveXHash;
    int _moveZHash;
    bool _hasStrafeAnimatorParams;
    int _vigilBoolHash;
    int _runBoolHash;
    int _isStrafingHash;
    bool _strafeParamChecked;

    /// <summary>横歩きの印が Animator にあるか（無い体＝マジャーク等で毎フレームエラーを出さない。最初の 1 回だけ調べる）。</summary>
    bool StrafeParamOk()
    {
        if (_isStrafingHash == 0 || locomotionAnimator == null)
            return false;
        if (!_strafeParamChecked)
        {
            _strafeParamChecked = true;
            bool found = false;
            foreach (AnimatorControllerParameter prm in locomotionAnimator.parameters)
            {
                if (prm.nameHash == _isStrafingHash) { found = true; break; }
            }
            if (!found)
                _isStrafingHash = 0;
        }
        return _isStrafingHash != 0;
    }

    bool _vigilActive;
    bool _runLocomotionLatch;

    bool _attackCommandZoneActive;
    /// <summary>攻撃命令が出ており、接近→振りまでの一連の意図が有効。</summary>
    bool _attackIntentActive;
    float _nextAttackCommandRandomRollTime;
    float _unseenForAttackIntentSinceUnscaled;
    Vector3 _lastBrainAlertRepathPlayerPos;
    bool _hasBrainAlertRepathPlayerPos;
    bool _orbitStrafeAnimActive;
    Vector2 _orbitStrafeAnimLocal;
    float _orbitStrafeAnimSpeed;
    bool _attackChaseAutoBrakingOverridden;
    EnemySolidBody _solidBody;
    bool _solidBodyResolved;
    TwinEngagementLocomotionKind _locomotionKind = TwinEngagementLocomotionKind.None;

    public bool RequiresAttackCommandForDispatch => requireAttackCommandToDispatch;
    public bool HasActiveAttackIntent => _attackIntentActive;

    public void AssignChaseTarget(Transform target)
    {
        if (target != null)
            chaseTarget = target;
    }

    /// <summary>接敵移動は本コンポーネントのみ（Orbit / Controller 並進と併用しない）。</summary>
    public bool OwnsExclusiveLocomotion => isActiveAndEnabled;
    public TwinEngagementLocomotionKind CurrentLocomotionKind => _locomotionKind;

    public float AttackCommandIssueProbability => attackCommandRandomIssueProbability;

    public void SetAttackCommandIssueProbability(float probability) =>
        attackCommandRandomIssueProbability = Mathf.Clamp01(probability);

    public void ConfigureAttackCommandTuning(
        float issueProbability,
        float randomIssueMinDelay,
        float randomIssueMaxDelay,
        float reRollAfterStrikeMinSeconds,
        float reRollAfterStrikeMaxSeconds)
    {
        attackCommandRandomIssueProbability = Mathf.Clamp01(issueProbability);
        attackCommandRandomIssueMinDelay = Mathf.Max(0.05f, randomIssueMinDelay);
        attackCommandRandomIssueMaxDelay = Mathf.Max(
            attackCommandRandomIssueMinDelay,
            randomIssueMaxDelay);
        attackCommandReRollAfterStrikeMinSeconds = Mathf.Max(0.2f, reRollAfterStrikeMinSeconds);
        attackCommandReRollAfterStrikeMaxSeconds = Mathf.Max(
            attackCommandReRollAfterStrikeMinSeconds,
            reRollAfterStrikeMaxSeconds);
    }

    void Awake()
    {
        agent = agent != null ? agent : GetComponent<NavMeshAgent>();
        if (enemyController == null)
            enemyController = this.GetComponentOrNull<EnemyController>()
                ?? GetComponentInParent<EnemyController>()
                ?? GetComponentInChildren<EnemyController>(true);
        ResolveEngagementBrainReference();
        EnsureNavChasePerceptionComponents();
        if (freeRoam == null)
            freeRoam = GetComponent<EnemyNavMeshFreeRoam>();
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        if (locomotionAnimator == null)
            locomotionAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (visionSensor == null)
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>()
                ?? GetComponentInChildren<EnemyVisionSensor>(true)
                ?? GetComponentInParent<EnemyVisionSensor>();
        if (combatRangeTrigger == null)
            combatRangeTrigger = this.GetComponentOrNull<EnemyCombatRangeTrigger>()
                ?? GetComponentInChildren<EnemyCombatRangeTrigger>(true)
                ?? GetComponentInParent<EnemyCombatRangeTrigger>();
        EnsureAlertOrbitMovement();
        DisableCompetingLocomotionDriversOnHost();
        if (spinCharge == null)
            spinCharge = this.GetComponentOrNull<EnemyTelegraphedSpinCharge>()
                ?? GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        _speedHash = string.IsNullOrEmpty(animatorSpeedParam) ? 0 : Animator.StringToHash(animatorSpeedParam);
        _moveHash = string.IsNullOrEmpty(animatorMoveParam) ? 0 : Animator.StringToHash(animatorMoveParam);
        _moveXHash = string.IsNullOrEmpty(animatorMoveXParam) ? 0 : Animator.StringToHash(animatorMoveXParam);
        _moveZHash = string.IsNullOrEmpty(animatorMoveZParam) ? 0 : Animator.StringToHash(animatorMoveZParam);
        CacheStrafeAnimatorParameters();
        _vigilBoolHash = string.IsNullOrEmpty(animatorVigilBoolParam) ? 0 : Animator.StringToHash(animatorVigilBoolParam);
        _runBoolHash = string.IsNullOrEmpty(animatorRunBoolParam) ? 0 : Animator.StringToHash(animatorRunBoolParam);
        _isStrafingHash = string.IsNullOrEmpty(animatorIsStrafingParam) ? 0 : Animator.StringToHash(animatorIsStrafingParam);
        if (vigilAlertZoneCollider == null)
            vigilAlertZoneCollider = FindVigilAlertColliderInHierarchy();
        SanitizeEditorSerializeRefs();
        ApplyAttackCommandTuningIfAssigned();
    }

    void ApplyAttackCommandTuningIfAssigned()
    {
        if (attackCommandTuning == null)
            return;

        attackCommandTuning.ApplyTo(this);
    }

    void ResolveEngagementBrainReference()
    {
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInParent<EnemyEngagementBrain>();
    }

    void EnsureAlertOrbitMovement()
    {
        if (alertOrbitMovement == null)
            alertOrbitMovement = this.GetComponentOrNull<EnemyAlertOrbitMovement>()
                ?? GetComponentInChildren<EnemyAlertOrbitMovement>(true);
        if (alertOrbitMovement == null)
            alertOrbitMovement = gameObject.AddComponent<EnemyAlertOrbitMovement>();
        alertOrbitMovement.ConfigureFromTwinDriver(this, vigilAlertZoneCollider);
    }

    void DisableCompetingLocomotionDriversOnHost()
    {
        foreach (EnemyNavMeshVisionChase visionChase in GetComponents<EnemyNavMeshVisionChase>())
        {
            if (visionChase != null && visionChase.enabled)
            {
                visionChase.enabled = false;
                Debug.LogWarning($"[EnemyNavMeshSimpleTwinDriver] {name}: EnemyNavMeshVisionChase を無効化（Twin と二重追従）", this);
            }
        }

        foreach (CombatAIController combatAi in GetComponents<CombatAIController>())
        {
            if (combatAi != null && combatAi.enabled)
            {
                combatAi.enabled = false;
                Debug.LogWarning($"[EnemyNavMeshSimpleTwinDriver] {name}: CombatAIController を無効化（Twin と二重追従）", this);
            }
        }
    }

    public Collider VigilAlertZoneCollider => vigilAlertZoneCollider;

    public bool IsPlayerInAlertZoneForOrbit(Transform player)
    {
        float dist = PlanarChaseDistanceToPlayer();
        return IsPlayerInAlertZone(player, dist);
    }

    bool IsPlayerInAlertZone(Transform player, float distXZ)
    {
        if (player == null)
            return false;

        if (enableVigilHold && VigilAlertColliderUsable())
        {
            if (IsProbeInsideCollider(vigilAlertZoneCollider, ResolvePlayerProbeWorld(player)))
                return true;
            return distXZ <= vigilExitDistanceXZ;
        }

        if (_vigilActive)
            return distXZ <= vigilExitDistanceXZ;
        return distXZ <= vigilEnterDistanceXZ;
    }

    float ResolveStrictMeleeReachMeters()
    {
        float strike = ResolveStrikeRange();
        if (strike <= 0.01f)
            return 0.55f;
        float inset = requireStrictMeleeDispatchRange
            ? Mathf.Max(0f, strikeDispatchReachInsetMeters)
            : 0.22f;
        return Mathf.Max(0.4f, strike - inset);
    }

    bool ShouldUseOrbitStrafeThisFrame(Transform player, float distXZ, bool inStrictDispatch)
    {
        if (alertOrbitMovement == null || !alertOrbitMovement.isActiveAndEnabled)
            return false;
        ResolveEngagementBrainReference();

        if (engagementBrain != null && !engagementBrain.IsEngagement && !engagementBrain.IsAlert)
            return false;
        if (requireAttackCommandToDispatch && _attackIntentActive)
            return false;
        if (inStrictDispatch
            && (alertOrbitMovement == null || !alertOrbitMovement.AllowsOrbitStrafeInsideAttackZone))
            return false;
        if (!IsPlayerInAlertZone(player, distXZ))
            return false;

        return alertOrbitMovement.ShouldTakeOverRadialChaseThisFrame();
    }

    bool TrySetNavDestinationToPlayer(Transform player)
    {
        if (player == null || !AgentNavUsable())
            return false;

        Vector3 goal = player.position;
        if (NavMesh.SamplePosition(goal, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
            goal = hit.position;

        agent.SetDestination(goal);
        return true;
    }

    bool IsEnemyAttackLocomotionFrozenThisFrame() =>
        enemyController != null && enemyController.IsEnemyAttackLikeBlockingLocomotion();

    IEnemyLocomotionOwner[] _locomotionOwners;
    bool _magicGuardResolved;

    bool AnyExternalLocomotionOwner()
    {
        if (_locomotionOwners == null)
            return false;
        for (int i = 0; i < _locomotionOwners.Length; i++)
        {
            var o = _locomotionOwners[i];
            if (o != null && (!(o is UnityEngine.Behaviour b) || b != null) && o.OwnsLocomotion)
                return true;
        }
        return false;
    }

    bool UsesSpinChargeAttack =>
        spinCharge != null && spinCharge.isActiveAndEnabled;

    bool IsSpinChargeOwningLocomotion =>
        UsesSpinChargeAttack && spinCharge.IsBusy;

    void FreezeLocomotionForEnemyAttackAnim()
    {
        _locomotionKind = TwinEngagementLocomotionKind.None;
        _runLocomotionLatch = false;
        SetAgentStoppedSafe(true);
        if (AgentNavUsable())
            agent.ResetPath();
    }

    void ApplyAttackCommandChaseAgentSettings(bool active)
    {
        if (agent == null)
            return;

        if (active)
        {
            if (!_attackChaseAutoBrakingOverridden)
            {
                _attackChaseAutoBrakingOverridden = true;
                agent.autoBraking = false;
            }

            // プレイヤーは EnemySolidBody の固体半径ぶんだけ体で押し戻される。stoppingDistance=0 で
            // プレイヤー中心まで詰めると、この押し戻し半径に食い込み続け「プレイヤーが下がり・敵が追う」
            // ループになる。自身の固体半径＋プレイヤー体ぶんの余白を最低距離として確保する。
            agent.stoppingDistance = Mathf.Max(ResolveBodyContactStopFloor(), attackCommandChaseStoppingDistance);
            return;
        }

        if (_attackChaseAutoBrakingOverridden)
        {
            agent.autoBraking = true;
            _attackChaseAutoBrakingOverridden = false;
        }

        ApplyStoppingDistanceClampedByStrikeRange();
    }

    /// <summary>
    /// 攻撃追撃時に agent が停止すべき最小距離（プレイヤー中心まで）。プレイヤーの
    /// <see cref="EnemySolidBody"/> 反発（自身の固体半径ぶん押し戻される）に食い込まないよう、
    /// 自身の固体半径＋プレイヤー体半径ぶんの余白を確保する。
    /// </summary>
    float ResolveBodyContactStopFloor()
    {
        if (!_solidBodyResolved)
        {
            _solidBody = GetComponentInChildren<EnemySolidBody>(true);
            _solidBodyResolved = true;
        }

        float ownBodyRadius = _solidBody != null && _solidBody.BlockingEnabled
            ? _solidBody.BlockingRadius
            : 0.5f;

        // プレイヤー CharacterController 半径＋わずかな隙間ぶん。
        const float playerBodyMargin = 0.28f;
        return ownBodyRadius + playerBodyMargin;
    }

    float PlanarChaseDistanceToPlayer()
    {
        if (chaseTarget == null)
            return float.PositiveInfinity;
        Transform probe = ResolveStrikeProbeRoot();
        Vector3 to = chaseTarget.position - probe.position;
        to.y = 0f;
        return to.magnitude;
    }

    bool ShouldDeferNavChaseForOrbitStrafe(Transform player, float distXZ)
    {
        return ShouldUseOrbitStrafeThisFrame(player, distXZ, IsPlayerWithinStrictMeleeDispatchRange(player));
    }

    /// <summary>攻撃 Box（<see cref="EnemyCombatRangeTrigger"/>）内のみ。距離円フォールバックなし。</summary>
    public bool IsPlayerInsideCombatAttackBox()
    {
        if (combatRangeTrigger == null || !combatRangeTrigger.isActiveAndEnabled)
            return false;
        combatRangeTrigger.RefreshAttackZoneState();
        return combatRangeTrigger.PlayerInsideAttackZone;
    }

    bool IsPlayerInLooseMeleeZone(Transform target) => target != null && IsPlayerInsideCombatAttackBox();

    float ResolveMeleeCloseBandRadius()
    {
        float strike = ResolveStrikeRange();
        return strike > 0.01f ? strike + 0.35f : 0f;
    }

    void EnsureNavChasePerceptionComponents()
    {
        if (visionSensor == null)
        {
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>()
                ?? GetComponentInChildren<EnemyVisionSensor>(true)
                ?? GetComponentInParent<EnemyVisionSensor>();
        }

        if (requireEngagementBrainForNavChase)
        {
            if (engagementBrain == null)
                engagementBrain = gameObject.AddComponent<EnemyEngagementBrain>();
            if (visionSensor == null)
                visionSensor = gameObject.AddComponent<EnemyVisionSensor>();
        }

        if (engagementBrain != null && GetComponent<EnemyNavMeshFreeRoam>() == null)
            gameObject.AddComponent<EnemyNavMeshFreeRoam>();
    }

    bool IsNavChaseAllowedThisFrame(out bool stopAttackIntent)
    {
        stopAttackIntent = true;
        ResolveEngagementBrainReference();

        if (requireEngagementBrainForNavChase)
        {
            if (engagementBrain == null || !engagementBrain.IsEngagement)
                return false;
        }
        else if (engagementBrain != null && !engagementBrain.IsEngagement)
            return false;

        if (chaseTarget == null)
        {
            var go = GameObject.FindGameObjectWithTag(playerTag);
            if (go != null)
                chaseTarget = go.transform;
        }

        if (chaseTarget == null)
            return false;

        if (visionSensor == null)
        {
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>()
                ?? GetComponentInChildren<EnemyVisionSensor>(true)
                ?? GetComponentInParent<EnemyVisionSensor>();
        }

        float distToPlayer = PlanarChaseDistanceToPlayer();
        if (stopNavChaseWhenPlayerNotVisible && visionSensor != null && !visionSensor.PlayerVisibleNow
            && !_attackIntentActive)
        {
            stopAttackIntent = false;
            return false;
        }

        float maxDist = ResolveMaxNavChaseDistanceXZ();
        if (maxDist > 0.01f)
        {
            Vector3 d = chaseTarget.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > maxDist * maxDist)
                return false;
        }

        stopAttackIntent = false;
        return true;
    }

    float ResolveMaxNavChaseDistanceXZ()
    {
        if (maxNavChaseDistanceXZ > 0.01f)
            return maxNavChaseDistanceXZ;
        if (visionSensor != null)
            return visionSensor.ViewDistanceMeters + 0.75f;
        return 0f;
    }

    bool AgentNavUsable()
    {
        return agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh;
    }

    void TryWarpAgentOntoNavMesh()
    {
        if (agent == null || agent.isOnNavMesh)
            return;

        NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, 16f, 48f);
    }

    void SetAgentStoppedSafe(bool stopped)
    {
        if (!AgentNavUsable())
            return;
        agent.isStopped = stopped;
    }

    bool GetAgentStoppedSafe()
    {
        return AgentNavUsable() && agent.isStopped;
    }

    /// <summary>
    /// 攻撃命令／TryDispatch の距離ゲート。TwinTap では <see cref="EnemyController.attackRange"/> を優先。
    /// </summary>
    float ResolveStrikeRange()
    {
        if (enemyController != null)
            return Mathf.Max(0f, enemyController.attackRange);
        return Mathf.Max(0f, attackTriggerDistanceXZ);
    }

    public void ConfigureBowEngagement(float strikeRangeMeters, float navStopDistanceMeters)
    {
        requireStrictMeleeDispatchRange = false;
        attackTriggerDistanceXZ = Mathf.Max(0.5f, strikeRangeMeters);
        stoppingDistance = Mathf.Max(0.05f, navStopDistanceMeters);
        attackCommandChaseStoppingDistance = stoppingDistance;
        ApplyStoppingDistanceClampedByStrikeRange();
    }

    public void ConfigureMeleeEngagement(float strikeRangeMeters, float navStopDistanceMeters)
    {
        requireStrictMeleeDispatchRange = true;
        attackTriggerDistanceXZ = Mathf.Max(0.5f, strikeRangeMeters);
        stoppingDistance = Mathf.Max(0.05f, navStopDistanceMeters);
        attackCommandChaseStoppingDistance = 0f;
        ApplyStoppingDistanceClampedByStrikeRange();
    }

    /// <summary>
    /// stoppingDistance が strike より大きいと、NavMesh が到着扱いして減速・停止する位置が攻撃射程より外側になる。
    /// </summary>
    void ApplyStoppingDistanceClampedByStrikeRange()
    {
        if (agent == null)
            return;
        float strike = ResolveStrikeRange();
        if (strike <= 0.01f)
        {
            agent.stoppingDistance = stoppingDistance;
            return;
        }

        float cap = Mathf.Max(0.05f, strike * 0.92f);
        if (requireStrictMeleeDispatchRange && enemyController != null)
        {
            float dispatchReach = Mathf.Max(
                0.35f,
                strike - Mathf.Max(0f, strikeDispatchReachInsetMeters));
            cap = Mathf.Min(cap, dispatchReach * 0.88f);
        }

        agent.stoppingDistance = Mathf.Min(stoppingDistance, cap);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (vigilAlertZoneCollider == null && vigilExitDistanceXZ < vigilEnterDistanceXZ)
            vigilExitDistanceXZ = vigilEnterDistanceXZ;
        if (attackCommandRandomIssueMaxDelay < attackCommandRandomIssueMinDelay)
            attackCommandRandomIssueMaxDelay = attackCommandRandomIssueMinDelay;
        if (runExitHysteresisMeters >= runEnterDistanceXZ)
            runExitHysteresisMeters = Mathf.Max(0.15f, runEnterDistanceXZ * 0.2f);
        if (attackCommandTuning != null)
            attackCommandTuning.ApplyTo(this);
        SanitizeEditorSerializeRefs();
    }
#endif

    void SanitizeEditorSerializeRefs()
    {
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref chaseTarget);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref agent);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref enemyController);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref engagementBrain);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref combatRangeTrigger);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref alertOrbitMovement);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref health);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref vigilAlertZoneCollider);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref visionSensor);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref locomotionAnimator);
    }

    void OnEnable()
    {
        SanitizeEditorSerializeRefs();
        if (agent == null)
            return;
        agent.speed = agentSpeed;
        ApplyStoppingDistanceClampedByStrikeRange();
        agent.autoBraking = true;
        if (facePlayerDuringEngagement)
            agent.updateRotation = false;
        TryWarpAgentOntoNavMesh();
        SetAgentStoppedSafe(false);
    }

    void OnDisable()
    {
        SanitizeEditorSerializeRefs();
        SetAnimatorVigil(false);
        _attackIntentActive = false;
        _attackCommandZoneActive = false;
        _nextAttackCommandRandomRollTime = float.NaN;
        ApplyAttackCommandChaseAgentSettings(false);

        if (locomotionAnimator != null
            && locomotionAnimator.enabled
            && locomotionAnimator.runtimeAnimatorController != null)
        {
            if (_moveHash != 0)
                locomotionAnimator.SetBool(_moveHash, false);
            if (_speedHash != 0)
                locomotionAnimator.SetFloat(_speedHash, 0f);
            if (_runBoolHash != 0)
                locomotionAnimator.SetBool(_runBoolHash, false);
        }
        _runLocomotionLatch = false;
    }

    void Update()
    {
        if (agent == null || !agent.isActiveAndEnabled)
            return;

        if (!EnemyChasePolicy.AllowAgainstPlayer)
        {
            _runLocomotionLatch = false;
            SetAgentStoppedSafe(true);
            if (AgentNavUsable())
                agent.ResetPath();
            return;
        }

        ResolveEngagementBrainReference();
        if (!_magicGuardResolved)
        {
            _locomotionOwners = GetComponents<IEnemyLocomotionOwner>();
            _magicGuardResolved = true;
        }
        if (chaseTarget == null)
        {
            var go = GameObject.FindGameObjectWithTag(playerTag);
            if (go != null)
                chaseTarget = go.transform;
        }

        if (health != null && health.IsDead)
        {
            _runLocomotionLatch = false;
            SetAgentStoppedSafe(true);
            if (AgentNavUsable())
                agent.ResetPath();
            return;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            _runLocomotionLatch = false;
            SetAgentStoppedSafe(true);
            return;
        }

        if (!AgentNavUsable())
        {
            TryWarpAgentOntoNavMesh();
            if (!AgentNavUsable())
            {
                _runLocomotionLatch = false;
                if (Time.frameCount % 120 == 0)
                    Debug.LogWarning(
                        $"[EnemyNavMeshSimpleTwinDriver] {name}: NavMesh 上にいません。シーンに NavMesh を焼くか、敵を NavMesh 上へ配置してください。",
                        this);
                return;
            }

            SetAgentStoppedSafe(false);
        }

        if (chaseTarget == null)
        {
            _runLocomotionLatch = false;
            return;
        }

        if (engagementBrain == null || !engagementBrain.IsAlert)
            _hasBrainAlertRepathPlayerPos = false;

        if (TryUpdateFreeRoamLocomotionOnly())
            return;

        // 移動を握る部品（構えモード・剣士の足さばきなど）がいる間は、あちらがエージェントを動かす。突進・攻撃命令も出さない。
        if (AnyExternalLocomotionOwner())
        {
            _locomotionKind = TwinEngagementLocomotionKind.None;
            _runLocomotionLatch = false;
            return;
        }

        if (IsSpinChargeOwningLocomotion)
        {
            // 突進コルーチンが NavMeshAgent.Move を使うので isStopped にしない
            _locomotionKind = TwinEngagementLocomotionKind.None;
            _runLocomotionLatch = false;
            return;
        }

        if (IsEnemyAttackLocomotionFrozenThisFrame())
        {
            FreezeLocomotionForEnemyAttackAnim();
            return;
        }

        if (engagementBrain != null && engagementBrain.IsAlert)
        {
            _locomotionKind = TwinEngagementLocomotionKind.None;
            TickBrainAlertPhaseStandoff();
            return;
        }

        float distXZ = PlanarChaseDistanceToPlayer();
        bool navAllowed = IsNavChaseAllowedThisFrame(out bool stopAttackIntent);
        if (!navAllowed)
        {
            _locomotionKind = TwinEngagementLocomotionKind.None;
            _runLocomotionLatch = false;
            if (stopAttackIntent)
            {
                _attackIntentActive = false;
                _attackCommandZoneActive = false;
            }
            SetAgentStoppedSafe(true);
            if (AgentNavUsable())
                agent.ResetPath();
            TryEngagementAttackDispatch();
            return;
        }
        UpdateRunLocomotionLatch(distXZ);

        UpdateVigilState(chaseTarget, distXZ);

        ApplyExclusiveEngagementLocomotion(distXZ);
    }

    void ApplyExclusiveEngagementLocomotion(float distXZ)
    {
        bool inStrictDispatch = IsPlayerWithinStrictMeleeDispatchRange(chaseTarget);
        bool spinChargeIntent = UsesSpinChargeAttack && _attackIntentActive;
        bool attackCommandChase = requireAttackCommandToDispatch
            && _attackIntentActive
            && attackCommandChasePlayerDirectly
            && !spinChargeIntent;

        bool inAlertZone = IsPlayerInAlertZone(chaseTarget, distXZ);
        bool wantOrbit = !attackCommandChase
            && (spinChargeIntent
                ? preferOrbitApproachWhileSpinChargeIntent
                : ShouldUseOrbitStrafeThisFrame(chaseTarget, distXZ, inStrictDispatch));
        if (spinChargeIntent && preferOrbitApproachWhileSpinChargeIntent)
            wantOrbit = true;
        bool wantNavApproach = !attackCommandChase
            && !wantOrbit
            && inAlertZone;

        if (attackCommandChase)
            _locomotionKind = TwinEngagementLocomotionKind.AttackCommandChase;
        else if (wantOrbit)
            _locomotionKind = TwinEngagementLocomotionKind.OrbitStrafe;
        else if (wantNavApproach)
            _locomotionKind = TwinEngagementLocomotionKind.NavApproach;
        else
            _locomotionKind = TwinEngagementLocomotionKind.None;

        if (_locomotionKind == TwinEngagementLocomotionKind.None
            && engagementBrain != null
            && engagementBrain.IsEngagement
            && distXZ <= ResolveMaxNavChaseDistanceXZ()
            && alertOrbitMovement != null
            && alertOrbitMovement.isActiveAndEnabled)
        {
            _locomotionKind = TwinEngagementLocomotionKind.OrbitStrafe;
        }

        bool navPathActive = _locomotionKind == TwinEngagementLocomotionKind.AttackCommandChase
            || _locomotionKind == TwinEngagementLocomotionKind.NavApproach;
        if (attackCommandChase)
            _runLocomotionLatch = true;
        else if (navPathActive && distXZ >= runEnterDistanceXZ)
            _runLocomotionLatch = true;

        float orbitCap = ResolveOrbitStrafeCapAgentSpeed();
        switch (_locomotionKind)
        {
            case TwinEngagementLocomotionKind.AttackCommandChase:
                agent.speed = Mathf.Max(runAgentSpeed * 0.92f, agentSpeed * 1.15f);
                break;
            case TwinEngagementLocomotionKind.OrbitStrafe:
                agent.speed = Mathf.Min(agentSpeed, orbitCap);
                break;
            case TwinEngagementLocomotionKind.NavApproach:
                agent.speed = Mathf.Max(0.1f, brainAlertApproachSpeed);
                break;
            default:
                agent.speed = ResolveChaseAgentSpeed();
                break;
        }

        ApplyAttackCommandChaseAgentSettings(_locomotionKind == TwinEngagementLocomotionKind.AttackCommandChase);
        if (_locomotionKind == TwinEngagementLocomotionKind.NavApproach)
            agent.stoppingDistance = 0f;
        else if (_locomotionKind != TwinEngagementLocomotionKind.AttackCommandChase)
            ApplyStoppingDistanceClampedByStrikeRange();

        TryEngagementAttackDispatch();

        bool attackIntentOverridesVigil = attackCommandChase;
        bool vigilFreezesNav = enableVigilHold && vigilStopsNavAdvance && _vigilActive && !attackIntentOverridesVigil
            && inAlertZone && !inStrictDispatch && _locomotionKind == TwinEngagementLocomotionKind.None;

        if (vigilFreezesNav)
            SetAgentStoppedSafe(true);
        else if (_locomotionKind == TwinEngagementLocomotionKind.OrbitStrafe)
        {
            SetAgentStoppedSafe(true);
            if (AgentNavUsable())
                agent.ResetPath();
        }
        else if (_locomotionKind == TwinEngagementLocomotionKind.AttackCommandChase
                 || _locomotionKind == TwinEngagementLocomotionKind.NavApproach)
        {
            SetAgentStoppedSafe(false);
            float nowU = Time.unscaledTime;
            float repathInterval = _locomotionKind == TwinEngagementLocomotionKind.AttackCommandChase
                ? Mathf.Min(repathIntervalSeconds, 0.12f)
                : Mathf.Min(repathIntervalSeconds, 0.18f);
            _nextRepathUnscaled = Mathf.Min(_nextRepathUnscaled, nowU);
            if (nowU >= _nextRepathUnscaled)
            {
                _nextRepathUnscaled = nowU + repathInterval;
                TrySetNavDestinationToPlayer(chaseTarget);
            }
        }
        else if (!inAlertZone
                 && NavMesh.SamplePosition(chaseTarget.position, out NavMeshHit farHit, 6f, NavMesh.AllAreas))
        {
            SetAgentStoppedSafe(false);
            agent.SetDestination(farHit.position);
        }
        else
            SetAgentStoppedSafe(_locomotionKind == TwinEngagementLocomotionKind.None);
    }

    void TickBrainAlertPhaseStandoff()
    {
        if (!approachDuringBrainAlert || chaseTarget == null)
            return;
        if (!AgentNavUsable())
            return;
        Transform probeRoot = ResolveStrikeProbeRoot();
        Vector3 toPlayer = chaseTarget.position - probeRoot.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;
        if (visionSensor != null && !visionSensor.PlayerVisibleNow)
        {
            SetAgentStoppedSafe(true);
            _hasBrainAlertRepathPlayerPos = false;
            return;
        }
        float target = Mathf.Max(1f, brainAlertStandoffDistanceMeters);
        float tol = Mathf.Max(0.1f, brainAlertStandoffToleranceMeters);

        _runLocomotionLatch = false;
        agent.speed = Mathf.Max(0.1f, brainAlertApproachSpeed);
        agent.stoppingDistance = Mathf.Min(stoppingDistance, tol * 0.85f);

        if (dist >= target - tol && dist <= target + tol)
        {
            SetAgentStoppedSafe(true);
            if (AgentNavUsable())
                agent.ResetPath();
            return;
        }

        SetAgentStoppedSafe(false);

        float nowU = Time.unscaledTime;
        if (nowU < _nextRepathUnscaled)
            return;

        if (brainAlertMinPlayerMoveBeforeRepath > 0.01f && _hasBrainAlertRepathPlayerPos)
        {
            Vector3 playerDelta = chaseTarget.position - _lastBrainAlertRepathPlayerPos;
            playerDelta.y = 0f;
            if (playerDelta.sqrMagnitude < brainAlertMinPlayerMoveBeforeRepath * brainAlertMinPlayerMoveBeforeRepath)
                return;
        }

        float interval = Mathf.Max(0.05f, brainAlertRepathIntervalSeconds);
        _nextRepathUnscaled = nowU + interval;
        _lastBrainAlertRepathPlayerPos = chaseTarget.position;
        _hasBrainAlertRepathPlayerPos = true;

        Vector3 flatDir = dist > 1e-4f ? toPlayer / dist : probeRoot.forward;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 1e-6f)
            flatDir = Vector3.forward;
        flatDir.Normalize();

        Vector3 ringPoint = dist > target + tol
            ? chaseTarget.position - flatDir * target
            : chaseTarget.position + flatDir * target;

        if (TrySampleNavDestinationNear(ringPoint, 3.5f, out NavMeshHit hit))
            agent.SetDestination(hit.position);
    }

    bool TrySampleNavDestinationNear(Vector3 world, float sampleRadius, out NavMeshHit hit)
    {
        if (NavMesh.SamplePosition(world, out hit, sampleRadius, NavMesh.AllAreas))
            return true;
        return NavMesh.SamplePosition(world, out hit, sampleRadius + 4f, NavMesh.AllAreas);
    }

    void TryEngagementAttackDispatch()
    {
        if (chaseTarget == null || enemyController == null)
            return;
        ResolveEngagementBrainReference();
        if (engagementBrain != null && !engagementBrain.IsEngagement)
            return;

        if (requireAttackCommandToDispatch)
        {
            UpdateAttackDispatchWithCommandFlow(chaseTarget);
            return;
        }

        Vector3 toPlayer = chaseTarget.position - transform.position;
        toPlayer.y = 0f;
        float distXZ = toPlayer.magnitude;
        bool inStrict = IsPlayerWithinStrictMeleeDispatchRange(chaseTarget);
        if (ShouldUseOrbitStrafeThisFrame(chaseTarget, distXZ, inStrict))
            return;

        TryAttackLegacyDistanceOnly(chaseTarget);
    }

    bool TryUpdateFreeRoamLocomotionOnly()
    {
        if (freeRoam == null)
            freeRoam = GetComponent<EnemyNavMeshFreeRoam>();
        if (freeRoam == null || !freeRoam.IsDrivingAgent)
            return false;

        _locomotionKind = TwinEngagementLocomotionKind.None;
        _runLocomotionLatch = false;
        _vigilActive = false;
        if (AgentNavUsable() && GetAgentStoppedSafe())
            SetAgentStoppedSafe(false);
        return true;
    }

    void LateUpdate()
    {
        if (chaseTarget == null)
            return;
        if (agent == null || !agent.isActiveAndEnabled)
            return;
        if (health != null && health.IsDead)
            return;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        if (freeRoam != null && freeRoam.IsDrivingAgent)
        {
            if (locomotionAnimator != null
                && locomotionAnimator.isActiveAndEnabled
                && locomotionAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            {
                locomotionAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            DriveAnimator();
            return;
        }

        float distXZ = PlanarChaseDistanceToPlayer();
        bool inStrictDispatch = IsPlayerWithinStrictMeleeDispatchRange(chaseTarget);
        _orbitStrafeAnimActive = false;
        _orbitStrafeAnimLocal = Vector2.zero;
        _orbitStrafeAnimSpeed = 0f;

        if (IsEnemyAttackLocomotionFrozenThisFrame())
        {
            FreezeLocomotionForEnemyAttackAnim();
            ApplyEngagementFacing(Time.deltaTime);
            if (enemyController != null)
                enemyController.SyncAnimatorVisualLocalRotationIdentity();
            DriveAnimator();
            return;
        }

        bool applyOrbitStep = _locomotionKind == TwinEngagementLocomotionKind.OrbitStrafe
            && alertOrbitMovement != null
            && chaseTarget != null
            && (ShouldUseOrbitStrafeThisFrame(chaseTarget, distXZ, inStrictDispatch)
                || (engagementBrain != null && engagementBrain.IsEngagement && distXZ <= ResolveMaxNavChaseDistanceXZ()));
        if (applyOrbitStep)
        {
            alertOrbitMovement.ApplyOrbitChaseStep(
                Time.deltaTime,
                chaseTarget,
                agent != null ? agent.transform : transform,
                null,
                AgentNavUsable() ? agent : null);
            _orbitStrafeAnimActive = true;
            float orbitSpeed = alertOrbitMovement != null
                ? alertOrbitMovement.OrbitStrafeSpeedMetersPerSecond
                : agentSpeed;
            float sign = alertOrbitMovement != null ? alertOrbitMovement.StrafeSign : 1f;
            float mag01 = Mathf.Clamp01(orbitSpeed / Mathf.Max(0.01f, agentSpeed));
            _orbitStrafeAnimLocal = new Vector2(sign * mag01, 0f);
            _orbitStrafeAnimSpeed = orbitSpeed;
        }

        ApplyEngagementFacing(Time.deltaTime);
        if (enemyController != null)
            enemyController.SyncAnimatorVisualLocalRotationIdentity();
        DriveAnimator();
    }

    void TryAttackLegacyDistanceOnly(Transform target)
    {
        if (enemyController.IsAttackOnCooldown)
            return;
        if (!IsPlayerWithinStrikeRange(target))
            return;

        bool visible = visionSensor == null || visionSensor.PlayerVisibleNow;
        if (!visible)
            return;

        if (enemyController.IsNonParryAttackRecoveryHoldActive())
            return;

        // クールダウン管理は EnemyController の単一ゲートに一元化。
        if (enemyController.RequestAnimatorAttack())
        {
            NotifyAttackDispatchedForFacing();
            if (debugLogAttackDispatchFailures)
                Debug.Log($"[EnemyNavMeshSimpleTwinDriver] {name} ATTACK dispatched (legacy)", this);
        }
    }

    public Transform ResolveStrikeProbeRoot()
    {
        if (AgentNavUsable() && agent != null)
            return agent.transform;
        if (enemyController != null && enemyController.StableChaseDistanceRoot != null)
            return enemyController.StableChaseDistanceRoot;
        return transform;
    }

    bool IsPlayerWithinStrictMeleeDispatchRange(Transform target)
    {
        if (target == null)
            return false;

        Transform probeRoot = ResolveStrikeProbeRoot();

        if (requireStrictMeleeDispatchRange && enemyController != null)
        {
            return enemyController.IsPlayerWithinMeleeDispatchRange(
                target,
                probeRoot,
                strikeDispatchReachInsetMeters,
                strikeDispatchMaxAngleDegrees,
                strikeDispatchMaxLateralOffsetMeters);
        }

        return IsPlayerWithinStrikeRange(target);
    }

    bool IsPlayerWithinStrikeRange(Transform target) =>
        target != null && IsPlayerInsideCombatAttackBox();

    float PlanarDistanceToTarget(Transform target)
    {
        if (target == null)
            return float.PositiveInfinity;
        Transform probeRoot = agent != null ? agent.transform : transform;
        Vector3 to = target.position - probeRoot.position;
        to.y = 0f;
        return to.magnitude;
    }

    void UpdateAttackIntentUnlatchFromVision()
    {
        if (!_attackIntentActive)
        {
            _unseenForAttackIntentSinceUnscaled = float.NaN;
            return;
        }

        if (visionSensor == null || unlatchAttackCommandAfterUnseenSeconds <= 0f)
        {
            _unseenForAttackIntentSinceUnscaled = float.NaN;
            return;
        }

        if (visionSensor.PlayerVisibleNow)
        {
            _unseenForAttackIntentSinceUnscaled = float.NaN;
            return;
        }

        float now = Time.unscaledTime;
        if (float.IsNaN(_unseenForAttackIntentSinceUnscaled))
            _unseenForAttackIntentSinceUnscaled = now;
        else if (now - _unseenForAttackIntentSinceUnscaled >= unlatchAttackCommandAfterUnseenSeconds)
        {
            _attackIntentActive = false;
            _unseenForAttackIntentSinceUnscaled = float.NaN;
            _nextAttackCommandRandomRollTime = float.NaN;
            ApplyAttackCommandChaseAgentSettings(false);
        }
    }

    void UpdateAttackDispatchWithCommandFlow(Transform target)
    {
        UpdateAttackIntentUnlatchFromVision();

        Transform origin = ResolveAttackCommandOrigin();
        Vector3 toCmd = target.position - origin.position;
        toCmd.y = 0f;
        float distCmd = toCmd.magnitude;

        float issueMax = ResolveAttackCommandIssueMaxDistance();

        bool inAttackBox = IsPlayerInsideCombatAttackBox();
        _attackCommandZoneActive = inAttackBox;

        bool visible = visionSensor == null || visionSensor.PlayerVisibleNow;
        bool cooldownOk = !enemyController.IsAttackOnCooldown;

        if (!_attackIntentActive)
        {
            bool inIssueRing = distCmd <= issueMax;
            bool engageOk = attackEngageMaxDistance <= 0.01f || distCmd <= attackEngageMaxDistance;
            bool closeCombat = distCmd <= ResolveStrikeRange() + 1.25f;
            bool canRoll = inIssueRing && engageOk && (visible || closeCombat);

            if (!canRoll)
                _nextAttackCommandRandomRollTime = float.NaN;
            else
            {
                float lo = Mathf.Min(attackCommandRandomIssueMinDelay, attackCommandRandomIssueMaxDelay);
                float hi = Mathf.Max(attackCommandRandomIssueMinDelay, attackCommandRandomIssueMaxDelay);

                float nowIssue = Time.unscaledTime;
                if (float.IsNaN(_nextAttackCommandRandomRollTime))
                    _nextAttackCommandRandomRollTime = nowIssue + UnityEngine.Random.Range(lo, hi);

                if (nowIssue >= _nextAttackCommandRandomRollTime)
                {
                    if (UnityEngine.Random.value <= Mathf.Clamp01(attackCommandRandomIssueProbability))
                    {
                        _attackIntentActive = true;
                        _nextAttackCommandRandomRollTime = float.NaN;
                        _nextRepathUnscaled = 0f;
                        ApplyAttackCommandChaseAgentSettings(true);
                        SetAgentStoppedSafe(false);
                        if (debugLogAttackDispatchFailures)
                            Debug.Log($"[EnemyNavMeshSimpleTwinDriver] {name} attack command issued → run approach", this);
                    }
                    else
                        _nextAttackCommandRandomRollTime = nowIssue + UnityEngine.Random.Range(lo, hi);
                }
            }
        }

        // 攻撃命令中は視界判定をスキップ（近接で視野角外になっても攻撃を継続）
        if (!_attackIntentActive || !cooldownOk)
            return;

        if (UsesSpinChargeAttack)
        {
            if (spinCharge.IsBusy)
                return;

            float distForCharge = PlanarDistanceToTarget(target);
            bool inChargeBand = distForCharge <= spinCharge.CommitMaxDistance;

            if (inChargeBand && spinCharge.TryBeginCharge(target))
            {
                _attackIntentActive = false;
                NotifyAttackDispatchedForFacing();
                float lo = Mathf.Min(attackCommandReRollAfterStrikeMinSeconds, attackCommandReRollAfterStrikeMaxSeconds);
                float hi = Mathf.Max(attackCommandReRollAfterStrikeMinSeconds, attackCommandReRollAfterStrikeMaxSeconds);
                _nextAttackCommandRandomRollTime = Time.unscaledTime + UnityEngine.Random.Range(lo, hi);
                return;
            }

            // 突進を断られた。ここで打ち切ると、懐に入られた敵が<b>何もできない置物</b>になる。
            //
            // 突進には最短距離（CommitMinDistance）がある ―― 助走が要るので、
            // 密着した相手には撃てない。そこがちょうどプレイヤーが詰めたい距離なので、
            // 「近づけば安全」という抜け道をここで塞いでおかないと、
            // 予兆を見て前に踏み込むだけで攻撃が全部消える。
            //
            // 突進が撃てない距離では通常の近接振りに落とす。
            // 結果として「離れていれば突進、密着すれば斬り」と距離で手が分かれる。
            if (!allowMeleeFallbackWhenSpinChargeRefused)
                return;
        }

        if (!IsPlayerWithinStrictMeleeDispatchRange(target))
            return;

        // クールダウン管理は EnemyController の単一ゲートに一元化。
        if (enemyController.RequestAnimatorAttack(skipRangeCheck: true))
        {
            _attackIntentActive = false;
            NotifyAttackDispatchedForFacing();
            float lo = Mathf.Min(attackCommandReRollAfterStrikeMinSeconds, attackCommandReRollAfterStrikeMaxSeconds);
            float hi = Mathf.Max(attackCommandReRollAfterStrikeMinSeconds, attackCommandReRollAfterStrikeMaxSeconds);
            _nextAttackCommandRandomRollTime = Time.unscaledTime + UnityEngine.Random.Range(lo, hi);
        }
    }

    void LogAttackDispatchFailure(string reason, float distCmd)
    {
        if (!debugLogAttackDispatchFailures || enemyController == null)
            return;
        if (ShouldSuppressAttackDispatchFailureLog(reason, distCmd))
            return;
        float now = Time.unscaledTime;
        if (now < _nextAttackDispatchFailLogTime)
            return;
        _nextAttackDispatchFailLogTime = now + Mathf.Max(0.1f, debugAttackDispatchLogIntervalSeconds);
        Debug.LogWarning(
            $"[EnemyNavMeshSimpleTwinDriver] {name} TryDispatchAnimatorAttack blocked reason={reason ?? "?"} distXZ={distCmd:F2} strike={ResolveStrikeRange():F2} vigil={_vigilActive} intent={_attackIntentActive}",
            this);
    }

    bool ShouldSuppressAttackDispatchFailureLog(string reason, float distCmd)
    {
        if (reason != "player_outside_melee_hitbox")
            return false;

        float strike = ResolveStrikeRange();
        if (distCmd <= strike + 0.2f)
            return true;

        return _vigilActive && distCmd <= strike + 0.45f;
    }

    void NotifyAttackDispatchedForFacing()
    {
        _attackFacingBoostUntilUnscaled = Time.unscaledTime + Mathf.Max(0.05f, facingBoostSecondsAfterAttackDispatch);
    }

    void ApplyEngagementFacing(float dt)
    {
        if (!facePlayerDuringEngagement || chaseTarget == null || dt <= 1e-6f)
            return;

        if (!CanFaceChaseTargetThisFrame())
            return;

        ResolveEngagementBrainReference();
        float faceDist = PlanarChaseDistanceToPlayer();
        bool closeEnoughToFace = faceDist <= Mathf.Max(vigilExitDistanceXZ, 8f);
        if (engagementBrain != null && !engagementBrain.IsEngagement && !engagementBrain.IsAlert)
        {
            if (!closeEnoughToFace)
            {
                if (AgentNavUsable())
                    agent.updateRotation = true;
                return;
            }
        }

        if (engagementBrain == null && enemyController != null && !enemyController.chasePlayer)
        {
            if (AgentNavUsable())
                agent.updateRotation = true;
            return;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        if (!AgentNavUsable())
            return;

        if (enemyController != null
            && enemyController.IsEnemyAttackLikeBlockingEngagementFacing()
            && !enemyController.IsAttackRecoveryFollowWindowForChaseFacing())
            return;

        agent.updateRotation = false;

        Transform locomotionRoot = ResolveEngagementLocomotionRoot();
        if (locomotionRoot == null)
            return;

        Vector3 toFlat = chaseTarget.position - locomotionRoot.position;
        toFlat.y = 0f;
        if (toFlat.sqrMagnitude < 1e-8f)
            return;

        Quaternion targetRot = Quaternion.LookRotation(toFlat.normalized, Vector3.up);
        float turn = ResolveEngagementYawTurnSpeedDegrees();
        if (Time.unscaledTime < _attackFacingBoostUntilUnscaled)
            turn = Mathf.Min(turn * 1.35f, ResolveMaxEngagementYawTurnSpeedDegrees());

        Quaternion next = Quaternion.RotateTowards(locomotionRoot.rotation, targetRot, Mathf.Max(0f, turn) * dt);
        locomotionRoot.rotation = next;
        SyncMotionRootParentToLocomotionRoot(locomotionRoot);
        Physics.SyncTransforms();
    }

    bool CanFaceChaseTargetThisFrame()
    {
        if (chaseTarget == null)
            return false;

        if (visionSensor == null)
        {
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>()
                ?? GetComponentInChildren<EnemyVisionSensor>(true)
                ?? GetComponentInParent<EnemyVisionSensor>();
        }

        float planarDist = PlanarChaseDistanceToPlayer();
        if (stopNavChaseWhenPlayerNotVisible && visionSensor != null && !visionSensor.PlayerVisibleNow
            && planarDist > 3.5f)
            return false;

        float maxDist = ResolveMaxNavChaseDistanceXZ();
        if (maxDist > 0.01f)
        {
            Vector3 d = chaseTarget.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > maxDist * maxDist)
                return false;
        }

        return true;
    }

    /// <summary>Nav が動かす Transform（見た目の基準）。MotionRoot だけを回すとエージェントが離れたままになる。</summary>
    Transform ResolveEngagementLocomotionRoot()
    {
        if (AgentNavUsable() && agent != null)
            return agent.transform;
        if (enemyController != null && enemyController.SyncedChaseFacingTransform != null)
            return enemyController.SyncedChaseFacingTransform;
        return transform;
    }

    void SyncMotionRootParentToLocomotionRoot(Transform locomotionRoot)
    {
        if (locomotionRoot == null)
            return;

        Transform motionRoot = enemyController != null ? enemyController.SyncedChaseFacingTransform : null;
        if (motionRoot == null || motionRoot == locomotionRoot)
            return;
        if (!locomotionRoot.IsChildOf(motionRoot))
            return;
        if (!motionRoot.name.EndsWith(MotionRootNameSuffix, StringComparison.Ordinal))
            return;

        motionRoot.SetPositionAndRotation(locomotionRoot.position, locomotionRoot.rotation);
        locomotionRoot.localPosition = Vector3.zero;
        locomotionRoot.localRotation = Quaternion.identity;
    }

    bool IsAttackRecoveryFollowWindowActive() =>
        enemyController != null && enemyController.IsAttackRecoveryFollowWindowForChaseFacing();

    /// <summary>接敵中の Yaw 速度（度/秒）。決められた turnSpeed / facePlayerTurnSpeed を超えない。</summary>
    float ResolveEngagementYawTurnSpeedDegrees()
    {
        float maxTurn = ResolveMaxEngagementYawTurnSpeedDegrees();
        float turn = maxTurn;

        Vector3 vel = agent != null ? agent.velocity : Vector3.zero;
        vel.y = 0f;
        if (vel.sqrMagnitude > 0.25f)
            turn = Mathf.Min(maxTurn, turn * 1.15f);

        return Mathf.Clamp(turn, 0f, maxTurn);
    }

    float ResolveOrbitStrafeCapAgentSpeed()
    {
        if (orbitStrafeCapAgentSpeed > 0.01f)
            return orbitStrafeCapAgentSpeed;
        if (alertOrbitMovement != null)
            return Mathf.Max(0.5f, alertOrbitMovement.OrbitStrafeSpeedMetersPerSecond);
        return Mathf.Max(0.5f, agentSpeed * 0.45f);
    }

    float ResolveMaxEngagementYawTurnSpeedDegrees()
    {
        float designated = facePlayerTurnSpeed > 1f ? facePlayerTurnSpeed : 540f;
        if (enemyController != null)
            designated = Mathf.Min(designated, enemyController.ChaseTurnSpeedDegreesPerSecond);

        if (maxEngagementYawTurnSpeed > 1f)
            designated = Mathf.Min(designated, maxEngagementYawTurnSpeed);

        if (facingBoostTurnSpeed > 1f)
            designated = Mathf.Min(designated, facingBoostTurnSpeed);

        return Mathf.Max(0f, designated);
    }

    float ResolveAttackCommandIssueMaxDistance()
    {
        float r = ResolveStrikeRange();
        if (attackCommandIssueMaxDistance > 0.01f)
            return Mathf.Max(attackCommandIssueMaxDistance, r + 0.35f);
        if (attackEngageMaxDistance > 0.01f)
            return Mathf.Max(attackEngageMaxDistance, r + 0.35f);
        return Mathf.Max(12f, r * 4f);
    }

    Transform ResolveAttackCommandOrigin()
    {
        if (enemyController != null)
            return enemyController.StableChaseDistanceRoot;
        return transform;
    }

    void UpdateRunLocomotionLatch(float distXZ)
    {
        if (requireAttackCommandToDispatch
            && _attackIntentActive
            && attackCommandChasePlayerDirectly)
        {
            return;
        }

        if (!enableDistanceBasedRun || runEnterDistanceXZ <= 0.01f)
        {
            _runLocomotionLatch = false;
            return;
        }

        float exitBelow = Mathf.Max(0.1f, runEnterDistanceXZ - runExitHysteresisMeters);
        if (!_runLocomotionLatch && distXZ >= runEnterDistanceXZ)
            _runLocomotionLatch = true;
        else if (_runLocomotionLatch && distXZ <= exitBelow)
            _runLocomotionLatch = false;
    }

    float ResolveChaseAgentSpeed()
    {
        if (!enableDistanceBasedRun || !_runLocomotionLatch)
            return agentSpeed;
        float runS = runAgentSpeed > 0.02f ? runAgentSpeed : agentSpeed * 1.7f;
        return Mathf.Max(agentSpeed, runS);
    }

    void CacheStrafeAnimatorParameters()
    {
        _hasStrafeAnimatorParams = false;
        if (locomotionAnimator == null || _moveXHash == 0 || _moveZHash == 0)
            return;

        bool hasX = false;
        bool hasZ = false;
        foreach (AnimatorControllerParameter p in locomotionAnimator.parameters)
        {
            if (p.type != AnimatorControllerParameterType.Float)
                continue;
            if (p.nameHash == _moveXHash)
                hasX = true;
            if (p.nameHash == _moveZHash)
                hasZ = true;
        }

        _hasStrafeAnimatorParams = hasX && hasZ;
    }

    void DriveAnimator()
    {
        if (!driveLocomotionAnimator || !CanWriteLocomotionAnimatorParameters() || _speedHash == 0)
        {
            if (CanWriteLocomotionAnimatorParameters())
            {
                if (_moveHash != 0)
                    locomotionAnimator.SetBool(_moveHash, false);
                if (_runBoolHash != 0)
                    locomotionAnimator.SetBool(_runBoolHash, false);
                if (StrafeParamOk())
                    locomotionAnimator.SetBool(_isStrafingHash, false);
                PushStrafeAnimatorParameters(0f, 1f, shouldMove: false);
            }
            return;
        }

        if (!AgentNavUsable())
        {
            _animSpeedSmoothed = 0f;
            locomotionAnimator.SetFloat(_speedHash, 0f);
            if (_moveHash != 0)
                locomotionAnimator.SetBool(_moveHash, false);
            if (_runBoolHash != 0)
                locomotionAnimator.SetBool(_runBoolHash, false);
            if (StrafeParamOk())
                locomotionAnimator.SetBool(_isStrafingHash, false);
            PushStrafeAnimatorParameters(0f, 1f, shouldMove: false);
            return;
        }

        Vector3 v = agent.velocity;
        v.y = 0f;
        float mag = v.magnitude;
        if (agent.hasPath && !GetAgentStoppedSafe())
        {
            Vector3 d = agent.desiredVelocity;
            d.y = 0f;
            if (d.sqrMagnitude > mag * mag + 1e-8f)
                mag = d.magnitude;
        }

        float stopPad = Mathf.Max(agent.stoppingDistance, 0.08f) + 0.06f;
        bool pathIntent = GetAgentStoppedSafe() == false
            && (agent.pathPending || (agent.hasPath && agent.remainingDistance > stopPad));
        bool shouldMove = pathIntent || mag > 0.035f || _orbitStrafeAnimActive;

        float denom = Mathf.Max(0.01f, agent.speed);
        bool forceRunLocomotion = _locomotionKind == TwinEngagementLocomotionKind.AttackCommandChase
            || (enableDistanceBasedRun && _runLocomotionLatch);
        float animCap = forceRunLocomotion ? animatorRunSpeedScale : animatorSpeedScale;
        float planarForSpeed = _orbitStrafeAnimActive ? _orbitStrafeAnimSpeed : mag;
        float targetSpeed = ResolveTargetAnimatorSpeed(planarForSpeed, denom, animCap, shouldMove);
        float t = Mathf.Clamp01(Time.deltaTime * animatorMoveSpeedSmoothing);
        if (targetSpeed > _animSpeedSmoothed)
            t = Mathf.Clamp01(t * animatorSpeedRampUpMultiplier);
        _animSpeedSmoothed = Mathf.Lerp(_animSpeedSmoothed, targetSpeed, t);
        locomotionAnimator.SetFloat(_speedHash, _animSpeedSmoothed);
        if (_moveHash != 0)
            locomotionAnimator.SetBool(_moveHash, shouldMove);
        if (_runBoolHash != 0)
        {
            bool runPose = forceRunLocomotion && shouldMove && !_orbitStrafeAnimActive;
            locomotionAnimator.SetBool(_runBoolHash, runPose);
        }

        PushStrafeAnimatorParameters(planarForSpeed, denom, shouldMove);

        if (StrafeParamOk())
        {
            bool lateralDominant = shouldMove
                && Mathf.Abs(_smoothedAnimMoveX) > 0.14f
                && Mathf.Abs(_smoothedAnimMoveX) >= Mathf.Abs(_smoothedAnimMoveZ) * 0.55f;
            locomotionAnimator.SetBool(_isStrafingHash, _orbitStrafeAnimActive || lateralDominant);
        }
    }

    float ResolveTargetAnimatorSpeed(float planarSpeed, float agentSpeedDenom, float animCap, bool shouldMove)
    {
        if (_orbitStrafeAnimActive || TryPreviewLateralStrafeDominant(shouldMove, planarSpeed))
        {
            float boosted = orbitStrafeAnimatorSpeed > 0.01f
                ? orbitStrafeAnimatorSpeed
                : animCap * orbitStrafeAnimatorSpeedMultiplier;
            return Mathf.Clamp(boosted, animCap, animatorRunSpeedScale);
        }

        return Mathf.Clamp01(planarSpeed / Mathf.Max(0.01f, agentSpeedDenom)) * animCap;
    }

    bool TryPreviewLateralStrafeDominant(bool shouldMove, float planarSpeed)
    {
        if (_orbitStrafeAnimActive || !shouldMove || !_hasStrafeAnimatorParams || planarSpeed < 0.02f)
            return false;

        Vector3 vel = agent.velocity;
        vel.y = 0f;
        if (vel.sqrMagnitude < 1e-6f)
        {
            Vector3 desired = agent.desiredVelocity;
            desired.y = 0f;
            vel = desired;
        }

        if (vel.sqrMagnitude < 1e-6f)
            return false;

        Vector3 local = transform.InverseTransformDirection(vel.normalized);
        local.y = 0f;
        if (local.sqrMagnitude < 1e-6f)
            return false;

        return Mathf.Abs(local.x) > 0.14f && Mathf.Abs(local.x) >= Mathf.Abs(local.z) * 0.55f;
    }

    void PushStrafeAnimatorParameters(float planarSpeed, float agentSpeedDenom, bool shouldMove)
    {
        if (!_hasStrafeAnimatorParams)
            return;

        float t = 1f - Mathf.Exp(-Mathf.Max(0.01f, animatorStrafeDirectionSmoothing) * Time.deltaTime);
        Vector2 targetLocal = Vector2.zero;
        if (_orbitStrafeAnimActive)
            targetLocal = _orbitStrafeAnimLocal;
        else if (shouldMove && planarSpeed > 0.02f)
        {
            Vector3 vel = agent.velocity;
            vel.y = 0f;
            if (vel.sqrMagnitude < 1e-6f)
            {
                Vector3 desired = agent.desiredVelocity;
                desired.y = 0f;
                vel = desired;
            }

            if (vel.sqrMagnitude > 1e-6f)
            {
                Vector3 local = transform.InverseTransformDirection(vel.normalized);
                local.y = 0f;
                if (local.sqrMagnitude > 1e-6f)
                {
                    local.Normalize();
                    float mag01 = Mathf.Clamp01(planarSpeed / Mathf.Max(0.01f, agentSpeedDenom));
                    targetLocal = new Vector2(local.x * mag01, local.z * mag01);
                }
            }
        }

        _smoothedAnimMoveX = Mathf.Lerp(_smoothedAnimMoveX, targetLocal.x, t);
        _smoothedAnimMoveZ = Mathf.Lerp(_smoothedAnimMoveZ, targetLocal.y, t);
        if (_smoothedAnimMoveX * _smoothedAnimMoveX + _smoothedAnimMoveZ * _smoothedAnimMoveZ < 0.0001f)
        {
            _smoothedAnimMoveX = 0f;
            _smoothedAnimMoveZ = 0f;
        }

        locomotionAnimator.SetFloat(_moveXHash, _smoothedAnimMoveX);
        locomotionAnimator.SetFloat(_moveZHash, _smoothedAnimMoveZ);
    }

    void UpdateVigilState(Transform player, float distXZ)
    {
        if (!enableVigilHold)
        {
            if (_vigilActive)
                SetAnimatorVigil(false);
            _vigilActive = false;
            return;
        }

        float closeBand = ResolveMeleeCloseBandRadius();
        if (closeBand > 0.01f && distXZ <= closeBand)
        {
            if (_vigilActive)
                SetAnimatorVigil(false);
            _vigilActive = false;
            return;
        }

        bool prev = _vigilActive;
        bool inVigilZone = QueryPlayerInVigilZone(player, distXZ);

        if (_vigilActive)
        {
            if (!inVigilZone)
            {
                _vigilActive = false;
                _nextRepathUnscaled = 0f;
            }
        }
        else
        {
            if (inVigilZone)
            {
                _vigilActive = true;
                _nextRepathUnscaled = 0f;
            }
        }

        if (prev != _vigilActive)
        {
            SetAnimatorVigil(_vigilActive);
            if (_vigilActive && agent != null)
            {
                SetAgentStoppedSafe(true);
                if (AgentNavUsable())
                    agent.ResetPath();
            }
        }
    }

    bool QueryPlayerInVigilZone(Transform player, float distXZ)
    {
        if (VigilAlertColliderUsable())
        {
            if (player == null)
                return false;
            return IsProbeInsideCollider(vigilAlertZoneCollider, ResolvePlayerProbeWorld(player));
        }

        if (player == null)
            return false;
        if (_vigilActive)
            return distXZ <= vigilExitDistanceXZ;
        return distXZ <= vigilEnterDistanceXZ;
    }

    bool VigilAlertColliderUsable() =>
        vigilAlertZoneCollider != null
        && vigilAlertZoneCollider.enabled
        && vigilAlertZoneCollider.gameObject.activeInHierarchy;

    static Vector3 ResolvePlayerProbeWorld(Transform player)
    {
        Vector3 probe = player.position;
        CharacterController ccP = player.GetComponent<CharacterController>();
        if (ccP != null && ccP.enabled)
            probe = ccP.bounds.center;
        return probe;
    }

    bool IsProbeInsideCollider(Collider zone, Vector3 probeWorld)
    {
        float slack = Mathf.Max(1e-4f, vigilAlertZoneSlackMeters);
        Vector3 closest = zone.ClosestPoint(probeWorld);
        return (closest - probeWorld).sqrMagnitude <= slack * slack;
    }

    Collider FindVigilAlertColliderInHierarchy()
    {
        Collider[] cols = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            Collider c = cols[i];
            if (c == null || !c.isTrigger || !c.enabled)
                continue;
            string n = c.gameObject.name;
            if (n.IndexOf("alert", StringComparison.OrdinalIgnoreCase) >= 0)
                return c;
        }

        return null;
    }

    void SetAnimatorVigil(bool on)
    {
        if (_vigilBoolHash == 0 || !CanWriteLocomotionAnimatorParameters())
            return;
        locomotionAnimator.SetBool(_vigilBoolHash, on);
    }

    /// <summary>AnimatorController 未割り当てや無効時に SetFloat/SetBool するとエディタ／ランタイムで警告になるため。</summary>
    bool CanWriteLocomotionAnimatorParameters()
    {
        return locomotionAnimator != null
            && locomotionAnimator.enabled
            && locomotionAnimator.runtimeAnimatorController != null;
    }
}
