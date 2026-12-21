using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 雷の見た目。電光石火の試作（Assets/_Prototypes/LightningDash/Scripts/LightningFX.cs）から本編へ移したもの。
/// <para>
/// ・線は「白熱の芯」と「金色の光の帯（加算）」の 2 層。黒い雷は金の膜＋黒い芯<br/>
/// ・形は角ばった折れ（中点変位）。一度決めたら動かさない（固体感）。先端から根元へ削れるように消える<br/>
/// ・火花は光る点を速さの向きに伸ばす。当たった瞬間に十字の閃光
/// </para>
/// 試作との違い: 焦げ跡のデカールと石の破片は持ってこない（本編では鉱石の破片・床の輪が別にある）。
/// </summary>
public static class ElementLightning
{
    public enum Style { Main, Yellow, Black }

    public static Color BoltColor = new Color(1f, 0.82f, 0.15f);
    public static Color GlowColor = new Color(1f, 0.62f, 0.08f);
    public static Color BlackColor = new Color(0.06f, 0f, 0.12f);

    static Texture2D _strip, _coreStrip, _dot, _star;
    static Material _core, _yellow, _black, _sparkYellow, _sparkBlack, _starMat, _glowWhite, _coreWhite, _sparkWhite;

    // ── テクスチャ（コードで作る） ─────────────────────

