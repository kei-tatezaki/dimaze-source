using UnityEngine;

/// <summary>
/// 落下攻撃の着地の衝撃波（2026-11-09）。地面に平たい輪を 2 本広げて消す。
/// 当たり範囲（半径）と同じ大きさまで広がるので、「ここまで当たる」が目で分かる。
/// </summary>
public class PlungeShockwaveRing : MonoBehaviour
{
    const int Segments = 48;

    LineRenderer _outer;
    LineRenderer _inner;
    Material _mat;
    float _radius;
    float _duration;
    float _width;
    float _t;
    Color _color;

    public static void Spawn(Vector3 groundPoint, float radius, float duration, float width, Color color)
    {
        var go = new GameObject("PlungeShockwaveRing");
        go.hideFlags = HideFlags.DontSave;
        go.transform.position = groundPoint + Vector3.up * 0.06f;
        var ring = go.AddComponent<PlungeShockwaveRing>();
        ring.Init(radius, duration, width, color);
    }

    void Init(float radius, float duration, float width, Color color)
    {
        _radius = Mathf.Max(0.2f, radius);
        _duration = Mathf.Max(0.05f, duration);
        _width = Mathf.Max(0.02f, width);
        _color = color;
        Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        if (shader != null)
            _mat = new Material(shader) { name = "PlungeShockwaveMat" };
        _outer = MakeLine("Outer");
        _inner = MakeLine("Inner");
        Tick(0f);
    }

    LineRenderer MakeLine(string name)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.positionCount = Segments;
        lr.alignment = LineAlignment.TransformZ;
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        lr.numCornerVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        if (_mat != null)
            lr.sharedMaterial = _mat;
        return lr;
    }

    void Update()
    {
        _t += Time.deltaTime;
        if (_t >= _duration)
        {
            Destroy(gameObject);
            return;
        }
        Tick(_t / _duration);
    }

    void Tick(float k)
    {
        // 外側: 速く広がって最後に半径ぴったり。内側: 少し遅れて 70% まで
        float eo = 1f - Mathf.Pow(1f - k, 3f);
        float ki = Mathf.Clamp01((k - 0.12f) / 0.88f);
        float ei = 1f - Mathf.Pow(1f - ki, 3f);
        SetRing(_outer, Mathf.Lerp(0.3f, _radius, eo), _width * Mathf.Lerp(1.6f, 0.4f, k), 1f - k * k);
        SetRing(_inner, Mathf.Lerp(0.15f, _radius * 0.7f, ei), _width * 0.6f * Mathf.Lerp(1.4f, 0.3f, ki), (1f - ki) * 0.7f);
    }

    void SetRing(LineRenderer lr, float r, float w, float a)
    {
        if (lr == null) return;
        // 線は輪の面（XY: 子を X 90 度回して地面に寝かせる）
        for (int i = 0; i < Segments; i++)
        {
            float ang = i * Mathf.PI * 2f / Segments;
            lr.SetPosition(i, new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0f));
        }
        lr.widthMultiplier = w;
        Color c = _color;
        c.a *= Mathf.Clamp01(a);
        lr.startColor = c;
        lr.endColor = c;
    }

    void OnDestroy()
    {
        if (_mat != null)
            Destroy(_mat);
    }
}
