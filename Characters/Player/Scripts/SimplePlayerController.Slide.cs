using UnityEngine;

/// <summary>
/// スライディングと、着地ジャンプで速さを保つ（2026-11-11 本人「フォトナとかは柔らかいし、ギリジャンプとかキャラコンで上手いってなる」→ 案 B）。
///
/// ・走っている間に Slide（左Ctrl / パッドの右スティック押し込み）を押すと、今の速さより少し速く滑り出す。
///   押している間は滑り続け、平らな所ではだんだん遅くなる。下り坂では加速する。離すか遅くなると立つ。
/// ・滑っている間にジャンプすると、滑りの速さ×slideJumpBoost のまま跳ぶ（滑りジャンプ）。
/// ・着地した直後 landCarrySeconds の間は、空中の速さを地面でも保つ。この間にジャンプすると速さを失わずに跳べる（着地ジャンプ）。
/// ・滑っている間は当たり（CharacterController）を低くする。頭の上が塞がっていると立てない（低い隙間をくぐれる）。
///
/// 見た目: 滑り専用のアニメがまだ無いので、足を止めた絵＋体を後ろへ倒す（PlayerProceduralBodyMotion）で仮に見せている。
/// 呼び出し: SimplePlayerController.cs の移動の最後（TickSlideAndCarry）と着地の瞬間（OnLandedForCarry）。
/// </summary>
public partial class SimplePlayerController
{
    [Header("スライディング（2026-11-11）")]
    [Tooltip("ON: 走っている間に Slide キーで滑る")]
    public bool enableSlide = true;
    [Tooltip("この速さ（m/秒）以上で走っている時だけ滑り出せる")]
    [Min(0f)] public float slideMinStartSpeed = 4.0f;
    [Tooltip("滑り出しの速さ = 今の速さ × この倍率（少なくとも slideStartMinSpeed）")]
    [Min(1f)] public float slideStartBoost = 1.25f;
    [Tooltip("滑り出しの速さの下限（m/秒）")]
    [Min(0f)] public float slideStartMinSpeed = 9.5f;
    [Tooltip("平らな所での減り方（m/秒²）")]
    [Min(0f)] public float slideFriction = 4.5f;
    [Tooltip("下り坂で速くなる強さ（重力×坂の傾き×この値）")]
    [Min(0f)] public float slideSlopeAccel = 1.0f;
    [Tooltip("滑りの速さの上限（m/秒）")]
    [Min(1f)] public float slideMaxSpeed = 16f;
    [Tooltip("これより遅くなったら立つ（m/秒）")]
    [Min(0f)] public float slideEndSpeed = 2.6f;
    [Tooltip("平らな所で滑り続けられる秒数（下り坂では伸びる）")]
    [Min(0.1f)] public float slideMaxSeconds = 1.2f;
    [Tooltip("滑りながら向きを変えられる速さ（度/秒）")]
    [Min(0f)] public float slideSteerDegreesPerSecond = 110f;
    [Tooltip("滑っている間の当たりの高さ（m）")]
    [Min(0.4f)] public float slideCapsuleHeight = 0.9f;
    [Tooltip("滑っている間の段差の乗り越え（m）。大きいと低い棒の下をくぐれない")]
    [Min(0f)] public float slideStepOffset = 0.15f;
    [Tooltip("滑りジャンプの速さ = 滑りの速さ × この倍率")]
    [Min(1f)] public float slideJumpBoost = 1.1f;
    [Tooltip("坂の継ぎ目などで一瞬浮いても滑り続ける秒数")]
    [Min(0f)] public float slideAirGraceSeconds = 0.18f;
    [Tooltip("滑り終わってから次に滑れるまで（秒）")]
    [Min(0f)] public float slideCooldownSeconds = 0.3f;

    [Header("着地ジャンプで速さを保つ（2026-11-11）")]
    [Tooltip("着地してからこの秒数は空中の速さを地面でも保つ。この間に跳ぶと速さを失わない。0 で切る")]
    [Min(0f)] public float landCarrySeconds = 0.15f;

    /// <summary>確認用: -1 でキーを読む / 0 離している / 1 押している（Claude の計測）。</summary>
    public static int DebugSlideHeld = -1;

