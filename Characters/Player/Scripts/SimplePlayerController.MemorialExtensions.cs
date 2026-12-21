using UnityEngine;

/// <summary>
/// TwinTap の SimplePlayerController 拡張。
/// 壁など静的環境へのめり込みを抑え、敵固体との押し返しも行う。
/// </summary>
public partial class SimplePlayerController
{
    [Header("走行 VFX")]
    [SerializeField, Range(0.1f, 2f)] float runningEffectScale = 0.5f;

    float MotionDeltaTime => PlayerAbsorbState.PlayerMotionDeltaTime;

    float savedStepOffsetBeforeGroundedAttack = -1f;
    bool _groundedAttackLocomotionLockedPrevFrame;

    [Header("段差")]
    [Tooltip("小さな段差を乗り越える CharacterController.stepOffset。攻撃中は 0 に落として敵への乗り上げを防ぐ。")]
    [SerializeField, Min(0f)] float terrainStepOffset = 0.55f;

    [Header("壁押し出し")]
    [Tooltip("壁 Sweep 半径 = CC.radius + この余白。CC 本体は細いまま、壁判定だけ太くする（原神型 B）。")]
    [SerializeField, Min(0f)] float wallCollisionRadiusMargin = 0.11f;
    [SerializeField, Min(0f)] float wallProbePadding = 0.04f;
    [SerializeField, Min(1)] int wallDepenetrationIterations = 2;
    [SerializeField] LayerMask wallCollisionLayers;

    static readonly Collider[] WallOverlapBuffer = new Collider[12];
    static readonly RaycastHit[] WallCastHits = new RaycastHit[8];

    void AwakeWallCollision()
    {
        if (wallCollisionLayers.value != 0)
            return;

        wallCollisionLayers = Physics.DefaultRaycastLayers;
        if (CombatBodyTypeLayers.IsDefined)
            wallCollisionLayers &= ~CombatBodyTypeLayers.MaskOnly;
    }

    // ───────────────────────────────────────────────────
    //  外部から呼ばれる公開 API
    // ───────────────────────────────────────────────────

    public void ApplyMoveSpeedFromUnitStats(float unitMoveSpeed) =>
        moveSpeed = Mathf.Max(0.1f, unitMoveSpeed);

    public void ResetGroundContactStateForSpawn()
    {
        lastGroundedTime = PlayerAbsorbState.PlayerClockTime;
        jumpedSinceLastGrounded = false;
        jumpCooldownTimer = 0f;
        jumpPressedUntil = -999f;
        verticalVelocity = -2f;
        horizontalVelocity = Vector3.zero;
        smoothedMoveInput = Vector2.zero;
        moveInputVelocity = Vector2.zero;
        wasGroundedPreviousFrame = true;
        IsGroundedNow = true;
        airborneTime = 0f;
        hadRealFallSinceLastGrounded = false;
        minVerticalVelocityWhileAir = 0f;
        _plungeDownwardSpeedTarget = 0f;
        _locomotionRunning = false;
        _runSpeedBlend = 1f;
        _boostSpeedBlend = 0f;
        _airborneMomentumSpeed = 0f;
        _locomotionTowardCameraBlend = 0f;
        footstepTimer = 0f;
        EnsureCapsuleBottomAtPivotForStepClimb();
        RestoreStepOffsetAfterGroundedAttack();
        ApplyTerrainStepOffsetIfNeeded();
        AwakeWallCollision();
    }

    float _plungeDownwardSpeedTarget;
    bool _plungeHomingActive;
    Vector3 _plungeHomingDirection;
    float _plungeHomingAccel;
    float _plungeHomingMaxBonusSpeed;

    public void SetPlungeDownwardSpeedTarget(float speedMetersPerSecond) =>
        _plungeDownwardSpeedTarget = Mathf.Max(0f, speedMetersPerSecond);

    public void ClearPlungeDownwardSpeedTarget() =>
        _plungeDownwardSpeedTarget = 0f;

    public void SetPlungeHoming(Vector3 flatDirection, float accel, float maxBonusSpeed)
    {
        flatDirection.y = 0f;
        if (flatDirection.sqrMagnitude < 1e-6f || accel <= 0f)
        {
            ClearPlungeHoming();
            return;
        }

        _plungeHomingActive = true;
        _plungeHomingDirection = flatDirection.normalized;
        _plungeHomingAccel = accel;
        _plungeHomingMaxBonusSpeed = Mathf.Max(0f, maxBonusSpeed);
    }

    public void ClearPlungeHoming()
    {
        _plungeHomingActive = false;
        _plungeHomingDirection = Vector3.zero;
        _plungeHomingAccel = 0f;
        _plungeHomingMaxBonusSpeed = 0f;
    }

    public void ApplyPlungeHomingHorizontal(ref Vector3 horizontalVel, float deltaTime)
    {
        if (!_plungeHomingActive || deltaTime <= 0f)
            return;

        horizontalVel += _plungeHomingDirection * (_plungeHomingAccel * deltaTime);

        Vector3 flat = horizontalVel;
        flat.y = 0f;
        float baseSpeed = Mathf.Max(_airborneMomentumSpeed, moveSpeed * 0.35f);
        float maxSpeed = baseSpeed + _plungeHomingMaxBonusSpeed;
        if (flat.sqrMagnitude > maxSpeed * maxSpeed)
            horizontalVel = flat.normalized * maxSpeed;
    }

