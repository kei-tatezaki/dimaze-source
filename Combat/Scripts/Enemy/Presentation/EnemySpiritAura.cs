using UnityEngine;

/// <summary>
/// 敵に「常時まとう妖気」を与える演出コンポーネント。
///
/// 狙い:
///   ゴロツキ → Banja → マジャーク という進化ラインを、見た目の一段階として読ませる。
///   ゴロツキは光らない（このコンポーネントを付けない）。Banja は常時ほのかに縁が光り、
///   マジャークは同じ構成のまま <see cref="tierScale"/> を上げるだけで格上に見えるようにしてある。
///   演出の中身は共有し、差は「強さ」だけに閉じ込める。
///
/// 駆動するもの（どれも任意。未設定なら黙って飛ばす）:
///   ・体のリム発光 …… SkinnedMeshRenderer に足した RogueAI/Combat/SpiritRim スロットの _Intensity
///   ・足元のオーラ粒子 …… emission.rateOverTime
///   ・接地リング …… _Intensity と回転
///
/// 強さは戦闘状態で3段に切り替わる。
///   Free（未発見） → Alert（気配を察知） → Engagement（交戦）
///   状態は <see cref="EnemyEngagementBrain"/> から取る。無ければ常に Free 扱い。
///
/// 実装上の注意:
///   ・マテリアルは複製しない。<see cref="MaterialPropertyBlock"/> 経由でしか触らない。
///     <see cref="EnemyHitFlash"/> も同じ流儀（Get → 書き換え → Set）なので互いを消さない。
///     実行順は EnemyHitFlash(120) の後ろ、130 に置いてある。
///   ・リムは「マテリアルスロットを1つ足して同じサブメッシュをもう一度描く」方式なので、
///     書き込み先はスロット番号を指定した MaterialPropertyBlock になる。
///     本体スロット（0番）の色には触らない。
///   ・死んだら即座に消す。<see cref="EnemyAshDissolveEffect"/> がマテリアルごと差し替えるので、
///     そこから先は触らない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(130)]
public sealed class EnemySpiritAura : MonoBehaviour
{
    const float Tau = Mathf.PI * 2f;

    [Header("妖気")]
    [Tooltip("発光色。Banja はテクスチャの差し色と同じマゼンタ #E700A8 を使う。")]
    [SerializeField, ColorUsage(false, true)] Color spiritColor = new(0.906f, 0f, 0.659f, 1f);

    [Tooltip("進化段階の強さ。ゴロツキ=0（未装着）、Banja=1、マジャーク=1.8 を想定。")]
    [SerializeField, Range(0f, 3f)] float tierScale = 1f;

    [Tooltip("状態が切り替わったときに、そこまで光量が移りきるまでの秒数。")]
    [SerializeField, Min(0.02f)] float heatBlendSeconds = 0.45f;

    [Tooltip("呼吸の振れ幅。0 で脈打たなくなる。")]
    [SerializeField, Range(0f, 1f)] float pulseDepth = 0.32f;

    [Header("体のリム発光")]
    [Tooltip("リム用マテリアルを足した Renderer。ふつうは体の SkinnedMeshRenderer。")]
    [SerializeField] Renderer rimRenderer;

    [Tooltip("リム用マテリアルが入っているスロット番号。ビルダーが設定する。")]
    [SerializeField, Min(0)] int rimMaterialIndex = 1;

    [SerializeField, Min(0f)] float rimIntensityFree = 1.1f;
    [SerializeField, Min(0f)] float rimIntensityAlert = 2.2f;
    [SerializeField, Min(0f)] float rimIntensityEngaged = 3.6f;

    [Header("足元のオーラ粒子")]
    [SerializeField] ParticleSystem[] auraSystems;
    [SerializeField, Min(0f)] float auraRateFree = 6f;
    [SerializeField, Min(0f)] float auraRateAlert = 13f;
    [SerializeField, Min(0f)] float auraRateEngaged = 24f;

    [Header("接地リング")]
    [SerializeField] Renderer groundRingRenderer;
    [SerializeField, Min(0f)] float ringIntensityFree = 0.45f;
    [SerializeField, Min(0f)] float ringIntensityAlert = 0.9f;
    [SerializeField, Min(0f)] float ringIntensityEngaged = 1.6f;
    [Tooltip("接地リングが1周する秒数。0 で回さない。")]
    [SerializeField] float ringSpinSeconds = 9f;

    static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    MaterialPropertyBlock _block;
    Health _health;
    EnemyEngagementBrain _brain;
    EnemyStance _stance;

    /// <summary>0=Free / 0.5=Alert / 1=Engagement。目標値へ徐々に寄せる。</summary>
    float _heat;
    float _phase;
    bool _applied;
    bool _shutDown;

    /// <summary>リム用スロットがあるかを調べた Renderer と、その結果。毎フレーム sharedMaterials を取ると配列が作られるので覚えておく。</summary>
    Renderer _rimCheckedFor;
    bool _rimSlotValid;

    /// <summary>外から段階を差し替える（進化・強化個体など）。</summary>
    public void SetTierScale(float value)
    {
        tierScale = Mathf.Clamp(value, 0f, 3f);
    }

    /// <summary>気の色（番人の第 2 段階で赤くするなど）。</summary>
    public Color SpiritColor
    {
        get => spiritColor;
        set => spiritColor = value;
    }

    public float TierScale => tierScale;

    void Awake()
    {
        _block = new MaterialPropertyBlock();
        _phase = Random.value;

        if (rimRenderer == null)
            rimRenderer = GetComponentInChildren<SkinnedMeshRenderer>(true);

        _health = GetComponent<Health>();
        if (_health == null)
            _health = GetComponentInParent<Health>();

        _brain = GetComponentInParent<EnemyEngagementBrain>();
        _stance = GetComponentInParent<EnemyStance>();
    }

