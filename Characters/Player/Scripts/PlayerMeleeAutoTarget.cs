using UnityEngine;

/// <summary>
/// 原神型の近接自動索敵。攻撃時にスコアで敵を選び、体の向き補助へ提供する（カメラはロックしない）。
/// </summary>
[DefaultExecutionOrder(54)]
public class PlayerMeleeAutoTarget : MonoBehaviour, IFocusTargetProvider
{
    [Header("索敵ゾーン（単剣通常攻撃相当）")]
    [SerializeField, Min(0.5f)] float targetingZoneRadius = GenshinMeleeTargetingUtility.DefaultMeleeZoneRadiusMeters;
    [SerializeField, Min(0.5f)] float targetingZoneHeight = 6f;
    [SerializeField, Min(0.2f)] float targetAimHeight = 1.35f;
    [SerializeField] LayerMask enemyLayers;
    [SerializeField] bool excludePlayerTag = true;
    [SerializeField, Min(4)] int overlapBufferSize = 32;

    [Header("ターゲット維持")]
    [Tooltip("最後の攻撃からこの秒数で現ターゲットを解除（原神は約3秒）。")]
    [SerializeField, Min(0.5f)] float clearTargetAfterSeconds = 3f;
    [Tooltip("攻撃モーション中は現ターゲットを優先し続ける。")]
    [SerializeField] bool stickyDuringAttackMotion = true;

    Transform _currentTarget;
    float _lastAttackTime = -999f;
    Collider[] _overlapBuffer;
    Health _subscribedHealth;
    static PlayerMeleeAutoTarget _gateOwner;

    public Transform CurrentFocusTarget =>
        HasActiveTarget ? _currentTarget : null;

    public Transform CurrentMeleeTarget => _currentTarget;

    bool HasActiveTarget =>
        _currentTarget != null
        && CombatLockOnUtility.IsLockableEnemyRoot(_currentTarget, transform.root)
        && PlayerAbsorbState.PlayerClockTime - _lastAttackTime <= clearTargetAfterSeconds;

    void Awake()
    {
        if (overlapBufferSize < 4)
            overlapBufferSize = 4;
        _overlapBuffer = new Collider[overlapBufferSize];
        ResolveDefaultEnemyLayersIfNeeded();
    }

    void ResolveDefaultEnemyLayersIfNeeded()
    {
        if (enemyLayers.value != 0)
            return;

        enemyLayers = Physics.DefaultRaycastLayers;
        if (CombatBodyTypeLayers.IsDefined)
            enemyLayers |= CombatBodyTypeLayers.MaskOnly;
    }

    void OnEnable()
    {
        _gateOwner = this;
        RegisterGates();
    }

    void OnDisable()
    {
        ClearTarget();
        if (_gateOwner == this)
        {
            _gateOwner = null;
            UnregisterGates();
        }
    }

    void Update()
    {
        if (!HasActiveTarget)
            ClearTarget();
    }

    /// <summary>落下攻撃開始時に <see cref="PlayerPlungeAttack"/> から呼ぶ。</summary>
    public static void NotifyPlungeAttackStarted(Transform player)
    {
        if (player == null)
            return;

        PlayerMeleeAutoTarget target = player.GetComponentOrNull<PlayerMeleeAutoTarget>()
            ?? player.GetComponentInChildren<PlayerMeleeAutoTarget>(true);
        target?.OnMeleeAttackStarted();
    }

    /// <summary>急降下ホーミング用の照準点。現ターゲットがいれば返す。</summary>
    public static bool TryGetPlungeHomingAim(Transform player, out Vector3 aimPoint)
    {
        aimPoint = Vector3.zero;
        if (player == null)
            return false;

        PlayerMeleeAutoTarget target = player.GetComponentOrNull<PlayerMeleeAutoTarget>()
            ?? player.GetComponentInChildren<PlayerMeleeAutoTarget>(true);
        if (target == null || !target.TryGetFlatDirectionForPlunge(out _))
            return false;

        Transform enemy = GetCurrentTarget(player);
        if (enemy == null)
            return false;

        aimPoint = CombatLockOnUtility.ResolveAimPoint(enemy, target.targetAimHeight);
        return true;
    }

    /// <summary>攻撃開始時に <see cref="SimpleSwordAttack"/> から呼ぶ。</summary>
    public static void NotifyMeleeAttackStarted(Transform player)
    {
        if (player == null)
            return;

        PlayerMeleeAutoTarget target = player.GetComponentOrNull<PlayerMeleeAutoTarget>()
            ?? player.GetComponentInChildren<PlayerMeleeAutoTarget>(true);
        target?.OnMeleeAttackStarted();
    }