    public bool IsAirborneForPlungeAttack()
    {
        if (jumpedSinceLastGrounded)
            return true;
        if (!IsGroundedNow)
            return true;
        return verticalVelocity > 0.05f;
    }

    /// <summary>
    /// 落下攻撃の着地判定。敵カプセル上の疑似接地は着地にしない（途中打ち切り→InAir を防ぐ）。
    /// </summary>
    public bool IsGroundedForPlungeLanding()
    {
        if (!IsGroundedNow || characterController == null)
            return false;

        if (IsGroundedOnValidFloor())
            return true;

        // 斜面などで床プローブが外れても、敵に乗っていなければ CC 接地を認める
        return characterController.isGrounded && !IsHorizontallyOverlappingEnemySolidBody();
    }

    public float GetJumpLaunchSpeed() =>
        Mathf.Sqrt(Mathf.Max(0.01f, jumpHeight) * -2f * gravity);

    public void ApplyPlungeBounceVelocity(
        float upwardSpeed,
        float horizontalRetain,
        Vector3 awayFromWorldPos,
        float awaySpeed)
    {
        _plungeDownwardSpeedTarget = 0f;
        ClearPlungeHoming();
        verticalVelocity = upwardSpeed;
        Vector3 flat = horizontalVelocity;
        flat.y = 0f;
        horizontalVelocity = flat * Mathf.Clamp01(horizontalRetain);

        Vector3 away = transform.position - awayFromWorldPos;
        away.y = 0f;
        if (away.sqrMagnitude > 1e-6f && awaySpeed > 0f)
            horizontalVelocity += away.normalized * awaySpeed;

        jumpedSinceLastGrounded = true;
    }

    void ClampVerticalVelocityForPlunge(ref float vy)
    {
        if (_plungeDownwardSpeedTarget <= 0f)
            return;

        // 敵上の疑似接地では落下速度を落とさない（落下しきれず InAir になる原因）
        if (IsGroundedForPlungeLanding())
        {
            _plungeDownwardSpeedTarget = 0f;
            return;
        }

        vy = -_plungeDownwardSpeedTarget;
    }

    public void OnMeleeAttackMotionBegan()
    {
        lastGroundedTime = PlayerAbsorbState.PlayerClockTime;
        jumpedSinceLastGrounded = false;
        if (characterController != null)
            IsGroundedNow = characterController.isGrounded;
        wasGroundedPreviousFrame = IsGroundedNow;
        horizontalVelocity = Vector3.zero;
        smoothedMoveInput = Vector2.zero;
        moveInputVelocity = Vector2.zero;
        SuppressStepOffsetForGroundedAttack();
    }

    /// <summary>攻撃モーション終了時。ロック中に潰した移動入力を押し続けていれば即復帰する。</summary>
    public void OnMeleeAttackMotionEnded()
    {
        RestoreStepOffsetAfterGroundedAttack();
        _groundedAttackLocomotionLockedPrevFrame = false;
        EndAttackLunge();

        Vector2 fresh = ReadMoveInput();
        if (fresh.sqrMagnitude > 1e-6f)
        {
            smoothedMoveInput = fresh;
            moveInputVelocity = Vector2.zero;
        }
    }

    /// <summary>接地攻撃ロック中、毎フレーム速度だけ止める（入力スムージングは維持）。</summary>
    public void SustainGroundedAttackLocomotionLock()
    {
        horizontalVelocity = Vector3.zero;
    }

    /// <summary>攻撃ロック解除直後、押し続けていた移動入力を即反映する。</summary>
    public void SnapLocomotionInputAfterGroundedAttackLockReleased(bool wasLocked, bool isLocked)
    {
        if (wasLocked && !isLocked)
        {
            Vector2 fresh = ReadMoveInput();
            if (fresh.sqrMagnitude > 1e-6f)
            {
                smoothedMoveInput = fresh;
                moveInputVelocity = Vector2.zero;
            }
        }

        _groundedAttackLocomotionLockedPrevFrame = isLocked;
    }

    // ───────────────────────────────────────────────────
    //  StepOffset 抑制（攻撃中に敵を乗り上げないため）
    // ───────────────────────────────────────────────────

    void TickGroundedAttackStepOffset(bool groundedAtMoveStart)
    {
        bool suppress = groundedAtMoveStart
            && (OptionalPlayerCombatBridge.IsAttackMotionActive || attackLungeActive);
        if (suppress)
        {
            SuppressStepOffsetForGroundedAttack();
        }
        else
        {
            RestoreStepOffsetAfterGroundedAttack();
            // 何らかの理由で 0 のまま残っても毎フレーム自己修復する（段差が登れなくなる事故防止）
            ApplyTerrainStepOffsetIfNeeded();
        }
    }

