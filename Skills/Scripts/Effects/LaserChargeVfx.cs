using UnityEngine;

/// <summary>
/// レーザーの「溜め」の見た目。敵（眼光弾）とプレイヤー（奪った眼光レーザー）の両方で使う。
///
/// 撃ち手は <see cref="IChargeProgressVfx"/> で 0〜1 の進行度だけ渡す（WizardFireBoltAttack / PlayerSkillChargeCastView）。
/// 位置と向き（ローカル +Z が撃つ方向）は撃ち手が合わせる。大きさ・色・光はここが全部決める。
///
/// 絵の組み立て:
/// 1. 吸い込み ―― 周りの光の粒が中心へ吸われていく。溜めるほど数が増えて速くなる
/// 2. 核       ―― 中心の光。溜めるほど大きく明るくなり、細かく脈打つ
/// 3. 輪       ―― 撃つ方向に垂直な輪が 2 本、回りながら縮む（照準が絞られていく）
/// 4. 放電     ―― 外から核へ走るギザギザの稲妻。溜めの後半ほど頻繁に走る
/// 5. 満タン   ―― 進行度 1 に達した瞬間に一度だけ強く光る（撃てる合図）
/// 6. 発射     ―― 溜め切ったまま消える（＝撃った）ときに、閃光と衝撃波の輪を残す
/// </summary>
[DisallowMultipleComponent]
public sealed class LaserChargeVfx : MonoBehaviour, IChargeProgressVfx
{
    [Header("素材")]
    [SerializeField] Material beamMaterial;
    [SerializeField] Material flareMaterial;

    [Header("色")]
    [SerializeField] Color coreColor = new(1f, 0.96f, 0.92f, 1f);
    [SerializeField] Color innerColor = new(1f, 0.55f, 0.3f, 1f);
    [SerializeField] Color glowColor = new(1f, 0.16f, 0.1f, 1f);

    [Header("大きさ")]
    [Tooltip("全体の大きさの倍率。プレイヤーの手元（カメラの近く）では小さめにする。")]
    [SerializeField, Min(0.05f)] float sizeScale = 1f;
    [SerializeField, Min(0.01f)] float coreMaxSize = 1.1f;
    [SerializeField, Min(0.05f)] float gatherRadius = 1.4f;
    [SerializeField, Min(0.05f)] float ringStartRadius = 1.1f;
    [SerializeField, Min(0.01f)] float ringEndRadius = 0.35f;
    [Tooltip("発光全体の倍率。手元で白飛びするときに下げる。")]
    [SerializeField, Range(0.1f, 2f)] float glowScale = 1f;
    [Tooltip("核の明るさ（HDR）。ブルームで光って見える強さ。")]
    [SerializeField, Min(0.5f)] float coreIntensity = 3f;

    [Header("光源")]
    [SerializeField, Min(0f)] float lightMaxIntensity = 5f;
    [SerializeField, Min(0f)] float lightMaxRange = 5f;

    [Header("放電")]
    [SerializeField, Range(0, 6)] int arcCount = 3;
    [SerializeField, Min(0.01f)] float arcRefreshSeconds = 0.05f;

    [Header("発射")]
    [Tooltip("ON: 溜め切った状態で消えたら（＝撃った）閃光と輪を残す。プレイヤー側は光線の銃口演出があるので OFF でよい。")]
    [SerializeField] bool releaseBurstOnDestroy = true;
    [SerializeField, Min(0f)] float releaseBurstSize = 2.2f;
    [SerializeField] AudioClip readyClip;
    [SerializeField, Range(0f, 1f)] float readyVolume = 0.6f;

    const int RingSegments = 48;
    const int ArcPoints = 7;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    float _progress;
    float _overcharge;
    bool _ready;
    float _readyFlash;
    float _arcTimer;
    bool _built;
    bool _quitting;

    ParticleSystem _gather;
    Transform _core, _coreHot;
    Renderer _coreRenderer, _coreHotRenderer;
    LineRenderer _ringA, _ringB;
    LineRenderer[] _arcs;
    Light _light;
    MaterialPropertyBlock _mpb;

    void Awake() => Build();

    void OnApplicationQuit() => _quitting = true;

