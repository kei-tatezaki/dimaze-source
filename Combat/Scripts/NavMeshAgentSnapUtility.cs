using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// NavMeshAgent が床から浮いた／メッシュ外に出たときに NavMesh へ戻す。
/// </summary>
public static class NavMeshAgentSnapUtility
{
    public static bool TrySnapOntoNavMesh(
        NavMeshAgent agent,
        float sampleRadius = 16f,
        float verticalSearch = 48f)
    {
        if (agent == null)
            return false;

        if (agent.isOnNavMesh)
            return true;

        Transform root = agent.transform;
        int areaMask = agent.areaMask;

        if (TrySampleNear(root.position, sampleRadius, areaMask, out NavMeshHit hit))
            return WarpAgent(agent, hit.position);

        Vector3 rayStart = root.position + Vector3.up * 4f;
        if (Physics.Raycast(
                rayStart,
                Vector3.down,
                out RaycastHit ground,
                verticalSearch,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore)
            && TrySampleNear(ground.point + Vector3.up * 0.08f, sampleRadius, areaMask, out hit))
        {
            return WarpAgent(agent, hit.position);
        }

        float step = Mathf.Max(1f, verticalSearch / 12f);
        for (float drop = step; drop <= verticalSearch; drop += step)
        {
            if (!TrySampleNear(root.position - Vector3.up * drop, sampleRadius, areaMask, out hit))
                continue;

            return WarpAgent(agent, hit.position);
        }

        return agent.isOnNavMesh;
    }

