using UnityEngine;

/// <summary>ぱっと光って、なめらかに消える光（その後この GameObject ごと消える）。</summary>
[RequireComponent(typeof(Light))]
public sealed class ElementLightFade : MonoBehaviour
{
    Light _light;
    float _start;
    float _seconds;
    float _t;

    public void Begin(float intensity, float seconds)
    {
        _light = GetComponent<Light>();
        _start = intensity;
        _seconds = Mathf.Max(0.02f, seconds);
        _t = 0f;
    }

    void Update()
    {
        if (_light == null)
        {
            Destroy(gameObject);
            return;
        }
        _t += Time.deltaTime;
        float k = Mathf.Clamp01(_t / _seconds);
        _light.intensity = _start * (1f - k) * (1f - k);
        if (k >= 1f)
            Destroy(gameObject);
    }
}
