using UnityEngine;

/// <summary>
/// Attack トリガー送出・ロコモ／警戒ゲート。
/// </summary>
public partial class EnemyController
{
    [Header("Animator 攻撃")]
    [Tooltip("ON のとき、プレイヤーが警戒ゾーン内にいるときだけ Attack トリガーを送る。")]
    [SerializeField] bool requireEnemyAlertZoneForAnimatorAttack;
    [Tooltip("Idle / Walk 再生中は Attack を送らない（Run からのみ振りたいとき）。")]
    [SerializeField] bool disallowIdleAndWalkLocomotionForAnimatorAttack;
    [Tooltip("ON: Attack 送出は子の Melee hitbox（赤枠）にプレイヤーが触れる／極近いときだけ。OFF 時のみ距離円。")]
    [SerializeField] bool useMeleeHitboxForAnimatorAttackDispatch = true;
    [Tooltip("ヒットボックス表面とプレイヤー probe の XZ 隙間がこの値以下なら「届く」。")]
    [SerializeField, Min(0f)] float meleeDispatchHitboxSlackMeters = 0.22f;
    [Tooltip("静止ポーズの当たり枠が小さいときの bounds 拡張（m）。実際の赤枠より少しだけ甘くする。")]
    [SerializeField, Min(0f)] float meleeDispatchHitboxBoundsPadding = 0.12f;
    [SerializeField, Range(5f, 89f)] float meleeDispatchHitboxMaxAngleDegrees = 38f;

    [Header("攻撃後隙")]
    [Tooltip("ヒットボックスが閉じた後、攻撃モーションが終わるまでアニメーターをこの速度で再生（後隙）。0 で無効。")]
    [SerializeField, Min(0f)] float attackAfterlagAnimatorSpeed = 0.2f;

    [Header("攻撃テンポ（単一ゲート）")]
    [Tooltip("攻撃を出せる最短間隔（秒）。すべての攻撃決定者（TwinDriver / 周回コミット / CombatAI）はこのゲート越しに発火し、クールダウンをここで一元管理する。")]
    [SerializeField, Min(0f)] float attackCooldownSeconds = 1.5f;

    MeleeDamageHitbox _cachedEnemyMeleeHitbox;
    bool _hitWindowWasActive;
    bool _afterlagActive;
    float _nextAttackAllowedTime;

    /// <summary>単一ゲートのクールダウン中か（決定者はこれを見て要求を控えられる）。</summary>
    public bool IsAttackOnCooldown => Time.time < _nextAttackAllowedTime;

    /// <summary>
    /// 突進など Animator Attack 以外の攻撃で、同一ゲートのクールダウンと移動ホールドだけ消費する。
    /// </summary>
    public void RegisterExternalAttackConsumed(float cooldownOverrideSeconds = -1f)
    {
        float cd = cooldownOverrideSeconds > 0f
            ? cooldownOverrideSeconds
            : attackCooldownSeconds;
        _nextAttackAllowedTime = Time.time + Mathf.Max(0.05f, cd);
        RegisterNonParryAttackMovementHold();
    }

    /// <summary>
    /// 攻撃発火の唯一の入口。クールダウンを一元管理し、可能なら <see cref="TryDispatchAnimatorAttack"/> を叩く。
    /// 決定者（ドライバ・周回・CombatAI）は自前のクールダウンを持たず、ここを叩くだけにする。
    /// </summary>
    /// <param name="skipRangeCheck">ドライバ側で射程検証済みのとき true。</param>
    /// <returns>実際に Attack トリガーを送ったら true。</returns>
    public bool RequestAnimatorAttack(bool skipRangeCheck = false)
    {
        if (Time.time < _nextAttackAllowedTime)
            return false;

        bool fired = TryDispatchAnimatorAttack(out _, skipRangeCheck);
        if (fired)
            _nextAttackAllowedTime = Time.time + Mathf.Max(0.05f, attackCooldownSeconds);
        else
            _nextAttackAllowedTime = Mathf.Max(
                _nextAttackAllowedTime,
                Time.time + Mathf.Clamp(attackCooldownSeconds * 0.25f, 0.12f, 0.5f));
        return fired;
    }