    void SuppressStepOffsetForGroundedAttack()
    {
        if (characterController == null)
            return;
        // 0 を保存してしまうと復帰時に 0 のまま固定され、以後どんな段差も登れなくなる
        if (savedStepOffsetBeforeGroundedAttack < 0f)
            savedStepOffsetBeforeGroundedAttack = Mathf.Max(characterController.stepOffset, terrainStepOffset);
        characterController.stepOffset = 0f;
    }

    void RestoreStepOffsetAfterGroundedAttack()
    {
        if (characterController == null || savedStepOffsetBeforeGroundedAttack < 0f)
            return;
        characterController.stepOffset = Mathf.Max(savedStepOffsetBeforeGroundedAttack, terrainStepOffset);
        savedStepOffsetBeforeGroundedAttack = -1f;
    }

    void ApplyTerrainStepOffsetIfNeeded()
    {
        if (characterController == null || terrainStepOffset <= 0f)
            return;

        // Unity 側の上限（stepOffset は capsule 高さを超えられない）に合わせてクランプ
        float maxUsable = Mathf.Max(0f, characterController.height * 0.5f + characterController.radius);
        float desired = Mathf.Min(terrainStepOffset, maxUsable);
        if (_sliding)
            desired = Mathf.Min(desired, slideStepOffset);   // 2026-11-11 滑りの間は低く（毎フレームここで 0.55 に戻され、低い棒の下で頭がつかえていた）

        if (!Mathf.Approximately(characterController.stepOffset, desired))
            characterController.stepOffset = desired;
    }

    /// <summary>
    /// Unity の CharacterController は「カプセル下端が transform 原点より下」だと stepOffset が機能せず、
    /// 小さな段差すら登れなくなる。center.y を持ち上げて下端を原点に合わせる。
    /// </summary>
    void EnsureCapsuleBottomAtPivotForStepClimb()
    {
        if (characterController == null)
            return;

        float bottomLocalY = characterController.center.y - characterController.height * 0.5f;
        if (bottomLocalY >= -0.0005f)
            return;

        Vector3 center = characterController.center;
        center.y -= bottomLocalY; // 下端が 0 になるまで持ち上げる
        characterController.center = center;
    }

    // ───────────────────────────────────────────────────
    //  壁・静的環境（CC より広い Capsule で事前クランプ + Move 後押し出し）
    // ───────────────────────────────────────────────────

    void EnsureEnemyBodyExcludedFromCharacterControllerCollision()
    {
        EnsureCapsuleBottomAtPivotForStepClimb();
        ApplyTerrainStepOffsetIfNeeded();
    }

    float CapForwardSpeedBeforeSolidObstacle(float speed, Vector3 flatDir, float dt, float probePadding)
    {
        if (characterController == null || speed <= 0f || flatDir.sqrMagnitude < 1e-6f)
            return speed;

        flatDir.y = 0f;
        flatDir.Normalize();

        float travel = speed * Mathf.Max(dt, 1e-5f) + probePadding + characterController.skinWidth;
        if (!CapsuleCastEnvironment(flatDir, travel, out float hitDistance, out _, forMovementProbe: true))
            return speed;

        float allowed = Mathf.Max(0f, hitDistance - probePadding - characterController.skinWidth);
        return allowed / Mathf.Max(dt, 1e-5f);
    }

    void ClampHorizontalVelocityForEnemyBodyContact(ref Vector3 horizontalVel, float dt) =>
        ClampHorizontalVelocityAgainstStaticWalls(ref horizontalVel, dt);

    void ClampHorizontalVelocityForMeleeEngagement(ref Vector3 horizontalVel, float dt)
    {
        if (attackLungeActive)
            return;

        ClampHorizontalVelocityAgainstStaticWalls(ref horizontalVel, dt);
    }

    void ClampHorizontalVelocityAgainstStaticWalls(ref Vector3 horizontalVel, float dt)
    {
        if (characterController == null)
            return;

        Vector3 flat = horizontalVel;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-8f)
            return;

        float speed = flat.magnitude;
        Vector3 dir = flat / speed;
        float travel = speed * Mathf.Max(dt, 1e-5f) + wallProbePadding + characterController.skinWidth;

        if (!CapsuleCastEnvironment(dir, travel, out float hitDistance, out Vector3 hitNormal, forMovementProbe: true))
            return;

        float allowed = Mathf.Max(0f, hitDistance - wallProbePadding - characterController.skinWidth);
        if (allowed >= travel - 1e-4f)
            return;

        if (hitNormal.sqrMagnitude > 1e-6f)
        {
            Vector3 slide = Vector3.ProjectOnPlane(flat, hitNormal);
            slide.y = 0f;
            if (slide.sqrMagnitude > 1e-8f)
            {
                Vector3 slideDir = slide.normalized;
                float slideSpeed = CapForwardSpeedBeforeSolidObstacle(
                    slide.magnitude, slideDir, dt, wallProbePadding);
                horizontalVel = slideDir * slideSpeed;
                return;
            }
        }

