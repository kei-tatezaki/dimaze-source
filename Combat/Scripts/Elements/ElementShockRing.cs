using UnityEngine;

/// <summary>床を走る光の輪（鉱石が割れたとき）。一瞬で広がって消える。</summary>
public sealed class ElementShockRing : MonoBehaviour
{
    Mesh _mesh;
    Color _color;
    float _radius;
    float _seconds;
    float _t;
    Color[] _colors;

    public static void Spawn(Vector3 at, Color color, float radius, float seconds)
    {
        var go = new GameObject("ElemShockRing");
        go.transform.position = at;
        var ring = go.AddComponent<ElementShockRing>();
        ring.Init(color, radius, seconds);
    }

    void Init(Color color, float radius, float seconds)
    {
        _color = color;
        _radius = Mathf.Max(0.1f, radius);
        _seconds = Mathf.Max(0.05f, seconds);

        _mesh = BuildRing(48, 0.82f, 1f);
        _colors = new Color[_mesh.vertexCount];
        gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
        var r = gameObject.AddComponent<MeshRenderer>();
        r.sharedMaterial = ElementCatalog.Instance.particleAdditive;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        Apply(0f);
    }

    void Update()
    {
        _t += Time.deltaTime;
        float k = Mathf.Clamp01(_t / _seconds);
        Apply(k);
        if (k >= 1f)
            Destroy(gameObject);
    }

    void Apply(float k)
    {
        float ease = 1f - (1f - k) * (1f - k) * (1f - k);
        float s = Mathf.Lerp(0.15f, 1f, ease) * _radius;
        transform.localScale = new Vector3(s, 1f, s);
        float a = (1f - k) * (1f - k);
        Color c = new Color(_color.r, _color.g, _color.b, a);
        for (int i = 0; i < _colors.Length; i++) _colors[i] = c;
        _mesh.colors = _colors;
    }

    void OnDestroy()
    {
        if (_mesh != null)
            Destroy(_mesh);
    }

    /// <summary>平たい輪。幅方向の uv.y を 0..1 にして、柔らかい丸のテクスチャの断面が乗るようにする。</summary>
    static Mesh BuildRing(int segments, float inner, float outer)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var uvs = new Vector2[verts.Length];
        var tris = new int[segments * 6];
        for (int i = 0; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            verts[i * 2] = dir * inner;
            verts[i * 2 + 1] = dir * outer;
            uvs[i * 2] = new Vector2(0.5f, 0f);
            uvs[i * 2 + 1] = new Vector2(0.5f, 1f);
        }
        for (int i = 0; i < segments; i++)
        {
            int v = i * 2, t = i * 6;
            tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 3;
            tris[t + 3] = v; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
        }
        var mesh = new Mesh { name = "ElemShockRing" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        return mesh;
    }
}