    public void OnChargeProgress(float progress01)
    {
        _progress = Mathf.Clamp01(progress01);
        if (!_ready && _progress >= 0.999f)
        {
            _ready = true;
            _readyFlash = 1f;
            if (readyClip != null)
                CombatOneShotAudio.PlayAtPoint(readyClip, transform.position, readyVolume, 1f, 1f);
        }
    }

    public void OnOvercharge(float overcharge01) => _overcharge = Mathf.Max(0f, overcharge01);

    void Build()
    {
        if (_built)
            return;
        _built = true;

        _mpb = new MaterialPropertyBlock();

        _gather = CreateGatherParticles();
        _core = CreateQuad("Core", out _coreRenderer);
        _coreHot = CreateQuad("CoreHot", out _coreHotRenderer);
        _ringA = CreateLine("RingA", RingSegments + 1, glowColor);
        _ringB = CreateLine("RingB", RingSegments + 1, innerColor);

        _arcs = new LineRenderer[arcCount];
        for (int i = 0; i < arcCount; i++)
            _arcs[i] = CreateLine("Arc" + i, ArcPoints, Color.Lerp(innerColor, coreColor, 0.5f));

        var lightGo = new GameObject("ChargeLight");
        lightGo.transform.SetParent(transform, false);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = glowColor;
        _light.shadows = LightShadows.None;
        _light.intensity = 0f;

        Tick(0f);
    }

    void LateUpdate() => Tick(Time.deltaTime);

    void Tick(float dt)
    {
        float t = _progress;
        float eased = t * t * (3f - 2f * t);
        float over = Mathf.Min(_overcharge, 1f);
        float s = sizeScale * Mathf.LerpUnclamped(1f, 1.35f, over);

        if (_readyFlash > 0f)
            _readyFlash = Mathf.Max(0f, _readyFlash - dt * 5f);

        // 吸い込み: 溜めるほど多く、速く。
        if (_gather != null)
        {
            var em = _gather.emission;
            em.rateOverTime = Mathf.Lerp(12f, 90f, eased) * (1f + over);
            var shape = _gather.shape;
            shape.radius = gatherRadius * s;
            var vel = _gather.velocityOverLifetime;
            vel.radial = new ParticleSystem.MinMaxCurve(-Mathf.Lerp(2.5f, 7f, eased) * s);
        }

        // 核: 大きさと脈動。満タンの瞬間は一段大きく光る。
        Camera cam = Camera.main;
        float pulse = 1f + (0.05f + 0.12f * t) * Mathf.Sin(Time.time * Mathf.Lerp(12f, 34f, t));
        float coreSize = coreMaxSize * s * Mathf.Lerp(0.12f, 1f, eased) * pulse * (1f + _readyFlash * 0.6f);
        UpdateBillboard(_core, _coreRenderer, cam, coreSize, glowColor, Mathf.Lerp(0.35f, 1f, eased));
        UpdateBillboard(_coreHot, _coreHotRenderer, cam, coreSize * 0.45f, coreColor, Mathf.Lerp(0.2f, 1f, eased));

        // 輪: 回りながら縮む。
        float ringRadius = Mathf.Lerp(ringStartRadius, ringEndRadius, eased) * s;
        float spin = Time.time * Mathf.Lerp(90f, 540f, t);
        float ringWidth = Mathf.Lerp(0.02f, 0.07f, eased) * s * glowScale;
        UpdateRing(_ringA, ringRadius, spin, 0.08f, ringWidth, Mathf.Lerp(0.2f, 1f, eased));
        UpdateRing(_ringB, ringRadius * 1.25f, -spin * 0.7f, 0.2f, ringWidth * 0.7f, Mathf.Lerp(0.1f, 0.8f, eased));

        // 放電: 後半ほど頻繁に。
        _arcTimer -= dt;
        if (_arcTimer <= 0f)
        {
            _arcTimer = arcRefreshSeconds * Mathf.Lerp(2.5f, 1f, t);
            for (int i = 0; i < _arcs.Length; i++)
                RebuildArc(_arcs[i], s, t);
        }

        if (_light != null)
        {
            _light.intensity = lightMaxIntensity * glowScale * Mathf.Lerp(0.1f, 1f, eased) * (1f + _readyFlash) * pulse;
            _light.range = lightMaxRange * Mathf.Lerp(0.4f, 1f, eased);
        }
    }

