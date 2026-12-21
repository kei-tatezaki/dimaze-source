using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 落下攻撃。空中で攻撃入力 → 急降下しながらヒット、着地時に範囲ダメージ。
///
/// 2026-11-09 原神風（genshinStyle）: 速く真下へ落ち、着地の範囲攻撃が主役。
/// ・落ちた高さで「低い落下」「高い落下」に分け、範囲と威力を変える（杭で高く上がってから落とすと強い）
/// ・空中で敵に当たっても跳ね返らない（ぶつかったダメージはそのまま）
/// ・着地で衝撃波の輪・画面の揺れ・当たったらヒットストップ。高い落下は敵を大きく押す
/// ・着地後の硬直を短くする
/// ・技ではない当たり（asSkillDamage=false）なので、ゴロツキの殻は割れない
/// </summary>
[DefaultExecutionOrder(71)]
[DisallowMultipleComponent]
[RequireComponent(typeof(SimplePlayerController))]
public class PlayerPlungeAttack : MonoBehaviour
{
    enum PlungeEndReason
    {
        Cancelled,
        Landing,
        Bounce,
    }

    public static bool IsPlungeActive { get; private set; }
    /// <summary>着地のアニメ（PlungeGround）を再生中か（歩きへ戻る途中も含む）。姿勢の付け直し用。</summary>
    public static bool IsLandingAnimActive { get; private set; }
    /// <summary>最後に落下攻撃を始めた時刻（Time.time）。剣の向きの付け直し用。</summary>
    public static float PlungeStartTime { get; private set; } = -99f;
    /// <summary>最後に落下攻撃で着地した時刻（Time.time）。着地の姿勢用。</summary>
    public static float LandedAtTime { get; private set; } = -99f;
    /// <summary>原神風の着地の硬直（秒）。</summary>
    public static float LandingHoldSeconds { get; private set; } = 0.3f;

    [Header("入力")]
    [SerializeField] InputActionReference attackAction;
    [SerializeField] bool allowMouseFallback = true;

    [Header("開始条件")]
    [SerializeField, Min(0f)] float plungeDownwardSpeed = 16f;
    [SerializeField, Min(0f)] float landingCooldownSeconds = 0.4f;
    [Tooltip("PlungeGround 着地モーション中、移動入力を止める秒数（実時間）。")]
    [SerializeField, Min(0.1f)] float landingLocomotionLockSeconds = 0.55f;

    [Header("バウンス（空中ヒット後）")]
    [SerializeField] bool enableBounceOnAirHit = true;
    [Tooltip("ON: 通常ジャンプと同じ式で高さを決め、bounceJumpHeightMultiplier を掛ける。")]
    [SerializeField] bool bounceMatchesJumpHeight = true;
    [SerializeField, Min(0.5f)] float bounceJumpHeightMultiplier = 0.72f;
    [SerializeField, Min(0f)] float bounceUpSpeed = 7f;
    [SerializeField, Range(0.5f, 1f)] float bounceHorizontalRetain = 0.9f;
    [SerializeField, Min(0f)] float bounceAwayFromEnemySpeed = 1.2f;

    [Header("敵追従（急降下中）")]
    [SerializeField] bool enablePlungeHoming = true;
    [SerializeField, Min(0f)] float plungeHomingTurnDegPerSec = 900f;
    [SerializeField, Min(0f)] float plungeHomingAccel = 32f;
    [SerializeField, Min(0f)] float plungeHomingMaxBonusSpeed = 10f;
    [SerializeField, Min(0.5f)] float plungeHomingTargetRadius = 12f;
    [SerializeField, Min(0.2f)] float plungeHomingAimHeight = 1.35f;

    [Header("ダメージ")]
    [SerializeField] bool useUnitStatsAttackPower = true;
    [SerializeField, Min(0f)] float baseDamage = 18f;
    [SerializeField, Min(0f)] float attackPowerMultiplier = 1.15f;
    [SerializeField, Min(0.1f)] float airHitDamageMultiplier = 0.7f;
    [SerializeField, Min(0.1f)] float landingDamageMultiplier = 0.5f;
    [SerializeField, Min(0f)] float landingBonusPerFallSpeed = 0.035f;
    [SerializeField, Min(0f)] float landingFallSpeedBonusCap = 10f;

    [Header("空中ヒットボックス")]
    [SerializeField, Min(0.1f)] float airHitRadius = 0.55f;
    [SerializeField, Min(0.1f)] float airHitHeight = 1.5f;
    [SerializeField, Min(0.01f)] float airHitProbeInterval = 0.03f;