    void OnEnable()
    {
        _shutDown = false;
        _heat = 0f;
    }

    void OnDisable()
    {
        ClearAll();
    }

    void LateUpdate()
    {
        if (_shutDown)
            return;

        // 死亡後は EnemyAshDissolveEffect がマテリアルを差し替えるので、こちらは手を引く。
        if (_health != null && _health.IsDead)
        {
            ClearAll();
            _shutDown = true;
            return;
        }

        float dt = Time.deltaTime;
        _heat = Mathf.MoveTowards(_heat, ResolveTargetHeat(), dt / heatBlendSeconds);

        // 昂ぶるほど速く脈打つ。
        _phase += dt * Mathf.Lerp(0.55f, 1.5f, _heat);
        if (_phase > 1f)
            _phase -= Mathf.Floor(_phase);

        float wave = Mathf.Sin(_phase * Tau);
        float soft = 0.5f + 0.5f * wave;                        // なめらかな呼吸
        float beat = Mathf.Pow(Mathf.Clamp01(wave), 8f);        // 交戦時の鋭い拍
        float pulse01 = Mathf.Lerp(soft, beat, _heat);
        float pulse = 1f + pulseDepth * (pulse01 * 2f - 1f);

        ApplyRim(pulse);
        ApplyAura();
        ApplyRing(pulse, dt);

        _applied = true;
    }

    /// <summary>0=Free / 0.5=Alert / 1=Engagement。</summary>
    float ResolveTargetHeat()
    {
        // 非敵対（中立）のうちは昂ぶらせない。睨み合いの前段が消えると格が下がって見える。
        if (_stance != null && _stance.IsNeutral)
            return 0f;

        if (_brain == null)
            return 0f;

        if (_brain.IsEngagement)
            return 1f;

        if (_brain.IsAlert)
            return 0.5f;

        return 0f;
    }

    float Stage(float free, float alert, float engaged)
    {
        return _heat <= 0.5f
            ? Mathf.Lerp(free, alert, _heat * 2f)
            : Mathf.Lerp(alert, engaged, (_heat - 0.5f) * 2f);
    }

    /// <summary>
    /// リム用マテリアルのスロットが実在するか。
    /// 無いのに番号指定で書くと、Unity が毎フレーム「index out of range」を出し続ける
    /// （リムを足していない作り直し中のモデルに、この部品だけ残っている場合など）。
    /// </summary>
    bool HasRimSlot()
    {
        if (rimRenderer == null)
            return false;

        if (_rimCheckedFor != rimRenderer)
        {
            _rimCheckedFor = rimRenderer;
            _rimSlotValid = rimMaterialIndex < rimRenderer.sharedMaterials.Length;
#if UNITY_EDITOR
            if (!_rimSlotValid)
            {
                Debug.LogWarning(
                    $"[EnemySpiritAura] '{name}' のリム用スロット {rimMaterialIndex} が '{rimRenderer.name}' にありません"
                    + $"（マテリアル {rimRenderer.sharedMaterials.Length} 個）。体のリム発光だけ飛ばします。", this);
            }
#endif
        }

        return _rimSlotValid;
    }

    void ApplyRim(float pulse)
    {
        if (!HasRimSlot())
            return;

        float intensity = Stage(rimIntensityFree, rimIntensityAlert, rimIntensityEngaged) * pulse * tierScale;

        rimRenderer.GetPropertyBlock(_block, rimMaterialIndex);
        _block.SetColor(GlowColorId, spiritColor);
        _block.SetFloat(IntensityId, intensity);
        rimRenderer.SetPropertyBlock(_block, rimMaterialIndex);
    }

    void ApplyAura()
    {
        if (auraSystems == null || auraSystems.Length == 0)
            return;

        float rate = Stage(auraRateFree, auraRateAlert, auraRateEngaged) * tierScale;

        for (int i = 0; i < auraSystems.Length; i++)
        {
            ParticleSystem ps = auraSystems[i];
            if (ps == null)
                continue;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = rate;
        }
    }

    void ApplyRing(float pulse, float dt)
    {
        if (groundRingRenderer == null)
            return;

        if (ringSpinSeconds > 0.01f)
            groundRingRenderer.transform.Rotate(0f, 0f, 360f / ringSpinSeconds * dt, Space.Self);

        float intensity = Stage(ringIntensityFree, ringIntensityAlert, ringIntensityEngaged) * pulse * tierScale;

        groundRingRenderer.GetPropertyBlock(_block);
        _block.SetColor(GlowColorId, spiritColor);
        _block.SetFloat(IntensityId, intensity);
        groundRingRenderer.SetPropertyBlock(_block);
    }

    void ClearAll()
    {
        if (!_applied)
            return;

        if (HasRimSlot())
        {
            rimRenderer.GetPropertyBlock(_block, rimMaterialIndex);
            _block.SetFloat(IntensityId, 0f);
            rimRenderer.SetPropertyBlock(_block, rimMaterialIndex);
        }

        if (groundRingRenderer != null)
        {
            groundRingRenderer.GetPropertyBlock(_block);
            _block.SetFloat(IntensityId, 0f);
            groundRingRenderer.SetPropertyBlock(_block);
        }

        if (auraSystems != null)
        {
            for (int i = 0; i < auraSystems.Length; i++)
            {
                ParticleSystem ps = auraSystems[i];
                if (ps == null)
                    continue;

                ParticleSystem.EmissionModule emission = ps.emission;
                emission.rateOverTime = 0f;
            }
        }

        _applied = false;
    }
}
