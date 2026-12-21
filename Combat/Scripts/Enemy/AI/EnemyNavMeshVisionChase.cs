using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

/// <summary>
/// 接敵（Engagement）時: 視界にプレイヤーが入ったら NavMesh で追跡。視界喪失後も一定秒はリパス継続。
/// フリーでは追跡しない。脳の Alert 中は <see cref="EnemyAlertOrbitMovement"/> の警戒コライダーが有効なときだけ、
/// 標的がコライダー内なら停止＋ロコモ Idle、外に出たら Run で追跡し、再入室で再び Idle。
/// 警戒外周からの追跡は <see cref="EnemyVisionSensor"/> が見えているときに限る。
/// 歩き／走り（接敵時）: 標的との XZ 距離のヒステリシス。攻撃命令でゾーン外のときは距離に関わらず走り、警戒周回中は歩き。
/// </summary>
/// <remarks>非推奨: <see cref="EnemyNavMeshSimpleTwinDriver"/> に統一。Boss 以外では使用しない。</remarks>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-40)]
[RequireComponent(typeof(NavMeshAgent))]
public partial class EnemyNavMeshVisionChase : MonoBehaviour
{
    [SerializeField] EnemyVisionSensor vision;
    [Tooltip("未設定なら EnemyController のプレイヤー参照、なければ Tag:Player。")]
    [SerializeField] Transform chaseTargetOverride;
    [Tooltip("視界喪失後もこの秒（Unscaled）まではプレイヤー位置へリパスし続ける。その後に追跡停止。")]
    [SerializeField, Min(0f)] float stopChaseAfterUnseenSeconds = 2f;
    [Tooltip("目的地更新の最小間隔（秒）。毎フレーム SetDestination しない。")]
    [SerializeField, Min(0.02f)] float repathIntervalSeconds = 0.25f;
    [FormerlySerializedAs("agentSpeed")]
    [SerializeField, Min(0.1f)] float walkAgentSpeed = 3.2f;
    [SerializeField, Min(0.1f)] float runAgentSpeed = 9.5f;
    [Header("歩き／走り（標的との距離）")]
    [Tooltip("標的までの XZ 距離がこの値以上なら「走り」へ切り替え（入り側閾値）。")]
    [SerializeField, Min(0f)] float runEnterDistanceXZ = 8f;
    [Tooltip("一度走りに入ったあと、距離がこの値以下まで近づくと「歩き」へ戻す（出側閾値）。runEnterDistanceXZ 以下にすることで境界付近の振動を抑える。")]
    [SerializeField, Min(0f)] float runExitDistanceXZ = 6f;
    [SerializeField, Min(0.1f)] float stoppingDistance = 0.6f;

    [Header("オプション参照（空なら自動）")]
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyNavMeshFreeRoam freeRoam;
    [SerializeField] EnemyNavMeshDash navDash;
    [SerializeField] EnemyAlertOrbitMovement alertOrbit;
    [Tooltip("空なら自動。NavMesh の並進許可を Animator／ダウンと揃える。")]
    [SerializeField] EnemyController enemyControllerForChaseGate;

    [Header("歩行アニメ（NavMesh 移動時）")]
    [Tooltip("EnemyController.chasePlayer=OFF のとき、Speed/Move 等をエージェント速度から更新する。")]
    [SerializeField] bool driveLocomotionAnimator = true;
    [Tooltip("未設定なら子の Animator を検索。")]
    [SerializeField] Animator locomotionAnimator;
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMotionSpeedParam = "MotionSpeed";
    [SerializeField] string animatorMoveParam = "Move";
    [Tooltip("存在すれば true=走り系ブレンドに使う。")]
    [SerializeField] string animatorRunParam = "IsRunning";
    [SerializeField, Min(0f)] float animatorSpeedScale = 2f;
    [SerializeField, Min(0f)] float animatorMoveSpeedSmoothing = 12f;
    [SerializeField, Min(0.01f)] float animatorMotionSpeedValue = 1f;
    [SerializeField, Min(0.5f)] float animatorWalkSpeedScaleMul = 1f;
    [Tooltip("走り時に Speed パラメータへ掛ける倍率（実移動よりブレンドを大きく見せる）。")]
    [SerializeField, Min(0.5f)] float animatorRunSpeedScaleMul = 2.05f;

    NavMeshAgent _agent;
    float _nextRepathUnscaled;
    float _lastSeenUnscaled = float.NegativeInfinity;
    bool _chasing;
    bool _runByTargetDistanceHysteresis;

