using UnityEngine;

/// <summary>
/// ダメージのある陣の「攻撃予兆」（2026-10-18・3 層）。<b>当たる範囲そのもの</b>を、敵と同じ魔法陣の絵で見せる。
///  ・陣の内側に、もう 1 枚の魔法陣が中心から広がって満ちる（満ちきった時が発動）
///  ・柱の陣は、柱の通り道（円柱）をうっすら塗り、縁の線と、先端の魔法陣・通り道を先へ走る魔法陣で向きと長さを見せる
///  ・点滅は終わりに向けて速くなり、最後の <see cref="finalFlashSeconds"/> 秒は白く光る（＝今出る）
///  ・麻痺の陣は外から魔法陣が締まってくる（縛る）
/// 罠の本体（FlamePillarTrap / ParalysisSigilTrap）が Begin / End を呼ぶ。show を切れば出ない。
/// </summary>
[DisallowMultipleComponent]
public sealed class SigilDangerTelegraph : MonoBehaviour
{
    [Tooltip("切ると予兆の範囲表示を出さない（元の見た目に戻る）。")]
    [SerializeField] bool show = true;
    [ColorUsage(true, true)] [SerializeField] Color color = new Color(3f, 0.6f, 0.15f, 1f);
    [ColorUsage(true, true)] [SerializeField] Color finalFlashColor = new Color(2.2f, 2.2f, 2.2f, 1f);
    [SerializeField, Range(0f, 1f)] float columnAlpha = 0.045f;
    [SerializeField, Min(0.5f)] float blinkHzStart = 3f;
    [SerializeField, Min(0.5f)] float blinkHzEnd = 14f;
    [SerializeField, Min(0f)] float finalFlashSeconds = 0.12f;
    [SerializeField, Min(0)] int runnerCount = 2;

    float _radius, _colLen, _colRadius;
    bool _contract;
    float _dur, _t, _phase;
    bool _active;
    MagicCircleStyle _style, _white;
    Transform _root;
    MeshRenderer _column;
    Material _colMat, _lineMat;
    MagicCircleController _fill, _squeeze, _tip;
    MagicCircleController[] _runners;

    /// <summary>形を決める。columnLength 0 なら柱なし。contract で外から締まる魔法陣を足す。</summary>
    public void Setup(float radius, float columnLength, float columnRadius, Color c, bool contract, MagicCircleStyle style)
    {
        _radius = radius; _colLen = columnLength; _colRadius = columnRadius; _contract = contract;
        color = c;
        _style = style;
        _white = SigilCircles.Variant(style, "final", finalFlashColor, Color.white);
        Build();
        SetVisible(false);
    }

    public void Begin(float seconds)
    {
        if (!show || _root == null) return;
        _dur = Mathf.Max(0.05f, seconds);
        _t = 0f; _phase = 0f;
        _active = true;
        SetVisible(true);
    }

    public void End()
    {
        if (!_active) return;
        _active = false;
        SetVisible(false);
        SigilCircles.Release(_fill);
        SigilCircles.Release(_squeeze);
        SigilCircles.Release(_tip);
        if (_runners != null) foreach (var r in _runners) SigilCircles.Release(r);
    }

    void LateUpdate()
    {
        if (!_active) return;
        _t += Time.deltaTime;
        if (_t > _dur + 0.05f) { End(); return; }

        float t01 = Mathf.Clamp01(_t / _dur);
        float hz = Mathf.Lerp(blinkHzStart, blinkHzEnd, t01 * t01);
        _phase += hz * Time.deltaTime;
        float blink = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Cos(_phase * Mathf.PI * 2f));
        bool final = _dur - _t <= finalFlashSeconds;
        float k = final ? 1.2f : blink * (0.55f + 0.6f * t01);
        MagicCircleStyle st = final && _white != null ? _white : _style;

        Vector3 n = transform.up;
        Vector3 c = transform.position + n * 0.07f;

        // 当たる範囲: 罠本体の魔法陣が、溜め（SetCharge）に合わせて真ん中から満ちる（MagicCircleController の満ちる仕様 2026-10-18）。
        // 最後の白だけ、ここで重ねる。
        if (final) SigilCircles.Hold(_fill, st, c, n, _radius, k, 1f);
        else SigilCircles.Release(_fill);

