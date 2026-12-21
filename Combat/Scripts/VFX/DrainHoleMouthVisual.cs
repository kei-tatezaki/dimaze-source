using UnityEngine;

/// <summary>
/// ドレインホールの口を「穴」に見せ、飲み込んだ瞬間を派手にする層（2026-10-08）。
///
/// 1. 口に黒い円盤と、渦を巻いて光る縁を置く（板 2 枚。粒は使わない）。
///    渦が開いている大きさに合わせて広がり、閉じたら 0.1 秒で消える ―― 渦より長く残るものは何も出さない。
/// 2. 敵の攻撃を飲み込んだ瞬間（PlayerDrainHoleSkill.Absorbed）:
///    口が一瞬大きく膨らんで戻る（パンチ）、縁が数倍に光る、口の光で周りが紫に照らされる、
///    内側へ潰れる輪と閃光（FX_DrainMouth_AbsorbBurst）を大きく出す。どれも 0.3 秒ほどで終わる。
///
/// 渦そのもの（メッシュとシェーダー）には触らない。外せば元の見た目に戻る。
/// v1（13:00）は飲み込みの演出が小さく「全然派手じゃない」 → v2 でパンチ・発光・光源・大きさを足した。
/// </summary>
[DefaultExecutionOrder(10000)] // 渦の位置が決まった後（PlayerDrainHoleSkill の LateUpdate の後）に置く
public class DrainHoleMouthVisual : MonoBehaviour
{
    [SerializeField] PlayerDrainHoleSkill skill;

    [Header("吸い込みの筋（SuctionShards）")]
    [Tooltip("吸い込みの筋の材質。空なら元の手作りの点＋平たい尾（「安っぽい長方形」に見えた）。\n"
        + "両端が細く抜ける筋（Cartoon FX の stretch trait blur add の複製）にして、尾は切る。")]
    [SerializeField] Material shardMaterial;

    [Header("口（黒い円盤と光る縁）")]
    [SerializeField] Material coreMaterial;
    [SerializeField] Material rimMaterial;

    [Tooltip("口の箱（幅・高さの大きい方）に対する直径の倍率。")]
    [SerializeField, Min(0f)] float sizeScale = 0.85f;

    [Tooltip("縁の板の大きさ（黒い円盤に対する倍率）。大きいほど縁の光が外へ広がる。")]
    [SerializeField, Min(0.5f)] float rimScale = 1.25f;

    [Tooltip("開き具合の下限。0 に近いと出始めが点になる。")]
    [SerializeField, Range(0f, 1f)] float minOpen = 0.3f;

    [Tooltip("溜め中（手の中で育てている間）の直径（m）。溜めの進み具合で 30% → 100% に育つ。")]
    [SerializeField, Min(0f)] float chargeSize = 0.45f;

    [Tooltip("黒い円盤の濃さ。1 だと奥の敵が見えなくなるので少し透かす。")]
    [SerializeField, Range(0f, 1f)] float coreAlpha = 0.9f;

    [Tooltip("縁の色（HDR）。")]
    [SerializeField, ColorUsage(true, true)] Color rimColor = new(3.2f, 1.3f, 5f, 1f);

    [Tooltip("縁が回る速さ（度/秒）。")]
    [SerializeField] float rimSpinDegreesPerSecond = -260f;