    static Texture2D Strip
    {
        get
        {
            if (_strip != null) return _strip;
            const int W = 8, H = 64;
            _strip = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ElemBoltStrip" };
            var c = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H - 0.5f;
                float core = Mathf.Exp(-(v / 0.07f) * (v / 0.07f));
                float halo = 0.5f * Mathf.Exp(-(v / 0.2f) * (v / 0.2f));
                float edge = Mathf.Clamp01((0.5f - Mathf.Abs(v)) / 0.18f); edge = edge * edge * (3f - 2f * edge);
                float a = Mathf.Clamp01(Mathf.Max(core, halo)) * edge;
                for (int x = 0; x < W; x++) c[y * W + x] = new Color(1f, 1f, 1f, a);
            }
            _strip.SetPixels(c); _strip.Apply();
            return _strip;
        }
    }

    static Texture2D CoreStrip
    {
        get
        {
            if (_coreStrip != null) return _coreStrip;
            const int W = 8, H = 64;
            _coreStrip = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ElemBoltCore" };
            var c = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = Mathf.Abs((y + 0.5f) / H - 0.5f);
                float a = Mathf.Clamp01((0.5f - v) / 0.14f); a = a * a * (3f - 2f * a);
                float hot = Mathf.Clamp01(1f - v / 0.2f);
                for (int x = 0; x < W; x++) c[y * W + x] = new Color(1f, 1f, Mathf.Lerp(0.75f, 1f, hot), a);
            }
            _coreStrip.SetPixels(c); _coreStrip.Apply();
            return _coreStrip;
        }
    }

    static Texture2D Dot
    {
        get
        {
            if (_dot != null) return _dot;
            const int N = 32;
            _dot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ElemSparkDot" };
            var c = new Color[N * N];
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r2 = u * u + v * v;
                c[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Exp(-r2 * 9f) + 0.25f * Mathf.Exp(-r2 * 2.5f)));
            }
            _dot.SetPixels(c); _dot.Apply();
            return _dot;
        }
    }

    static Texture2D StarTex
    {
        get
        {
            if (_star != null) return _star;
            const int N = 128;
            _star = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ElemFlashStar" };
            var c = new Color[N * N];
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float ax = Mathf.Abs(u), ay = Mathf.Abs(v);
                float rayH = Mathf.Exp(-ay * 40f) * Mathf.Pow(Mathf.Clamp01(1f - ax), 2f);
                float rayV = Mathf.Exp(-ax * 40f) * Mathf.Pow(Mathf.Clamp01(1f - ay), 2f);
                float d1 = Mathf.Abs(u - v) * 0.7071f, d2 = Mathf.Abs(u + v) * 0.7071f;
                float rr = Mathf.Sqrt(u * u + v * v);
                float diag = 0.35f * (Mathf.Exp(-d1 * 60f) + Mathf.Exp(-d2 * 60f)) * Mathf.Pow(Mathf.Clamp01(1f - rr * 1.3f), 2f);
                float glow = Mathf.Exp(-rr * rr * 30f) + 0.3f * Mathf.Exp(-rr * rr * 6f);
                c[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(rayH + rayV + diag + glow));
            }
            _star.SetPixels(c); _star.Apply();
            return _star;
        }
    }

    // ── 材質 ───────────────────────────────────────────

    static Material Particle(Texture tex, Color col, bool additive)
    {
        // 本編の加算・半透明の粒の材質を土台にする（シェーダーのキーワードがそろっている）。
        ElementCatalog cat = ElementCatalog.Instance;
        Material template = additive ? cat.particleAdditive : cat.particleAlpha;
        Material m = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        m.hideFlags = HideFlags.DontSave;
        return m;
    }

    static Color HDR(Color c, float k) { Color o = c * k; o.a = 1f; return o; }

    public static Material CoreMat => _core != null ? _core : (_core = Particle(CoreStrip, new Color(1f, 0.95f, 0.78f, 1f), false));
    public static Material YellowMat => _yellow != null ? _yellow : (_yellow = Particle(Strip, HDR(GlowColor, 1.5f), true));
    public static Material BlackMat => _black != null ? _black : (_black = Particle(Strip, new Color(BlackColor.r, BlackColor.g, BlackColor.b, 1f), false));
    static Material SparkYellowMat => _sparkYellow != null ? _sparkYellow : (_sparkYellow = Particle(Dot, HDR(BoltColor, 5f), true));
    static Material SparkBlackMat => _sparkBlack != null ? _sparkBlack : (_sparkBlack = Particle(Dot, new Color(BlackColor.r, BlackColor.g, BlackColor.b, 1f), false));
    static Material StarMat => _starMat != null ? _starMat : (_starMat = Particle(StarTex, HDR(new Color(1f, 0.9f, 0.6f), 4f), true));
    // 色を線の頂点色で決める版（白い材質 × 色）。自然の雷の青白・紫の光や、色の混ざった火花に使う
    public static Material GlowWhiteMat => _glowWhite != null ? _glowWhite : (_glowWhite = Particle(Strip, HDR(Color.white, 2.2f), true));
    // 芯は色の付かない白（CoreStrip は金の雷用に縁が黄ばむので使わない。2026-10-12 写実寄り）
    public static Material CoreWhiteMat => _coreWhite != null ? _coreWhite : (_coreWhite = Particle(Strip, Color.white, false));
    static Material SparkWhiteMat => _sparkWhite != null ? _sparkWhite : (_sparkWhite = Particle(Dot, HDR(Color.white, 4f), true));

    // ── 出す ───────────────────────────────────────────

    /// <summary>a から b へ稲妻。branches の数だけ、本体の折れ目から枝が生える。</summary>
    /// <param name="boilFps">
    /// 0 より大きいと、その速さ（コマ/秒）で形を描き直す（アニメのコマ打ちのように、稲妻がバチバチと形を変える）。
    /// 0 なら試作どおり一度決めた形を保つ。
    /// </param>
    public static void SpawnBolt(Vector3 a, Vector3 b, float width, float life, float jitter, Style style = Style.Yellow, int branches = 0, float boilFps = 0f)
    {
        var go = new GameObject(style + "Bolt");
        var bolt = go.AddComponent<ElementLightningBolt>();
        bolt.BoilFps = boilFps;
        bolt.Init(a, b, width, life, jitter, style, branches);
    }

    /// <summary>
    /// 色を指定した稲妻。glow = 外側の光の帯（加算）、core = 芯の色。
    /// 実物の雷は芯が白く、周りの光は青〜紫に寄る（高温のプラズマで青が強く、目には白く見える）。
    /// </summary>
    public static void SpawnBoltTinted(Vector3 a, Vector3 b, float width, float life, float jitter, Color glow, Color core, int branches = 0, float boilFps = 0f, bool fadeNearPlayer = true)
    {
        var go = new GameObject("TintBolt");
        var bolt = go.AddComponent<ElementLightningBolt>();
        bolt.BoilFps = boilFps;
        bolt.FadeNearPlayer = fadeNearPlayer;   // 体にまとう放電は体の上を走るので、体の前で薄くしない
        bolt.InitTinted(a, b, width, life, jitter, glow, core, branches);
    }

    /// <summary>中心から放射状に飛び出す雷（金＋黒）。</summary>
    public static void SpawnRadial(Vector3 center, float length, float width, float life, int yellowCount, int blackCount)
    {
        int total = yellowCount + blackCount;
        for (int i = 0; i < total; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
            dir.Normalize();
            Style style = i < yellowCount ? Style.Yellow : Style.Black;
            SpawnBolt(center, center + dir * length * Random.Range(0.6f, 1f), width, life, length * 0.12f, style, style == Style.Yellow ? 1 : 0);
        }
    }

    /// <summary>地面を走るギザギザの雷の輪。</summary>
    public static void SpawnRing(Vector3 center, float radius, float width, float life, Style style = Style.Yellow)
    {
        var go = new GameObject("ElemLightningRing");
        go.transform.position = center;
        go.AddComponent<ElementLightningRing>().Init(radius, width, life, style);
    }

    /// <summary>バチッと飛び散る火花。</summary>
    public static void SpawnSparks(Vector3 pos, int count, bool black = false, float speedScale = 1f) => SpawnSparks(pos, count, black, speedScale, null);

    /// <summary>tint を渡すと、白い火花にその色を付ける（粒ごとに 2 色の間で散らす: tint と白）。</summary>
    public static void SpawnSparks(Vector3 pos, int count, bool black, float speedScale, Color? tint)
    {
        var go = new GameObject(black ? "ElemBlackSparks" : "ElemSparks");
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, black ? 0.4f : 0.32f);
        main.startSpeed = new ParticleSystem.MinMaxCurve((black ? 4f : 7f) * speedScale, (black ? 13f : 22f) * speedScale);
        main.startSize = new ParticleSystem.MinMaxCurve(black ? 0.12f : 0.08f, black ? 0.3f : 0.2f);
        main.gravityModifier = black ? 0.5f : 1.2f;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;
        main.startColor = tint.HasValue && !black ? new ParticleSystem.MinMaxGradient(tint.Value, Color.white) : new ParticleSystem.MinMaxGradient(Color.white);
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(1, count)) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.15f;
        var lim = ps.limitVelocityOverLifetime;
        lim.enabled = true;
        lim.limit = 2f;
        lim.dampen = 0.12f;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = black ? SparkBlackMat : (tint.HasValue ? SparkWhiteMat : SparkYellowMat);
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.035f;
        r.lengthScale = 2f;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
    }

    /// <summary>一瞬だけ周りを照らす閃光と、十字の光芒。</summary>
    public static void SpawnFlash(Vector3 pos, float intensity, float range, float life)
    {
        var go = new GameObject("ElemFlash");
        go.transform.position = pos;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = BoltColor;
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        go.AddComponent<ElementLightFade>().Begin(intensity, life);
        SpawnStar(pos, Mathf.Clamp(range * 0.35f, 1.2f, 5f), Mathf.Min(life, 0.14f));
    }

    public static void SpawnStar(Vector3 pos, float size, float life)
    {
        var go = new GameObject("ElemFlashStar");
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.05f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = Mathf.Max(0.04f, life);
        main.startSpeed = 0f;
        main.startSize = size;
        main.startRotation = Random.Range(-0.3f, 0.3f);
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
        var sh = ps.shape;
        sh.enabled = false;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.25f, 1.15f), new Keyframe(1f, 0.2f)));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = StarMat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
    }
}