        if (_squeeze != null)
        {
            float r = Mathf.Lerp(1.7f, 1f, Mathf.SmoothStep(0f, 1f, t01));
            SigilCircles.Hold(_squeeze, st, c + n * 0.02f, n, _radius * r, k * 0.45f, 1f); // 本体の「真ん中から満ちる」を邪魔しないよう控えめに
        }

        if (_column != null)
        {
            Color x = color; x.a = Mathf.Clamp01(columnAlpha * (0.5f + 0.5f * k) * (final ? 1.6f : 1f));
            _colMat.SetColor("_BaseColor", x);
            Color lc = final ? finalFlashColor : color; lc.a = Mathf.Clamp01(0.5f + 0.5f * k);
            _lineMat.SetColor("_BaseColor", lc);
            SigilCircles.Hold(_tip, st, c + n * _colLen, n, _colRadius * 1.1f, k * 0.8f, 1f);
            float speed = Mathf.Lerp(1.2f, 3.5f, t01);
            for (int i = 0; i < _runners.Length; i++)
            {
                float run = (_t * speed + i / (float)_runners.Length) % 1f;
                SigilCircles.Hold(_runners[i], st, c + n * Mathf.Lerp(0.2f, _colLen, run), n, _colRadius * 1.05f, k * (1f - run * 0.5f), 1f);
            }
        }
    }

    void SetVisible(bool v)
    {
        if (_root != null) _root.gameObject.SetActive(v);
    }

    void Build()
    {
        if (_root != null) Destroy(_root.gameObject);
        _root = new GameObject("DangerTelegraph").transform;
        _root.SetParent(transform, false);
        _root.localPosition = new Vector3(0f, 0.035f, 0f);

        if (_fill == null) _fill = SigilCircles.Make(transform, "DangerFill");
        if (_contract && _squeeze == null) _squeeze = SigilCircles.Make(transform, "DangerSqueeze");

        if (_colLen > 0.01f)
        {
            _lineMat = TrapRefs.MakeAdditiveMaterial(color);
            _colMat = TrapRefs.MakeAdditiveMaterial(color);
            _column = MakeMesh("Column", TubeMesh(_colRadius, _colLen, 32), _colMat);
            var go = new GameObject("Rails");
            go.transform.SetParent(_root, false);
            for (int i = 0; i < 4; i++)
            {
                var r = new GameObject("Rail" + i).AddComponent<LineRenderer>();
                r.transform.SetParent(go.transform, false);
                r.useWorldSpace = false;
                r.widthMultiplier = 0.03f;
                r.sharedMaterial = _lineMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                Vector3 o = new Vector3(Mathf.Cos(a) * _colRadius, 0f, Mathf.Sin(a) * _colRadius);
                r.positionCount = 2;
                r.SetPosition(0, o);
                r.SetPosition(1, o + Vector3.up * _colLen);
            }
            if (_tip == null) _tip = SigilCircles.Make(transform, "DangerTip");
            if (_runners == null)
            {
                _runners = new MagicCircleController[Mathf.Max(0, runnerCount)];
                for (int i = 0; i < _runners.Length; i++) _runners[i] = SigilCircles.Make(transform, "DangerRunner" + i);
            }
        }
    }

    MeshRenderer MakeMesh(string n, Mesh mesh, Material m)
    {
        var go = new GameObject(n);
        go.transform.SetParent(_root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = m;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return mr;
    }

    static Mesh TubeMesh(float r, float len, int seg)
    {
        var v = new Vector3[(seg + 1) * 2];
        var uv = new Vector2[v.Length];
        var tri = new int[seg * 12];
        for (int i = 0; i <= seg; i++)
        {
            float a = i / (float)seg * Mathf.PI * 2f;
            Vector3 p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            v[i * 2] = p; v[i * 2 + 1] = p + Vector3.up * len;
            uv[i * 2] = new Vector2(i / (float)seg, 0f); uv[i * 2 + 1] = new Vector2(i / (float)seg, 1f);
        }
        int k = 0;
        for (int i = 0; i < seg; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            tri[k++] = a; tri[k++] = b; tri[k++] = c;
            tri[k++] = c; tri[k++] = b; tri[k++] = d;
            tri[k++] = a; tri[k++] = c; tri[k++] = b;
            tri[k++] = c; tri[k++] = d; tri[k++] = b;
        }
        var m = new Mesh { name = "DangerTube", vertices = v, uv = uv, triangles = tri };
        m.RecalculateBounds();
        return m;
    }
}
