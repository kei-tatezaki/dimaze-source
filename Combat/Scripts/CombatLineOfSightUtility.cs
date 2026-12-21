using UnityEngine;

/// <summary>
/// 視界・攻撃ヒット共有の遮蔽判定。壁（静的環境）で遮られていれば見えない／当たらない。
/// </summary>
public static class CombatLineOfSightUtility
{
    static readonly RaycastHit[] RaycastScratch = new RaycastHit[24];

    /// <summary>目標まで遮蔽物がなく、対象 Transform 上の当たりに届くか。</summary>
    public static bool HasClearLineOfSight(
        Vector3 eye,
        Vector3 targetPoint,
        Transform observerRoot,
        Transform targetRoot,
        LayerMask occlusionMask) =>
        HasClearLineOfSight(eye, targetPoint, observerRoot, targetRoot, occlusionMask, seeThroughMagicWalls: false);

    /// <param name="seeThroughMagicWalls">
    /// true: 魔法壁（<see cref="MagicWall"/>）を素通しで見る。<b>目（視界）だけに使う</b> ――
    /// 魔法壁は光る膜なので向こうが見えるが、体や刃は通さない（近接の当たり線には使わない）。
    /// 敵が壁越しにプレイヤーを見つけて魔法を撃つと、壁で跳ね返って自分に返る。
    /// </param>
    public static bool HasClearLineOfSight(
        Vector3 eye,
        Vector3 targetPoint,
        Transform observerRoot,
        Transform targetRoot,
        LayerMask occlusionMask,
        bool seeThroughMagicWalls)
    {
        Vector3 delta = targetPoint - eye;
        float maxDist = delta.magnitude;
        if (maxDist < 0.02f)
            return targetRoot != null;

        Vector3 dir = delta / maxDist;
        int count = RaycastBothSides(eye, dir, maxDist, occlusionMask);

        if (count <= 0)
            return TargetBodyReachesPoint(targetRoot, targetPoint, maxDist);

        System.Array.Sort(RaycastScratch, 0, count, RaycastHitDistanceComparer.Instance);

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = RaycastScratch[i];
            if (hit.collider == null)
                continue;

            if (IsTransformUnderRoot(hit.transform, observerRoot))
                continue;

            if (targetRoot != null && IsTransformUnderRoot(hit.transform, targetRoot))
                return true;

            if (seeThroughMagicWalls && hit.collider.GetComponentInParent<MagicWall>() != null)
                continue;

            if (IsEnvironmentOccluder(hit.collider))
                return false;
        }

