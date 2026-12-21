using UnityEngine;

/// <summary>
/// ジャンプの入力と音（2026-11-09）。回避だったボタン（Player/Crouch = Space / パッドの南ボタン）で跳ぶ。
/// 回避（<see cref="PlayerDodgeController"/>）は外した。跳んだ瞬間と着地に短い音を鳴らす。
/// 音は Resources/MagicStake/PlayerJumpSfx（無ければ鳴らさない）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerJumpInput : MonoBehaviour
{
    SimplePlayerController _move;
    CharacterController _cc;
    bool _wasGrounded = true;
    float _airSince;
    float _prevY;
    PlayerJumpSfx _sfx;
    CharacterFootsteps _steps;
    float _secondStepAt = -1f;

    void Awake()
    {
        _move = GetComponent<SimplePlayerController>();
        _cc = GetComponent<CharacterController>();
        _sfx = Resources.Load<PlayerJumpSfx>("MagicStake/PlayerJumpSfx");
        _steps = GetComponentInChildren<CharacterFootsteps>();
        _prevY = transform.position.y;
        if (GetComponent<PlayerLedgeMantle>() == null) gameObject.AddComponent<PlayerLedgeMantle>();   // 縁のぼり（2026-11-10）
        if (GetComponent<PlayerAirAimSlowmo>() == null) gameObject.AddComponent<PlayerAirAimSlowmo>();   // 空中で杭を構えるとスロー（2026-11-10）
        if (GetComponent<PlayerJumpActionAnim>() == null) gameObject.AddComponent<PlayerJumpActionAnim>();   // 縁のぼり・前宙・投げのアニメ（2026-11-10）
    }

    void Update()
    {
        if (_move != null && PlayerInputModeState.AllowsCharacterMove
            && ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Crouch))
            _move.RequestJump();
    }

    void LateUpdate()
    {
        if (_cc == null)
            return;
        bool grounded = _cc.isGrounded;
        float y = transform.position.y;
        float vy = (y - _prevY) / Mathf.Max(Time.deltaTime, 1e-4f);
        _prevY = y;

        if (_wasGrounded && !grounded)
        {
            _airSince = Time.time;
            // 上へ動き出した＝跳んだ（段差から落ちただけでは鳴らさない）
            if (vy > 2f && !MagicStakeGrapple.IsPulling)
            {
                if (_sfx != null && _sfx.jumpClip != null)
                    CombatOneShotAudio.PlayAtPoint(_sfx.jumpClip, transform.position + Vector3.up * 0.3f, _sfx.jumpVolume, 0.95f, 1.08f, emitWorldSound: false);
            }
        }
        else if (!_wasGrounded && grounded && Time.time - _airSince > 0.25f)
        {
            if (_sfx != null && _sfx.landClip != null)
                CombatOneShotAudio.PlayAtPoint(_sfx.landClip, transform.position, _sfx.landVolume, 0.92f, 1.05f, emitWorldSound: false);
            // 長く飛んでいたら、足元に小さな砂ぼこり（床の種類で変わる。落下攻撃の着地と同じ仕組みの弱い版）
            if (Time.time - _airSince > 0.45f
                && Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground, 1.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                SurfaceImpactSystem.TryPlayBraceAtHit(ground, SurfaceImpactStrength.Light, transform.root);
            // 足音（床の種類で変わる）を 2 歩ぶん重ねて「両足で着いた」に聞かせる
            if (_steps != null)
            {
                _steps.PlayFootstep(1.25f);
                _secondStepAt = Time.time + 0.06f;
            }
        }
        if (_secondStepAt > 0f && Time.time >= _secondStepAt)
        {
            _secondStepAt = -1f;
            if (_steps != null) _steps.PlayFootstep(0.9f);
        }
        _wasGrounded = grounded;
    }
}
