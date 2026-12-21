using UnityEngine;

/// <summary>
/// 宝箱を置く所の頭上が空いているか（2026-11-10 本人「たまに天井が低いとこに宝箱が生成されて、取るときに Player がめり込む」）。
/// 当たりのある物に加えて、当たりの無い見た目だけの天井・梁・飾りも見る（部屋の Renderer の境界）。
/// </summary>
public static class ChestHeadroom
{
    /// <summary>宝箱の上に要る高さ（m）。開けるときに立つ主人公の頭＋少し。</summary>
    public const float Need = 2.6f;

    public static bool IsClear(Vector3 floorPoint, Transform room, float radius = 0.7f, float need = Need)
    {
        Vector3 up = Vector3.up;
        Physics.SyncTransforms();
        if (Physics.CheckCapsule(floorPoint + up * (radius + 0.15f), floorPoint + up * (need - radius), radius * 0.9f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        var box = new Bounds(floorPoint + up * (0.6f + (need - 0.6f) * 0.5f), new Vector3(radius * 2f, need - 0.6f, radius * 2f));
        Renderer[] rs = room != null ? room.GetComponentsInChildren<Renderer>() : Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        foreach (var r in rs)
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            Bounds b = r.bounds;
            if (b.min.y < floorPoint.y + 0.6f) continue;   // 床から立っている物（壁・柱）は当たりの方で見る
            if (b.Intersects(box)) return false;
        }
        return true;
    }
}
