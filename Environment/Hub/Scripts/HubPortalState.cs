using UnityEngine;

/// <summary>
/// 拠点のポータル 1 基の開閉。設計 Docs/Hub_ShopScene_Design.md §4-2 rev.4 / §4-11。
///
/// <para>
/// <b>リングと台座（機械）は常設で、消えるのは波紋（異空間）だけ。</b>
/// 機械は塔に据え付けられているので動かない。異空間だけが来たり去ったりする。
/// </para>
///
/// <para>
/// この開閉が拠点の道案内そのものになっている。設計 §4-2 の理由づけは
/// <b>「機械の出力は 1 つ分しかない ＝ 光っている導管は常に 1 本」</b>で、
/// その結果<b>拠点に紫は 1 箇所しか存在しない</b>。紫を見つければそれが出口、という状態が
/// 例外なく成立するので、案内表示が要らなくなる。
/// 両方開いていると、この設計は丸ごと成立しない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class HubPortalState : MonoBehaviour
{
    [Header("異空間（消える側）")]
    [Tooltip("波紋の親。空なら子から \"Gate\" を探す。リングと台座はここに含めないこと。")]
    [SerializeField] Transform gateVisual;

    [Header("機械（残る側）")]
    [Tooltip("このポータルへ伸びる導管。開いている側だけが光る（§4-11）。")]
    [SerializeField] Renderer[] conduitRenderers;

    [Header("音の位置")]
    [Tooltip("閉じる／開く音を鳴らす位置。空なら自分の位置。")]
    [SerializeField] Transform soundAnchor;

    [Header("演出")]
    [SerializeField, Min(0.05f)] float closeSeconds = 0.45f;
    [SerializeField, Min(0.05f)] float openSeconds = 0.55f;

    [Tooltip("導管が光るときの色。異空間の紫（§4-3「紫は異空間専用」）。")]
    [ColorUsage(false, true)]
    [SerializeField] Color conduitEmission = new(2.6f, 0.35f, 3.4f, 1f);

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    MaterialPropertyBlock _mpb;
    Vector3 _openScale = Vector3.one;
    float _t;          // 0 = 閉じている / 1 = 開いている
    float _target;
    bool _initialised;

    public bool IsOpen => _target > 0.5f;

    /// <summary>閉じる／開く音を鳴らす位置。</summary>
    public Vector3 SoundPoint => soundAnchor != null ? soundAnchor.position : transform.position;

    void Awake() => EnsureInit();

    void EnsureInit()
    {
        if (_initialised)
            return;

        _initialised = true;
        _mpb = new MaterialPropertyBlock();

        if (gateVisual == null)
            gateVisual = transform.Find("Gate");

        if (gateVisual != null)
        {
            // プレハブでの大きさを「開いた状態」として覚える。1 と決め打ちしない。
            Vector3 s = gateVisual.localScale;
            if (s.sqrMagnitude > 0.0001f)
                _openScale = s;
        }
    }

    /// <param name="instant">true なら演出せず即座に反映。再開時の初期状態づくり用。</param>
    public void SetOpen(bool open, bool instant = false)
    {
        EnsureInit();
        _target = open ? 1f : 0f;

        if (instant)
        {
            _t = _target;
            Apply();
        }
    }

    void Update()
    {
        if (Mathf.Approximately(_t, _target))
            return;

        float dur = _target > _t ? openSeconds : closeSeconds;
        _t = Mathf.MoveTowards(_t, _target, Time.unscaledDeltaTime / Mathf.Max(0.01f, dur));
        Apply();
    }

    void Apply()
    {
        if (gateVisual != null)
        {
            bool visible = _t > 0.001f;
            if (gateVisual.gameObject.activeSelf != visible)
                gateVisual.gameObject.SetActive(visible);

            if (visible)
            {
                // 波紋は「開く」ときに広がる。縦方向は潰さない（板が寝て見えるのを避ける）。
                float k = Mathf.SmoothStep(0f, 1f, _t);
                gateVisual.localScale = new Vector3(_openScale.x * k, _openScale.y * k, _openScale.z);
            }
        }

        ApplyConduit(_t);
    }

    /// <summary>導管の発光。共有マテリアルを書き換えると全部の金属が光るので、必ず MPB で個体だけ塗る。</summary>
    void ApplyConduit(float amount01)
    {
        if (conduitRenderers == null)
            return;

        Color c = conduitEmission * Mathf.Clamp01(amount01);
        for (int i = 0; i < conduitRenderers.Length; i++)
        {
            Renderer r = conduitRenderers[i];
            if (r == null)
                continue;

            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(EmissionColorId, c);
            r.SetPropertyBlock(_mpb);
        }
    }

    /// <summary>受け渡し中に導管だけを先に光らせる／消すための直接指定。</summary>
    public void SetConduitGlow(float amount01)
    {
        EnsureInit();
        ApplyConduit(amount01);
    }

#if UNITY_EDITOR
    /// <summary>エディタから配線するための入口。</summary>
    public void EditorConfigure(Transform gate, Renderer[] conduits, Transform anchor)
    {
        gateVisual = gate;
        conduitRenderers = conduits;
        soundAnchor = anchor;
    }
#endif
}