    void RebuildArc(LineRenderer arc, float s, float t)
    {
        if (arc == null)
            return;

        // 前半はまばらに、後半はほぼ常時。
        bool show = Random.value < Mathf.Lerp(0.15f, 0.95f, t);
        if (!show)
        {
            arc.startWidth = arc.endWidth = 0f;
            return;
        }

        Vector3 from = Random.onUnitSphere * gatherRadius * s * Random.Range(0.7f, 1f);
        Vector3 to = Vector3.zero;
        for (int i = 0; i < ArcPoints; i++)
        {
            float u = i / (float)(ArcPoints - 1);
            Vector3 p = Vector3.Lerp(from, to, u);
            float jag = Mathf.Sin(u * Mathf.PI) * 0.18f * s;
            p += Random.insideUnitSphere * jag;
            arc.SetPosition(i, transform.TransformPoint(p));
        }

        float w = Mathf.Lerp(0.015f, 0.045f, t) * s;
        arc.startWidth = w * 0.4f;
        arc.endWidth = w;
    }

    void UpdateRing(LineRenderer ring, float radius, float spinDegrees, float tiltAmount, float width, float alpha)
    {
        if (ring == null)
            return;

        Quaternion rot = transform.rotation * Quaternion.AngleAxis(spinDegrees, Vector3.forward)
            * Quaternion.Euler(tiltAmount * 40f, 0f, 0f);
        Vector3 center = transform.position;
        for (int i = 0; i <= RingSegments; i++)
        {
            float a = i / (float)RingSegments * Mathf.PI * 2f;
            // 輪を少し歪ませる（回っているのが読める）。
            float r = radius * (1f + 0.04f * Mathf.Sin(a * 3f + spinDegrees * 0.05f));
            ring.SetPosition(i, center + rot * new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
        }

        ring.startWidth = width;
        ring.endWidth = width;
        Color c = ring.startColor;
        c.a = alpha;
        Color c2 = c;
        c2.a = alpha * 0.15f;
        ring.startColor = c;
        ring.endColor = c2;
    }

    void UpdateBillboard(Transform quad, Renderer r, Camera cam, float size, Color color, float alpha)
    {
        if (quad == null)
            return;

        quad.position = transform.position;
        if (cam != null)
            quad.rotation = Quaternion.LookRotation(quad.position - cam.transform.position, cam.transform.up);
        quad.localScale = Vector3.one * Mathf.Max(0.0001f, size);

        if (r == null)
            return;
        float a = alpha;
        color *= glowScale * coreIntensity;
        color.a = a;
        r.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, color);
        r.SetPropertyBlock(_mpb);
    }

    ParticleSystem CreateGatherParticles()
    {
        if (flareMaterial == null)
            return null;

        var go = new GameObject("Gather");
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.36f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f * sizeScale, 0.1f * sizeScale);
        main.startColor = new ParticleSystem.MinMaxGradient(coreColor, innerColor);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 200;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radiusThickness = 0f;
        shape.radius = gatherRadius * sizeScale;

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.radial = new ParticleSystem.MinMaxCurve(-3f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(glowColor, 0f), new GradientColorKey(innerColor, 0.6f), new GradientColorKey(coreColor, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0.9f, 0.85f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = flareMaterial;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.06f;
        r.lengthScale = 2f;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        ps.Play();
        return ps;
    }

    Transform CreateQuad(string name, out Renderer renderer)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        Collider c = quad.GetComponent<Collider>();
        if (c != null)
        {
            // 物理コールバック中は DestroyImmediate が禁止なので、無効化してから遅延 Destroy（無効化した時点で弾は当たらない）。
            c.enabled = false;
            Destroy(c);
        }
        quad.transform.SetParent(transform, false);
        renderer = quad.GetComponent<Renderer>();
        renderer.sharedMaterial = flareMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return quad.transform;
    }

    LineRenderer CreateLine(string name, int points, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = points;
        line.sharedMaterial = beamMaterial;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.startColor = color;
        line.endColor = color;
        line.startWidth = line.endWidth = 0f;
        return line;
    }

    void OnDestroy()
    {
        if (!releaseBurstOnDestroy || !_ready || _quitting || !Application.isPlaying)
            return;
        if (!gameObject.scene.isLoaded)
            return;

        LaserMuzzleBurst.Spawn(transform.position, transform.forward, flareMaterial, beamMaterial,
            coreColor, glowColor, releaseBurstSize * sizeScale, lightMaxIntensity * 1.6f * glowScale, lightMaxRange * 1.3f);
    }
}
