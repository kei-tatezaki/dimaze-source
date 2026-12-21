using UnityEngine;

/// <summary>
/// ダッシュ（Shift ブースト）中の走行 VFX を制御する。
///
/// VFX は実行時に生成せず、あらかじめプレイヤーの子として配置しておいたものを使う。
/// 位置・向き・大きさはその子オブジェクトの Transform そのものなので、
/// Scene ビューで掴んで動かせばそれが最終的な見た目になる。
///
/// eff_ran 系は「ローカル XY 平面のリングから湧いた粒子を forceOverLifetime でローカル +Z へ吹き飛ばす」構造。
/// つまり子オブジェクトの <b>+Z（青軸）が粒子の飛ぶ向き</b>。
/// 後方トレイルなら体の後ろへ、カメラ突き抜けなら手前へ向ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerSprintVfx : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] SimplePlayerController controller;
    [Tooltip("プレイヤーの子に置いてある走行 VFX 本体。位置・向き・大きさはこのオブジェクトの Transform で決める。")]
    [SerializeField] Transform vfxObject;

    [Header("フェード")]
    [Tooltip("0→最大までの立ち上がり時間（秒）。")]
    [SerializeField, Min(0f)] float fadeInSeconds = 0.12f;
    [Tooltip("最大→0 までの立ち下がり時間（秒）。")]
    [SerializeField, Min(0f)] float fadeOutSeconds = 0.25f;
    [Tooltip("この値未満の強さでは発生を完全に止める。")]
    [SerializeField, Range(0f, 0.5f)] float cutoffIntensity = 0.04f;

    [Header("量")]
    [Tooltip("煙（eff_smoke 等）の発生量倍率。")]
    [SerializeField, Range(0f, 4f)] float smokeAmount = 1f;
    [Tooltip("速度線（eff_parline 等）の発生量倍率。")]
    [SerializeField, Range(0f, 4f)] float speedLineAmount = 1f;
    [Tooltip("名前にこれを含む ParticleSystem を「速度線」として扱う。")]
    [SerializeField] string speedLineNameKeyword = "line";

    [Header("速度線の連続化")]
    [Tooltip("ON: 速度線の duration を下の値へ上書きして、走行中ずっと出るようにする。")]
    [SerializeField] bool makeSpeedLinesContinuous = true;
    [Tooltip("速度線のバースト間隔（秒）。元は 2 秒なので、そのままだと滅多に出ない。")]
    [SerializeField, Range(0.03f, 1f)] float speedLineBurstInterval = 0.15f;

    [Header("デバッグ")]
    [Tooltip("ON: ダッシュ状態に関係なく常に最大強度で再生する（位置合わせ用）。")]
    [SerializeField] bool previewAlwaysOn;

    sealed class TrackedSystem
    {
        public ParticleSystem System;
        public bool IsSpeedLine;
        public float[] BaseBurstCounts;
        public float BaseRateOverTime;
    }

    TrackedSystem[] _tracked;
    float _intensity;
    bool _emitting;

    void Reset()
    {
        controller = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>(true);
    }

    void Awake()
    {
        if (controller == null)
            controller = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>(true);

        CacheSystems();
        SetEmitting(false);
        ApplyIntensity(0f);
    }

    void CacheSystems()
    {
        if (vfxObject == null)
        {
            _tracked = System.Array.Empty<TrackedSystem>();
            return;
        }

        if (!vfxObject.gameObject.activeSelf)
            vfxObject.gameObject.SetActive(true);

        ParticleSystem[] systems = vfxObject.GetComponentsInChildren<ParticleSystem>(true);
        _tracked = new TrackedSystem[systems.Length];

        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            var entry = new TrackedSystem
            {
                System = ps,
                IsSpeedLine = !string.IsNullOrEmpty(speedLineNameKeyword)
                    && ps.name.IndexOf(speedLineNameKeyword, System.StringComparison.OrdinalIgnoreCase) >= 0,
            };

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;

            ParticleSystem.EmissionModule emission = ps.emission;
            entry.BaseRateOverTime = emission.rateOverTime.constant;
            entry.BaseBurstCounts = new float[emission.burstCount];
            for (int b = 0; b < emission.burstCount; b++)
                entry.BaseBurstCounts[b] = emission.GetBurst(b).count.constant;

            // 速度線は元 duration が長すぎて滅多に発火しないので、間隔を詰める。
            if (entry.IsSpeedLine && makeSpeedLinesContinuous)
                main.duration = Mathf.Max(0.03f, speedLineBurstInterval);

            _tracked[i] = entry;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    void LateUpdate()
    {
        // 時間を止める演出が始まったら、出ている粒も含めてすぐ消す（粒が空中に止まって残るため）。2026-10-21
        if (!previewAlwaysOn && SimplePlayerController.IsFrozenPresentation)
        {
            if (_emitting || _intensity > 0f)
            {
                _intensity = 0f;
                _emitting = false;
                if (_tracked != null)
                    for (int i = 0; i < _tracked.Length; i++)
                        _tracked[i]?.System?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            return;
        }

        float target = previewAlwaysOn
            ? 1f
            : controller != null ? Mathf.Clamp01(controller.SprintVfxIntensity01) : 0f;

        float rate = target > _intensity
            ? (fadeInSeconds <= 0f ? 1f : Time.deltaTime / fadeInSeconds)
            : (fadeOutSeconds <= 0f ? 1f : Time.deltaTime / fadeOutSeconds);

        _intensity = Mathf.MoveTowards(_intensity, target, Mathf.Max(rate, 0.0001f));

        bool shouldEmit = _intensity > cutoffIntensity;
        if (shouldEmit != _emitting)
            SetEmitting(shouldEmit);

        if (_emitting)
            ApplyIntensity(_intensity);
    }

    void SetEmitting(bool on)
    {
        _emitting = on;
        if (_tracked == null)
            return;

        for (int i = 0; i < _tracked.Length; i++)
        {
            ParticleSystem ps = _tracked[i]?.System;
            if (ps == null)
                continue;

            if (on)
            {
                if (!ps.isPlaying)
                    ps.Play(true);
            }
            else
            {
                // 出ている粒子はそのまま消えるまで残す（プツンと消えないように）。
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }

    /// <summary>この VFX はバースト駆動なので、バースト個数と rate を強度で割り増しする。</summary>
    void ApplyIntensity(float intensity01)
    {
        if (_tracked == null)
            return;

        for (int i = 0; i < _tracked.Length; i++)
        {
            TrackedSystem entry = _tracked[i];
            if (entry?.System == null)
                continue;

            float amount = intensity01 * (entry.IsSpeedLine ? speedLineAmount : smokeAmount);
            ParticleSystem.EmissionModule emission = entry.System.emission;

            if (entry.BaseRateOverTime > 0f)
                emission.rateOverTime = entry.BaseRateOverTime * amount;

            for (int b = 0; b < entry.BaseBurstCounts.Length && b < emission.burstCount; b++)
            {
                ParticleSystem.Burst burst = emission.GetBurst(b);
                float scaled = entry.BaseBurstCounts[b] * amount;
                // 強度が低いときに 0 個へ落ちて完全に消えないよう、下限1個を残す。
                burst.count = Mathf.Max(1f, Mathf.Round(scaled));
                emission.SetBurst(b, burst);
            }
        }
    }
}