/// <summary>稲妻 1 本（試作の LightningBolt と同じ動き）。</summary>
public sealed class ElementLightningBolt : MonoBehaviour
{
    LineRenderer[] _lrs;
    float[] _widths;
    float[] _alphaMul;
    Vector3 _a, _b;
    float _width, _life, _jitter, _t, _flashAt;
    ElementLightning.Style _style;
    bool _restrikeDone;
    readonly List<Vector3> _pts = new List<Vector3>();
    Gradient _grad = new Gradient();
    Color[] _tints;   // 色指定の稲妻だけ（null なら白 = 材質の色のまま）

    const float FlashTime = 0.05f;
    const float HoldUntil = 0.35f;

    /// <summary>形を描き直す速さ（コマ/秒）。0 で描き直さない。</summary>
    public float BoilFps;
    float _nextBoil;

    public void Init(Vector3 a, Vector3 b, float width, float life, float jitter, ElementLightning.Style style, int branches)
    {
        _a = a; _b = b; _width = width; _life = Mathf.Max(0.02f, life); _jitter = jitter; _style = style;

        if (style == ElementLightning.Style.Black)
        {
            _lrs = new[] { MakeLine(ElementLightning.YellowMat, 0), MakeLine(ElementLightning.BlackMat, 1) };
            _widths = new[] { width * 2f, width * 0.75f };
            _alphaMul = new[] { 0.6f, 1f };
        }
        else
        {
            float glowMul = style == ElementLightning.Style.Main ? 2.4f : 1.8f;
            float coreMul = style == ElementLightning.Style.Main ? 0.5f : 0.32f;
            _lrs = new[] { MakeLine(ElementLightning.YellowMat, 0), MakeLine(ElementLightning.CoreMat, 1) };
            _widths = new[] { width * glowMul, width * coreMul };
            _alphaMul = new[] { 1f, 1f };
        }

        // 2026-10-12「先っちょが途切れているのが安っぽい」: 先端は細く尖らせて消す（太いまま切れない）
        var taper = new AnimationCurve(
            new Keyframe(0f, Random.Range(0.3f, 0.45f)),
            new Keyframe(0.12f, 1f),
            new Keyframe(Random.Range(0.4f, 0.6f), Random.Range(0.85f, 1f)),
            new Keyframe(0.86f, 0.6f),
            new Keyframe(1f, 0.04f));
        foreach (LineRenderer lr in _lrs) lr.widthCurve = taper;
        ApplyOcclusionFade();

        Build();
        if (branches > 0 && _pts.Count > 3)
            for (int i = 0; i < branches; i++) SpawnBranch();
        Apply();
    }

