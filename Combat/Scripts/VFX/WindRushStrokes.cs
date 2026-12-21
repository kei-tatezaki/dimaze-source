using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 風の突進の「細い風の線」の層（2026-10-19）。
///
/// 前の見た目は、幅の揃った太い帯（紙の帯）が 2〜3 本回るだけで安っぽかった。
/// 質の高い風のエフェクト（Gale Wind Stylized VFX など）を並べて分かったこと:
///   ・太い帯ではなく、<b>両端が細く抜ける細い線がたくさん</b>（太さ・長さ・速さがばらばら）
///   ・線は白い芯からミントへ、尾に向かって消える
///   ・溜め: 外から体へ、らせんを描きながら締まっていく（速くなる）
///   ・突進: 体のまわりをらせんで回る線＋後ろへ流れて残る長い線（スピード線）
///   ・発進: 外へ弾ける線
/// 線は TrailRenderer の頭を動かして描く（尾が自然に細く消える）。
/// WindRushFx から呼ばれる。外せば前の見た目に戻る。
/// </summary>
public sealed class WindRushStrokes : MonoBehaviour
{
    static Material s_mat;
    static Material s_softMat;
    static Texture2D s_softTex;

    /// <summary>ふちが柔らかく消える丸（霧・砂ぼこり・光の殻に使う）。コードで作る。</summary>
    static Material SoftMat()
    {
        if (s_softMat != null) return s_softMat;
        const int N = 64;
        s_softTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WindSoft" };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                px[y * N + x] = new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
            }
        s_softTex.SetPixels(px);
        s_softTex.Apply();
        Shader sh = Shader.Find("Sprites/Default");
        s_softMat = new Material(sh) { name = "M_WindSoft (runtime)", mainTexture = s_softTex };
        return s_softMat;
    }

    [Tooltip("体を包む柔らかい風の光（殻）と、突進中の砂ぼこり。")]
    public static bool UseShellAndDust = true;
    Transform _shell;
    MeshRenderer _shellRenderer;
    MaterialPropertyBlock _shellMpb;
    float _shellAlpha;
    ParticleSystem _dust;

    sealed class Stroke
    {
        public Transform head;
        public TrailRenderer trail;
        public Vector3 axis;      // 回る面の法線（溜め）／進む向きまわりの位相（突進）
        public float phase;
        public float speed;
        public float radius;
        public float height;
        public float width;
        public float time;
        public Vector3 offset;    // スピード線の位置（進む向きに対する横・縦）
        public Vector3 vel;       // 弾ける線
        public float life;
    }

    readonly List<Stroke> _gather = new();
    readonly List<Stroke> _dash = new();
    readonly List<Stroke> _speed = new();
    readonly List<Stroke> _burst = new();

    float _bodyRadius = 0.8f, _centerHeight = 0.7f;
    bool _gathering, _dashing;
    float _gather01;
    Vector3 _dir = Vector3.forward;
    Transform _root;
    bool _rootMade;

    static readonly Color Core = new(1f, 1f, 1f, 1f);
    static readonly Color Mint = new(0.45f, 1f, 0.8f, 1f);

    RushElement _element = RushElement.Wind;

    /// <summary>
    /// 属性（2026-10-22）。風以外は線・殻・火花・バリアの色を炎・水に塗り替える（形・動きは同じ）。
    /// 変えると作り置きの線などを作り直す。
    /// </summary>
    public RushElement element
    {
        get => _element;
        set
        {
            if (value == _element) return;
            _element = value;
            if (_root != null) Destroy(_root.gameObject);
            _root = null;
            _rootMade = true;
            HealIfRootLost();
        }
    }

    Color Tint(Color c) => RushPalette.Recolor(c, _element);

    static Material s_fireBubble;
    /// <summary>炎の突進の泡（2026-10-22 本人「炎もそんな感じのを」）: 体を包む球を炎の膜（DIMAZE/FireShell）にし、炎が後ろへ流れる。</summary>
    static Material FireBubbleMat()
    {
        if (s_fireBubble != null) return s_fireBubble;
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || cat.fireShellMaterial == null) return null;
        s_fireBubble = new Material(cat.fireShellMaterial) { name = "FireRushBubble (runtime)", hideFlags = HideFlags.DontSave };
        s_fireBubble.SetFloat("_UseUVHeight", 0f);
        s_fireBubble.SetVector("_FlowAxis", new Vector4(0f, -1f, 0f, 0f));   // 球の上 = 進む向き。炎は後ろへ流れる
        s_fireBubble.SetFloat("_Cull", 2f);
        s_fireBubble.SetFloat("_NoiseScale", 3.6f);
        s_fireBubble.SetFloat("_FlowSpeed", 3.0f);
        s_fireBubble.SetFloat("_Burn", 0.3f);   // 中が見えるよう、炎は縁寄りに
        return s_fireBubble;
    }

    static Material s_waterBubble;
    /// <summary>
    /// 水のジェット突進の泡（2026-10-22 本人「水の鎧の見た目を突進にもつけて」）。
    /// 風のバリアの球を、水の鎧と同じ水の膜（DIMAZE/WaterShell）にする: 中の体が波でゆがんで透け、水が後ろへ流れ、光の網が走る。
    /// </summary>
    static Material WaterBubbleMat()
    {
        if (s_waterBubble != null) return s_waterBubble;
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || cat.armorWaterShellMaterial == null) return null;
        s_waterBubble = new Material(cat.armorWaterShellMaterial) { name = "WaterRushBubble (runtime)", hideFlags = HideFlags.DontSave };
        s_waterBubble.SetFloat("_Inflate", 0f);
        s_waterBubble.SetFloat("_FlowSpeed", 1.6f);
        s_waterBubble.SetFloat("_NoiseScale", 4.5f);
        s_waterBubble.SetFloat("_Opacity", 0.42f);
        s_waterBubble.SetFloat("_Refraction", 0.045f);
        return s_waterBubble;
    }

    static Texture2D s_acrossWhite;
    /// <summary>AcrossTex の白い版（色は材質側で付ける。炎・水用）。</summary>
    static Texture2D AcrossTexWhite()
    {
        if (s_acrossWhite != null) return s_acrossWhite;
        const int W = 4, H = 64;
        s_acrossWhite = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RushAcrossWhite" };
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = (y + 0.5f) / H * 2f - 1f;
            float a = Mathf.Clamp01(Mathf.Exp(-v * v * 26f) + Mathf.Exp(-v * v * 4.5f) * 0.55f);
            for (int x = 0; x < W; x++) px[y * W + x] = new Color(1f, 1f, 1f, a);
        }
        s_acrossWhite.SetPixels(px);
        s_acrossWhite.Apply();
        return s_acrossWhite;
    }

    public static WindRushStrokes For(Transform host, float bodyRadius, float centerHeight)
    {
        if (host == null) return null;
        var s = host.GetComponent<WindRushStrokes>();
        if (s == null) s = host.gameObject.AddComponent<WindRushStrokes>();
        s._bodyRadius = Mathf.Max(0.2f, bodyRadius);
        s._centerHeight = centerHeight;
        s._isPlayer = host.CompareTag("Player") || host.root.CompareTag("Player");
        return s;
    }

    /// <summary>
    /// 線の材質。2026-10-19 本人「質感が紙すぎない？もっと魔力っぽく」:
    /// 前は不透明に近い塗り（Sprites/Default）で、紙の帯に見えた。
    /// 参考の風（Gale Wind など）は<b>加算で光る線</b>で、幅の中心が白く明るく、ふちがぼけて消える。
    /// → 加算（One One）＋幅方向に柔らかく抜けるテクスチャ＋HDR の色（ブルームでにじむ）。
    /// </summary>
    static Material Mat()
    {
        if (s_mat != null) return s_mat;
        s_mat = MakeAdditive("M_WindStrokeTrail (runtime)", AcrossTex(), new Color(0.75f, 1.6f, 1.35f, 1f) * 1.6f);
        return s_mat;
    }

    static Texture2D s_acrossTex;
    /// <summary>幅方向（V）に芯が明るく、ふちへ柔らかく消える帯のテクスチャ。</summary>
    static Texture2D AcrossTex()
    {
        if (s_acrossTex != null) return s_acrossTex;
        const int W = 4, H = 64;
        s_acrossTex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WindAcross" };
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = (y + 0.5f) / H * 2f - 1f;
            float core = Mathf.Exp(-v * v * 26f);           // 白い芯
            float halo = Mathf.Exp(-v * v * 4.5f) * 0.55f;   // 外のにじみ
            float a = Mathf.Clamp01(core + halo);
            Color c = Color.Lerp(new Color(0.6f, 1f, 0.85f), Color.white, core);
            for (int x = 0; x < W; x++) px[y * W + x] = new Color(c.r, c.g, c.b, a);
        }
        s_acrossTex.SetPixels(px);
        s_acrossTex.Apply();
        return s_acrossTex;
    }

    static Material MakeAdditive(string name, Texture tex, Color baseColor)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Material m;
        if (sh != null)
        {
            m = new Material(sh) { name = name };
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 2f); // Additive
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", baseColor);
        }
        else
        {
            m = new Material(Shader.Find("Sprites/Default")) { name = name, mainTexture = tex };
        }
        return m;
    }

    static Material s_sparkMat;
    static Material SparkMat()
    {
        if (s_sparkMat != null) return s_sparkMat;
        SoftMat();
        s_sparkMat = MakeAdditive("M_WindSpark (runtime)", s_softTex, new Color(1.2f, 2.2f, 1.8f, 1f));
        return s_sparkMat;
    }

    static Material s_shellMat;
    static Material ShellMat()
    {
        if (s_shellMat != null) return s_shellMat;
        SoftMat();
        s_shellMat = MakeAdditive("M_WindShell (runtime)", s_softTex, new Color(0.5f, 1.3f, 1.05f, 1f));
        return s_shellMat;
    }
    ParticleSystem _sparks;

    [Tooltip("風のバリア: 体を包む光る球。表面を風の筋が前から後ろへ流れる（2026-10-19 本人「風のバリアとかつければそれっぽいじゃないか？」）。")]
    public static bool UseBarrier = true;
    static Material s_barrierMat;
    static Mesh s_sphereMesh;
    Transform _barrier;
    MeshRenderer _barrierRenderer;
    MaterialPropertyBlock _barrierMpb;
    float _barrierAlpha, _barrierPunch, _barrierForm;
    [Tooltip("バリアがだんだんできる（2026-10-20）。OFF で前のまま（いきなり出る）。")]
    public static bool BarrierFormGradually = true;
    [Tooltip("溜めずに突進したときに、突進の始めでできあがるまでの秒数。")]
    public static float BarrierFormSecondsOnDash = 0.2f;
    [Tooltip("突進が終わってから崩れて消えるまでの秒数。")]
    public static float BarrierUnformSeconds = 0.35f;
    [Tooltip("できはじめの大きさ（体の大きさに対する倍率）。できあがると 1 倍まで締まる。")]
    public static float BarrierFormStartScale = 1.45f;
    [Tooltip("プレイヤーの突風突進のバリアの濃さ（敵は 1）。カメラのすぐ前に来るので薄め。")]
    public static float PlayerBarrierAlpha = 0.45f;
    [Tooltip("プレイヤーの突風突進のバリアの大きさの倍率。")]
    public static float PlayerBarrierSize = 0.85f;
    bool _isPlayer;

    /// <summary>
    /// 線・殻・粒・バリアを入れている入れ物（WindStrokes）が消えていたら、持っている参照を全部捨てる（2026-10-20）。
    /// 入れ物は持ち主の子にしていない（尾をワールドに残すため）ので、階を移るとシーンごと消える。
    /// プレイヤーは階をまたいで残るので、消えた物体に触ってエラー → 突風突進の後片付けが走らず動けなくなっていた。
    /// </summary>
    void HealIfRootLost()
    {
        if (!_rootMade || _root != null) return;
        _rootMade = false;
        _gather.Clear(); _dash.Clear(); _speed.Clear(); _burst.Clear();
        _shell = null; _shellRenderer = null; _dust = null; _sparks = null;
        _barrier = null; _barrierRenderer = null; _barrierAlpha = 0f; _barrierForm = 0f;
    }

    Transform Root()
    {
        HealIfRootLost();
        if (_root == null)
        {
            _root = new GameObject("WindStrokes").transform;
            _rootMade = true;
            // 尾はワールドに残したいので、持ち主の子にはしない
            _root.SetParent(null, false);
        }
        return _root;
    }

    Stroke Make(float width, float time, float hdr)
    {
        var go = new GameObject("Stroke");
        go.transform.SetParent(Root(), false);
        var tr = go.AddComponent<TrailRenderer>();
        tr.sharedMaterial = _element == RushElement.Wind && !RushPalette.GrassGreen ? Mat() : RushPalette.Variant(Mat(), _element, AcrossTexWhite());
        tr.time = time;
        tr.minVertexDistance = 0.03f;
        tr.numCapVertices = 0;
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;
        tr.alignment = LineAlignment.View;
        tr.textureMode = LineTextureMode.Stretch;
        // 頭は細く、すぐ太り、尾へ細く抜ける（筆で一息に引いた線）
        tr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.25f), new Keyframe(0.12f, 1f), new Keyframe(1f, 0f));
        tr.widthMultiplier = width;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Tint(Core) * hdr, 0f), new GradientColorKey(Tint(Mint) * hdr, 0.35f), new GradientColorKey(Tint(Mint), 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = g;
        tr.emitting = false;
        return new Stroke { head = go.transform, trail = tr, width = width, time = time };
    }

    static void Teleport(Stroke s, Vector3 p)
    {
        s.trail.emitting = false;
        s.head.position = p;
        s.trail.Clear();
    }

    Vector3 Center => transform.position + Vector3.up * _centerHeight;
    float K => _bodyRadius / 0.8f;

    // ------------------------------------------------------------ 溜め

    void EnsureBarrier()
    {
        if (!UseBarrier || _barrier != null) return;
        // 風は主役の層（WindRushHeroFx の鞘）に替えた。球は炎・水だけ（2026-10-28 シャボン玉に見えたため）
        // 2026-10-28 夜: 炎・氷も主役の層（属性の色の鞘）にしたので、球は出さない
        if (WindRushHeroFx.Enabled) return;
        if (s_barrierMat == null) s_barrierMat = Resources.Load<Material>("WindRush/M_WindBarrier");
        if (s_barrierMat == null) return;
        if (s_sphereMesh == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            s_sphereMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
        }
        var go = new GameObject("WindBarrier");
        go.transform.SetParent(Root(), false);
        go.AddComponent<MeshFilter>().sharedMesh = s_sphereMesh;
        _barrierRenderer = go.AddComponent<MeshRenderer>();
        _barrierRenderer.sharedMaterial = _element == RushElement.Ice && WaterBubbleMat() != null
            ? WaterBubbleMat()
            : _element == RushElement.Fire && FireBubbleMat() != null
                ? FireBubbleMat()
                : RushPalette.Variant(s_barrierMat, _element);
        _barrierRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _barrierRenderer.receiveShadows = false;
        _barrierRenderer.enabled = false;
        _barrierMpb = new MaterialPropertyBlock();
        _barrier = go.transform;
    }

    void TickBarrier(float dt)
    {
        if (_barrier == null) return;
        float target = _gathering ? Mathf.Lerp(0.05f, 0.45f, _gather01 * _gather01) : (_dashing ? 1f : 0f);
        if (!BarrierFormGradually)
        {
            _barrierAlpha = Mathf.MoveTowards(_barrierAlpha, target, dt / (_dashing ? 0.06f : 0.18f));
            _barrierForm = _barrierAlpha > 0.003f ? 1f : 0f;
        }
        else
        {
            // できあがり: 溜めでは溜まり具合に合わせて、溜めずに突進したら短くでき、終わったら崩れて消える
            float formTarget = _gathering ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.85f, _gather01)) : (_dashing ? 1f : 0f);
            float formSec = _gathering ? 0.1f : (_dashing ? BarrierFormSecondsOnDash : BarrierUnformSeconds);
            _barrierForm = Mathf.MoveTowards(_barrierForm, formTarget, dt / Mathf.Max(0.01f, formSec));
            // 濃さは消えるときは残す（崩れていく様子を見せる）。上がるときはなめらかに
            if (target > 0f || _barrierForm <= 0.001f)
                _barrierAlpha = Mathf.MoveTowards(_barrierAlpha, target, dt / (_dashing ? Mathf.Max(0.06f, BarrierFormSecondsOnDash) : 0.18f));
            if (_barrierForm <= 0.001f && !_gathering && !_dashing) _barrierAlpha = 0f;
        }
        _barrierPunch = Mathf.MoveTowards(_barrierPunch, 0f, dt / 0.25f);
        bool on = _barrierAlpha > 0.003f && _barrierForm > 0.001f;
        if (_barrierRenderer.enabled != on) _barrierRenderer.enabled = on;
        if (!on) return;
        _barrier.position = Center;
        _barrier.rotation = Quaternion.FromToRotation(Vector3.up, _dir);
        float pulse = 1f + 0.04f * Mathf.Sin(Time.time * 22f) + 0.25f * _barrierPunch * _barrierPunch;
        float d = _bodyRadius * 2.7f * pulse * (_isPlayer ? PlayerBarrierSize : 1f);
        if (BarrierFormGradually)
        {
            float f = _barrierForm;
            d *= Mathf.Lerp(BarrierFormStartScale, 1f, 1f - (1f - f) * (1f - f));
        }
        // 突進中は進む向きに少し伸ばす（風を切る形）
        float stretch = _dashing ? 1.18f : 1f;
        _barrier.localScale = new Vector3(d, d * stretch, d);
        _barrierMpb.SetFloat("_Alpha", _barrierAlpha * (_isPlayer ? PlayerBarrierAlpha : 1f));
        _barrierMpb.SetFloat("_Form", _barrierForm);
        // 水の泡（WaterShell）は _Intensity で出方を決める。プレイヤーは少し薄く（自分の姿が見えるように）
        _barrierMpb.SetFloat("_Intensity", Mathf.Clamp01(_barrierAlpha * _barrierForm) * (_isPlayer ? 0.75f : 1f));
        _barrierRenderer.SetPropertyBlock(_barrierMpb);
    }

    void EnsureShellAndDust()
    {
        EnsureBarrier();
        if (!UseShellAndDust || _shell != null) return;
        var go = new GameObject("WindShell");
        go.transform.SetParent(Root(), false);
        go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        _shellRenderer = go.AddComponent<MeshRenderer>();
        _shellRenderer.sharedMaterial = RushPalette.Variant(ShellMat(), _element);
        _shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _shellRenderer.receiveShadows = false;
        _shellMpb = new MaterialPropertyBlock();
        _shell = go.transform;

        var dgo = new GameObject("WindDust");
        dgo.transform.SetParent(Root(), false);
        _dust = dgo.AddComponent<ParticleSystem>();
        _dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = _dust.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.35f * K, 0.7f * K);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.72f, 0.68f, 0.6f, 0.32f), new Color(0.6f, 0.62f, 0.58f, 0.22f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;
        main.playOnAwake = false;
        var shape = _dust.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = _bodyRadius * 0.8f;
        shape.rotation = new Vector3(90f, 0f, 0f);
        var sol = _dust.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.8f)));
        var col = _dust.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var em = _dust.emission;
        em.rateOverTime = 0f;
        em.rateOverDistance = 9f;
        var pr = dgo.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = SoftMat();
        pr.renderMode = ParticleSystemRenderMode.Billboard;

        // 魔力の粒: 体のまわりで瞬く小さな光（溜め・突進）
        var sgo = new GameObject("WindSparks");
        sgo.transform.SetParent(Root(), false);
        _sparks = sgo.AddComponent<ParticleSystem>();
        _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var sm = _sparks.main;
        sm.loop = true;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.2f);
        sm.startSize = new ParticleSystem.MinMaxCurve(0.04f * K, 0.11f * K);
        sm.simulationSpace = ParticleSystemSimulationSpace.World;
        sm.maxParticles = 120;
        sm.playOnAwake = false;
        var ss = _sparks.shape;
        ss.shapeType = ParticleSystemShapeType.Sphere;
        ss.radius = _bodyRadius * 1.3f;
        var sc = _sparks.colorOverLifetime;
        sc.enabled = true;
        var sg = new Gradient();
        sg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Tint(new Color(0.5f, 1f, 0.8f)), 1f) },
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
        sc.color = sg;
        var sem = _sparks.emission;
        sem.rateOverTime = 30f;
        var spr = sgo.GetComponent<ParticleSystemRenderer>();
        spr.sharedMaterial = RushPalette.Variant(SparkMat(), _element);
        spr.renderMode = ParticleSystemRenderMode.Billboard;
    }

    public void BeginGather(Vector3 dir)
    {
        HealIfRootLost();
        EnsureShellAndDust();
        if (_sparks != null) { _sparks.Clear(true); _sparks.Play(true); }
        _dir = Flat(dir);
        _gathering = true;
        _gather01 = 0f;
        _hasAnchor = false;
        if (_gather.Count == 0)
        {
            // 風は竜巻の帯が主役なので、吸い込まれる線は脇役として少なく（2026-10-28）
            int gatherCount = WindRushHeroFx.Enabled ? 6 : 14;
            for (int i = 0; i < gatherCount; i++)
            {
                var s = Make(Random.Range(0.03f, 0.085f) * K, Random.Range(0.12f, 0.24f), Random.Range(1.6f, 2.4f));
                s.axis = Quaternion.Euler(Random.Range(-55f, 55f), Random.Range(0f, 360f), Random.Range(-55f, 55f)) * Vector3.up;
                s.speed = Random.Range(0.8f, 1.25f) * (Random.value < 0.8f ? 1f : -1f);
                s.radius = Random.Range(0.85f, 1.25f);
                s.height = Random.Range(-0.35f, 0.45f);
                _gather.Add(s);
            }
        }
        foreach (var s in _gather)
        {
            s.phase = Random.Range(0f, 360f);
            Teleport(s, GatherPos(s, 0f));
            s.head.gameObject.SetActive(true);
            s.trail.emitting = true;
        }
    }

    // 魔法陣に溜める（2026-10-28）: 置き場所があれば、吸い込まれる線は体ではなく魔法陣のまわりを締まっていく
    bool _hasAnchor;
    Vector3 _anchorC, _anchorN = Vector3.forward;
    float _anchorR = 1f;
    public void SetGatherAnchor(Vector3 center, Vector3 normal, float radius)
    {
        bool first = !_hasAnchor;
        _hasAnchor = true; _anchorC = center; _anchorN = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.forward; _anchorR = Mathf.Max(0.2f, radius);
        // 体のまわりから陣のまわりへ移るとき、線が長く引かれないよう、その場へ飛ばす
        if (first && _gathering)
            foreach (var s in _gather) { Teleport(s, GatherPos(s, _gather01)); s.trail.emitting = true; }
    }
    public void ClearGatherAnchor() => _hasAnchor = false;

    Vector3 GatherPos(Stroke s, float g)
    {
        if (_hasAnchor)
        {
            // 陣の面の中を回りながら外（2.8 倍）から縁（1.0 倍）へ締まる。前後のずれも溜まるほど無くなる
            Vector3 n = _anchorN;
            Vector3 u1 = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 u2 = Vector3.Cross(n, u1);
            float rr = _anchorR * Mathf.Lerp(2.8f, 1.0f, g * g) * Mathf.Lerp(s.radius, 1f, g);
            float a2 = s.phase * Mathf.Deg2Rad;
            return _anchorC + n * (s.height * _anchorR * (1f - g)) + (u1 * Mathf.Cos(a2) + u2 * Mathf.Sin(a2)) * rr;
        }
        // 外から締まる（2.6 → 1.15 倍）
        float r = _bodyRadius * Mathf.Lerp(2.6f, 1.15f, g * g) * s.radius;
        Vector3 a = s.axis;
        Vector3 t1 = Vector3.Cross(a, Mathf.Abs(a.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
        Vector3 t2 = Vector3.Cross(a, t1);
        float ang = s.phase * Mathf.Deg2Rad;
        return Center + Vector3.up * (s.height * _bodyRadius * Mathf.Lerp(1.2f, 0.7f, g)) + (t1 * Mathf.Cos(ang) + t2 * Mathf.Sin(ang)) * r;
    }

    public void TickGather(float t01, Vector3 dir)
    {
        _gather01 = Mathf.Clamp01(t01);
        _dir = Flat(dir);
    }

    public void CancelGather()
    {
        HealIfRootLost();
        _gathering = false;
        foreach (var s in _gather) s.trail.emitting = false;
    }

    // ------------------------------------------------------------ 発進

    public void Launch(Vector3 dir)
    {
        HealIfRootLost();
        _dir = Flat(dir);
        CancelGather();
        _barrierPunch = 1f;
        // 外へ弾ける線: 体から後ろ・横へ放射状
        if (_burst.Count == 0)
            for (int i = 0; i < 14; i++)
                _burst.Add(Make(Random.Range(0.025f, 0.06f) * K, Random.Range(0.08f, 0.14f), 1.8f));
        Vector3 right = Vector3.Cross(Vector3.up, _dir);
        foreach (var s in _burst)
        {
            Vector3 d = (-_dir * Random.Range(0.4f, 1.2f) + right * Random.Range(-1f, 1f) + Vector3.up * Random.Range(-0.3f, 0.8f)).normalized;
            Teleport(s, Center + d * _bodyRadius * 0.6f);
            s.vel = d * Random.Range(14f, 22f) * K;
            s.life = Random.Range(0.1f, 0.16f);
            s.head.gameObject.SetActive(true);
            s.trail.emitting = true;
        }
    }

    // ------------------------------------------------------------ 突進

    public void BeginDash(Vector3 dir)
    {
        HealIfRootLost();
        EnsureShellAndDust();
        if (_dust != null) { _dust.Clear(true); _dust.Play(true); }
        _dir = Flat(dir);
        _dashing = true;
        if (_dash.Count == 0)
        {
            for (int i = 0; i < 8; i++)
            {
                var s = Make(Random.Range(0.035f, 0.08f) * K, Random.Range(0.12f, 0.2f), Random.Range(1.6f, 2.4f));
                s.speed = Random.Range(650f, 1100f) * (i % 3 == 0 ? -1f : 1f);
                s.radius = Random.Range(0.85f, 1.35f);
                s.height = Random.Range(-0.6f, 0.6f);
                _dash.Add(s);
            }
            for (int i = 0; i < 7; i++)
            {
                var s = Make(Random.Range(0.025f, 0.06f) * K, Random.Range(0.22f, 0.34f), 1.6f);
                float a = Random.Range(0f, Mathf.PI * 2f);
                float r = Random.Range(0.5f, 1.7f);
                s.offset = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.7f + 0.1f, Random.Range(-1.2f, 0.2f));
                _speed.Add(s);
            }
        }
        foreach (var s in _dash) { s.phase = Random.Range(0f, 360f); Teleport(s, DashPos(s)); s.head.gameObject.SetActive(true); s.trail.emitting = true; }
        foreach (var s in _speed) { Teleport(s, SpeedPos(s)); s.head.gameObject.SetActive(true); s.trail.emitting = true; }
    }

    Vector3 DashPos(Stroke s)
    {
        Quaternion q = Quaternion.LookRotation(_dir, Vector3.up);
        float ang = s.phase * Mathf.Deg2Rad;
        Vector3 local = new Vector3(Mathf.Cos(ang) * s.radius, Mathf.Sin(ang) * s.radius * 0.85f, s.height * 0.6f) * _bodyRadius;
        return Center + q * local;
    }

    Vector3 SpeedPos(Stroke s)
    {
        Quaternion q = Quaternion.LookRotation(_dir, Vector3.up);
        return Center + q * (s.offset * _bodyRadius);
    }

    public void TickDash(Vector3 dir) => _dir = Flat(dir);

    public void EndDash()
    {
        HealIfRootLost();
        _dashing = false;
        foreach (var s in _dash) s.trail.emitting = false;
        foreach (var s in _speed) s.trail.emitting = false;
        if (_dust != null) _dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (_sparks != null) _sparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    public void StopAll()
    {
        HealIfRootLost();
        CancelGather();
        EndDash();
        foreach (var s in _burst) s.trail.emitting = false;
    }

    // ------------------------------------------------------------ 毎フレーム

    void LateUpdate()
    {
        HealIfRootLost();
        float dt = Time.deltaTime;
        if (_gathering)
        {
            float g = _gather01;
            float spin = Mathf.Lerp(380f, 1500f, g * g);
            foreach (var s in _gather)
            {
                s.phase += spin * s.speed * dt;
                s.head.position = GatherPos(s, g);
            }
        }
        if (_dashing)
        {
            foreach (var s in _dash)
            {
                s.phase += s.speed * dt;
                s.head.position = DashPos(s);
            }
            foreach (var s in _speed)
                s.head.position = SpeedPos(s);
        }
        TickShell(dt);
        TickBarrier(dt);

        foreach (var s in _burst)
        {
            if (!s.trail.emitting) continue;
            s.life -= dt;
            s.head.position += s.vel * dt;
            s.vel *= Mathf.Exp(-dt * 9f);
            if (s.life <= 0f) s.trail.emitting = false;
        }
    }

    void TickShell(float dt)
    {
        if (_shell == null) return;
        // 溜めで育ち（0→0.32）、突進中は少し強く（0.4）、終わると 0.15 秒で消える
        float target = _gathering ? Mathf.Lerp(0.08f, 0.32f, _gather01) : (_dashing ? 0.4f : 0f);
        // 風は主役の層があるので、ぼやけた光の殻は出さない（2026-10-28）
        if (WindRushHeroFx.Enabled) target = 0f;
        _shellAlpha = Mathf.MoveTowards(_shellAlpha, target, dt / 0.15f);
        bool on = _shellAlpha > 0.003f;
        if (_shellRenderer.enabled != on) _shellRenderer.enabled = on;
        if (!on) return;
        Camera cam = Camera.main;
        _shell.position = Center;
        if (cam != null) _shell.rotation = Quaternion.LookRotation(_shell.position - cam.transform.position, Vector3.up);
        float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 18f);
        float size = _bodyRadius * (_gathering ? Mathf.Lerp(3.4f, 2.6f, _gather01) : 2.9f) * pulse;
        _shell.localScale = new Vector3(size, size, 1f);
        if (_dust != null) _dust.transform.position = transform.position + Vector3.up * 0.1f;
        if (_sparks != null)
        {
            _sparks.transform.position = Center;
            var em = _sparks.emission;
            em.rateOverTime = _gathering ? Mathf.Lerp(15f, 70f, _gather01) : (_dashing ? 60f : 0f);
        }
        _shellMpb.SetColor("_BaseColor", Tint(new Color(0.5f, 1.3f, 1.05f, _shellAlpha)));
        _shellMpb.SetColor("_Color", Tint(new Color(0.55f, 1f, 0.85f, _shellAlpha)));
        _shellRenderer.SetPropertyBlock(_shellMpb);
    }

    /// <summary>当たった瞬間に、当たった点から細い風の線を外へ弾けさせる（PlayImpact から）。</summary>
    public static void Burst(Vector3 point, Vector3 dir, float size, int count = 16, RushElement element = RushElement.Wind)
    {
        var host = new GameObject("WindStrokeBurst");
        host.transform.position = point;
        var s = host.AddComponent<WindRushStrokes>();
        s._element = element;
        s._bodyRadius = Mathf.Max(0.2f, size);
        s._centerHeight = 0f;
        s.BurstAround(point, dir, count);
        Destroy(host, 0.8f);
    }

    void BurstAround(Vector3 point, Vector3 dir, int count)
    {
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
        for (int i = 0; i < count; i++)
        {
            var s = Make(Random.Range(0.03f, 0.07f) * K, Random.Range(0.07f, 0.13f), 2f);
            Vector3 d = (dir * Random.Range(0.3f, 1.2f) + Random.insideUnitSphere * 1.1f).normalized;
            Teleport(s, point + d * _bodyRadius * 0.2f);
            s.vel = d * Random.Range(12f, 20f) * K;
            s.life = Random.Range(0.08f, 0.14f);
            s.head.gameObject.SetActive(true);
            s.trail.emitting = true;
            _burst.Add(s);
        }
    }

    void OnDisable() => StopAll();

    void OnDestroy()
    {
        if (_root != null) Destroy(_root.gameObject);
    }

    static Vector3 Flat(Vector3 d)
    {
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }
}
