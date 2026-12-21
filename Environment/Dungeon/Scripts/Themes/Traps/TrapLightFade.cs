using UnityEngine;

/// <summary>罠の光を一瞬強く灯して消す（2026-10-18）。爆裂の柱などの VFX に付ける。</summary>
[RequireComponent(typeof(Light))]
public sealed class TrapLightFade : MonoBehaviour
{
    [SerializeField, Min(0f)] float peakIntensity = 4f;
    [SerializeField, Min(0.01f)] float holdSeconds = 0.6f;
    [SerializeField, Min(0.01f)] float fadeSeconds = 0.5f;
    Light _light;
    float _t;

    void Awake()
    {
        _light = GetComponent<Light>();
        _light.intensity = peakIntensity;
    }

    void Update()
    {
        _t += Time.deltaTime;
        float k = _t <= holdSeconds ? 1f : 1f - Mathf.Clamp01((_t - holdSeconds) / fadeSeconds);
        float flicker = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 20f, 0.5f);
        _light.intensity = peakIntensity * k * flicker;
        if (k <= 0f) enabled = false;
    }
}
