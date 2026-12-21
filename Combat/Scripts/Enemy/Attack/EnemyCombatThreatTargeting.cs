using UnityEngine;

/// <summary>
/// 敵の追跡・攻撃対象を「攻撃してきた側」に揃える。
/// </summary>
public static class EnemyCombatThreatTargeting
{
    public static Transform ResolveThreatRoot(Transform damageSource)
    {
        if (damageSource == null)
            return null;

        Transform root = damageSource.root;
        if (root != null && (root.CompareTag("Player") || root.CompareTag(CompanionCombatBody.CompanionTag)))
            return root;

        NpcCompanionRuntimeBridge companion = damageSource.GetComponentInParent<NpcCompanionRuntimeBridge>(true);
        if (companion != null)
            return companion.transform;

        if (damageSource.GetComponentInParent<BuddyCombatAI>(true) != null)
            return root != null ? root : damageSource;

        if (damageSource.CompareTag("Player"))
            return damageSource;

        return damageSource;
    }

    public static void AssignThreatTarget(GameObject enemyObject, Transform threat)
    {
        if (enemyObject == null || threat == null)
            return;

        CombatAIController combatAi = enemyObject.GetComponentOrNull<CombatAIController>()
            ?? enemyObject.GetComponentInChildren<CombatAIController>(true)
            ?? enemyObject.GetComponentInParent<CombatAIController>();
        if (combatAi != null)
            combatAi.target = threat;

        EnemyController enemyController = enemyObject.GetComponentOrNull<EnemyController>()
            ?? enemyObject.GetComponentInChildren<EnemyController>(true)
            ?? enemyObject.GetComponentInParent<EnemyController>();
        if (enemyController != null)
            enemyController.AssignSyncedPlayerTarget(threat);

        EnemyNavMeshSimpleTwinDriver twinDriver = enemyObject.GetComponentOrNull<EnemyNavMeshSimpleTwinDriver>()
            ?? enemyObject.GetComponentInChildren<EnemyNavMeshSimpleTwinDriver>(true)
            ?? enemyObject.GetComponentInParent<EnemyNavMeshSimpleTwinDriver>();
        if (twinDriver != null)
            twinDriver.AssignChaseTarget(threat);
    }
}
