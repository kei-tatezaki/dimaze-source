using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 起動の合図の赤い稲妻（2026-10-18）。
/// 「赤い稲妻が走ったら、何かが起動する」（3 層の見た目の約束）。スイッチ魔法・スイッチの陣の信号・糸の信号が全部これを使う。
///
/// ・ジグザグの線を短い間隔で引き直して、ちらつかせる（まっすぐ続くウォッチャーの眼光と形で見分けられる）
/// ・外側の紅い線（太い）＋白い芯（細い）＋枝分かれ
/// ・<see cref="travelSeconds"/> をかけて先端が目標へ伸びる（信号が「走る」）。0 なら一瞬
/// </summary>
public sealed class RedLightningBolt : MonoBehaviour
{
    public static readonly Color DefaultColor = new Color(3.2f, 0.18f, 0.12f, 1f);
    static readonly Color CoreColor = new Color(2.6f, 1.6f, 1.6f, 1f);
    static Material s_mat;

    Vector3 _from, _to;
    float _life, _age, _width, _jag, _travel;
    int _branches;
    Color _color;
    LineRenderer _outer, _core;
    readonly List<LineRenderer> _branchLines = new List<LineRenderer>();
    float _nextJitter;
    Light _flash;
    System.Random _rng;
    System.Action _onArrive;
    bool _arrived;

    /// <summary>稲妻を 1 本出す。</summary>
    public static RedLightningBolt Spawn(Vector3 from, Vector3 to, float lifeSeconds = 0.32f, float width = 0.09f,
        int branches = 2, float travelSeconds = 0f, Color? color = null, bool flashAtEnd = true, System.Action onArrive = null)
    {
        var go = new GameObject("RedLightningBolt");
        var b = go.AddComponent<RedLightningBolt>();
        b._from = from;
        b._to = to;
        b._life = Mathf.Max(0.05f, lifeSeconds);
        b._width = width;
        b._branches = Mathf.Max(0, branches);
        b._travel = Mathf.Max(0f, travelSeconds);
        b._color = color ?? DefaultColor;
        b._jag = Mathf.Clamp(Vector3.Distance(from, to) * 0.08f, 0.08f, 0.6f);
        b._rng = new System.Random(go.GetInstanceID());
        b._onArrive = onArrive;
        b.Build(flashAtEnd);
        return b;
    }

    static Material Mat
    {
        get
        {
            if (s_mat == null)
                s_mat = TrapRefs.MakeAdditiveMaterial(Color.white);
            return s_mat;
        }
    }

    LineRenderer MakeLine(string n, float w, Color c)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = Mat;
        lr.useWorldSpace = true;
        lr.widthMultiplier = w;
        lr.numCapVertices = 2;
        lr.startColor = lr.endColor = c;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    void Build(bool flashAtEnd)
    {
        _outer = MakeLine("Outer", _width, _color);
        _core = MakeLine("Core", _width * 0.32f, CoreColor);
        for (int i = 0; i < _branches; i++)
            _branchLines.Add(MakeLine("Branch" + i, _width * 0.5f, _color));
        if (flashAtEnd)
        {
            var lg = new GameObject("Flash");
            lg.transform.SetParent(transform, false);
            lg.transform.position = _to;
            _flash = lg.AddComponent<Light>();
            _flash.type = LightType.Point;
            _flash.color = new Color(1f, 0.15f, 0.1f);
            _flash.range = 4.5f;
            _flash.intensity = 3.5f;
            _flash.shadows = LightShadows.None;
        }
        Jitter();
    }

    float R() => (float)(_rng.NextDouble() * 2.0 - 1.0);

