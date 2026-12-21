using UnityEngine;

/// <summary>
/// 視野円錐内で <see cref="CombatHumanLayers"/> にいる最初の人体を 1 体にロックし、
/// <see cref="EnemyController"/> / <see cref="CombatAIController"/> の参照を揃える。
/// Tag:Player の Find は行わない（複数体の曖昧さを避ける）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-95)]
public class EnemyVisionHumanTargetAcquirer : MonoBehaviour
{
    static readonly Collider[] OverlapScratch = new Collider[48];

    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] EnemyController enemyController;
    [SerializeField] CombatAIController combatAi;

    void Awake()
    {
        if (vision == null)
            vision = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        if (enemyController == null)
            enemyController = this.GetComponentOrNull<EnemyController>() ?? GetComponentInParent<EnemyController>();
        if (combatAi == null)
            combatAi = this.GetComponentOrNull<CombatAIController>() ?? GetComponentInChildren<CombatAIController>(true);
    }

    void Update()
    {
        var engagement = GetComponent<EnemyEngagementBrain>();
        if (engagement != null && engagement.IsFree)
            return;

        if (!CombatHumanLayers.IsDefined || vision == null)
            return;

        if (!TryPickClosestVisibleHuman(out Transform humanMovementRoot))
            return;

        if (enemyController != null)
            enemyController.AssignSyncedPlayerTarget(humanMovementRoot);
        if (combatAi != null)
            combatAi.target = humanMovementRoot;
    }

    bool TryPickClosestVisibleHuman(out Transform humanMovementRoot)
    {
        humanMovementRoot = null;
        if (!CombatHumanLayers.IsDefined)
            return false;

        LayerMask humanMask = CombatHumanLayers.MaskOnly;
        if (humanMask.value == 0)
            return false;

        Vector3 eye = vision.EyeWorldPosition;
        float maxDist = vision.ViewDistanceMeters;
        float halfAng = vision.HorizontalHalfAngleDegrees;
        LayerMask occ = vision.OcclusionMask;

        int count = Physics.OverlapSphereNonAlloc(eye, maxDist, OverlapScratch, humanMask, QueryTriggerInteraction.Ignore);
        if (count <= 0)
            return false;

        float bestSq = float.MaxValue;
        Transform bestRoot = null;

        for (int i = 0; i < count; i++)
        {
            Collider c = OverlapScratch[i];
            if (c == null)
                continue;
            if (!CombatHumanLayers.GameObjectIsOnHumanLayer(c.gameObject))
                continue;

            Transform root = c.transform.root;
            Vector3 probe = c.bounds.center;
            Vector3 toFlat = probe - eye;
            toFlat.y = 0f;
            float dist = toFlat.magnitude;
            if (dist > maxDist + 1e-3f)
                continue;
            if (dist < 1e-4f)
                continue;

            Vector3 fwd = vision.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-8f)
                continue;
            fwd.Normalize();
            Vector3 dirN = toFlat / Mathf.Max(dist, 1e-4f);
            if (Vector3.Angle(fwd, dirN) > halfAng + 0.5f)
                continue;

            Vector3 dir3 = (probe - eye).normalized;
            float rayLen = Vector3.Distance(eye, probe);
            if (rayLen > 0.02f
                && !CombatLineOfSightUtility.HasClearLineOfSight(eye, probe, vision.transform, root, occ, seeThroughMagicWalls: true))
                continue;

            float sq = toFlat.sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                bestRoot = root;
            }
        }

        if (bestRoot == null)
            return false;

        humanMovementRoot = bestRoot;
        return humanMovementRoot != null;
    }

    static bool IsTransformUnderRoot(Transform t, Transform root)
    {
        if (t == null || root == null)
            return false;
        return t == root || t.IsChildOf(root);
    }
}
