using UnityEngine;

/// <summary>
/// ベノムの触手 1 本（2026-11-03 試作）。3 次ベジェに沿ったチューブを毎フレーム作る。
/// 作り方は Freya Holmér「A coder's guide to spline-based procedural geometry」に沿う:
/// 曲線の点と接線 → 向き付きの点 → 断面を押し出す。V は長さの表で取る。ねじれないよう向きは前の点から運ぶ（平行移動の枠）。
/// 太さは根元が太く先が細い。ただし細くしすぎない（Insomniac「細いと体の恐怖に寄って怖すぎる」）。
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class VenomTendril : MonoBehaviour
{
    public int sides = 8;
    public int rings = 26;
    public float radiusBase = 0.07f;
    public float radiusTip = 0.028f;
    [Tooltip("根元を膜へ広げる（境目を作らない）")] public float baseFlare = 1.8f;
    [Tooltip("先のふくらみ（食いついた所）")] public float tipSwell = 0f;
    [Tooltip("0〜1。根元から何割まで描くか（伸びる途中）")] public float extent = 1f;
    [Tooltip("太さの脈（0〜）")] public float pulse = 0f;
    public float pulsePhase;
    [Tooltip("太さのでこぼこ（0〜）")] public float lumps = 0f;

    public Vector3 p0, p1, p2, p3;

    Mesh _mesh;
    Vector3[] _v; Vector3[] _n; Vector2[] _uv; int[] _tri;
    readonly Vector3[] _samples = new Vector3[48];
    readonly float[] _len = new float[48];
    float _clock;

    void Awake() { Ensure(); }

    int _builtRings = -1, _builtSides = -1;

    void Ensure()
    {
        // 細かさ（rings/sides）を後から変えたら作り直す。古い三角形が残ると、使っていない点（原点）へ伸びた板が出る
        if (_mesh != null && _builtRings == rings && _builtSides == sides) return;
        if (_mesh == null)
        {
            _mesh = new Mesh { name = "VenomTendril" };
            _mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }
        _builtRings = rings; _builtSides = sides;
        _mesh.Clear();
        int vc = (rings + 1) * (sides + 1) + 1;
        _v = new Vector3[vc]; _n = new Vector3[vc]; _uv = new Vector2[vc];
        _tri = new int[rings * sides * 6 + sides * 3];
        int k = 0;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < sides; s++)
            {
                int a = r * (sides + 1) + s, b = a + 1, c = a + sides + 1, d = c + 1;
                _tri[k++] = a; _tri[k++] = b; _tri[k++] = c;
                _tri[k++] = b; _tri[k++] = d; _tri[k++] = c;
            }
        int tip = vc - 1, last = rings * (sides + 1);
        for (int s = 0; s < sides; s++) { _tri[k++] = last + s; _tri[k++] = last + s + 1; _tri[k++] = tip; }
        transform.position = Vector3.zero; transform.rotation = Quaternion.identity; transform.localScale = Vector3.one;
    }

    public static Vector3 Bez(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return a * (u * u * u) + b * (3f * u * u * t) + c * (3f * u * t * t) + d * (t * t * t);
    }

    /// <summary>曲線上で、長さの割合 f（0〜1）の点。</summary>
    public Vector3 PointAt(float f)
    {
        BuildTable();
        return SampleByLength(f * _len[_len.Length - 1]);
    }

    void BuildTable()
    {
        int n = _samples.Length;
        float acc = 0f;
        for (int i = 0; i < n; i++)
        {
            _samples[i] = Bez(p0, p1, p2, p3, i / (float)(n - 1));
            if (i > 0) acc += Vector3.Distance(_samples[i - 1], _samples[i]);
            _len[i] = acc;
        }
    }

    Vector3 SampleByLength(float L)
    {
        int n = _samples.Length;
        if (L <= 0f) return _samples[0];
        for (int i = 1; i < n; i++)
        {
            if (_len[i] >= L)
            {
                float seg = Mathf.Max(1e-5f, _len[i] - _len[i - 1]);
                return Vector3.Lerp(_samples[i - 1], _samples[i], (L - _len[i - 1]) / seg);
            }
        }
        return _samples[n - 1];
    }

    /// <summary>今の p0〜p3・extent でメッシュを作り直す。clock は脈の時間。</summary>
    public void Rebuild(float clock)
    {
        Ensure();
        _clock = clock;
        BuildTable();
        float total = _len[_len.Length - 1];
        float e = Mathf.Clamp01(extent);
        var mr = GetComponent<MeshRenderer>();
        if (e < 0.01f || total < 1e-4f) { mr.enabled = false; return; }
        mr.enabled = true;
        float drawLen = total * e;

        Vector3 prevPos = SampleByLength(0f);
        Vector3 tangent = (SampleByLength(Mathf.Min(drawLen, 0.02f)) - prevPos).normalized;
        if (tangent.sqrMagnitude < 1e-6f) tangent = (p3 - p0).normalized;
        Vector3 normal = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < 0.9f ? Vector3.up : Vector3.right).normalized;

        for (int r = 0; r <= rings; r++)
        {
            float f = r / (float)rings;
            float L = drawLen * f;
            Vector3 pos = SampleByLength(L);
            Vector3 ahead = SampleByLength(Mathf.Min(drawLen, L + total * 0.02f));
            Vector3 behind = SampleByLength(Mathf.Max(0f, L - total * 0.02f));
            Vector3 tg = (ahead - behind);
            if (tg.sqrMagnitude > 1e-8f)
            {
                tg.Normalize();
                // 平行移動の枠: 前の法線を新しい接線に直交させる
                normal = Vector3.ProjectOnPlane(normal, tg).normalized;
                if (normal.sqrMagnitude < 1e-6f) normal = Vector3.Cross(tg, Vector3.up).normalized;
                tangent = tg;
            }
            Vector3 bin = Vector3.Cross(tangent, normal);

            // 太さ: 全長に対する位置 g で決める（伸びている途中も先は細い）
            float g = L / total;
            float rad = Mathf.Lerp(radiusBase, radiusTip, Mathf.Pow(g, 0.75f));
            rad *= 1f + (baseFlare - 1f) * Mathf.Exp(-g * 14f);
            rad *= 1f + pulse * 0.25f * Mathf.Sin(_clock * 18f - g * 10f + pulsePhase);
            if (lumps > 0f) rad *= 1f + lumps * (Mathf.PerlinNoise(g * 7f + pulsePhase * 3.1f, _clock * 1.7f) - 0.5f) * 2f;
            // 先のふくらみ（描いている先端の近く）
            float tipW = Mathf.Exp(-Mathf.Pow((f - 0.93f) / 0.08f, 2f));
            rad *= 1f + tipSwell * tipW;
            // 先端を丸く閉じる
            if (f > 0.9f) rad *= Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((f - 0.9f) / 0.1f, 2f)) * 0.85f + 0.15f);

            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                Vector3 dir = normal * Mathf.Cos(a) + bin * Mathf.Sin(a);
                int id = r * (sides + 1) + s;
                _v[id] = pos + dir * rad;
                _n[id] = dir;
                _uv[id] = new Vector2(s / (float)sides, L);
            }
            prevPos = pos;
        }
        int tip = _v.Length - 1;
        _v[tip] = SampleByLength(drawLen) + tangent * radiusTip * 0.3f;
        _n[tip] = tangent;
        _uv[tip] = new Vector2(0.5f, drawLen);

        _mesh.Clear();
        _mesh.vertices = _v; _mesh.normals = _n; _mesh.uv = _uv; _mesh.triangles = _tri;
        _mesh.RecalculateBounds();
    }
}
