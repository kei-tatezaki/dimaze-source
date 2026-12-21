using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「流れ」部分: 突進の開始・回り込み → 予兆 → 突進 → 硬直のコルーチン・中断と後片付け。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    /// <summary>攻撃命令を消費して突進一連を開始。成功時 true。</summary>
    public bool TryBeginCharge(Transform player) => TryBeginCharge(player, ignoreMinDistance: false);

    /// <summary>
    /// 攻撃命令を消費して突進一連を開始。成功時 true。
    ///
    /// <paramref name="ignoreMinDistance"/> を true にすると「助走が足りない」制限だけを外す。
    /// 至近距離では本来 <see cref="commitMinDistance"/> で弾くが、壁を背負って下がれない等で
    /// 間合いを取り直せないとき、AI 側が攻撃も移動もできない硬直に落ちる。
    /// その最後の逃げ道としてだけ使うこと（常用すると予兆を見せ切れない突進になる）。
    /// </summary>
    public bool TryBeginCharge(Transform player, bool ignoreMinDistance)
    {
        if (!isActiveAndEnabled || IsBusy || player == null)
            return false;
        if (IsMagicLocked)
            return false;
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            return false;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return false;
        if (vitality != null && vitality.IsDead)
            return false;
        if (enemyController != null && enemyController.IsAttackOnCooldown)
            return false;

        // 自己バフの詠唱中は突進しない。詠唱は攻撃クールダウンを消費しないので、
        // ここで見ないと構えの途中で突進が上書きして、
        // <b>奪える窓が消える</b>（プレイヤーが渦を置きに行った先で敵が消える）。
        if (_berserkCasterResolved == false)
        {
            _berserkCasterResolved = true;
            _berserkCaster = GetComponent<EnemyBerserkCaster>();
        }
        if (_berserkCaster != null && _berserkCaster.IsCasting)
            return false;

        float dist = PlanarDistance(player.position);
        if (dist > commitMaxDistance + 0.05f)
            return false;

        // 至近距離では突進させない。助走が無いと溜めを見せ切る前に当たってしまい、
        // プレイヤーからは「前動作なしで一瞬で詰められた」ようにしか見えない。
        if (!ignoreMinDistance && dist < commitMinDistance)
            return false;

        if (_routine != null)
            StopCoroutine(_routine);

        LogCharge("TryBeginCharge OK dist=" + dist.ToString("F2") + (ignoreMinDistance ? " (minDist ignored)" : ""));
        // カメラ演出は「プレイヤーからどれだけ近いか」で強さを決めるので、
        // 突進の途中でも参照できるように狙った相手を覚えておく。
        _chargeTarget = player;
        _routine = StartCoroutine(CoChargeSequence(player));
        return true;
    }

    /// <summary>この突進が狙っている相手。カメラ演出の距離減衰にだけ使う。</summary>
    Transform ResolvePlayerTransform() => _chargeTarget;

    /// <summary>
    /// この1回の突進で実際に走る距離。
    ///
    /// <para>
    /// 固定距離のままだと、近い相手に撃ったときそのぶん通り越す。
    /// 3m の相手に 6m 走れば 3m 先まで抜けて背中を見せることになり、
    /// 当たっても当たらなくても、突進として成立しない。
    /// 狙いを定めた時点の間合いに<b>踏み抜き分</b>だけ足した距離を走る。
    /// </para>
    ///
    /// <para>
    /// 上限は <c>dashCommitDistance</c>。遠すぎる相手に無限に伸びると、
    /// 予兆レーンの長さと実際の到達点が食い違う。
    /// </para>
    /// </summary>
    float ResolveDashCommitDistance()
    {
        if (_dashLengthLocked)
            return _lockedDashDistance;
        if (!adaptDashDistanceToTarget)
            return dashCommitDistance;

        Transform target = ResolvePlayerTransform();
        if (target == null)
            return dashCommitDistance;

        Vector3 flat = target.position - transform.position;
        flat.y = 0f;
        float want = flat.magnitude + dashOverrunMeters;

        // 短すぎる突進は「踏み出す前に終わる」ので、判定が開く距離は必ず超えさせる。
        float floor = hitWindowOpenAfterTraveled + Mathf.Max(0.4f, dashOverrunMeters * 0.5f);
        return Mathf.Clamp(want, floor, dashCommitDistance);
    }

    /// <summary>突進の向きがプレイヤーへ向いているか。</summary>
    bool IsDashAimedAt(Transform player)
    {
        if (player == null)
            return false;

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < 1e-6f)
            return true;

        Vector3 dash = _dashDir;
        dash.y = 0f;
        if (dash.sqrMagnitude < 1e-6f)
            return false;

        return Vector3.Dot(dash.normalized, toPlayer.normalized) >= cameraFeedbackAimDotMin;
    }

    IEnumerator CoChargeSequence(Transform player)
    {
        bool consumedCooldown = false;
        _dashLengthLocked = false;
        _selfInflictedStunUntil = float.NegativeInfinity;
        try
        {
            if (enemyController != null)
            {
                enemyController.RegisterExternalAttackConsumed(attackCooldownSeconds);
                enemyController.BeginChaseTranslationExternalLock("spinCharge");
                _locomotionLockHeld = true;
                consumedCooldown = true;
            }

            PrepareAgentForScriptedMove();

            if (meleeHitbox == null)
            {
                meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
                EnsureDashMeleeHitbox();
            }

            if (enableFlankBeforeTelegraph && flankSeconds > 0.01f)
            {
                _phase = ChargePhase.Flank;
                yield return CoFlank(player, flankSeconds);
            }

            if (player == null || EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
                yield break;

            int repeats = Mathf.Max(1, chargeRepeatCount);
            for (int index = 0; index < repeats; index++)
            {
                bool isFirstCharge = index == 0;
                bool isLastCharge = index == repeats - 1;

                _phase = ChargePhase.Telegraph;
                SetHitboxAnimatorSyncEnabled(false);
                FacePlanar(player.position);
                StopAgentHard();

                // 初回はフル予兆。2回目以降は開始直後に狙いを固定する短い再照準（赤レーンは毎回出す）。
                _windCircleAbsorbed = false;
                yield return CoTelegraph(
                    player,
                    isFirstCharge ? telegraphSeconds : betweenChargeReAimSeconds,
                    isFirstCharge ? aimLockAtTelegraphNormalized : 0f);

                if (_windCircleAbsorbed)
                {
                    // 吸われた: 吸収で往なしたときと同じ大きな隙（反撃の時間）。
                    _phase = ChargePhase.Idle;
                    if (showConfusedMarkOnAbsorb)
                        EnemyConfusedMark.Show(transform);
                    if (vitality != null)
                        vitality.TryBeginForcedTimedStun(Mathf.Max(missRecoverSeconds, absorbWhiffStunSeconds));
                    yield break;
                }

                if (player == null || IsInterruptedByExternalState())
                    yield break;

                if (_dashDir.sqrMagnitude < 0.01f)
                    LockDashDirectionFromWorldPoint(player != null ? player.position : transform.position + transform.forward);

                yield return CoDashOnce();

                if (_hitWallDuringDash)
                {
                    SpawnWallHitVfx(_lastWallHitPoint, _lastWallHitNormal);
                    if (windRush)
                    {
                        // 風のバリアが壁で割れる（2026-10-28 本人）
                        if (_windFx != null)
                            _windFx.ShatterBarrier(_lastWallHitPoint);
                        WindRushFx.PlayImpact(_lastWallHitPoint, _dashDir, windBodyRadius * 0.8f, rushElement);
                    }
                    PlayDashImpactSfx(_lastWallHitPoint);
                    yield return CoWallImpactReaction();
                }
                else if (_hitPlayerDuringDash)
                {
                    PlayDashImpactSfx(transform.position);
                    // 氷の突進に当たると冷える（2026-10-28 水 → 氷）。プレイヤーは冷え 1 で凍る設定なので、
                    // 1 層の敵で毎回凍らせると重い。既定は OFF（chillPlayerOnIceRushHit）
                    if (chillPlayerOnIceRushHit && windRush && rushElement == RushElement.Ice && player != null)
                        FrostStatus.ApplyChill(player.gameObject, 1);
                    // 炎の突進に当たると火傷（2026-11-16 本人「炎に当たったら火傷状態に」）
                    if (windRush && rushElement == RushElement.Fire && player != null)
                        FireBurn.Apply(player.GetComponentInParent<Health>() ?? player.GetComponentInChildren<Health>(), transform);
                    // 草の突進（緑）に当たると種が刺さる（2026-11-16 本人「草属性の突進を受けたら Player にも草が生える」）
                    if (windRush && rushElement == RushElement.Wind && player != null)
                        GrassSeed.Plant(player.GetComponentInParent<Health>() ?? player.GetComponentInChildren<Health>(), transform, dashFixedDamage > 0f ? dashFixedDamage : 40f);
                    // 風の突進がプレイヤーに当たった瞬間（2026-10-15）。当たった体の中心で弾ける。
                    if (windRush)
                    {
                        Vector3 at = player != null ? player.position + Vector3.up * 1.0f : transform.position + _dashDir * 0.8f + Vector3.up * windCenterHeight;
                        // 当たった瞬間、風のバリアが割れて飛び散る（2026-10-28 本人「バリアが割れる感じに」）
                        if (_windFx != null)
                            _windFx.ShatterBarrier(at);
                        WindRushFx.PlayImpact(at, _dashDir, windBodyRadius * 0.9f, rushElement);
                    }
                }

                if (!isLastCharge)
                {
                    // 連鎖を打ち切るのは吸収されたときだけ。
                    // 壁激突・ヒット・空振り・射程外はいずれも続行する。
                    if (!_hitPlayerDuringDash && _playerAbsorbedDuringDash && vitality != null)
                    {
                        _phase = ChargePhase.Idle;
                        vitality.TryBeginForcedTimedStun(Mathf.Max(missRecoverSeconds, absorbWhiffStunSeconds));
                        yield break;
                    }

                    yield return CoBetweenChargeStun();
                    continue;
                }

                // 最終段を撃ち終えたあとの、必ず入る大きな隙。
                if (comboEndStunSeconds > 0.01f)
                {
                    _phase = ChargePhase.Idle;
                    if (vitality != null)
                        vitality.TryBeginForcedTimedStun(comboEndStunSeconds);
                    yield break;
                }

                // 従来どおりの単発決着（chargeRepeatCount=1 の既存敵はここを通る）。
                if (_hitWallDuringDash)
                {
                    _phase = ChargePhase.Idle;
                    if (vitality != null)
                        vitality.TryBeginForcedTimedStun(wallStunSeconds);
                    BeginWallStunPose(wallStunSeconds);
                    if (showConfusedMarkOnWallCrash)
                        EnemyConfusedMark.Show(transform);
                    WallCrashed?.Invoke(this, wallStunSeconds);
                    LogCharge("壁ヒットスタン " + wallStunSeconds.ToString("F1") + "秒 要求");
                    yield break;
                }

                if (!_hitPlayerDuringDash)
                {
                    if (_playerAbsorbedDuringDash && vitality != null)
                    {
                        // 吸収で往なされた突進は、通常の空振りより大きな隙（スタン）で反撃を許す。
                        _phase = ChargePhase.Idle;
                        float stun = Mathf.Max(missRecoverSeconds, absorbWhiffStunSeconds);
                        vitality.TryBeginForcedTimedStun(stun);
                        LogCharge("吸収スタン " + stun.ToString("F1") + "秒 要求 / 実際にスタン中か="
                            + EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform));
                        yield break;
                    }

                    _phase = ChargePhase.MissRecover;
                    StopAgentHard();
                    PlayLandingImpact();
                    float recoverEnd = Time.time + missRecoverSeconds;
                    while (Time.time < recoverEnd)
                        yield return null;
                }
                else
                {
                    // 当たった場合の硬直。これが無いと、命中してもフレームを1つも消費せずに
                    // 突進が終わり、すぐ次の突進に入れてしまう。
                    // ゼロ距離だと「0.45m 進んで即命中 → 即終了 → また突進」が延々続く。
                    _phase = ChargePhase.MissRecover;
                    StopAgentHard();
                    PlayLandingImpact();
                    LogCharge("命中硬直 " + hitRecoverSeconds.ToString("F2") + "秒");
                    float hitRecoverEnd = Time.time + Mathf.Max(0.05f, hitRecoverSeconds);
                    while (Time.time < hitRecoverEnd)
                        yield return null;
                }
            }
        }
        finally
        {
            CleanupAfterCharge(consumedCooldown);
            _routine = null;
            _phase = ChargePhase.Idle;
        }
    }

    /// <summary>突進1回ぶん。移動・ヒット窓・残像・SE と、その後始末までを担当する。</summary>
    IEnumerator CoDashOnce()
    {
        _phase = ChargePhase.Dash;
        _hitPlayerDuringDash = false;
        _hitWallDuringDash = false;
        _playerAbsorbedDuringDash = false;
        _wallsChippedThisDash.Clear();
        DestroyGroundMarker();

        // 予兆レーンは突進開始と同時に消さず、フェードで残す。
        // 一番速く動く 0.3 秒間の手掛かりがゼロになると、敵が瞬間移動したように見える。
        if (keepPathMarkerDuringDash && _laneTelegraph != null)
            StartCoroutine(CoDisposeLaneTelegraphAfter(pathMarkerDashFadeSeconds));
        else if (keepPathMarkerDuringDash && _pathMarker != null)
            StartCoroutine(CoFadeOutPathMarker());
        else
            DestroyPathMarker();

        // 溜めきった形から、前へ弾ける形へ切り替える。
        // ここでは exit ステートへ戻さない。直後の SetSpinChargingAnimator(true) が
        // 突進ステートへ遷移させるので、戻すと 1 フレーム分だけ余計な遷移が挟まる。
        EndWindupClip(returnToExitState: false);
        _anticipation01 = 0f;

        // 突進クリップ（SpinCharge）がある敵では、手続きポーズを乗せない。
        // クリップ側で既に mushroom_root を傾けて回しているので、
        // そこへ更に傾き・スケールを足すと二重にかかって破綻する。
        _dashPoseTimer = useWindupClip && !windRush ? 0f : dashPoseReleaseSeconds;

        SetSpinChargingAnimator(true);
        // 吹け上がりきった瞬間に切って、発進の走行音へ受け渡す。
        StopRevSfx();
        PlayDashSpinSfx();

        // ニトロ一発＋走行トレイル開始。発進フレームで鳴らすこと。
        // 1フレームでも遅れると、動き出してから点火したように見える。
        if (dashSpeedFx != null)
            dashSpeedFx.PlayLaunch(_dashDir);
        LaunchWind();

        TryPlayLaunchCameraFeedback();

        CacheAfterimageSource();
        _nextAfterimageTime = 0f;
        ApplyDashHitboxOverride(true);
        FaceDashDirection();

        // 当たり判定はここでは開かない。敵がまだ溜めの位置にいるうちに
        // 半径 1.47m のカプセルが出現すると、離れていても当たり、
        // 吸収も突進の見た目より先に成立してしまう。
        // 実際に hitWindowOpenAfterTraveled ぶん進んでから開く。
        bool hitWindowOpened = false;
        if (hitWindowOpenAfterTraveled <= 0f && meleeHitbox != null)
        {
            BeginDashHitWindow();
            hitWindowOpened = true;
        }

        // 走る距離は狙いを定めた時点の間合いから決める。
        // 固定距離のままだと、近い相手に撃ったとき必ず通り越して背中を見せる。
        float commitDistance = ClampDashToNavMeshEdge(ResolveDashCommitDistance());

        float dashDurationLimit = Mathf.Max(
            dashMaxSeconds,
            commitDistance / Mathf.Max(1f, dashSpeed) + 0.08f);
        float dashEnd = Time.time + dashDurationLimit;
        float traveled = 0f;

        while (Time.time < dashEnd && traveled < commitDistance)
        {
            if (vitality != null && vitality.IsDead)
                break;
            if (dashSuperArmor && vitality != null)
                vitality.SuppressHitReactionFor(0.25f);

            float dt = Time.deltaTime;
            if (dt > 1e-4f)
            {
                float stepLen = dashSpeed * dt;
                if (traveled + stepLen > commitDistance)
                    stepLen = commitDistance - traveled;

                if (ProbeWallHit(_dashDir, stepLen, out float allowed, out _lastWallHitNormal))
                {
                    // 魔法壁なら削る。割り切ったら止まらずにこのまま進む（2026-10-18）。
                    if (TryChipMagicWallDuringDash(_lastProbeCollider))
                        continue;

                    _hitWallDuringDash = true;

                    // 壁の手前まで「自分の位置から前へ」進めるだけ。座標の代入はしない。
                    if (allowed > 1e-4f)
                    {
                        ApplyDashStep(_dashDir * allowed);
                        traveled += allowed;
                    }

                    // VFX / SE 用の接触点も自分の位置から作る。
                    _lastWallHitPoint = transform.position
                        + _dashDir * Mathf.Max(0.05f, wallProbeRadius)
                        + Vector3.up * Mathf.Max(0.55f, (agent != null ? agent.height : 1.6f) * 0.45f);

                    LogCharge("壁で停止 traveled=" + traveled.ToString("F2")
                        + " allowed=" + allowed.ToString("F3"));
                    break;
                }

                // 移動を細かく刻んで、その都度当たりを見る。
                //
                // 当たり判定は「今この瞬間の重なり」しか見ないので、1フレームの移動量が
                // 判定の厚みを超えると相手を<b>跨いで通過</b>する。
                // 速度13m/s・60fps なら1フレーム0.22m 進むのに、剣に付いた判定は
                // 進行方向へ 0.17m しかない ―― この差がそのまますり抜けになる。
                int subSteps = Mathf.Max(1, Mathf.CeilToInt(stepLen / Mathf.Max(0.02f, maxHitCheckStepMeters)));
                float subLen = stepLen / subSteps;
                bool steepStop = false;
                for (int s = 0; s < subSteps; s++)
                {
                    // 急すぎる上り（崖・高い段）は壁と同じに止まる（地面に潜らない）
                    if (followGroundDuringDash && IsDashGroundTooSteep(_dashDir * subLen))
                    {
                        _hitWallDuringDash = true;
                        _lastWallHitNormal = -_dashDir;
                        _lastWallHitPoint = transform.position
                            + _dashDir * Mathf.Max(0.05f, wallProbeRadius)
                            + Vector3.up * Mathf.Max(0.55f, (agent != null ? agent.height : 1.6f) * 0.45f);
                        LogCharge("急な上りで停止 traveled=" + traveled.ToString("F2"));
                        steepStop = true;
                        break;
                    }

                    ApplyDashStep(_dashDir * subLen);
                    traveled += subLen;

                    // 十分に踏み出してから判定を開く。見た目より先に当たらないようにするため。
                    if (!hitWindowOpened && traveled >= hitWindowOpenAfterTraveled && meleeHitbox != null)
                    {
                        // 開き直す前に必ず閉じる。共有ヒットボックスの
                        // DamagedAnyTargetThisWindow を確実にリセットするため。
                        EndDashHitWindow();
                        BeginDashHitWindow();
                        hitWindowOpened = true;
                        LogCharge("ヒット窓オープン traveled=" + traveled.ToString("F2"));
                    }

                    if (hitWindowOpened)
                    {
                        meleeHitbox?.PollPlayerOverlapNow();
                        if (meleeHitbox != null && meleeHitbox.DamagedAnyTargetThisWindow && !dashThroughOnHit)
                            break;   // 当てた。残りの分割は進めない（突き抜けるときは進める。止めると 1 コマ 0.1m しか進まず時間切れで止まっていた）
                    }
                }

                if (steepStop)
                    break;

                if (!windRush && (!useAnimatorSpinOnly || !_hasSpinCharging))
                    transform.Rotate(0f, codeSpinDegreesPerSecond * dt, 0f, Space.World);
            }

            // DamagedAnyTargetThisWindow は「窓が開いていた間に当てたか」であり、
            // 窓を閉じても値が残る。ヒットボックスは AI の通常攻撃と共有しているので、
            // 自分が窓を開ける前に読むと、直前の別の攻撃で当てた結果を拾ってしまう。
            // その場合 traveled=0.16 のように 1 歩も進まないうちに「命中」で打ち切られ、
            // プレイヤーに当てたあと延々その場で突進が潰れ続ける。
            if (hitWindowOpened
                && !_hitPlayerDuringDash
                && meleeHitbox != null
                && meleeHitbox.DamagedAnyTargetThisWindow)
            {
                _hitPlayerDuringDash = true;
                if (!dashThroughOnHit)
                    break;
                // 2026-11-11 本人「突進をもっと長く」: 当てても止まらず、決めた距離まで突き抜ける（当たりは 1 回だけ）
            }

            // 突進中も体の前に魔法陣を立てたまま。吸われたら突進は止まる（2026-10-19）。
            if (windRush && windCircleDuringDash && _windCircle != null && !_playerAbsorbedDuringDash)
            {
                PoseWindCircle(_dashDir, 1f);
                if (TryAbsorbWindCircle())
                {
                    LogCharge("突進中の風の魔法陣を吸われた");
                    _playerAbsorbedDuringDash = true;
                    EndDashHitWindow();
                    if (showConfusedMarkOnAbsorb)
                        EnemyConfusedMark.Show(transform);
                    break;
                }
            }

            if (!_playerAbsorbedDuringDash && PlayerAbsorbedThisChargeRecently())
            {
                _playerAbsorbedDuringDash = true;
                RaiseManaDrained();
                // 体ごと吸われた突進も、風の形が粒になって口へ（2026-10-28）
                if (windRush && _windFx != null && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole)
                    _windFx.DissolveIntoDrain(ResolveDrainHole());
                // 吸収された突進は、この試行ではもう当てない。
                // ヒット窓を閉じて、無敵が切れた後に同じ突進で当たり直すのを防ぐ。
                EndDashHitWindow();

                if (showConfusedMarkOnAbsorb)
                    EnemyConfusedMark.Show(transform);

                // 中断は「止まる」ことで伝わる。滑りきってから硬直では手応えが出ない。
                if (cancelDashOnAbsorb)
                    break;
            }

            if (keepTelegraphTintDuringDash)
                ApplyTelegraphVisual(true, 0.85f);

            TrySpawnDashAfterimage();
            if (dashSpeedFx != null)
                dashSpeedFx.TickDash(_dashDir);
            if (_windFx != null)
                _windFx.TickDash(_dashDir);
            DriveDashAnimator();
            yield return null;
        }

        LogCharge("dash終了 traveled=" + traveled.ToString("F2")
            + " wall=" + _hitWallDuringDash
            + " hitPlayer=" + _hitPlayerDuringDash
            + " absorbed=" + _playerAbsorbedDuringDash
            + " timeout=" + (Time.time >= dashEnd));

        StopDashMovement();
        if (dashSuperArmor && vitality != null)
            vitality.EndHitReactionSuppression();

        // 突進が終わったら、一緒に連れてきた魔法陣を消す（吸われていればもう無い）。
        if (_windCircle != null)
        {
            _windCircle.EndCharge();
            _windCircle = null;
        }

        if (meleeHitbox != null)
            EndDashHitWindow();
        ApplyDashHitboxOverride(false);
        ClearDashAnimator();
        StopDashSpinSfx();
        if (dashSpeedFx != null)
            dashSpeedFx.EndDash();
        if (_windFx != null)
            _windFx.EndDash();
        ApplyTelegraphVisual(false, 1f);
    }

    /// <summary>連鎖の合間に晒す隙。壁に当たった回もここを通り、次の再照準へ進む。</summary>
    IEnumerator CoBetweenChargeStun()
    {
        _phase = ChargePhase.MissRecover;
        StopAgentHard();

        float seconds = Mathf.Max(0f, betweenChargeStunSeconds);
        if (seconds <= 0.01f)
            yield break;

        // weight でのけぞらない相手（ボス）にも入れたいので強制スタンを使う。
        // EnemyCombatVitality 側で allowForcedTimedStunIgnoringWeight が ON になっている必要がある。
        _selfInflictedStunUntil = Time.time + seconds;
        if (vitality != null)
            vitality.TryBeginForcedTimedStun(seconds);

        float end = Time.time + seconds;
        while (Time.time < end)
        {
            if (vitality != null && vitality.IsDead)
                yield break;
            yield return null;
        }
    }

    /// <summary>
    /// 連鎖を中断すべき外部要因があるか。自分で掛けた合間の隙は中断理由にしない。
    /// </summary>
    bool IsInterruptedByExternalState()
    {
        // 自前の隙の終了直後は数フレームぶんスタン扱いが残るため、猶予を持たせる。
        if (Time.time < _selfInflictedStunUntil + 0.15f)
            return false;

        return EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform);
    }

    IEnumerator CoFlank(Transform player, float seconds)
    {
        float end = Time.time + seconds;
        float side = Random.value < 0.5f ? -1f : 1f;
        while (Time.time < end && player != null)
        {
            Vector3 toPlayer = player.position - transform.position;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            Vector3 forward = dist > 0.05f ? toPlayer / dist : transform.forward;
            Vector3 lateral = Vector3.Cross(Vector3.up, forward) * side;

            float radial = 0f;
            if (dist > windupIdealDistance + 0.15f)
                radial = flankRadialCloseSpeed;
            else if (dist < windupIdealDistance - 0.25f)
                radial = -flankRadialCloseSpeed * 0.6f;

            Vector3 vel = lateral * flankStrafeSpeed + forward * radial;
            float dt = Time.deltaTime;
            if (vel.sqrMagnitude > 1e-6f && dt > 1e-4f)
            {
                Vector3 step = vel.normalized * (vel.magnitude * dt);
                if (!ProbeWallHit(step.normalized, step.magnitude, out _, out _))
                    agent.Move(step);

            }

            FacePlanar(player.position);
            yield return null;
        }
    }

    IEnumerator CoTelegraph(Transform player, float seconds, float aimLockNormalized)
    {
        float start = Time.time;
        float end = start + Mathf.Max(0.05f, seconds);
        float lockAt = start + Mathf.Max(0.05f, seconds) * Mathf.Clamp01(aimLockNormalized);
        bool aimLocked = false;

        if (player != null)
        {
            PreviewDashDirectionFromPlayer(player);
            if (showDashPathMarker)
                EnsurePathMarker(transform.position, GetDashLaneEndPoint());
        }

        bool usingWindupClip = BeginWindupClip();

        // スタートラインの空転。溜めクリップ側がその場回転なので、足元の煙と噛み合う。
        if (dashSpeedFx != null)
            dashSpeedFx.BeginRev(_dashDir.sqrMagnitude > 1e-4f ? _dashDir : transform.forward);

        BeginRevSfx();
        BeginWindGather(player);

        while (Time.time < end)
        {
            // 溜め中にスタン・ダウンしたら打ち切る。
            // 走り続けると Animator.speed = 0 のスクラブが継続し、
            // スタンモーションが再生できないまま固まる。
            if (IsInterruptedByExternalState())
            {
                LogCharge("溜め中に外部要因で中断（スタン/ダウン）");
                EndWindupClip(returnToExitState: true);
                yield break;
            }

            // 前に立てた風の魔法陣をドレインホールに吸われた。突進は出さずに潰れる。
            if (TryAbsorbWindCircle())
            {
                LogCharge("溜め中の風の魔法陣を吸われた");
                EndWindupClip(returnToExitState: true);
                _windCircleAbsorbed = true;
                yield break;
            }

            if (!aimLocked && Time.time >= lockAt)
            {
                if (player != null)
                    LockDashDirectionFromWorldPoint(player.position);
                else
                    LockDashDirectionFromWorldPoint(transform.position + transform.forward);
                aimLocked = true;
            }

            if (!aimLocked && player != null)
            {
                PreviewDashDirectionFromPlayer(player);
                FacePlanar(player.position);
            }
            else
            {
                FaceDashDirection();
            }

            if (_pathMarker != null || _laneTelegraph != null)
                UpdatePathMarker(transform.position, GetDashLaneEndPoint());

            if (dashSpeedFx != null)
                dashSpeedFx.TickDash(_dashDir.sqrMagnitude > 1e-4f ? _dashDir : transform.forward);

            float telegraphT = Mathf.Clamp01((Time.time - start) / Mathf.Max(0.05f, seconds));

            // 塗りが満ちきる＝発進。近接（ボディプレス／噛みつき）と同じ契約。
            SetLaneTelegraphFill01(telegraphT);

            // 槍構えも同じ進行で組み上がる。構えが完成した瞬間＝発進、が姿勢だけで読めるようにする。
            if (lancePose != null)
                lancePose.Blend01 = telegraphT;

            // エンジンが吹け上がっていく。回転が速くなるのと同じカーブで上がる。
            UpdateRevSfx(telegraphT);
            TickWindGather(telegraphT);

            // 本体の赤みも溜めの進行で強くする。床の塗りと同じ情報を体でも出しておくと、
            // 足元を見ていないときでも「そろそろ来る」が読める。
            float pulse = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.time * telegraphPulseHz * Mathf.PI * 2f));
            ApplyTelegraphVisual(true, pulse * Mathf.Lerp(0.35f, 1f, telegraphT));

            if (usingWindupClip)
            {
                // クリップののけぞりが溜めメーターそのものになる。
                ScrubWindupClip(telegraphT);
                _anticipation01 = 0f;
            }
            else
            {
                // クリップが無い敵向けのフォールバック。
                // 終盤ほど急に潰れるので「そろそろ来る」が読める。
                _anticipation01 = Mathf.Pow(telegraphT, anticipationEase);
            }

            yield return null;
        }

        if (!aimLocked)
        {
            if (player != null)
                LockDashDirectionFromWorldPoint(player.position);
            else
                LockDashDirectionFromWorldPoint(transform.position + transform.forward);
        }

        // 最後のフレームで端数が残ると「満タンに見えないまま発進した」になる。
        SetLaneTelegraphFill01(1f);
        FaceDashDirection();
    }

    void CleanupAfterCharge(bool _)
    {
        StopDashSpinSfx();
        EndWindFx(immediate: false);
        if (dashSpeedFx != null)
            dashSpeedFx.EndDash();
        ApplyTelegraphVisual(false, 1f);
        DestroyGroundMarker();
        DestroyPathMarker();
        // 構えを解く。ここで戻さないと、突進が終わっても槍を構えたまま歩き回る。
        if (lancePose != null)
            lancePose.Blend01 = 0f;
        SetHitboxAnimatorSyncEnabled(true);
        if (meleeHitbox != null)
            EndDashHitWindow();
        ApplyDashHitboxOverride(false);
        ClearDashAnimator();

        if (agent != null && agent.isActiveAndEnabled && _agentPreparedForScriptedMove)
        {
            RestoreAgentAfterScriptedMove();
            agent.obstacleAvoidanceType = _savedAvoidance;
            agent.autoBraking = _savedAutoBraking;
            agent.isStopped = false;
        }

        if (_locomotionLockHeld && enemyController != null)
        {
            enemyController.EndChaseTranslationExternalLock("spinCharge");
            _locomotionLockHeld = false;
        }
    }

    void AbortChargeImmediate(bool restoreLocomotion)
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        _selfInflictedStunUntil = float.NegativeInfinity;
        StopDashSpinSfx();
        EndWindFx(immediate: true);
        if (dashSpeedFx != null)
            dashSpeedFx.EndDash();

        // 溜め中に中断された場合、Animator.speed が 0 のまま残ると敵が固まる。
        EndWindupClip(returnToExitState: true);
        _anticipation01 = 0f;
        // 構えも解く。スタンで中断されたのに槍を構えたままだと、硬直しているのが読めない。
        if (lancePose != null)
            lancePose.Blend01 = 0f;

        ApplyTelegraphVisual(false, 1f);
        DestroyGroundMarker();
        DestroyPathMarker();
        SetHitboxAnimatorSyncEnabled(true);
        if (meleeHitbox != null)
            EndDashHitWindow();
        ApplyDashHitboxOverride(false);
        ClearDashAnimator();

        if (agent != null && agent.isActiveAndEnabled && _agentPreparedForScriptedMove)
        {
            RestoreAgentAfterScriptedMove();
            agent.obstacleAvoidanceType = _savedAvoidance;
            agent.autoBraking = _savedAutoBraking;
            agent.isStopped = false;
        }

        if (restoreLocomotion && _locomotionLockHeld && enemyController != null)
        {
            enemyController.EndChaseTranslationExternalLock("spinCharge");
            _locomotionLockHeld = false;
        }

        _phase = ChargePhase.Idle;
    }

    bool PlayerAbsorbedThisChargeRecently()
    {
        if (!PlayerAbsorbState.PlayerAbsorbIFramesActive)
            return false;
        Transform dealer = PlayerAbsorbState.LastAbsorbDealer;
        // .root は部屋／ダンジョンの親（全部の敵の共通の親）になる。それで比べると、
        // どの敵を吸っても突進中のゴロツキ全員が「吸われた」と思って止まっていた（2026-10-16）。
        // 敵 1 体の本体どうしで比べる。
        if (dealer == null)
            return false;
        return EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(dealer)
            == EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(transform);
    }
}
