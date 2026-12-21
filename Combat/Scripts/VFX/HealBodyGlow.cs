using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 回復した瞬間に、キャラの体を回復色で一瞬光らせる。
///
/// <para>
/// 見え方: 足元から頭へ光の帯が抜ける（湧き上がる回復 VFX と同じ向き）＋ 縁が光る ＋ 薄く全体が色づき、すっと引く。
/// 乱戦・遠目で粒が見えなくても「今回復した」と体で分かるようにするためのもの。
/// </para>
///
/// <para>
/// 仕組み: <c>DIMAZE/Character</c> シェーダの <c>_HealGlow</c> / <c>_HealSweep</c> を MaterialPropertyBlock で渡す。
/// マテリアルは複製しない。GetPropertyBlock → 自分の値だけ書く → SetPropertyBlock なので、
/// <see cref="GateRevealMask"/> や <see cref="EnemyHitFlash"/> が同じ Renderer に書いた値は消さない。
/// ほかのシェーダのマテリアルには効かない（プロパティが無いので無視される）。
/// </para>
///
/// 使い方: <see cref="Play(Transform, Settings)"/> を呼ぶだけ。コンポーネントは初回に自動で付く。
/// </summary>
[DisallowMultipleComponent]
public sealed class HealBodyGlow : MonoBehaviour
{
    [System.Serializable]
    public struct Settings
    {
        [Tooltip("OFF で体を光らせない。")]
        public bool enabled;

        [Tooltip("光の色。回復数字の緑と揃える。")]
        public Color color;

        [Tooltip("光の強さ（縁と帯の明るさ）。1 前後。")]
        [Range(0f, 3f)] public float intensity;

        [Tooltip("体全体の塗りの量。上げるほどベタっと緑になる。0.15〜0.3 くらい。")]
        [Range(0f, 1f)] public float fill;

        [Tooltip("光が出て引くまでの秒数。")]
        [Min(0.1f)] public float seconds;

        [Tooltip("光の帯が足元から頭の上まで抜けるのにかかる割合（seconds に対する 0〜1）。")]
        [Range(0.1f, 1f)] public float sweepPortion;

        public static Settings Small => new Settings
        {
            enabled = true,
            color = new Color(1f, 0.30f, 0.28f, 1f),
            intensity = 0.45f,
            fill = 0.08f,
            seconds = 0.7f,
            sweepPortion = 0.6f,
        };

        public static Settings Large => new Settings
        {
            enabled = true,
            color = new Color(1f, 0.30f, 0.28f, 1f),
            intensity = 0.65f,
            fill = 0.12f,
            seconds = 1.1f,
            sweepPortion = 0.55f,
        };
    }

    const string SupportedShaderName = "DIMAZE/Character";

    static readonly int GlowId = Shader.PropertyToID("_HealGlow");
    static readonly int SweepId = Shader.PropertyToID("_HealSweep");

    readonly List<Renderer> _renderers = new List<Renderer>(16);
    MaterialPropertyBlock _block;
    CharacterController _cc;

    Settings _settings;
    float _timer = -1f;
    bool _applied;

    /// <summary>対象の体を光らせる。連続で呼ばれたら最初から光り直す。</summary>
    public static void Play(Transform target, Settings settings)
    {
        if (target == null || !settings.enabled || settings.intensity <= 0f)
            return;

        HealBodyGlow glow = target.GetComponent<HealBodyGlow>();
        if (glow == null)
            glow = target.gameObject.AddComponent<HealBodyGlow>();

        glow.Begin(settings);
    }

    void Awake()
    {
        _block = new MaterialPropertyBlock();
        _cc = GetComponent<CharacterController>();
        if (_cc == null)
            _cc = GetComponentInChildren<CharacterController>(true);
    }

    void OnDisable() => Clear();

    void Begin(Settings settings)
    {
        CollectRenderers();
        _settings = settings;
        _timer = 0f;
    }

    void CollectRenderers()
    {
        _renderers.Clear();
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            if (!UsesSupportedShader(r))
                continue;

            _renderers.Add(r);
        }
    }

    static bool UsesSupportedShader(Renderer r)
    {
        foreach (Material m in r.sharedMaterials)
        {
            if (m != null && m.shader != null && m.shader.name == SupportedShaderName)
                return true;
        }

        return false;
    }

    void LateUpdate()
    {
        if (_timer < 0f)
            return;

        // 粒（ParticleSystem）と同じ時計。ヒットストップやポーズで粒が止まるなら光も止まる。
        _timer += Time.timeScale > 0f ? Time.deltaTime : GameplayWorldPause.DeltaTime; // 取得演出（時間停止中）でも光を消していく。メニュー中は止まる

        float duration = Mathf.Max(0.1f, _settings.seconds);
        if (_timer >= duration)
        {
            Clear();
            return;
        }

        float t = _timer / duration;

        // 立ち上がりは一瞬（最初の 8%）、あとは尾を引いて消える。
        float envelope = t < 0.08f ? t / 0.08f : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.08f) / 0.92f);

        // 帯は足元の少し下 → 頭の少し上へ。ease-out で最初が速い（湧き上がる勢い）。
        float bottom = transform.position.y;
        float height = _cc != null ? _cc.height * Mathf.Abs(transform.lossyScale.y) : 1.8f;
        float sweepT = Mathf.Clamp01(t / Mathf.Max(0.05f, _settings.sweepPortion));
        sweepT = 1f - (1f - sweepT) * (1f - sweepT);
        float bandY = Mathf.Lerp(bottom - 0.2f, bottom + height + 0.3f, sweepT);
        float bandStrength = (1f - sweepT * 0.6f) * 1.1f;

        Color c = _settings.color * (_settings.intensity * envelope);
        var glow = new Vector4(c.r, c.g, c.b, _settings.fill);
        var sweep = new Vector4(bandY, height * 0.18f, bandStrength, 0f);

        Apply(glow, sweep);
    }

    void Apply(Vector4 glow, Vector4 sweep)
    {
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            if (r == null)
                continue;

            r.GetPropertyBlock(_block);
            _block.SetVector(GlowId, glow);
            _block.SetVector(SweepId, sweep);
            r.SetPropertyBlock(_block);
        }

        _applied = true;
    }

    void Clear()
    {
        _timer = -1f;
        if (!_applied)
            return;

        Apply(Vector4.zero, Vector4.zero);
        _applied = false;
    }
}
