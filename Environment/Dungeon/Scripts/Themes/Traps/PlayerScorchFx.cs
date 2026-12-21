using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 炎の柱に焼かれた体の演出（2026-10-19）。痛そうに倒れる。
///  ・焼かれた瞬間: 体がオレンジに光り、火の粉が弾ける
///  ・倒れている間: 体が黒く焦げ（だんだん戻る）、体から黒い煙と火の粉が立ちのぼる
/// 体の色は MaterialPropertyBlock で変え、終わったら元に戻す。
/// </summary>
public sealed class PlayerScorchFx : MonoBehaviour
{
    const float Life = 2.8f;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static Material s_smokeMat, s_emberMat;
    static readonly Dictionary<Transform, PlayerScorchFx> s_active = new Dictionary<Transform, PlayerScorchFx>();

    Transform _target;
    float _t;
    ParticleSystem _smoke, _embers;
    readonly List<Renderer> _renderers = new List<Renderer>();
    readonly List<Color> _baseColors = new List<Color>();
    MaterialPropertyBlock _mpb;

    public static void Spawn(Transform target, Texture2D smokeTex)
    {
        if (target == null) return;
        if (s_active.TryGetValue(target, out PlayerScorchFx cur) && cur != null) { cur._t = 0f; cur.Pop(); return; }
        var go = new GameObject("PlayerScorchFx");
        var fx = go.AddComponent<PlayerScorchFx>();
        fx._target = target;
        s_active[target] = fx;
        fx.Build(smokeTex);
        fx.Pop();
    }

    void Build(Texture2D smokeTex)
    {
        _mpb = new MaterialPropertyBlock();
        foreach (var r in _target.GetComponentsInChildren<Renderer>())
        {
            if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || r.sharedMaterial == null || !r.sharedMaterial.HasProperty(BaseColorId)) continue;
            _renderers.Add(r);
            _baseColors.Add(r.sharedMaterial.GetColor(BaseColorId));
        }
        if (smokeTex != null)
        {
            if (s_smokeMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                s_smokeMat = new Material(sh) { name = "ScorchSmoke" };
                s_smokeMat.SetFloat("_Surface", 1f); s_smokeMat.SetFloat("_Blend", 0f);
                s_smokeMat.SetOverrideTag("RenderType", "Transparent");
                s_smokeMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                s_smokeMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                s_smokeMat.SetInt("_ZWrite", 0);
                s_smokeMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                s_smokeMat.renderQueue = 3050;
                s_smokeMat.SetTexture("_BaseMap", smokeTex);
                s_smokeMat.SetColor("_BaseColor", Color.white);
            }
            _smoke = MakePS("Smoke", s_smokeMat);
            var m = _smoke.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
            m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.12f, 0.11f, 0.1f, 0.55f), new Color(0.25f, 0.22f, 0.2f, 0.45f));
            m.gravityModifier = -0.12f;
            var sz = _smoke.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.8f, 1f, 2.2f));
            var col = _smoke.colorOverLifetime; col.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var rot = _smoke.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.8f, 0.8f);
            var sh2 = _smoke.shape; sh2.shapeType = ParticleSystemShapeType.Sphere; sh2.radius = 0.35f;
        }
        if (s_emberMat == null) s_emberMat = TrapRefs.MakeAdditiveMaterial(Color.white);
        _embers = MakePS("Embers", s_emberMat);
        var e = _embers.main;
        e.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
        e.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f);
        e.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
        e.startColor = new ParticleSystem.MinMaxGradient(new Color(3f, 1.2f, 0.2f, 1f), new Color(2.4f, 0.6f, 0.1f, 1f));
        e.gravityModifier = -0.25f;
        var ns = _embers.noise; ns.enabled = true; ns.strength = 0.8f; ns.frequency = 1.5f;
        var ec = _embers.colorOverLifetime; ec.enabled = true;
        var eg = new Gradient(); eg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.3f, 0.1f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        ec.color = eg;
        var esh = _embers.shape; esh.shapeType = ParticleSystemShapeType.Sphere; esh.radius = 0.4f;
        Follow();
    }

    ParticleSystem MakePS(string n, Material mat)
    {
        var go = new GameObject(n); go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main; m.loop = true; m.playOnAwake = false; m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = 300;
        var em = ps.emission; em.rateOverTime = 0f;
        var r = ps.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }

    void Pop()
    {
        if (_embers != null) { Follow(); _embers.Emit(40); }
    }

    void Follow()
    {
        if (_target == null) return;
        // 倒れていると体は低い。根の少し上から出す
        transform.position = _target.position + Vector3.up * 0.55f;
    }

    void LateUpdate()
    {
        _t += Time.deltaTime;
        if (_target == null || _t >= Life) { Restore(); Destroy(gameObject); return; }
        Follow();
        float k = 1f - _t / Life;
        if (_smoke != null) { var em = _smoke.emission; em.rateOverTime = 16f * k; }
        if (_embers != null) { var em = _embers.emission; em.rateOverTime = 28f * k * k; }

        // 体の色: 最初の 0.25 秒はオレンジに光り、そこから焦げた黒 → だんだん戻る
        float glow = 1f - Mathf.Clamp01(_t / 0.25f);
        float charK = Mathf.Clamp01(1f - (_t - 0.2f) / (Life - 0.4f));
        float flick = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 12f, 0.7f);
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            if (r == null) continue;
            Color b = _baseColors[i];
            Color charred = Color.Lerp(b, new Color(0.22f, 0.16f, 0.13f, b.a), 0.7f * charK * flick);
            Color c = Color.Lerp(charred, new Color(1.6f, 0.6f, 0.2f, b.a), glow * 0.8f);
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, c);
            r.SetPropertyBlock(_mpb);
        }
    }

    void Restore()
    {
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, _baseColors[i]);
            r.SetPropertyBlock(_mpb);
        }
        if (_target != null) s_active.Remove(_target);
    }

    void OnDestroy() { if (_target != null && s_active.TryGetValue(_target, out var f) && f == this) s_active.Remove(_target); }
}
