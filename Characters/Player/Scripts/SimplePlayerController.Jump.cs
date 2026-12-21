using UnityEngine;

/// <summary>
/// ジャンプ（2026-11-09 本人「回避はもう消そう。ジャンプは売れるアクションゲームには必須」）。
/// TwinTap の移動にはジャンプの処理（重力・着地・JumpStart/InAir/JumpLand のアニメ）が元から残っていて、
/// 入力だけが外されていた。ここから受付の時刻を立てるだけで、元の処理がそのまま跳ぶ。
/// 入力は <see cref="PlayerJumpInput"/>（回避だった Space / パッドの南ボタン）。
/// </summary>
public partial class SimplePlayerController
{
    [Header("走り出しの一歩（回避の代わり・2026-11-09）")]
    [Tooltip("Shift を押した瞬間、この秒数だけ走りがさらに速くなる（はじめが一番速く、だんだん普段の走りへ）")]
    [SerializeField, Min(0f)] float dashBurstSeconds = 0.22f;
    [Tooltip("押した瞬間の速さの倍率（Shift の走りに掛ける）")]
    [SerializeField, Min(1f)] float dashBurstSpeedMultiplier = 1.55f;
    float _dashBurstStartedAt = -999f;

    [Tooltip("踏み込み 1 回で払うスタミナ（2026-11-16 本人「最初の勢いがスタミナを全く使わないから連打が正解になる」）。足りなければ踏み込まず、普段の走りだけ。0 で前の動き（払わない）")]
    [Min(0f)] public float dashStepStaminaCost = 20f;

    void BeginDashBurst()
    {
        if (dashStepStaminaCost > 0f && locomotionStamina != null && !locomotionStamina.TrySpend(dashStepStaminaCost))
            return;   // 足りない: 踏み込みなし
        _dashBurstStartedAt = PlayerAbsorbState.PlayerClockTime;
    }

    [Header("ダッシュの踏み込み（2026-11-11 本人「押した瞬間はおもいっきり一歩踏み出す感じ」）")]
    [Tooltip("ON: Shift を押した瞬間、ぐっと一歩踏み込む（一番速い所をしばらく保ってから、普段の走りへ戻る）。OFF: 前の走り出し（dashBurst）")]
    public bool useDashStep = true;
    [Tooltip("踏み込みの長さ（秒）")]
    [Min(0.02f)] public float dashStepSeconds = 0.2f;
    [Tooltip("踏み込みの一番速い所の倍率（Shift の走りに掛ける）")]
    [Min(1f)] public float dashStepPeakMultiplier = 2.4f;
    [Tooltip("一番速い所を保つ割合（0〜1）。残りで普段の走りへなめらかに戻る")]
    [Range(0f, 0.9f)] public float dashStepHoldFraction = 0.35f;

    /// <summary>踏み込みの強さ 0〜1（体を前へ倒す・沈める演出用）。</summary>
    public float DashStep01
    {
        get
        {
            if (!useDashStep) return 0f;
            float t = (PlayerAbsorbState.PlayerClockTime - _dashBurstStartedAt) / Mathf.Max(0.02f, dashStepSeconds);
            if (t < 0f || t >= 1f) return 0f;
            if (t < dashStepHoldFraction) return 1f;
            float k = 1f - (t - dashStepHoldFraction) / Mathf.Max(0.01f, 1f - dashStepHoldFraction);
            return k * k * (3f - 2f * k);
        }
    }

    float DashBurstMultiplier()
    {
        if (useDashStep)
            return Mathf.Lerp(1f, dashStepPeakMultiplier, DashStep01);
        if (dashBurstSeconds <= 0f)
            return 1f;
        float t = (PlayerAbsorbState.PlayerClockTime - _dashBurstStartedAt) / dashBurstSeconds;
        if (t < 0f || t >= 1f)
            return 1f;
        // はじめが一番速く、なめらかに普段の走りへ戻る
        float k = 1f - t;
        return Mathf.Lerp(1f, dashBurstSpeedMultiplier, k * k);
    }