    /// <summary>
    /// スクリプトで transform を直接動かした後（突進・跳躍・壁登りなど）、
    /// NavMeshAgent に位置制御を返す。
    ///
    /// ■ なぜ専用の関数が要るのか
    /// updatePosition = false の間、Agent の「内部位置」は transform と切り離される。
    /// nextPosition への代入は Agent が NavMesh 上に居るときしか内部位置へ反映されないので、
    /// 移動中に NavMesh の外へ出た敵は内部位置が「最後に NavMesh 上に居た座標」で止まったままになる。
    /// その状態で updatePosition = true に戻すと、Unity は次のフレームで
    /// transform を内部位置へ引き戻す ＝ 攻撃前どころか、ずっと前の座標へワープする。
    ///
    /// ランタイムベイクの NavMesh はエディタとビルドで形が変わり得る（読み取り不可メッシュは
    /// ビルドのベイクで収集されない）ため、この事故は「ビルドでだけ起きる」ように見える。
    ///
    /// ■ 方針（3段）
    /// 1. 内部位置を今の transform に一致させられたら、そのまま制御を返す。
    /// 2. 一致させられないときは、逆に<b>体を内部位置へ引き戻して</b>制御を返す。
    ///    内部位置は定義上 NavMesh の上にあるので、これは必ず成功する。見えるワープになるが、
    ///    ここで諦めると updatePosition が false のまま残り、その個体は二度と歩かない ――
    ///    AI は生きているので、その場から遠距離攻撃だけ撃ち続ける置物になる。
    ///    ワープは事故だが、直せない硬直よりは軽い。
    /// 3. 内部位置さえ NavMesh から外れていたら、そこで初めて false のまま維持する。
    ///
    /// 2 に落ちること自体が異常なので、いずれの経路も LogError で必ず残す。
    /// 呼び出し側は<b>そもそも NavMesh の外へ出ない</b>ように移動を切る責任がある
    /// （突進なら EnemyTelegraphedSpinCharge.ClampDashToNavMeshEdge）。
    /// </summary>
    /// <param name="agent">対象 Agent。</param>
    /// <param name="restoreUpdateRotation">回転制御も返すか。</param>
    /// <param name="sampleRadius">最初に NavMesh を探す半径。</param>
    /// <param name="maxSampleRadius">ここまで広げても見つからなければ制御を返さない。</param>
    /// <param name="context">ログのクリック先。</param>
    /// <returns>制御を返せたら true。</returns>
    public static bool TryHandBackControlAfterScriptedMove(
        NavMeshAgent agent,
        bool restoreUpdateRotation = true,
        float sampleRadius = 1.5f,
        float maxSampleRadius = 8f,
        Object context = null)
    {
        if (agent == null || !agent.isActiveAndEnabled)
            return false;

        Transform self = agent.transform;
        Vector3 desired = self.position;

        if (TryAlignAgentInternalPosition(agent, desired, sampleRadius, maxSampleRadius, out Vector3 landed))
        {
            agent.nextPosition = landed;
            agent.velocity = Vector3.zero;
            agent.updatePosition = true;
            if (restoreUpdateRotation)
                agent.updateRotation = true;

            float slip = Vector3.Distance(desired, landed);
            if (slip > 0.5f)
            {
                Debug.LogWarning(
                    "[NavMeshAgentSnapUtility] スクリプト移動の着地点が NavMesh 外でした。"
                    + slip.ToString("F2") + "m 引き戻して制御を返します: "
                    + desired + " → " + landed
                    + "（ビルドで頻発するなら、そのモジュールのメッシュが Read/Write 無効で"
                    + " ランタイムベイクに乗っていない可能性があります）",
                    context != null ? context : agent);
            }

            return true;
        }

        // ここまでで transform の周りに NavMesh が見つからなかった。
        //
        // <b>ここで諦めると、その個体は二度と歩かない。</b>
        // updatePosition が false のままだと NavMeshAgent は内部位置だけを進め、
        // transform には一切書かない。AI 側は生きているので、その場に根が生えたまま
        // 遠距離攻撃だけ撃ち続ける置物になる（実測: ゴロツキ主が突進で NavMesh 外へ出たあと、
        // 同じ座標で復帰に失敗し続け、ヘドロ弾だけ撃っていた）。
        // agent.isOnNavMesh は<b>内部位置</b>を見るので true のままで、
        // 呼び出し側の「NavMesh から落ちたら復帰」処理も素通りする ―― 自力では絶対に治らない。
        //
        // Agent の内部位置は<b>定義上 NavMesh の上にある</b>。そこへ体を戻せば必ず復帰できる。
        // 見えるワープは事故だが、恒久的な硬直よりは軽い。直せない状態を残さない方を取る。
        Vector3 internalPosition = agent.nextPosition;
        Quaternion keepRotation = self.rotation;
        if (NavMesh.SamplePosition(
                internalPosition,
                out NavMeshHit internalHit,
                Mathf.Max(1f, maxSampleRadius),
                agent.areaMask)
            && agent.Warp(internalHit.position))
        {
            self.rotation = keepRotation;
            agent.nextPosition = internalHit.position;
            agent.velocity = Vector3.zero;
            agent.updatePosition = true;
            if (restoreUpdateRotation)
                agent.updateRotation = true;

            Debug.LogError(
                "[NavMeshAgentSnapUtility] " + agent.name
                + " の着地点 " + desired + " の周囲 " + maxSampleRadius.ToString("F1")
                + "m 以内に NavMesh がありません。Agent の内部位置 " + internalHit.position
                + " へ引き戻して復帰しました（"
                + Vector3.Distance(desired, internalHit.position).ToString("F1") + "m のワープ）。"
                + " スクリプト移動が NavMesh の外へ出ています ―― ベイク漏れか、移動側の縁チェックを疑うこと。",
                context != null ? context : agent);
            return true;
        }

        // 制御を返すとワープするので、返さない。動けなくなるが位置は壊れない。
        agent.updatePosition = false;
        agent.velocity = Vector3.zero;
        Debug.LogError(
            "[NavMeshAgentSnapUtility] " + agent.name + " の着地点から半径 "
            + maxSampleRadius.ToString("F1") + "m 以内に NavMesh がありません: " + desired
            + " / Agent 内部位置 " + agent.nextPosition
            + "。updatePosition を false のまま維持してワープを防ぎます。",
            context != null ? context : agent);
        return false;
    }

    static bool TryAlignAgentInternalPosition(
        NavMeshAgent agent,
        Vector3 desired,
        float sampleRadius,
        float maxSampleRadius,
        out Vector3 landed)
    {
        Transform self = agent.transform;
        Quaternion rotation = self.rotation;
        landed = desired;

        float radius = Mathf.Max(0.05f, sampleRadius);
        float limit = Mathf.Max(radius, maxSampleRadius);

        while (true)
        {
            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, radius, agent.areaMask)
                && agent.Warp(hit.position))
            {
                self.rotation = rotation;
                landed = hit.position;
                return agent.isOnNavMesh;
            }

            if (radius >= limit)
                return false;

            radius = Mathf.Min(radius * 2f, limit);
        }
    }

    static bool TrySampleNear(Vector3 position, float radius, int areaMask, out NavMeshHit hit) =>
        NavMesh.SamplePosition(position, out hit, radius, areaMask);

    static bool WarpAgent(NavMeshAgent agent, Vector3 position)
    {
        Quaternion rotation = agent.transform.rotation;
        bool wasEnabled = agent.enabled;
        if (!wasEnabled)
            agent.enabled = true;

        agent.Warp(position);
        agent.transform.rotation = rotation;
        agent.nextPosition = position;
        agent.velocity = Vector3.zero;

        if (!wasEnabled)
            agent.enabled = wasEnabled;

        return agent.isOnNavMesh;
    }
}
