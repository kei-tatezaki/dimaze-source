using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 吸えた魔法の「今の形」を点の並びにする（2026-10-28 本人「吸う時に、ヒットストップで止めて、その瞬間にエフェクトが細かい魔力の粒になって、
/// 次にすぐドレインホールに吸収される感じに」「魔法陣も同じ感じで、全ての魔法に対応させてほしい」）。
///
/// 見えている描画物から点を拾う:
///   ・メッシュ（読めるもの）… 三角形の上にばらまく。読めないものは外形（箱）の中の楕円体
///   ・粒（ParticleSystem）… 生きている粒の位置
///   ・線（TrailRenderer / LineRenderer）… 線の上を等間隔に
///   ・魔法陣 … 円と星の線（<see cref="Circle"/>）
/// 拾った点は <see cref="AbsorbDissolveFx.PlayFromPoints"/> に渡す。
/// </summary>
public static class AbsorbShapeSampler
{
    static readonly List<Vector3> s_points = new(1024);
    static readonly List<Vector3> s_verts = new(4096);
    static readonly List<int> s_tris = new(8192);
    static ParticleSystem.Particle[] s_particles = new ParticleSystem.Particle[512];
    static readonly Vector3[] s_line = new Vector3[512];

    /// <summary><paramref name="root"/> の下の見えている描画物から、合わせて約 <paramref name="count"/> 点を拾う。</summary>
    public static Vector3[] FromRenderers(GameObject root, int count, bool includeInactive = false)
    {
        s_points.Clear();
        if (root == null || count <= 0)
            return s_points.ToArray();

        var renderers = root.GetComponentsInChildren<Renderer>(includeInactive);
        // まず各描画物の「大きさ」で点を配る
        float totalWeight = 0f;
        var weights = new float[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Vector3 e = r.bounds.extents;
            float w = Mathf.Max(0.01f, e.x * e.y + e.y * e.z + e.z * e.x);
            if (r is ParticleSystemRenderer) w *= 1.4f; // 弾の中身は粒が多い
            weights[i] = w;
            totalWeight += w;
        }
        if (totalWeight <= 0f)
            return s_points.ToArray();

        for (int i = 0; i < renderers.Length; i++)
        {
            if (weights[i] <= 0f) continue;
            int n = Mathf.Max(6, Mathf.RoundToInt(count * weights[i] / totalWeight));
            Sample(renderers[i], n);
        }
        return s_points.ToArray();
    }

