using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// ガード／注視（エルデン系: 盾あり＝構え、盾なし＝注視）。
/// 盾アニメ未実装の間は <see cref="shieldGuardAnimationsReady"/> OFF で注視のみ。
/// </summary>
[DefaultExecutionOrder(55)]
public class PlayerCombatFocus : MonoBehaviour, ICombatFocusController
{
    [Header("機能")]
    [Tooltip("OFF で注視モード自体を無効化。")]
    [SerializeField] bool enableCombatFocus = false;
    [Tooltip("OFF（推奨）: 敵を自動ロックしない。注視点はカメラ中央の先（空間）のみ。")]
    [SerializeField] bool enableEnemyLockOn;

    [Header("入力")]
    [SerializeField] InputActionReference guardFocusAction;

    [Header("盾（将来）")]
    [Tooltip("ON のとき盾所持扱い。インベントリ連携前は手動。")]
    [SerializeField] bool hasShieldEquipped;
    [Tooltip("ON かつ盾所持のときだけガード分岐（アニメ・当たり判定）。現状 OFF 推奨。")]
    [SerializeField] bool shieldGuardAnimationsReady;

    [Header("注視点（カメラ先）")]
    [SerializeField] Camera aimCamera;
    [SerializeField] LayerMask aimRaycastLayers;
    [SerializeField, Min(4f)] float aimRaycastMaxDistance = 24f;
    [Tooltip("ON なら aim レイが enemyLayers に当たらない（敵コライダーへ吸わない）。")]
    [SerializeField] bool excludeEnemyLayersFromAimRay = true;

    [Header("敵ロックオン（enableEnemyLockOn のみ）")]
    [SerializeField] LayerMask enemyLayers;
    [SerializeField, Min(1f)] float acquireMaxRange = 16f;
    [SerializeField, Min(1f)] float loseTargetRange = 20f;
    [SerializeField, Range(5f, 89f)] float acquireHalfAngleDegrees = 38f;
    [SerializeField, Range(5f, 89f)] float retargetHalfAngleDegrees = 52f;
    [SerializeField, Min(0.2f)] float targetAimHeight = 1.35f;
    [SerializeField, Min(4)] int overlapBufferSize = 32;
    [SerializeField] bool requireEnemyHealth = true;
    [SerializeField] bool excludePlayerTag = true;

    [Header("注視中の移動")]
    [SerializeField, Range(0.2f, 1f)] float moveSpeedMultiplierWhileFocused = 1f;
    [SerializeField] bool blockSprintWhileFocused;

    [Header("Animator（任意）")]
    [SerializeField] Animator animator;
    [Tooltip("Animator に無いパラメータ名を入れると警告が出るため、未用意なら空のまま。")]
    [SerializeField] string animatorIsFocusedBool = "";

    Transform _focusTarget;
    Collider[] _overlapBuffer;
    int _animatorIsFocusedHash;
    bool _guardFocusHeld;
    static PlayerCombatFocus _gateOwner;

    public bool IsCombatFocusActive => _guardFocusHeld;
    public bool HasShieldEquipped => hasShieldEquipped;
    public bool ShieldGuardAnimationsReady => shieldGuardAnimationsReady;
    public bool IsShieldGuardEngaged =>
        _guardFocusHeld && hasShieldEquipped && shieldGuardAnimationsReady;
    public Transform CurrentFocusTarget => _focusTarget;

    /// <summary>カメラ中央レイが当たる世界座標（ロックオン OFF 時は常にこちら）。</summary>
    public Vector3 GetFocusAimWorldPoint()
    {
        if (enableEnemyLockOn && _focusTarget != null)
            return GetTargetAimPoint(_focusTarget);
        return ResolveCameraAimWorldPoint();
    }

    void Awake()
    {
        if (aimCamera == null)
            aimCamera = Camera.main;
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        _animatorIsFocusedHash = string.IsNullOrEmpty(animatorIsFocusedBool)
            ? 0
            : Animator.StringToHash(animatorIsFocusedBool);
        if (overlapBufferSize < 4)
            overlapBufferSize = 4;
        _overlapBuffer = new Collider[overlapBufferSize];
    }

    void OnEnable()
    {
        if (!enableCombatFocus)
        {
            ClearFocusState();
            return;
        }

        EnableInputAction();
        _gateOwner = this;
        RegisterCombatFocusGates();
    }

    void OnDisable()
    {
        DisableInputAction();
        ClearFocusState();
        if (_gateOwner == this)
        {
            _gateOwner = null;
            UnregisterCombatFocusGates();
        }
    }

