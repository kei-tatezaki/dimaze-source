using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>ゴロツキの AI（GorotsukiCombatAI）の「追う・間合い」部分: 戦闘に入る・追いかける・止まる距離・下がる／跳び退く・突進の助走を取り直す・向き。フィールドと Unity のイベントは GorotsukiCombatAI.cs。</summary>
public partial class GorotsukiCombatAI
{
    void UpdateEngagement()
    {
        // 中立のあいだはプレイヤーを見ても敵として扱わない（EnemyStance が敵対のときだけ true）。
        bool seesPlayer = EnemyStance.EvaluateEngage(stance, vision);

        // 一度戦い始めたら、近くにいるかぎり背中を向けても見失わない（2026-10-21）。
        // 突進でプレイヤーを追い越すと視界（前方 ±85°）から外れ、壁でよろけている 3 秒も目で追えないので、
        // 3.5 秒で見失って、すぐそこにいるプレイヤーを放ってうろうろ歩き回っていた（測ると 25 秒中 16 秒）。
        // 本人「プレイヤーが待っててつまらないのはごろつきが一定時間なにもしてない時間があるから」
        if (!seesPlayer && _engaged && combatAwarenessRadius > 0f)
        {
            Transform p = FindPlayer();
            float sq = p != null ? (p.position - transform.position).sqrMagnitude : float.MaxValue;
            // 6m 以内なら、柱や段差で線が切れていても気配で分かる
            if (sq <= 36f || (sq <= combatAwarenessRadius * combatAwarenessRadius && CombatLineOfSightUtility.HasClearCombatHitLine(transform, p)))
                seesPlayer = true;
        }

        if (seesPlayer)
        {
            _engaged = true;
            _lastSeenPlayerTime = Time.time;
            if (_state == State.Roam)
                _state = State.Chase;
        }
        else if (_engaged && Time.time - _lastSeenPlayerTime >= disengageAfterUnseenSeconds)
        {
            _engaged = false;
            if (_state == State.Chase)
                ResumeRoamFromCombat();
        }
    }

void TickChase()
    {
        Transform player = FindPlayer();
        if (player == null || !_engaged)
        {
            EndBackOff();
            EndWalkBack(true);
            ResumeRoamFromCombat();
            return;
        }

        // 追跡中はプレイヤーへの追従を行わない。
        //
        // 1) NavMeshAgent.updateRotation が true なので、向きは既にエージェントが
        //    「進行方向」へ回している。ここで FaceTarget を呼ぶと二重制御になり、
        //    移動方向ではなくプレイヤー方向へ捻じ曲げるぶんだけ害になる。
        // 2) 720°/秒 は毎フレームほぼ即座に正面を取るため、SpinCharge 側の狙い固定
        //    （aimLockAtTelegraphNormalized）と FaceDashDirection() を上書きしてしまう。
        //    溜め切るまで正面を取られ続け、横に回り込んでも回避が成立しない。
        //    予兆レーンは固定された _dashDir を指すので、体の向きとレーンも食い違う。
        //
        // 攻撃時の照準は AttackRoutine 側（attackWindupTurnDegreesPerSecond /
        // attackActiveTurnDegreesPerSecond）が担当するので、ここでは向きに触らない。

        // 突進シーケンス中は移動を SpinCharge に任せる。
        if (spinCharge != null && spinCharge.IsBusy)
        {
            EndBackOff();
            return;
        }

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;

        if (Time.time < _attackLockUntil)
        {
            EndBackOff();
            agent.isStopped = true;
            return;
        }

        // 自分が上の床にいて、下のプレイヤーが見えたら飛び降りて叩きつける（階段を回り込むより先）
        if (_spinSlam != null && _attackRoutine == null && !ShellGone && _spinSlam.CanStartDrop(player))
        {
            EndBackOff();
            BeginDropSlam(player);
            return;
        }

        if (sludgeOnly)
        {
            TickChaseSludgeOnly(player, dist);
            return;
        }

        // 噛みつき以外の技の前に歩いて下がっている最中（GorotsukiCombatAI.WalkBack.cs）
        if (_walkingBack)
        {
            EndBackOff();
            TickWalkBack(player, dist);
            return;
        }

        // **至近距離では下がって間合いを作り直す。**
        // 突進は commitMinDistance より内側だと必ず失敗し、近接へのフォールバックも無い。
        // そのうえ stoppingDistance の内側なので NavMeshAgent も動かない（後退はしてくれない）。
        // 結果、殴られて敵対した直後＝密着状態では、攻撃も移動もできない完全な硬直になっていた。
        // プレイヤーが自分から離れるまで棒立ち＝「殴ったら数秒固まる」の正体。
        if (ShouldBackOff(dist))
        {
            TickBackOff(player);
            return;
        }
        EndBackOff();

        float commitRange = ResolveAttackEngageRange();
        if (dist <= commitRange)
            TryBeginAttack(player);
        // 歩いて下がり始めた（下の「プレイヤーへ向かう」で行き先を上書きしない）
        if (_walkingBack)
            return;

        // 攻撃開始後のみ停止。クールダウン中に遠距離で固まるのを防ぐ。
        if (spinCharge != null && spinCharge.IsBusy)
            return;
        if (_attackRoutine != null)
        {
            agent.isStopped = true;
            return;
        }

        agent.isStopped = false;
        agent.speed = chaseSpeed;
        agent.stoppingDistance = ResolveChaseStoppingDistance(dist);
        agent.SetDestination(player.position);
    }

