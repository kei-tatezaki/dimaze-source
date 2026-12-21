using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の弾が潰れた点に、プレハブのエフェクトを 1 つ出す（2026-10-03）。
/// 弾の見た目プレハブ（例 FX_FireBallBody）に付けておくと、EnemyRangedProjectile が着弾で PlayImpact を呼ぶ。
/// 出したエフェクトは弾とは別の物として残る（弾はすぐ消えるので子にしない）。
///
/// <b>当たった所の周りの床・壁を燃やす</b>（2026-10-08 自分「当たったとこに円形のトリガー置いて、当たってる壁とか床を燃やすって機能じゃダメなん？」）。
/// 火の爆発（VFX_ZZZ_FireExplosion）は「爆発」と「燃える部分（FlameCrown: 炎・火の粉・床の光。GroundSnap 付き）」でできている。
/// 以前は燃える部分が GroundSnap で真下の床へ最大 8m 落ちたので、壁の高い所に当たっても炎だけ床で燃えていた。
/// いまは: 爆発は当たった所に 1 回。燃える部分は、当たった所から半径 burnRadius の球に触れている床・壁ごとに、その面の向きで出す
/// （壁際の低い所なら壁と床の両方、角なら両方の壁）。天井は燃やさない。
/// 燃える部分（GroundSnap の付いた子）を持たないプレハブは、今までどおり 1 つ出すだけ。
/// </summary>
public sealed class PrefabImpactVfx : ProjectileImpactVfx
{
    [SerializeField] GameObject impactPrefab;
    [SerializeField, Min(0.01f)] float scale = 1f;
    [SerializeField, Min(0.1f)] float lifetimeSeconds = 2.5f;
    [Tooltip("ON: 進んできた向きに合わせて回す。OFF: 常に上向き（火柱など）。")]
    [SerializeField] bool alignToIncoming;
    [Tooltip("ON: 当たった所の周りの床・壁を探して、面ごとに燃やす。alignToIncoming が ON のときは使わない。")]
    [SerializeField] bool alignToSurface;
    [Tooltip("燃やす範囲（当たった所からの半径 m）。この球に触れている床・壁が燃える。")]
    [SerializeField, Min(0.1f)] float burnRadius = 1.2f;

    /// <summary>面の上向き成分がこれ以上なら床（そのまま上向きに燃やす）。</summary>
    const float FloorNormalY = 0.7f;
    /// <summary>面の上向き成分がこれ未満なら天井（燃やさない）。</summary>
    const float CeilingNormalY = -0.7f;
    /// <summary>1 回の着弾で燃やす面の数の上限。</summary>
    const int MaxBurns = 3;

    static readonly Collider[] s_overlap = new Collider[32];
    static readonly List<Vector3> s_points = new List<Vector3>();
    static readonly List<Vector3> s_normals = new List<Vector3>();
    static readonly List<float> s_dists = new List<float>();

    public override void PlayImpact(Vector3 point, Vector3 incomingDirection)
    {
        if (impactPrefab == null)
            return;

        if (!alignToIncoming && alignToSurface)
        {
            SpawnExplosionAndBurns(impactPrefab, point, scale, lifetimeSeconds, burnRadius * scale);
            return;
        }

        Quaternion rot = alignToIncoming && incomingDirection.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(incomingDirection.normalized, Vector3.up)
            : Quaternion.identity;
        GameObject go = Instantiate(impactPrefab, point, rot);
        if (!Mathf.Approximately(scale, 1f))
            go.transform.localScale *= scale;
        if (lifetimeSeconds > 0f)
            Destroy(go, lifetimeSeconds);
    }

    /// <summary>面（床・壁）の上の点に着弾したときの出し方。光線の着弾が使う。面から少し浮かせた所を当たった所として扱う。</summary>
    /// <param name="burnFloors">false: 床は燃やさない（爆発と、壁の炎だけ）。プレイヤーの火球用（2026-11-18）。</param>
    public static void SpawnOnSurface(GameObject prefab, Vector3 surfacePoint, Vector3 surfaceNormal, float scale, float lifetimeSeconds, bool burnFloors = true)
    {
        Vector3 n = surfaceNormal.sqrMagnitude > 1e-6f ? surfaceNormal.normalized : Vector3.up;
        SpawnExplosionAndBurns(prefab, surfacePoint + n * 0.2f, scale, lifetimeSeconds, 1.2f * scale, burnFloors);
    }

