using UnityEngine;

/// <summary>
/// 吸った魔法が手元に残って燃えている絵（2026-10-19 夜）。
/// 「吸った → 手に入れた → 撃ち返せる」を一目で分かるように、飲み込んだあと数秒だけ手に光と火の粉を灯す。
/// 実時間で動く（吸収スローの中でも同じ速さ）。
/// </summary>
public sealed class DrainHeldMagicGlow : MonoBehaviour
{
    Transform _hand;
    Light _light;
    ParticleSystem _embers;
    bool _noEmbers;
    MeshRenderer _core;
    MaterialPropertyBlock _mpb;
    AudioSource _loop;
    Color _color;
    float _born, _seconds, _intensity, _loopVolume;
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int TintId = Shader.PropertyToID("_TintColor");

    public static DrainHeldMagicGlow Play(Transform hand, Color color, float seconds, Material additive, AudioClip loopClip, float loopVolume, bool embers = true)
    {
        if (hand == null) return null;
        var old = hand.GetComponentInChildren<DrainHeldMagicGlow>();
        if (old != null) Destroy(old.gameObject);

        var go = new GameObject("DrainHeldMagicGlow");
        go.transform.SetParent(hand, false);
        var g = go.AddComponent<DrainHeldMagicGlow>();
        g._noEmbers = !embers;
        g.Build(hand, color, seconds, additive, loopClip, loopVolume);
        return g;
    }

    void Build(Transform hand, Color color, float seconds, Material additive, AudioClip loopClip, float loopVolume)
    {
        _hand = hand; _color = color; _seconds = Mathf.Max(0.3f, seconds); _born = Time.unscaledTime;
        Color lc = color; float m = Mathf.Max(0.001f, lc.maxColorComponent); lc /= m; lc.a = 1f;

        _light = gameObject.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = lc;
        _light.range = 3.2f;
        _intensity = 4.5f;
        _light.intensity = _intensity;
        _light.shadows = LightShadows.None;

        if (additive != null)
        {
            var core = new GameObject("Core");
            core.transform.SetParent(transform, false);
            core.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            _core = core.AddComponent<MeshRenderer>();
            _core.sharedMaterial = additive;
            _core.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _core.receiveShadows = false;
            core.transform.localScale = Vector3.one * 0.38f;
            _mpb = new MaterialPropertyBlock();

            if (!_noEmbers) {
            var ps = new GameObject("Embers").AddComponent<ParticleSystem>();
            ps.transform.SetParent(transform, false);
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.useUnscaledTime = true;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(color, Color.Lerp(color, Color.white, 0.5f));
            main.gravityModifier = -0.35f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 120;
            var em = ps.emission; em.rateOverTime = 55f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.09f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = additive;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            _embers = ps;
            }
        }

        if (loopClip != null && loopVolume > 0.001f)
        {
            _loop = gameObject.AddComponent<AudioSource>();
            _loop.clip = loopClip;
            _loop.loop = true;
            _loop.spatialBlend = 0f;
            _loop.volume = 0f;
            _loopVolume = loopVolume;
            GameAudioRouter.RouteAsSfx(_loop);
            _loop.time = Random.Range(0f, Mathf.Max(0f, loopClip.length - 0.1f));
            _loop.Play();
        }
    }

    void LateUpdate()
    {
        if (_hand == null) { Destroy(gameObject); return; }
        float t = Time.unscaledTime - _born;
        float u = t / _seconds;
        if (u >= 1f) { Destroy(gameObject); return; }

        // 入り 0.08 秒で灯る → 揺らぎながら燃える → 最後の 30% で消える
        float on = Mathf.Clamp01(t / 0.08f);
        float off = u < 0.7f ? 1f : 1f - (u - 0.7f) / 0.3f;
        float flicker = 0.82f + 0.18f * Mathf.PerlinNoise(t * 9f, 0.37f);
        float k = on * off * flicker;

        if (_light != null) _light.intensity = _intensity * k;
        if (_core != null)
        {
            Camera cam = Camera.main;
            if (cam != null) _core.transform.rotation = Quaternion.LookRotation(_core.transform.position - cam.transform.position);
            _core.transform.localScale = Vector3.one * (0.3f + 0.1f * flicker) * Mathf.Lerp(1.6f, 1f, on);
            Color c = _color * (1.2f * k);
            _core.GetPropertyBlock(_mpb);
            _mpb.SetColor(ColorId, c); _mpb.SetColor(BaseColorId, c); _mpb.SetColor(TintId, c);
            _core.SetPropertyBlock(_mpb);
        }
        if (_embers != null && u > 0.7f)
        {
            var em = _embers.emission; em.rateOverTime = 55f * off;
        }
        if (_loop != null) _loop.volume = _loopVolume * on * off;
    }
}
