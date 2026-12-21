using UnityEngine;

/// <summary>
/// 壁の裂け目（P_WallCrack_*）から見える「外」を、壁の向き（方角）と層の高さで変える。
/// プレハブに最初から付けておく（実行時には足さない。WallCrackBuilder が付ける）。
///
/// <para>
/// ・<b>高さ</b>: 層（depth）が上がるほど _Altitude が上がる。外の景色は視線が下（雲海）へ向き、星が増え、
///   差し込む光は冷たく弱くなる。<br/>
/// ・<b>方角</b>: 外の景色は見る向き（世界の方角）でシェーダーが描き分ける（太陽・山・空の門・島）。
///   ここでは、太陽（M_CrackOutside の _SunAzimuth）に向いた窓ほど暖かく強い光が差し込み、反対側は冷たく弱い光にする。
/// </para>
/// 外の景色の面・光の筋・ほこりは MaterialPropertyBlock で上書きする（共有材質は書き換えない）。
/// </summary>
[DisallowMultipleComponent]
public sealed class WallCrackOutsideView : MonoBehaviour
{
    [Header("つなぐ先（プレハブの子）")]
    [SerializeField] Renderer outsideRenderer;
    [SerializeField] Renderer shaftRenderer;
    [SerializeField] ParticleSystemRenderer dustRenderer;
    [SerializeField] Light sunBeam;

    [Header("高さ")]
    [SerializeField, Min(1), Tooltip("この層で「いちばん高い」扱い（Altitude=1）")]
    int topDepth = 9;

    [Header("方角で変わる光（太陽に向いた窓 ↔ 反対側）")]
    [SerializeField] Color facingColor = new Color(1.00f, 0.80f, 0.58f);
    [SerializeField] Color awayColor = new Color(0.55f, 0.62f, 1.00f);
    [SerializeField, Tooltip("x=反対側, y=太陽側")] Vector2 beamIntensity = new Vector2(1.6f, 5.5f);
    [SerializeField, Tooltip("x=反対側, y=太陽側")] Vector2 shaftIntensity = new Vector2(0.15f, 0.42f);
    [SerializeField, Tooltip("x=反対側, y=太陽側")] Vector2 dustIntensity = new Vector2(0.5f, 1.1f);

    static readonly int AltitudeId = Shader.PropertyToID("_Altitude");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int SunAzimuthId = Shader.PropertyToID("_SunAzimuth");

    MaterialPropertyBlock _mpb;

    bool _started;
    void Start() { _started = true; Apply(); }
    void OnEnable() { if (_started) Apply(); }

    /// <summary>この裂け目の高さ（層）と向き（方角）から、外の景色と光を決め直す。</summary>
    public void Apply()
    {
        if (_mpb == null)
            _mpb = new MaterialPropertyBlock();

        int depth = WeaponRarityRules.ResolveCurrentDepth(transform);
        float altitude = Mathf.Clamp01(depth / (float)Mathf.Max(1, topDepth));

        // 外へ向かう向き（ローカル +Z が部屋の内側なので、外は -forward）。方角: 0=+Z, 90=+X
        Vector3 outward = -transform.forward;
        outward.y = 0f;
        float azimuth = outward.sqrMagnitude > 1e-4f ? Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg : 0f;

        float sunAzimuth = 110f;
        if (outsideRenderer != null && outsideRenderer.sharedMaterial != null && outsideRenderer.sharedMaterial.HasProperty(SunAzimuthId))
            sunAzimuth = outsideRenderer.sharedMaterial.GetFloat(SunAzimuthId);

        float facing = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(Mathf.DeltaAngle(azimuth, sunAzimuth) * Mathf.Deg2Rad));
        facing *= facing; // 太陽側に偏らせる
        float warmth = Mathf.Lerp(1f, 0.6f, altitude); // 高い所ほど夜に近く、光が冷たい

        if (outsideRenderer != null)
        {
            _mpb.Clear();
            _mpb.SetFloat(AltitudeId, altitude);
            _mpb.SetFloat(SeedId, Hash(transform.position));
            outsideRenderer.SetPropertyBlock(_mpb);
        }

        Color beam = Color.Lerp(awayColor, facingColor, facing * warmth);
        if (sunBeam != null)
        {
            sunBeam.color = beam;
            sunBeam.intensity = Mathf.Lerp(beamIntensity.x, beamIntensity.y, facing) * Mathf.Lerp(1f, 0.7f, altitude);
        }
        SetTintAndIntensity(shaftRenderer, beam, Mathf.Lerp(shaftIntensity.x, shaftIntensity.y, facing));
        SetTintAndIntensity(dustRenderer, beam, Mathf.Lerp(dustIntensity.x, dustIntensity.y, facing));
    }

    void SetTintAndIntensity(Renderer r, Color tint, float intensity)
    {
        if (r == null)
            return;
        _mpb.Clear();
        _mpb.SetColor(TintId, tint);
        _mpb.SetFloat(IntensityId, intensity);
        r.SetPropertyBlock(_mpb);
    }

    /// <summary>位置から 0..40 の値（雲のパターンを裂け目ごとにずらす）。</summary>
    static float Hash(Vector3 p)
    {
        unchecked
        {
            int h = (Mathf.RoundToInt(p.x * 3f) * 73856093) ^ (Mathf.RoundToInt(p.z * 3f) * 19349663) ^ (Mathf.RoundToInt(p.y * 3f) * 83492791);
            return (h & 0xFFFF) / 65535f * 40f;
        }
    }
}
