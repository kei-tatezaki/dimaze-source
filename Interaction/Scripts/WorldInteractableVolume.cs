using UnityEngine;

/// <summary>
/// BoxCollider 体積での近接判定。
/// </summary>
public static class WorldInteractableVolume
{
    const float InsideSqrEpsilon = 1e-5f;

    public static bool IsInside(BoxCollider box, Transform player)
    {
        if (box == null || !box.enabled || player == null)
            return false;

        Vector3 probe = GetPlayerProbePoint(player);
        Vector3 closest = box.ClosestPoint(probe);
        return (closest - probe).sqrMagnitude <= InsideSqrEpsilon;
    }

    public static float GetDistanceSqr(BoxCollider box, Transform player)
    {
        if (box == null || player == null)
            return float.PositiveInfinity;

        if (IsInside(box, player))
            return 0f;

        Vector3 probe = GetPlayerProbePoint(player);
        Vector3 closest = box.ClosestPoint(probe);
        return (closest - probe).sqrMagnitude;
    }

    static Vector3 GetPlayerProbePoint(Transform player)
    {
        Vector3 p = player.position;
        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc != null)
            return p + cc.center;

        return p + Vector3.up * 0.9f;
    }
}
