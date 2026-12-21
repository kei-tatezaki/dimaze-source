using UnityEngine;

/// <summary>
/// 回復 VFX に付ける点光源。一瞬ふわっと点いて引く。床と体の周りを回復色で照らして「その場が光った」感を出す。
/// 粒（ParticleSystem）と同じ時計（Time.deltaTime）で動く。
/// </summary>
[RequireComponent(typeof(Light))]
public sealed class HealVfxLight : MonoBehaviour
{
    [Tooltip("いちばん明るいときの強さ。")]
    [SerializeField, Min(0f)] float peakIntensity = 2f;

    [Tooltip("点くまでの秒数。")]
    [SerializeField, Min(0.001f)] float attackSeconds = 0.08f;

    [Tooltip("消えるまでの秒数。")]
    [SerializeField, Min(0.01f)] float releaseSeconds = 0.7f;

    Light _light;
    float _time;

    void OnEnable()
    {
        _light = GetComponent<Light>();
        _time = 0f;
        _light.intensity = 0f;
        _light.enabled = true;
    }

    void Update()
    {
        _time += Time.deltaTime;

        float weight;
        if (_time < attackSeconds)
        {
            weight = _time / attackSeconds;
        }
        else
        {
            float t = Mathf.Clamp01((_time - attackSeconds) / releaseSeconds);
            weight = (1f - t) * (1f - t);
        }

        _light.intensity = peakIntensity * weight;

        if (_time >= attackSeconds + releaseSeconds)
            _light.enabled = false;
    }
}