    /// <summary>走り出しの一歩の最中か（足元の砂ぼこりなど演出用）。</summary>
    public bool IsDashBursting => DashBurstMultiplier() > 1.01f;

    // ── 動きの手触り（2026-11-11 本人「プレイヤーの動きが硬い。フォトナとかは柔らかい」）──
    // 前は走り出し 0.07 秒・切り返しは一瞬で逆向き・ジャンプは押す長さに関係なく同じ高さ、で慣性がほぼ無かった。
    [Header("動きの手触り（2026-11-11）")]
    [Tooltip("ON: 地上の加速を「秒で最高速」にし、切り返しで少しすべる。OFF で前の動き。")]
    [SerializeField] bool softLocomotion = true;
    [Tooltip("止まった所から走りの速さまでの秒数")]
    [SerializeField, Min(0.02f)] float groundAccelSeconds = 0.15f;
    [Tooltip("走りの速さから止まるまでの秒数（手を離したとき）")]
    [SerializeField, Min(0.02f)] float groundStopSeconds = 0.2f;
    [Tooltip("逆向きに入れたときのブレーキ（m/秒²）。止まってから反対へ走り出す＝少しすべる")]
    [SerializeField, Min(1f)] float reverseBrakeDecel = 34f;
    [Tooltip("ON: ジャンプを途中で離すと低く、落ちるときは速く、頂点で少し浮く")]
    [SerializeField] bool variableJump = true;
    [Tooltip("上がっている途中で離したとき、上向きの速さに掛ける数（小さいほど低いジャンプ）")]
    [SerializeField, Range(0.1f, 1f)] float jumpReleaseCut = 0.45f;
    [Tooltip("落ちるときの重力の倍率")]
    [SerializeField, Min(1f)] float fallGravityMultiplier = 1.6f;
    [Tooltip("頂点付近（縦の速さがこれより小さい間）で押し続けていると、少し浮く")]
    [SerializeField, Min(0f)] float apexHangSpeed = 1.3f;
    [SerializeField, Range(0.2f, 1f)] float apexHangGravityScale = 0.6f;
    bool _jumpCutArmed;
    /// <summary>確認用: 移動の入力とジャンプを押しているかを、キーの代わりに入れる（Claude の計測。普段は使わない）。</summary>
    public static bool DebugMoveInputActive;
    public static Vector2 DebugMoveInput;
    public static int DebugSprintHeld = -1;   // -1: キーを読む / 0: 離している / 1: 押している（確認用）
    bool _debugSprintPrev;
    public static int DebugJumpHeld = -1;   // -1: キーを読む / 0: 離している / 1: 押している

    Vector3 SoftGroundVelocity(Vector3 current, Vector3 target, float dt)
    {
        float accel = moveSpeed / Mathf.Max(0.02f, groundAccelSeconds);
        current.y = 0f; target.y = 0f;
        float cs = current.magnitude, ts = target.magnitude;
        if (cs > 1f && ts > 0.1f && Vector3.Dot(current / cs, target / ts) < -0.2f)
            return Vector3.MoveTowards(current, Vector3.zero, reverseBrakeDecel * dt);   // 逆向き: まず止まる（すべる）
        // 遅くなる方向（走り→歩き・斜めに曲がる）は少し速めに合わせる
        float rate = ts >= cs ? accel : accel * 1.5f;
        return Vector3.MoveTowards(current, target, rate * dt);
    }

    float SoftStopDeceleration()
    {
        if (!softLocomotion) return Mathf.Max(0f, deceleration);
        return moveSpeed / Mathf.Max(0.02f, groundStopSeconds);
    }

