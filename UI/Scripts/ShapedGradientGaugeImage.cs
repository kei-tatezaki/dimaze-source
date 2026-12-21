using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 形スプライト 1 枚 + UI シェーダーで、平行四辺形ゲージに横グラデと fill 量を描画する。
/// Mask / 子 Fill / Image.Filled は使わない。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
public class ShapedGradientGaugeImage : MonoBehaviour
{
    static readonly int ColorLeftId = Shader.PropertyToID("_ColorLeft");
    static readonly int ColorRightId = Shader.PropertyToID("_ColorRight");
    static readonly int FillRatioId = Shader.PropertyToID("_FillRatio");
    static readonly int FillMinXId = Shader.PropertyToID("_FillMinX");
    static readonly int FillMaxXId = Shader.PropertyToID("_FillMaxX");
    static readonly int SheenStrengthId = Shader.PropertyToID("_SheenStrength");
    static readonly int BandMinYId = Shader.PropertyToID("_BandMinY");
    static readonly int BandMaxYId = Shader.PropertyToID("_BandMaxY");
    static readonly int BevelId = Shader.PropertyToID("_Bevel");
    static readonly int TickCountId = Shader.PropertyToID("_TickCount");
    static readonly int EdgeGlowId = Shader.PropertyToID("_EdgeGlow");

    [SerializeField] Material gaugeMaterial;
    [SerializeField, Range(0f, 1f)] float fillMinX;
    [SerializeField, Range(0f, 1f)] float fillMaxX = 1f;
    [SerializeField, Range(0f, 1f)] float sheenStrength = 0.35f;

    [Header("帯の立体感（2026-10-26）")]
    [Tooltip("形スプライトの中で帯（溝）が占める縦の範囲（0〜1、下が 0）。ツヤと陰はこの中で付く。")]
    [SerializeField, Range(0f, 1f)] float bandMinY;
    [SerializeField, Range(0f, 1f)] float bandMaxY = 1f;
    [Tooltip("下を沈めて上端に光の線を引く強さ。0 で以前と同じ平らな帯。")]
    [SerializeField, Range(0f, 1f)] float bevel;
    [Tooltip("目盛りの区切り数。4 なら 25% ごと。0 で無し。")]
    [SerializeField, Min(0)] int tickCount;
    [Tooltip("減っているとき、先端に明るい線を出す強さ。")]
    [SerializeField, Range(0f, 1f)] float frontEdgeGlow;

    Image _image;
    Material _runtimeMaterial;
    float _fillRatio = 1f;

    public Image Image => _image != null ? _image : (_image = GetComponent<Image>());
    public float FillRatio => _fillRatio;

    void Awake() => EnsureMaterial();

    void OnDestroy()
    {
        if (_runtimeMaterial != null)
            Destroy(_runtimeMaterial);
    }

    public void SetRatio(float ratio)
    {
        _fillRatio = Mathf.Clamp01(ratio);
        PushToMaterial();
    }

    public void ApplyToneGradient(Color tone)
    {
        HpBarGradientFill.ResolveGradientEndpoints(tone, out Color left, out Color right);
        SetGradient(left, right);
    }

    public void ApplyMagicToneGradient(Color tone)
    {
        tone.a = 1f;
        Color left = Color.Lerp(new Color(0.22f, 0.08f, 0.42f, 1f), tone, 0.35f);
        Color right = Color.Lerp(new Color(0.72f, 0.52f, 1f, 1f), tone, 0.25f);
        SetGradient(left, right);
    }

    public void SetVisual(float ratio, Color tone, bool magicTone = false)
    {
        _fillRatio = Mathf.Clamp01(ratio);
        if (magicTone)
            ApplyMagicToneGradient(tone);
        else
            ApplyToneGradient(tone);
        PushToMaterial();
    }

    /// <summary>
    /// グラデの両端を直接指定する。被弾・スタミナ消費の一瞬の発光など、
    /// tone 経由の色分類を通さずに色を差し込みたいときに使う。
    /// </summary>
    public void SetGradientEndpoints(Color left, Color right) => SetGradient(left, right);

    /// <summary>先端の光る線を上書きする（削れ跡の帯など、先端を光らせたくない複製用）。</summary>
    public void SetFrontEdgeGlow(float strength)
    {
        frontEdgeGlow = Mathf.Clamp01(strength);
        PushToMaterial();
    }

    void SetGradient(Color left, Color right)
    {
        EnsureMaterial();
        if (_runtimeMaterial == null)
            return;

        _runtimeMaterial.SetColor(ColorLeftId, left);
        _runtimeMaterial.SetColor(ColorRightId, right);
        _runtimeMaterial.SetFloat(SheenStrengthId, sheenStrength);
        PushToMaterial();
        Image.SetMaterialDirty();
    }

    void PushToMaterial()
    {
        if (_runtimeMaterial == null)
            return;

        float minX = Mathf.Min(fillMinX, fillMaxX);
        float maxX = Mathf.Max(fillMinX, fillMaxX);
        if (maxX - minX < 0.001f)
            maxX = minX + 0.001f;

        _runtimeMaterial.SetFloat(FillMinXId, minX);
        _runtimeMaterial.SetFloat(FillMaxXId, maxX);
        _runtimeMaterial.SetFloat(FillRatioId, _fillRatio);
        _runtimeMaterial.SetFloat(SheenStrengthId, sheenStrength);
        _runtimeMaterial.SetFloat(BandMinYId, Mathf.Min(bandMinY, bandMaxY));
        _runtimeMaterial.SetFloat(BandMaxYId, Mathf.Max(bandMaxY, bandMinY + 0.001f));
        _runtimeMaterial.SetFloat(BevelId, bevel);
        _runtimeMaterial.SetFloat(TickCountId, tickCount);
        _runtimeMaterial.SetFloat(EdgeGlowId, frontEdgeGlow);
        Image.SetMaterialDirty();
    }

    void EnsureMaterial()
    {
        if (_image == null)
            _image = GetComponent<Image>();

        if (_runtimeMaterial != null)
            return;

        Material source = gaugeMaterial;
        if (source == null)
        {
            Shader shader = Shader.Find("UI/ShapedGradientGauge");
            if (shader == null)
                return;

            _runtimeMaterial = new Material(shader);
        }
        else
        {
            _runtimeMaterial = Instantiate(source);
        }

        _image.material = _runtimeMaterial;
        _image.type = Image.Type.Simple;
        _image.color = Color.white;
        PushToMaterial();
    }

    public static ShapedGradientGaugeImage FindOnSlider(Transform sliderRoot, params string[] gaugeNames)
    {
        if (sliderRoot == null)
            return null;

        for (int i = 0; i < gaugeNames.Length; i++)
        {
            Transform gauge = sliderRoot.Find(gaugeNames[i]);
            if (gauge == null)
                continue;

            ShapedGradientGaugeImage found = gauge.GetComponent<ShapedGradientGaugeImage>();
            if (found != null)
                return found;
        }

        return sliderRoot.GetComponentInChildren<ShapedGradientGaugeImage>(true);
    }
}
