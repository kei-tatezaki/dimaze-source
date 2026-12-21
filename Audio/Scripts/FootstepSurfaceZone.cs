using System.Collections.Generic;
using UnityEngine;

public enum FootstepSurfaceKind
{
    Stone = 0,
    Grass = 1,
    Water = 2,
}

/// <summary>
/// 「この周りの床は草／水」という目印。<b>草・茂み・水たまりのプレハブそのものに付けておく</b>（実行時には足さない）。
/// 草や水たまりには当たり判定が無いので、足元の判定は物理ではなくこの目印の範囲（水平の円）で行う。
/// 何も無ければ岩（ダンジョンの石の床）。
/// </summary>
[DisallowMultipleComponent]
public sealed class FootstepSurfaceZone : MonoBehaviour
{
    [SerializeField] FootstepSurfaceKind kind = FootstepSurfaceKind.Grass;
    [Tooltip("水平の半径（m）。物の拡大率も掛かる")]
    [SerializeField, Min(0.05f)] float radius = 0.6f;
    [Tooltip("足元との高さの差がこれ以上なら無関係（段差の上下）")]
    [SerializeField, Min(0.1f)] float heightTolerance = 1.2f;

    static readonly List<FootstepSurfaceZone> Active = new List<FootstepSurfaceZone>(512);

    public FootstepSurfaceKind Kind => kind;

    void OnEnable() => Active.Add(this);
    void OnDisable() => Active.Remove(this);

    /// <summary>足元の床の種類。水 ＞ 草 ＞ 岩 の順で優先。</summary>
    public static FootstepSurfaceKind Resolve(Vector3 foot)
    {
        bool grass = false;
        for (int i = 0; i < Active.Count; i++)
        {
            FootstepSurfaceZone z = Active[i];
            if (z == null)
                continue;
            Vector3 c = z.transform.position;
            if (Mathf.Abs(foot.y - c.y) > z.heightTolerance)
                continue;
            Vector3 s = z.transform.lossyScale;
            float r = z.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
            float dx = foot.x - c.x, dz = foot.z - c.z;
            if (dx * dx + dz * dz > r * r)
                continue;
            if (z.kind == FootstepSurfaceKind.Water)
                return FootstepSurfaceKind.Water;
            if (z.kind == FootstepSurfaceKind.Grass)
                grass = true;
        }

        if (grass)
            return FootstepSurfaceKind.Grass;
        if (DungeonGen.DungeonGrassFieldRoom.TryGetFieldAt(foot, out _))
            return FootstepSurfaceKind.Grass;
        return FootstepSurfaceKind.Stone;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = kind == FootstepSurfaceKind.Water ? new Color(0.3f, 0.6f, 1f) : new Color(0.4f, 1f, 0.4f);
        Vector3 s = transform.lossyScale;
        float r = radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
        const int n = 24;
        Vector3 prev = transform.position + new Vector3(r, 0f, 0f);
        for (int i = 1; i <= n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            Vector3 p = transform.position + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
    }
}