    float JumpFeelGravityScale(bool grounded, bool jumpedThisFrame)
    {
        if (grounded && !jumpedThisFrame) { _jumpCutArmed = false; return 1f; }
        if (!variableJump || jumpedThisFrame) return 1f;
        if (OptionalPlayerCombatBridge.IsPlungeAttackActive || MagicStakeGrapple.IsPulling) return 1f;
        bool held = DebugJumpHeld >= 0 ? DebugJumpHeld == 1 : ProjectInputActions.IsPressed(ProjectInputActions.Crouch);
        // 上がっている途中で離した: 一度だけ上向きの速さを削る（短く押すと低いジャンプ）
        if (_jumpCutArmed && verticalVelocity > 0f && !held)
        {
            verticalVelocity *= jumpReleaseCut;
            _jumpCutArmed = false;
        }
        if (verticalVelocity <= 0f) _jumpCutArmed = false;
        if (held && Mathf.Abs(verticalVelocity) < apexHangSpeed && jumpedSinceLastGrounded) return apexHangGravityScale;
        if (verticalVelocity < 0f) return fallGravityMultiplier;
        return 1f;
    }

    /// <summary>ジャンプを頼む。少しの先行入力つき（着地の直前に押しても跳べる）。</summary>
    public void RequestJump()
    {
        jumpPressedUntil = PlayerAbsorbState.PlayerClockTime + Mathf.Max(0.02f, jumpInputBufferSeconds);
    }

    /// <summary>重力の強さ（正の値。縁のぼりの見積もり用）。</summary>
    public float GravityMagnitude => Mathf.Abs(gravity);

    /// <summary>今、空中か（ジャンプ・落下中）。</summary>
    public bool IsAirborne => characterController != null && !characterController.isGrounded && !IsGroundedForJump();

    /// <summary>外から縦の速さを足す（杭に引かれて着いたときの跳ね上がりなど）。</summary>
    public void AddVerticalVelocity(float v)
    {
        verticalVelocity = Mathf.Max(verticalVelocity, 0f) + v;
        jumpedSinceLastGrounded = true;
    }

    /// <summary>外から縦の速さを決める（杭で引かれている間は 0 にする）。</summary>
    public void SetVerticalVelocity(float v) => verticalVelocity = v;

    /// <summary>杭に引かれて着いた瞬間: 水平の勢いと跳ね上がりを渡して、そのまま空中の動きに戻す。
    /// 2026-11-10: 着いたらジャンプが 1 回戻る（空中でもう一度跳べる。続けて飛び移れるように）。</summary>
    public void LaunchAfterPull(Vector3 horizontal, float up)
    {
        horizontal.y = 0f;
        horizontalVelocity = horizontal;
        _airborneMomentumSpeed = horizontal.magnitude;
        verticalVelocity = up;
        jumpedSinceLastGrounded = true;
        GrantAirJump();
    }

    // ── 空中でもう一度跳べる回数（杭・回復の結晶で戻る。着地で 0 に）2026-11-10 ──
    int _airJumpCharges;
    /// <summary>空中のジャンプが残っているか（見た目の合図用）。</summary>
    public bool HasAirJump => _airJumpCharges > 0;
    /// <summary>空中のジャンプを 1 回戻す（何回もらっても 1 回まで）。</summary>
    public void GrantAirJump()
    {
        _airJumpCharges = 1;
        jumpCooldownTimer = 0f;
    }
    /// <summary>空中のジャンプを使った瞬間（音・光の合図用）。</summary>
    public static event System.Action<SimplePlayerController> AirJumpUsed;
    bool TryConsumeAirJump()
    {
        if (_airJumpCharges <= 0) return false;
        _airJumpCharges--;
        AirJumpUsed?.Invoke(this);
        return true;
    }

    /// <summary>縁をよじ登り終えた: 勢いを消して立たせる（PlayerLedgeMantle）。</summary>
    public void StopAfterMantle()
    {
        horizontalVelocity = Vector3.zero;
        _airborneMomentumSpeed = 0f;
        verticalVelocity = -2f;
    }
    void ClearAirJumpOnLand() => _airJumpCharges = 0;
}