    /// <summary>見やすさ A を使うか（体にまとう放電は使わない）。</summary>
    public bool FadeNearPlayer = true;

    /// <summary>見やすさ A: プレイヤーの手前で体に重なる稲妻は薄く（中点で判定）。</summary>
    void ApplyOcclusionFade()
    {
        if (!FadeNearPlayer) return;
        float f = ElementOcclusion.Fade((_a + _b) * 0.5f);
        for (int i = 0; i < _alphaMul.Length; i++) _alphaMul[i] *= f;
    }

    /// <summary>色指定の稲妻（白い材質を頂点色で染める）。</summary>
    public void InitTinted(Vector3 a, Vector3 b, float width, float life, float jitter, Color glow, Color core, int branches)
    {
        _a = a; _b = b; _width = width; _life = Mathf.Max(0.02f, life); _jitter = jitter; _style = ElementLightning.Style.Main;
        _lrs = new[] { MakeLine(ElementLightning.GlowWhiteMat, 0), MakeLine(ElementLightning.CoreWhiteMat, 1) };
        _widths = new[] { width * 2.6f, width * 0.45f };
        _alphaMul = new[] { glow.a, core.a };
        glow.a = 1f; core.a = 1f;
        _tints = new[] { glow, core };
        // 2026-10-12「先っちょが途切れているのが安っぽい」: 先端は細く尖らせて消す（太いまま切れない）
        var taper = new AnimationCurve(
            new Keyframe(0f, Random.Range(0.3f, 0.45f)),
            new Keyframe(0.12f, 1f),
            new Keyframe(Random.Range(0.4f, 0.6f), Random.Range(0.85f, 1f)),
            new Keyframe(0.86f, 0.6f),
            new Keyframe(1f, 0.04f));
        foreach (LineRenderer lr in _lrs) lr.widthCurve = taper;
        ApplyOcclusionFade();
        Build();
        if (branches > 0 && _pts.Count > 3)
            for (int i = 0; i < branches; i++) SpawnBranch();
        Apply();
    }