    /// <summary>体の半径から出す最低停止距離。プレイヤーと0距離で密着するのを防ぐ。</summary>
    float ResolveBodyStandoffFloor()
    {
        if (!_standoffSolidResolved) { _standoffSolid = GetComponentInChildren<EnemySolidBody>(true); _standoffSolidResolved = true; }
        float body = _standoffSolid != null && _standoffSolid.BlockingEnabled ? _standoffSolid.BlockingRadius : 0.5f;
        const float playerRadius = 0.18f; const float gap = 0.5f;
        return Mathf.Min(body + playerRadius + gap, attackRange * 0.95f);
    }

    float ResolveChaseStoppingDistance(float dist) => Mathf.Max(ResolveChaseStoppingDistanceRaw(dist), ResolveBodyStandoffFloor());

    float ResolveChaseStoppingDistanceRaw(float dist)
    {
        if (!UsingSpinChargeAttack)
            return Mathf.Max(0.35f, attackRange * 0.85f);

        // <b>突進を通常攻撃として持つ個体は、突進の内側に入られたら噛みつきに詰める。</b>
        // 突進の停止距離のままだと、噛みつきには遠く突進には近い帯で
        // 『止まって何もしない』になる（一瞬後退は続けて使えないので、下がって解決もしない）。
        if (spinChargeHopBackOff && dist < spinCharge.CommitMinDistance)
            return Mathf.Max(0.35f, MeleeEngageDistance * 0.85f);

        float ideal = Mathf.Max(0.6f, spinCharge.WindupIdealDistance * 0.85f);
        float minLaunch = spinCharge.CommitMinDistance + 0.2f;
        float ceiling = Mathf.Max(0.6f, spinCharge.CommitMaxDistance - 0.5f);
        return Mathf.Min(Mathf.Max(ideal, minLaunch), ceiling);
    }

    /// <summary>
    /// 下がるべきか。<b>突進を持つ個体と持たない個体で、後退の意味が違う。</b>
    ///
    /// 突進持ち: 助走を作るための後退。間合いが取れるまで下がってよい（従来どおり）。
    /// 突進なし: 間合いの作り直しだけ。<b>下がり続けると追う側が一生追いつけない</b>ので、
    /// 一瞬引いて終わる（<see cref="TickHopBack"/>）。引いたあとはしばらく引かない。
    /// </summary>
    bool ShouldBackOff(float dist)
    {
        // 歩いて下がる（2026-11-13）を使うときは、跳び退き・後ろ回転の後退はしない（技の前の間合いは WalkBack が作る）
        if (walkBackBeforeRanged && !sludgeOnly)
            return false;
        if (!UseHopBackOff)
            return ShouldBackOffForSpinCharge(dist);

        if (_attackRoutine != null)
            return false;
        if (UsingSpinChargeAttack && spinCharge.IsBusy)
            return false;

        // 遠距離を撃つために離れている最中は、離れ終わる（TickHopBack が EndHopBack を呼ぶ）まで続ける。
        // 噛みつきの間合い（2.7m）を出た瞬間に打ち切ると、突進・叩きつけには近すぎるまま撃っていた
        if (WindRushAtAnyRange && _backingOff && _hopBackStarted)
            return true;

        // 遠距離技が無い個体は下がっても何もできない（下がる意味がない）。
        if (!useSludgeShotAttack && !UsingSpinChargeAttack)
            return false;

        // <b>一度引いたら、しばらくは引かない。</b> ここが「一生追いつけない」を消す鍵。
        // ただし近くで遠距離を引いた個体（下の WindRushAtAnyRange）は、撃つために離れるのでこの待ちを見ない
        if (Time.time < _nextHopBackAllowed && !WindRushAtAnyRange)
            return false;

        // 噛みつきの間合いの外なら下がらない（そこはもう遠距離技の間合い）。
        if (dist > MeleeEngageDistance)
        {
            _closeDecision = CloseDecision.None;
            return false;
        }

        // 近くで攻撃を選ぶ（2026-10-21 本人「近かったら、数フレーム待ってから、すぐにPlayerから離れる」
        // 「それは近距離で遠距離攻撃の選択肢を引いた場合のみ」）。
        // 噛みつきを引いたらその場で噛む。突進・叩きつけ（遠距離）を引いたら、数フレーム置いてからすぐ離れ、
        // 間合いを作ってから撃つ。密着のまま突進の溜めに入ると、魔法陣も突進も近すぎて読めなかった。
        if (WindRushAtAnyRange && Time.time < _nextAttackTime)
            return Time.time >= _nextHopBackAllowed; // 攻撃の待ち中は前のまま（引ける間だけ引く）
        if (WindRushAtAnyRange)
        {
            if (_closeDecision == CloseDecision.None)
            {
                _closeDecision = Random.value < closeBiteChance ? CloseDecision.Bite : CloseDecision.Ranged;
                _closeSince = Time.time;
            }
            if (_closeDecision == CloseDecision.Bite)
                return false;
            return Time.time - _closeSince >= closeRetreatDelaySeconds;
        }

        // 噛みつきが出せるなら下がらない。殴れるのに後ずさりするのは不自然だし、
        // プレイヤーが詰めた瞬間に必ず逃げる敵になる。
        return Time.time < _nextAttackTime;
    }

