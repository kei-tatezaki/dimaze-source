using UnityEngine;

/// <summary>
/// 上下の牙が噛み合うエフェクト（ポケモンの「かみつく」型）。牙は 3D メッシュ。
///
/// 見た目の要点は3つ。ここを外すと「牙が並んでいるだけ」になる。
/// ・**開いた状態で出てくる**。いきなり閉じた形で出すと噛んだように見えない
/// ・**ヒンジで回す**。上下に平行移動させると顎ではなく門が閉まる絵になる
/// ・**閉じ切ってから消える**。閉じながら消すと当たった手応えが消える
///
/// 生成は <c>SpiderBiteVfxBuilder</c>（Tools → RogueAI → かみつきエフェクトを生成）。
/// </summary>
[DisallowMultipleComponent]
public sealed class BiteFangsVfx : MonoBehaviour
{
    [Header("顎（ヒンジ）")]
    [SerializeField] Transform upperJaw;
    [SerializeField] Transform lowerJaw;
    [Tooltip("開いているときの顎の角度（片側）。")]
    [SerializeField, Range(0f, 80f)] float openAngle = 34f;
    [Tooltip("開いているとき、顎全体を後ろへ引く量。噛みつく前の「溜め」に見える。")]
    [SerializeField, Min(0f)] float openPullBack = 0.22f;

    [Header("時間")]
    [Tooltip("出現から閉じ切るまで。短いほど噛んだ感じになる。")]
    [SerializeField, Min(0.02f)] float closeSeconds = 0.13f;
    [Tooltip("閉じ切ってから消え始めるまでの静止。")]
    [SerializeField, Min(0f)] float holdSeconds = 0.07f;
    [SerializeField, Min(0.02f)] float fadeSeconds = 0.18f;
    [Tooltip("出現時に少し大きく出てから縮む量。0 で無効。")]
    [SerializeField, Range(0f, 0.6f)] float popScale = 0.16f;

    [Header("見た目")]
    [SerializeField] Renderer[] fangRenderers;
    [SerializeField] Renderer centerGlow;
    [SerializeField] Color fangColor = new(0.98f, 0.94f, 0.86f, 1f);
    [SerializeField] Color fangEmission = new(1f, 0.46f, 0.14f, 1f);
    [Tooltip("閉じ切る瞬間の発光の強さ。溜め中はこれより暗い。")]
    [SerializeField, Min(0f)] float emissionPeak = 4.2f;
    [SerializeField] Color glowColor = new(1f, 0.55f, 0.18f, 1f);

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorLegacyId = Shader.PropertyToID("_Color");
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    MaterialPropertyBlock _mpb;
    Vector3 _upperHome;
    Vector3 _lowerHome;
    Vector3 _baseScale;
    float _elapsed;
    float _total;
    float _openHold;   // 開いたまま止まる秒数（2026-11-15 本人「牙を出してすぐに噛むんじゃなくて少し止まる様に」）

    void Awake()
    {
        _mpb = new MaterialPropertyBlock();
        _baseScale = transform.localScale;
        if (upperJaw != null) _upperHome = upperJaw.localPosition;
        if (lowerJaw != null) _lowerHome = lowerJaw.localPosition;
        _total = closeSeconds + holdSeconds + fadeSeconds;
    }

    void OnEnable()
    {
        _elapsed = 0f;
        Apply(0f);
    }

    /// <summary>指定の位置・向きで再生して、終わったら自分で消える。</summary>
    public static BiteFangsVfx Play(BiteFangsVfx prefab, Vector3 position, Quaternion rotation, float scale = 1f)
    {
        if (prefab == null)
            return null;

        BiteFangsVfx vfx = Instantiate(prefab, position, rotation);
        vfx.transform.localScale = prefab.transform.localScale * Mathf.Max(0.01f, scale);
        return vfx;
    }