    LineRenderer MakeLine(Material mat, int order)
    {
        var go = new GameObject("Line" + order);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 0;
        lr.textureMode = LineTextureMode.Stretch;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sortingOrder = order;
        return lr;
    }

    void Build()
    {
        Angular(_a, _b, _jitter);
        for (int i = 0; i < _lrs.Length; i++)
        {
            _lrs[i].positionCount = _pts.Count;
            for (int p = 0; p < _pts.Count; p++) _lrs[i].SetPosition(p, _pts[p]);
        }
    }

    void Update()
    {
        _t += GameplayWorldPause.DeltaTime;   // ヒットストップ中も動かす
        if (_t >= _life) { Destroy(gameObject); return; }
        if (BoilFps > 0f && _t >= _nextBoil && _t < _life * 0.7f)
        {
            _nextBoil = _t + 1f / BoilFps;
            Build();
        }
        if (!_restrikeDone && _life > 0.18f && _t > _life * 0.22f)
        {
            _restrikeDone = true;
            if (Random.value < 0.4f) { Build(); _flashAt = _t; }
        }
        Apply();
    }

    void SpawnBranch()
    {
        int idx = Random.Range(1, _pts.Count - 1);
        Vector3 from = _pts[idx];
        Vector3 dir = (_pts[Mathf.Min(idx + 1, _pts.Count - 1)] - _pts[idx - 1]).normalized;
        Vector3 axis = Vector3.Cross(dir, Random.onUnitSphere);
        if (axis.sqrMagnitude < 0.001f) axis = Vector3.up;
        dir = Quaternion.AngleAxis(Random.Range(28f, 55f) * (Random.value < 0.5f ? -1f : 1f), axis.normalized) * dir;
        float remain = Vector3.Distance(from, _b);
        float len = Mathf.Max(0.3f, remain * Random.Range(0.25f, 0.45f));
        if (_tints != null)
        {
            ElementLightning.SpawnBoltTinted(from, from + dir * len, _width * 0.45f, _life * 0.75f, _jitter * 0.5f,
                ElementFx.WithAlpha(_tints[0], _alphaMul[0]), ElementFx.WithAlpha(_tints[1], _alphaMul[1]), 0, BoilFps, FadeNearPlayer);
            return;
        }
        var st = Random.value < 0.3f ? ElementLightning.Style.Black : ElementLightning.Style.Yellow;
        ElementLightning.SpawnBolt(from, from + dir * len, _width * 0.45f, _life * 0.75f, _jitter * 0.5f, st, 0);
    }