    /// <summary>突進が撃てない至近距離か。一度下がり始めたら余裕ぶんまで下がる（境界で揺れないため）。</summary>
    bool ShouldBackOffForSpinCharge(float dist)
    {
        if (!UsingSpinChargeAttack)
            return false;
        if (spinCharge.IsBusy || _attackRoutine != null)
            return false;

        // 近接がすぐ出せる距離なら下がらない。殴れるのに後ずさりするのは不自然だし、
        // プレイヤーが詰めた瞬間に敵が逃げる＝密着が無意味、という戦闘になる。
        // 近接がクールダウン中なら下の後退へ落として、間合いを取り直させる。
        if (CanUseCloseRangeMelee(dist) && Time.time >= _nextAttackTime)
            return false;

        float threshold = _backingOff
            ? spinCharge.CommitMinDistance + backOffExtraMargin
            : spinCharge.CommitMinDistance;
        return dist < threshold;
    }

    void TickBackOff(Transform player)
    {
        bool spinning = useSpinBackOff;

        if (!_backingOff)
        {
            _backingOff = true;
            _backOffStartTime = Time.time;
            _nextBackOffReplan = 0f;
            if (agent.isActiveAndEnabled)
                agent.updateRotation = false;

            // **転がりは入りの一瞬が全て。**
            // 加速度が既定のままだと、速度だけ上げても最初の 0.3 秒はほぼ止まっている。
            // 密着で殴られている場面ではその 0.3 秒が致命傷になるので、
            // 後退のあいだだけ加速度ごと上げる（EndBackOff で必ず戻す）。
            if (spinning)
            {
                agent.acceleration = Mathf.Max(_agentBaseAcceleration, backOffSpinAcceleration);
                SetSpinBackOffAnimator(true);
            }
        }

        agent.isStopped = false;
        agent.speed = spinning ? Mathf.Max(backOffSpeed, backOffSpinSpeed) : backOffSpeed;
        agent.stoppingDistance = 0f;
        // 背を向けて逃げるのではなく、プレイヤーを見たまま下がる（逃走と読み違えられないように）。
        FaceTarget(player.position, backOffTurnDegreesPerSecond);

        // <b>突進を持たない個体は一瞬で引いて終わる。</b>
        // 以降の「間合いが取れるまで下がり続ける」処理は助走を作るためのものなので、
        // 突進が無い個体に通すと、詰めている側が一生追いつけない敵になる。
        if (UseHopBackOff)
        {
            TickHopBack(player);
            return;
        }

        // 壁・角・行き止まりで下がりきれないときに棒立ちのままにしない。
        if (Time.time - _backOffStartTime >= maxBackOffSeconds)
        {
            RetryChargeWithoutRunway(player);
            return;
        }

        if (Time.time < _nextBackOffReplan)
            return;
        _nextBackOffReplan = Time.time + backOffReplanInterval;

        if (TryResolveBackOffDestination(player.position, out Vector3 dest))
            agent.SetDestination(dest);
        else
            RetryChargeWithoutRunway(player); // 逃げ場が無い
    }

