using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 接敵中にプレイヤー方向へ短距離ダッシュ（NavMeshAgent.Move）。
/// <see cref="NavMeshAgent.isStopped"/> が true だと Move がほぼ効かないため、ダッシュ中は isStopped=false。
/// Animator: IsDashing（Bool）・Dash（Trigger 任意）・Speed / Move / IsRunning は歩行と同名で指定可能。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-45)]
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyNavMeshDash : MonoBehaviour
{
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyNavMeshVisionChase visionChase;
    [SerializeField] Transform dashTargetOverride;
    [Tooltip("ON のときだけ NavMesh 追跡中にダッシュ。OFF なら接敵＋距離だけで発動。")]
    [SerializeField] bool requireNavMeshChasing;
    [SerializeField, Min(0.2f)] float minDistanceToTarget = 0.9f;
    [SerializeField, Min(0.5f)] float maxDistanceToTarget = 32f;
    [SerializeField, Min(0.08f)] float dashDurationSeconds = 0.28f;
    [SerializeField, Min(1f)] float dashMoveSpeed = 18f;
    [SerializeField, Min(0.35f)] float cooldownSeconds = 4.5f;
    [SerializeField, Min(0f)] float dashRotationSpeedDegrees = 720f;
    [SerializeField] string playerTag = "Player";

    [Header("Animator（未設定なら子の Animator）")]
    [SerializeField] Animator dashAnimator;
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMotionSpeedParam = "MotionSpeed";
    [SerializeField] string animatorMoveParam = "Move";
    [SerializeField] string animatorRunParam = "IsRunning";
    [Tooltip("ダッシュ中に立てる Bool。Animator に無ければ無視。")]
    [SerializeField] string animatorDashBoolParam = "IsDashing";
    [Tooltip("空でなければダッシュ開始時に一度だけ送る Trigger。")]
    [SerializeField] string animatorDashTriggerParam = "Dash";
    [SerializeField, Min(0f)] float dashAnimatorSpeedValue = 7.5f;
    [SerializeField, Min(0f)] float animatorSpeedScale = 2f;

    NavMeshAgent _agent;
    float _cooldownUntilUnscaled;
    bool _dashing;
    Coroutine _routine;
    ObstacleAvoidanceType _savedAvoidance;
    bool _savedAutoBraking;

    int _idSpeed;
    int _idMotion;
    int _idMove;
    int _idRun;
    int _idDashBool;
    int _idDashTrigger;
    bool _hasSpeed;
    bool _hasMotion;
    bool _hasMove;
    bool _hasRun;
    bool _hasDashBool;
    bool _hasDashTrigger;
    bool _cachedAnimParams;

    public bool IsDashing => _dashing;

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        if (engagementBrain == null)
            engagementBrain = GetComponent<EnemyEngagementBrain>();
        if (visionChase == null)
            visionChase = GetComponent<EnemyNavMeshVisionChase>();
        if (dashAnimator == null)
            dashAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        CacheAnimatorParams();
    }

    void OnDisable()
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }
        if (_dashing)
            EndDashLocomotionCleanup();
        _dashing = false;
        ApplyDashAnimatorEnd();
    }

    void Update()
    {
        if (!isActiveAndEnabled || _agent == null || !_agent.isActiveAndEnabled)
            return;
        if (engagementBrain == null || !engagementBrain.IsEngagement)
            return;
        if (requireNavMeshChasing && (visionChase == null || !visionChase.IsChasing))
            return;
        if (_dashing || Time.unscaledTime < _cooldownUntilUnscaled)
            return;

        Transform t = ResolveTarget();
        if (t == null)
            return;

        Vector3 to = t.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist < minDistanceToTarget || dist > maxDistanceToTarget)
            return;

        Vector3 dir = dist > 0.05f ? to / dist : transform.forward;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            return;

        if (_routine != null)
            StopCoroutine(_routine);

        _cooldownUntilUnscaled = Time.unscaledTime + cooldownSeconds;
        _dashing = true;
        _routine = StartCoroutine(DashRoutine(dir));
    }

    Transform ResolveTarget()
    {
        Transform t = dashTargetOverride;
        if (t == null)
        {
            var ai = GetComponent<CombatAIController>();
            if (ai != null)
                t = ai.target;
        }
        if (t == null)
        {
            var go = GameObject.FindGameObjectWithTag(playerTag);
            if (go != null)
                t = go.transform;
        }
        return t;
    }

    IEnumerator DashRoutine(Vector3 dirXZ)
    {
        _savedAvoidance = _agent.obstacleAvoidanceType;
        _savedAutoBraking = _agent.autoBraking;
        _agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        _agent.autoBraking = false;
        _agent.isStopped = false;
        _agent.ResetPath();

        ApplyDashAnimatorStart();

        try
        {
            float end = Time.time + dashDurationSeconds;
            while (Time.time < end)
            {
                float dt = Time.deltaTime;
                if (dt > 0.0001f)
                {
                    Quaternion look = Quaternion.LookRotation(dirXZ);
                    transform.rotation = Quaternion.RotateTowards(
                        transform.rotation,
                        look,
                        dashRotationSpeedDegrees * dt);

                    Vector3 step = dirXZ * (dashMoveSpeed * dt);
                    if (step.sqrMagnitude > 1e-10f)
                        _agent.Move(step);
                }
                DriveDashAnimatorFrame();
                yield return null;
            }
        }
        finally
        {
            EndDashLocomotionCleanup();
            ApplyDashAnimatorEnd();
            _dashing = false;
            _routine = null;
        }
    }

    void EndDashLocomotionCleanup()
    {
        if (_agent == null)
            return;
        _agent.obstacleAvoidanceType = _savedAvoidance;
        _agent.autoBraking = _savedAutoBraking;
    }

    void DriveDashAnimatorFrame()
    {
        if (dashAnimator == null || !dashAnimator.isActiveAndEnabled || !_cachedAnimParams)
            return;
        float v = Mathf.Max(0.01f, dashAnimatorSpeedValue) * Mathf.Max(0f, animatorSpeedScale);
        if (_hasSpeed)
            dashAnimator.SetFloat(_idSpeed, v);
        if (_hasMotion)
            dashAnimator.SetFloat(_idMotion, 1.15f);
        if (_hasMove)
            dashAnimator.SetBool(_idMove, true);
        if (_hasRun)
            dashAnimator.SetBool(_idRun, true);
        if (_hasDashBool)
            dashAnimator.SetBool(_idDashBool, true);
    }

    void ApplyDashAnimatorStart()
    {
        if (dashAnimator == null || !dashAnimator.isActiveAndEnabled)
            return;
        if (dashAnimator.applyRootMotion)
            dashAnimator.applyRootMotion = false;
        if (!_cachedAnimParams)
            CacheAnimatorParams();
        if (_hasDashBool)
            dashAnimator.SetBool(_idDashBool, true);
        if (_hasDashTrigger)
            dashAnimator.SetTrigger(_idDashTrigger);
    }

    void ApplyDashAnimatorEnd()
    {
        if (dashAnimator == null || !dashAnimator.isActiveAndEnabled)
            return;
        if (_hasDashBool)
            dashAnimator.SetBool(_idDashBool, false);
        if (_hasMove)
            dashAnimator.SetBool(_idMove, false);
        if (_hasRun)
            dashAnimator.SetBool(_idRun, false);
    }

    void CacheAnimatorParams()
    {
        _cachedAnimParams = false;
        if (dashAnimator == null || dashAnimator.runtimeAnimatorController == null)
            return;

        _idSpeed = Animator.StringToHash(animatorSpeedParam);
        _idMotion = Animator.StringToHash(animatorMotionSpeedParam);
        _idMove = Animator.StringToHash(animatorMoveParam);
        _idRun = Animator.StringToHash(animatorRunParam);
        _idDashBool = Animator.StringToHash(animatorDashBoolParam);
        _idDashTrigger = string.IsNullOrEmpty(animatorDashTriggerParam) ? 0 : Animator.StringToHash(animatorDashTriggerParam);
        _hasSpeed = _hasMotion = _hasMove = _hasRun = _hasDashBool = _hasDashTrigger = false;
        foreach (var p in dashAnimator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
                _hasSpeed = true;
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorMotionSpeedParam)
                _hasMotion = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveParam)
                _hasMove = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorRunParam)
                _hasRun = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorDashBoolParam)
                _hasDashBool = true;
            if (!string.IsNullOrEmpty(animatorDashTriggerParam)
                && p.type == AnimatorControllerParameterType.Trigger
                && p.name == animatorDashTriggerParam)
                _hasDashTrigger = true;
        }
        _cachedAnimParams = true;
    }
}