    /// <summary>Nav 追跡時は Agent、それ以外は MoveRoot。</summary>
    public Transform ResolveMeleeDispatchProbeRoot()
    {
        var twin = this.GetComponentOrNull<EnemyNavMeshSimpleTwinDriver>()
            ?? GetComponentInChildren<EnemyNavMeshSimpleTwinDriver>(true)
            ?? GetComponentInParent<EnemyNavMeshSimpleTwinDriver>();
        if (twin != null && twin.isActiveAndEnabled)
            return twin.ResolveStrikeProbeRoot();
        Transform move = ResolvedMoveRoot();
        return move != null ? move : transform;
    }

    /// <summary>Attack 送出可否（ヒットボックス優先、無いときだけ距離円）。</summary>
    public bool IsPlayerWithinMeleeDispatchRange(
        Transform player,
        Transform probeRoot,
        float reachInsetMeters = 0.55f,
        float maxAngleDegrees = 35f,
        float maxLateralMeters = 0.45f)
    {
        if (player == null || probeRoot == null)
            return false;

        if (useMeleeHitboxForAnimatorAttackDispatch
            && TryResolveEnemyMeleeHitCollider(out Collider hitCol)
            && ShouldUseMeleeHitboxColliderForDispatch(hitCol)
            && IsPlayerNearMeleeHitboxForDispatch(player, hitCol, probeRoot))
            return true;

        return IsPlayerWithinMeleeStrikeDispatchRange(
            player, probeRoot, reachInsetMeters, maxAngleDegrees, maxLateralMeters);
    }

    /// <summary>
    /// 窓 OFF・コライダー無効・bounds が極小のときは距離円フォールバック（Banja 等の静止ヒットボックス対策）。
    /// </summary>
    bool ShouldUseMeleeHitboxColliderForDispatch(Collider hitCol)
    {
        if (hitCol == null || !hitCol.enabled)
            return false;
        if (_cachedEnemyMeleeHitbox != null && !_cachedEnemyMeleeHitbox.IsHitWindowActive)
            return false;

        Vector3 ext = hitCol.bounds.extents;
        float planar = Mathf.Max(ext.x, ext.z);
        return planar >= 0.12f;
    }

