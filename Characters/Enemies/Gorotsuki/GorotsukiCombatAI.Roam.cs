using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>ゴロツキの AI（GorotsukiCombatAI）の「逃げる・うろつく」部分: 逃走・戦闘から徘徊へ戻る・徘徊先の選び方と詰まりの検出・スタート部屋から出る。フィールドと Unity のイベントは GorotsukiCombatAI.cs。</summary>
public partial class GorotsukiCombatAI
{
    public void StartFlee(Transform threat)
    {
        if (health != null && health.IsDead)
            return;

        AbortAttackRoutine();
        RestoreAttackAnimatorSpeed();
        meleeHitbox?.EndMeleeHitWindow();
        AbortSludgeShot();

        _threat = threat != null ? threat : FindPlayer();
        EndBackOff();
        EndWalkBack(true);   // 下がっている途中で逃げる・戻ると、向きの固定と札が残っていた（2026-11-13 見回り）
        _state = State.Flee;
        _fleeStartTime = Time.time;
        _safeSinceTime = float.NaN;
        _nextFleeReplanTime = 0f;
        _roamWaitingIdle = false;

        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.isStopped = false;
            agent.speed = fleeSpeed;
        }
    }

    void TickFlee()
    {
        Transform threat = ResolveThreat();
        if (threat == null && ShellGone)
            threat = _threat = FindPlayer();
        if (threat == null)
        {
            EndFleeToRoam();
            return;
        }
        if (spinCharge != null && spinCharge.IsBusy)
            return;   // 突進の最中は SpinCharge が動かす

        float now = Time.time;
        if (ShellGone)
        {
            // 殻が無い間は時間切れ無し。見失っても逃げ続ける（十分遠ければその場で跳ねる）
            Vector3 toP = threat.position - transform.position; toP.y = 0f;
            if (toP.magnitude > shellGoneFleeStopDistance)
            {
                if (agent.hasPath) agent.ResetPath();
                agent.isStopped = true;
                return;
            }
            agent.isStopped = false;
            agent.updateRotation = true;
            // 前に進むのは跳ねている間だけ（着地の間は止まる）。加速を上げて、ぴょん・ぴょんと区切れて見えるように
            agent.speed = shellGoneFleeSpeed * (_hop != null ? _hop.MoveFactor : 1f);
            agent.acceleration = 60f;
            if (now < _nextFleeReplanTime && agent.hasPath && agent.remainingDistance > 1f)
                return;
            _nextFleeReplanTime = now + fleeReplanInterval;
            if (TryResolveFleeDestination(threat.position, out Vector3 d))
                agent.SetDestination(d);
            return;
        }

        Vector3 toThreat = threat.position - transform.position;
        toThreat.y = 0f;
        float distToThreat = toThreat.magnitude;

        bool farEnough = distToThreat >= safeDistanceToStopFlee;
        bool unseen = vision == null || !vision.PlayerVisibleNow;

        if (farEnough && unseen)
        {
            if (float.IsNaN(_safeSinceTime))
                _safeSinceTime = now;
            if (now - _safeSinceTime >= calmAfterSafeSeconds)
            {
                EndFleeToRoam();
                return;
            }
        }
        else
        {
            _safeSinceTime = float.NaN;
        }

        if (now - _fleeStartTime >= maxFleeSeconds)
        {
            EndFleeToRoam();
            return;
        }

        agent.isStopped = false;
        agent.updateRotation = true;
        agent.speed = fleeSpeed;

        if (now < _nextFleeReplanTime && agent.hasPath)
            return;
        _nextFleeReplanTime = now + fleeReplanInterval;

        if (TryResolveFleeDestination(threat.position, out Vector3 dest))
            agent.SetDestination(dest);
    }

    bool TryResolveFleeDestination(Vector3 threatPos, out Vector3 dest)
    {
        dest = transform.position;
        Vector3 away = transform.position - threatPos;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f)
            away = -transform.forward;
        away.Normalize();

        float bestScore = float.NegativeInfinity;
        bool found = false;
        float[] spreadDegrees = { 0f, 35f, -35f, 70f, -70f };
        for (int i = 0; i < spreadDegrees.Length; i++)
        {
            Vector3 dir = Quaternion.AngleAxis(spreadDegrees[i], Vector3.up) * away;
            Vector3 candidate = transform.position + dir * fleeTargetDistance;
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, fleeTargetDistance * 0.5f, NavMesh.AllAreas))
                continue;

            Vector3 toHit = hit.position - threatPos;
            toHit.y = 0f;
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

    void EndFleeToRoam()
    {
        _state = _engaged ? State.Chase : State.Roam;
        _threat = null;
        _safeSinceTime = float.NaN;
        if (_state == State.Roam)
            ResumeRoamFromCombat();
        else if (agent != null && agent.isActiveAndEnabled)
        {
            agent.ResetPath();
            agent.isStopped = false;
            agent.speed = chaseSpeed;
        }
    }

    void ResumeRoamFromCombat()
    {
        EndBackOff();
        EndWalkBack(true);
        _state = State.Roam;
        AbortAttackRoutine();
        RestoreAttackAnimatorSpeed();
        meleeHitbox?.EndMeleeHitWindow();
        AbortSludgeShot();
        _attackLockUntil = 0f;
        _roamWaitingIdle = false;
        _nextRoamRepick = 0f;
        _roamStuckSince = float.NaN;
        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.ResetPath();
            agent.isStopped = false;
            ApplyRoamAgentSettings();
        }
    }

    void ApplyRoamAgentSettings()
    {
        agent.updateRotation = true;
        agent.speed = roamWalkSpeed;
        agent.stoppingDistance = Mathf.Max(0.05f, roamArriveDistance * 0.85f);
    }

    void TickRoam()
    {
        ApplyRoamAgentSettings();

        if (DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(transform.position))
        {
            TryExitStartSanctuary();
            return;
        }

        float now = Time.time;
        if (_roamWaitingIdle)
        {
            if (now >= _roamIdleUntil)
                _roamWaitingIdle = false;
            else
            {
                if (!agent.isStopped)
                {
                    agent.ResetPath();
                    agent.isStopped = true;
                }
                return;
            }
        }

        if (agent.pathPending)
            return;

        if (agent.hasPath && agent.remainingDistance > roamArriveDistance)
        {
            if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(agent.destination, awareOfPlayer: false))
            {
                agent.ResetPath();
                agent.isStopped = false;
                _nextRoamRepick = 0f;
                _roamStuckSince = float.NaN;
            }
            else if (IsRoamProgressStuck())
            {
                agent.ResetPath();
                agent.isStopped = false;
                _nextRoamRepick = 0f;
                _roamStuckSince = float.NaN;
            }
            else
            {
                return;
            }
        }

        if (agent.hasPath
            && agent.remainingDistance <= roamArriveDistance
            && agent.velocity.sqrMagnitude < 0.06f)
        {
            _roamWaitingIdle = true;
            _roamIdleUntil = now + Random.Range(roamIdleWaitSeconds.x, roamIdleWaitSeconds.y);
            agent.ResetPath();
            agent.isStopped = true;
            _nextRoamRepick = now + roamRepickIntervalSeconds;
            _roamStuckSince = float.NaN;
            return;
        }

        if (now < _nextRoamRepick)
            return;
        _nextRoamRepick = now + roamRepickIntervalSeconds;

        if (TryPickRoamDestination())
        {
            _roamStuckSince = float.NaN;
            return;
        }

        // サンクチュアリ等で全滅したら、少し待って再試行（停止固定を避ける）。
        _roamWaitingIdle = true;
        _roamIdleUntil = now + Random.Range(0.6f, 1.2f);
        agent.isStopped = false;
    }

    bool IsRoamProgressStuck()
    {
        float planarSpeed = new Vector3(agent.velocity.x, 0f, agent.velocity.z).sqrMagnitude;
        if (planarSpeed >= 0.06f || agent.pathPending)
        {
            _roamStuckSince = float.NaN;
            return false;
        }

        if (agent.pathStatus is NavMeshPathStatus.PathInvalid or NavMeshPathStatus.PathPartial)
            return true;

        if (float.IsNaN(_roamStuckSince))
            _roamStuckSince = Time.time;

        return Time.time - _roamStuckSince >= roamRepickIntervalSeconds;
    }

    bool TryPickRoamDestination()
    {
        Vector3 center = ResolveRoamCenterWorld();
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float r = roamRadius * Mathf.Sqrt(Random.value);
            Vector3 candidate = new Vector3(
                center.x + Mathf.Cos(ang) * r,
                center.y,
                center.z + Mathf.Sin(ang) * r);
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, roamRadius * 0.75f, NavMesh.AllAreas))
                continue;
            if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(hit.position, awareOfPlayer: false))
                continue;

            agent.isStopped = false;
            agent.SetDestination(hit.position);
            return true;
        }

        return false;
    }

    void TryExitStartSanctuary()
    {
        Vector3 center = DungeonGen.DungeonStartRoomSanctuary.BoundsCenter;
        Vector3 away = transform.position - center;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-4f)
            away = transform.forward;
        away.Normalize();

        float[] distances = { 3f, 5f, 8f, 12f };
        float[] spreads = { 0f, 40f, -40f, 80f, -80f, 120f, -120f };
        for (int d = 0; d < distances.Length; d++)
        {
            for (int s = 0; s < spreads.Length; s++)
            {
                Vector3 dir = Quaternion.AngleAxis(spreads[s], Vector3.up) * away;
                Vector3 candidate = transform.position + dir * distances[d];
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, distances[d] * 0.6f, NavMesh.AllAreas))
                    continue;
                if (DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(hit.position))
                    continue;

                agent.isStopped = false;
                agent.SetDestination(hit.position);
                return;
            }
        }
    }

    Vector3 ResolveRoamCenterWorld() =>
        new Vector3(_fixedRoamCenterXZ.x, transform.position.y, _fixedRoamCenterXZ.z);
}