    /// <summary>攻撃向き補助用の水平方向。現ターゲットがいればその方向を返す。</summary>
    public static bool TryGetAttackFlatDirection(Transform player, out Vector3 flatDir)
    {
        flatDir = Vector3.zero;
        if (player == null)
            return false;

        PlayerMeleeAutoTarget target = player.GetComponentOrNull<PlayerMeleeAutoTarget>()
            ?? player.GetComponentInChildren<PlayerMeleeAutoTarget>(true);
        return target != null && target.TryGetFlatDirection(out flatDir);
    }

    public static Transform GetCurrentTarget(Transform player)
    {
        if (player == null)
            return null;

        PlayerMeleeAutoTarget target = player.GetComponentOrNull<PlayerMeleeAutoTarget>()
            ?? player.GetComponentInChildren<PlayerMeleeAutoTarget>(true);
        return target != null && target.HasActiveTarget ? target._currentTarget : null;
    }

    void OnMeleeAttackStarted()
    {
        _lastAttackTime = PlayerAbsorbState.PlayerClockTime;
        RefreshTargetForAttack();
    }

    void RefreshTargetForAttack()
    {
        Vector3 flatForward = transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-8f)
            flatForward = Vector3.forward;
        flatForward.Normalize();

        if (GenshinMeleeTargetingUtility.TryFindBestTarget(
                transform.position,
                flatForward,
                transform.root,
                targetingZoneRadius,
                _currentTarget,
                targetAimHeight,
                enemyLayers,
                _overlapBuffer,
                excludePlayerTag,
                out Transform best,
                out _,
                targetingZoneHeight * 0.5f))
        {
            SetCurrentTarget(best);
        }
    }

    bool TryGetFlatDirection(out Vector3 flatDir) =>
        TryGetFlatDirectionForPlunge(out flatDir);

    bool TryGetFlatDirectionForPlunge(out Vector3 flatDir)
    {
        flatDir = Vector3.zero;
        bool combatTargetingActive = OptionalPlayerCombatBridge.IsAttackMotionActive
            || OptionalPlayerCombatBridge.IsPlungeAttackActive;

        if (!HasActiveTarget)
        {
            if (!combatTargetingActive)
                return false;
            RefreshTargetForAttack();
            if (!HasActiveTarget)
                return false;
        }

        if (stickyDuringAttackMotion && combatTargetingActive)
            RefreshTargetForAttack();

        if (_currentTarget == null)
            return false;

        Vector3 aim = CombatLockOnUtility.ResolveAimPoint(_currentTarget, targetAimHeight);
        flatDir = aim - transform.position;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 1e-8f)
            return false;

        flatDir.Normalize();
        return true;
    }

    void SetCurrentTarget(Transform target)
    {
        if (_currentTarget == target)
            return;

        UnsubscribeHealth();
        _currentTarget = target;
        SubscribeHealth(target);
    }

    void ClearTarget()
    {
        UnsubscribeHealth();
        _currentTarget = null;
    }

    void SubscribeHealth(Transform target)
    {
        UnsubscribeHealth();
        if (target == null)
            return;

        Health health = target.GetComponentOrNull<Health>() ?? target.GetComponentInChildren<Health>(true);
        if (health == null)
            return;

        _subscribedHealth = health;
        _subscribedHealth.OnDeath.AddListener(OnCurrentTargetDeath);
    }

    void UnsubscribeHealth()
    {
        if (_subscribedHealth == null)
            return;
        _subscribedHealth.OnDeath.RemoveListener(OnCurrentTargetDeath);
        _subscribedHealth = null;
    }

    void OnCurrentTargetDeath() => ClearTarget();

    void RegisterGates()
    {
        PlayerGameplayGates.IsCombatMeleeAutoTargetActive = ActiveProvider;
        PlayerGameplayGates.CombatMeleeAutoTarget = TargetProvider;
        PlayerGameplayGates.CombatMeleeAutoTargetAimPoint = AimPointProvider;
    }

    void UnregisterGates()
    {
        PlayerGameplayGates.IsCombatMeleeAutoTargetActive = null;
        PlayerGameplayGates.CombatMeleeAutoTarget = null;
        PlayerGameplayGates.CombatMeleeAutoTargetAimPoint = null;
    }

    bool ActiveProvider() =>
        _gateOwner != null
        && _gateOwner.HasActiveTarget;

    Transform TargetProvider() => ActiveProvider() ? _gateOwner._currentTarget : null;

    Vector3 AimPointProvider()
    {
        if (!ActiveProvider())
            return Vector3.zero;
        return CombatLockOnUtility.ResolveAimPoint(_gateOwner._currentTarget, _gateOwner.targetAimHeight);
    }
}
