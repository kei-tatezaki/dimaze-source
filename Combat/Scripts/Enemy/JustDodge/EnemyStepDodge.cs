using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 「そろそろ攻撃されそうだ」と感じた敵が、先読みでステップして間合いを外す汎用コンポーネント。
///
/// プレイヤーの攻撃入力・攻撃モーションには一切反応しない（反応回避ではない）。見ているのは位置関係だけ。
///   1. 距離     : 自分がプレイヤーの間合い（<see cref="dangerRangeMeters"/>）に入っているか
///   2. 正面度   : プレイヤーがこちらを向いているか
///   3. 接近速度 : プレイヤーが詰めてきているか
/// この3つを掛け合わせた危険度で抽選し、当たったら後ろ／左／右のいずれかへステップする。
/// 避けそこねることもあるし、何もされていないのに下がることもある。それが読み合いに見える。
///
/// 移動は <see cref="NavMeshAgent.Move"/>。<see cref="EnemyNavMeshDash"/> と同じ作法で、
/// ステップ中だけ回避挙動と自動ブレーキを切って素直に滑らせる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-45)]
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyStepDodge : MonoBehaviour
{
    public enum StepDirection
    {
        Back,
        Left,
        Right,
    }

    const string ChaseLockReason = "EnemyStepDodge";

    [Header("参照（未設定なら自動解決）")]
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyController enemyController;
    [SerializeField] EnemyCombatVitality combatVitality;
    [SerializeField] EnemyDownStateController downState;
    [SerializeField] EnemyVisionSensor visionSensor;
    [SerializeField] Animator stepAnimator;
    [Tooltip("避ける相手。未設定なら EnemyController / CombatAIController / Player タグの順に解決。")]
    [SerializeField] Transform targetOverride;
    [SerializeField] string playerTag = "Player";

    [Header("危険判定")]
    [Tooltip("ON: 接敵状態のときだけステップする。OFF: 索敵前でも距離だけで判定。")]
    [SerializeField] bool requireEngagement = true;
    [Tooltip("ON: プレイヤーが見えていないときはステップしない。")]
    [SerializeField] bool requireLineOfSight = true;
    [Tooltip("「プレイヤーの間合い」の外周。ここより遠ければ安全とみなす。")]
    [SerializeField, Min(0.5f)] float dangerRangeMeters = 3.2f;
    [Tooltip("ここまで詰められたら距離的な危険度は最大。")]
    [SerializeField, Min(0.2f)] float dangerInnerRangeMeters = 1.4f;
    [Tooltip("プレイヤーの向きベクトルと「プレイヤー→自分」の内積の下限。0.5 ≒ 正面 ±60 度。")]
    [SerializeField, Range(-1f, 1f)] float facingDotMin = 0.5f;
    [Tooltip("この接近速度（m/s）で接近度が最大になる。")]
    [SerializeField, Min(0.1f)] float approachSpeedForMaxThreat = 2.5f;
    [Tooltip("プレイヤーが止まって睨み合っているときの接近度の下駄。0 にすると動かない相手を一切警戒しなくなる。")]
    [SerializeField, Range(0f, 1f)] float standStillThreatFloor = 0.35f;
    [Tooltip("危険度を計算し直す間隔（秒）。")]
    [SerializeField, Min(0.02f)] float evaluateIntervalSeconds = 0.15f;
    [Tooltip("危険度が最大のときの、1回の判定あたりの発動確率。上げるとよく避ける。")]
    [SerializeField, Range(0f, 1f)] float maxDodgeChancePerEvaluation = 0.35f;

    [Header("クールダウン")]
    [SerializeField, Min(0f)] float cooldownMinSeconds = 1.8f;
    [SerializeField, Min(0f)] float cooldownMaxSeconds = 3.2f;

    [Header("ステップ")]
    [SerializeField, Min(0.3f)] float stepDistanceMeters = 2.6f;
    [Tooltip("NavMesh に阻まれたとき、ここまで短くしてよい距離。これも取れなければその方向は捨てる。")]
    [SerializeField, Min(0.2f)] float minStepDistanceMeters = 1.1f;
    [SerializeField, Min(0.08f)] float stepDurationSeconds = 0.3f;
    [Tooltip("方向の抽選重み。0 にするとその方向へは跳ばない。")]
    [SerializeField, Min(0f)] float backWeight = 1f;
    [SerializeField, Min(0f)] float leftWeight = 1f;
    [SerializeField, Min(0f)] float rightWeight = 1f;
    [Tooltip("ON: ステップ中もプレイヤーの方を向き続ける（横跳び・バックステップらしくなる）。")]
    [SerializeField] bool faceTargetDuringStep = true;
    [SerializeField, Min(0f)] float stepRotationSpeedDegrees = 540f;
    [Tooltip("着地点を NavMesh に吸着させる半径。")]
    [SerializeField, Min(0.05f)] float navSampleRadius = 0.7f;

    [Header("Animator")]
    [Tooltip("ステップ中に CrossFade するステート名。空なら現在のステートのままパラメータだけ動かす。")]
    [SerializeField] string strafeStateName = "StrafeLocomotion";
    [SerializeField] string animatorStrafeBoolParam = "IsStrafing";
    [SerializeField] string animatorMoveXParam = "MoveX";
    [SerializeField] string animatorMoveZParam = "MoveZ";
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMoveParam = "Move";
    [SerializeField, Min(0f)] float animatorSpeedValue = 6f;
    [Tooltip("ステップ中だけ Animator.speed に掛ける倍率。既存の歩きクリップを機敏な踏み込みに見せるため。")]
    [SerializeField, Min(0.1f)] float animatorPlaybackMultiplier = 2.2f;
    [SerializeField, Min(0f)] float crossFadeSeconds = 0.06f;

    [Header("エフェクト")]
    [Tooltip("踏み切った足元に出すダストリング。未設定なら何も出さない。")]
    [SerializeField] GameObject dustVfxPrefab;
    [Tooltip("エフェクトを出す位置。未設定なら自分の足元。")]
    [SerializeField] Transform dustSpawnPoint;
    [Tooltip("生成したエフェクトを破棄するまでの秒数。")]
    [SerializeField, Min(0.1f)] float dustLifetimeSeconds = 1.5f;

    [Header("デバッグ")]
    [SerializeField] bool logDecisions;
    [SerializeField] bool drawGizmos = true;

    NavMeshAgent _agent;
    Transform _cachedTarget;
    Coroutine _routine;
    bool _stepping;
    float _cooldownUntilUnscaled;
    float _nextEvaluateUnscaled;
    float _lastTargetDistance = -1f;
    float _lastDistanceSampleTime = -1f;
    float _lastClosingSpeed;

    // ステップ中に Animator へ書き続ける値（他の移動コンポーネントに上書きされないよう LateUpdate で再適用する）
    float _animMoveX;
    float _animMoveZ;
    float _savedAnimatorSpeed = 1f;
    bool _animatorSpeedOverridden;

    ObstacleAvoidanceType _savedAvoidance;
    bool _savedAutoBraking;
    bool _chaseLockHeld;

    int _idStrafeBool;
    int _idMoveX;
    int _idMoveZ;
    int _idSpeed;
    int _idMove;
    bool _hasStrafeBool;
    bool _hasMoveX;
    bool _hasMoveZ;
    bool _hasSpeed;
    bool _hasMove;
    bool _hasStrafeState;
    int _strafeStateHash;
    bool _cachedAnimParams;

    public bool IsStepping => _stepping;

    IEnemyEngagementSource _engagementSource;

    bool IsEngaged()
    {
        if (engagementBrain != null)
            return engagementBrain.IsEngagement;
        if (_engagementSource == null)
            _engagementSource = GetComponent<IEnemyEngagementSource>();
        return _engagementSource != null && _engagementSource.IsEngagedWithPlayer;
    }

    EnemyMagicGuardStance _magicGuard;

    /// <summary>直近に評価した危険度（0〜1）。デバッグ表示用。</summary>
    public float LastThreat01 { get; private set; }

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        if (engagementBrain == null)
            engagementBrain = GetComponent<EnemyEngagementBrain>();
        if (enemyController == null)
            enemyController = GetComponent<EnemyController>();
        if (combatVitality == null)
            combatVitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);
        if (downState == null)
            downState = GetComponent<EnemyDownStateController>();
        _magicGuard = GetComponent<EnemyMagicGuardStance>();
        if (visionSensor == null)
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        if (stepAnimator == null)
            stepAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        CacheAnimatorParams();
    }

    void OnDisable()
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        if (_stepping)
            EndStepCleanup();

        _stepping = false;
    }

    void Update()
    {
        if (_stepping)
            return;

        if (!CanConsiderStepping())
            return;

        if (Time.unscaledTime < _nextEvaluateUnscaled)
            return;

        _nextEvaluateUnscaled = Time.unscaledTime + Mathf.Max(0.02f, evaluateIntervalSeconds);

        Transform target = ResolveTarget();
        if (target == null)
        {
            LastThreat01 = 0f;
            return;
        }

        float threat = EvaluateThreat01(target);
        LastThreat01 = threat;

        if (Time.unscaledTime < _cooldownUntilUnscaled)
            return;

        if (threat <= 0f)
            return;

        float chance = threat * Mathf.Clamp01(maxDodgeChancePerEvaluation);
        if (Random.value >= chance)
            return;

        if (!TryPickStepDirection(target, out StepDirection direction, out Vector3 worldDir, out float distance))
        {
            if (logDecisions)
                Debug.Log($"[EnemyStepDodge] {name}: 逃げ場がなくステップ中止 threat={threat:F2}", this);
            return;
        }

        if (logDecisions)
            Debug.Log(
                $"[EnemyStepDodge] {name}: {direction} へステップ threat={threat:F2} chance={chance:F2} dist={distance:F2}",
                this);

        BeginStep(direction, worldDir, distance);
    }

    /// <summary>外部から強制的にステップさせる（デバッグ・スクリプト演出用）。</summary>
    public bool ForceStep(StepDirection direction)
    {
        if (_stepping || !isActiveAndEnabled || _agent == null || !_agent.isActiveAndEnabled)
            return false;

        Vector3 dir = DirectionToWorld(direction);
        if (!TryResolveStepDistance(dir, out float distance))
            return false;

        BeginStep(direction, dir, distance);
        return true;
    }

    EnemyBerserkCaster _berserkCaster;
    IEnemyAttackBusySource _attackBusy;

    bool CanConsiderStepping()
    {
        if (_agent == null || !_agent.isActiveAndEnabled || !_agent.isOnNavMesh)
            return false;

        if (requireEngagement && !IsEngaged())
            return false;

        // 構えている間は避けない（その場で弾を斬る役）。
        if (_magicGuard != null && _magicGuard.IsGuarding)
            return false;
        if (combatVitality != null && combatVitality.IsStunned)
            return false;

        // 狂化の詠唱中・息切れ中は避けない（撃ちどき・殴りどきが消える）
        if (_berserkCaster == null) _berserkCaster = GetComponent<EnemyBerserkCaster>();
        if (_berserkCaster != null && (_berserkCaster.IsCasting || _berserkCaster.IsExhausted))
            return false;

        // 自分の攻撃の最中は避けない（振りが消えて判定だけ出る）
        if (_attackBusy == null) _attackBusy = GetComponent<IEnemyAttackBusySource>();
        if (_attackBusy != null && _attackBusy.IsAttackBusy)
            return false;

        if (downState != null && (downState.IsDowned || downState.BlocksLocomotion()))
            return false;

        if (EnemyDownStateController.IsHierarchyDowned(transform))
            return false;

        if (enemyController != null && enemyController.IsEnemyAttackLikeBlockingLocomotion())
            return false;

        if (requireLineOfSight && visionSensor != null && !visionSensor.PlayerVisibleNow)
            return false;

        return true;
    }

    /// <summary>
    /// 距離・正面度・接近速度から危険度を出す。3つとも掛け算なので、
    /// 「間合いの外」「背中を向けている」のどちらかだけで 0 になる。
    /// </summary>
    float EvaluateThreat01(Transform target)
    {
        Vector3 toSelf = transform.position - target.position;
        toSelf.y = 0f;
        float distance = toSelf.magnitude;

        UpdateClosingSpeed(distance);

        if (distance > dangerRangeMeters)
            return 0f;

        float inner = Mathf.Min(dangerInnerRangeMeters, dangerRangeMeters - 0.01f);
        float distance01 = Mathf.Clamp01(Mathf.InverseLerp(dangerRangeMeters, inner, distance));

        Vector3 targetForward = target.forward;
        targetForward.y = 0f;
        Vector3 toSelfDir = distance > 0.01f ? toSelf / distance : transform.forward;
        float facingDot = targetForward.sqrMagnitude > 1e-6f
            ? Vector3.Dot(targetForward.normalized, toSelfDir)
            : 1f;

        float facing01 = Mathf.Clamp01(Mathf.InverseLerp(facingDotMin, 1f, facingDot));
        if (facing01 <= 0f)
            return 0f;

        float approach01 = Mathf.Clamp01(Mathf.InverseLerp(0f, approachSpeedForMaxThreat, _lastClosingSpeed));
        approach01 = Mathf.Max(Mathf.Clamp01(standStillThreatFloor), approach01);

        return Mathf.Clamp01(distance01 * facing01 * approach01);
    }

    /// <summary>プレイヤーが詰めてきている速さ（m/s）。離れていく場合は 0。</summary>
    void UpdateClosingSpeed(float distance)
    {
        float now = Time.unscaledTime;
        if (_lastDistanceSampleTime < 0f || _lastTargetDistance < 0f)
        {
            _lastTargetDistance = distance;
            _lastDistanceSampleTime = now;
            _lastClosingSpeed = 0f;
            return;
        }

        float dt = now - _lastDistanceSampleTime;
        if (dt < 1e-4f)
            return;

        // 評価間隔が空きすぎた（画面外・停止など）ときは速度を捏造しない。
        if (dt > 1f)
        {
            _lastTargetDistance = distance;
            _lastDistanceSampleTime = now;
            _lastClosingSpeed = 0f;
            return;
        }

        _lastClosingSpeed = Mathf.Max(0f, (_lastTargetDistance - distance) / dt);
        _lastTargetDistance = distance;
        _lastDistanceSampleTime = now;
    }

    Transform ResolveTarget()
    {
        if (targetOverride != null)
            return targetOverride;

        if (enemyController != null && enemyController.ResolvedPlayerTarget != null)
            return enemyController.ResolvedPlayerTarget;

        var ai = GetComponent<CombatAIController>();
        if (ai != null && ai.target != null)
            return ai.target;

        if (_cachedTarget != null)
            return _cachedTarget;

        if (!string.IsNullOrEmpty(playerTag))
        {
            GameObject go = GameObject.FindGameObjectWithTag(playerTag);
            if (go != null)
                _cachedTarget = go.transform;
        }

        return _cachedTarget;
    }

    Vector3 DirectionToWorld(StepDirection direction)
    {
        Vector3 dir;
        switch (direction)
        {
            case StepDirection.Left:
                dir = -transform.right;
                break;
            case StepDirection.Right:
                dir = transform.right;
                break;
            default:
                dir = -transform.forward;
                break;
        }

        dir.y = 0f;
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : -transform.forward;
    }

    /// <summary>重み付き抽選で方向を選び、NavMesh 的に跳べる方向が見つかるまで順に試す。</summary>
    bool TryPickStepDirection(
        Transform target,
        out StepDirection direction,
        out Vector3 worldDir,
        out float distance)
    {
        direction = StepDirection.Back;
        worldDir = -transform.forward;
        distance = 0f;

        var candidates = new List<StepDirection>(3);
        var weights = new List<float>(3);
        if (backWeight > 0f) { candidates.Add(StepDirection.Back); weights.Add(backWeight); }
        if (leftWeight > 0f) { candidates.Add(StepDirection.Left); weights.Add(leftWeight); }
        if (rightWeight > 0f) { candidates.Add(StepDirection.Right); weights.Add(rightWeight); }
        if (candidates.Count == 0)
            return false;

        while (candidates.Count > 0)
        {
            int picked = PickWeightedIndex(weights);
            StepDirection candidate = candidates[picked];
            candidates.RemoveAt(picked);
            weights.RemoveAt(picked);

            Vector3 dir = DirectionToWorld(candidate);
            if (!TryResolveStepDistance(dir, out float resolved))
                continue;

            direction = candidate;
            worldDir = dir;
            distance = resolved;
            return true;
        }

        return false;
    }

    static int PickWeightedIndex(List<float> weights)
    {
        float total = 0f;
        for (int i = 0; i < weights.Count; i++)
            total += Mathf.Max(0f, weights[i]);

        if (total <= 0f)
            return 0;

        float roll = Random.value * total;
        for (int i = 0; i < weights.Count; i++)
        {
            roll -= Mathf.Max(0f, weights[i]);
            if (roll <= 0f)
                return i;
        }

        return weights.Count - 1;
    }

    /// <summary>その方向へ何 m 跳べるか。壁で削られて <see cref="minStepDistanceMeters"/> を下回るなら false。</summary>
    bool TryResolveStepDistance(Vector3 worldDir, out float distance)
    {
        distance = 0f;
        if (_agent == null || !_agent.isOnNavMesh)
            return false;

        Vector3 origin = transform.position;
        float wanted = Mathf.Max(minStepDistanceMeters, stepDistanceMeters);
        Vector3 destination = origin + worldDir * wanted;

        float usable = wanted;
        if (NavMesh.Raycast(origin, destination, out NavMeshHit blockHit, _agent.areaMask))
        {
            // 壁までの距離から少し内側に落とす。ぴったりだと縁に乗って落ちる。
            usable = blockHit.distance - _agent.radius;
            if (usable < minStepDistanceMeters)
                return false;
            destination = origin + worldDir * usable;
        }

        if (!NavMesh.SamplePosition(destination, out NavMeshHit sample, navSampleRadius, _agent.areaMask))
            return false;

        Vector3 flat = sample.position - origin;
        flat.y = 0f;
        if (flat.magnitude < minStepDistanceMeters)
            return false;

        distance = usable;
        return true;
    }

    void BeginStep(StepDirection direction, Vector3 worldDir, float distance)
    {
        if (_routine != null)
            StopCoroutine(_routine);

        _cooldownUntilUnscaled = Time.unscaledTime + Random.Range(
            Mathf.Min(cooldownMinSeconds, cooldownMaxSeconds),
            Mathf.Max(cooldownMinSeconds, cooldownMaxSeconds));

        _stepping = true;
        _routine = StartCoroutine(StepRoutine(direction, worldDir, distance));
    }

    IEnumerator StepRoutine(StepDirection direction, Vector3 worldDir, float distance)
    {
        BeginStepLocomotionSetup();
        SpawnDustVfx(worldDir);
        ApplyStepAnimatorStart(direction);

        float duration = Mathf.Max(0.08f, stepDurationSeconds);
        float speed = distance / duration;

        try
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float dt = Time.deltaTime;
                elapsed += dt;

                if (dt > 0.0001f)
                {
                    if (faceTargetDuringStep)
                        RotateTowardTarget(dt);

                    Vector3 step = worldDir * (speed * dt);
                    if (step.sqrMagnitude > 1e-10f)
                        _agent.Move(step);
                }

                yield return null;
            }
        }
        finally
        {
            EndStepCleanup();
            _stepping = false;
            _routine = null;
        }
    }

    void RotateTowardTarget(float dt)
    {
        Transform target = ResolveTarget();
        if (target == null)
            return;

        Vector3 to = target.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f)
            return;

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            Quaternion.LookRotation(to.normalized),
            stepRotationSpeedDegrees * dt);
    }

    void BeginStepLocomotionSetup()
    {
        _savedAvoidance = _agent.obstacleAvoidanceType;
        _savedAutoBraking = _agent.autoBraking;
        _agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        _agent.autoBraking = false;
        // isStopped が true だと Move がほとんど効かない。
        _agent.isStopped = false;
        _agent.ResetPath();

        if (enemyController != null && !_chaseLockHeld)
        {
            enemyController.BeginChaseTranslationExternalLock(ChaseLockReason);
            _chaseLockHeld = true;
        }
    }

    void EndStepCleanup()
    {
        if (_agent != null)
        {
            _agent.obstacleAvoidanceType = _savedAvoidance;
            _agent.autoBraking = _savedAutoBraking;
        }

        if (_chaseLockHeld && enemyController != null)
            enemyController.EndChaseTranslationExternalLock(ChaseLockReason);
        _chaseLockHeld = false;

        ApplyStepAnimatorEnd();
    }

    void SpawnDustVfx(Vector3 worldDir)
    {
        if (dustVfxPrefab == null)
            return;

        Vector3 position = dustSpawnPoint != null ? dustSpawnPoint.position : ResolveFootPosition();
        Quaternion rotation = Quaternion.LookRotation(worldDir, Vector3.up);

        GameObject instance = Instantiate(dustVfxPrefab, position, rotation);
        instance.SetActive(true);

        var dust = instance.GetComponent<EnemyStepDodgeDustVfx>();
        if (dust != null)
            dust.Play(worldDir);

        Destroy(instance, Mathf.Max(0.1f, dustLifetimeSeconds));
    }

    Vector3 ResolveFootPosition()
    {
        Vector3 position = transform.position;
        if (_agent != null && _agent.isOnNavMesh)
            position.y = _agent.nextPosition.y - _agent.baseOffset;
        return position;
    }

    void ApplyStepAnimatorStart(StepDirection direction)
    {
        if (stepAnimator == null || !stepAnimator.isActiveAndEnabled)
            return;

        if (!_cachedAnimParams)
            CacheAnimatorParams();

        switch (direction)
        {
            case StepDirection.Left:
                _animMoveX = -1f;
                _animMoveZ = 0f;
                break;
            case StepDirection.Right:
                _animMoveX = 1f;
                _animMoveZ = 0f;
                break;
            default:
                _animMoveX = 0f;
                _animMoveZ = -1f;
                break;
        }

        if (!_animatorSpeedOverridden)
        {
            _savedAnimatorSpeed = stepAnimator.speed;
            stepAnimator.speed = _savedAnimatorSpeed * Mathf.Max(0.1f, animatorPlaybackMultiplier);
            _animatorSpeedOverridden = true;
        }

        WriteStepAnimatorParams();

        if (_hasStrafeState)
            stepAnimator.CrossFadeInFixedTime(_strafeStateHash, Mathf.Max(0f, crossFadeSeconds), 0);
    }

    void LateUpdate()
    {
        // 他の移動コンポーネント（TwinDriver など）が同じフレームで書いた値を上書きし返す。
        if (_stepping)
            WriteStepAnimatorParams();
    }

    void WriteStepAnimatorParams()
    {
        if (stepAnimator == null || !stepAnimator.isActiveAndEnabled || !_cachedAnimParams)
            return;

        if (_hasStrafeBool)
            stepAnimator.SetBool(_idStrafeBool, true);
        if (_hasMove)
            stepAnimator.SetBool(_idMove, true);
        if (_hasMoveX)
            stepAnimator.SetFloat(_idMoveX, _animMoveX);
        if (_hasMoveZ)
            stepAnimator.SetFloat(_idMoveZ, _animMoveZ);
        if (_hasSpeed)
            stepAnimator.SetFloat(_idSpeed, animatorSpeedValue);
    }

    void ApplyStepAnimatorEnd()
    {
        if (stepAnimator == null)
            return;

        if (_animatorSpeedOverridden)
        {
            stepAnimator.speed = _savedAnimatorSpeed;
            _animatorSpeedOverridden = false;
        }

        if (!stepAnimator.isActiveAndEnabled || !_cachedAnimParams)
            return;

        if (_hasMoveX)
            stepAnimator.SetFloat(_idMoveX, 0f);
        if (_hasMoveZ)
            stepAnimator.SetFloat(_idMoveZ, 0f);
        // IsStrafing / Move / Speed は元の移動コンポーネントが毎フレーム書き戻すので、ここでは触らない。
    }

    void CacheAnimatorParams()
    {
        _cachedAnimParams = false;
        _hasStrafeBool = _hasMoveX = _hasMoveZ = _hasSpeed = _hasMove = false;
        _hasStrafeState = false;

        if (stepAnimator == null || stepAnimator.runtimeAnimatorController == null)
            return;

        _idStrafeBool = Animator.StringToHash(animatorStrafeBoolParam);
        _idMoveX = Animator.StringToHash(animatorMoveXParam);
        _idMoveZ = Animator.StringToHash(animatorMoveZParam);
        _idSpeed = Animator.StringToHash(animatorSpeedParam);
        _idMove = Animator.StringToHash(animatorMoveParam);

        foreach (AnimatorControllerParameter p in stepAnimator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorStrafeBoolParam)
                _hasStrafeBool = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveParam)
                _hasMove = true;
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorMoveXParam)
                _hasMoveX = true;
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorMoveZParam)
                _hasMoveZ = true;
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
                _hasSpeed = true;
        }

        if (!string.IsNullOrEmpty(strafeStateName))
        {
            _strafeStateHash = Animator.StringToHash(strafeStateName);
            _hasStrafeState = stepAnimator.HasState(0, _strafeStateHash);
        }

        _cachedAnimParams = true;
    }

    void OnDrawGizmosSelected()
    {
        if (!drawGizmos)
            return;

        Gizmos.color = new Color(1f, 0.35f, 0.25f, 0.65f);
        DrawFlatCircle(transform.position, dangerRangeMeters);
        Gizmos.color = new Color(1f, 0.15f, 0.1f, 0.9f);
        DrawFlatCircle(transform.position, dangerInnerRangeMeters);

        Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.9f);
        Vector3 origin = transform.position + Vector3.up * 0.1f;
        if (backWeight > 0f)
            Gizmos.DrawLine(origin, origin - transform.forward * stepDistanceMeters);
        if (leftWeight > 0f)
            Gizmos.DrawLine(origin, origin - transform.right * stepDistanceMeters);
        if (rightWeight > 0f)
            Gizmos.DrawLine(origin, origin + transform.right * stepDistanceMeters);
    }

    static void DrawFlatCircle(Vector3 center, float radius)
    {
        const int segments = 32;
        Vector3 prev = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            Vector3 next = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
}
