using System.Collections;
using UnityEngine;

/// <summary>
/// 開いた宝箱の口から噴き上がるレア度の色の光。
///
/// ■ ねらい
/// 中身が飛び出す<b>前</b>に色を見せる。金色が漏れた瞬間に「当たりだ」と分かってから
/// 中身が出るので、開ける手が止まらない（自分・2026-09-23）。
///
/// ■ 点光源だけでは光って見えなかった（自分の指摘・2026-09-24）
/// 最初は点光源 1 つだけだった。点光源は<b>周りを照らす</b>だけで、
/// それ自体は画面に映らない。明るい床が無ければ何も起きていないように見える。
/// そこで、自分で光る板（エミッシブ）と光の柱を足した。
/// これは画面に直接映り、HDR で 1.05（ブルームの閾値）を越える明るさにしてあるので
/// ブルームが拾って滲む。点光源は周囲を染める補助に回した。
///
/// <see cref="WorldChestBeacon"/> は「遠くから宝箱を見つける」ための光で、開けたら消える。
/// こちらは逆に、開けた瞬間だけ口で光る。役割が違うので別の部品にしてある。
/// </summary>
[DisallowMultipleComponent]
public sealed class ChestMouthGlow : MonoBehaviour
{
    [Header("点光源（周りを染める）")]
    [SerializeField, Min(0f)] float lightRange = 7f;
    [SerializeField, Min(0f)] float peakIntensity = 34f;

    [Header("光る板・柱（画面に映る本体）")]
    [Tooltip("口を覆う板の大きさ（m）。宝箱の内寸より少し小さめ。")]
    [SerializeField] Vector2 mouthSize = new Vector2(0.62f, 0.42f);

    [Tooltip("立ちのぼる光の柱の高さ（m）。")]
    [SerializeField, Min(0f)] float shaftHeight = 1.5f;

    [Tooltip("色をこの倍率まで持ち上げてブルームに乗せる。1.05 を越えると滲み始める。")]
    [SerializeField, Min(1f)] float hdrBoost = 7f;

    [Header("余韻")]
    [Tooltip("光りきったあと、この倍率まで落ち着く。")]
    [SerializeField, Range(0f, 1f)] float settleRatio = 0.45f;
    [SerializeField, Min(0f)] float settleSeconds = 2.2f;

    Light _light;
    ParticleSystem _burst;
    Renderer _mouthQuad;
    Renderer _shaft;
    MaterialPropertyBlock _mpb;

    static Material _sharedGlowMaterial;

    /// <summary>宝箱に光を付ける。既に付いていればそれを返す。</summary>
    public static ChestMouthGlow Attach(Transform chest, Vector3 localOffset)
    {
        if (chest == null)
            return null;

        ChestMouthGlow glow = chest.GetComponent<ChestMouthGlow>();
        if (glow == null)
            glow = chest.gameObject.AddComponent<ChestMouthGlow>();

        glow.Build(localOffset);
        return glow;
    }

    void Build(Vector3 localOffset)
    {
        if (_light == null)
        {
            var go = new GameObject("MouthGlow (runtime)");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localOffset;

            _light = go.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.range = lightRange;
            _light.intensity = 0f;
            _light.shadows = LightShadows.None;
            _light.renderMode = LightRenderMode.ForcePixel;
        }

        if (_mouthQuad == null)
            _mouthQuad = BuildQuad(_light.transform, "MouthGlowPlane (runtime)",
                new Vector3(0f, 0.02f, 0f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(mouthSize.x, mouthSize.y, 1f));

        if (_shaft == null)
            _shaft = BuildQuad(_light.transform, "MouthGlowShaft (runtime)",
                new Vector3(0f, shaftHeight * 0.5f, 0f), Quaternion.identity,
                new Vector3(mouthSize.x * 0.85f, shaftHeight, 1f));

        if (_burst == null)
            _burst = BuildBurst(_light.transform);
    }

    /// <summary>光る板を 1 枚作る。常にカメラの手前に出したいので影も当たり判定も持たせない。</summary>
    static Renderer BuildQuad(Transform parent, string name, Vector3 localPos, Quaternion localRot, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;

        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);

        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = scale;

        var renderer = go.GetComponent<Renderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sharedMaterial = ResolveGlowMaterial();
        renderer.enabled = false;   // 開くまでは出さない

        return renderer;
    }

    /// <summary>
    /// 加算合成で、裏からも見える光の材質。1 つ作って全宝箱で共有する。
    /// 柱は横から見ると板だと分かるが、加算＋ブルームで滲むので気にならない。
    /// </summary>
    static Material ResolveGlowMaterial()
    {
        if (_sharedGlowMaterial != null)
            return _sharedGlowMaterial;

        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) return null;

