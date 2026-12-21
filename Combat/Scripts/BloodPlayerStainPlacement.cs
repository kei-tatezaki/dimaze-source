using UnityEngine;

/// <summary>
/// プレイヤー体表面への返り血デカール向きを決める。
/// </summary>
public static class BloodPlayerStainPlacement
{
    public static Vector3 ResolveOutwardNormal(Transform anchor, Vector3 worldHitPoint, Vector3 hintNormal)
    {
        if (anchor == null)
            return NormalizeOrFallback(hintNormal, Vector3.forward);

        if (TryRaycastPlayerSurface(anchor, worldHitPoint, hintNormal, out Vector3 normal, out _))
            return normal;

        if (TrySkinnedBoundsNormal(anchor, worldHitPoint, out normal))
            return normal;

        Vector3 local = anchor.InverseTransformPoint(worldHitPoint);
        Vector3 localDir = new Vector3(local.x, local.y * 0.2f, local.z);
        if (localDir.sqrMagnitude > 1e-6f)
            return anchor.TransformDirection(localDir.normalized).normalized;

        return NormalizeOrFallback(hintNormal, anchor.forward);
    }

    public static bool TryResolveSurfacePoint(
        Transform anchor,
        Vector3 worldHitPoint,
        Vector3 hintNormal,
        out Vector3 surfacePoint,
        out Vector3 surfaceNormal)
    {
        surfacePoint = worldHitPoint;
        surfaceNormal = ResolveOutwardNormal(anchor, worldHitPoint, hintNormal);

        if (anchor == null)
            return false;

        if (TryRaycastPlayerSurface(anchor, worldHitPoint, hintNormal, out surfaceNormal, out surfacePoint))
            return true;

        surfacePoint = worldHitPoint;
        return false;
    }

    static bool TryRaycastPlayerSurface(
        Transform anchor,
        Vector3 worldHitPoint,
        Vector3 hintNormal,
        out Vector3 normal,
        out Vector3 surfacePoint)
    {
        normal = Vector3.up;
        surfacePoint = worldHitPoint;

        Vector3 probeDir = hintNormal.sqrMagnitude > 1e-6f
            ? hintNormal.normalized
            : (worldHitPoint - anchor.position).normalized;
        if (probeDir.sqrMagnitude < 1e-6f)
            probeDir = anchor.forward;

        Vector3 origin = worldHitPoint + probeDir * 0.4f;
        var ray = new Ray(origin, -probeDir);
        float bestDist = float.MaxValue;
        bool found = false;

        Collider[] colliders = anchor.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider col = colliders[i];
            if (col == null || !col.enabled || col.isTrigger)
                continue;

            if (!col.Raycast(ray, out RaycastHit hit, 0.75f))
                continue;

            if (hit.distance >= bestDist)
                continue;

            bestDist = hit.distance;
            normal = hit.normal.sqrMagnitude > 1e-6f ? hit.normal.normalized : probeDir;
            surfacePoint = hit.point;
            found = true;
        }

        return found;
    }

    static bool TrySkinnedBoundsNormal(Transform anchor, Vector3 worldHitPoint, out Vector3 normal)
    {
        normal = Vector3.up;
        SkinnedMeshRenderer skinned = anchor.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (skinned == null)
            return false;

        Vector3 dir = worldHitPoint - skinned.bounds.center;
        if (dir.sqrMagnitude < 1e-6f)
            return false;

        normal = dir.normalized;
        return true;
    }

    static Vector3 NormalizeOrFallback(Vector3 direction, Vector3 fallback)
    {
        if (direction.sqrMagnitude > 1e-6f)
            return direction.normalized;

        return fallback.sqrMagnitude > 1e-6f ? fallback.normalized : Vector3.forward;
    }
}