    void RegisterCombatFocusGates()
    {
        PlayerCombatFocusGates.IsCombatFocusActive = CombatFocusActiveProvider;
        PlayerCombatFocusGates.CombatFocusMoveSpeedMultiplier = CombatFocusMoveSpeedProvider;
        PlayerCombatFocusGates.BlockSprintWhileCombatFocus = BlockSprintWhileCombatFocusProvider;
        PlayerCombatFocusGates.CombatFocusCameraTarget = CombatFocusCameraTargetProvider;
        PlayerCombatFocusGates.CombatFocusAimWorldPoint = CombatFocusAimWorldPointProvider;

        PlayerGameplayGates.IsCombatFocusActive = CombatFocusActiveProvider;
        PlayerGameplayGates.CombatFocusMoveSpeedMultiplier = CombatFocusMoveSpeedProvider;
        PlayerGameplayGates.BlockSprintWhileCombatFocus = BlockSprintWhileCombatFocusProvider;
        PlayerGameplayGates.CombatFocusCameraTarget = CombatFocusCameraTargetProvider;
        PlayerGameplayGates.CombatFocusAimWorldPoint = CombatFocusAimWorldPointProvider;
    }

    void UnregisterCombatFocusGates()
    {
        PlayerCombatFocusGates.IsCombatFocusActive = null;
        PlayerCombatFocusGates.CombatFocusMoveSpeedMultiplier = null;
        PlayerCombatFocusGates.BlockSprintWhileCombatFocus = null;
        PlayerCombatFocusGates.CombatFocusCameraTarget = null;
        PlayerCombatFocusGates.CombatFocusAimWorldPoint = null;

        PlayerGameplayGates.IsCombatFocusActive = null;
        PlayerGameplayGates.CombatFocusMoveSpeedMultiplier = null;
        PlayerGameplayGates.BlockSprintWhileCombatFocus = null;
        PlayerGameplayGates.CombatFocusCameraTarget = null;
        PlayerGameplayGates.CombatFocusAimWorldPoint = null;
    }

    bool CombatFocusActiveProvider() =>
        _gateOwner != null && _gateOwner.enableCombatFocus && _gateOwner.IsCombatFocusActive;

    float CombatFocusMoveSpeedProvider() =>
        _gateOwner != null && _gateOwner.enableCombatFocus && _gateOwner.IsCombatFocusActive
            ? _gateOwner.moveSpeedMultiplierWhileFocused
            : 1f;

    bool BlockSprintWhileCombatFocusProvider() =>
        _gateOwner != null && _gateOwner.enableCombatFocus && _gateOwner.blockSprintWhileFocused
        && _gateOwner.IsCombatFocusActive;

    Transform CombatFocusCameraTargetProvider() =>
        _gateOwner != null
        && _gateOwner.enableCombatFocus
        && _gateOwner.enableEnemyLockOn
        && _gateOwner.IsCombatFocusActive
            ? _gateOwner._focusTarget
            : null;

    Vector3 CombatFocusAimWorldPointProvider() =>
        _gateOwner != null && _gateOwner.enableCombatFocus && _gateOwner.IsCombatFocusActive
            ? _gateOwner.GetFocusAimWorldPoint()
            : Vector3.zero;

    void Update()
    {
        if (!enableCombatFocus)
        {
            if (_guardFocusHeld || _focusTarget != null)
                ClearFocusState();
            return;
        }

        if (PlayerGameplayGates.KnockbackLockActive)
        {
            ClearFocusState();
            return;
        }

        _guardFocusHeld = ReadGuardFocusHeld();
        if (!_guardFocusHeld)
        {
            ClearFocusState();
            return;
        }

        if (IsShieldGuardEngaged)
        {
            // 盾ガードアニメ・当たり判定は shieldGuardAnimationsReady 後に実装。
            UpdateFocusTarget();
            PushAnimatorFocused(true);
            return;
        }

        UpdateFocusTarget();
        PushAnimatorFocused(true);
    }

    void ClearFocusState()
    {
        _guardFocusHeld = false;
        _focusTarget = null;
        PushAnimatorFocused(false);
    }

    void UpdateFocusTarget()
    {
        if (!enableEnemyLockOn)
        {
            _focusTarget = null;
            return;
        }

        if (_focusTarget != null && IsTargetStillValid(_focusTarget))
            return;

        if (TryAcquireFocusTarget(out Transform acquired))
            _focusTarget = acquired;
        else if (_focusTarget != null && !IsTargetStillValid(_focusTarget))
            _focusTarget = null;
    }

    bool ReadGuardFocusHeld()
    {
        if (guardFocusAction != null && guardFocusAction.action != null)
            return guardFocusAction.action.IsPressed();

        return false;
    }

