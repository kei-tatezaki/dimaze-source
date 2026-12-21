using UnityEngine;

/// <summary>
/// 原神の自動索敵（Targeting Score）を近似的に再現するユーティリティ。
/// コミュニティ解析: 距離 70% + 正面度 30%、現ターゲット 1.2 倍。
/// </summary>
public static class GenshinMeleeTargetingUtility
{
    public const float DistanceWeight = 0.7f;
    public const float AngleWeight = 0.3f;
    public const float CurrentTargetCoefficient = 1.2f;
    public const float MeleeAltitudeLimitMeters = 2f;
    public const float AltitudePenaltyCoefficient = 0.2f;
    public const float DefaultMeleeZoneRadiusMeters = 5f;

    public static float ComputeTargetingScore(
        Vector3 characterPosition,
        Vector3 characterFlatForward,
        Transform enemyRoot,
        float zoneRadius,
        Transform currentTarget,
        float aimHeight)
    {
        if (enemyRoot == null || zoneRadius <= 0.01f)
            return -1f;

        if (characterFlatForward.sqrMagnitude < 1e-8f)
            characterFlatForward = Vector3.forward;
        characterFlatForward.Normalize();

        Vector3 aim = CombatLockOnUtility.ResolveAimPoint(enemyRoot, aimHeight);
        Vector3 toTarget = aim - characterPosition;

        float altitudeDiff = Mathf.Abs(toTarget.y);
        float altitudeCoeff = altitudeDiff > MeleeAltitudeLimitMeters
            ? AltitudePenaltyCoefficient
            : 1f;

        toTarget.y = 0f;
        float dist = toTarget.magnitude;
        if (dist < 1e-4f || dist > zoneRadius)
            return -1f;

        Vector3 dir = toTarget / dist;
        float distTerm = 1f - dist / zoneRadius;
        float angle = Vector3.Angle(characterFlatForward, dir);
        float angleTerm = 1f - angle / 180f;

        float currentCoeff = currentTarget == enemyRoot ? CurrentTargetCoefficient : 1f;
        return (DistanceWeight * distTerm + AngleWeight * angleTerm)
            * currentCoeff
            * altitudeCoeff;
    }

    public static bool TryFindBestTarget(
        Vector3 characterPosition,
        Vector3 characterFlatForward,
        Transform playerRoot,
        float zoneRadius,
        Transform currentTarget,
        float aimHeight,
        LayerMask enemyLayers,
        Collider[] overlapBuffer,
        bool excludePlayerTag,
        out Transform bestTarget,
        out float bestScore,
        float maxVerticalHalfHeight = float.MaxValue)
    {
        bestTarget = null;
        bestScore = -1f;
        if (overlapBuffer == null || overlapBuffer.Length == 0 || playerRoot == null)
            return false;

        Vector3 origin = characterPosition + Vector3.up * Mathf.Clamp(aimHeight, 0.2f, 2.5f);
        int mask = enemyLayers.value != 0 ? enemyLayers.value : Physics.DefaultRaycastLayers;
        int count = Physics.OverlapSphereNonAlloc(
            origin,
            Mathf.Max(0.05f, zoneRadius),
            overlapBuffer,
            mask,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];
            if (col == null)
                continue;

            if (!CombatLockOnUtility.TryResolveEnemyRootFromCollider(col, playerRoot, out Transform enemyRoot))
                continue;
            if (excludePlayerTag && enemyRoot.CompareTag("Player"))
                continue;

            Vector3 aimPoint = CombatLockOnUtility.ResolveAimPoint(enemyRoot, aimHeight);
            if (Mathf.Abs(aimPoint.y - characterPosition.y) > Mathf.Max(0.5f, maxVerticalHalfHeight))
                continue;

            float score = ComputeTargetingScore(
                characterPosition,
                characterFlatForward,
                enemyRoot,
                zoneRadius,
                currentTarget,
                aimHeight);
            if (score <= bestScore)
                continue;

            bestScore = score;
            bestTarget = enemyRoot;
        }

        return bestTarget != null && bestScore > 0f;
    }
}
