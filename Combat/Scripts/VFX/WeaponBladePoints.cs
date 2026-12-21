using UnityEngine;

/// <summary>
/// 武器の刃の「切っ先」と「根元」を探す（2026-10-11）。剣筋（<see cref="WeaponSlashArcDriver"/>）と武器の血（<see cref="WeaponBloodDriver"/>）が同じものを使う。
/// <para>探す順:
/// 1. 武器の子の印 "BladeTip"/"BladeBase"（無ければ "Tip"/"Base"）… 置いてある武器はこれが一番正確
/// 2. 当たり判定が大きさのある箱なら、その長い軸の両端
/// 3. 武器のメッシュの外形（一番長い軸。手から遠い端を切っ先、近い端から <see cref="BaseFraction"/> の所を根元＝鍔のあたり）
/// 印を置いていない武器でも、そのまま剣筋が記録でき、血も刃に付く。</para>
/// </summary>
public static class WeaponBladePoints
{
    /// <summary>メッシュの外形から求めるとき、手に近い端から根元までの割合（柄の長さのぶん）。</summary>
    public const float BaseFraction = 0.3f;

    /// <summary>武器の印を探す。見つからなければ null。</summary>
    public static void FindMarkers(Transform weaponRoot, out Transform tip, out Transform bas)
    {
        tip = bas = null;
        if (weaponRoot == null)
            return;
        Transform[] all = weaponRoot.GetComponentsInChildren<Transform>(true);
        foreach (Transform t in all)
        {
            string nm = t.name.ToLowerInvariant();
            if (tip == null && nm == "bladetip") tip = t;
            if (bas == null && nm == "bladebase") bas = t;
        }
        if (tip != null && bas != null)
            return;
        foreach (Transform t in all)
        {
            string nm = t.name.ToLowerInvariant();
            if (tip == null && nm == "tip") tip = t;
            if (bas == null && nm == "base") bas = t;
        }
        if (tip == null || bas == null)
            tip = bas = null;
    }

    /// <summary>
    /// 当たり判定（または武器の付け根）から切っ先・根元を求める。印 → 箱 → メッシュの外形の順。
    /// <paramref name="hand"/> は武器を持つ手（無ければ当たり判定の親）。
    /// </summary>
    public static bool TryGet(Collider hitbox, Transform hand, out Vector3 tip, out Vector3 bas)
    {
        tip = bas = Vector3.zero;
        if (hitbox == null)
            return false;
        Transform root = hitbox.transform;
        if (hand == null)
            hand = root.parent != null ? root.parent : root;

        FindMarkers(root, out Transform tipT, out Transform baseT);
        if (tipT == null && root.parent != null)
            FindMarkers(root.parent, out tipT, out baseT);
        if (tipT != null && baseT != null)
        {
            tip = tipT.position;
            bas = baseT.position;
            return true;
        }

        if (hitbox is BoxCollider box)
        {
            Vector3 world = Vector3.Scale(box.size, Abs(box.transform.lossyScale));
            if (world.x + world.y + world.z > 0.3f)
            {
                int ax = LongestAxis(world);
                Vector3 half = Vector3.zero;
                half[ax] = box.size[ax] * 0.5f;
                Vector3 p0 = box.transform.TransformPoint(box.center - half);
                Vector3 p1 = box.transform.TransformPoint(box.center + half);
                OrderByHand(p0, p1, hand.position, out tip, out Vector3 near);
                bas = near;
                return true;
            }
        }

        if (TryFindWeaponMesh(root, out Transform meshT, out Mesh mesh))
            return TryGetFromMesh(meshT, mesh, hand.position, out tip, out bas);
        return false;
    }

    /// <summary>メッシュの外形の一番長い軸から（大きさはワールドで比べる）。</summary>
    public static bool TryGetFromMesh(Transform meshT, Mesh mesh, Vector3 handPos, out Vector3 tip, out Vector3 bas)
    {
        tip = bas = Vector3.zero;
        if (meshT == null || mesh == null)
            return false;
        Bounds b = mesh.bounds;
        Vector3 world = Vector3.Scale(b.size, Abs(meshT.lossyScale));
        int ax = LongestAxis(world);
        Vector3 half = Vector3.zero;
        half[ax] = b.size[ax] * 0.5f;
        Vector3 p0 = meshT.TransformPoint(b.center - half);
        Vector3 p1 = meshT.TransformPoint(b.center + half);
        OrderByHand(p0, p1, handPos, out tip, out Vector3 near);
        bas = Vector3.Lerp(near, tip, BaseFraction);
        return (tip - bas).sqrMagnitude > 1e-6f;
    }

    /// <summary>当たり判定の物（無ければ子）で一番大きいメッシュ。</summary>
    public static bool TryFindWeaponMesh(Transform root, out Transform meshT, out Mesh mesh)
    {
        meshT = null;
        mesh = null;
        if (root == null)
            return false;
        // 自分と子のうち、ワールドで一番大きいメッシュ（斧のように、付け根に小さな印のメッシュだけ付いている武器がある）
        float best = 0f;
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(false))
        {
            if (mf.sharedMesh == null || mf.gameObject.name == "BloodCoat")
                continue;
            Vector3 w = Vector3.Scale(mf.sharedMesh.bounds.size, Abs(mf.transform.lossyScale));
            float s = w.sqrMagnitude;
            if (s > best) { best = s; meshT = mf.transform; mesh = mf.sharedMesh; }
        }
        return mesh != null;
    }

    static void OrderByHand(Vector3 p0, Vector3 p1, Vector3 hand, out Vector3 far, out Vector3 near)
    {
        bool p1Far = (p1 - hand).sqrMagnitude > (p0 - hand).sqrMagnitude;
        far = p1Far ? p1 : p0;
        near = p1Far ? p0 : p1;
    }

    static int LongestAxis(Vector3 v) => v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;

    static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
}
