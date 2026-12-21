using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 麻痺（雷）の「縛る」演出（2026-10-19）。縛られた体に雷がまとわりつく。
///  0. 縛る瞬間（0.12 秒）: 体が白く光り、足元から雷の衝撃の輪が広がる。パチッと鳴る。体の周りの雷の輪が外から一気に締まる
///  1. 縛られている間  : 体の上を雷の筋が這い回る（毎 0.045 秒で形が変わる）。輪はギザギザに震えて体を締め続ける。火花が散る
///  2. 解ける瞬間（0.2 秒）: 輪が外へ弾けて消え、火花が飛ぶ
/// 色は雷の黄。ParalysisSigilTrap.Bind が呼ぶ。
/// </summary>
public sealed class ParalysisBindFx : MonoBehaviour
{
    static Material s_mat;
    static readonly Color Core = new Color(3.2f, 3.0f, 2.2f, 1f);
    static readonly Color Bolt = new Color(2.6f, 2.0f, 0.35f, 1f);

    Transform _target;
    float _life, _t, _height, _radius, _nextJag;
    AudioClip _releaseClip;
    readonly List<LineRenderer> _arcs = new List<LineRenderer>();
    readonly List<LineRenderer> _rings = new List<LineRenderer>();
    LineRenderer _shock;
    ParticleSystem _sparks;
    Light _light;
    bool _released;

    public static void Spawn(Transform target, float life, AudioClip bindClip, AudioClip releaseClip, float volume = 0.8f)
    {
        if (target == null) return;
        var go = new GameObject("ParalysisBindFx");
        var fx = go.AddComponent<ParalysisBindFx>();
        fx._target = target;
        fx._life = Mathf.Max(0.3f, life);
        fx._releaseClip = releaseClip;
        // 体の大きさ（当たりの筒から。無ければ人の大きさ）
        fx._height = 1.8f; fx._radius = 0.45f;
        var cap = target.GetComponentInChildren<CapsuleCollider>();
        var cc = target.GetComponentInChildren<CharacterController>();
        if (cc != null) { fx._height = cc.height; fx._radius = cc.radius; }
        else if (cap != null) { fx._height = cap.height * cap.transform.lossyScale.y; fx._radius = cap.radius * cap.transform.lossyScale.x; }
        fx._height = Mathf.Clamp(fx._height, 1f, 4f);
        fx._radius = Mathf.Clamp(fx._radius + 0.12f, 0.35f, 1.4f);
        fx.Build();
        if (bindClip != null) GameSfx.PlayAtPoint(bindClip, target.position + Vector3.up, volume);
    }

    static Material Mat()
    {
        if (s_mat == null) s_mat = TrapRefs.MakeAdditiveMaterial(Color.white);
        return s_mat;
    }