    [Tooltip("出る・消える速さ（秒）。消えるのは渦より先に終わるよう短く。")]
    [SerializeField, Min(0.01f)] float fadeInSeconds = 0.08f;
    [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.1f;

    [Header("口の光（周りを紫に照らす）")]
    [SerializeField, ColorUsage(false)] Color lightColor = new(0.7f, 0.35f, 1f);
    [SerializeField, Min(0f)] float lightIntensity = 2.5f;
    [SerializeField, Min(0f)] float lightRange = 5f;

    [Header("飲み込んだ瞬間")]
    [SerializeField] GameObject absorbBurstPrefab;
    [Tooltip("掴んだ瞬間に FX_DrainMouth_AbsorbBurst（棘・閃光・輪の粒）を出す。2026-10-19: 画面を覆う安っぽい閃光だったので外す試し。OFF で出さない。")]
    [SerializeField] bool absorbBurstOnGrab = true;
    [Tooltip("閃光・潰れる輪の大きさ（プレハブの大きさに掛ける）。")]
    [SerializeField, Min(0f)] float absorbBurstScale = 2.8f;
    [SerializeField, Min(0.1f)] float absorbBurstLifetime = 1f;

    [Tooltip("口が膨らむ倍率（1 で膨らまない）。")]
    [SerializeField, Min(1f)] float absorbPunchScale = 1.7f;
    [Tooltip("膨らんでから戻るまでの秒数（実時間。ヒットストップ中も進む）。")]
    [SerializeField, Min(0.05f)] float absorbPunchSeconds = 0.3f;
    [Tooltip("縁の明るさの上乗せ（倍）。")]
    [SerializeField, Min(0f)] float absorbRimBoost = 5f;
    [Tooltip("口の光の上乗せ（強さ）。")]
    [SerializeField, Min(0f)] float absorbLightBoost = 18f;

    Transform _root;
    Transform _rim;
    Renderer _coreRenderer;
    Renderer _rimRenderer;
    Light _light;
    MaterialPropertyBlock _block;
    float _fade;
    float _spin;
    float _baseSize = 0.02f;
    float _punchStartedAt = -100f;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();

        if (shardMaterial != null)
        {
            SuctionShards.MaterialOverride = shardMaterial;
            SuctionShards.DisableTrails = true;
        }
    }

    void OnEnable()
    {
        if (skill != null)
            skill.Absorbed += HandleAbsorbed;
    }

    void OnDisable()
    {
        if (skill != null)
            skill.Absorbed -= HandleAbsorbed;
        if (_root != null)
            _root.gameObject.SetActive(false);
        _fade = 0f;
    }

    void OnDestroy()
    {
        if (_root != null)
            Destroy(_root.gameObject);
    }

    /// <summary>飲み込みのパンチの強さ 1 → 0（実時間）。最初に一気に膨らみ、ゆっくり戻る。</summary>
    float Punch01()
    {
        float t = (Time.unscaledTime - _punchStartedAt) / absorbPunchSeconds;
        if (t < 0f || t >= 1f)
            return 0f;
        float k = 1f - t;
        return k * k * _punchWeight;
    }

    // 吸ったものの段で強さを変える（2026-10-19、AbsorbFeel）。妖精・魔法陣は小さく、ギリギリ吸いは大きく
    float _punchWeight = 1f;