        horizontalVel = dir * (allowed / Mathf.Max(dt, 1e-5f));
    }

    /// <summary>武器の押し返しなし（今は不要）。</summary>
    public void ResolveWeaponAgainstEnemySolidBodies(Collider weaponCollider) { }

    /// <summary>ランジが敵と当たったときの停止判定なし。CC に任せる。</summary>
    [Header("踏み込みの手前止め")]
    [SerializeField, Min(0f)] float attackLungeEnemyStandoffGap = 0.4f;

    /// <summary>踏み込みが敵の体にめり込む（0距離密着）のを防ぐ。進行方向の敵の手前 gap メートルで止める。</summary>
    void FinalizeAttackLungeForEnemyStandoff(Vector3 flatDir)
    {
        if (!attackLungeActive || characterController == null) return;
        if (flatDir.sqrMagnitude < 0.0001f) return;
        float r = Mathf.Max(0.05f, characterController.radius);
        Vector3 origin = transform.position + Vector3.up * Mathf.Max(attackAssistProbeHeight, r + 0.05f);
        float reach = attackLungeRemainingMeters + attackLungeEnemyStandoffGap + 0.5f;
        // レイヤー設定に依存せず、EnemySolidBody を持つ非トリガー碰撃体だけを見る
        var hits = Physics.SphereCastAll(origin, r * 0.9f, flatDir.normalized, reach, ~0, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < hits.Length; i++)
        {
            var c = hits[i].collider;
            if (c == null || c.transform.IsChildOf(transform)) continue;
            if (c.GetComponentInParent<EnemySolidBody>() == null) continue;
            if (hits[i].distance < nearest) nearest = hits[i].distance;
        }
        if (nearest == float.MaxValue) return;
        float allowed = Mathf.Max(0f, nearest - attackLungeEnemyStandoffGap);
        if (allowed < attackLungeRemainingMeters)
            attackLungeRemainingMeters = allowed;
    }

    /// <summary>ランジスキップなし。</summary>
    bool ShouldSkipAttackLungeTowardEnemy(Vector3 flatDir) => false;

    // ───────────────────────────────────────────────────
    //  攻撃の突っ込み（2026-10-25 スピードアクション化）
    //  攻撃を振ると、離れた敵へ ActionSpeedTuning.AttackChaseSeconds 秒で一気に詰める。
    //  振っている間に敵が動いても追う（1 回の攻撃で AttackChaseMaxMeters まで）。
    //  手前止め（FinalizeAttackLungeForEnemyStandoff）はそのまま効くので、めり込まない。
    // ───────────────────────────────────────────────────

    bool _attackChaseActive;
    float _attackChaseTotalMeters;
    Collider[] _attackChaseBuffer;

    bool IsAttackChaseLungeActive => _attackChaseActive && attackLungeActive;

    float AttackChaseLungePeakSpeed =>
        _attackChaseTotalMeters / Mathf.Max(0.05f, ActionSpeedTuning.AttackChaseSeconds);

    void ResetAttackChaseLunge()
    {
        _attackChaseActive = false;
        _attackChaseTotalMeters = 0f;
    }

    void TryExtendAttackLungeForChase()
    {
        if (!attackLungeActive || ActionSpeedTuning.AttackChaseMaxMeters <= 0f)
            return;
        if (!TryFindAttackChaseTarget(out Vector3 dir, out float dist))
            return;
        // 狙っている方向と大きくずれた敵へは飛ばない（後ろの敵へ急に飛ぶと操作が読めない）
        if (attackLungeFlatDir.sqrMagnitude > 1e-6f && Vector3.Angle(attackLungeFlatDir, dir) > 70f)
            return;

        float traveled = _attackChaseActive ? Mathf.Max(0f, _attackChaseTotalMeters - attackLungeRemainingMeters) : 0f;
        float budget = Mathf.Max(0f, ActionSpeedTuning.AttackChaseMaxMeters - traveled);
        float want = Mathf.Min(dist, budget);
        if (want <= attackLungeRemainingMeters + 0.05f)
            return;

        attackLungeFlatDir = dir;
        attackLungeRemainingMeters = want;
        FinalizeAttackLungeForEnemyStandoff(dir);   // 敵の手前で止める
        if (attackLungeRemainingMeters <= 0.3f)
            return;

        _attackChaseTotalMeters = traveled + attackLungeRemainingMeters;
        _attackChaseActive = true;
    }

    bool TryFindAttackChaseTarget(out Vector3 flatDir, out float flatDistance)
    {
        flatDir = Vector3.zero;
        flatDistance = 0f;

        Transform target = PlayerMeleeAutoTarget.GetCurrentTarget(transform);
        if (target == null || IsDeadChaseTarget(target))
        {
            target = null;
            _attackChaseBuffer ??= new Collider[32];
            Vector3 fwd = attackLungeFlatDir.sqrMagnitude > 1e-6f ? attackLungeFlatDir : transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f)
                fwd = Vector3.forward;
            fwd.Normalize();
            if (!GenshinMeleeTargetingUtility.TryFindBestTarget(
                    transform.position, fwd, transform.root, ActionSpeedTuning.AttackChaseRange, null,
                    attackAssistProbeHeight, attackAssistEnemyLayers, _attackChaseBuffer,
                    attackAssistRequireNonPlayerHealth, out target, out _))
                return false;
            if (target == null || IsDeadChaseTarget(target))
                return false;
        }

        Vector3 d = target.position - transform.position;
        d.y = 0f;
        float dist = d.magnitude;
        if (dist < 0.05f || dist > ActionSpeedTuning.AttackChaseRange)
            return false;

        flatDir = d / dist;
        flatDistance = dist;
        return true;
    }

    static bool IsDeadChaseTarget(Transform t)
    {
        Health h = t.GetComponentInParent<Health>();
        return h != null && h.IsDead;
    }

    /// <summary>攻撃中の移動ロック判定。CC に任せるので常に false。</summary>
    bool IsEnemyBodyBlockingFlatDirection(Vector3 flatDir) => false;

    // ───────────────────────────────────────────────────
    //  ダッシュ攻撃サポート
    // ───────────────────────────────────────────────────

    /// <summary>攻撃 1 回ぶんの踏み込み距離倍率。SimpleSwordAttack が攻撃開始直前に設定する。</summary>
    float attackLungeDistanceScale = 1f;

    /// <summary>踏み込みの実効距離（m）。倍率込み。</summary>
    float ActiveAttackLungeMeters =>
        Mathf.Max(0f, attackAssistMicroLungeMeters * Mathf.Max(0f, attackLungeDistanceScale));

    /// <summary>
    /// 次に始まる攻撃の踏み込み距離倍率を設定する。ダッシュ攻撃のように大きく突進させたいときに使う。
    /// 通常攻撃では 1 を渡してリセットすること。
    /// </summary>
    /// <summary>いまの攻撃の踏み込みをやめる（刀の構えで止まっている間に前へ滑らないように 2026-10-10）。</summary>
    public void CancelAttackLunge() => EndAttackLunge();

    public void SetNextAttackLungeDistanceScale(float scale) =>
        attackLungeDistanceScale = Mathf.Clamp(scale, 0f, 12f);

    /// <summary>攻撃 1 回ぶんの踏み込み時間倍率。小さいほど「速く踏み込む」。</summary>
    float attackLungeDurationScale = 1f;

    /// <summary>踏み込みの実効時間（秒）。倍率込み。</summary>
    float ActiveAttackLungeSeconds =>
        Mathf.Max(0.05f, attackAssistLungeDurationSeconds * Mathf.Max(0.1f, attackLungeDurationScale));

    /// <summary>
    /// 次に始まる攻撃の踏み込み時間倍率を設定する。
    /// 同じ距離でも短くすると「ぬるっと滑る」が「ドンと踏み込む」に変わる。
    /// 通常は 1 を渡してリセットすること。
    /// </summary>
    public void SetNextAttackLungeDurationScale(float scale) =>
        attackLungeDurationScale = Mathf.Clamp(scale, 0.1f, 4f);

    /// <summary>攻撃 1 回ぶんの踏み込みの加速の倍率（2026-10-10 刀: 斬りに合わせて一気に前へ出る）。</summary>
    float attackLungeAccelScale = 1f;
    float ActiveAttackLungeAcceleration => attackAssistLungeAcceleration * Mathf.Max(0.1f, attackLungeAccelScale);
    /// <summary>次に始まる攻撃の踏み込みの加速の倍率。通常は 1。</summary>
    public void SetNextAttackLungeAccelerationScale(float scale) =>
        attackLungeAccelScale = Mathf.Clamp(scale, 0.1f, 10f);
    /// <summary>攻撃の踏み込みの最中か。</summary>
    public bool IsAttackLungeActive => attackLungeActive;

    /// <summary>ダッシュ（スプリント）中かどうか。ダッシュ攻撃の判定に使う。</summary>
    public bool IsDashingForAttack =>
        isActiveAndEnabled
        && IsLocomotionBoostActive
        && !IsScriptedWalkActive
        && HasRawLocomotionMoveInput();

    /// <summary>
    /// ダッシュ攻撃を出したあと、ダッシュ状態を打ち切る。
    /// requireSprintReengage が true のときは、Shift を離して押し直すまで再ダッシュできない。
    /// </summary>
    public void CancelLocomotionBoostForDashAttack(bool requireSprintReengage = true)
    {
        _locomotionBoostActive = false;
        _boostSpeedBlend = 0f;
        _runSpeedBlend = 0f;
        _sprintBurstSnapPending = false;
        sprintToggleLatch = false;
        SprintVfxIntensity01 = 0f;
        if (requireSprintReengage)
            _boostBlockedUntilReengage = true;
    }

    // ───────────────────────────────────────────────────
    //  剣ヒット時の反動（弾かれ）
    // ───────────────────────────────────────────────────

    // 現在の反動速度（m/s）。毎フレーム減速して 0 に収束する。
    Vector3 _swordRecoilVelocity;

    /// <summary>
    /// 剣が敵にヒットしたとき呼び出す。
    /// pushDir は水平・正規化済み（敵→プレイヤー方向）。
    /// speed は初速（m/s）。
    /// </summary>
    public void ApplySwordHitRecoil(Vector3 pushDir, float speed)
    {
        _swordRecoilVelocity = pushDir * speed;
    }

    /// <summary>敵固体と水平方向で重なっている（密着）か。</summary>
    bool IsHorizontallyOverlappingEnemySolidBody()
    {
        if (characterController == null)
            return false;

        var bodies = EnemySolidBody.ActiveBodies;
        if (bodies.Count == 0)
            return false;

        float myRadius = characterController.radius + characterController.skinWidth;
        Vector3 myPos = transform.position;

        for (int i = 0; i < bodies.Count; i++)
        {
            EnemySolidBody body = bodies[i];
            if (!body.BlockingEnabled)
                continue;

            Vector3 bodyCenter = body.BodyCollider.bounds.center;
            float dx = myPos.x - bodyCenter.x;
            float dz = myPos.z - bodyCenter.z;
            float distSqr = dx * dx + dz * dz;
            float minDist = myRadius + body.BlockingRadius;

            if (distSqr < minDist * minDist)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Move 後に呼ばれる。
    /// ① 剣ヒット反動を適用
    /// ② 敵固体との重なりを水平方向に補正（reactive depenetration）
    /// </summary>
    void ResolveEnemyBodyHorizontalDepenetrationAfterMove(float yBeforeMove)
    {
        // ① 剣反動
        if (_swordRecoilVelocity.sqrMagnitude >= 0.01f)
        {
            characterController.Move(_swordRecoilVelocity * MotionDeltaTime);
            _swordRecoilVelocity = Vector3.MoveTowards(
                _swordRecoilVelocity, Vector3.zero, 10f * MotionDeltaTime);
            if (_swordRecoilVelocity.sqrMagnitude < 0.01f)
                _swordRecoilVelocity = Vector3.zero;
        }

        ResolveEnvironmentWallDepenetrationAfterMove();

        // ② reactive depenetration（重なった分だけ押し出す）
        var bodies = EnemySolidBody.ActiveBodies;
        if (bodies.Count == 0)
            return;

        float myRadius = characterController.radius + characterController.skinWidth;
        Vector3 myPos  = transform.position;

        for (int i = 0; i < bodies.Count; i++)
        {
            EnemySolidBody body = bodies[i];
            if (!body.BlockingEnabled)
                continue;

            Vector3 bodyCenter = body.BodyCollider.bounds.center;
            float dx = myPos.x - bodyCenter.x;
            float dz = myPos.z - bodyCenter.z;
            float distSqr = dx * dx + dz * dz;
            float minDist = myRadius + body.BlockingRadius;

            if (distSqr >= minDist * minDist || distSqr < 0.0001f)
                continue;

            float dist = Mathf.Sqrt(distSqr);
            // cc.Move() ではなく transform.position を直接動かす。
            // cc.Move() を呼ぶと characterController.isGrounded が更新され、
            // 直後の isGrounded 読み取り（line 1307）で着地アニメが毎フレーム発火するため。
            transform.position += new Vector3(dx / dist, 0f, dz / dist) * (minDist - dist);

            // 複数の敵がいる場合に備えて座標を更新
            myPos = transform.position;
        }
    }

    void ResolveEnvironmentWallDepenetrationAfterMove()
    {
        if (characterController == null || !characterController.enabled)
            return;

        for (int i = 0; i < wallDepenetrationIterations; i++)
        {
            if (!TryComputeEnvironmentWallPush(out Vector3 push))
                break;

            transform.position += push;
        }
    }

    bool TryComputeEnvironmentWallPush(out Vector3 push)
    {
        push = Vector3.zero;
        if (characterController == null)
            return false;

        // 段差の高さより下は絶対に拾わない。
        // 非凸 MeshCollider は ClosestPoint 非対応で AABB 近似になるため、
        // 足元の床／段差を拾うと「登ろうとすると押し戻される」誤爆が起きる。
        BuildMovementWallProbeCapsule(out Vector3 bottom, out Vector3 top, out float radius);
        int count = Physics.OverlapCapsuleNonAlloc(
            bottom,
            top,
            radius,
            WallOverlapBuffer,
            wallCollisionLayers.value,
            QueryTriggerInteraction.Ignore);

        float stepProbeMinY = GetStepClimbProbeMinY();
        Vector3 center = transform.position + characterController.center;
        Vector3 total = Vector3.zero;
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            Collider col = WallOverlapBuffer[i];
            if (!IsStaticEnvironmentCollider(col))
                continue;

            if (!TryGetEnvironmentClosestPoint(col, center, out Vector3 closest))
                continue;
            if (closest.y < stepProbeMinY)
                continue;

            if (col.Raycast(new Ray(center, Vector3.down), out RaycastHit floorHit, characterController.height)
                && floorHit.normal.y > 0.55f
                && Mathf.Abs(closest.y - floorHit.point.y) < 0.12f)
                continue;

            Vector3 away = center - closest;
            away.y = 0f;
            float dist = away.magnitude;
            if (dist < 1e-4f)
            {
                away = center - col.bounds.center;
                away.y = 0f;
                dist = away.magnitude;
            }

            if (dist < 1e-4f)
                continue;

            float penetration = radius - dist;
            if (penetration > 0f)
            {
                total += away.normalized * penetration;
                found = true;
            }
        }

        push = total;
        return found;
    }

    bool CapsuleCastEnvironment(
        Vector3 direction,
        float distance,
        out float hitDistance,
        out Vector3 hitNormal,
        bool forMovementProbe)
    {
        hitDistance = distance;
        hitNormal = Vector3.zero;
        if (characterController == null || distance <= 0f)
            return false;

        Vector3 bottom, top;
        float radius;
        if (forMovementProbe)
            BuildMovementWallProbeCapsule(out bottom, out top, out radius);
        else
            BuildWallProbeCapsule(out bottom, out top, out radius);

        if (Physics.CapsuleCast(
                bottom,
                top,
                radius,
                direction,
                out RaycastHit hit,
                distance,
                wallCollisionLayers.value,
                QueryTriggerInteraction.Ignore)
            && ShouldTreatAsBlockingWall(hit, forMovementProbe))
        {
            hitDistance = hit.distance;
            hitNormal = hit.normal;
            hitNormal.y = 0f;
            if (hitNormal.sqrMagnitude > 1e-6f)
                hitNormal.Normalize();
            return true;
        }

        int hitCount = Physics.CapsuleCastNonAlloc(
            bottom,
            top,
            radius,
            direction,
            WallCastHits,
            distance,
            wallCollisionLayers.value,
            QueryTriggerInteraction.Ignore);

        float bestDistance = float.MaxValue;
        bool found = false;
        Vector3 bestNormal = Vector3.zero;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit candidate = WallCastHits[i];
            if (!ShouldTreatAsBlockingWall(candidate, forMovementProbe))
                continue;

            if (candidate.distance >= bestDistance)
                continue;

            bestDistance = candidate.distance;
            bestNormal = candidate.normal;
            found = true;
        }

        if (!found)
            return false;

        hitDistance = bestDistance;
        hitNormal = bestNormal;
        hitNormal.y = 0f;
        if (hitNormal.sqrMagnitude > 1e-6f)
            hitNormal.Normalize();
        return true;
    }

    bool ShouldTreatAsBlockingWall(RaycastHit hit, bool forMovementProbe)
    {
        if (!IsStaticEnvironmentCollider(hit.collider))
            return false;

        if (!forMovementProbe)
            return true;

        if (hit.normal.y > 0.55f)
            return false;

        if (IsClimbableStepFace(hit))
            return false;

        return hit.point.y >= GetStepClimbProbeMinY();
    }

    bool IsClimbableStepFace(RaycastHit hit)
    {
        if (Mathf.Abs(hit.normal.y) > 0.45f)
            return false;

        float maxStepTop = GetFeetWorldY() + StepClimbHeight + wallProbePadding * 2f;
        return hit.point.y <= maxStepTop;
    }

    /// <summary>
    /// 段差判定に使う高さ。攻撃中は CC.stepOffset を 0 に落とすが、
    /// それは「敵に乗り上げない」ためであって地形の段差まで壁扱いする意図ではない。
    /// </summary>
    float StepClimbHeight => Mathf.Max(
        characterController != null ? characterController.stepOffset : 0f,
        terrainStepOffset);

    float GetFeetWorldY() =>
        transform.position.y + characterController.center.y - characterController.height * 0.5f;

    void BuildMovementWallProbeCapsule(out Vector3 bottom, out Vector3 top, out float radius)
    {
        BuildWallProbeCapsule(out bottom, out top, out radius);

        float stepProbeMinY = GetStepClimbProbeMinY();
        if (bottom.y < stepProbeMinY)
            bottom.y = stepProbeMinY;

        if (bottom.y >= top.y - radius * 0.5f)
            bottom.y = top.y - radius;
    }

    float GetStepClimbProbeMinY() =>
        GetFeetWorldY() + StepClimbHeight + wallProbePadding;

    void BuildWallProbeCapsule(out Vector3 bottom, out Vector3 top, out float radius)
    {
        Vector3 worldCenter = transform.position + characterController.center;
        float height = characterController.height;
        float coreRadius = characterController.radius;
        radius = coreRadius + wallCollisionRadiusMargin;

        // 2026-11-11: 低い当たり（スライディング 0.9m）だと Max(coreRadius, …) で探りの筒が当たりより上へはみ出し、
        // くぐれる棒に引っかかっていた。筒の芯は 0 まで縮める（普段の高さでは今までと同じ）
        float halfSegment = Mathf.Max(0f, height * 0.5f - coreRadius);
        // 滑っている間は、余白込みの太さでも当たりの高さ（0.9m）からはみ出さないようにする（くぐる棒に押し戻されていた）
        if (_sliding)
            halfSegment = Mathf.Max(0f, height * 0.5f - radius);
        bottom = worldCenter + Vector3.down * halfSegment;
        top = worldCenter + Vector3.up * halfSegment;
    }

    static bool TryGetEnvironmentClosestPoint(Collider col, Vector3 point, out Vector3 closest)
    {
        closest = point;
        if (col == null)
            return false;

        if (col is BoxCollider or SphereCollider or CapsuleCollider)
        {
            closest = col.ClosestPoint(point);
            return true;
        }

        if (col is MeshCollider meshCol && meshCol.convex)
        {
            closest = col.ClosestPoint(point);
            return true;
        }

        // 非凸 MeshCollider 等は ClosestPoint 非対応。AABB で近似する。
        closest = col.bounds.ClosestPoint(point);
        return true;
    }

    static bool IsStaticEnvironmentCollider(Collider col)
    {
        if (col == null || col.isTrigger)
            return false;

        if (CombatBodyTypeLayers.IsDefined && CombatBodyTypeLayers.GameObjectIsOnBodyTypeLayer(col.gameObject))
            return false;

        if (col.GetComponentInParent<EnemySolidBody>() != null)
            return false;

        Transform root = col.transform.root;
        if (root.CompareTag("Player") || root.CompareTag("Enemy"))
            return false;

        if (root.GetComponent<EnemyCombatVitality>() != null)
            return false;

        Health health = col.GetComponentInParent<Health>();
        if (health != null && health.CompareTag("Player"))
            return false;

        return true;
    }
    // ───────────────────────────────────────────────────
    //  演出中は走りを止める（2026-10-21）
    // ───────────────────────────────────────────────────
    // 本人「ドレインホールを触る演出の時にダッシュしながら触ったら、走る音とエフェクトを出しながら演出が流れてた」。
    // 演出は時間を止める（timeScale 0）ものが多く、移動の減速・走りの強さのフェードが deltaTime で進むため、
    // 走っていたときの値がそのまま残り、Animator（演出中は実時間で動く）が走りのまま足音のイベントを出し続け、
    // 走りの煙・速度線も出続けていた。演出中に時間が止まったら、その値を全部 0 にする。
    // 時間が流れている演出では、入力が止まるので普段どおり減速する（いきなり止めるとアニメがパッと切り替わる）。

    bool _presentationQuieted;

    // 走り・着地のたびに置いていく煙（msVFX_Stylized Smoke）。時間が止まると空中で固まり、
    // 演出のカメラが寄ると画面を覆う大きな雲になっていた。演出が時間を止めたら消す。
    readonly System.Collections.Generic.List<GameObject> _spawnedRunFx = new System.Collections.Generic.List<GameObject>();

    void TrackSpawnedRunFx(GameObject fx)
    {
        if (fx == null)
            return;
        _spawnedRunFx.RemoveAll(g => g == null);
        _spawnedRunFx.Add(fx);
    }

    void ClearSpawnedRunFx()
    {
        for (int i = 0; i < _spawnedRunFx.Count; i++)
        {
            GameObject g = _spawnedRunFx[i];
            if (g == null)
                continue;
            foreach (ParticleSystem ps in g.GetComponentsInChildren<ParticleSystem>(true))
                ps.Clear(true);
            Destroy(g);
        }
        _spawnedRunFx.Clear();
    }

    /// <summary>
    /// 主人公が演出に取られている間（入力ブロックの演出・初めて魔法を覚える演出・ドレインホールを触る演出）。
    /// </summary>
    public static bool IsPresentationHoldActive =>
        PlayerInputModeState.IsCinematicBlockActive
        || FirstSpellLearnCinematic.IsPlaying
        || DungeonGen.DrainOrbRitualDirector.IsPlaying;

    /// <summary>演出中で、しかも時間が止まっているか（PlayerSprintVfx が出ている粒を消すのにも使う）。</summary>
    public static bool IsFrozenPresentation => IsPresentationHoldActive && Time.timeScale < 0.01f;

    void TickPresentationHold()
    {
        if (!IsPresentationHoldActive)
        {
            _presentationQuieted = false;
            return;
        }
        if (!_presentationQuieted && Time.timeScale < 0.01f)
        {
            QuietLocomotionForPresentation();
            _presentationQuieted = true;
        }
    }

    /// <summary>走り・移動の勢いを全部捨てる。演出の歩かせ（scriptedWalk）中は移動の速さだけ残す。</summary>
    public void QuietLocomotionForPresentation()
    {
        _locomotionBoostActive = false;
        _boostSpeedBlend = 0f;
        _runSpeedBlend = 0f;
        _sprintBurstSnapPending = false;
        sprintToggleLatch = false;
        _locomotionRunning = false;
        SprintVfxIntensity01 = 0f;
        runningEffectTimer = 0f;
        SetRunningWindEffectActive(false);
        if (runningWindEffectObject != null)
            foreach (ParticleSystem ps in runningWindEffectObject.GetComponentsInChildren<ParticleSystem>(true))
                ps.Clear(true);
        ClearSpawnedRunFx();
        if (!scriptedWalkActive)
        {
            horizontalVelocity = Vector3.zero;
            smoothedMoveInput = Vector2.zero; // 時間が止まると入力のなめらかさも残り、走りのアニメ判定（dashActive）が真のままになる
            animSpeedBlend = 0f;
            if (animator != null && animator.isActiveAndEnabled)
            {
                animator.SetFloat(animIdSpeed, 0f);
                if (animatorHasRunBoolParameter)
                    animator.SetBool(animIdRun, false);
            }
        }
    }
}
