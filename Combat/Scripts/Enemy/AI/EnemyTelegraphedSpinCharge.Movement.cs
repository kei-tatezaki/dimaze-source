using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「移動」部分: 狙いの方向・1 歩ずつの移動・地面と坂・NavMesh の端・壁の検出・NavMeshAgent の預かりと返却。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    void PreviewDashDirectionFromPlayer(Transform player)
    {
        if (player == null)
            return;
        _dashLengthLocked = false;

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        _dashDir = toPlayer.sqrMagnitude > 0.01f ? toPlayer.normalized : FlattenForward(transform.forward);
        _lockedAimPoint = GetDashLaneEndPoint();
    }

    void LockDashDirectionFromWorldPoint(Vector3 world)
    {
        Vector3 toTarget = world - transform.position;
        toTarget.y = 0f;
        _dashDir = toTarget.sqrMagnitude > 0.01f ? toTarget.normalized : FlattenForward(transform.forward);
        _dashLengthLocked = false;
        if (lockDashLengthAtAimLock)
        {
            // 床のレーンと実際に走る距離を、ここで一つに決める（NavMesh の縁も先に効かせておく）
            _lockedDashDistance = ClampDashToNavMeshEdge(ResolveDashCommitDistance());
            _dashLengthLocked = true;
            LogCharge("狙い固定: 走る距離 " + _lockedDashDistance.ToString("F2") + "m");
        }
        _lockedAimPoint = GetDashLaneEndPoint();
    }

    Vector3 GetDashLaneEndPoint()
    {
        // 突進停止時、当たり判定カプセルは本体中心より前方（半径＋前方オフセット）まで届く。
        // 予兆レーンの長さもそのぶん伸ばし、見た目の先端と実際に当たる範囲を一致させる。
        ResolveDashHitboxShape(out float radius, out _, out _, out float forwardZ);
        float hitReachAhead = radius + Mathf.Max(0f, forwardZ) + laneEndPlayerMargin;
        // 実際に走る距離で引く。ここを固定値のままにすると、
        // 近距離では床のレーンだけが遠くまで伸びて、届かない場所を危険だと言う嘘になる。
        return transform.position + _dashDir * (ResolveDashCommitDistance() + hitReachAhead);
    }

    void ApplyDashStep(Vector3 delta)
    {
        Vector3 newPos = transform.position + delta;
        if (followGroundDuringDash && TryResolveDashGroundY(newPos, transform.position.y, out float groundY, out _))
            newPos.y = groundY;
        transform.position = newPos;
        if (agent == null || !agent.isActiveAndEnabled)
            return;

        agent.nextPosition = newPos;
    }

    /// <summary>
    /// 突進の行き先の地面の高さ。真上から下へ当たりを探し（自分・敵・プレイヤー・トリガーは除く）、一番上の面を地面とする。
    /// 当たりが無ければ NavMesh の面で代わりにする。見つからない（深い下・外）なら false（高さはそのまま）。
    /// rise は今の高さからの上がり幅（崖や高い段なら大きくなる → <see cref="IsDashGroundTooSteep"/> が止める）。
    /// </summary>
    bool TryResolveDashGroundY(Vector3 pos, float currentY, out float groundY, out float rise)
    {
        groundY = currentY;
        rise = 0f;
        float top = currentY + dashMaxStepUp + 1.5f;
        float span = (top - currentY) + dashMaxStepDown;
        int n = Physics.RaycastNonAlloc(new Vector3(pos.x, top, pos.z), Vector3.down, s_groundHits, span, wallCollisionMask.value, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            Collider c = s_groundHits[i].collider;
            if (c == null || IsSelfCollider(c) || c.GetComponentInParent<Health>() != null || c.GetComponentInParent<CharacterController>() != null)
                continue;
            if (s_groundHits[i].point.y > best)
                best = s_groundHits[i].point.y;
        }

        if (float.IsNegativeInfinity(best))
        {
            int mask = agent != null ? agent.areaMask : NavMesh.AllAreas;
            if (!NavMesh.SamplePosition(new Vector3(pos.x, currentY, pos.z), out NavMeshHit hit, dashMaxStepDown + 0.3f, mask))
                return false;
            Vector2 off = new Vector2(hit.position.x - pos.x, hit.position.z - pos.z);
            if (off.sqrMagnitude > 0.35f * 0.35f)
                return false;
            best = hit.position.y;
        }

        rise = best - currentY;
        if (rise < -dashMaxStepDown)
            return false;
        groundY = best;
        return true;
    }

    /// <summary>この一歩の先が、登れない段・急な上りか。</summary>
    bool IsDashGroundTooSteep(Vector3 delta)
    {
        float len = new Vector2(delta.x, delta.z).magnitude;
        if (len < 1e-4f)
            return false;
        // (a) この一歩で段より高く上がる（壁・崖）
        if (TryResolveDashGroundY(transform.position + delta, transform.position.y, out _, out float rise) && rise > dashMaxStepUp)
            return true;
        // (b) 1m 先までの上りが急すぎる（段 1 つぶんの余裕は見る）
        const float look = 1f;
        Vector3 ahead = delta / len * look;
        if (TryResolveDashGroundY(transform.position + ahead, transform.position.y, out _, out float riseAhead))
            return riseAhead > look * Mathf.Tan(dashMaxClimbSlope * Mathf.Deg2Rad) + 0.25f;
        return false;
    }

    void StopDashMovement()
    {
        if (agent == null || !agent.isActiveAndEnabled)
            return;

        agent.velocity = Vector3.zero;
        agent.nextPosition = transform.position;
        agent.isStopped = true;
    }

    // SnapTransformToWallHit は削除。
    // hit.point を transform.position へ代入する作りは、SphereCast が開始時点の重なりで
    // point=(0,0,0) を返したときに敵をワールド原点へ飛ばし、復帰不能にする。
    // 壁での停止は ProbeWallHit が返す「進んでよい距離」を使い、
    // ApplyDashStep で自分の位置から前へ進めるだけにした。

    void PreviewAimFromPlayer(Transform player) => PreviewDashDirectionFromPlayer(player);

    void LockAimFromWorldPoint(Vector3 world) => LockDashDirectionFromWorldPoint(world);

    void FaceDashDirection()
    {
        if (_dashDir.sqrMagnitude < 1e-4f)
            return;
        transform.rotation = Quaternion.LookRotation(_dashDir, Vector3.up);
    }

    static Vector3 FlattenForward(Vector3 forward)
    {
        forward.y = 0f;
        return forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
    }

    /// <summary>
    /// 突進の距離を NavMesh の縁で打ち切る。
    ///
    /// <b><see cref="ProbeWallHit"/> は物理の壁しか見ていない。</b>
    /// 床のコライダーは続いているのに NavMesh が焼かれていない場所（ランタイムベイクの
    /// 取りこぼし・モジュールの継ぎ目・縁の切り欠き）へは、壁判定に一度も触れないまま滑り出る。
    /// 出た先で <see cref="RestoreAgentAfterScriptedMove"/> が復帰に失敗すると
    /// updatePosition が false のまま残り、Agent は transform を一切動かさなくなる ――
    /// AI は生きているので、その場から遠距離攻撃だけ撃ち続ける置物になる。
    ///
    /// 復帰側にも保険を入れてあるが（NavMeshAgentSnapUtility / LateUpdate の見張り）、
    /// <b>そもそも出ないのが唯一の確実な対策</b>。ここが一次防壁。
    /// </summary>
    float ClampDashToNavMeshEdge(float requested)
    {
        if (!clampDashToNavMesh)
            return requested;
        if (agent == null || !agent.isActiveAndEnabled)
            return requested;
        if (requested <= 0.01f || _dashDir.sqrMagnitude < 1e-4f)
            return requested;

        // <b>起点は transform であって Agent の内部位置ではない。</b>
        // 突進の直前に PrepareAgentForScriptedMove() が updatePosition を false にしているので、
        // agent.isOnNavMesh（＝内部位置の判定）が true でも transform 側は NavMesh に
        // 載っていないことがある。その状態で NavMesh.Raycast を撃つと
        // 「起点で即ヒット」＝ distance 0 が返り、突進距離が 0 になって攻撃そのものが消える。
        // まず transform を NavMesh 上へ落として、起点を確定させる。
        if (!NavMesh.SamplePosition(
                transform.position,
                out NavMeshHit origin,
                Mathf.Max(0.5f, agent.radius * 2f),
                agent.areaMask))
        {
            LogCharge("縁チェック見送り: 起点が NavMesh 上に無い transform=" + transform.position
                + " agent内部=" + agent.nextPosition);
            return requested;
        }

        Vector3 from = origin.position;
        Vector3 to = from + _dashDir * requested;

        // NavMesh.Raycast が返すのは「歩ける範囲の境界を最初に跨ぐ点」。壁ではなく縁。
        if (!NavMesh.Raycast(from, to, out NavMeshHit edge, agent.areaMask))
            return requested;

        float allowed = edge.distance - navMeshEdgeMargin;

        // プレイヤーのまわりは NavMesh に穴が開いている（体が NavMesh を削る）。その穴の縁で切ると、
        // 突進がいつもプレイヤーの目の前で止まって短く見えていた（2026-11-11 本人「突進をもっと長く」）。
        // 縁がプレイヤーの近くで、行き先が NavMesh の上なら、その縁は崖ではないので切らない。
        Transform plr = ResolvePlayerTransform();
        if (plr != null)
        {
            Vector3 toPlr = edge.position - plr.position; toPlr.y = 0f;
            if (toPlr.magnitude < 2.6f && NavMesh.SamplePosition(to, out NavMeshHit endHit, 1.0f, agent.areaMask))
            {
                if (!NavMesh.Raycast(endHit.position, from, out NavMeshHit back, agent.areaMask) || Vector3.Distance(back.position, plr.position) < 2.6f)
                    return requested;
            }
        }

        // <b>短くしすぎるくらいなら、切らない。</b>
        // 縁が目の前にあるという答えは、本当に崖際に立っていることも、
        // クエリが起点を拾えていないだけのこともあり、この場では区別できない。
        // 助走に足りない距離まで詰めるくらいなら判断を保留して、従来どおり撃たせる ――
        // 外へ出た場合は復帰側の2層（NavMeshAgentSnapUtility / LateUpdate の見張り）が拾う。
        // <b>攻撃を消すより、出てから戻す方が軽い。</b>
        if (allowed < minClampedDashDistance)
        {
            LogCharge("縁チェック見送り: 縁が近すぎる edge=" + edge.distance.ToString("F2")
                + "m 起点=" + from + " transform=" + transform.position
                + " agent内部=" + agent.nextPosition
                + " 起点補正=" + Vector3.Distance(transform.position, from).ToString("F2") + "m");
            return requested;
        }

        if (allowed >= requested - 0.01f)
            return requested;

        LogCharge("NavMesh の縁で突進を短縮 " + requested.ToString("F2") + "m → " + allowed.ToString("F2") + "m");
        return allowed;
    }

    void PrepareAgentForScriptedMove()
    {
        if (agent == null)
            return;
        _savedAvoidance = agent.obstacleAvoidanceType;
        _savedAutoBraking = agent.autoBraking;
        _agentPreparedForScriptedMove = true;
        _savedUpdatePosition = agent.updatePosition;
        _savedUpdateRotation = agent.updateRotation;
        agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        agent.autoBraking = false;
        agent.updatePosition = false;
        agent.updateRotation = false;
        agent.isStopped = false;
        agent.ResetPath();
    }

    void RestoreAgentAfterScriptedMove()
    {
        if (agent == null || !agent.isActiveAndEnabled)
            return;
        if (!_agentPreparedForScriptedMove)
            return;
        _agentPreparedForScriptedMove = false;

        Vector3 pos = transform.position;

        // 突進は transform.position を直接動かすので、NavMesh の外へ出ることがある。
        // その状態で updatePosition を戻すと、Agent の内部位置（＝突進前どころか
        // 最後に NavMesh 上に居たときの座標）へ transform が引き戻されてワープする。
        // 内部位置を今の座標に一致させられたときだけ制御を返す。
        if (NavMeshAgentSnapUtility.TryHandBackControlAfterScriptedMove(
                agent,
                restoreUpdateRotation: false,
                maxSampleRadius: navMeshRecoverRadius,
                context: this))
        {
            agent.updateRotation = _savedUpdateRotation;
            if (!_savedUpdatePosition)
                agent.updatePosition = false;

            if (Vector3.Distance(pos, transform.position) > 0.01f)
                LogCharge("NavMesh の外に出たので復帰 " + pos + " → " + transform.position);
            return;
        }

        // ここに来ると突進できないまま固まる（TryBeginCharge の isOnNavMesh で弾かれる）。
        // ただしワープよりはマシなので、位置は動かさずログだけ残す。
        Debug.LogWarning(
            "[EnemyTelegraphedSpinCharge] NavMesh の外に出たまま復帰できません。"
            + " 半径 " + navMeshRecoverRadius.ToString("F1") + "m 以内に NavMesh がありません: " + pos,
            this);
    }

    void StopAgentHard()
    {
        if (agent == null || !agent.isActiveAndEnabled)
            return;
        agent.ResetPath();
        agent.velocity = Vector3.zero;
        agent.isStopped = true;
    }


    /// <summary>
    /// 進行方向に壁があるか。
    ///
    /// ワールド座標（hit.point）は返さない。返すのは「あと何メートル進んでよいか」だけ。
    /// hit.point を transform.position へ代入する作りだと、SphereCast が
    /// 開始時点の重なりで point=(0,0,0) を返したときに敵がワールド原点へ飛び、
    /// 飛んだ先が地形の中なら以降ずっと壁判定が出続けて復帰不能になる。
    /// 自分の位置から前方へ進むだけの形にして、その事故を構造的に起こらなくする。
    /// </summary>
    bool ProbeWallHit(Vector3 dir, float distance, out float allowedDistance, out Vector3 hitNormal)
    {
        allowedDistance = distance;
        hitNormal = -dir;
        if (distance <= 1e-4f || dir.sqrMagnitude < 1e-6f)
            return false;

        dir = dir.normalized;
        float probe = Mathf.Max(0.05f, wallProbeRadius);
        float bodyHeight = agent != null ? agent.height : 1.6f;
        float originY = transform.position.y + Mathf.Max(0.55f, bodyHeight * 0.45f);
        Vector3 origin = new Vector3(transform.position.x, originY, transform.position.z);
        float castDistance = distance + probe + 0.06f;
        int mask = wallCollisionMask.value;

        if (Physics.SphereCast(
                origin,
                probe,
                dir,
                out RaycastHit hit,
                castDistance,
                mask,
                QueryTriggerInteraction.Ignore)
            && IsDashBlockingHit(hit))
        {
            // 開始時点で既にコライダーへ埋まっていると Unity は distance = 0 を返す。
            // これは「壁に走り込んだ」ではなく「元から重なっている」状態。
            // 草の上に立っているだけで掛かるので、壁激突として扱わない。
            if (hit.distance <= 1e-4f)
                return false;

            allowedDistance = Mathf.Clamp(hit.distance - probe, 0f, distance);
            _lastProbeCollider = hit.collider;
            hitNormal = hit.normal.sqrMagnitude > 1e-6f ? hit.normal : -dir;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 突進が魔法壁にぶつかったら削る（2026-10-18）。1 回の突進で同じ壁は 1 回だけ。
    /// 割り切ったら true（止まらずに進む）。割れなかった・魔法壁でないときは false（今までどおり壁激突）。
    /// </summary>
    bool TryChipMagicWallDuringDash(Collider col)
    {
        if (magicWallRushChip <= 0 || col == null)
            return false;
        MagicWall wall = col.GetComponentInParent<MagicWall>();
        if (wall == null || wall.IsBroken)
            return false;
        if (!_wallsChippedThisDash.Add(wall.GetInstanceID()))
            return false;

        Vector3 at = transform.position
            + _dashDir * Mathf.Max(0.05f, wallProbeRadius)
            + Vector3.up * Mathf.Max(0.55f, (agent != null ? agent.height : 1.6f) * 0.45f);
        wall.ApplyOreHit(magicWallRushChip, at, transform);
        LogCharge("魔法壁を削った -" + magicWallRushChip + " 残り " + wall.Remaining + "/" + wall.MaxDurability);
        if (!wall.IsBroken)
            return false;

        if (windRush)
            WindRushFx.PlayImpact(at, _dashDir, windBodyRadius * 0.8f, rushElement);
        PlayDashImpactSfx(at);
        LogCharge("魔法壁を割って突き抜ける");
        return true;
    }

    bool IsDashBlockingHit(RaycastHit hit) =>
        IsDashBlockingCollider(hit.collider) && !IsFloorLikeHit(hit);

    bool IsFloorLikeHit(RaycastHit hit)
    {
        if (hit.normal.y > 0.55f)
            return true;

        Transform t = hit.collider != null ? hit.collider.transform : null;
        while (t != null)
        {
            string name = t.gameObject.name;
            if (!string.IsNullOrEmpty(name)
                && name.IndexOf("floor", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (string.Equals(name, "Tile_A", System.StringComparison.Ordinal)
                || string.Equals(name, "Tile_B", System.StringComparison.Ordinal))
                return true;
            t = t.parent;
        }

        return false;
    }

    bool IsDashBlockingCollider(Collider col)
    {
        if (col == null || !col.enabled || col.isTrigger || IsSelfCollider(col))
            return false;
        if (col.GetComponentInParent<Health>() != null)
            return false;
        if (col.GetComponentInParent<CharacterController>() != null)
            return false;
        return true;
    }

    bool IsSelfCollider(Collider col)
    {
        if (col == null)
            return true;
        Transform t = col.transform;
        return t == transform || t.IsChildOf(transform);
    }

    float PlanarDistance(Vector3 world)
    {
        Vector3 d = world - transform.position;
        d.y = 0f;
        return d.magnitude;
    }

    void FacePlanar(Vector3 world)
    {
        Vector3 to = world - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-4f)
            return;
        transform.rotation = Quaternion.LookRotation(to.normalized, Vector3.up);
    }
}
