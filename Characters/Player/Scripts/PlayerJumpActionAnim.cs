using UnityEngine;

/// <summary>
/// ジャンプまわりのアニメを流す（2026-11-10 本人「縁を掴む時にモーションないし、投げる時もモーションがないし、ちゃんと持ってもいない」）。
/// クリップは Editor/Animation/JumpActionClipBuilder.cs で作る（hero_mantle / hero_airJump / hero_stakePull / hero_stakeHold / hero_stakeThrow）。
///   ・縁のぼり … 土台の層の Mantle（PlayerLedgeMantle が呼ぶ。手は実行時に縁へ IK で合わせる）
///   ・空中ジャンプ … ふつうのジャンプと同じ JumpStart → InAir（前宙の AirJump は本人判断で使わない）
///   ・杭に引っ張られる … 土台の層の StakePull（終わったら InAir か歩き・走りへ）
///   ・杭を構える … 層 StakeHold（右腕だけ。槍投げの構えで握る）
///   ・杭を投げる … 層 StakeThrow（上半身。振り抜いて構えへ戻る）
/// 土台の層でこれらが流れている間（タグ JumpAction）は、PlayerJumpPose の空中・引っ張りの姿勢を止める（<see cref="ClipActive"/>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerJumpActionAnim : MonoBehaviour
{
    public static bool ClipActive { get; private set; }

    static readonly int TagJumpAction = Animator.StringToHash("JumpAction");
    static readonly int HashStakeHold = Animator.StringToHash("StakeHold");

    [SerializeField] float throwSeconds = 0.42f;

    Animator _an;
    SimplePlayerController _move;
    int _holdLayer = -1, _throwLayer = -1;
    float _holdW, _throwW, _throwUntil = -1f;
    bool _wasPull, _airJumpPending;

    void Awake()
    {
        _an = GetComponentInChildren<Animator>();
        _move = GetComponent<SimplePlayerController>();
        if (_an != null)
        {
            _holdLayer = _an.GetLayerIndex("StakeHold");
            _throwLayer = _an.GetLayerIndex("StakeThrow");
        }
    }

    void OnEnable() => SimplePlayerController.AirJumpUsed += OnAirJump;

    void OnDisable()
    {
        SimplePlayerController.AirJumpUsed -= OnAirJump;
        ClipActive = false;
    }

    void OnAirJump(SimplePlayerController who)
    {
        if (who != null && who.transform == transform)
            _airJumpPending = true;
    }

    bool HasState(int layer, string name) => _an != null && _an.HasState(layer, Animator.StringToHash(name));

    /// <summary>杭を投げた瞬間（PlayerHeldStakeVisual.NotifyThrown）。</summary>
    public void PlayThrow()
    {
        if (_an == null || _throwLayer < 0)
            return;
        _an.CrossFadeInFixedTime("StakeThrow", 0.02f, _throwLayer, 0f);
        _throwUntil = Time.time + throwSeconds;
        _throwW = 1f;
        _an.SetLayerWeight(_throwLayer, 1f);
    }

    /// <summary>縁のぼりの開始（PlayerLedgeMantle）。</summary>
    public void PlayMantle()
    {
        if (_an == null || !HasState(0, "Mantle"))
            return;
        _an.ResetTrigger("Jump");
        _an.CrossFadeInFixedTime("Mantle", 0.04f, 0, 0f);
    }

    void Update()
    {
        if (_an == null)
            return;
        float dt = Time.deltaTime;

        bool pull = MagicStakeGrapple.IsPulling;
        if (pull && !_wasPull && HasState(0, "StakePull"))
            _an.CrossFadeInFixedTime("StakePull", 0.08f, 0);
        if (!pull && _wasPull && !PlayerLedgeMantle.IsMantling)
        {
            bool air = _move != null && _move.IsAirborne;
            if (air) { if (!_airJumpPending) _an.CrossFadeInFixedTime("InAir", 0.15f, 0); }
            else _an.CrossFadeInFixedTime("Idle Walk Run Blend", 0.12f, 0);
        }
        _wasPull = pull;

        if (_airJumpPending)
        {
            _airJumpPending = false;
            // 空中ジャンプはふつうのジャンプと同じ動き（09:37 本人「回転するのはおかしい。普通にジャンプでよくない？」。前宙 AirJump は使わない）
            if (HasState(0, "JumpStart") && !pull)
            {
                _an.ResetTrigger("Jump");
                _an.CrossFadeInFixedTime("JumpStart", 0.05f, 0, 0f);
            }
        }

        // 構え（右腕）
        if (_holdLayer >= 0)
        {
            float want = PlayerHeldStakeVisual.IsAiming && !pull ? 1f : 0f;   // 押している間だけ振りかぶる（2026-11-10）
            _holdW = Mathf.MoveTowards(_holdW, want, dt * (want > _holdW ? 10f : 6f));
            if (want > 0f && _an.GetCurrentAnimatorStateInfo(_holdLayer).shortNameHash != HashStakeHold)
                _an.Play(HashStakeHold, _holdLayer, 0f);
            _an.SetLayerWeight(_holdLayer, _holdW);
        }
        // 投げ（上半身）
        if (_throwLayer >= 0)
        {
            float want = Time.time < _throwUntil ? 1f : 0f;
            _throwW = Mathf.MoveTowards(_throwW, want, dt * 7f);
            _an.SetLayerWeight(_throwLayer, _throwW);
        }

        var cur = _an.GetCurrentAnimatorStateInfo(0);
        ClipActive = cur.tagHash == TagJumpAction
                     || (_an.IsInTransition(0) && _an.GetNextAnimatorStateInfo(0).tagHash == TagJumpAction);
    }
}