    /// <summary>助走を諦めて突進を出す。出せたら後退終了、出せなければ（クールダウン中など）後退を続ける。</summary>
    void RetryChargeWithoutRunway(Transform player)
    {
        _backOffStartTime = Time.time;

        // ヘドロ専用: 突進は無いので、距離が足りていれば射程の内側でも撃つ。
        // 足りなければ撃たずに後退を続ける（プレイヤーは今まさに殴っているので、それでよい）。
        if (sludgeOnly)
        {
            float dist = PlanarDistance(player.position);
            if (dist >= sludgeOnlyCorneredMinDistance
                && Time.time >= _nextAttackTime
                && Time.time >= _nextSludgeShotTime
                && _attackRoutine == null)
            {
                EndBackOff();
                BeginSludgeShot(player);
            }
            return;
        }

        TryBeginAttack(player, ignoreSpinMinDistance: true);
        if (_attackRoutine != null || (spinCharge != null && spinCharge.IsBusy))
            EndBackOff();
    }

    /// <summary>
    /// 一瞬だけ長めに引いて、終わったら立って迎える。
    ///
    /// <b>目的地は開始時に1回だけ決める。</b>毎フレーム引き直すと、
    /// プレイヤーが追ってくる方向に合わせて引き直し続けるので、
    /// 秒数で切っても実質「下がり続ける敵」に戻る。
    /// </summary>
    void TickHopBack(Transform player)
    {
        agent.speed = Mathf.Max(agent.speed, hopBackSpeed);

        if (!_hopBackStarted)
        {
            _hopBackStarted = true;
            agent.acceleration = Mathf.Max(_agentBaseAcceleration, backOffSpinAcceleration);

            if (!TryResolveHopBackDestination(player.position, out Vector3 dest))
            {
                // 逃げ場が無いなら引かない。壁際で転がろうとして固まるより、
                // その場で立って噛みつくほうが戦闘として噛み合う。
                EndHopBack();
                if (WindRushAtAnyRange)
                    _closeDecision = CloseDecision.Bite; // 離れられないので噛む（遠距離を引いたまま固まらないように）
                return;
            }

            agent.SetDestination(dest);
            return;
        }

        bool timeUp = Time.time - _backOffStartTime >= hopBackSeconds;
        bool arrived = !agent.pathPending && agent.remainingDistance <= 0.35f;
        if (timeUp || arrived)
            EndHopBack();
    }

    /// <summary>一瞬後退の終わり。<b>Idle に戻して、しばらく引けなくする。</b></summary>
    void EndHopBack()
    {
        _closeDecision = CloseDecision.None;
        _nextHopBackAllowed = Time.time + hopBackCooldownSeconds;
        EndBackOff();

        // 引いた勢いのまま走り続けないよう、その場で止める。
        // 次のフレームからは通常の判断（噛みつき／ヘドロ／詰め直し）に戻る。
        if (agent != null && agent.isActiveAndEnabled)
            agent.isStopped = true;
    }

    /// <summary>引く先を1回だけ決める。真後ろが塞がっていれば斜め後ろへ逃がす。</summary>
    bool TryResolveHopBackDestination(Vector3 playerPos, out Vector3 dest)
    {
        dest = transform.position;

        Vector3 away = transform.position - playerPos;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f)
            away = -transform.forward;
        away.Normalize();

