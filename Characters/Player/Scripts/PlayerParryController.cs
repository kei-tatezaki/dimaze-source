using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 盾装備時: ガード入力押下でパリィ。あと隙中は再入力不可。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerParryZone))]
[DefaultExecutionOrder(54)]
public class PlayerParryController : MonoBehaviour
{
    [SerializeField] PlayerCombatFocus combatFocus;
    [SerializeField] Camera facingCamera;
    [SerializeField] InputActionReference guardParryAction;
    [SerializeField] bool allowMouseRightButtonFallback = true;

    [Header("パリィ窓")]
    [SerializeField, Min(0.03f)] float parryEdgeWindowSeconds = 0.14f;

    [Header("あと隙")]
    [Tooltip("パリィ開始後、再入力を受け付けない秒数。")]
    [SerializeField, Min(0.15f)] float parryRecoverySeconds = 0.7f;

    [Header("ヒットエフェクト")]
    [SerializeField] GameObject parryHitEffectPrefab;
    [SerializeField, Min(0f)] float parryHitEffectScale = 1f;
    [SerializeField, Min(0f)] float parryHitEffectLifetimeSeconds = 1.2f;
    [SerializeField] Vector3 parryHitEffectLocalOffset = new Vector3(0f, 1.1f, 0.55f);

    /// <summary>パリィ用 Impact（Free Slash）。他演出から参照可。</summary>
    public GameObject ParryHitEffectPrefab => parryHitEffectPrefab;

    [Header("移動")]
    [SerializeField, Range(0.2f, 1f)] float moveSpeedMultiplierWhileGuarding = 0.62f;

    [Header("Animator（任意）")]
    [SerializeField] Animator animator;
    [SerializeField] string animatorIsGuardingBool = "";
    [SerializeField] string parryTriggerParam = "Parry";

    PlayerParryZone _parryZone;
    bool _wasPressed;
    int _animatorIsGuardingHash;
    int _parryTriggerHash;
    bool _hasParryTrigger;
    static PlayerParryController s_gateOwner;

    void Awake()
    {
        _parryZone = GetComponent<PlayerParryZone>();
        _parryZone?.EnsureParryBox();

        if (combatFocus == null)
            combatFocus = GetComponent<PlayerCombatFocus>();
        if (facingCamera == null)
            facingCamera = Camera.main;
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        _animatorIsGuardingHash = string.IsNullOrEmpty(animatorIsGuardingBool)
            ? 0
            : Animator.StringToHash(animatorIsGuardingBool);
        CacheAnimatorParams();
        PlayerParryState.OnParrySuccess += HandleParrySuccess;
    }

    void OnDestroy()
    {
        PlayerParryState.OnParrySuccess -= HandleParrySuccess;
    }

    void OnEnable()
    {
        EnableInputAction();
        PlayerParryState.ParryEdgeWindowSeconds = parryEdgeWindowSeconds;
        PlayerParryState.ParryRecoverySeconds = parryRecoverySeconds;
        s_gateOwner = this;
        PlayerGameplayGates.IsParryGuardHeld = ParryGuardHeldProvider;
        PlayerGameplayGates.ParryGuardMoveSpeedMultiplier = ParryGuardMoveSpeedProvider;
    }

    void OnDisable()
    {
        DisableInputAction();
        PlayerParryState.ClearForDisable();
        PushAnimatorGuarding(false);
        if (s_gateOwner == this)
        {
            s_gateOwner = null;
            PlayerGameplayGates.IsParryGuardHeld = null;
            PlayerGameplayGates.ParryGuardMoveSpeedMultiplier = null;
        }
    }

    void Update()
    {
        if (!IsParryModeEnabled())
        {
            if (PlayerParryState.IsParryGuardHeld || PlayerParryState.IsParryWindowActive())
                ResetGuardState();
            return;
        }

        if (PlayerGameplayGates.KnockbackLockActive)
        {
            ResetGuardState();
            return;
        }

        // 杖の詠唱中は盾を下ろす。歩きながら撃てるぶん、撃つと決めた瞬間に
        // 防御手段を手放す ―― という取引が杖のリスク。構えたまま撃てると
        // 「歩ける・守れる・強い」になって、払うものが無くなる。
        if (PlayerGameplayGates.StaffCasting)
        {
            ResetGuardState();
            return;
        }

        PlayerParryState.ParryEdgeWindowSeconds = parryEdgeWindowSeconds;
        PlayerParryState.ParryRecoverySeconds = parryRecoverySeconds;

        bool pressed = ReadGuardPressed();
        bool pressedThisFrame = pressed && !_wasPressed;
        bool releasedThisFrame = !pressed && _wasPressed;
        _wasPressed = pressed;

        bool inputLocked = PlayerParryState.IsParryInputLocked();

        if (pressedThisFrame)
        {
            if (!inputLocked)
            {
                PlayerParryState.SetGuardHeld(true);
                PlayerParryState.ArmPressParryWindow();
                ApplyParryAnim();
                TryResolveParry();
            }
        }
        else if (releasedThisFrame)
        {
            // 離しでは新しいパリィ窓を開かない。構え解除のみ。
            PlayerParryState.SetGuardHeld(false);
        }
        else if (PlayerParryState.IsParryWindowActive())
        {
            TryResolveParry();
        }

        UpdateParryZoneFacing();
        PushAnimatorGuarding(PlayerParryState.IsParryGuardHeld);
    }

