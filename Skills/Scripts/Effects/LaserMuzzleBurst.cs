using UnityEngine;

/// <summary>
/// 発射の瞬間の閃光と衝撃波の輪。溜めが解けて撃った、を一瞬で見せる。
/// 一撃で倒した場所の爆ぜにも使う。
/// </summary>
public sealed class LaserMuzzleBurst : MonoBehaviour
{
    const int RingSegments = 48;
    const float Life = 0.28f;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    Transform _flare;
    Renderer _flareRenderer;
    LineRenderer _ring;
    Light _light;
    Vector3 _forward;
    Color _core, _glow;
    float _size, _lightIntensity, _age;
    MaterialPropertyBlock _mpb;

    public static void Spawn(Vector3 position, Vector3 forward, Material flare, Material beam,
        Color core, Color glow, float size, float lightIntensity, float lightRange)
    {
        if (flare == null || beam == null)
            return;

        var go = new GameObject("LaserMuzzleBurst");
        go.transform.position = position;
        var b = go.AddComponent<LaserMuzzleBurst>();
        b.Build(forward, flare, beam, core, glow, size, lightIntensity, lightRange);
        Destroy(go, Life + 0.05f);
    }

    void Build(Vector3 forward, Material flare, Material beam, Color core, Color glow, float size, float li, float lr)
    {
        _forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        _core = core;
        _glow = glow;
        _size = size;
        _lightIntensity = li;
        _mpb = new MaterialPropertyBlock();

        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Collider c = quad.GetComponent<Collider>();
        if (c != null)
        {
            // 物理コールバック中は DestroyImmediate が禁止なので、無効化してから遅延 Destroy（無効化した時点で弾は当たらない）。
            c.enabled = false;
            Destroy(c);
        }
        quad.transform.SetParent(transform, false);
        _flare = quad.transform;
        _flareRenderer = quad.GetComponent<Renderer>();
        _flareRenderer.sharedMaterial = flare;
        _flareRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var rg = new GameObject("Ring");
        rg.transform.SetParent(transform, false);
        _ring = rg.AddComponent<LineRenderer>();
        _ring.useWorldSpace = true;
        _ring.positionCount = RingSegments + 1;
        _ring.sharedMaterial = beam;
        _ring.alignment = LineAlignment.View;
        _ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _ring.startColor = _ring.endColor = glow;

        var lg = new GameObject("Light");
        lg.transform.SetParent(transform, false);
        _light = lg.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = glow;
        _light.range = lr;
        _light.shadows = LightShadows.None;

        Tick();
    }

    void Update()
    {
        _age += Time.deltaTime;
        Tick();
    }

    void Tick()
    {
        float u = Mathf.Clamp01(_age / Life);
        float fade = 1f - u;
        Camera cam = Camera.main;

        if (_flare != null)
        {
            if (cam != null)
                _flare.rotation = Quaternion.LookRotation(_flare.position - cam.transform.position, cam.transform.up);
            _flare.localScale = Vector3.one * _size * Mathf.Lerp(1.2f, 0.4f, u);
            Color col = Color.Lerp(_glow, _core, 0.55f);
            col *= 3f;
            col.a = fade * fade;
            _flareRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, col);
            _flareRenderer.SetPropertyBlock(_mpb);
        }

        if (_ring != null)
        {
            Vector3 side = Vector3.Cross(_forward, Mathf.Abs(Vector3.Dot(_forward, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up).normalized;
            Vector3 up = Vector3.Cross(side, _forward);
            float radius = _size * 0.6f * (1f - (1f - u) * (1f - u) * (1f - u)) + 0.05f;
            Vector3 center = transform.position + _forward * 0.2f;
            for (int i = 0; i <= RingSegments; i++)
            {
                float a = i / (float)RingSegments * Mathf.PI * 2f;
                _ring.SetPosition(i, center + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius);
            }
            float w = 0.12f * _size * fade;
            _ring.startWidth = _ring.endWidth = w;
        }

        if (_light != null)
            _light.intensity = _lightIntensity * fade * fade;
    }
}
