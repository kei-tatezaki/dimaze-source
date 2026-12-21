using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 咆哮の瞬間に、ボス自身に付いている炎を一気に燃え上がらせる。
    ///
    /// <para>
    /// 部屋の松明が煽られるのに本人の炎が無反応だと、声の出どころだけが
    /// 静かなままになる。マジャークは頭が燃えているので、そこが最初に反応するべき。
    /// </para>
    ///
    /// <para>
    /// ライトとパーティクルを名指しで受け取る。未設定なら自分の子から拾う。
    /// 明滅コンポーネントが同じライトに乗っていると毎フレーム上書きされるので、
    /// 燃え上がっているあいだだけ止める。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossRoarFlameFlare : MonoBehaviour
    {
        [Tooltip("燃え上がらせるライト。空なら子から全部拾う。")]
        [SerializeField] Light[] lights;

        [Tooltip("噴き出し量を上げるパーティクル。空なら子から全部拾う。")]
        [SerializeField] ParticleSystem[] flames;

        [Tooltip("明るさの倍率。1 で反応なし。")]
        [SerializeField, Range(1f, 8f)] float intensityMultiplier = 3f;

        [Tooltip("噴き出し量の倍率。1 で見た目は明るさだけ。")]
        [SerializeField, Range(1f, 8f)] float emissionMultiplier = 3f;

        [Tooltip("燃え上がるまでの秒数。声より遅いと反応に見えないので短く。")]
        [SerializeField, Min(0.01f)] float riseSeconds = 0.09f;

        [Tooltip("元へ戻るまでの秒数。立ち上がりより長くする。")]
        [SerializeField, Min(0.05f)] float fallSeconds = 1.1f;

        [Tooltip("燃え上がっているあいだ止める明滅コンポーネント。空なら同じライトから探す。")]
        [SerializeField] Behaviour[] flickersToSuspend;

        float[] _baseIntensity;
        float[] _baseRange;
        float[] _baseEmission;
        Coroutine _routine;
        bool _cached;

        void Awake() => Cache();

        void Cache()
        {
            if (_cached)
                return;

            _cached = true;

            if (lights == null || lights.Length == 0)
                lights = GetComponentsInChildren<Light>(true);

            if (flames == null || flames.Length == 0)
                flames = GetComponentsInChildren<ParticleSystem>(true);

            _baseIntensity = new float[lights.Length];
            _baseRange = new float[lights.Length];

            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null)
                    continue;

                _baseIntensity[i] = lights[i].intensity;
                _baseRange[i] = lights[i].range;
            }

            // 噴き出し量も元の値を控えておく。倍率をそのまま代入すると、
            // 1 以外の量で焼いてあるパーティクルは煽ったあとに 1 へ潰れて戻らない。
            _baseEmission = new float[flames.Length];
            for (int i = 0; i < flames.Length; i++)
                if (flames[i] != null)
                    _baseEmission[i] = flames[i].emission.rateOverTimeMultiplier;

            if (flickersToSuspend != null && flickersToSuspend.Length > 0)
                return;

            // 明滅は「同じ GameObject に乗っている、名前に Flicker を含む Behaviour」で拾う。
            // 型を名指しにすると、明滅の実装を差し替えるたびにここが壊れる。
            var found = new System.Collections.Generic.List<Behaviour>();
            foreach (Light l in lights)
            {
                if (l == null)
                    continue;

                foreach (Behaviour b in l.GetComponents<Behaviour>())
                {
                    if (b == null || b is Light)
                        continue;

                    if (b.GetType().Name.IndexOf("Flicker", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        found.Add(b);
                }
            }

            flickersToSuspend = found.ToArray();
        }

        /// <summary>咆哮に合わせて燃え上がらせる。</summary>
        public void Flare(float scale = 1f)
        {
            Cache();

            if (!isActiveAndEnabled)
                return;

            if (_routine != null)
                StopCoroutine(_routine);

            _routine = StartCoroutine(CoFlare(Mathf.Max(0f, scale)));
        }

        IEnumerator CoFlare(float scale)
        {
            float intensityPeak = 1f + ((intensityMultiplier - 1f) * scale);
            float emissionPeak = 1f + ((emissionMultiplier - 1f) * scale);

            SetFlickers(false);

            float rise = Mathf.Max(0.01f, riseSeconds);
            float t = 0f;
            while (t < rise)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / rise);
                Apply(Mathf.Lerp(1f, intensityPeak, k), Mathf.Lerp(1f, emissionPeak, k));
                yield return null;
            }

            float fall = Mathf.Max(0.05f, fallSeconds);
            t = 0f;
            while (t < fall)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / fall);
                Apply(Mathf.Lerp(intensityPeak, 1f, k), Mathf.Lerp(emissionPeak, 1f, k));
                yield return null;
            }

            Apply(1f, 1f);
            SetFlickers(true);
            _routine = null;
        }

        void Apply(float intensityScale, float emissionScale)
        {
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null)
                    continue;

                lights[i].intensity = _baseIntensity[i] * intensityScale;
                lights[i].range = _baseRange[i] * (1f + ((intensityScale - 1f) * 0.25f));
            }

            for (int i = 0; i < flames.Length; i++)
            {
                if (flames[i] == null)
                    continue;

                ParticleSystem.EmissionModule emission = flames[i].emission;
                emission.rateOverTimeMultiplier = _baseEmission[i] * emissionScale;
            }
        }

        void SetFlickers(bool enabled)
        {
            if (flickersToSuspend == null)
                return;

            foreach (Behaviour b in flickersToSuspend)
                if (b != null)
                    b.enabled = enabled;
        }
    }
}