        return TargetBodyReachesPoint(targetRoot, targetPoint, maxDist);
    }

    /// <summary>
    /// 近接ダメージ用。攻撃者と対象の胴高をつなぐ線が壁に遮られていないか。
    /// </summary>
    public static bool HasClearCombatHitLine(
        Transform attackerRoot,
        Transform targetRoot,
        float attackerEyeHeight = 1.05f,
        float targetAimHeight = 1.05f)
    {
        if (attackerRoot == null || targetRoot == null)
            return false;

        Vector3 eye = attackerRoot.position + Vector3.up * Mathf.Max(0.2f, attackerEyeHeight);
        Vector3 aim = targetRoot.position + Vector3.up * Mathf.Max(0.2f, targetAimHeight);
        return HasClearLineOfSight(eye, aim, attackerRoot, targetRoot, Physics.DefaultRaycastLayers);
    }

    /// <summary>
    /// 飛翔弾の1ステップ移動中に、環境壁へ当たったか。当たった場合 hit に結果を入れる。
    /// ダンジョン壁は非凸 MeshCollider のため Raycast を使う。
    /// </summary>
    public static bool TryGetEnvironmentBlockAlongMove(
        Vector3 origin,
        Vector3 moveDelta,
        float radius,
        Transform ignoreRoot,
        out RaycastHit blockHit)
    {
        blockHit = default;
        float distance = moveDelta.magnitude;
        if (distance <= 1e-5f)
            return false;

        Vector3 dir = moveDelta / distance;
        return TryEnvironmentRayBlock(
            origin,
            dir,
            distance + Mathf.Max(0.02f, radius),
            ignoreRoot,
            out blockHit);
    }

    static bool TryEnvironmentRayBlock(
        Vector3 origin,
        Vector3 dir,
        float distance,
        Transform ignoreRoot,
        out RaycastHit blockHit)
    {
        blockHit = default;
        int count = RaycastBothSides(origin, dir, distance, Physics.DefaultRaycastLayers);

        if (count <= 0)
            return false;

        System.Array.Sort(RaycastScratch, 0, count, RaycastHitDistanceComparer.Instance);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = RaycastScratch[i];
            if (hit.collider == null)
                continue;
            if (IsTransformUnderRoot(hit.transform, ignoreRoot))
                continue;
            if (!IsEnvironmentOccluder(hit.collider))
                continue;

            blockHit = hit;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 壁の裏側からでも当たるレイ（10/16）。ダンジョンの壁は片面の MeshCollider なので、
    /// 部屋の外側（裏面）から撃つと素通りしていた ―― ウォッチャーのビームや視線が壁を抜けていた原因。
    /// </summary>
    static int RaycastBothSides(Vector3 origin, Vector3 dir, float distance, int mask)
    {
        bool prev = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            return Physics.RaycastNonAlloc(origin, dir, RaycastScratch, distance, mask, QueryTriggerInteraction.Ignore);
        }
        finally
        {
            Physics.queriesHitBackfaces = prev;
        }
    }

    public static bool IsEnvironmentOccluder(Collider col)
    {
        if (col == null || col.isTrigger)
            return false;

        if (CombatBodyTypeLayers.IsDefined && CombatBodyTypeLayers.GameObjectIsOnBodyTypeLayer(col.gameObject))
            return false;

        if (col.GetComponentInParent<EnemySolidBody>() != null)
            return false;

        Transform root = col.transform.root;
        if (root.CompareTag("Player") || root.CompareTag("Enemy"))
            return false;

        if (root.CompareTag(CompanionCombatBody.CompanionTag))
            return false;

        if (root.GetComponent<EnemyCombatVitality>() != null)
            return false;

        Health health = col.GetComponentInParent<Health>();
        if (health != null
            && (health.CompareTag("Player")
                || health.CompareTag("Enemy")
                || health.CompareTag(CompanionCombatBody.CompanionTag)))
            return false;

        return true;
    }

    static bool TargetBodyReachesPoint(Transform targetRoot, Vector3 targetPoint, float maxDist)
    {
        if (targetRoot == null)
            return false;

        CharacterController cc = targetRoot.GetComponentOrNull<CharacterController>()
            ?? targetRoot.GetComponentInChildren<CharacterController>(true);
        if (cc != null && cc.enabled)
        {
            Bounds b = cc.bounds;
            if (b.SqrDistance(targetPoint) <= 0.25f)
                return true;
        }

        Collider[] colliders = targetRoot.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider col = colliders[i];
            if (col == null || !col.enabled || col.isTrigger)
                continue;

            if (col.bounds.SqrDistance(targetPoint) <= 0.25f)
                return true;
        }

        return Vector3.Distance(targetRoot.position, targetPoint) <= maxDist + 0.35f;
    }

    static bool IsTransformUnderRoot(Transform t, Transform root)
    {
        if (t == null || root == null)
            return false;
        return t == root || t.IsChildOf(root);
    }

    sealed class RaycastHitDistanceComparer : System.Collections.Generic.IComparer<RaycastHit>
    {
        public static readonly RaycastHitDistanceComparer Instance = new();

        public int Compare(RaycastHit x, RaycastHit y) => x.distance.CompareTo(y.distance);
    }
}