    bool TryAcquireFocusTarget(out Transform target)
    {
        target = null;
        if (_overlapBuffer == null || _overlapBuffer.Length == 0)
            return false;

        Vector3 origin = transform.position + Vector3.up * Mathf.Clamp(targetAimHeight, 0.2f, 2.5f);
        int mask = enemyLayers.value != 0 ? enemyLayers.value : Physics.DefaultRaycastLayers;
        int count = Physics.OverlapSphereNonAlloc(
            origin,
            acquireMaxRange,
            _overlapBuffer,
            mask,
            QueryTriggerInteraction.Collide);

        Vector3 aimForward = ResolveAimForward();
        float bestScore = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider c = _overlapBuffer[i];
            if (c == null)
                continue;

            Transform root = c.transform.root;
            if (root == transform.root)
                continue;
            if (excludePlayerTag && root.CompareTag("Player"))
                continue;
            if (requireEnemyHealth && !HasEnemyHealth(root))
                continue;

            Vector3 aimPoint = GetTargetAimPoint(root);
            Vector3 to = aimPoint - origin;
            to.y = 0f;
            float sqr = to.sqrMagnitude;
            if (sqr < 1e-6f || sqr > acquireMaxRange * acquireMaxRange)
                continue;

            float ang = Vector3.Angle(aimForward, to);
            if (ang > acquireHalfAngleDegrees)
                continue;

            float score = sqr + ang * 0.04f;
            if (score >= bestScore)
                continue;

            bestScore = score;
            target = root;
        }

        return target != null;
    }

    bool IsTargetStillValid(Transform target)
    {
        if (target == null || !target.gameObject.activeInHierarchy)
            return false;
        if (requireEnemyHealth && !HasEnemyHealth(target))
            return false;

        Vector3 origin = transform.position + Vector3.up * Mathf.Clamp(targetAimHeight, 0.2f, 2.5f);
        Vector3 to = GetTargetAimPoint(target) - origin;
        to.y = 0f;
        if (to.sqrMagnitude > loseTargetRange * loseTargetRange)
            return false;

        Vector3 forward = ResolveAimForward();
        return Vector3.Angle(forward, to) <= retargetHalfAngleDegrees;
    }

    Vector3 ResolveAimForward()
    {
        Transform cam = aimCamera != null ? aimCamera.transform : null;
        if (cam == null && Camera.main != null)
            cam = Camera.main.transform;
        Vector3 f = cam != null ? cam.forward : transform.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-8f)
            f = transform.forward;
        return f.normalized;
    }

    Vector3 ResolveCameraAimWorldPoint()
    {
        Camera cam = aimCamera != null ? aimCamera : Camera.main;
        float maxDist = Mathf.Max(4f, aimRaycastMaxDistance);
        if (cam == null)
        {
            Vector3 fwd = ResolveAimForward();
            return transform.position
                + Vector3.up * Mathf.Clamp(targetAimHeight, 0.2f, 2.5f)
                + fwd * maxDist;
        }

        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        int mask = aimRaycastLayers.value != 0
            ? aimRaycastLayers.value
            : Physics.DefaultRaycastLayers;
        if (excludeEnemyLayersFromAimRay && enemyLayers.value != 0)
            mask &= ~enemyLayers.value;

        if (Physics.Raycast(ray, out RaycastHit hit, maxDist, mask, QueryTriggerInteraction.Ignore))
            return hit.point;

        return ray.GetPoint(maxDist);
    }

    Vector3 GetTargetAimPoint(Transform root) => GetTargetAimPointStatic(root, targetAimHeight);

    static Vector3 GetTargetAimPointStatic(Transform root, float height = 1.35f)
    {
        if (root == null)
            return Vector3.zero;
        Vector3 p = root.position;
        p.y += height;
        return p;
    }

    static bool HasEnemyHealth(Transform root)
    {
        Health h = root.GetComponentOrNull<Health>() ?? root.GetComponentInChildren<Health>(true);
        return h != null && !h.IsDead;
    }

    void PushAnimatorFocused(bool focused)
    {
        if (animator == null || _animatorIsFocusedHash == 0)
            return;
        if (!animator.isActiveAndEnabled)
            return;
        animator.SetBool(_animatorIsFocusedHash, focused);
    }

    void EnableInputAction()
    {
        if (guardFocusAction == null || guardFocusAction.action == null)
            return;
        guardFocusAction.action.Enable();
    }

    void DisableInputAction()
    {
        if (guardFocusAction == null || guardFocusAction.action == null)
            return;
        guardFocusAction.action.Disable();
    }

    /// <summary>将来: インベントリから盾装備を反映。</summary>
    public void SetShieldEquipped(bool equipped) => hasShieldEquipped = equipped;

    public void SetShieldGuardAnimationsReady(bool ready) => shieldGuardAnimationsReady = ready;
}

/// <summary>注視／ガードの状態（<see cref="IFocusTargetProvider"/> を拡張）。</summary>
public interface ICombatFocusController : IFocusTargetProvider
{
    bool IsCombatFocusActive { get; }
    bool IsShieldGuardEngaged { get; }
}