    [Header("着地インパクト")]
    [SerializeField, Min(0.1f)] float landingRadius = 0.75f;
    [SerializeField, Min(0.05f)] float landingHeight = 0.45f;
    [SerializeField, Min(0f)] float landingForwardOffset = 0.05f;
    [SerializeField, Min(0f)] float minLandingFallSpeed = 3.5f;
    [Tooltip("着地した地面の材質（SurfaceType）に応じたヒットエフェクトを出す。")]
    [SerializeField] bool spawnLandingSurfaceImpact = true;

    [Header("原神風（2026-11-09）")]
    [SerializeField] bool genshinStyle = true;
    [Tooltip("原神風のときの落ちる速さ（元の plungeDownwardSpeed の代わり）。")]
    [SerializeField, Min(1f)] float genshinDownwardSpeed = 28f;
    [Tooltip("この高さ（m）以上から落ちたら「高い落下」。")]
    [SerializeField, Min(0.5f)] float highPlungeHeight = 3.0f;
    [SerializeField, Min(0.5f)] float lowPlungeRadius = 2.4f;
    [SerializeField, Min(0.5f)] float highPlungeRadius = 3.4f;
    [Tooltip("基本の攻撃力に掛ける（低い落下）。")]
    [SerializeField, Min(0.1f)] float lowPlungeDamageMultiplier = 1.6f;
    [Tooltip("基本の攻撃力に掛ける（高い落下）。")]
    [SerializeField, Min(0.1f)] float highPlungeDamageMultiplier = 2.6f;
    [Tooltip("着地の当たりの高さ（足元から上へ）。")]
    [SerializeField, Min(0.2f)] float genshinLandingHeight = 1.6f;
    [SerializeField, Min(0.05f)] float genshinLandingLockSeconds = 0.3f;
    [Tooltip("硬直が明けて動き出したとき、着地のアニメから歩き・走りへ混ぜる秒数。")]
    [SerializeField, Min(0.02f)] float genshinMoveCancelCrossFadeSeconds = 0.15f;
    [Tooltip("落ちる前に空中で止まって振りかぶる秒数（剣の 3 段目の振りかぶりを見せる）。")]
    [SerializeField, Min(0f)] float genshinWindupSeconds = 0.1f;
    [SerializeField] Color shockwaveColor = new Color(1f, 0.82f, 0.55f, 0.9f);
    [SerializeField, Min(0f)] float lowPlungeShake = 0.12f;
    [SerializeField, Min(0f)] float highPlungeShake = 0.26f;
    [SerializeField, Min(0f)] float plungeHitStopSeconds = 0.07f;
    [SerializeField, Min(0f)] float highPlungeHitStopSeconds = 0.11f;

    [Header("デバッグ")]
    [Tooltip("Scene ビューに落下攻撃の当たり範囲を表示する。")]
    [SerializeField] bool drawHitGizmos = true;
    [Tooltip("Game ビュー（実画面）にも当たり範囲をワイヤー枠で表示する。通常攻撃と同様 LineRenderer を使う。")]
    [SerializeField] bool showHitRangeInGameView = true;
    [SerializeField, Min(0.005f)] float hitRangeLineWidth = 0.04f;
    [SerializeField, Min(0.05f)] float landingGizmoDisplaySeconds = 0.4f;

    [Header("Animator")]
    [SerializeField] Animator animator;
    [SerializeField] string plungeAirTrigger = "PlungeAir";
    [SerializeField] string plungeGroundTrigger = "PlungeGround";
    [SerializeField] string locomotionBlendStateName = "Idle Walk Run Blend";
    [SerializeField, Min(0.02f)] float returnToLocomotionCrossFadeSeconds = 0.08f;

    static readonly Collider[] OverlapBuffer = new Collider[32];
    const int CapsuleRingSegments = 8;

    SimplePlayerController _mover;
    UnitStats _unitStats;
    Health _playerHealth;

    readonly HashSet<int> _hitHealthIdsAir = new();
    readonly HashSet<int> _hitHealthIdsLanding = new();
    readonly Vector3[] _boxLinePoints = new Vector3[16];
    readonly Vector3[] _capsuleLinePoints = new Vector3[32];

    LineRenderer _airRangeLine;
    LineRenderer _landingRangeLine;
    Material _airRangeLineMaterial;
    Material _landingRangeLineMaterial;

    bool _plunging;
    float _peakDownSpeed;
    float _airProbeTimer;
    float _cooldownUntil;
    float _landingGizmoUntil;
    float _plungeStartY;
    float _lastFallHeight;
    bool _lastWasHigh;
    float _groundReturnAt = -1f;

    /// <summary>直前の落下攻撃で落ちた高さ（m）。確認用。</summary>
    public float LastFallHeight => _lastFallHeight;
    public bool LastWasHighPlunge => _lastWasHigh;

    int _plungeAirTriggerHash;
    int _plungeGroundTriggerHash;
    int _plungeGroundStateHash;
    bool _hasPlungeAirTrigger;
    bool _hasPlungeGroundTrigger;
    bool _hasPlungeGroundState;

