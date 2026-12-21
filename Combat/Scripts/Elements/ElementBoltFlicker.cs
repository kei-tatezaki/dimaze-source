using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一瞬だけ走る小さな稲妻（LineRenderer）。点の取り方は呼び出し側から渡す。
/// 雷晶石の結晶の先端どうし、雷纏い中の体の表面、雷の付いた刃の上で使う。
/// </summary>
public sealed class ElementBoltFlicker : MonoBehaviour
{
    public delegate bool PointPairSampler(out Vector3 a, out Vector3 b);

    public PointPairSampler Sampler;
    public Color color = new Color(0.7f, 0.88f, 1f, 1f);
    public Vector2 interval = new Vector2(0.25f, 0.7f);
    public float flashSeconds = 0.09f;
    public float width = 0.025f;
    public int segments = 7;
    [Tooltip("線の長さに対する、横へのぶれの大きさ。")]
    public float jitter = 0.18f;
    public int maxLines = 3;
    [Tooltip("ON: 電光石火の稲妻（ElementLightning）で出す。雷の属性はこちら。")]
    public bool lightningStyle;

    /// <summary>点滅の消えている側。新しく走らせない。</summary>
    public bool Suppressed { get; set; }

    readonly List<LineRenderer> _lines = new List<LineRenderer>();
    readonly List<float> _offAt = new List<float>();
    float _next;

    void OnEnable() => _next = Time.time + Random.Range(0f, interval.y);

    void OnDisable()
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i] != null)
                _lines[i].enabled = false;
        }
    }

    void Update()
    {
        float now = Time.time;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i] != null && _lines[i].enabled && now >= _offAt[i])
                _lines[i].enabled = false;
        }

        if (Suppressed || Sampler == null || now < _next)
            return;

        _next = now + Random.Range(interval.x, interval.y);
        if (Sampler(out Vector3 a, out Vector3 b))
            Fire(a, b);
    }

    /// <summary>今すぐ 1 本走らせる（会心の当たりなど）。</summary>
    public void Fire(Vector3 a, Vector3 b)
    {
        if (lightningStyle)
        {
            float boltLen = Vector3.Distance(a, b);
            ElementLightning.SpawnBolt(a, b, width * 1.6f, Mathf.Max(0.08f, flashSeconds * 1.8f), boltLen * jitter * 0.5f,
                Random.value < 0.25f ? ElementLightning.Style.Black : ElementLightning.Style.Yellow);
            return;
        }
        LineRenderer line = Acquire(out int index);
        if (line == null)
            return;

        int n = Mathf.Max(2, segments);
        line.positionCount = n + 1;
        Vector3 dir = b - a;
        float len = dir.magnitude;
        Vector3 side = Vector3.Cross(dir.normalized, Random.onUnitSphere);
        if (side.sqrMagnitude < 1e-4f)
            side = Vector3.up;

        for (int i = 0; i <= n; i++)
        {
            float t = (float)i / n;
            Vector3 p = Vector3.Lerp(a, b, t);
            if (i > 0 && i < n)
                p += Random.insideUnitSphere * (len * jitter) + side * (Random.Range(-1f, 1f) * len * jitter * 0.5f);
            line.SetPosition(i, p);
        }

        line.startWidth = width;
        line.endWidth = width * 0.4f;
        line.startColor = color;
        line.endColor = new Color(color.r, color.g, color.b, color.a * 0.6f);
        line.enabled = true;
        _offAt[index] = Time.time + flashSeconds;
    }

    LineRenderer Acquire(out int index)
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i] != null && !_lines[i].enabled)
            {
                index = i;
                return _lines[i];
            }
        }

        if (_lines.Count >= Mathf.Max(1, maxLines))
        {
            index = Random.Range(0, _lines.Count);
            return _lines[index];
        }

        var go = new GameObject("Bolt");
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.sharedMaterial = ElementCatalog.Instance.lineAdditive;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCapVertices = 2;
        line.enabled = false;
        _lines.Add(line);
        _offAt.Add(0f);
        index = _lines.Count - 1;
        return line;
    }
}
