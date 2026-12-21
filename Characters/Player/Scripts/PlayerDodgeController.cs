using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// プレイヤー回避（Space キー / Player・Crouch アクション、ゲームパッド X）。hero_Avoid アニメ＋CharacterController.Move。
///
/// ここは<b>ただの回避</b>。吸収（＝ドレインホール／ディムデコイ）の判定は一切起動しない。
/// 吸収ウィンドウを開くのはスキル側（PlayerDrainHoleSkill / PlayerDimDecoySkill）の責務で、
/// このコントローラーは回避モーションの開始・終了を PlayerAbsorbState に伝えるだけ。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerAbsorbTimeSlowdown))]
[RequireComponent(typeof(PlayerAbsorbSuccessFeedback))]
[RequireComponent(typeof(PlayerAbsorbZone))]
[RequireComponent(typeof(PlayerAbsorbResolver))]
[DefaultExecutionOrder(65)]
public class PlayerDodgeController : MonoBehaviour
{
    [SerializeField] CharacterController characterController;
    [SerializeField] Animator animator;
    [SerializeField] Camera movementReferenceCamera;
    [SerializeField] InputActionReference dodgeAction;
    [SerializeField] PlayerLocomotionStamina locomotionStamina;

    [Header("回避")]
    [SerializeField, Min(0.08f)] float dodgeDurationSeconds = 0.32f;
    [SerializeField, Min(0.5f)] float dodgeDistanceMeters = 4f;
    [SerializeField, Min(0f)] float dodgeCooldownSeconds = 0.4f;
    [Tooltip("回避を始めた瞬間に鳴らす風切り音（ランダムに1つ）。空なら無音。")]
    [SerializeField] AudioClip[] dodgeSfxClips;
    [SerializeField, Range(0f, 1.5f)] float dodgeSfxVolume = 0.9f;
    [SerializeField, Range(0f, 0.3f)] float dodgeSfxPitchJitter = 0.06f;
    [SerializeField, Min(0f)] float dodgeRotationSpeedDegrees = 900f;
    [Tooltip("入力なしのとき後方へ（-forward）。")]
    [SerializeField] bool defaultDodgeBackward = true;
    [SerializeField] bool requireGrounded = true;

    [Header("回避移動")]
    [Tooltip("OFF: 回避で移動しない（その場でモーションだけ再生）。"
        + " 移動処理は残してあるので ON に戻せば元通り。")]
    [SerializeField] bool enableDodgeMovement = true;

    [Header("Animator")]
    [SerializeField] string dodgeTriggerParam = "Dodge";
    [Tooltip("回避終了後に戻す Locomotion ステート（PlayerAnimator の Idle Walk Run Blend 等）。")]
    [SerializeField] string locomotionBlendStateName = "Idle Walk Run Blend";
    [SerializeField, Min(0.02f)] float returnToLocomotionCrossFadeSeconds = 0.08f;

    static PlayerDodgeController s_instance;

    InputAction _resolvedDodgeAction;
    bool _dodging;
    Coroutine _routine;
    float _cooldownUntil;
    int _idDodgeTrigger;
    bool _hasDodgeTrigger;

    // 攻撃の後隙（判定窓が閉じたあと）からの回避キャンセル用。
    SimpleSwordAttack _sword;

    /// <summary>攻撃モーション中で、かつ後隙でもないとき true（＝回避を出せない）。</summary>
    bool AttackBlocksDodge =>
        OptionalPlayerCombatBridge.IsAttackMotionActive
        && !(_sword != null && _sword.CanCancelIntoDodge);

    public static bool IsDodging => s_instance != null && s_instance._dodging;
    public bool CanDodgeNow =>
        isActiveAndEnabled
        && PlayerInputModeState.AllowsCharacterMove
        && !_dodging
        && PlayerAbsorbState.PlayerClockTime >= _cooldownUntil
        && !PlayerKnockbackController.IsKnockbackLockActive
        && !PlayerGameplayGates.SkillLocomotionLockActive
        && !AttackBlocksDodge
        && !PlayerGameplayGates.StaffCasting
        && HasStaminaForDodge()
        && (!requireGrounded || IsGrounded());

    /// <summary>敵ヒットノックバック開始時に回避移動を打ち切る。</summary>
    public static void CancelActiveDodgeForExternalHitReaction()
    {
        if (s_instance == null || !s_instance._dodging)
            return;
        s_instance.CancelDodgeNow();
    }