    void Awake()
    {
        _mover = GetComponent<SimplePlayerController>();
        _unitStats = GetComponent<UnitStats>();
        _playerHealth = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        CacheAnimatorParams();
    }

    void OnEnable()
    {
        OptionalPlayerCombatBridge.SetPlungeAttackActiveProvider(() => IsPlungeActive);
    }

    void OnDisable()
    {
        EndPlunge(PlungeEndReason.Cancelled);
        OptionalPlayerCombatBridge.ClearNormalLandingSuppress();
        OptionalPlayerCombatBridge.ClearPlungeLocomotionLock();
        OptionalPlayerCombatBridge.ClearPlungeAttackActiveProvider();
        DisableHitRangeLines();
    }

    void Update()
    {
        IsLandingAnimActive = !_plunging && IsAnimatorInPlungeGround();
        LandingHoldSeconds = genshinStyle ? genshinLandingLockSeconds : 0f;
        if (_plunging)
            TickPlungeHoming();

        if (genshinStyle)
        {
            // 原神風: 硬直は短く（genshinLandingLockSeconds）。硬直が明けたら:
            //   動き出したら → すぐ（0.15 秒で）歩き・走りへ
            //   止まっていたら → 着地のアニメ（しゃがみ → ゆっくり起き上がる）を最後まで見せ、コントローラーの遷移で立ちへ
            // （2026-11-09 本人「着地から Idle までの切り替わりが違和感」→ 0.08 秒で立ち姿に切り替わっていた）
            if (!_plunging && _groundReturnAt > 0f)
            {
                if (!IsAnimatorInPlungeGround())
                    _groundReturnAt = -1f;
                else if (Time.time >= _groundReturnAt)
                {
                    bool moving = animator != null && animator.isActiveAndEnabled
                        && !animator.IsInTransition(0) && animator.GetFloat("Speed") > 0.15f;
                    if (moving)
                    {
                        _groundReturnAt = -1f;
                        ClearPlungeGroundTrigger();
                        int hash = Animator.StringToHash(locomotionBlendStateName);
                        if (animator.HasState(0, hash))
                            animator.CrossFadeInFixedTime(hash, genshinMoveCancelCrossFadeSeconds, 0);
                    }
                }
                else
                    OptionalPlayerCombatBridge.LockPlungeLocomotionForSeconds(0.05f);
            }
            return;
        }

        // PlungeGround 再生中はロックを延長（クリップ長に合わせて移動不可を保つ）
        if (!_plunging && IsAnimatorInPlungeGround())
            OptionalPlayerCombatBridge.LockPlungeLocomotionForSeconds(0.05f);
    }

    void LateUpdate()
    {
        if (_mover == null)
        {
            DisableHitRangeLines();
            return;
        }

        if (_playerHealth != null && _playerHealth.IsDead)
        {
            EndPlunge(PlungeEndReason.Cancelled);
            UpdateHitRangeVisuals();
            return;
        }

        if (!PlayerInputModeState.AllowsCombatInput
            || PlayerGameplayGates.KnockbackLockActive
            || PlayerGameplayGates.DodgeLockActive)
        {
            EndPlunge(PlungeEndReason.Cancelled);
            UpdateHitRangeVisuals();
            return;
        }

        bool airborneForPlunge = _mover.IsAirborneForPlungeAttack();

        if (!_plunging && airborneForPlunge && PlayerAbsorbState.PlayerClockTime >= _cooldownUntil && ReadAttackPressedThisFrame())
            TryBeginPlunge();

        if (_plunging)
        {
            float downSpeed = -Mathf.Min(0f, _mover.CurrentVerticalVelocity);
            _peakDownSpeed = Mathf.Max(_peakDownSpeed, downSpeed);
            bool windup = genshinStyle && Time.time - PlungeStartTime < genshinWindupSeconds;
            if (windup)
            {
                // 空中で一瞬止まって振りかぶる
                _mover.ClearPlungeDownwardSpeedTarget();
                _mover.SetVerticalVelocity(0f);
            }
            else
                _mover.SetPlungeDownwardSpeedTarget(CurrentDownwardSpeed);

            if (!windup && _mover.IsGroundedForPlungeLanding())
            {
                ApplyPlungeLandingAnim();
                TryLandingImpact();
                _landingGizmoUntil = PlayerAbsorbState.PlayerClockTime + landingGizmoDisplaySeconds;
                EndPlunge(PlungeEndReason.Landing);
            }
            else
            {
                TickAirborneHitbox();
            }
        }
        else
        {
            _mover.ClearPlungeHoming();
        }

        UpdateHitRangeVisuals();
    }

