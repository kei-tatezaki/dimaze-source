using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 大広間の天井の結晶の光（2026-11-09）。点光源の強さをゆっくり揺らして、生きている結晶に見せる。
    /// 揺れは ±8% と小さく、明るさ（部屋が見えること）は変えない。
    /// </summary>
    [RequireComponent(typeof(Light))]
    public sealed class HallCrystalGlow : MonoBehaviour
    {
        [SerializeField] float pulse = 0.08f;
        [SerializeField] float speed = 0.6f;

        Light _light;
        float _base;
        float _phase;

        void Awake()
        {
            _light = GetComponent<Light>();
            _base = _light.intensity;
            _phase = Random.value * 10f;
        }

        void Update()
        {
            float t = Time.time * speed + _phase;
            float w = Mathf.Sin(t) * 0.6f + Mathf.Sin(t * 2.3f + 1.7f) * 0.4f;
            _light.intensity = _base * (1f + pulse * w);
        }
    }
}