    LineRenderer Line(string n, float w)
    {
        var lr = new GameObject(n).AddComponent<LineRenderer>();
        lr.transform.SetParent(transform, false);
        lr.sharedMaterial = Mat();
        lr.useWorldSpace = true;
        lr.widthMultiplier = w;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    void Build()
    {
        for (int i = 0; i < 4; i++) _arcs.Add(Line("Arc" + i, 0.045f));
        for (int i = 0; i < 3; i++) { var r = Line("Ring" + i, 0.055f); r.loop = true; r.positionCount = 36; _rings.Add(r); }
        _shock = Line("Shock", 0.08f); _shock.loop = true; _shock.positionCount = 48;

        var lgo = new GameObject("Light"); lgo.transform.SetParent(transform, false);
        _light = lgo.AddComponent<Light>(); _light.type = LightType.Point; _light.color = new Color(1f, 0.9f, 0.45f); _light.range = 4f; _light.shadows = LightShadows.None;

        // 火花: 短い光の筋が体から外へ散る
        var pgo = new GameObject("Sparks"); pgo.transform.SetParent(transform, false);
        _sparks = pgo.AddComponent<ParticleSystem>();
        _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = _sparks.main;
        main.loop = false; main.playOnAwake = false; main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.025f); // 細い火花（太いと棒に見えた 2026-10-19）
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.75f, 0.2f));
        main.gravityModifier = 1.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 200;
        var em = _sparks.emission; em.rateOverTime = 0f;
        var sh = _sparks.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.25f;
        var r2 = _sparks.GetComponent<ParticleSystemRenderer>();
        r2.renderMode = ParticleSystemRenderMode.Stretch; r2.lengthScale = 1.5f; r2.velocityScale = 0.025f;
        r2.sharedMaterial = Mat();
        var col = _sparks.colorOverLifetime; col.enabled = true;
        var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.7f, 0.2f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        Place();
        Burst(28);
    }

    void Burst(int n)
    {
        if (_sparks == null) return;
        _sparks.transform.position = Center(0.55f);
        _sparks.Emit(n);
    }

    Vector3 Base => _target != null ? _target.position : transform.position;
    Vector3 Center(float h01) => Base + Vector3.up * (_height * h01);

    void Place() => transform.position = Base;

    void Update()
    {
        _t += Time.deltaTime;
        if (_target == null) { Destroy(gameObject); return; }
        Place();
        float end = _life;
        float rel = _t - end; // 解け始めてからの秒数
        if (rel >= 0f && !_released)
        {
            _released = true;
            Burst(20);
            if (_releaseClip != null) GameSfx.PlayAtPoint(_releaseClip, Center(0.5f), 0.45f);
        }
        if (rel > 0.35f) { Destroy(gameObject); return; }

        float bindIn = Mathf.Clamp01(_t / 0.12f);           // 縛る瞬間
        float flash = 1f - Mathf.Clamp01(_t / 0.18f);
        float releaseK = rel > 0f ? Mathf.Clamp01(rel / 0.2f) : 0f;
        float alive = 1f - releaseK;

        // 光: 縛る瞬間に強く、その後は雷の明滅
        float flicker = 0.6f + 0.4f * Mathf.PerlinNoise(Time.time * 30f, 0.3f);
        _light.transform.position = Center(0.5f);
        _light.intensity = (6f * flash + 1.6f * flicker) * alive;

        // 衝撃の輪（足元から広がる）
        float sh = Mathf.Clamp01(_t / 0.3f);
        SetRing(_shock, Base + Vector3.up * 0.05f, Mathf.Lerp(0.2f, 2.2f, 1f - (1f - sh) * (1f - sh)), 0f, 0f);
        Tint(_shock, Bolt * 1.4f, (1f - sh));

        // 締める輪: 外から一気に締まり、締めた後は震える。解けるときは外へ弾ける
        for (int i = 0; i < _rings.Count; i++)
        {
            float h = 0.28f + i * 0.3f;
            float squeeze = Mathf.Lerp(2.4f, 1f, Mathf.SmoothStep(0f, 1f, bindIn));
            float burst = 1f + releaseK * 1.8f;
            SetRing(_rings[i], Center(h), _radius * squeeze * burst, 0.05f * alive, Time.time * (i % 2 == 0 ? 220f : -260f));
            Tint(_rings[i], Color.Lerp(Bolt, Core, flash), alive * flicker);
        }

        // 体を這う雷の筋
        if (Time.time >= _nextJag)
        {
            _nextJag = Time.time + 0.045f;
            for (int i = 0; i < _arcs.Count; i++)
            {
                bool on = alive > 0.05f && Random.value < 0.85f;
                _arcs[i].enabled = on;
                if (!on) continue;
                float a0 = Random.value * Mathf.PI * 2f, a1 = a0 + Random.Range(1.2f, 3.2f);
                float h0 = Random.Range(0.1f, 0.95f), h1 = Mathf.Clamp01(h0 + Random.Range(-0.5f, 0.5f));
                JagArc(_arcs[i], a0, a1, h0, h1);
            }
            if (alive > 0.5f && Random.value < 0.35f) Burst(3);
        }
        for (int i = 0; i < _arcs.Count; i++) Tint(_arcs[i], Color.Lerp(Bolt, Core, 0.4f + 0.6f * flash), alive);
    }

    void JagArc(LineRenderer lr, float a0, float a1, float h0, float h1)
    {
        const int n = 9;
        lr.positionCount = n;
        for (int k = 0; k < n; k++)
        {
            float u = k / (float)(n - 1);
            float a = Mathf.Lerp(a0, a1, u);
            float h = Mathf.Lerp(h0, h1, u);
            float r = _radius * (0.85f + Random.Range(-0.12f, 0.2f));
            Vector3 p = Center(h) + new Vector3(Mathf.Cos(a) * r, Random.Range(-0.06f, 0.06f), Mathf.Sin(a) * r);
            lr.SetPosition(k, p);
        }
    }

    void SetRing(LineRenderer lr, Vector3 c, float r, float jag, float spinDeg)
    {
        int n = lr.positionCount;
        float sp = spinDeg * Mathf.Deg2Rad;
        for (int k = 0; k < n; k++)
        {
            float a = k / (float)n * Mathf.PI * 2f + sp;
            float rr = r * (1f + (jag > 0f ? Random.Range(-jag, jag) * 2f : 0f));
            lr.SetPosition(k, c + new Vector3(Mathf.Cos(a) * rr, jag > 0f ? Random.Range(-jag, jag) : 0f, Mathf.Sin(a) * rr));
        }
    }

    static void Tint(LineRenderer lr, Color c, float a)
    {
        Color x = c * Mathf.Clamp01(a); x.a = Mathf.Clamp01(a);
        lr.startColor = lr.endColor = x;
    }
}