    bool _sliding;
    Vector3 _slideDir;
    float _slideSpeed;
    float _slideStartedAt;
    float _slideCooldownUntil;
    float _slideFlatTime;
    bool _slideDebugPrev;
    float _slideAirTime;
    float _capsuleHeightBefore;
    float _stepOffsetBefore;
    Vector3 _capsuleCenterBefore;
    float _slidePose01;
    float _landCarrySpeed;
    float _landCarryUntil = -999f;

    /// <summary>滑っている最中か。</summary>
    public bool IsSliding => _sliding;

    /// <summary>滑りの姿勢 0〜1（体を倒す演出用。なめらかに出入りする）。</summary>
    public float SlidePose01 => _slidePose01;

    bool SlideHeld()
    {
        if (DebugSlideHeld >= 0) return DebugSlideHeld == 1;
        return ProjectInputActions.IsPressed(ProjectInputActions.Slide);
    }

    bool SlidePressedThisFrame()
    {
        if (DebugSlideHeld >= 0)
        {
            bool edge = DebugSlideHeld == 1 && !_slideDebugPrev;
            _slideDebugPrev = DebugSlideHeld == 1;
            return edge;
        }
        return ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Slide);
    }

    /// <summary>着地した瞬間（SimplePlayerController.cs から）。空中の横の速さを覚えておく。</summary>
    void OnLandedForCarry()
    {
        if (landCarrySeconds <= 0f || _sliding) return;
        Vector3 flat = horizontalVelocity; flat.y = 0f;
        _landCarrySpeed = flat.magnitude;
        _landCarryUntil = Time.time + landCarrySeconds;
    }

    /// <summary>
    /// 移動の計算の最後（重力の前）に呼ぶ。滑り・着地の速さを horizontalVelocity に上書きする。
    /// </summary>
    void TickSlideAndCarry(bool grounded, bool jumpedThisFrame, Vector3 moveDir, float dt)
    {
        _slidePose01 = Mathf.MoveTowards(_slidePose01, _sliding ? 1f : 0f, dt / 0.12f);
        bool pressed = SlidePressedThisFrame();

        if (_sliding)
        {
            TickSliding(grounded, jumpedThisFrame, moveDir, dt);
            return;
        }

        Vector3 flat = horizontalVelocity; flat.y = 0f;
        float speed = flat.magnitude;

        // 滑り出し
        if (enableSlide && pressed && grounded && !jumpedThisFrame && Time.time >= _slideCooldownUntil
            && speed >= slideMinStartSpeed && !PlayerLedgeMantle.IsMantling
            && PlayerInputModeState.AllowsCharacterMove && !OptionalPlayerCombatBridge.IsAttackMotionActive)
        {
            BeginSlide(flat / Mathf.Max(0.001f, speed), Mathf.Max(speed * slideStartBoost, slideStartMinSpeed));
            return;
        }

        // 着地直後は速さを保つ（この間に跳べば速さが残る）
        if (grounded && Time.time < _landCarryUntil && _landCarrySpeed > speed && moveDir.sqrMagnitude > 0.01f)
        {
            Vector3 dir = speed > 0.1f ? flat / speed : moveDir.normalized;
            horizontalVelocity = dir * _landCarrySpeed;
            if (jumpedThisFrame)
                _airborneMomentumSpeed = Mathf.Max(_airborneMomentumSpeed, _landCarrySpeed * jumpHorizontalMomentumRetain);
        }
    }

    void BeginSlide(Vector3 dir, float speed)
    {
        _sliding = true;
        _slideDir = dir;
        _slideSpeed = Mathf.Min(speed, slideMaxSpeed);
        _slideStartedAt = Time.time;
        _slideFlatTime = 0f;
        _slideAirTime = 0f;
        if (characterController != null)
        {
            _capsuleHeightBefore = characterController.height;
            _capsuleCenterBefore = characterController.center;
            float h = Mathf.Min(slideCapsuleHeight, _capsuleHeightBefore);
            float bottom = _capsuleCenterBefore.y - _capsuleHeightBefore * 0.5f;
            characterController.height = h;
            characterController.center = new Vector3(_capsuleCenterBefore.x, bottom + h * 0.5f, _capsuleCenterBefore.z);
            // CharacterController は動くたびに一度 stepOffset だけ持ち上げてから進むので、低い棒の下では頭がぶつかって止まる（計測で確認）。滑りの間は小さくする
            _stepOffsetBefore = characterController.stepOffset;
            characterController.stepOffset = Mathf.Min(_stepOffsetBefore, slideStepOffset);
        }
        horizontalVelocity = _slideDir * _slideSpeed;
    }

    void TickSliding(bool grounded, bool jumpedThisFrame, Vector3 moveDir, float dt)
    {
        // 滑りジャンプ: 滑りの速さのまま跳ぶ
        if (jumpedThisFrame)
        {
            float s = Mathf.Min(_slideSpeed * slideJumpBoost, slideMaxSpeed);
            horizontalVelocity = _slideDir * s;
            _airborneMomentumSpeed = Mathf.Max(_airborneMomentumSpeed, s);
            EndSlide(force: true);
            return;
        }
        // 縁から滑り落ちた: 勢いを残して空中へ。坂の継ぎ目などで一瞬浮くだけなら滑り続ける（2026-11-11 計測: 坂の下で 0.1 秒浮いて滑りが切れていた）
        _slideAirTime = grounded ? 0f : _slideAirTime + dt;
        if (!grounded && _slideAirTime < slideAirGraceSeconds)
        {
            horizontalVelocity = _slideDir * _slideSpeed;
            return;
        }
        if (!grounded)
        {
            horizontalVelocity = _slideDir * _slideSpeed;
            _airborneMomentumSpeed = Mathf.Max(_airborneMomentumSpeed, _slideSpeed * jumpHorizontalMomentumRetain);
            EndSlide(force: true);
            return;
        }

        // 坂: 下りなら速く、上りなら遅く
        float slopeAccel = 0f;
        if (Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out RaycastHit hit, 1.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, hit.normal);
            downhill.y = 0f;
            float sin = Mathf.Sqrt(Mathf.Max(0f, 1f - hit.normal.y * hit.normal.y));
            if (downhill.sqrMagnitude > 1e-6f)
                slopeAccel = GravityMagnitude * sin * Vector3.Dot(_slideDir, downhill.normalized) * slideSlopeAccel;
        }
        bool downhillNow = slopeAccel > slideFriction * 0.5f;
        if (!downhillNow) _slideFlatTime += dt;

        _slideSpeed = Mathf.Clamp(_slideSpeed + (slopeAccel - slideFriction) * dt, 0f, slideMaxSpeed);

        // 少しだけ曲がれる
        if (moveDir.sqrMagnitude > 0.01f && slideSteerDegreesPerSecond > 0f)
        {
            Vector3 want = moveDir; want.y = 0f;
            if (want.sqrMagnitude > 1e-4f)
                _slideDir = Vector3.RotateTowards(_slideDir, want.normalized, slideSteerDegreesPerSecond * Mathf.Deg2Rad * dt, 0f);
        }

        bool wantsStand = !SlideHeld() || _slideSpeed < slideEndSpeed || _slideFlatTime > slideMaxSeconds;
        if (wantsStand && !EndSlide(force: false))
            _slideSpeed = Mathf.Max(_slideSpeed, slideEndSpeed);   // 頭の上が塞がっている: ゆっくり滑り続けて抜ける

        if (_sliding)
        {
            horizontalVelocity = _slideDir * _slideSpeed;
            transform.rotation = Quaternion.LookRotation(_slideDir, Vector3.up);
        }
    }

    /// <summary>立つ。force=false のときは頭の上が空いている時だけ（立てたら true）。</summary>
    bool EndSlide(bool force)
    {
        if (!_sliding) return true;
        if (characterController != null)
        {
            if (!force)
            {
                float r = characterController.radius;
                float bottom = _capsuleCenterBefore.y - _capsuleHeightBefore * 0.5f;
                Vector3 feet = transform.position + Vector3.up * bottom;
                Vector3 a = feet + Vector3.up * (r + 0.05f);
                Vector3 b = feet + Vector3.up * (_capsuleHeightBefore - r);
                foreach (Collider c in Physics.OverlapCapsule(a, b, r * 0.92f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (c != null && !c.transform.IsChildOf(transform))
                        return false;   // 自分以外の何かが頭の上にある
                }
            }
            characterController.height = _capsuleHeightBefore;
            characterController.center = _capsuleCenterBefore;
            characterController.stepOffset = _stepOffsetBefore;
        }
        _sliding = false;
        _slideCooldownUntil = Time.time + slideCooldownSeconds;
        return true;
    }
}
