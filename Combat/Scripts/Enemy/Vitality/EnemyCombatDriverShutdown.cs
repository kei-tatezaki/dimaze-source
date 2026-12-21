using UnityEngine;

/// <summary>
/// 死亡時などに、追従・戦闘ドライバを階層まとめて止める（重複実装を避けるための単一入口）。
/// </summary>
public static class EnemyCombatDriverShutdown
{
    public static void Apply(Transform root)
    {
        if (root == null)
            return;

        foreach (EnemyController ec in root.GetComponentsInChildren<EnemyController>(true))
        {
            if (ec != null)
                ec.enabled = false;
        }

        foreach (CombatAIController c in root.GetComponentsInChildren<CombatAIController>(true))
        {
            if (c != null)
                c.enabled = false;
        }

        foreach (EnemyNavMeshSimpleTwinDriver twin in root.GetComponentsInChildren<EnemyNavMeshSimpleTwinDriver>(true))
        {
            if (twin != null)
                twin.enabled = false;
        }

        foreach (EnemyNavMeshVisionChase chase in root.GetComponentsInChildren<EnemyNavMeshVisionChase>(true))
        {
            if (chase != null)
                chase.enabled = false;
        }

        foreach (EnemyEngagementBrain brain in root.GetComponentsInChildren<EnemyEngagementBrain>(true))
        {
            if (brain != null)
                brain.enabled = false;
        }

        foreach (EnemyAlertOrbitMovement orbit in root.GetComponentsInChildren<EnemyAlertOrbitMovement>(true))
        {
            if (orbit != null)
                orbit.enabled = false;
        }

        foreach (GorotsukiCombatAI slimeMushroom in root.GetComponentsInChildren<GorotsukiCombatAI>(true))
        {
            if (slimeMushroom != null)
                slimeMushroom.enabled = false;
        }

        // ダウン演出は死亡アニメを上書きするので必ず止める。
        // enabled = false だけだと OnDisable 経由で Animator を触るため、先に死亡用キャンセルを呼ぶ。
        foreach (EnemyDownStateController down in root.GetComponentsInChildren<EnemyDownStateController>(true))
        {
            if (down == null)
                continue;

            down.CancelDownForDeath();
            down.enabled = false;
        }

        // 突進はコルーチン駆動で、止めないと死んだあとも最後まで突進モーションを再生する。
        // AI 本体を disabled にしてもこのコンポーネントは別なので効かない。
        foreach (EnemyTelegraphedSpinCharge spin in root.GetComponentsInChildren<EnemyTelegraphedSpinCharge>(true))
        {
            if (spin != null)
                spin.CancelForDeath();
        }

        SilencePendingAnimatorMotion(root);
    }

    /// <summary>
    /// 予約済みのトリガと動作フラグを全部落とす。
    /// AnyState 遷移は Death ステートからも発火するので、攻撃の瞬間に死ぬと
    /// 「Death に入った直後、消化されずに残った Attack トリガで攻撃モーションを再生してから死ぬ」が起きる。
    /// 死亡トリガはこの後に立てるため、ここで全トリガを消して問題ない。
    /// </summary>
    static void SilencePendingAnimatorMotion(Transform root)
    {
        foreach (Animator anim in root.GetComponentsInChildren<Animator>(true))
        {
            if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
                continue;

            // 攻撃中は Animator.speed を落とすドライバがいる。
            // 死亡でそのコルーチンが止まると戻されず、死亡モーションがスローになる。
            if (!Mathf.Approximately(anim.speed, 1f))
                anim.speed = 1f;

            foreach (AnimatorControllerParameter p in anim.parameters)
            {
                switch (p.type)
                {
                    case AnimatorControllerParameterType.Trigger:
                        anim.ResetTrigger(p.nameHash);
                        break;

                    // Move / IsRunning / IsSpinCharging / IsStunned など、
                    // 立てっぱなしだと死体が動き続ける動作フラグ
                    case AnimatorControllerParameterType.Bool:
                        anim.SetBool(p.nameHash, false);
                        break;
                }
            }
        }
    }
}
