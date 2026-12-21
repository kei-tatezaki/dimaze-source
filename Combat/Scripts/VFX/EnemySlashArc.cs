using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 剣の一振りを『三日月の帯』で見せる。刃の根元〜刃先が振りの間に通った面を、そのままメッシュにする。
///
/// TrailRenderer は 1 フレーム 1 点しか取らないので、0.08 秒の振り（5 フレーム前後）だとカクカクの折れ線になる。
/// こちらは振りを始める前にクリップを細かくなぞって刃の通り道を先に集め、なめらかな面を作ってから、
/// 振りの進み（0→1）に合わせて手前から伸ばし、振り終わったら薄れて消す。
/// 刃の通り道そのものなので、当たりの場所と絵がずれない。
/// </summary>
public sealed class EnemySlashArc : MonoBehaviour
{
    Mesh _mesh;
    MeshRenderer _mr;
    Color _core, _edge;
    float _reveal01;
    float _fadeStart = -1f, _fadeSeconds = 0.25f;
    List<Vector3> _root = new List<Vector3>(), _tip = new List<Vector3>();
    readonly List<Vector3> _v = new List<Vector3>();
    readonly List<Color> _c = new List<Color>();
    readonly List<int> _t = new List<int>();
    float _alpha = 1f;

    public static EnemySlashArc Create(IList<Vector3> rootWorld, IList<Vector3> tipWorld, Material mat, Color core, Color edge, float fadeSeconds)
    {
        if (rootWorld == null || tipWorld == null || rootWorld.Count < 2 || mat == null) return null;
        var go = new GameObject("EnemySlashArc");
        var arc = go.AddComponent<EnemySlashArc>();
        go.AddComponent<MeshFilter>().sharedMesh = arc._mesh = new Mesh { name = "SlashArc" };
        arc._mesh.MarkDynamic();
        arc._mr = go.AddComponent<MeshRenderer>();
        arc._mr.sharedMaterial = mat;
        arc._mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        arc._mr.receiveShadows = false;
        arc._root.AddRange(rootWorld);
        arc._tip.AddRange(tipWorld);
        arc._core = core; arc._edge = edge;
        arc._fadeSeconds = Mathf.Max(0.02f, fadeSeconds);
        arc.Rebuild();
        return arc;
    }

    /// <summary>振りの進み（0〜1）。手前から伸ばす。</summary>
    public void SetReveal(float reveal01) { _reveal01 = Mathf.Clamp01(reveal01); Rebuild(); }

    /// <summary>振り終わり。全部見せてから薄れて消える。</summary>
    public void Release() { _reveal01 = 1f; if (_fadeStart < 0f) _fadeStart = Time.time; }

    void Update()
    {
        if (_fadeStart < 0f) return;
        float k = (Time.time - _fadeStart) / _fadeSeconds;
        _alpha = 1f - Mathf.Clamp01(k);
        Rebuild();
        if (k >= 1f) Destroy(gameObject);
    }

    void OnDestroy() { if (_mesh != null) Destroy(_mesh); }

    void Rebuild()
    {
        int n = _root.Count;
        float head = _reveal01 * (n - 1);
        int last = Mathf.Clamp(Mathf.CeilToInt(head), 1, n - 1);
        _v.Clear(); _c.Clear(); _t.Clear();
        for (int i = 0; i <= last; i++)
        {
            float f = Mathf.Min(i, head);
            int a = Mathf.FloorToInt(f), b = Mathf.Min(a + 1, n - 1);
            float s = f - a;
            Vector3 r = Vector3.Lerp(_root[a], _root[b], s);
            Vector3 t = Vector3.Lerp(_tip[a], _tip[b], s);
            // 新しい所ほど濃く、古い所（振り始め）ほど薄い。刃先側を濃く、根元は透明
            float age = head > 0.001f ? f / head : 1f;
            float a01 = Mathf.SmoothStep(0.05f, 1f, age) * _alpha;
            Color tipC = Color.Lerp(_edge, _core, age); tipC.a *= a01;
            Color rootC = _edge; rootC.a = 0f;
            _v.Add(transform.InverseTransformPoint(r)); _c.Add(rootC);
            _v.Add(transform.InverseTransformPoint(Vector3.Lerp(r, t, 0.6f))); _c.Add(new Color(tipC.r, tipC.g, tipC.b, tipC.a * 0.6f));
            _v.Add(transform.InverseTransformPoint(t)); _c.Add(tipC);
        }
        for (int i = 0; i < last; i++)
        {
            int o = i * 3, p = o + 3;
            for (int k = 0; k < 2; k++)
            {
                _t.Add(o + k); _t.Add(p + k); _t.Add(o + k + 1);
                _t.Add(o + k + 1); _t.Add(p + k); _t.Add(p + k + 1);
                // 裏からも見えるように
                _t.Add(o + k); _t.Add(o + k + 1); _t.Add(p + k);
                _t.Add(o + k + 1); _t.Add(p + k + 1); _t.Add(p + k);
            }
        }
        _mesh.Clear();
        _mesh.SetVertices(_v);
        _mesh.SetColors(_c);
        _mesh.SetTriangles(_t, 0);
        _mesh.RecalculateBounds();
    }
}