    void CancelDodgeNow()
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        _dodging = false;
        PlayerAbsorbState.NotifyDodgeMotionEnded();
        ReturnAnimatorToLocomotionBlend();
    }

    void Awake()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (locomotionStamina == null)
            locomotionStamina = GetComponent<PlayerLocomotionStamina>();
        if (_sword == null)
            _sword = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);
        CacheAnimatorParams();
        ResolveDodgeAction();
        // 吸収ウィンドウの猶予と i-frame は「判定を起動する側」が持ち主。
        // ここ（ただの回避）では一切触らない。設定するのは PlayerDrainHoleSkill / PlayerDimDecoySkill。
    }

    void OnEnable()
    {
        s_instance = this;
        _resolvedDodgeAction?.Enable();
    }

    void OnDisable()
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        _dodging = false;
        if (s_instance == this)
            s_instance = null;
        PlayerAbsorbState.ClearForDisable();
        _resolvedDodgeAction?.Disable();
    }

    void Update()
    {
        if (!isActiveAndEnabled || _dodging)
            return;
        if (!PlayerInputModeState.AllowsCharacterMove)
            return;
        if (PlayerAbsorbState.PlayerClockTime < _cooldownUntil)
            return;
        if (PlayerKnockbackController.IsKnockbackLockActive)
            return;
        if (PlayerGameplayGates.SkillLocomotionLockActive)
            return;
        if (AttackBlocksDodge)
            return;
        if (requireGrounded && !IsGrounded())
            return;

        if (!WasDodgePressedThisFrame())
            return;

        RequestDodge(ResolveDodgeDirectionXZ());
    }

    /// <summary>
    /// ML-Agent やNPC用コントローラーから回避方向を指定して開始する。
    /// </summary>
    public bool RequestDodge(Vector3 directionXZ)
    {
        if (!CanDodgeNow)
            return false;

        directionXZ.y = 0f;
        if (directionXZ.sqrMagnitude < 1e-6f)
            return false;

        if (locomotionStamina != null && !locomotionStamina.TrySpendDodge())
            return false;

        // 攻撃の後隙からのキャンセル。スタミナを払えたあとにだけ攻撃を切る（払えなければ攻撃は続く）。
        if (_sword != null && OptionalPlayerCombatBridge.IsAttackMotionActive)
            _sword.CancelAttackForDodge();

        _cooldownUntil = PlayerAbsorbState.PlayerClockTime + dodgeCooldownSeconds;
        PlayDodgeSfx();
        _routine = StartCoroutine(DodgeRoutine(directionXZ.normalized));
        return true;
    }

    void PlayDodgeSfx()
    {
        if (dodgeSfxClips == null || dodgeSfxClips.Length == 0)
            return;
        AudioClip clip = dodgeSfxClips[Random.Range(0, dodgeSfxClips.Length)];
        float pitch = 1f + Random.Range(-dodgeSfxPitchJitter, dodgeSfxPitchJitter);
        GameSfx.Play2D(clip, dodgeSfxVolume, pitch, GameSfxBus.Sfx);
    }

    IEnumerator DodgeRoutine(Vector3 dirXZ)
    {
        _dodging = true;
        // 回避は吸収ボックスを取らない（＝ただの回避）。
        // 吸収ウィンドウの起動は PlayerDrainHoleSkill / PlayerDimDecoySkill 側で行う。
        ApplyAnimatorDodgeStart();
        FaceDodgeDirection(dirXZ);

        float duration = Mathf.Max(0.08f, dodgeDurationSeconds);
        float speed = dodgeDistanceMeters / duration;
        float end = PlayerAbsorbState.PlayerClockTime + duration;

        try
        {
            while (PlayerAbsorbState.PlayerClockTime < end)
            {
                // 死亡などで CharacterController が無効化されたら中断（inactive controller への Move を防ぐ）。
                if (characterController == null
                    || !characterController.enabled
                    || !characterController.gameObject.activeInHierarchy)
                    break;

                float dt = PlayerAbsorbState.PlayerMotionDeltaTime;
                if (dt > 0.0001f)
                {
                    FaceDodgeDirection(dirXZ);
                    if (enableDodgeMovement)
                    {
                        Vector3 step = dirXZ * (speed * dt);
                        step.y = -2f * dt;
                        characterController.Move(step);
                    }
                }

                yield return null;
            }
        }
        finally
        {
            ReturnAnimatorToLocomotionBlend();
            _dodging = false;
            _routine = null;
            PlayerAbsorbState.NotifyDodgeMotionEnded();
        }
    }

    void ReturnAnimatorToLocomotionBlend()
    {
        if (animator == null || !animator.isActiveAndEnabled
            || string.IsNullOrEmpty(locomotionBlendStateName))
            return;

        int layer = 0;
        int hash = Animator.StringToHash(locomotionBlendStateName);
        if (!animator.HasState(layer, hash))
            return;

        animator.CrossFadeInFixedTime(
            hash,
            Mathf.Max(0.02f, returnToLocomotionCrossFadeSeconds),
            layer);
    }

    void FaceDodgeDirection(Vector3 dirXZ)
    {
        if (dirXZ.sqrMagnitude < 1e-6f)
            return;
        Quaternion target = Quaternion.LookRotation(dirXZ, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            target,
            dodgeRotationSpeedDegrees * PlayerAbsorbState.PlayerMotionDeltaTime);
    }

    Vector3 ResolveDodgeDirectionXZ()
    {
        Vector2 input = ReadMoveInput();
        ResolveMovementCamera();

        Vector3 forward = Vector3.forward;
        Vector3 right = Vector3.right;
        if (movementReferenceCamera != null)
        {
            forward = movementReferenceCamera.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-6f)
                forward.Normalize();
            else
                forward = transform.forward;

            right = movementReferenceCamera.transform.right;
            right.y = 0f;
            if (right.sqrMagnitude > 1e-6f)
                right.Normalize();
            else
                right = transform.right;
        }
        else
        {
            forward = transform.forward;
            forward.y = 0f;
            forward.Normalize();
            right = transform.right;
            right.y = 0f;
            right.Normalize();
        }

        Vector3 dir;
        if (input.sqrMagnitude > 0.01f)
            dir = right * input.x + forward * input.y;
        else if (defaultDodgeBackward)
            dir = -forward;
        else
            dir = forward;

        dir.y = 0f;
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.zero;
    }

    static Vector2 ReadMoveInput()
    {
        InputAction moveAction = ProjectInputActions.Move;
        if (moveAction != null)
            return moveAction.ReadValue<Vector2>();

        return Vector2.zero;
    }

    void ResolveMovementCamera()
    {
        if (movementReferenceCamera != null)
            return;
        if (Camera.main != null)
        {
            movementReferenceCamera = Camera.main;
            return;
        }

        ThirdPersonFollowCamera follow = FindFirstObjectByType<ThirdPersonFollowCamera>();
        if (follow != null)
            movementReferenceCamera = follow.GetComponent<Camera>();
    }

    bool IsGrounded()
    {
        if (characterController == null)
            return false;
        if (characterController.isGrounded)
            return true;

        Bounds b = characterController.bounds;
        Vector3 origin = new Vector3(b.center.x, b.min.y + 0.02f, b.center.z);
        float rayLen = characterController.skinWidth + 0.2f;
        return Physics.Raycast(origin, Vector3.down, rayLen, ~0, QueryTriggerInteraction.Ignore);
    }

    bool WasDodgePressedThisFrame()
    {
        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Crouch))
            return true;

        if (_resolvedDodgeAction != null && _resolvedDodgeAction.WasPressedThisFrame())
            return true;

        return false;
    }

    void ResolveDodgeAction()
    {
        _resolvedDodgeAction = dodgeAction != null ? dodgeAction.action : null;
        if (_resolvedDodgeAction != null)
            return;

        _resolvedDodgeAction = ProjectInputActions.Crouch;
        if (_resolvedDodgeAction != null)
            return;

        if (InputSystem.actions == null)
            return;
        _resolvedDodgeAction = InputSystem.actions.FindAction("Player/Crouch", throwIfNotFound: false);
    }

    void ApplyAnimatorDodgeStart()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasDodgeTrigger)
            return;
        if (animator.applyRootMotion)
            animator.applyRootMotion = false;
        animator.SetTrigger(_idDodgeTrigger);
    }

    void CacheAnimatorParams()
    {
        _hasDodgeTrigger = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        _idDodgeTrigger = Animator.StringToHash(dodgeTriggerParam);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == _idDodgeTrigger)
            {
                _hasDodgeTrigger = true;
                break;
            }
        }
    }

    bool HasStaminaForDodge() =>
        locomotionStamina == null || locomotionStamina.HasStaminaForDodge;
}