    int _animIdSpeed;
    int _animIdMotionSpeed;
    int _animIdMove;
    int _animIdRun;
    bool _hasAnimSpeedParam;
    bool _hasAnimMotionSpeedParam;
    bool _hasAnimMoveParam;
    bool _hasAnimRunParam;
    float _animMoveSpeedSmoothed;
    bool _moveAnimHysteresisGate;

    public bool IsChasing => _chasing;

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        if (vision == null)
            vision = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        if (locomotionAnimator == null)
            locomotionAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInParent<EnemyEngagementBrain>();
        if (freeRoam == null)
            freeRoam = this.GetComponentOrNull<EnemyNavMeshFreeRoam>() ?? GetComponentInParent<EnemyNavMeshFreeRoam>();
        if (navDash == null)
            navDash = this.GetComponentOrNull<EnemyNavMeshDash>() ?? GetComponentInParent<EnemyNavMeshDash>();
        if (alertOrbit == null)
            alertOrbit = this.GetComponentOrNull<EnemyAlertOrbitMovement>()
                ?? GetComponentInChildren<EnemyAlertOrbitMovement>(true)
                ?? GetComponentInParent<EnemyAlertOrbitMovement>();
        if (enemyControllerForChaseGate == null)
            enemyControllerForChaseGate = this.GetComponentOrNull<EnemyController>() ?? GetComponentInParent<EnemyController>();
        ClampRunDistanceThresholds();
        CacheAnimatorParameterIds();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        ClampRunDistanceThresholds();
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInParent<EnemyEngagementBrain>();
        if (alertOrbit == null)
            alertOrbit = this.GetComponentOrNull<EnemyAlertOrbitMovement>()
                ?? GetComponentInChildren<EnemyAlertOrbitMovement>(true)
                ?? GetComponentInParent<EnemyAlertOrbitMovement>();
    }