    /// <summary>
    /// 開いた牙を openHoldSeconds だけ見せて止め、それから噛み合わせる。
    /// 噛みつきの当たりは、この後 openHoldSeconds 経ってから出すこと（閉じる瞬間と当たりをそろえる）。
    /// </summary>
    public static BiteFangsVfx PlayWithHold(BiteFangsVfx prefab, Vector3 position, Quaternion rotation, float scale, float openHoldSeconds)
    {
        BiteFangsVfx vfx = Play(prefab, position, rotation, scale);
        if (vfx != null)
        {
            vfx._openHold = Mathf.Max(0f, openHoldSeconds);
            vfx._total = vfx._openHold + vfx.closeSeconds + vfx.holdSeconds + vfx.fadeSeconds;
            vfx._elapsed = 0f;
            vfx.Apply(0f);
        }
        return vfx;
    }

    void Update()
    {
        _elapsed += Time.deltaTime;
        if (_elapsed >= _total)
        {
            Destroy(gameObject);
            return;
        }

        Apply(_elapsed);
    }

    void Apply(float t)
    {
        // 開いたまま止まっている間: 顎は開き切り、少し震えて、だんだん光が強まる（もうすぐ閉じる）
        float holdK = _openHold > 0.001f ? Mathf.Clamp01(t / _openHold) : 1f;
        float tremble = (_openHold > 0.001f && t < _openHold) ? Mathf.Sin(t * 70f) * 1.5f * holdK : 0f;
        t = Mathf.Max(0f, t - _openHold);
        float closeT = closeSeconds > 0.001f ? Mathf.Clamp01(t / closeSeconds) : 1f;
        // 速く入って最後に詰める。等速だと機械の口になる
        float eased = 1f - (1f - closeT) * (1f - closeT) * (1f - closeT);
        float open = 1f - eased;

        // 顎はヒンジ回転。開いているときは少し後ろへ引く
        if (upperJaw != null)
        {
            upperJaw.localRotation = Quaternion.Euler(-openAngle * open - tremble, 0f, 0f);
            upperJaw.localPosition = _upperHome + Vector3.back * (openPullBack * open);
        }
        if (lowerJaw != null)
        {
            lowerJaw.localRotation = Quaternion.Euler(openAngle * open + tremble, 0f, 0f);
            lowerJaw.localPosition = _lowerHome + Vector3.back * (openPullBack * open);
        }

        float pop = 1f + popScale * (1f - eased);
        transform.localScale = _baseScale * pop;

        float fadeStart = closeSeconds + holdSeconds;
        float alpha = t <= fadeStart
            ? 1f
            : 1f - Mathf.Clamp01((t - fadeStart) / Mathf.Max(0.001f, fadeSeconds));

        // 牙: 噛み合う瞬間に一番光る
        Color body = fangColor;
        body.a *= alpha;
        Color emis = fangEmission * (emissionPeak * Mathf.Lerp(0.25f, 1f, eased) * Mathf.Lerp(0.6f, 1f, holdK) * alpha);
        if (fangRenderers != null)
        {
            for (int i = 0; i < fangRenderers.Length; i++)
            {
                Renderer r = fangRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, body);
                _mpb.SetColor(ColorLegacyId, body);
                _mpb.SetColor(EmissionId, emis);
                r.SetPropertyBlock(_mpb);
            }
        }

        if (centerGlow != null)
        {
            Color g = glowColor;
            g.a *= alpha * Mathf.Lerp(0.1f, 1f, eased);
            centerGlow.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, g);
            _mpb.SetColor(ColorLegacyId, g);
            centerGlow.SetPropertyBlock(_mpb);
        }
    }

    /// <summary>ビルダーから配線するとき用。</summary>
    public void Configure(Transform upper, Transform lower, Renderer[] fangs, Renderer glow)
    {
        upperJaw = upper;
        lowerJaw = lower;
        fangRenderers = fangs;
        centerGlow = glow;
    }
}
