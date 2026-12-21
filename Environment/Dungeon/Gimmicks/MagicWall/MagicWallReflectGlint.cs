using UnityEngine;

/// <summary>魔法壁が魔法を跳ね返した点に出す火花と閃光。1 秒で自分で消える。</summary>
public sealed class MagicWallReflectGlint : MonoBehaviour
{
    static readonly Color SparkColor = new Color(0.6f, 0.9f, 1f, 1f);

    Light _light;
    float _age;

    public static void Spawn(Vector3 point, Vector3 normal)
    {
        var go = new GameObject("MagicWallReflectGlint");
        go.transform.SetPositionAndRotation(point, Quaternion.LookRotation(normal.sqrMagnitude > 1e-6f ? normal : Vector3.forward));
        go.AddComponent<MagicWallReflectGlint>().Build();
    }

    void Build()
    {
        var ps = gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.2f;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
        main.startColor = SparkColor;
        main.maxParticles = 48;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 55f;
        shape.radius = 0.05f;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
        var r = GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.lengthScale = 3f;
        r.velocityScale = 0.03f;
        r.sharedMaterial = VfxSoftParticle.SharedAdditive;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Emit(22);

        var lightGo = new GameObject("Flash");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.localPosition = Vector3.forward * 0.2f;
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = SparkColor;
        _light.range = 4f;
        _light.intensity = 6f;
        _light.shadows = LightShadows.None;
    }

    void Update()
    {
        _age += GameplayWorldPause.DeltaTime;
        if (_light != null)
            _light.intensity = Mathf.Lerp(6f, 0f, _age / 0.18f);
        if (_age > 1f)
            Destroy(gameObject);
    }
}
