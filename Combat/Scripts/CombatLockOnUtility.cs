using UnityEngine;

/// <summary>
/// ロックオン対象の判定（敵のみ）。
/// </summary>
public static class CombatLockOnUtility
{
    public static bool IsLockableEnemyRoot(Transform root, Transform playerRoot)
    {
        if (root == null || playerRoot == null)
            return false;
        if (root == playerRoot)
            return false;
        if (root.CompareTag("Player") || root.CompareTag("Companion"))
            return false;

        if (ResolveLivingHealth(root) == null)
            return false;

        return HasEnemyIdentity(root);
    }

    public static bool TryResolveEnemyRootFromCollider(Collider col, Transform playerRoot, out Transform enemyRoot)
    {
        enemyRoot = ResolveLockOnEnemyRoot(col != null ? col.transform : null, playerRoot);
        return enemyRoot != null;
    }

    /// <summary>
    /// ロックオン用の敵ルート（1 体分）を解決する。transform.root は複数敵コンテナやシーンルートになり得るため使わない。
    /// </summary>
    public static Transform ResolveLockOnEnemyRoot(Transform from, Transform playerRoot)
    {
        if (from == null || playerRoot == null)
            return null;

        EnemyCombatVitality vitality = from.GetComponentOrNull<EnemyCombatVitality>()
            ?? from.GetComponentInParent<EnemyCombatVitality>(true);
        if (vitality != null)
        {
            Transform resolved = ResolveLockOnEnemyRootFromVitality(vitality, playerRoot);
            if (resolved != null)
                return resolved;
        }

        Transform best = null;
        for (Transform t = from; t != null && t != playerRoot; t = t.parent)
        {
            if (!IsSingleEnemyLockOnNode(t, playerRoot))
                break;
            best = t;
        }

        return best;
    }

    public static Transform ResolveLockOnEnemyRootFromVitality(EnemyCombatVitality vitality, Transform playerRoot)
    {
        if (vitality == null || playerRoot == null)
            return null;

        Transform best = null;
        for (Transform t = vitality.transform; t != null && t != playerRoot; t = t.parent)
        {
            if (!IsSingleEnemyLockOnNode(t, playerRoot))
                break;
            best = t;
        }

        return best;
    }

    static bool IsSingleEnemyLockOnNode(Transform node, Transform playerRoot)
    {
        if (!IsLockableEnemyRoot(node, playerRoot))
            return false;

        int livingVitals = CountLivingEnemyVitalitiesUnder(node);
        if (livingVitals > 1)
            return false;
        if (livingVitals == 1)
            return true;

        return node.GetComponent<Health>() != null;
    }

    static int CountLivingEnemyVitalitiesUnder(Transform root)
    {
        if (root == null)
            return 0;

        EnemyCombatVitality[] vitals = root.GetComponentsInChildren<EnemyCombatVitality>(true);
        int count = 0;
        for (int i = 0; i < vitals.Length; i++)
        {
            EnemyCombatVitality vitality = vitals[i];
            if (vitality == null || !vitality.isActiveAndEnabled || vitality.IsDead)
                continue;
            count++;
        }

        return count;
    }

    public static Vector3 ResolveAimPoint(Transform enemyRoot, float aimHeight = 1.35f)
    {
        if (enemyRoot == null)
            return Vector3.zero;

        EnemyLockOnAimPoint customAim = enemyRoot.GetComponentInChildren<EnemyLockOnAimPoint>(true);
        if (customAim != null)
            return customAim.transform.position;

        EnemyHurtVolume hurt = enemyRoot.GetComponentInChildren<EnemyHurtVolume>(true);
        if (hurt != null && hurt.HurtCollider != null)
            return hurt.HurtCollider.bounds.center;

        EnemySolidBody body = enemyRoot.GetComponentInChildren<EnemySolidBody>(true);
        if (body != null && body.BodyCollider != null)
            return body.BodyCollider.bounds.center;

        EnemyCombatVitality vitality = enemyRoot.GetComponentInChildren<EnemyCombatVitality>(true);
        if (vitality != null)
            return vitality.transform.position + Vector3.up * Mathf.Max(0.2f, aimHeight);

        return enemyRoot.position + Vector3.up * Mathf.Max(0.2f, aimHeight);
    }

    public static bool HasClearLineOfSight(
        Vector3 eye,
        Transform enemyRoot,
        Transform playerRoot,
        float aimHeight,
        LayerMask occlusionMask)
    {
        if (enemyRoot == null)
            return false;

        Vector3 aim = ResolveAimPoint(enemyRoot, aimHeight);
        int mask = occlusionMask.value != 0 ? occlusionMask.value : Physics.DefaultRaycastLayers;
        return CombatLineOfSightUtility.HasClearLineOfSight(eye, aim, playerRoot, enemyRoot, mask);
    }

    static Health ResolveLivingHealth(Transform root)
    {
        if (root == null)
            return null;

        Health health = root.GetComponentOrNull<Health>() ?? root.GetComponentInChildren<Health>(true);
        if (health == null || health.IsDead)
            return null;

        return health;
    }

    static bool HasEnemyIdentity(Transform root)
    {
        if (root.CompareTag(CombatHitTagRules.EnemyTagName))
            return true;

        if (root.GetComponentInChildren<EnemyCombatVitality>(true) != null)
            return true;

        if (root.GetComponentInChildren<EnemyController>(true) != null)
            return true;

        if (root.GetComponentInChildren<EnemyHurtVolume>(true) != null)
            return true;

        if (root.GetComponentInChildren<EnemySolidBody>(true) != null)
            return true;

        Transform t = root;
        while (t != null)
        {
            if (t.CompareTag(CombatHitTagRules.EnemyTagName))
                return true;
            t = t.parent;
        }

        return false;
    }
}
