using UnityEngine;

/// <summary>
/// 罠ヒット判定用のプレイヤー CC カプセル。ノックバック中は寝た姿勢に合わせて低くする。
/// </summary>
public static class PlayerTrapBodyContact
{
    public const float DefaultMaxSeparation = 0.03f;

    static readonly Collider[] OverlapBuffer = new Collider[64];

    public static bool IsTouching(CharacterController cc, Collider trap, float maxSeparation)
    {
        if (cc == null || trap == null || !cc.enabled || !trap.enabled)
            return false;

        GetCapsuleWorld(cc, out Vector3 bottom, out Vector3 top, out float radius);
        float testRadius = radius + Mathf.Max(0f, maxSeparation);

        // Trigger では ClosestPoint が使えないため、形状別の幾何判定を優先する。
        if (trap is CapsuleCollider capsule)
            return IsTouchingCapsule(bottom, top, testRadius, capsule);
        if (trap is SphereCollider sphere)
            return IsTouchingSphere(bottom, top, testRadius, sphere);
        if (trap is BoxCollider box)
            return IsTouchingBox(bottom, top, testRadius, box);

        return IsTouchingViaOverlap(bottom, top, testRadius, trap);
    }

    public static void GetCapsuleWorld(
        CharacterController cc,
        out Vector3 bottom,
        out Vector3 top,
        out float radius)
    {
        radius = cc.radius;

        if (PlayerKnockbackController.IsKnockbackLockActive)
            GetKnockdownCapsule(cc, out bottom, out top);
        else
            GetStandingCapsule(cc, out bottom, out top);
    }

    static void GetStandingCapsule(CharacterController cc, out Vector3 bottom, out Vector3 top)
    {
        Vector3 center = cc.transform.TransformPoint(cc.center);
        float cylinderHalf = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
        bottom = center - Vector3.up * cylinderHalf;
        top = center + Vector3.up * cylinderHalf;
    }

    static void GetKnockdownCapsule(CharacterController cc, out Vector3 bottom, out Vector3 top)
    {
        float proneHeight = Mathf.Clamp(cc.height * 0.42f, cc.radius * 2.1f, cc.height * 0.58f);
        float cylinderHalf = Mathf.Max(0f, proneHeight * 0.5f - cc.radius);
        Vector3 lowCenter = cc.transform.position + Vector3.up * (cc.skinWidth + cc.radius + cylinderHalf);
        bottom = lowCenter - Vector3.up * cylinderHalf;
        top = lowCenter + Vector3.up * cylinderHalf;
    }

    static bool IsTouchingCapsule(
        Vector3 bottom,
        Vector3 top,
        float testRadius,
        CapsuleCollider capsule)
    {
        GetColliderCapsuleWorld(capsule, out Vector3 trapBottom, out Vector3 trapTop, out float trapRadius);
        float dist = DistanceSegmentSegment(bottom, top, trapBottom, trapTop);
        return dist <= testRadius + trapRadius;
    }

    static bool IsTouchingSphere(
        Vector3 bottom,
        Vector3 top,
        float testRadius,
        SphereCollider sphere)
    {
        Vector3 center = sphere.transform.TransformPoint(sphere.center);
        float scale = MaxAbsScale(sphere.transform);
        float trapRadius = sphere.radius * scale;
        return DistancePointToSegment(center, bottom, top) <= testRadius + trapRadius;
    }

    static bool IsTouchingBox(
        Vector3 bottom,
        Vector3 top,
        float testRadius,
        BoxCollider box)
    {
        // セグメント上の数点をサンプルし、ボックス表面までの距離で判定する。
        const int samples = 5;
        for (int i = 0; i < samples; i++)
        {
            float t = samples == 1 ? 0.5f : i / (float)(samples - 1);
            Vector3 p = Vector3.Lerp(bottom, top, t);
            Vector3 local = box.transform.InverseTransformPoint(p) - box.center;
            Vector3 half = box.size * 0.5f;
            Vector3 closestLocal = new Vector3(
                Mathf.Clamp(local.x, -half.x, half.x),
                Mathf.Clamp(local.y, -half.y, half.y),
                Mathf.Clamp(local.z, -half.z, half.z));
            Vector3 closestWorld = box.transform.TransformPoint(box.center + closestLocal);
            if ((closestWorld - p).sqrMagnitude <= testRadius * testRadius)
                return true;
        }

        return false;
    }

    static bool IsTouchingViaOverlap(Vector3 bottom, Vector3 top, float testRadius, Collider trap)
    {
        int count = Physics.OverlapCapsuleNonAlloc(
            bottom,
            top,
            testRadius,
            OverlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        int limit = Mathf.Min(count, OverlapBuffer.Length);
        for (int i = 0; i < limit; i++)
        {
            if (OverlapBuffer[i] == trap)
                return true;
        }

        return false;
    }

    static void GetColliderCapsuleWorld(
        CapsuleCollider capsule,
        out Vector3 bottom,
        out Vector3 top,
        out float radius)
    {
        Transform t = capsule.transform;
        float scaleX = Mathf.Abs(t.lossyScale.x);
        float scaleY = Mathf.Abs(t.lossyScale.y);
        float scaleZ = Mathf.Abs(t.lossyScale.z);
        float radialScale = capsule.direction == 0
            ? Mathf.Max(scaleY, scaleZ)
            : capsule.direction == 1
                ? Mathf.Max(scaleX, scaleZ)
                : Mathf.Max(scaleX, scaleY);
        float heightScale = capsule.direction == 0
            ? scaleX
            : capsule.direction == 1
                ? scaleY
                : scaleZ;

        radius = capsule.radius * radialScale;
        float height = Mathf.Max(capsule.height * heightScale, radius * 2f);
        float cylinderHalf = Mathf.Max(0f, height * 0.5f - radius);

        Vector3 axis = capsule.direction == 0
            ? t.right
            : capsule.direction == 1
                ? t.up
                : t.forward;
        Vector3 center = t.TransformPoint(capsule.center);
        bottom = center - axis * cylinderHalf;
        top = center + axis * cylinderHalf;
    }

    static float DistanceSegmentSegment(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1)
    {
        Vector3 u = a1 - a0;
        Vector3 v = b1 - b0;
        Vector3 w = a0 - b0;
        float uu = Vector3.Dot(u, u);
        float uv = Vector3.Dot(u, v);
        float vv = Vector3.Dot(v, v);
        float uw = Vector3.Dot(u, w);
        float vw = Vector3.Dot(v, w);
        float denom = uu * vv - uv * uv;

        float s = 0f;
        float t = 0f;
        if (denom > 1e-8f)
            s = Mathf.Clamp01((uv * vw - vv * uw) / denom);

        if (vv > 1e-8f)
            t = (uv * s + vw) / vv;
        else
            t = 0f;

        if (t < 0f)
        {
            t = 0f;
            s = uu > 1e-8f ? Mathf.Clamp01(-uw / uu) : 0f;
        }
        else if (t > 1f)
        {
            t = 1f;
            s = uu > 1e-8f ? Mathf.Clamp01((uv - uw) / uu) : 0f;
        }

        Vector3 pa = a0 + u * s;
        Vector3 pb = b0 + v * t;
        return Vector3.Distance(pa, pb);
    }

    static float DistancePointToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 1e-8f)
            return Vector3.Distance(point, a);

        float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lenSq);
        return Vector3.Distance(point, a + ab * t);
    }

    static float MaxAbsScale(Transform t) =>
        Mathf.Max(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z));
}