        var mat = new Material(sh) { name = "M_ChestMouthGlow (runtime)" };

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);       // Transparent
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 1f);           // Additive
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);             // 両面
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        // 縁がにじんだ丸。四角い板のまま出さないため。
        Texture2D dot = BuildSoftDotTexture();
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", dot);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", dot);

        _sharedGlowMaterial = mat;
        return mat;
    }

    static Texture2D _softDot;

    static Texture2D BuildSoftDotTexture()
    {
        if (_softDot != null) return _softDot;

        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "T_ChestMouthGlow (runtime)",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a;
                byte v = (byte)(a * 255f);
                px[y * size + x] = new Color32(255, 255, 255, v);
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        _softDot = tex;
        return tex;
    }

    static ParticleSystem BuildBurst(Transform parent)
    {
        var go = new GameObject("MouthGlowBurst (runtime)");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop();

        ParticleSystem.MainModule main = ps.main;
        main.duration = 1.4f;
        main.loop = false;
        main.startLifetime = 1.1f;
        main.startSpeed = 3.0f;
        main.startSize = 0.14f;
        main.gravityModifier = -0.06f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 140;

        ParticleSystem.EmissionModule em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 40, 3, 0.14f) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 20f;
        shape.radius = 0.2f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        Material mat = WorldChestBeacon.ResolveSharedParticleMaterial();
        if (mat != null) renderer.material = mat;

        return ps;
    }

    /// <summary>色を当てて光を立ち上げる。呼び出し側はこれを待ってから中身を出す。</summary>
    public IEnumerator CoRise(Color accent, float strength, float seconds)
    {
        if (_light == null)
            yield break;

        float mult = Mathf.Max(0.6f, strength);
        float peak = peakIntensity * mult;

        // 板と柱はこの色で光る。1 を大きく越えるのでブルームが拾う。
        Color hdr = accent * (hdrBoost * mult);
        hdr.a = 1f;

        _light.color = accent;
        _light.range = lightRange * Mathf.Lerp(1f, mult, 0.6f);

        if (_burst != null)
        {
            ParticleSystem.MainModule main = _burst.main;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(hdr.r, hdr.g, hdr.b, 1f),
                new Color(accent.r * 1.4f, accent.g * 1.3f, accent.b * 1.2f, 0.8f));
            _burst.Play();
        }

        if (_mouthQuad != null) _mouthQuad.enabled = true;
        if (_shaft != null) _shaft.enabled = true;

        if (seconds <= 0f)
        {
            ApplyGlow(hdr, 1f);
            _light.intensity = peak;
        }
        else
        {
            for (float e = 0f; e < seconds; e += Time.deltaTime)
            {
                // 立ち上がりは前半で一気に明るくする。二乗だと暗い時間が長すぎた。
                float k = Mathf.Clamp01(e / seconds);
                float curve = 1f - (1f - k) * (1f - k);

                _light.intensity = peak * curve;
                ApplyGlow(hdr, curve);
                yield return null;
            }

            _light.intensity = peak;
            ApplyGlow(hdr, 1f);
        }

        // 中身が出たあとは呼び出し側を待たせない。落ち着くのは裏で進める。
        StartCoroutine(CoSettle(peak, hdr));
    }

    /// <summary>板と柱の明るさを差し替える。マテリアルは共有なので MPB で個別に塗る。</summary>
    void ApplyGlow(Color hdr, float k)
    {
        _mpb ??= new MaterialPropertyBlock();

        Color c = hdr * k;
        c.a = 1f;

        ApplyGlowTo(_mouthQuad, c);
        ApplyGlowTo(_shaft, new Color(c.r, c.g, c.b, 1f) * 0.75f);
    }

    void ApplyGlowTo(Renderer target, Color c)
    {
        if (target == null) return;

        target.GetPropertyBlock(_mpb);
        _mpb.SetColor("_BaseColor", c);
        _mpb.SetColor("_Color", c);
        target.SetPropertyBlock(_mpb);
    }

    IEnumerator CoSettle(float peak, Color hdr)
    {
        float to = peak * settleRatio;

        for (float e = 0f; e < settleSeconds; e += Time.deltaTime)
        {
            if (_light == null)
                yield break;

            float k = e / settleSeconds;
            _light.intensity = Mathf.Lerp(peak, to, k);
            ApplyGlow(hdr, Mathf.Lerp(1f, settleRatio, k));
            yield return null;
        }

        if (_light == null)
            yield break;

        _light.intensity = to;
        ApplyGlow(hdr, settleRatio);
    }
}
