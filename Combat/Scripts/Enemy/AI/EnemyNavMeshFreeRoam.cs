using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// フリーモード時に NavMesh 上をランダム巡回し、到着後は一定時間 Idle（停止）する。
/// <see cref="EnemyEngagementBrain"/> がフリー以外（警戒・接敵）のときは動かさない。
/// <see cref="EnemyActivityChunk"/> がアクティブなときだけうろつく（視認距離とは別）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-46)]
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyNavMeshFreeRoam : MonoBehaviour
{
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyActivityChunk activityChunk;
    [Tooltip("巡回の中心。未設定なら開始時の位置を固定中心にする。")]
    [SerializeField] Transform roamCenter;
    [SerializeField] bool fixCenterAtStart = true;
    [Tooltip("この半径内だけランダムにうろつく（敵ごとの制限範囲）。")]
    [SerializeField, Min(1f)] float roamRadius = 5f;
    [SerializeField, Min(0.15f)] float arriveDistance = 0.65f;
    [SerializeField, Min(0.1f)] float roamWalkSpeed = 1.15f;
    [SerializeField] Vector2 idleWaitSeconds = new Vector2(3f, 6.5f);
    [SerializeField, Min(0.5f)] float repickIntervalSeconds = 0.7f;
    [Tooltip("OFF: 親に Chunk が無い場合は常に Free 中うろつく。")]
    [SerializeField] bool requireActivityChunk = true;

    NavMeshAgent _agent;
    Vector3 _fixedCenterXZ;
    float _idleUntilUnscaled;
    float _nextRepathUnscaled;
    bool _waitingIdle;
    bool _wasEngagedLastFrame;

    public bool IsWaitingIdle => _waitingIdle;
    public bool IsActivityAllowed => !requireActivityChunk || activityChunk == null || activityChunk.IsActive;
    public bool IsDrivingAgent =>
        isActiveAndEnabled
        && _agent != null
        && _agent.isActiveAndEnabled
        && engagementBrain != null
        && engagementBrain.IsFree
        && IsActivityAllowed;

    public void BindActivityChunk(EnemyActivityChunk chunk)
    {
        if (chunk != null)
            activityChunk = chunk;
    }

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        if (engagementBrain == null)
            engagementBrain = GetComponent<EnemyEngagementBrain>();
        if (engagementBrain == null)
        {
            enabled = false;
            return;
        }

        if (activityChunk == null)
            activityChunk = GetComponentInParent<EnemyActivityChunk>();

        if (activityChunk != null)
            activityChunk.Register(this);

        Vector3 c = roamCenter != null ? roamCenter.position : transform.position;
        _fixedCenterXZ = new Vector3(c.x, 0f, c.z);
        _nextRepathUnscaled = 0f;
    }

    void OnEnable()
    {
        if (_agent != null)
            _agent.stoppingDistance = Mathf.Min(_agent.stoppingDistance, arriveDistance);
    }

    void Update()
    {
        if (_agent == null || !_agent.isActiveAndEnabled || engagementBrain == null)
            return;

        bool engaged = !engagementBrain.IsFree;
        if (engaged)
        {
            _wasEngagedLastFrame = true;
            _waitingIdle = false;
            return;
        }

        if (_wasEngagedLastFrame)
        {
            _wasEngagedLastFrame = false;
            _waitingIdle = false;
            _agent.ResetPath();
            _agent.isStopped = false;
            _nextRepathUnscaled = 0f;
        }

        if (!IsActivityAllowed)
        {
            HoldIdleUntilChunkActive();
            return;
        }

        if (!_agent.isOnNavMesh)
        {
            if (!NavMeshAgentSnapUtility.TrySnapOntoNavMesh(_agent, Mathf.Max(roamRadius, 12f), 48f))
                return;
        }

        _agent.updateRotation = true;
        _agent.speed = roamWalkSpeed;

        if (DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(transform.position))
        {
            TryExitStartSanctuary();
            return;
        }

        float now = Time.unscaledTime;

        if (_waitingIdle)
        {
            if (now >= _idleUntilUnscaled)
                _waitingIdle = false;
            else
            {
                if (!_agent.isStopped)
                {
                    _agent.ResetPath();
                    _agent.isStopped = true;
                }
                return;
            }
        }

        if (_agent.pathPending)
            return;

        if (_agent.hasPath && _agent.remainingDistance > arriveDistance)
        {
            if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(_agent.destination, awareOfPlayer: false))
            {
                _agent.ResetPath();
                _agent.isStopped = true;
                _nextRepathUnscaled = 0f;
            }
            return;
        }

        if (_agent.hasPath
            && _agent.remainingDistance <= arriveDistance
            && _agent.velocity.sqrMagnitude < 0.06f)
        {
            _waitingIdle = true;
            _idleUntilUnscaled = now + Random.Range(idleWaitSeconds.x, idleWaitSeconds.y);
            _agent.ResetPath();
            _agent.isStopped = true;
            _nextRepathUnscaled = now + repickIntervalSeconds;
            return;
        }

        if (now < _nextRepathUnscaled)
            return;
        _nextRepathUnscaled = now + repickIntervalSeconds;

        Vector3 center = ResolveCenterWorld();
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float r = roamRadius * Mathf.Sqrt(Random.value);
            Vector3 candidate = new Vector3(
                center.x + Mathf.Cos(ang) * r,
                center.y,
                center.z + Mathf.Sin(ang) * r);
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, roamRadius * 0.5f, NavMesh.AllAreas))
                continue;
            if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(hit.position, awareOfPlayer: false))
                continue;

            _agent.isStopped = false;
            _agent.SetDestination(hit.position);
            return;
        }
    }

    void TryExitStartSanctuary()
    {
        Vector3 away = transform.position - DungeonGen.DungeonStartRoomSanctuary.BoundsCenter;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-4f)
            away = transform.forward;
        away.Normalize();
        Vector3 candidate = transform.position + away * 4f;
        if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 4f, NavMesh.AllAreas)
            && !DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(hit.position))
        {
            _agent.isStopped = false;
            _agent.SetDestination(hit.position);
        }
    }

    void HoldIdleUntilChunkActive()
    {
        _waitingIdle = false;
        if (!_agent.isStopped || _agent.hasPath)
        {
            _agent.ResetPath();
            _agent.isStopped = true;
        }
    }

    Vector3 ResolveCenterWorld()
    {
        if (roamCenter != null && !fixCenterAtStart)
            return roamCenter.position;
        return new Vector3(_fixedCenterXZ.x, transform.position.y, _fixedCenterXZ.z);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Vector3 center = roamCenter != null && !fixCenterAtStart
            ? roamCenter.position
            : Application.isPlaying
                ? new Vector3(_fixedCenterXZ.x, transform.position.y, _fixedCenterXZ.z)
                : (roamCenter != null ? roamCenter.position : transform.position);

        Gizmos.color = new Color(1f, 0.75f, 0.2f, 0.25f);
        DrawHorizontalWireDisc(center, roamRadius, 20);
    }

    static void DrawHorizontalWireDisc(Vector3 center, float radius, int segments)
    {
        if (segments < 3)
            segments = 3;

        Vector3 prev = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            Vector3 next = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
#endif
}