    void Jitter()
    {
        float reach = _travel > 0f ? Mathf.Clamp01(_age / _travel) : 1f;
        Vector3 end = Vector3.Lerp(_from, _to, reach);
        Vector3 d = end - _from;
        float len = d.magnitude;
        int segs = Mathf.Clamp(Mathf.RoundToInt(len / 0.35f), 4, 40);
        Vector3 dir = len > 1e-4f ? d / len : Vector3.forward;
        Vector3 side = Vector3.Cross(dir, Vector3.up);
        if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(dir, Vector3.right);
        side.Normalize();
        Vector3 up2 = Vector3.Cross(side, dir);

        var pts = new Vector3[segs + 1];
        for (int i = 0; i <= segs; i++)
        {
            float u = i / (float)segs;
            Vector3 p = _from + d * u;
            if (i > 0 && i < segs)
            {
                float k = Mathf.Sin(u * Mathf.PI) * _jag;
                p += side * R() * k + up2 * R() * k * 0.7f;
            }
            pts[i] = p;
        }
        _outer.positionCount = pts.Length;
        _outer.SetPositions(pts);
        _core.positionCount = pts.Length;
        _core.SetPositions(pts);

        for (int b = 0; b < _branchLines.Count; b++)
        {
            LineRenderer lr = _branchLines[b];
            int at = Mathf.Clamp(1 + (int)((R() * 0.5f + 0.5f) * (segs - 2)), 1, segs - 1);
            Vector3 s = pts[at];
            Vector3 bd = (dir + side * R() * 1.2f + up2 * R() * 0.8f).normalized;
            float bl = len * (0.12f + (R() * 0.5f + 0.5f) * 0.14f);
            int bs = 4;
            lr.positionCount = bs + 1;
            for (int i = 0; i <= bs; i++)
            {
                float u = i / (float)bs;
                Vector3 p = s + bd * bl * u;
                if (i > 0) p += side * R() * _jag * 0.35f + up2 * R() * _jag * 0.25f;
                lr.SetPosition(i, p);
            }
        }
    }

    void Update()
    {
        _age += Time.deltaTime;
        if (!_arrived && _age >= _travel)
        {
            _arrived = true;
            System.Action cb = _onArrive;
            _onArrive = null;
            try { cb?.Invoke(); }
            catch (System.Exception e) { Debug.LogException(e); }
        }
        if (_age >= _life + _travel)
        {
            Destroy(gameObject);
            return;
        }
        if (Time.time >= _nextJitter)
        {
            _nextJitter = Time.time + 0.035f;
            Jitter();
        }
        float fade = 1f - Mathf.Clamp01((_age - _travel) / _life);
        fade = fade * fade;
        Color c = _color * fade;
        c.a = fade;
        _outer.startColor = _outer.endColor = c;
        Color cc = CoreColor * fade;
        cc.a = fade;
        _core.startColor = _core.endColor = cc;
        for (int i = 0; i < _branchLines.Count; i++)
            _branchLines[i].startColor = _branchLines[i].endColor = c * 0.8f;
        if (_flash != null)
        {
            bool arrived = _travel <= 0f || _age >= _travel;
            _flash.intensity = arrived ? 3.5f * fade : 0f;
        }
    }

    // ---------------------------------------------------------------- 狙った陣に噛む紅い二重の輪

    /// <summary>陣に紅い二重の輪がカチッと噛む（スイッチ魔法が届いた合図）。</summary>
    public static void SpawnLockRing(Vector3 center, Vector3 normal, float radius)
    {
        var go = new GameObject("SwitchLockRing");
        go.transform.position = center + normal * 0.04f;
        go.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal);
        go.AddComponent<LockRing>().Init(radius);
    }

    sealed class LockRing : MonoBehaviour
    {
        LineRenderer _a, _b;
        float _r, _t;
        const float Snap = 0.12f, Hold = 0.15f, Fade = 0.35f;

        public void Init(float r)
        {
            _r = Mathf.Max(0.3f, r);
            _a = Ring("A", 0.07f);
            _b = Ring("B", 0.04f);
        }

        LineRenderer Ring(string n, float w)
        {
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = Mat;
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.widthMultiplier = w;
            lr.positionCount = 64;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lr;
        }

        void SetRing(LineRenderer lr, float r, bool dashed)
        {
            for (int i = 0; i < 64; i++)
            {
                float a = i / 64f * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
        }

        void Update()
        {
            _t += Time.deltaTime;
            float s = _t < Snap ? Mathf.Lerp(1.7f, 1f, Mathf.SmoothStep(0f, 1f, _t / Snap)) : 1f;
            float fade = _t < Snap + Hold ? 1f : 1f - Mathf.Clamp01((_t - Snap - Hold) / Fade);
            SetRing(_a, _r * 1.12f * s, false);
            SetRing(_b, _r * 1.28f * (2f - s), true);
            Color c = DefaultColor * fade;
            c.a = fade;
            _a.startColor = _a.endColor = c;
            _b.startColor = _b.endColor = c * 0.8f;
            if (_t > Snap + Hold + Fade)
                Destroy(gameObject);
        }
    }
}
