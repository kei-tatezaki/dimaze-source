using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス部屋の松明 1 本。消灯した状態から「ボォッ」と着火するところまでを持つ。
    ///
    /// <para>
    /// 部屋に入った時点では全部消えていて、演出が進むごとに 1 本ずつ点いていく。
    /// 明るさが段階的に増えるので、同じ部屋なのに絵が変わり続ける。
    /// 点灯順は <see cref="igniteOrder"/> で作る側が決め打ちする。
    /// プレイヤーの入場位置もカメラも毎回同じなので、空間順を実行時に計算する必要がない。
    /// </para>
    ///
    /// <para>
    /// <see cref="DungeonTorchFlicker"/> が同居している場合は競合する
    /// （あちらは毎フレーム <c>Light.intensity</c> を書く）。消灯中と着火の
    /// 立ち上がり中はこちらが主導権を持ち、燃え上がりきってから明滅へ引き渡す。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossRoomTorch : MonoBehaviour
    {
        [Header("点灯順")]
        [Tooltip("小さいほど先に点く。同値なら Hierarchy の並び順。\n"
            + "入場位置もカメラも毎回同じなので、絵として気持ちいい順番をここで決め打ちする。")]
        [SerializeField] int igniteOrder;

        [Header("構成（未設定なら自分と子から自動取得）")]
        [Tooltip("炎のライト。")]
        [SerializeField] Light torchLight;

        [Tooltip("炎のパーティクル。消灯中は Clear して止める。")]
        [SerializeField] ParticleSystem[] flames;

        [Tooltip("消灯中に非表示にする見た目（炎メッシュなど）。ライトだけ消しても炎が残る作りのとき使う。")]
        [SerializeField] GameObject[] flameVisuals;

        [Header("明るさ")]
        [Tooltip("点灯後の明るさ。0 以下なら起動時の Light.intensity をそのまま使う。")]
        [SerializeField] float litIntensity = -1f;

        [Tooltip("着火の立ち上がり秒数。短いほど「ボッ」と点く。")]
        [SerializeField, Min(0.01f)] float igniteRampSeconds = 0.22f;

        [Tooltip("着火の瞬間だけ明るさを何倍に持ち上げるか。燃え上がりの山。1 で山なし。")]
        [SerializeField, Range(1f, 6f)] float igniteFlashMultiplier = 2.6f;

        [Tooltip("持ち上げた明るさが定常へ落ち着くまでの秒数。")]
        [SerializeField, Min(0.05f)] float igniteFlashDecaySeconds = 0.6f;

        [Tooltip("着火の瞬間に届く範囲も広げる。0 なら Range は触らない。")]
        [SerializeField, Range(0f, 2f)] float igniteRangeBoost = 0.35f;

        [Header("着火の見た目（任意）")]
        [Tooltip("着火の瞬間に炎の位置へ出す VFX。未設定なら出さない。")]
        [SerializeField] GameObject igniteVfxPrefab;

        [Tooltip("着火 VFX の寿命（秒）。")]
        [SerializeField, Min(0.1f)] float igniteVfxLifetimeSeconds = 2f;

        [Header("咆哮への反応")]
        [Tooltip("咆哮の瞬間に炎が煽られる強さ（明るさの倍率）。1 で反応なし。\n\n"
            + "声が空間を押したことは、押された側が動いて初めて画面に残る。\n"
            + "ボスだけが吼えて部屋が静止していると、音量を上げても『大きな音』止まりになる。")]
        [SerializeField, Range(1f, 6f)] float roarFlareMultiplier = 2.2f;

        [Tooltip("煽られて燃え上がるまでの秒数。短いほど『声が届いた』ように見える。")]
        [SerializeField, Min(0.01f)] float roarFlareRiseSeconds = 0.12f;

        [Tooltip("燃え上がりが元の明るさへ戻るまでの秒数。立ち上がりより長くする。")]
        [SerializeField, Min(0.05f)] float roarFlareFallSeconds = 0.85f;

        [Tooltip("煽られている間、炎のパーティクルの噴き出し量も何倍にするか。1 で見た目は明るさだけ。")]
        [SerializeField, Range(1f, 6f)] float roarFlameEmissionMultiplier = 2.4f;

        [Header("音（この松明だけ差し替えたいとき）")]
        [Tooltip("設定するとシーケンサ側の音より優先される。未設定ならシーケンサの音を使う。")]
        [SerializeField] AudioClip igniteSfxOverride;

        DungeonTorchFlicker flicker;
        Coroutine igniteRoutine;
        Coroutine roarFlareRoutine;
        float resolvedLitIntensity;
        float baseRange;
        bool isLit;
        bool initialized;

        /// <summary>点灯順。小さいほど先。</summary>
        public int IgniteOrder => igniteOrder;

        /// <summary>点灯済みか。</summary>
        public bool IsLit => isLit;

        /// <summary>音や VFX を出す位置。ライトがあればその位置、無ければ自分の位置。</summary>
        public Vector3 FlamePosition => torchLight != null ? torchLight.transform.position : transform.position;

        /// <summary>この松明だけの着火音。未設定なら null。</summary>
        public AudioClip IgniteSfxOverride => igniteSfxOverride;

        void Awake() => EnsureInitialized();

        void EnsureInitialized()
        {
            if (initialized)
                return;

            initialized = true;

            if (torchLight == null)
                torchLight = GetComponentInChildren<Light>(true);

            if (flames == null || flames.Length == 0)
                flames = GetComponentsInChildren<ParticleSystem>(true);

            if (torchLight != null)
            {
                flicker = torchLight.GetComponent<DungeonTorchFlicker>();
                baseRange = torchLight.range;

                // 明るさの基準は「作った人が Inspector で決めた値」を正とする。
                // 明滅が動き出したあとに拾うと、たまたまその瞬間の揺れた値を掴んでしまう。
                resolvedLitIntensity = litIntensity > 0f
                    ? litIntensity
                    : (flicker != null && flicker.baseIntensity > 0f ? flicker.baseIntensity : torchLight.intensity);

                if (resolvedLitIntensity <= 0f)
                    resolvedLitIntensity = 3.5f;
            }
        }

        /// <summary>
        /// 咆哮に煽られて一瞬燃え上がり、ゆっくり戻る。
        ///
        /// <para>
        /// 消えている松明は反応しない。着火の最中も触らない
        /// （着火のほうが強い絵なので、そこに重ねても濁るだけ）。
        /// </para>
        /// </summary>
        public void RoarFlare(float scale = 1f)
        {
            EnsureInitialized();

            if (!isLit || torchLight == null || igniteRoutine != null)
                return;

            if (roarFlareMultiplier <= 1.001f && roarFlameEmissionMultiplier <= 1.001f)
                return;

            if (roarFlareRoutine != null)
                StopCoroutine(roarFlareRoutine);

            roarFlareRoutine = StartCoroutine(CoRoarFlare(Mathf.Max(0f, scale)));
        }

        IEnumerator CoRoarFlare(float scale)
        {
            float peak = resolvedLitIntensity * (1f + ((roarFlareMultiplier - 1f) * scale));
            float peakRange = baseRange * (1f + (0.35f * scale));
            float emissionScale = 1f + ((roarFlameEmissionMultiplier - 1f) * scale);

            SetFlameEmissionScale(emissionScale);

            // 立ち上がり。明滅は止めておかないと、こちらの書いた値をすぐ上書きされる。
            SetFlickerEnabled(false);

            float rise = Mathf.Max(0.01f, roarFlareRiseSeconds);
            float t = 0f;
            while (t < rise)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / rise);
                torchLight.intensity = Mathf.Lerp(resolvedLitIntensity, peak, k);
                torchLight.range = Mathf.Lerp(baseRange, peakRange, k);
                yield return null;
            }

            float fall = Mathf.Max(0.05f, roarFlareFallSeconds);
            t = 0f;
            while (t < fall)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / fall);
                torchLight.intensity = Mathf.Lerp(peak, resolvedLitIntensity, k);
                torchLight.range = Mathf.Lerp(peakRange, baseRange, k);
                SetFlameEmissionScale(Mathf.Lerp(emissionScale, 1f, k));
                yield return null;
            }

            torchLight.intensity = resolvedLitIntensity;
            torchLight.range = baseRange;
            SetFlameEmissionScale(1f);
            SetFlickerEnabled(true);

            roarFlareRoutine = null;
        }

        /// <summary>
        /// 風に煽られる（2026-10-17、ボス登場の着地・咆哮）。炎が <paramref name="wind"/> の向きへ倒れ、
        /// 光が <paramref name="dim"/> 倍まで落ちて消えかけ、<paramref name="seconds"/> かけて戻る。
        /// </summary>
        public void Gust(Vector3 wind, float dim, float seconds)
        {
            EnsureInitialized();
            if (!isLit || torchLight == null || igniteRoutine != null)
                return;
            if (gustRoutine != null)
                StopCoroutine(gustRoutine);
            if (roarFlareRoutine != null)
            {
                StopCoroutine(roarFlareRoutine);
                roarFlareRoutine = null;
                SetFlameEmissionScale(1f);
            }
            gustRoutine = StartCoroutine(CoGust(wind, Mathf.Clamp01(dim), Mathf.Max(0.1f, seconds)));
        }

        Coroutine gustRoutine;

        IEnumerator CoGust(Vector3 wind, float dim, float seconds)
        {
            SetFlickerEnabled(false);
            SetFlameWind(wind);
            float t = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / seconds);
                // 一気に落ちて（0.08 秒）、ゆらぎながら戻る
                float drop = Mathf.Clamp01(t / 0.08f);
                float back = u * u * (3f - 2f * u);
                float flick = 1f + 0.25f * Mathf.Sin(t * 47f) * (1f - u);
                float k = Mathf.Lerp(1f, dim, drop) ;
                k = Mathf.Lerp(k, 1f, back) * flick;
                torchLight.intensity = resolvedLitIntensity * k;
                SetFlameWind(wind * (1f - back));
                yield return null;
            }
            torchLight.intensity = resolvedLitIntensity;
            SetFlameWind(Vector3.zero);
            SetFlickerEnabled(true);
            gustRoutine = null;
        }

        void SetFlameWind(Vector3 wind)
        {
            if (flames == null)
                return;
            for (int i = 0; i < flames.Length; i++)
            {
                if (flames[i] == null)
                    continue;
                ParticleSystem.ForceOverLifetimeModule f = flames[i].forceOverLifetime;
                bool on = wind.sqrMagnitude > 1e-4f;
                f.enabled = on;
                if (!on)
                    continue;
                f.space = ParticleSystemSimulationSpace.World;
                f.x = new ParticleSystem.MinMaxCurve(wind.x);
                f.y = new ParticleSystem.MinMaxCurve(wind.y);
                f.z = new ParticleSystem.MinMaxCurve(wind.z);
            }
        }

        /// <summary>光の色を寄せる（部屋が赤く染まる演出）。<paramref name="k"/>=0 で元の色。</summary>
        public void TintLight(Color c, float k)
        {
            EnsureInitialized();
            if (torchLight == null)
                return;
            if (baseColor.a < 0f)
                baseColor = torchLight.color;
            torchLight.color = Color.Lerp(new Color(baseColor.r, baseColor.g, baseColor.b, 1f), c, Mathf.Clamp01(k));
        }

        Color baseColor = new Color(0f, 0f, 0f, -1f);

        void SetFlameEmissionScale(float scale)
        {
            if (flames == null)
                return;

            for (int i = 0; i < flames.Length; i++)
            {
                if (flames[i] == null)
                    continue;

                ParticleSystem.EmissionModule emission = flames[i].emission;
                emission.rateOverTimeMultiplier = scale;
            }
        }

        void SetFlickerEnabled(bool enabled)
        {
            if (flicker != null)
                flicker.enabled = enabled;
        }

        /// <summary>
        /// 即座に消す。演出の開始前に部屋を暗くするために呼ぶ。
        /// 明滅も止めるので、この間 <c>Light.intensity</c> はこちらの管理下にある。
        /// </summary>
        public void ExtinguishImmediate()
        {
            EnsureInitialized();

            if (igniteRoutine != null)
            {
                StopCoroutine(igniteRoutine);
                igniteRoutine = null;
            }

            isLit = false;

            if (flicker != null)
                flicker.enabled = false;

            if (torchLight != null)
            {
                torchLight.intensity = 0f;
                torchLight.enabled = false;
            }

            SetFlamesActive(false);
        }

        /// <summary>
        /// 着火する。既に点いているなら何もしない。
        /// 立ち上がりで明るさを山なりに持ち上げてから定常へ落とし、最後に明滅へ引き渡す。
        /// </summary>
        public void Ignite()
        {
            EnsureInitialized();

            if (isLit)
                return;

            isLit = true;

            SetFlamesActive(true);
            SpawnIgniteVfx();

            if (torchLight == null)
                return;

            if (igniteRoutine != null)
                StopCoroutine(igniteRoutine);

            // 非アクティブなオブジェクトではコルーチンが回らない。
            // その場合は演出を諦めて即座に定常値へ置く（暗いままにするよりはるかにマシ）。
            if (!isActiveAndEnabled)
            {
                ApplySteadyLit();
                return;
            }

            igniteRoutine = StartCoroutine(CoIgnite());
        }

        /// <summary>演出を挟まず、点いた状態へ直行する。撃破後の復帰や、演出をスキップしたとき用。</summary>
        public void IgniteImmediate()
        {
            EnsureInitialized();

            if (igniteRoutine != null)
            {
                StopCoroutine(igniteRoutine);
                igniteRoutine = null;
            }

            isLit = true;
            SetFlamesActive(true);
            ApplySteadyLit();
        }

        IEnumerator CoIgnite()
        {
            float peak = resolvedLitIntensity * Mathf.Max(1f, igniteFlashMultiplier);
            float peakRange = baseRange * (1f + igniteRangeBoost);

            torchLight.enabled = true;
            torchLight.intensity = 0f;

            // --- 立ち上がり：0 → 山 ---
            float ramp = Mathf.Max(0.01f, igniteRampSeconds);
            float elapsed = 0f;
            while (elapsed < ramp)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / ramp);
                // 素早く立ち上げてから鈍らせる。線形だと「点いた」ではなく「明るくなった」に見える。
                float k = 1f - (1f - t) * (1f - t);
                torchLight.intensity = Mathf.Lerp(0f, peak, k);
                torchLight.range = Mathf.Lerp(baseRange, peakRange, k);
                yield return null;
            }

            // --- 減衰：山 → 定常 ---
            float decay = Mathf.Max(0.05f, igniteFlashDecaySeconds);
            elapsed = 0f;
            while (elapsed < decay)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / decay);
                float k = t * t;
                torchLight.intensity = Mathf.Lerp(peak, resolvedLitIntensity, k);
                torchLight.range = Mathf.Lerp(peakRange, baseRange, k);
                yield return null;
            }

            ApplySteadyLit();
            igniteRoutine = null;
        }

        /// <summary>定常の明るさへ置き、以降の <c>intensity</c> を明滅へ渡す。</summary>
        void ApplySteadyLit()
        {
            if (torchLight == null)
                return;

            torchLight.enabled = true;
            torchLight.intensity = resolvedLitIntensity;
            torchLight.range = baseRange;

            if (flicker != null)
            {
                flicker.Configure(resolvedLitIntensity);
                flicker.enabled = true;
            }
        }

        void SetFlamesActive(bool active)
        {
            if (flames != null)
            {
                foreach (ParticleSystem ps in flames)
                {
                    if (ps == null)
                        continue;

                    if (active)
                        ps.Play(true);
                    else
                        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }

            if (flameVisuals == null)
                return;

            foreach (GameObject go in flameVisuals)
                if (go != null)
                    go.SetActive(active);
        }

        void SpawnIgniteVfx()
        {
            if (igniteVfxPrefab == null)
                return;

            GameObject fx = Instantiate(igniteVfxPrefab, FlamePosition, transform.rotation);
            Destroy(fx, igniteVfxLifetimeSeconds);
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Vector3 p = FlamePosition;
            Gizmos.color = new Color(1f, 0.65f, 0.15f, 0.9f);
            Gizmos.DrawWireSphere(p, 0.25f);
            UnityEditor.Handles.color = Gizmos.color;
            UnityEditor.Handles.Label(p + Vector3.up * 0.4f, $"#{igniteOrder}");
        }
#endif
    }
}