    void TickPlungeHoming()
    {
        if (!enablePlungeHoming || _mover == null)
        {
            _mover?.ClearPlungeHoming();
            return;
        }

        if (!TryResolvePlungeHomingAim(out Vector3 aimPoint))
        {
            _mover.ClearPlungeHoming();
            return;
        }

        Vector3 toTarget = aimPoint - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1e-6f)
        {
            _mover.ClearPlungeHoming();
            return;
        }

        Vector3 flatDir = toTarget.normalized;
        if (plungeHomingTurnDegPerSec > 0f)
        {
            Quaternion targetRot = Quaternion.LookRotation(flatDir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                targetRot,
                plungeHomingTurnDegPerSec * PlayerAbsorbState.PlayerMotionDeltaTime);
        }

        _mover.SetPlungeHoming(flatDir, plungeHomingAccel, plungeHomingMaxBonusSpeed);
    }

    bool TryResolvePlungeHomingAim(out Vector3 aimPoint)
    {
        aimPoint = Vector3.zero;

        if (PlayerMeleeAutoTarget.TryGetPlungeHomingAim(transform, out aimPoint))
            return true;

        Vector3 flatForward = transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-8f)
            flatForward = Vector3.forward;
        flatForward.Normalize();

        Transform current = PlayerMeleeAutoTarget.GetCurrentTarget(transform);
        LayerMask enemyMask = Physics.DefaultRaycastLayers;
        if (CombatBodyTypeLayers.IsDefined)
            enemyMask |= CombatBodyTypeLayers.MaskOnly;

        if (GenshinMeleeTargetingUtility.TryFindBestTarget(
                transform.position,
                flatForward,
                transform.root,
                plungeHomingTargetRadius,
                current,
                plungeHomingAimHeight,
                enemyMask,
                OverlapBuffer,
                true,
                out Transform best,
                out _))
        {
            aimPoint = CombatLockOnUtility.ResolveAimPoint(best, plungeHomingAimHeight);
            return true;
        }

        return false;
    }

    void TryBeginPlunge()
    {
        if (!_mover.IsAirborneForPlungeAttack())
            return;

        if (OptionalPlayerCombatBridge.IsAttackMotionActive)
            return;

        _plunging = true;
        IsPlungeActive = true;
        PlayerMeleeAutoTarget.NotifyPlungeAttackStarted(transform);

        _peakDownSpeed = -Mathf.Min(0f, _mover.CurrentVerticalVelocity);
        _hitHealthIdsAir.Clear();
        _hitHealthIdsLanding.Clear();
        _airProbeTimer = 0f;
        _landingGizmoUntil = 0f;
        _plungeStartY = transform.position.y;
        PlungeStartTime = Time.time;
        _groundReturnAt = -1f;
        _mover.SetPlungeDownwardSpeedTarget(CurrentDownwardSpeed);
        ApplyPlungeAirAnim();
    }

    void TickAirborneHitbox()
    {
        _airProbeTimer -= PlayerAbsorbState.PlayerMotionDeltaTime;
        if (_airProbeTimer > 0f)
            return;

        _airProbeTimer = airHitProbeInterval;
        ResolveAirHitShape(out Vector3 center, out float halfHeight);

        int count = Physics.OverlapCapsuleNonAlloc(
            center + Vector3.up * halfHeight,
            center - Vector3.up * halfHeight,
            airHitRadius,
            OverlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        float damage = ResolveDamage(airHitDamageMultiplier);
        for (int i = 0; i < count; i++)
        {
            if (!TryDamageCollider(OverlapBuffer[i], damage, _hitHealthIdsAir, out Transform enemyRoot))
                continue;

            if (enableBounceOnAirHit && !genshinStyle)
            {
                ApplyBounceFromAirHit(enemyRoot);
                return;
            }

            if (!genshinStyle)
                return;
        }
    }

    float CurrentDownwardSpeed => genshinStyle ? genshinDownwardSpeed : plungeDownwardSpeed;

    float CurrentLandingRadius => _lastWasHigh ? highPlungeRadius : lowPlungeRadius;

    void TryLandingImpact()
    {
        if (genshinStyle)
        {
            TryGenshinLandingImpact();
            return;
        }

        if (_peakDownSpeed < minLandingFallSpeed)
            return;

        ResolveLandingHitShape(out Vector3 center, out Vector3 halfExtents);

        int count = Physics.OverlapBoxNonAlloc(
            center,
            halfExtents,
            OverlapBuffer,
            Quaternion.LookRotation(transform.forward, Vector3.up),
            ~0,
            QueryTriggerInteraction.Collide);

        float fallBonus = Mathf.Min(landingFallSpeedBonusCap, _peakDownSpeed * landingBonusPerFallSpeed);
        float damage = ResolveDamage(landingDamageMultiplier) + fallBonus;

        for (int i = 0; i < count; i++)
            TryDamageCollider(OverlapBuffer[i], damage, _hitHealthIdsLanding, out _);

        SpawnLandingSurfaceImpact();
    }

    /// <summary>
    /// 原神風の着地: 足元の円柱の範囲に当てる。落ちた高さで範囲・威力・押し・揺れを変える。
    /// </summary>
    [Header("落下攻撃で目を回す（2026-11-12）")]
    [Tooltip("ON: 落下攻撃の着地が当たった敵は、その場で止まって目を回す（頭の上に「？」と星）")]
    public bool plungeDizzy = true;
    [Tooltip("高い所からの落下攻撃で目を回す秒数")]
    [Min(0f)] public float plungeDizzySecondsHigh = 2.2f;
    [Tooltip("低い所からの落下攻撃で目を回す秒数")]
    [Min(0f)] public float plungeDizzySecondsLow = 1.3f;

    void TryGenshinLandingImpact()
    {
        _lastFallHeight = Mathf.Max(0f, _plungeStartY - transform.position.y);
        _lastWasHigh = _lastFallHeight >= highPlungeHeight;
        float radius = CurrentLandingRadius;
        float damage = ResolveDamage(_lastWasHigh ? highPlungeDamageMultiplier : lowPlungeDamageMultiplier);

        Vector3 feet = transform.position;
        int count = Physics.OverlapCapsuleNonAlloc(
            feet + Vector3.up * 0.1f,
            feet + Vector3.up * genshinLandingHeight,
            radius,
            OverlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        int hits = 0;
        for (int i = 0; i < count; i++)
        {
            Collider col = OverlapBuffer[i];
            if (col == null)
                continue;
            // 円柱に近づける（カプセルの丸い端で上下に余計に当たらないよう、高さで切る）
            Vector3 cp = col.ClosestPoint(feet + Vector3.up * (genshinLandingHeight * 0.5f));
            if (cp.y < feet.y - 0.6f || cp.y > feet.y + genshinLandingHeight + 0.4f)
                continue;
            if (!TryDamageCollider(col, damage, _hitHealthIdsLanding, out Transform enemyRoot))
                continue;
            hits++;
            if (_lastWasHigh && enemyRoot != null)
            {
                EnemyCombatVitality vit = enemyRoot.GetComponentInChildren<EnemyCombatVitality>(true);
                if (vit != null)
                    vit.TryApplyPlayerSwordKnockback(feet, 2);   // 2 = 締めの一撃と同じ大きな押し
            }
            // 落下攻撃が当たった敵は目を回す（2026-11-12 本人「上からの落下攻撃でもくるくるするようにしよう」）
            if (enemyRoot != null && plungeDizzy)
                EnemyDizzy.Play(enemyRoot, _lastWasHigh ? plungeDizzySecondsHigh : plungeDizzySecondsLow);
        }

        Vector3 ground = feet;
        if (Physics.Raycast(feet + Vector3.up * 0.6f, Vector3.down, out RaycastHit gh, 2.5f, ~0, QueryTriggerInteraction.Ignore))
            ground = gh.point;
        PlungeShockwaveRing.Spawn(ground, radius, _lastWasHigh ? 0.38f : 0.28f, _lastWasHigh ? 0.32f : 0.22f, shockwaveColor);
        GameplayCameraShake.Impulse(_lastWasHigh ? highPlungeShake : lowPlungeShake, _lastWasHigh ? 0.32f : 0.22f);
        if (hits > 0)
            CombatHitStop.Request(_lastWasHigh ? highPlungeHitStopSeconds : plungeHitStopSeconds, 0.05f, 0.06f);

        SpawnLandingSurfaceImpact();
    }

    /// <summary>着地した地面の材質に応じたエフェクトを出す。</summary>
    void SpawnLandingSurfaceImpact()
    {
        if (!spawnLandingSurfaceImpact)
            return;

        Vector3 origin = transform.position + Vector3.up * 0.6f;
        if (!Physics.Raycast(
                origin,
                Vector3.down,
                out RaycastHit ground,
                2.5f,
                ~0,
                QueryTriggerInteraction.Ignore))
            return;

        SurfaceImpactSystem.TryPlayAtHit(ground, SurfaceImpactStrength.Heavy, transform.root);
    }

    bool TryDamageCollider(Collider col, float damage, HashSet<int> hitOnce, out Transform enemyRoot)
    {
        enemyRoot = null;
        if (col == null || damage <= 0f)
            return false;

        Health health = col.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return false;

        int id = health.GetInstanceID();
        if (!hitOnce.Add(id))
            return false;

        if (!PlayerSkillCombatDamage.TryApplyToCollider(col, damage, transform, -1, asSkillDamage: false))
            return false;

        enemyRoot = health.transform.root;
        GamepadHaptics.PulseMeleeHit();
        return true;
    }

    void ApplyBounceFromAirHit(Transform enemyRoot)
    {
        float upSpeed = bounceMatchesJumpHeight
            ? _mover.GetJumpLaunchSpeed() * bounceJumpHeightMultiplier
            : bounceUpSpeed;

        Vector3 enemyPos = enemyRoot != null ? enemyRoot.position : transform.position + transform.forward;
        _mover.ApplyPlungeBounceVelocity(upSpeed, bounceHorizontalRetain, enemyPos, bounceAwayFromEnemySpeed);
        EndPlunge(PlungeEndReason.Bounce);
    }

    float ResolveDamage(float multiplier)
    {
        float basePower = baseDamage;
        if (useUnitStatsAttackPower && _unitStats != null)
            basePower = Mathf.Max(0f, _unitStats.Attack * Mathf.Max(0f, attackPowerMultiplier));

        return Mathf.Max(0f, basePower * Mathf.Max(0.1f, multiplier));
    }

    void EndPlunge(PlungeEndReason reason)
    {
        if (!_plunging && !IsPlungeActive)
            return;

        _plunging = false;
        IsPlungeActive = false;
        _mover?.ClearPlungeDownwardSpeedTarget();
        _mover?.ClearPlungeHoming();

        if (reason == PlungeEndReason.Landing)
            _cooldownUntil = PlayerAbsorbState.PlayerClockTime + landingCooldownSeconds;

        // PlungeAir は Any State 遷移。トリガーを残すと着地／バウンス後に再突入して固まる。
        ClearPlungeAirTrigger();

        if (reason == PlungeEndReason.Landing)
        {
            // PlungeGround 再生中も通常 JumpLand を抑止（着地条件の取り合い防止）
            float lockSeconds = genshinStyle
                ? genshinLandingLockSeconds
                : Mathf.Max(landingLocomotionLockSeconds, landingCooldownSeconds, 0.45f);
            LandedAtTime = Time.time;
            if (genshinStyle)
                _groundReturnAt = Time.time + genshinLandingLockSeconds;   // ゲームの時間（ヒットストップ中は進まない）
            OptionalPlayerCombatBridge.ClearNormalLandingSuppress();
            OptionalPlayerCombatBridge.SuppressNormalLandingForSeconds(lockSeconds);
            OptionalPlayerCombatBridge.LockPlungeLocomotionForSeconds(lockSeconds);
            _mover?.SustainGroundedAttackLocomotionLock();
            if (!_hasPlungeGroundTrigger && !_hasPlungeGroundState)
                ReturnAnimatorFromPlunge();
            return;
        }

        OptionalPlayerCombatBridge.ClearNormalLandingSuppress();
        OptionalPlayerCombatBridge.ClearPlungeLocomotionLock();
        ClearPlungeGroundTrigger();
        ReturnAnimatorFromPlunge();
    }

    bool IsAnimatorInPlungeGround()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasPlungeGroundState)
            return false;

        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash == _plungeGroundStateHash)
                return true;
        }

        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        return current.shortNameHash == _plungeGroundStateHash;
    }

    void ClearPlungeAirTrigger()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasPlungeAirTrigger)
            return;
        animator.ResetTrigger(_plungeAirTriggerHash);
    }

    void ClearPlungeGroundTrigger()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasPlungeGroundTrigger)
            return;
        animator.ResetTrigger(_plungeGroundTriggerHash);
    }

    void CacheAnimatorParams()
    {
        _hasPlungeAirTrigger = false;
        _hasPlungeGroundTrigger = false;
        _hasPlungeGroundState = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        _plungeAirTriggerHash = Animator.StringToHash(plungeAirTrigger);
        _plungeGroundTriggerHash = Animator.StringToHash(plungeGroundTrigger);
        _plungeGroundStateHash = Animator.StringToHash(plungeGroundTrigger);
        _hasPlungeGroundState = animator.HasState(0, _plungeGroundStateHash);

        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type != AnimatorControllerParameterType.Trigger)
                continue;
            if (p.nameHash == _plungeAirTriggerHash)
                _hasPlungeAirTrigger = true;
            else if (p.nameHash == _plungeGroundTriggerHash)
                _hasPlungeGroundTrigger = true;
        }
    }

    void ApplyPlungeAirAnim()
    {
        if (animator == null || !animator.isActiveAndEnabled || !_hasPlungeAirTrigger)
            return;
        if (animator.applyRootMotion)
            animator.applyRootMotion = false;
        ClearPlungeGroundTrigger();
        // 落下攻撃中は IsPlungeActive 側で通常着地を抑止。長時間タイマーは着地後も Grounded=false のままになる。
        OptionalPlayerCombatBridge.ClearNormalLandingSuppress();
        animator.SetTrigger(_plungeAirTriggerHash);
    }

    void ApplyPlungeLandingAnim()
    {
        if (genshinStyle)
        {
            // 原神風: 元の着地のアニメ（素手の hero_downPunchB）は跳んでいるようなポーズだった（2026-11-09 本人「落下した後まだ空中にいるモーション」）。
            // コントローラーの PlungeAir / PlungeGround は剣の 3 段目から切り出したクリップに差し替え済み（剣の向きは PlayerJumpPose が下へ）
            if (animator == null || !animator.isActiveAndEnabled)
                return;
            ClearPlungeAirTrigger();
            ClearPlungeGroundTrigger();
            // 着地のアニメ（hero_sword_plungeLand: 剣の 3 段目の着地のしゃがみ）。
            // ヒットストップ中はつなぎも遅くなるので、混ぜずに即座に切り替える
            if (_hasPlungeGroundState)
            {
                animator.Play(_plungeGroundStateHash, 0, 0f);
                animator.Update(0f);
            }
            return;
        }
        if (animator == null || !animator.isActiveAndEnabled || !_hasPlungeGroundTrigger)
            return;
        // 着地前に PlungeAir を落とさないと、Any State 遷移で空中モーションへ戻る。
        ClearPlungeAirTrigger();
        animator.SetTrigger(_plungeGroundTriggerHash);
    }

    void ReturnAnimatorFromPlunge()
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

    void ResolveAirHitShape(out Vector3 center, out float halfHeight)
    {
        halfHeight = airHitHeight * 0.5f;
        center = transform.position + Vector3.up * (halfHeight + 0.05f);
    }

    void ResolveLandingHitShape(out Vector3 center, out Vector3 halfExtents)
    {
        Vector3 flatForward = transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
            flatForward = Vector3.forward;
        flatForward.Normalize();

        if (genshinStyle)
        {
            float r = _plunging ? lowPlungeRadius : CurrentLandingRadius;
            center = transform.position + Vector3.up * (genshinLandingHeight * 0.5f);
            halfExtents = new Vector3(r, genshinLandingHeight * 0.5f, r);
            return;
        }

        center = transform.position
            + Vector3.up * (landingHeight * 0.5f)
            + flatForward * landingForwardOffset;
        halfExtents = new Vector3(landingRadius, landingHeight * 0.5f, landingRadius);
    }

    bool ReadAttackPressedThisFrame()
    {
        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return false;

        if (attackAction != null && attackAction.action != null
            && attackAction.action.WasPressedThisFrame())
            return true;

        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Attack))
            return true;

        if (!allowMouseFallback)
            return false;

        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.wasPressedThisFrame;
    }

    void UpdateHitRangeVisuals()
    {
        bool showAir = _plunging && _mover != null && _mover.IsInAir;
        bool showLanding = _plunging || PlayerAbsorbState.PlayerClockTime < _landingGizmoUntil;
        UpdateHitRangeGameViewLines(showAir, showLanding);
    }

    void UpdateHitRangeGameViewLines(bool showAir, bool showLanding)
    {
        if (!showHitRangeInGameView)
        {
            DisableHitRangeLines();
            return;
        }

        if (showAir)
        {
            ResolveAirHitShape(out Vector3 airCenter, out float halfH);
            Vector3 top = airCenter + Vector3.up * halfH;
            Vector3 bottom = airCenter - Vector3.up * halfH;
            int pointCount = BuildCapsuleWireStrip(top, bottom, airHitRadius, _capsuleLinePoints);
            EnsureHitRangeLine(ref _airRangeLine, ref _airRangeLineMaterial, "PlungeAirHitRangeGizmo");
            ApplyHitRangeLine(_airRangeLine, _capsuleLinePoints, pointCount, new Color(0.35f, 0.9f, 1f, 1f));
        }
        else if (_airRangeLine != null)
        {
            _airRangeLine.enabled = false;
        }

        if (showLanding)
        {
            ResolveLandingHitShape(out Vector3 landCenter, out Vector3 landHalf);
            Quaternion landRotation = Quaternion.LookRotation(transform.forward, Vector3.up);
            BuildBoxWireStrip(landCenter, landHalf, landRotation, _boxLinePoints);
            EnsureHitRangeLine(ref _landingRangeLine, ref _landingRangeLineMaterial, "PlungeLandingHitRangeGizmo");
            ApplyHitRangeLine(_landingRangeLine, _boxLinePoints, _boxLinePoints.Length, new Color(1f, 0.6f, 0.2f, 1f));
        }
        else if (_landingRangeLine != null)
        {
            _landingRangeLine.enabled = false;
        }
    }

    void DisableHitRangeLines()
    {
        if (_airRangeLine != null)
            _airRangeLine.enabled = false;
        if (_landingRangeLine != null)
            _landingRangeLine.enabled = false;
    }

    void EnsureHitRangeLine(ref LineRenderer line, ref Material material, string objectName)
    {
        if (line != null)
            return;

        var go = new GameObject(objectName);
        go.transform.SetParent(transform, false);
        go.hideFlags = HideFlags.DontSave;

        line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = false;
        line.numCapVertices = 0;
        line.numCornerVertices = 0;
        line.textureMode = LineTextureMode.Stretch;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.alignment = LineAlignment.View;

        Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        if (shader != null)
        {
            material = new Material(shader) { name = objectName + "Mat" };
            line.material = material;
        }
    }

    void ApplyHitRangeLine(LineRenderer line, Vector3[] points, int pointCount, Color color)
    {
        if (line == null || pointCount <= 1)
            return;

        line.enabled = true;
        line.widthMultiplier = hitRangeLineWidth;
        line.positionCount = pointCount;
        line.SetPositions(points);
        line.startColor = color;
        line.endColor = color;
    }

    static void BuildBoxWireStrip(Vector3 center, Vector3 halfExtents, Quaternion rotation, Vector3[] outPoints)
    {
        Vector3 he = halfExtents;
        Vector3 c0 = center + rotation * new Vector3(-he.x, -he.y, -he.z);
        Vector3 c1 = center + rotation * new Vector3(he.x, -he.y, -he.z);
        Vector3 c2 = center + rotation * new Vector3(he.x, -he.y, he.z);
        Vector3 c3 = center + rotation * new Vector3(-he.x, -he.y, he.z);
        Vector3 c4 = center + rotation * new Vector3(-he.x, he.y, -he.z);
        Vector3 c5 = center + rotation * new Vector3(he.x, he.y, -he.z);
        Vector3 c6 = center + rotation * new Vector3(he.x, he.y, he.z);
        Vector3 c7 = center + rotation * new Vector3(-he.x, he.y, he.z);

        outPoints[0] = c0;
        outPoints[1] = c1;
        outPoints[2] = c2;
        outPoints[3] = c3;
        outPoints[4] = c0;
        outPoints[5] = c4;
        outPoints[6] = c5;
        outPoints[7] = c6;
        outPoints[8] = c7;
        outPoints[9] = c4;
        outPoints[10] = c5;
        outPoints[11] = c1;
        outPoints[12] = c2;
        outPoints[13] = c6;
        outPoints[14] = c7;
        outPoints[15] = c3;
    }

    static int BuildCapsuleWireStrip(Vector3 top, Vector3 bottom, float radius, Vector3[] outPoints)
    {
        Vector3 axis = top - bottom;
        if (axis.sqrMagnitude < 1e-6f)
            axis = Vector3.up;
        else
            axis.Normalize();

        Vector3 reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
        Vector3 right = Vector3.Cross(axis, reference).normalized;
        Vector3 forward = Vector3.Cross(right, axis).normalized;

        int idx = 0;
        for (int i = 0; i <= CapsuleRingSegments; i++)
        {
            float angle = i * (Mathf.PI * 2f / CapsuleRingSegments);
            Vector3 offset = (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius;
            outPoints[idx++] = bottom + offset;
        }

        outPoints[idx++] = top + right * radius;

        for (int i = 0; i <= CapsuleRingSegments; i++)
        {
            float angle = i * (Mathf.PI * 2f / CapsuleRingSegments);
            Vector3 offset = (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius;
            outPoints[idx++] = top + offset;
        }

        for (int i = 0; i < 4; i++)
        {
            float angle = i * (Mathf.PI * 0.5f);
            Vector3 offset = (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius;
            outPoints[idx++] = bottom + offset;
            outPoints[idx++] = top + offset;
        }

        return idx;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (!drawHitGizmos)
            return;

        bool showAir = _plunging && _mover != null && _mover.IsInAir;
        bool showLanding = _plunging || PlayerAbsorbState.PlayerClockTime < _landingGizmoUntil;
        bool previewInEditMode = !Application.isPlaying;

        if (showAir || previewInEditMode)
        {
            ResolveAirHitShape(out Vector3 airCenter, out float halfH);
            Gizmos.color = new Color(0.3f, 0.85f, 1f, showAir ? 1f : 0.45f);
            DrawWireCapsuleGizmo(airCenter + Vector3.up * halfH, airCenter - Vector3.up * halfH, airHitRadius);
        }

        if (showLanding || previewInEditMode)
        {
            ResolveLandingHitShape(out Vector3 landCenter, out Vector3 landHalf);
            Gizmos.color = new Color(1f, 0.55f, 0.15f, showLanding ? 1f : 0.45f);
            Matrix4x4 prevMatrix = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(landCenter, Quaternion.LookRotation(transform.forward, Vector3.up), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, landHalf * 2f);
            Gizmos.matrix = prevMatrix;
        }
    }

    static void DrawWireCapsuleGizmo(Vector3 top, Vector3 bottom, float radius)
    {
        Gizmos.DrawWireSphere(top, radius);
        Gizmos.DrawWireSphere(bottom, radius);
    }
#endif
}