        float travel = Mathf.Max(0.5f, hopBackDistance);
        float[] spreadDegrees = { 0f, 20f, -20f, 45f, -45f, 70f, -70f };
        for (int i = 0; i < spreadDegrees.Length; i++)
        {
            Vector3 dir = Quaternion.AngleAxis(spreadDegrees[i], Vector3.up) * away;
            Vector3 candidate = transform.position + dir * travel;
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, travel * 0.5f, NavMesh.AllAreas))
                continue;

            // 拾った先がプレイヤー側に寄っていたら意味がない（角で跳ね返るとこうなる）。
            Vector3 gained = hit.position - playerPos;
            gained.y = 0f;
            if (gained.magnitude <= PlanarDistance(playerPos) + 0.3f)
                continue;

            dest = hit.position;
            return true;
        }

        return false;
    }

    void EndBackOff()
    {
        // 一瞬後退の入り直し用の旗は、どの出口を通っても必ず降りていること。
        // 降り忘れると、次に引くときに目的地を決めずに時間切れまで走る。
        _hopBackStarted = false;

        if (!_backingOff)
            return;

        _backingOff = false;
        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.updateRotation = true;
            agent.acceleration = _agentBaseAcceleration;
        }
        SetSpinBackOffAnimator(false);
    }

    /// <summary>
    /// 後ろ回転の絵は突進用ステート（Gorotsuki_SpinRoll）を借りている。
    /// <see cref="EnemyTelegraphedSpinCharge"/> は突進の開始／終了でしかこの Bool を触らないので、
    /// 後退中に立てても突進側と喧嘩しない。ただし**降ろし忘れると転がり続ける**ので、
    /// 出口（EndBackOff / OnDisable）を必ず通すこと。
    /// </summary>
    void SetSpinBackOffAnimator(bool spinning)
    {
        if (!_hasAnimSpin || animator == null || !animator.isActiveAndEnabled)
            return;

        // 突進が実際に走っているあいだは、あちらの状態を上書きしない。
        if (!spinning && spinCharge != null && spinCharge.IsBusy)
            return;

        animator.SetBool(_animSpinId, spinning);
    }

    bool TryResolveBackOffDestination(Vector3 playerPos, out Vector3 dest)
    {
        dest = transform.position;
        Vector3 away = transform.position - playerPos;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f)
            away = -transform.forward;
        away.Normalize();

        float need = sludgeOnly
            ? sludgeShotMinDistance + backOffExtraMargin
            : (spinCharge != null ? spinCharge.CommitMinDistance : attackRange) + backOffExtraMargin;
        float travel = Mathf.Max(1f, need - PlanarDistance(playerPos) + 0.5f);

        float bestScore = float.NegativeInfinity;
        bool found = false;
        float[] spreadDegrees = { 0f, 25f, -25f, 50f, -50f, 80f, -80f };
        for (int i = 0; i < spreadDegrees.Length; i++)
        {
            Vector3 dir = Quaternion.AngleAxis(spreadDegrees[i], Vector3.up) * away;
            Vector3 candidate = transform.position + dir * travel;
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, travel * 0.6f, NavMesh.AllAreas))
                continue;

            Vector3 toHit = hit.position - playerPos;
            toHit.y = 0f;
            // 下がってもまだ突進が撃てない位置なら意味がない。
            if (toHit.magnitude < need - 0.15f)
                continue;

            float score = toHit.sqrMagnitude;
            if (score > bestScore)
            {
                bestScore = score;
                dest = hit.position;
                found = true;
            }
        }

        return found;
    }

    IEnumerator WaitSpinChargeRoutine()
    {
        while (spinCharge != null && spinCharge.IsBusy)
            yield return null;

        EndStealableAttack(spinChargeAttackId);
        _attackLockUntil = 0f;

        // 突進の後、そのまま回転叩きつけへつなぐことがある（2026-10-21 本人「ごろつきが一定時間なにもしてない時間があるから待っててつまらない」）。
        // 壁にぶつかってよろけている間・吸われてよろけている間はつながない（それは剣の時間）
        Transform target = FindPlayer();
        bool dashHit = spinCharge == null || spinCharge.LastDashHitPlayer;
        if (_spinSlam != null && target != null && (!comboSlamOnlyAfterHit || dashHit) && Random.value < comboSlamChance
            && !EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform)
            && (health == null || !health.IsDead))
        {
            Vector3 d = target.position - transform.position;
            d.y = 0f;
            if (_spinSlam.CanStartCombo(d.magnitude))
            {
                float busy = _spinSlam.TotalBusySeconds;
                _nextAttackTime = Time.time + Mathf.Max(attackCooldownSeconds, busy + 0.3f);
                _attackLockUntil = Time.time + busy + 0.2f;
                StopAgent();
                yield return _spinSlam.Run(target);
            }
        }
        _attackRoutine = null;
    }

    void FaceTarget(Vector3 worldPos) => FaceTarget(worldPos, 720f);

    /// <summary>
    /// <paramref name="degreesPerSecond"/> を絞ると追従が甘くなる。
    /// 攻撃中に全速で向き直ると、横に回り込んでも正面を取られ続けて回避が成立しない。
    /// </summary>
    void FaceTarget(Vector3 worldPos, float degreesPerSecond)
    {
        Vector3 to = worldPos - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f)
            return;
        Quaternion target = Quaternion.LookRotation(to.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation, target, Mathf.Max(0f, degreesPerSecond) * Time.deltaTime);
    }
}