    bool TryResolveEnemyMeleeHitCollider(out Collider hitCol)
    {
        hitCol = null;
        if (_cachedEnemyMeleeHitbox == null)
        {
            MeleeDamageHitbox[] all = GetComponentsInChildren<MeleeDamageHitbox>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].CurrentRole == MeleeDamageHitbox.Role.EnemyAttacksPlayer)
                {
                    _cachedEnemyMeleeHitbox = all[i];
                    break;
                }
            }
        }

        if (_cachedEnemyMeleeHitbox == null)
            return false;

        hitCol = _cachedEnemyMeleeHitbox.HitCollider;
        return hitCol != null;
    }

    static Vector3 ResolvePlayerDispatchProbeWorld(Transform player)
    {
        if (player == null)
            return Vector3.zero;
        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc != null && cc.enabled)
            return cc.bounds.center;
        return player.position;
    }

    bool IsPlayerNearMeleeHitboxForDispatch(Transform player, Collider hitCol, Transform probeRoot)
    {
        Vector3 probe = ResolvePlayerDispatchProbeWorld(player);
        Bounds b = hitCol.bounds;
        float pad = Mathf.Max(0f, meleeDispatchHitboxBoundsPadding);
        if (pad > 1e-5f)
            b.Expand(pad);

        Vector3 closest = b.ClosestPoint(probe);
        Vector3 gap = probe - closest;
        gap.y = 0f;
        float slack = Mathf.Max(0.02f, meleeDispatchHitboxSlackMeters);
        if (gap.sqrMagnitude > slack * slack)
            return false;

        Vector3 to = probe - probeRoot.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-8f)
            return true;

        Vector3 fwd = probeRoot.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-8f)
            return false;
        fwd.Normalize();
        float minDot = Mathf.Cos(Mathf.Clamp(meleeDispatchHitboxMaxAngleDegrees, 5f, 89f) * Mathf.Deg2Rad);
        return Vector3.Dot(fwd, to.normalized) >= minDot;
    }

    /// <summary>
    /// Animator Attack 送出用の近接射程（<see cref="attackRange"/> より手前で要求）。ヒットボックス無し敵のフォールバック。
    /// </summary>
    public bool IsPlayerWithinMeleeStrikeDispatchRange(
        Transform player,
        Transform probeRoot,
        float reachInsetMeters = 0.38f,
        float maxAngleDegrees = 42f,
        float maxLateralMeters = 0.55f)
    {
        if (player == null || probeRoot == null)
            return false;

        float strike = attackRange > 0.01f ? attackRange : Mathf.Max(0.5f, stopDistance);
        float maxDist = Mathf.Max(0.35f, strike - Mathf.Max(0f, reachInsetMeters));

        Vector3 to = player.position - probeRoot.position;
        to.y = 0f;
        float distSq = to.sqrMagnitude;
        float maxSq = maxDist * maxDist;
        if (distSq > maxSq)
            return false;
        if (distSq < 1e-8f)
            return true;

        Vector3 flatTo = to.normalized;
        Vector3 fwd = probeRoot.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-8f)
            return false;
        fwd.Normalize();

        float minDot = Mathf.Cos(Mathf.Clamp(maxAngleDegrees, 5f, 89f) * Mathf.Deg2Rad);
        if (Vector3.Dot(fwd, flatTo) < minDot)
            return false;

        float forwardReach = Vector3.Dot(to, fwd);
        if (forwardReach > maxDist)
            return false;

        Vector3 lateral = to - fwd * forwardReach;
        float latMax = Mathf.Max(0.05f, maxLateralMeters);
        return lateral.sqrMagnitude <= latMax * latMax;
    }

    /// <summary>
    /// ロコモーション／警戒／攻撃遷移中ゲートを通したうえで Attack トリガーを送る。
    /// </summary>
    public bool TryDispatchAnimatorAttack() => TryDispatchAnimatorAttack(out _, skipRangeCheck: false);

    /// <summary>失敗時は <paramref name="failureReason"/> にブロック理由（デバッグ用）。</summary>
    /// <param name="skipRangeCheck">true のとき射程チェックをスキップ（ドライバー側で検証済みの場合）。</param>
    public bool TryDispatchAnimatorAttack(out string failureReason, bool skipRangeCheck = false)
    {
        failureReason = null;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            failureReason = "downed_or_stunned";
            return false;
        }

        if (string.IsNullOrEmpty(attackTriggerName))
        {
            failureReason = "attack_trigger_name_empty";
            return false;
        }

        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
        {
            failureReason = "animator_unavailable";
            return false;
        }

        if (IsAttackDispatchAnimationStillPlaying(anim))
        {
            failureReason = "attack_anim_still_playing";
            return false;
        }

        Transform player = ResolvedPlayer();
        Transform probeRoot = ResolveMeleeDispatchProbeRoot();
        if (player == null)
        {
            failureReason = "no_player";
            return false;
        }

        if (!skipRangeCheck && !IsPlayerWithinMeleeDispatchRange(player, probeRoot))
        {
            failureReason = useMeleeHitboxForAnimatorAttackDispatch
                ? "player_outside_melee_hitbox"
                : "out_of_melee_dispatch_range";
            return false;
        }

        if (!PassesAnimatorAttackDesignerGates(out string gateReason))
        {
            failureReason = gateReason;
            return false;
        }

        SnapFacingTowardPlayerForAttackDispatch();

        anim.ResetTrigger(attackTriggerName);
        anim.SetTrigger(attackTriggerName);
        RegisterNonParryAttackMovementHold();
        return true;
    }

    /// <summary>TryDispatch が false のときの理由（ロコモ／警戒ゲート含む）。</summary>
    public string DescribeAnimatorAttackDispatchBlockReason()
    {
        return TryDispatchAnimatorAttack(out string reason) ? "ok" : (reason ?? "unknown");
    }

    public bool PassesAnimatorAttackDesignerGates() => PassesAnimatorAttackDesignerGates(out _);

    bool PassesAnimatorAttackDesignerGates(out string failureReason)
    {
        failureReason = null;
        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
        {
            failureReason = "animator_unavailable";
            return false;
        }

        if (requireEnemyAlertZoneForAnimatorAttack)
        {
            if (alertOrbitMovement == null || !alertOrbitMovement.IsPlayerCurrentlyInAlertZone())
            {
                failureReason = "not_in_alert_zone";
                return false;
            }
        }

        int layer = simpleAttackLocomotionClipLayer;
        if (disallowIdleAndWalkLocomotionForAnimatorAttack)
        {
            if (EnemyAnimatorLocomotionEval.IsEnemyLocomotionIdleWalkOrRun(
                    anim,
                    layer,
                    simpleAttackLocomotionIdleSubstring,
                    simpleAttackLocomotionWalkSubstring,
                    runSubstring: ""))
            {
                failureReason = "locomotion_idle_walk_blocked";
                return false;
            }
        }
        else if (requireIdleOrWalkLocomotionForSimpleAttackTrigger)
        {
            if (!EnemyAnimatorLocomotionEval.IsEnemyLocomotionIdleWalkOrRun(
                    anim,
                    layer,
                    simpleAttackLocomotionIdleSubstring,
                    simpleAttackLocomotionWalkSubstring,
                    simpleAttackLocomotionRunSubstring))
            {
                failureReason = "locomotion_not_idle_walk_run";
                return false;
            }
        }

        return true;
    }

    bool IsAnimatorAttackTimelineHaltedForWait(Animator anim)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return true;

        const float epsilon = 0.01f;
        if (anim.updateMode == AnimatorUpdateMode.UnscaledTime)
            return Mathf.Abs(anim.speed) < epsilon;
        return Mathf.Abs(anim.speed) * Mathf.Max(Time.timeScale, 0f) < epsilon;
    }

    bool IsAttackDispatchAnimationStillPlaying(Animator anim)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        int layer = Mathf.Clamp(attackFacingAnimatorLayer, 0, Mathf.Max(0, anim.layerCount - 1));

        if (IsAnimatorAttackTimelineHaltedForWait(anim))
            return false;

        if (!EnemyAnimatorLocomotionEval.IsEnemyAttackLikeCurrentOrIncoming(
                anim, layer, attackFacingStateTag, attackFacingClipKeyword))
            return false;

        if (anim.IsInTransition(layer))
            return true;

        if (!EnemyAnimatorLocomotionEval.IsAttackLikeStateEnemy(anim, layer, attackFacingStateTag, attackFacingClipKeyword))
            return true;

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(layer);
        return st.normalizedTime < 0.995f;
    }

    bool ExecuteAnimatorAttackTrigger(Animator anim) => TryDispatchAnimatorAttack(out _);

    void CleanupAnimatorAttackDispatchOnDisable()
    {
        if (_afterlagActive)
        {
            Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
            if (anim != null) anim.speed = 1f;
            _afterlagActive = false;
        }
        _hitWindowWasActive = false;
    }

    internal void TickAttackAfterlag()
    {
        if (attackAfterlagAnimatorSpeed <= 0f)
            return;

        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
            return;

        bool attackPlaying = IsAttackDispatchAnimationStillPlaying(anim);
        if (!attackPlaying)
        {
            if (_afterlagActive)
            {
                anim.speed = 1f;
                _afterlagActive = false;
            }
            _hitWindowWasActive = false;
            return;
        }

        TryResolveEnemyMeleeHitCollider(out _);
        bool hitWindowNow = _cachedEnemyMeleeHitbox != null && _cachedEnemyMeleeHitbox.IsHitWindowActive;

        if (hitWindowNow)
        {
            _hitWindowWasActive = true;
            if (_afterlagActive)
            {
                anim.speed = 1f;
                _afterlagActive = false;
            }
        }
        else if (_hitWindowWasActive && !_afterlagActive)
        {
            _afterlagActive = true;
            anim.speed = attackAfterlagAnimatorSpeed;
        }
    }

    /// <summary>次の Attack 開始直前にプレイヤー方向へ向きを合わせる（TwinDriver からも呼ぶ）。</summary>
    public void SnapFacingTowardPlayerForAttackDispatch()
    {
        Transform player = ResolvedPlayer();
        Transform facing = ResolvedFacingRoot();
        if (player == null || facing == null)
            return;

        Vector3 to = player.position - facing.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-8f)
            return;

        Quaternion targetRot = Quaternion.LookRotation(to.normalized, Vector3.up);
        if (Mathf.Abs(facingYawOffsetDegrees) > 0.01f)
            targetRot = Quaternion.AngleAxis(facingYawOffsetDegrees, Vector3.up) * targetRot;
        ApplyFacingWorldRotation(facing, targetRot);
        Physics.SyncTransforms();
    }
}