    static void Sample(Renderer r, int n)
    {
        switch (r)
        {
            case ParticleSystemRenderer pr:
                SampleParticles(pr, n);
                return;
            case TrailRenderer tr:
                SampleLine(tr.GetPositions(s_line), s_line, n, tr.widthMultiplier * 0.5f);
                return;
            case LineRenderer lr:
            {
                int c = lr.GetPositions(s_line);
                if (!lr.useWorldSpace)
                    for (int i = 0; i < c; i++) s_line[i] = lr.transform.TransformPoint(s_line[i]);
                SampleLine(c, s_line, n, lr.widthMultiplier * 0.5f);
                return;
            }
            case SkinnedMeshRenderer smr:
            {
                var baked = new Mesh();
                smr.BakeMesh(baked);
                SampleMesh(baked, smr.transform.localToWorldMatrix, n, r.bounds);
                Object.Destroy(baked);
                return;
            }
            case MeshRenderer mr:
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable)
                    SampleMesh(mf.sharedMesh, mr.transform.localToWorldMatrix, n, r.bounds);
                else
                    SampleBounds(r.bounds, n);
                return;
            }
            default:
                SampleBounds(r.bounds, n);
                return;
        }
    }

    static void SampleParticles(ParticleSystemRenderer pr, int n)
    {
        var ps = pr.GetComponent<ParticleSystem>();
        if (ps == null) { SampleBounds(pr.bounds, n); return; }
        if (s_particles.Length < ps.main.maxParticles)
            s_particles = new ParticleSystem.Particle[Mathf.Min(ps.main.maxParticles, 8192)];
        int c = ps.GetParticles(s_particles);
        if (c == 0) return;
        bool local = ps.main.simulationSpace == ParticleSystemSimulationSpace.Local;
        Transform t = ps.transform;
        for (int k = 0; k < n; k++)
        {
            var p = s_particles[Random.Range(0, c)];
            Vector3 pos = local ? t.TransformPoint(p.position) : p.position;
            float size = p.GetCurrentSize(ps) * 0.35f;
            s_points.Add(pos + Random.insideUnitSphere * size);
        }
    }

    static void SampleLine(int c, Vector3[] pts, int n, float halfWidth)
    {
        if (c < 2) return;
        for (int k = 0; k < n; k++)
        {
            float f = Random.value * (c - 1);
            int i = Mathf.Min(c - 2, Mathf.FloorToInt(f));
            Vector3 p = Vector3.Lerp(pts[i], pts[i + 1], f - i);
            s_points.Add(p + Random.insideUnitSphere * halfWidth);
        }
    }

    static void SampleMesh(Mesh mesh, Matrix4x4 m, int n, Bounds fallback)
    {
        s_verts.Clear();
        s_tris.Clear();
        mesh.GetVertices(s_verts);
        mesh.GetTriangles(s_tris, 0);
        int triCount = s_tris.Count / 3;
        if (triCount == 0 || s_verts.Count == 0) { SampleBounds(fallback, n); return; }
        for (int k = 0; k < n; k++)
        {
            int t = Random.Range(0, triCount) * 3;
            float a = Random.value, b = Random.value;
            if (a + b > 1f) { a = 1f - a; b = 1f - b; }
            Vector3 p = s_verts[s_tris[t]] * (1f - a - b) + s_verts[s_tris[t + 1]] * a + s_verts[s_tris[t + 2]] * b;
            s_points.Add(m.MultiplyPoint3x4(p));
        }
    }

    static void SampleBounds(Bounds b, int n)
    {
        Vector3 e = b.extents * 0.8f;
        for (int k = 0; k < n; k++)
        {
            Vector3 d = Random.onUnitSphere * Mathf.Pow(Random.value, 0.33f);
            s_points.Add(b.center + Vector3.Scale(d, e));
        }
    }

    /// <summary>粒にした後、元の絵（描画物・粒・光）をその場で消す。物（判定・スクリプト）は残す。</summary>
    public static void HideVisuals(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            if (r != null) r.enabled = false;
        foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>())
            if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (Light l in root.GetComponentsInChildren<Light>())
            if (l != null) l.enabled = false;
    }

    static readonly int s_baseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int s_tintColorId = Shader.PropertyToID("_TintColor");
    static readonly int s_colorId = Shader.PropertyToID("_Color");
    static readonly int s_emissionId = Shader.PropertyToID("_EmissionColor");

    /// <summary>見えている描画物の色合いを推す（いちばん鮮やかなもの）。分からなければ <paramref name="fallback"/>。</summary>
    public static Color GuessColor(GameObject root, Color fallback)
    {
        if (root == null) return fallback;
        Color best = fallback; float bestScore = -1f;
        void Consider(Color c)
        {
            float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            if (mx < 0.05f) return;
            float score = (mx - mn) / mx + 0.1f * Mathf.Min(1f, mx);
            if (score > bestScore) { bestScore = score; best = c; }
        }
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
        {
            if (r == null || !r.enabled) continue;
            if (r is ParticleSystemRenderer)
            {
                var ps = r.GetComponent<ParticleSystem>();
                if (ps != null) { var sc = ps.main.startColor; Consider(sc.mode == ParticleSystemGradientMode.Color ? sc.color : sc.colorMax); }
            }
            Material m = r.sharedMaterial;
            if (m == null) continue;
            if (m.HasProperty(s_emissionId) && m.IsKeywordEnabled("_EMISSION")) Consider(m.GetColor(s_emissionId));
            if (m.HasProperty(s_baseColorId)) Consider(m.GetColor(s_baseColorId));
            else if (m.HasProperty(s_tintColorId)) Consider(m.GetColor(s_tintColorId));
            else if (m.HasProperty(s_colorId)) Consider(m.GetColor(s_colorId));
        }
        best.a = 1f;
        return best;
    }

    /// <summary>魔法陣の形: 外の二重の円・内の円・星（六芒）の線・中心の小さな円。法線 <paramref name="normal"/> の面に並べる。</summary>
    public static Vector3[] Circle(Vector3 center, Vector3 normal, float radius, int count)
    {
        s_points.Clear();
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
        normal.Normalize();
        Vector3 a = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
        Vector3 b = Vector3.Cross(normal, a);
        float spin = Random.Range(0f, Mathf.PI * 2f);
        System.Func<float, float, Vector3> onPlane = (ang, rr) => center + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * rr;
        // 配分: 外の円 34% / 外の細い円 14% / 内の円 16% / 星 26% / 中心 10%
        int nOuter = Mathf.RoundToInt(count * 0.34f), nOuter2 = Mathf.RoundToInt(count * 0.14f);
        int nInner = Mathf.RoundToInt(count * 0.16f), nStar = Mathf.RoundToInt(count * 0.26f);
        int nCore = Mathf.Max(0, count - nOuter - nOuter2 - nInner - nStar);
        for (int i = 0; i < nOuter; i++) s_points.Add(onPlane(Random.value * Mathf.PI * 2f, radius * Random.Range(0.97f, 1.02f)));
        for (int i = 0; i < nOuter2; i++) s_points.Add(onPlane(Random.value * Mathf.PI * 2f, radius * Random.Range(0.86f, 0.89f)));
        for (int i = 0; i < nInner; i++) s_points.Add(onPlane(Random.value * Mathf.PI * 2f, radius * Random.Range(0.5f, 0.53f)));
        for (int i = 0; i < nStar; i++)
        {
            // 2 つの三角形（六芒星）の辺の上
            int tri = Random.Range(0, 2), edge = Random.Range(0, 3);
            float a0 = spin + tri * Mathf.PI / 3f + edge * Mathf.PI * 2f / 3f;
            float a1 = a0 + Mathf.PI * 2f / 3f;
            float f = Random.value;
            Vector3 p0 = onPlane(a0, radius * 0.86f), p1 = onPlane(a1, radius * 0.86f);
            s_points.Add(Vector3.Lerp(p0, p1, f));
        }
        for (int i = 0; i < nCore; i++) s_points.Add(onPlane(Random.value * Mathf.PI * 2f, radius * Random.Range(0.08f, 0.2f)));
        return s_points.ToArray();
    }

    /// <summary>線分（光線など）の上に、太さ <paramref name="radius"/> でばらまく。</summary>
    public static Vector3[] Segment(Vector3 from, Vector3 to, float radius, int count)
    {
        s_points.Clear();
        for (int i = 0; i < count; i++)
            s_points.Add(Vector3.Lerp(from, to, Random.value) + Random.insideUnitSphere * radius);
        return s_points.ToArray();
    }
}