    /// <summary>角ばった稲妻：少ない回数だけ真ん中を大きく折る。</summary>
    void Angular(Vector3 from, Vector3 to, float jit)
    {
        _pts.Clear();
        _pts.Add(from); _pts.Add(to);
        float len = Vector3.Distance(from, to);
        int depth = Mathf.Clamp(Mathf.CeilToInt(Mathf.Log(Mathf.Max(len, 0.01f) / 0.35f, 2f)), 1, 5);
        float disp = Mathf.Max(jit * 0.8f, len * 0.13f);
        var tmp = new List<Vector3>(48);
        for (int d = 0; d < depth; d++)
        {
            tmp.Clear();
            for (int i = 0; i < _pts.Count - 1; i++)
            {
                Vector3 p0 = _pts[i], p1 = _pts[i + 1];
                Vector3 seg = p1 - p0;
                Vector3 side = Vector3.Cross(seg, Vector3.up);
                if (side.sqrMagnitude < 0.0001f) side = Vector3.Cross(seg, Vector3.right);
                side.Normalize();
                Vector3 up = Vector3.Cross(side, seg.normalized);
                float ang = Random.Range(0f, Mathf.PI * 2f);
                float amount = Random.Range(0.45f, 1f) * (Random.value < 0.5f ? -1f : 1f) * disp;
                tmp.Add(p0);
                tmp.Add(Vector3.Lerp(p0, p1, Random.Range(0.35f, 0.65f)) + (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * amount);
            }
            tmp.Add(_pts[_pts.Count - 1]);
            _pts.Clear(); _pts.AddRange(tmp);
            disp *= 0.5f;
        }
    }

    void Apply()
    {
        float u = _t / _life;
        float flash = _t - _flashAt < FlashTime ? 1.35f : 1f;
        float erode = Mathf.Clamp01((u - HoldUntil) / (1f - HoldUntil));
        float cut = 1f - erode;
        float wMul = flash * Mathf.Lerp(1f, 0.55f, erode);
        for (int i = 0; i < _lrs.Length; i++)
        {
            _lrs[i].widthMultiplier = _widths[i] * wMul;
            float baseA = _alphaMul[i] * (i == 0 ? (1f - erode * 0.7f) : 1f);
            // 根元は少し薄く入り、先端へ向かって長めにぼかして消す（ぶつ切りに見せない）。消えるときも先から柔らかく削れる
            float c1 = Mathf.Clamp(cut, 0.2f, 0.999f);
            float c0 = Mathf.Clamp(c1 - 0.25f, 0.1f, c1 - 0.001f);
            _grad.SetKeys(
                new[] { new GradientColorKey(_tints != null ? _tints[i] : Color.white, 0f), new GradientColorKey(_tints != null ? _tints[i] : Color.white, 1f) },
                new[] { new GradientAlphaKey(baseA * 0.5f, 0f), new GradientAlphaKey(baseA, 0.08f), new GradientAlphaKey(baseA, c0), new GradientAlphaKey(0f, c1), new GradientAlphaKey(0f, 1f) });
            _lrs[i].colorGradient = _grad;
        }
    }
}

/// <summary>地面を走るギザギザの雷の輪（試作の LightningRing）。</summary>
public sealed class ElementLightningRing : MonoBehaviour
{
    LineRenderer[] _lrs;
    float[] _widths;
    float _radius, _life, _t, _nextRegen;
    const int Segments = 56;
    readonly float[] _jag = new float[Segments];

    public void Init(float radius, float width, float life, ElementLightning.Style style)
    {
        _radius = radius; _life = Mathf.Max(0.05f, life);
        if (style == ElementLightning.Style.Black)
        {
            _lrs = new[] { MakeLine(ElementLightning.BlackMat, 0) };
            _widths = new[] { width * 1.6f };
        }
        else
        {
            _lrs = new[] { MakeLine(ElementLightning.YellowMat, 0), MakeLine(ElementLightning.CoreMat, 1) };
            _widths = new[] { width * 2.6f, width * 0.45f };
        }
        for (int i = 0; i < Segments; i++) _jag[i] = 1f;
        Regenerate(0f);
    }

    LineRenderer MakeLine(Material mat, int order)
    {
        var go = new GameObject("RingLine" + order);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = Segments;
        lr.textureMode = LineTextureMode.Stretch;
        lr.alignment = LineAlignment.TransformZ;
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sortingOrder = order;
        return lr;
    }

    void Update()
    {
        _t += GameplayWorldPause.DeltaTime;
        if (_t >= _life) { Destroy(gameObject); return; }
        if (Time.unscaledTime >= _nextRegen)
        {
            for (int i = 0; i < Segments; i++) _jag[i] = Random.Range(0.9f, 1.1f);
            _nextRegen = Time.unscaledTime + 0.04f;
        }
        Regenerate(_t / _life);
    }

    void Regenerate(float k)
    {
        float r = _radius * (1f - (1f - k) * (1f - k));
        Vector3 c = transform.position;
        float fade = 1f - k;
        var col = new Color(1f, 1f, 1f, fade);
        for (int li = 0; li < _lrs.Length; li++)
        {
            for (int i = 0; i < Segments; i++)
            {
                float ang = (float)i / Segments * Mathf.PI * 2f;
                float rr = r * _jag[i];
                _lrs[li].SetPosition(i, c + new Vector3(Mathf.Cos(ang) * rr, 0.05f, Mathf.Sin(ang) * rr));
            }
            _lrs[li].widthMultiplier = _widths[li] * fade;
            _lrs[li].startColor = col;
            _lrs[li].endColor = col;
        }
    }
}