#endif

    void ClampRunDistanceThresholds()
    {
        if (runExitDistanceXZ > runEnterDistanceXZ)
            runExitDistanceXZ = runEnterDistanceXZ;
    }

    void ResetRunDistanceHysteresis() => _runByTargetDistanceHysteresis = false;

    bool HasAlertZoneForVigilLogic() =>
        alertOrbit != null && alertOrbit.isActiveAndEnabled && alertOrbit.HasActiveAlertZoneCollider;

    /// <summary>脳の Alert かつ警戒コライダー内 → Nav 停止・ロコモは Idle（LateUpdate で Zero）。</summary>
    bool AlertRingIdleHoldActive() =>
        engagementBrain != null && engagementBrain.IsAlert && HasAlertZoneForVigilLogic() && alertOrbit.IsPlayerCurrentlyInAlertZone();

    /// <summary>脳の Alert かつ警戒コライダー外 → 周縁からの追跡（Run）。</summary>
    bool AlertPerimeterPursuitActive() =>
        engagementBrain != null && engagementBrain.IsAlert && HasAlertZoneForVigilLogic() && !alertOrbit.IsPlayerCurrentlyInAlertZone();

    void StopChaseAgent()
    {
        if (_chasing)
        {
            _chasing = false;
            ResetRunDistanceHysteresis();
        }

        if (_agent != null && _agent.isActiveAndEnabled)
        {
            _agent.isStopped = true;
            _agent.ResetPath();
        }
    }

    void OnEnable()
    {
        if (_agent != null)
        {
            _agent.speed = walkAgentSpeed;
            _agent.stoppingDistance = stoppingDistance;
            _agent.autoBraking = true;
        }
    }

    void Update()
    {
        if (_agent == null || !_agent.isActiveAndEnabled)
            return;

        if (navDash != null && navDash.IsDashing)
            return;

        if (!GameSettings.AllowEnemyChaseAgainstPlayer)
        {
            StopChaseAgent();
            return;
        }

        bool navMotionOk = enemyControllerForChaseGate == null || enemyControllerForChaseGate.IsNavMeshStylePathPursuitAllowed();
        if (!navMotionOk)
        {
            StopChaseAgent();
            return;
        }

        if (engagementBrain != null)
        {
            if (engagementBrain.IsFree)
            {
                StopChaseAgent();
                return;
            }

            if (engagementBrain.IsAlert)
            {
                if (!HasAlertZoneForVigilLogic())
                {
                    StopChaseAgent();
                    return;
                }

                if (alertOrbit.IsPlayerCurrentlyInAlertZone())
                {
                    StopChaseAgent();
                    return;
                }
            }
        }

        float now = Time.unscaledTime;
        bool visionSeen = vision != null && vision.PlayerVisibleNow;

        bool shouldDrivePath;
        if (engagementBrain != null && engagementBrain.IsAlert && HasAlertZoneForVigilLogic())
            shouldDrivePath = visionSeen;
        else
        {
            bool memoryChase = _chasing && !visionSeen && (now - _lastSeenUnscaled < stopChaseAfterUnseenSeconds);
            shouldDrivePath = visionSeen || memoryChase;
        }

        if (shouldDrivePath)
        {
            Transform dest = ResolveChaseDestinationTransform();
            _lastSeenUnscaled = now;
            if (!_chasing)
            {
                _chasing = true;
                _agent.isStopped = false;
                _agent.updateRotation = true;
            }

            bool wantRun = ComputeWantRun(dest);
            _agent.speed = wantRun ? runAgentSpeed : walkAgentSpeed;

            if (now >= _nextRepathUnscaled)
            {
                _nextRepathUnscaled = now + repathIntervalSeconds;
                if (dest != null && NavMesh.SamplePosition(dest.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    _agent.SetDestination(hit.position);
            }
        }
        else
            StopChaseAgent();
    }

    Transform ResolveChaseDestinationTransform()
    {
        Transform dest = chaseTargetOverride;
        if (dest == null && enemyControllerForChaseGate != null)
            dest = enemyControllerForChaseGate.ResolvedPlayerTarget;
        if (dest == null)
        {
            var go = GameObject.FindGameObjectWithTag("Player");
            if (go != null)
                dest = go.transform;
        }
        return dest;
    }

    /// <summary>
    /// アニメ用の平面速度。実 <see cref="NavMeshAgent.velocity"/> が低くても、経路ありなら <see cref="NavMeshAgent.desiredVelocity"/> を優先してチラつきを抑える。
    /// </summary>
    Vector3 PlanarVelocityOrDesiredForAnim()
    {
        Vector3 v = _agent.velocity;
        v.y = 0f;
        if (_agent.hasPath && !_agent.isStopped)
        {
            Vector3 desired = _agent.desiredVelocity;
            desired.y = 0f;
            if (desired.sqrMagnitude > v.sqrMagnitude + 1e-8f)
                v = desired;
        }
        return v;
    }

    bool ComputeWantRun(Transform dest)
    {
        if (AlertPerimeterPursuitActive())
            return true;

        if (alertOrbit != null && alertOrbit.ShouldTakeOverRadialChaseThisFrame())
            return false;

        if (dest == null || _agent == null)
            return _runByTargetDistanceHysteresis;

        Vector3 to = dest.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.1f)
        {
            ResetRunDistanceHysteresis();
            return false;
        }

        float enter = Mathf.Max(0f, runEnterDistanceXZ);
        float exit = Mathf.Max(0f, Mathf.Min(runExitDistanceXZ, enter));
        if (_runByTargetDistanceHysteresis)
        {
            if (dist <= exit)
                _runByTargetDistanceHysteresis = false;
        }
        else if (dist >= enter)
            _runByTargetDistanceHysteresis = true;

        return _runByTargetDistanceHysteresis;
    }

    void LateUpdate()
    {
        if (!driveLocomotionAnimator || locomotionAnimator == null || !locomotionAnimator.isActiveAndEnabled)
            return;
        if (locomotionAnimator.runtimeAnimatorController == null)
            return;

        if (navDash != null && navDash.IsDashing)
            return;

        if (AlertRingIdleHoldActive())
        {
            StopChaseAgent();
            ZeroLocomotionAnimatorParams();
            return;
        }

        bool freeRoamLoco = engagementBrain != null && engagementBrain.IsFree && freeRoam != null && freeRoam.isActiveAndEnabled;
        bool chaseLoco = _chasing;

        if (!freeRoamLoco && !chaseLoco)
        {
            ZeroLocomotionAnimatorParams();
            return;
        }

        if (_agent == null || !_agent.isActiveAndEnabled)
        {
            ZeroLocomotionAnimatorParams();
            return;
        }

        Vector3 v = PlanarVelocityOrDesiredForAnim();
        float speed = v.magnitude;
        float dt = Time.deltaTime;
        float smooth = Mathf.Max(0f, animatorMoveSpeedSmoothing);
        _animMoveSpeedSmoothed = Mathf.Lerp(_animMoveSpeedSmoothed, speed, smooth > 0f ? dt * smooth : 1f);

        if (locomotionAnimator.applyRootMotion)
            locomotionAnimator.applyRootMotion = false;
        if (locomotionAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            locomotionAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        bool wantRun = chaseLoco && !freeRoamLoco && ComputeWantRun(ResolveChaseDestinationTransform());
        float mul = freeRoamLoco ? animatorWalkSpeedScaleMul : (wantRun ? animatorRunSpeedScaleMul : animatorWalkSpeedScaleMul);
        ApplyAnimatorSpeedFromScalar(_animMoveSpeedSmoothed * mul, wantRun && !freeRoamLoco);
    }

    void ApplyAnimatorSpeedFromScalar(float smoothedSpeed, bool runFlag)
    {
        float v = smoothedSpeed * Mathf.Max(0f, animatorSpeedScale);
        if (runFlag && runAgentSpeed > 0.05f)
            v = Mathf.Max(v, runAgentSpeed * Mathf.Max(0f, animatorSpeedScale) * 0.38f);
        if (_hasAnimSpeedParam)
            locomotionAnimator.SetFloat(_animIdSpeed, v);

        const float moveOffBelow = 0.035f;
        const float moveOnAbove = 0.085f;
        if (_moveAnimHysteresisGate)
        {
            if (smoothedSpeed < moveOffBelow)
                _moveAnimHysteresisGate = false;
        }
        else if (smoothedSpeed > moveOnAbove)
            _moveAnimHysteresisGate = true;

        if (_hasAnimMotionSpeedParam)
            locomotionAnimator.SetFloat(_animIdMotionSpeed, _moveAnimHysteresisGate ? animatorMotionSpeedValue : 1f);
        if (_hasAnimMoveParam)
            locomotionAnimator.SetBool(_animIdMove, _moveAnimHysteresisGate);
        if (_hasAnimRunParam)
            locomotionAnimator.SetBool(_animIdRun, runFlag && _moveAnimHysteresisGate && smoothedSpeed > 0.08f);
    }

    void CacheAnimatorParameterIds()
    {
        if (locomotionAnimator == null)
            return;

        _animIdSpeed = Animator.StringToHash(animatorSpeedParam);
        _animIdMotionSpeed = Animator.StringToHash(animatorMotionSpeedParam);
        _animIdMove = Animator.StringToHash(animatorMoveParam);
        _animIdRun = Animator.StringToHash(animatorRunParam);
        _hasAnimSpeedParam = false;
        _hasAnimMotionSpeedParam = false;
        _hasAnimMoveParam = false;
        _hasAnimRunParam = false;
        var ps = locomotionAnimator.parameters;
        for (int i = 0; i < ps.Length; i++)
        {
            if (!_hasAnimSpeedParam && ps[i].type == AnimatorControllerParameterType.Float && ps[i].name == animatorSpeedParam)
                _hasAnimSpeedParam = true;
            if (!_hasAnimMotionSpeedParam && ps[i].type == AnimatorControllerParameterType.Float && ps[i].name == animatorMotionSpeedParam)
                _hasAnimMotionSpeedParam = true;
            if (!_hasAnimMoveParam && ps[i].type == AnimatorControllerParameterType.Bool && ps[i].name == animatorMoveParam)
                _hasAnimMoveParam = true;
            if (!_hasAnimRunParam && ps[i].type == AnimatorControllerParameterType.Bool && ps[i].name == animatorRunParam)
                _hasAnimRunParam = true;
        }
    }

    void ZeroLocomotionAnimatorParams()
    {
        _animMoveSpeedSmoothed = 0f;
        _moveAnimHysteresisGate = false;
        if (locomotionAnimator == null || !locomotionAnimator.isActiveAndEnabled)
            return;
        if (_hasAnimSpeedParam)
            locomotionAnimator.SetFloat(_animIdSpeed, 0f);
        if (_hasAnimMotionSpeedParam)
            locomotionAnimator.SetFloat(_animIdMotionSpeed, 1f);
        if (_hasAnimMoveParam)
            locomotionAnimator.SetBool(_animIdMove, false);
        if (_hasAnimRunParam)
            locomotionAnimator.SetBool(_animIdRun, false);
    }
}
