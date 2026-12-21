using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 松明のライトをゆらがせる。
    /// 毎フレーム乱数を引くとチラつきが安いノイズに見えるので、
    /// 一定間隔で目標値を決めて、その間は補間する。
    /// 1 部屋あたり数個しか付かない前提の軽い実装。
    /// </summary>
    [RequireComponent(typeof(Light))]
    [DisallowMultipleComponent]
    public class DungeonTorchFlicker : MonoBehaviour
    {
        [Tooltip("基準の明るさ。Configure() で設定される。")]
        [Min(0f)] public float baseIntensity = 3.5f;

        [Tooltip("明るさの振れ幅。基準に対する割合。")]
        [Range(0f, 0.6f)] public float amplitude = 0.18f;

        [Tooltip("目標値を引き直す間隔(秒)。短いほど落ち着かない炎になる。")]
        [Min(0.02f)] public float retargetInterval = 0.09f;

        [Tooltip("目標値へ寄る速さ。")]
        [Min(0.1f)] public float followSpeed = 12f;

        [Tooltip("わずかに位置も揺らす。0 で位置は動かさない。")]
        [Min(0f)] public float positionJitter = 0.02f;

        /// <summary>見た目の調整（DimazeLookController）から全松明へ掛ける明るさと届く距離の倍率。</summary>
        public static float GlobalIntensityScale = 1f;
        public static float GlobalRangeScale = 1f;

        Light _light;
        float _baseRange;
        Vector3 _basePosition;
        float _target;
        float _timer;

        public void Configure(float intensity)
        {
            baseIntensity = intensity;
            _target = intensity;
        }

        void Awake()
        {
            _light = GetComponent<Light>();
            if (baseIntensity <= 0f) baseIntensity = _light.intensity;
            _basePosition = transform.localPosition;
            _baseRange = _light.range;
            _target = baseIntensity;

            // 同じ部屋の松明が揃って明滅すると不自然なので位相をずらす
            _timer = Random.Range(0f, retargetInterval);
        }

        void Update()
        {
            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = retargetInterval;
                _target = baseIntensity * GlobalIntensityScale * (1f + Random.Range(-amplitude, amplitude));
                _light.range = _baseRange * GlobalRangeScale;

                if (positionJitter > 0f)
                {
                    transform.localPosition = _basePosition + new Vector3(
                        Random.Range(-positionJitter, positionJitter),
                        Random.Range(-positionJitter, positionJitter),
                        Random.Range(-positionJitter, positionJitter));
                }
            }

            _light.intensity = Mathf.Lerp(_light.intensity, _target, Time.deltaTime * followSpeed);
        }
    }
}
