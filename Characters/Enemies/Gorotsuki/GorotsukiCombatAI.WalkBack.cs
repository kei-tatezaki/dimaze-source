using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// ゴロツキの AI: 噛みつき以外の攻撃（突進・回転叩きつけ・ヘドロ）の前に、プレイヤーの方を向いたまま歩いて下がる（2026-11-13）。
///
/// <para>
/// 本人 2026-11-12 22:43「突進するときとか、噛みつき以外の攻撃をするときは Player から結構離れるようにしよう。
/// でもその離れるスピードが速過ぎたらむずいから、後ろに引きさがってく感じにしよう」。
/// 前は、噛みつきの間合いで遠距離を引いたときだけ、後ろ回転で 9m/秒・5m 跳び退いていた（追いつけない・隙にならない）。
/// 今は約 <see cref="walkBackDistance"/> m まで、<see cref="walkBackSpeed"/> m/秒で歩いて下がる。追いかければ追いつける速さ。
/// 下がっている途中に噛みつきの間合いまで詰められたら、下がるのをやめて噛みつく（逃げ回る敵にしない）。
/// 下がりきったら（または <see cref="walkBackMaxSeconds"/> 秒・行き止まり）技に入る。
/// </para>
/// 設計: design/ゴロツキの隙_ナックル_最初の部屋_入れ替えUI_1112.md §1-2
/// </summary>
public partial class GorotsukiCombatAI
{
    [Header("噛みつき以外の前に歩いて下がる（2026-11-13）")]
    [SerializeField] bool walkBackBeforeRanged = true;
    [SerializeField, Min(1f)] float walkBackDistance = 9.5f;   // 突進が届くのは 9.5m まで（commitMaxDistance）
    [SerializeField, Min(0.3f)] float walkBackSpeed = 2.2f;
    [SerializeField, Min(0.5f)] float walkBackMaxSeconds = 5f;
    public static bool LogWalkBack;

    bool _walkingBack;
    bool _walkBackReady;      // 下がり終えた。次の 1 回は下がらずに技へ
    float _walkBackStart;
    float _walkBackMinDist;   // 下がっている間で一番離れた距離（詰められたかの判定）

    public bool IsWalkingBack => _walkingBack;
    public string DebugState => _state.ToString();

    /// <summary>この距離から噛みつき以外の技を出すなら、先に下がるか。</summary>
    bool WantsWalkBack(float dist)
    {
        if (!walkBackBeforeRanged || _walkBackReady || sludgeOnly) return false;
        bool hasRanged = UsingSpinChargeAttack || useSludgeShotAttack || _spinSlam != null;
        return hasRanged && dist < walkBackDistance - 0.6f;
    }

    /// <summary>下がり始める。下がる先が無ければ false（その場で技に入る）。</summary>
    bool BeginWalkBack(Transform player)
    {
        if (!TryResolveWalkBackDestination(player.position, out Vector3 dest))
        {
            _walkBackReady = true;
            return false;
        }
        _walkingBack = true;
        _walkBackStart = Time.time;
        _walkBackMinDist = PlanarDistance(player.position);
        if (LogWalkBack) Debug.Log($"[WalkBack] {name} 自分 {transform.position} 相手 {player.position}（{player.name}）→ {dest}");
        _closeDecision = CloseDecision.None;
        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.isStopped = false;
            agent.updateRotation = false;
            agent.stoppingDistance = 0f;
            agent.speed = walkBackSpeed;
            agent.acceleration = _agentBaseAcceleration;
            agent.SetDestination(dest);
        }
        return true;
    }

    void TickWalkBack(Transform player, float dist)
    {
        if (agent == null || !agent.isActiveAndEnabled) { EndWalkBack(true); return; }
        agent.isStopped = false;
        agent.speed = walkBackSpeed;
        agent.stoppingDistance = 0f;
        agent.updateRotation = false;
        FaceTarget(player.position, backOffTurnDegreesPerSecond);   // 背を向けず、見たまま下がる

        float t = Time.time - _walkBackStart;
        // 追いかけて詰められたら噛む（立ち止まっている相手からは、近くても下がりきる）
        _walkBackMinDist = Mathf.Max(_walkBackMinDist, dist);
        if (t > 0.4f && dist <= MeleeEngageDistance && (dist < _walkBackMinDist - 0.6f || t > 1.0f))   // 1 秒たっても噛みつきの間合いにいる＝ついて来ている
        {
            EndWalkBack(false);
            FaceTarget(player.position);
            _attackRoutine = StartCoroutine(AttackRoutine());
            return;
        }
        bool far = dist >= walkBackDistance - 0.6f;
        bool arrived = t > 0.3f && !agent.pathPending && agent.remainingDistance <= 0.35f;
        if (far || arrived || t >= walkBackMaxSeconds)
        {
            EndWalkBack(false);
            _walkBackReady = true;
            TryBeginAttackCore(player, ignoreSpinMinDistance: false);   // 下がり終えたのでヘドロも選べる（true だとヘドロを飛ばして噛みつきに落ちていた・2026-11-13 見回り）
            _walkBackReady = false;
            if (!IsAttackInProgress) EnemyAttackTokens.Release(this);
        }
    }

    void EndWalkBack(bool releaseToken)
    {
        if (!_walkingBack) return;
        _walkingBack = false;
        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.updateRotation = true;
            agent.isStopped = true;
        }
        if (releaseToken) EnemyAttackTokens.Release(this);
    }

    /// <summary>プレイヤーから walkBackDistance 離れた所。真後ろが塞がっていれば斜め後ろ。</summary>
    bool TryResolveWalkBackDestination(Vector3 playerPos, out Vector3 dest)
    {
        dest = transform.position;
        Vector3 away = transform.position - playerPos;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f) away = -transform.forward;
        away.Normalize();
        float now = PlanarDistance(playerPos);
        float need = Mathf.Max(0.5f, walkBackDistance - now);
        float[] spread = { 0f, 25f, -25f, 50f, -50f, 75f, -75f };
        for (int i = 0; i < spread.Length; i++)
        {
            Vector3 dir = Quaternion.AngleAxis(spread[i], Vector3.up) * away;
            // 遠い順に試す（壁が近ければ届く所まで）
            for (float k = 1f; k >= 0.35f; k -= 0.325f)
            {
                Vector3 candidate = transform.position + dir * need * k;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1.2f, NavMesh.AllAreas)) continue;
                Vector3 gained = hit.position - playerPos; gained.y = 0f;
                if (gained.magnitude <= now + 1.5f) continue;   // ほとんど離れない所へは行かない
                if (NavMesh.Raycast(transform.position, hit.position, out _, NavMesh.AllAreas)) continue;   // まっすぐ下がれない（壁の向こう）
                dest = hit.position;
                return true;
            }
        }
        return false;
    }
}