    bool IsParryModeEnabled()
    {
        if (!isActiveAndEnabled)
            return false;
        if (!PlayerInputModeState.AllowsCombatInput)
            return false;

        return combatFocus != null && combatFocus.HasShieldEquipped;
    }

    void ResetGuardState()
    {
        _wasPressed = false;
        PlayerParryState.SetGuardHeld(false);
        PushAnimatorGuarding(false);
    }

    void TryResolveParry()
    {
        if (_parryZone == null || !PlayerParryState.IsParryWindowActive())
            return;

        PlayerParryResolver.ScanActiveMeleeThreats(_parryZone);
    }

    void UpdateParryZoneFacing()
    {
        if (_parryZone == null)
            return;

        Vector3 forward = ResolveFlatFacingForward();
        _parryZone.AlignToFacing(forward);
    }

    Vector3 ResolveFlatFacingForward()
    {
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
        {
            Transform cam = facingCamera != null ? facingCamera.transform : null;
            if (cam == null && Camera.main != null)
                cam = Camera.main.transform;
            forward = cam != null ? cam.forward : Vector3.forward;
            forward.y = 0f;
        }

        if (forward.sqrMagnitude < 1e-6f)
            forward = Vector3.forward;
        return forward.normalized;
    }

    bool ReadGuardPressed()
    {
        if (guardParryAction != null && guardParryAction.action != null)
            return guardParryAction.action.IsPressed();

        if (!allowMouseRightButtonFallback)
            return false;

        Mouse mouse = Mouse.current;
        return mouse != null && mouse.rightButton.isPressed;
    }

    void PushAnimatorGuarding(bool guarding)
    {
        if (animator == null || _animatorIsGuardingHash == 0 || !animator.isActiveAndEnabled)
            return;
        animator.SetBool(_animatorIsGuardingHash, guarding);
    }

    void CacheAnimatorParams()
    {
        _hasParryTrigger = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        _parryTriggerHash = Animator.StringToHash(parryTriggerParam);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == _parryTriggerHash)
            {
                _hasParryTrigger = true;
                break;
            }
        }
    }

    void ApplyParryAnim()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasParryTrigger)
            return;
        if (animator.applyRootMotion)
            animator.applyRootMotion = false;
        animator.SetTrigger(_parryTriggerHash);
    }

    void HandleParrySuccess()
    {
        if (!IsParryModeEnabled())
            return;

        ApplyParryAnim();
        SpawnParryHitEffect();
    }

    void SpawnParryHitEffect()
    {
        if (parryHitEffectPrefab == null)
            return;

        Vector3 spawnPoint = transform.TransformPoint(parryHitEffectLocalOffset);
        Quaternion rotation = Quaternion.LookRotation(ResolveFlatFacingForward(), Vector3.up);
        GameObject effect = VfxPrefabUtility.Instantiate(parryHitEffectPrefab, spawnPoint, rotation);
        if (effect == null)
            return;

        if (parryHitEffectScale > 0f)
            effect.transform.localScale *= parryHitEffectScale;
        if (parryHitEffectLifetimeSeconds > 0f)
            Destroy(effect, parryHitEffectLifetimeSeconds);
    }

    bool ParryGuardHeldProvider() =>
        s_gateOwner != null && s_gateOwner.IsParryModeEnabled() && PlayerParryState.IsParryGuardHeld;

    float ParryGuardMoveSpeedProvider() =>
        s_gateOwner != null && s_gateOwner.IsParryModeEnabled() && PlayerParryState.IsParryGuardHeld
            ? s_gateOwner.moveSpeedMultiplierWhileGuarding
            : 1f;

    void EnableInputAction()
    {
        if (guardParryAction == null || guardParryAction.action == null)
            return;
        guardParryAction.action.Enable();
    }

    void DisableInputAction()
    {
        if (guardParryAction == null || guardParryAction.action == null)
            return;
        guardParryAction.action.Disable();
    }
}