    /// <summary>爆発を当たった所に 1 回。燃える部分は、球に触れている床・壁ごとに。</summary>
    public static void SpawnExplosionAndBurns(GameObject prefab, Vector3 hitPoint, float scale, float lifetimeSeconds, float radius, bool burnFloors = true)
    {
        if (prefab == null)
            return;

        GroundSnap crownInPrefab = prefab.GetComponentInChildren<GroundSnap>(true);
        if (crownInPrefab == null)
        {
            // 燃える部分を持たないプレハブ: 今までどおり 1 つ。
            GameObject plain = Instantiate(prefab, hitPoint, Quaternion.identity);
            Finish(plain, scale, lifetimeSeconds);
            return;
        }
        string crownPath = PathFromRoot(prefab.transform, crownInPrefab.transform);

        // 爆発: 燃える部分を切って 1 回。
        GameObject main = InstantiateInactive(prefab, hitPoint, Quaternion.identity, out GameObject holder);
        Transform mainCrown = main.transform.Find(crownPath);
        if (mainCrown != null)
            mainCrown.gameObject.SetActive(false);
        Activate(main, holder);
        Finish(main, scale, lifetimeSeconds);

        // 燃える部分: 触れている面ごと。
        int count = FindSurfaces(hitPoint, radius);
        for (int i = 0; i < count; i++)
        {
            if (!burnFloors && s_normals[i].y >= FloorNormalY)
                continue;
            SpawnBurn(prefab, crownPath, s_points[i], s_normals[i], scale, lifetimeSeconds);
        }
    }

    static void SpawnBurn(GameObject prefab, string crownPath, Vector3 point, Vector3 normal, float scale, float lifetimeSeconds)
    {
        bool floor = normal.y >= FloorNormalY;
        GameObject go = InstantiateInactive(prefab, point + normal * 0.05f, Quaternion.identity, out GameObject holder);
        Transform crown = go.transform.Find(crownPath);
        // 燃える部分だけ残す。
        foreach (Transform child in go.transform)
        {
            if (crown == null || !(crown == child || crown.IsChildOf(child)))
                child.gameObject.SetActive(false);
        }
        go.transform.localScale *= scale;

        if (crown != null && !floor)
        {
            // 壁: 床へ落とさない。炎と光を壁に貼り、火の粉は壁の外へ。
            GroundSnap snap = crown.GetComponent<GroundSnap>();
            if (snap != null)
            {
                // 当たり判定の最中は DestroyImmediate が使えない（エラーになり、壁の炎が床へ落ちていた）。働かない印を付けてから消す
                snap.Skip = true;
                Destroy(snap);
            }
            crown.position = point + normal * 0.06f;
            AdaptCrownToWall(crown, normal);
        }

        Activate(go, holder);
        if (lifetimeSeconds > 0f)
            Destroy(go, lifetimeSeconds);
    }

    /// <summary>
    /// 床用の燃える部分を壁に合わせる。地面で立つ炎（VerticalBillboard）と地面に寝る光（HorizontalBillboard）は、
    /// どう回しても向きが変わらず壁に刺さって切れるので、壁に平らに貼る板（Mesh・Local）に置き換え、板の上を世界の上へ向ける（炎は上へ燃える）。
    /// 火の粉は壁の外向きへ吹かせる。出した複製にだけ行い、元のプレハブは変わらない。
    /// </summary>
    static void AdaptCrownToWall(Transform crown, Vector3 normal)
    {
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        // 板（Quad）は -Z 側から見える。-Z を壁の外へ、Y を世界の上へ。
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
        if (up.sqrMagnitude < 1e-4f)
            up = Vector3.ProjectOnPlane(Vector3.forward, normal);
        Quaternion onWall = Quaternion.LookRotation(-normal, up.normalized);

        foreach (ParticleSystemRenderer r in crown.GetComponentsInChildren<ParticleSystemRenderer>(true))
        {
            ParticleSystem ps = r.GetComponent<ParticleSystem>();
            if (r.renderMode == ParticleSystemRenderMode.VerticalBillboard || r.renderMode == ParticleSystemRenderMode.HorizontalBillboard)
            {
                if (quad == null)
                    continue;
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.mesh = quad;
                r.alignment = ParticleSystemRenderSpace.Local;
                r.transform.rotation = onWall;
                if (ps != null)
                {
                    // 出す輪（地面に寝ていた円）を壁の面に立てる。
                    var shape = ps.shape;
                    shape.rotation = Vector3.zero;
                }
            }
            else
            {
                // 火の粉など: 壁の外へ。
                r.transform.rotation = Quaternion.LookRotation(normal, up.normalized);
            }
        }
    }