    void LateUpdate()
    {
        if (skill == null || coreMaterial == null || rimMaterial == null)
            return;

        bool active = skill.IsNetActive || skill.IsCharging;
        float punch = Punch01();
        float dt = GameplayWorldPause.DeltaTime;
        // パンチ中は、渦が閉じ始めても残す（飲んだ瞬間に口が消えると何が起きたか見えない）。
        bool show = active || punch > 0f;
        _fade = Mathf.MoveTowards(_fade, show ? 1f : 0f, dt / (show ? fadeInSeconds : fadeOutSeconds));

        if (_fade <= 0f)
        {
            if (_root != null && _root.gameObject.activeSelf)
                _root.gameObject.SetActive(false);
            return;
        }

        EnsureBuilt();
        if (!_root.gameObject.activeSelf)
            _root.gameObject.SetActive(true);

        // 位置・向き・大きさ。閉じていく間（active が切れた後）は最後の位置のまま薄くする。
        if (active)
        {
            Quaternion rotation;
            if (skill.IsCharging)
            {
                _baseSize = chargeSize * Mathf.Lerp(0.3f, 1f, skill.ChargeProgress01);
                rotation = skill.ChargeAimRotation;
            }
            else
            {
                Vector3 box = skill.CurrentBoxSize;
                _baseSize = Mathf.Max(box.x, box.y) * sizeScale * skill.VisualRadiusScale * Mathf.Max(minOpen, skill.CurrentOpen01);
                rotation = skill.VisualRotation;
            }

            // 板（Quad）の表は -Z 側。撃つ人は +Z（狙う向き）を見ているので、そのままで表が見える。
            _root.SetPositionAndRotation(skill.VisualMouthCenter, rotation);
        }

        _root.localScale = Vector3.one * Mathf.Max(0.02f, _baseSize) * (1f + (absorbPunchScale - 1f) * punch) * (1f + (skill != null ? skill.TipSwell : 0f));

        _spin += rimSpinDegreesPerSecond * (1f + 2f * punch) * dt;
        _rim.localRotation = Quaternion.Euler(0f, 0f, _spin);
        _rim.localScale = Vector3.one * rimScale;

        _block ??= new MaterialPropertyBlock();
        _block.SetColor(BaseColorId, new Color(1f, 1f, 1f, coreAlpha * _fade));
        _coreRenderer.SetPropertyBlock(_block);
        // 疲れ: 渦の手元から染まった色が口まで届き始めたら、口の輪もその色へ寄せる。
        Color rimNow = rimColor;
        if (skill != null && skill.StaminaTired01 > 0.7f)
        {
            float tk = Mathf.InverseLerp(0.7f, 1f, skill.StaminaTired01);
            Color tc = skill.StaminaTiredColor;
            rimNow = Color.Lerp(rimColor, new Color(tc.r, tc.g, tc.b, rimColor.a) * Mathf.Max(1f, rimColor.maxColorComponent), tk);
        }
        _block.SetColor(BaseColorId, rimNow * (_fade * (1f + absorbRimBoost * punch) * (skill != null ? skill.StaminaGlowMul : 1f)));
        _rimRenderer.SetPropertyBlock(_block);

        _light.color = lightColor;
        _light.range = lightRange * (1f + punch);
        _light.intensity = lightIntensity * _fade + absorbLightBoost * punch;
    }

    void EnsureBuilt()
    {
        if (_root != null)
            return;

        _root = new GameObject("DrainHoleMouth").transform;
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        _coreRenderer = MakeQuad("Core", quad, coreMaterial, Vector3.zero).GetComponent<Renderer>();
        // 縁は黒の少し手前に置く（黒に塗りつぶされないように）。
        _rim = MakeQuad("Rim", quad, rimMaterial, new Vector3(0f, 0f, -0.01f)).transform;
        _rimRenderer = _rim.GetComponent<Renderer>();

        var lightGo = new GameObject("Light");
        lightGo.transform.SetParent(_root, false);
        lightGo.transform.localPosition = new Vector3(0f, 0f, -0.3f);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
    }

    GameObject MakeQuad(string name, Mesh mesh, Material material, Vector3 localPosition)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_root, false);
        go.transform.localPosition = localPosition;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    void HandleAbsorbed(Vector3 point)
    {
        _punchStartedAt = Time.unscaledTime;
        _punchWeight = Mathf.Clamp(AbsorbFeel.Weight, 0.2f, 1.6f);

        if (absorbBurstPrefab == null || !absorbBurstOnGrab)
            return;

        Quaternion rotation = skill != null ? skill.VisualRotation : Quaternion.identity;
        GameObject burst = Instantiate(absorbBurstPrefab, point, rotation);
        burst.transform.localScale = absorbBurstPrefab.transform.localScale * absorbBurstScale * (skill != null ? skill.VisualRadiusScale : 1f) * Mathf.Lerp(0.2f, 1f, Mathf.Clamp01(_punchWeight)) * Mathf.Max(1f, _punchWeight * 0.9f);
        // ヒットストップ中（timeScale が小さい）でも閃光が止まって見えないよう、粒は実時間で進める。
        foreach (ParticleSystem ps in burst.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            main.useUnscaledTime = true;
        }
        Destroy(burst, absorbBurstLifetime);
    }
}