    /// <summary>球に触れている床・壁の、いちばん近い点と面の向き。同じ向きの面はまとめ、近い順に MaxBurns まで。</summary>
    static int FindSurfaces(Vector3 center, float radius)
    {
        s_points.Clear();
        s_normals.Clear();
        s_dists.Clear();
        int n = Physics.OverlapSphereNonAlloc(center, radius, s_overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = s_overlap[i];
            if (c == null || !CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                continue;
            if (!TryClosestSurface(c, center, radius, out Vector3 p, out Vector3 nrm))
                continue;
            if (nrm.y < CeilingNormalY)
                continue;
            float d = Vector3.Distance(center, p);

            bool merged = false;
            for (int j = 0; j < s_points.Count; j++)
            {
                if (Vector3.Dot(s_normals[j], nrm) > 0.9f && (s_points[j] - p).sqrMagnitude < radius * radius)
                {
                    if (d < s_dists[j]) { s_points[j] = p; s_normals[j] = nrm; s_dists[j] = d; }
                    merged = true;
                    break;
                }
            }
            if (!merged)
            {
                s_points.Add(p);
                s_normals.Add(nrm);
                s_dists.Add(d);
            }
        }

        // 近い順
        for (int i = 1; i < s_points.Count; i++)
        {
            for (int j = i; j > 0 && s_dists[j] < s_dists[j - 1]; j--)
            {
                (s_points[j], s_points[j - 1]) = (s_points[j - 1], s_points[j]);
                (s_normals[j], s_normals[j - 1]) = (s_normals[j - 1], s_normals[j]);
                (s_dists[j], s_dists[j - 1]) = (s_dists[j - 1], s_dists[j]);
            }
        }
        return Mathf.Min(MaxBurns, s_points.Count);
    }

    static readonly Vector3[] s_probeDirs =
    {
        Vector3.down, Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up,
    };

    static bool TryClosestSurface(Collider c, Vector3 center, float radius, out Vector3 point, out Vector3 normal)
    {
        point = center;
        normal = Vector3.up;
        bool closestSupported = !(c is MeshCollider mc && !mc.convex) && !(c is TerrainCollider);
        if (closestSupported)
        {
            Vector3 cp = c.ClosestPoint(center);
            Vector3 d = center - cp;
            if (d.sqrMagnitude > 1e-6f)
            {
                // 面の本当の向きを撃ち直して取る（箱の角の近くでは最近点の向きが斜めになる）。
                if (c.Raycast(new Ray(center, -d.normalized), out RaycastHit h, radius + 0.1f))
                {
                    point = h.point;
                    normal = h.normal;
                }
                else
                {
                    point = cp;
                    normal = d.normalized;
                }
                return true;
            }
        }

        // 最近点が取れない（中にいる・凹のメッシュ）: 6 方向に撃って一番近い面。
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < s_probeDirs.Length; i++)
        {
            if (c.Raycast(new Ray(center, s_probeDirs[i]), out RaycastHit h, radius) && h.distance < best)
            {
                best = h.distance;
                point = h.point;
                normal = h.normal;
                found = true;
            }
        }
        return found;
    }

    /// <summary>Awake（GroundSnap など）を走らせる前に手を入れられるよう、非アクティブな入れ物の中に出す。</summary>
    static GameObject InstantiateInactive(GameObject prefab, Vector3 position, Quaternion rotation, out GameObject holder)
    {
        holder = new GameObject("_ImpactSpawn");
        holder.SetActive(false);
        GameObject go = Instantiate(prefab, position, rotation, holder.transform);
        return go;
    }

    static void Activate(GameObject go, GameObject holder)
    {
        go.transform.SetParent(null, true);
        Destroy(holder);
    }

    static void Finish(GameObject go, float scale, float lifetimeSeconds)
    {
        if (!Mathf.Approximately(scale, 1f))
            go.transform.localScale *= scale;
        if (lifetimeSeconds > 0f)
            Destroy(go, lifetimeSeconds);
    }

    static string PathFromRoot(Transform root, Transform target)
    {
        string path = target.name;
        Transform t = target.parent;
        while (t != null && t != root)
        {
            path = t.name + "/" + path;
            t = t.parent;
        }
        return path;
    }
}
