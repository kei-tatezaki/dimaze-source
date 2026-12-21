using UnityEngine;

/// <summary>
/// 属性バフ中は髪の色が変わる（2026-10-12 太郎「髪色も変わるようにしよう」）。
/// <para>
/// 髪は体と同じ 1 枚の絵（TX）を使う別のメッシュ（hero.002）。キャラ用シェーダー（DIMAZE/Character）のマスク染め
/// （_MASKTINT_ON: 絵の色 × 染める色 × 2）を使い、髪のメッシュだけ材質を差し替える。
/// マスクは絵の「白い所（明るくて色の薄い所）」だけ B=1（Resources/Combat/HairWhiteMask.png、TX から作った）。
/// 太郎「髪の白い部分が変わる感じ」―― 白い所だけ属性の色になり、ピンクの毛先はそのまま残る。
/// </para>
/// <para>
/// 色は『鬼滅の刃』で同じ力を使う人物の髪色から（Kimetsu no Yaiba Wiki の外見の記述）:
/// 雷 = 我妻善逸（黄色い髪、毛先は濃い橙）→ 明るい黄 / 炎 = 煉獄杏寿郎（明るい黄に炎のような赤い筋）→ 炎の黄金〜橙 /
/// 毒 = 胡蝶しのぶ（黒から暗い紫へ）→ 暗い紫 / 氷 = 童磨（銀髪）→ 青みの銀。
/// 2 つ以上なら輪郭光と同じ順番で切り替わる（なめらかに移る）。バフが切れたら元に戻る。
/// </para>
/// <para>
/// 2026-10-12 太郎「髪に火花を散らしたり、氷だったり、毒っぽくしたり、雷でバチバチさせたり。もっと明るく」:
/// 髪の白い所はうっすら光らせ（自己発光。雷はちらつく）、髪の周りに属性ごとの粒を出す。
/// 炎 = 火の粉が舞い上がる / 雷 = 髪の上を小さな稲妻が走り火花が散る / 毒 = 毛先から毒の雫が垂れ、燐光が漂う / 氷 = 霜がきらめき、冷気が垂れる。
/// 付いている属性は全部同時に出す。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerElementHairTint : MonoBehaviour
{
    const string HairRendererName = "hero.002";
    const float MaxStrength = 1f;

    static readonly int HairColorId = Shader.PropertyToID("_HairColor");
    static readonly int StrengthId = Shader.PropertyToID("_TintStrength");
    static readonly int MaskId = Shader.PropertyToID("_MaskMap");
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
    const float GlowStrength = 0.32f;

    readonly ParticleSystem[] _fx = new ParticleSystem[ElementKinds.Count];
    readonly ParticleSystem[] _fx2 = new ParticleSystem[ElementKinds.Count];
    float _nextBolt;
    static Texture2D s_hairMask;

    PlayerElementBuffController _buff;
    PlayerElementVisuals _visuals;
    Renderer _hair;
    Material _mat;
    Color _color = Color.white;
    float _strength;

    void Awake()
    {
        _buff = GetComponent<PlayerElementBuffController>();
        _visuals = GetComponent<PlayerElementVisuals>();
    }

    void OnDestroy()
    {
        if (_mat != null) Destroy(_mat);
        for (int i = 0; i < _fx.Length; i++)
        {
            if (_fx[i] != null) Destroy(_fx[i].gameObject);
            if (_fx2[i] != null) Destroy(_fx2[i].gameObject);
        }
    }

    public static Color HairColorOf(ElementKind k)
    {
        switch (k)
        {
            // 明るめ（2026-10-12「もっと明るい感じに」）
            case ElementKind.Thunder: return new Color(1f, 0.96f, 0.6f);     // 善逸の黄（2026-10-12「雷の髪色をもっと明るく」で明るい淡い黄に）
            case ElementKind.Fire: return new Color(1f, 0.7f, 0.28f);        // 煉獄の炎の黄金〜橙
            case ElementKind.Poison: return new Color(0.45f, 0.7f, 1f);   // 2026-10-22 毒→水  // しのぶの紫（明るめ）
            case ElementKind.Grass: return new Color(0.55f, 1f, 0.45f);        // 草（2026-11-16）若葉の緑
            default: return new Color(0.88f, 0.95f, 1f);                      // 童磨の銀（青み）
        }
    }

    void LateUpdate()
    {
        if (_buff == null)
            return;
        ElementMask mask = _buff.ActiveMask;
        bool on = mask != ElementMask.None;
        if (!on && _strength <= 0f)
        {
            for (int i = 0; i < _fx.Length; i++)
            {
                if (_fx[i] != null) SetEmit(_fx[i], false);
                if (_fx2[i] != null) SetEmit(_fx2[i], false);
            }
            return;
        }
        if (!EnsureMaterial())
            return;

        if (on)
        {
            ElementKind k = _visuals != null && mask.Has(_visuals.CurrentGlowElement) ? _visuals.CurrentGlowElement : First(mask);
            _color = Color.Lerp(_color, HairColorOf(k), 1f - Mathf.Exp(-4f * Time.deltaTime));
        }
        _strength = Mathf.MoveTowards(_strength, on ? MaxStrength : 0f, Time.deltaTime * 1.5f);
        // シェーダーは「絵の色 × 染める色 × 2」。絵の白い髪は 0.8 くらいの明るさなので、×0.66 で狙いの色（少し明るめ）になる
        _mat.SetColor(HairColorId, _color * 0.66f);
        _mat.SetFloat(StrengthId, _strength);
        // 白い所をうっすら光らせる（雷はちらつく）
        float glow = GlowStrength * _strength;
        bool thunderHair = _visuals != null ? _visuals.CurrentGlowElement == ElementKind.Thunder && mask.Has(ElementKind.Thunder) : mask == ElementKind.Thunder.ToMask();
        if (thunderHair) glow *= 2.2f;   // 雷は髪そのものが光るくらい明るく
        if (mask.Has(ElementKind.Thunder) && Random.value < 0.18f) glow *= Random.Range(1.4f, 2f);
        _mat.SetColor(EmissionId, _color * glow);
        UpdateHairFx(mask);
    }

    // ── 髪の周りの粒 ─────────────────────────────────────

    void UpdateHairFx(ElementMask mask)
    {
        if (_hair == null)
            return;
        Bounds b = _hair.bounds;
        Vector3 top = b.center + Vector3.up * b.extents.y * 0.25f;
        float r = Mathf.Max(0.08f, Mathf.Min(b.extents.x, b.extents.z) * 0.9f);
        foreach (ElementKind k in ElementKinds.All)
        {
            int i = (int)k;
            bool on = mask.Has(k);
            if (on && _fx[i] == null)
                BuildFx(k, r);
            if (_fx[i] == null)
                continue;
            _fx[i].transform.position = top;
            if (_fx2[i] != null) _fx2[i].transform.position = k == ElementKind.Poison || k == ElementKind.Ice ? b.center - Vector3.up * b.extents.y * 0.6f : top;
            SetEmit(_fx[i], on);
            if (_fx2[i] != null) SetEmit(_fx2[i], on);
        }

        // 雷: 髪の上を小さな稲妻が走る（バチバチ）
        if (mask.Has(ElementKind.Thunder) && Time.time >= _nextBolt)
        {
            _nextBolt = Time.time + Random.Range(0.12f, 0.32f);
            Vector3 a = b.center + Vector3.Scale(Random.onUnitSphere, b.extents) * 0.9f;
            Vector3 c = b.center + Vector3.Scale(Random.onUnitSphere, b.extents) * 0.9f;
            if (a.y < b.center.y) a.y = b.center.y + (b.center.y - a.y) * 0.5f;
            ElementLightning.SpawnBoltTinted(a, c, 0.018f, 0.12f, 0.03f,
                Random.value < 0.6f ? new Color(1f, 0.85f, 0.3f, 0.9f) : new Color(0.55f, 0.7f, 1f, 0.9f), new Color(1f, 0.98f, 0.9f, 1f), 0, 0f, false);
        }
    }

    static void SetEmit(ParticleSystem ps, bool on)
    {
        var em = ps.emission;
        if (em.enabled != on) em.enabled = on;
    }

    void BuildFx(ElementKind k, float radius)
    {
        int i = (int)k;
        ElementFx.Recipe r = ElementFx.Defaults;
        r.shape = ParticleSystemShapeType.Sphere;
        r.radius = radius;
        r.local = false;
        switch (k)
        {
            case ElementKind.Fire:
                // 火の粉が舞い上がる（白熱〜橙〜赤）
                r.rate = 22f; r.life = new Vector2(0.5f, 1f); r.speed = new Vector2(0.1f, 0.4f);
                r.size = new Vector2(0.025f, 0.05f); r.drift = new Vector3(0f, 0.9f, 0f); r.noise = 0.6f;
                r.colorA = new Color(1f, 0.85f, 0.4f, 1f); r.colorB = new Color(1f, 0.35f, 0.08f, 1f);
                r.fadeIn = 0.05f; r.sizeEnd = 0.3f; r.stretch = true; r.stretchScale = 0.05f;
                _fx[i] = ElementFx.Build("HairEmbers", null, Vector3.zero, r);
                ElementFx.Recipe glow = ElementFx.Defaults;
                glow.shape = ParticleSystemShapeType.Sphere; glow.radius = radius * 0.8f; glow.local = false;
                glow.rate = 5f; glow.life = new Vector2(0.3f, 0.5f); glow.speed = new Vector2(0f, 0.1f);
                glow.size = new Vector2(0.12f, 0.2f); glow.drift = new Vector3(0f, 0.5f, 0f);
                glow.colorA = new Color(1f, 0.6f, 0.15f, 0.35f); glow.colorB = new Color(1f, 0.3f, 0.05f, 0.25f); glow.sizeEnd = 0.4f;
                _fx2[i] = ElementFx.Build("HairFlameGlow", null, Vector3.zero, glow);
                break;
            case ElementKind.Thunder:
                // 火花（金と青白）が髪から散る。稲妻は UpdateHairFx が走らせる
                r.rate = 18f; r.life = new Vector2(0.12f, 0.3f); r.speed = new Vector2(0.8f, 2f);
                r.size = new Vector2(0.015f, 0.03f); r.gravity = 0.6f; r.stretch = true; r.stretchScale = 0.04f;
                r.colorA = new Color(1f, 0.9f, 0.45f, 1f); r.colorB = new Color(0.65f, 0.8f, 1f, 1f); r.fadeIn = 0.01f;
                _fx[i] = ElementFx.Build("HairSparks", null, Vector3.zero, r);
                break;
            case ElementKind.Poison:
                // 弱く光る燐光が漂う
                r.rate = 8f; r.life = new Vector2(0.8f, 1.4f); r.speed = new Vector2(0f, 0.1f);
                r.size = new Vector2(0.03f, 0.06f); r.drift = new Vector3(0f, 0.15f, 0f); r.noise = 0.3f;
                r.colorA = new Color(0.72f, 0.92f, 1f, 0.9f); r.colorB = new Color(0.35f, 0.6f, 1f, 0.9f);
                _fx[i] = ElementFx.Build("HairPoisonMotes", null, Vector3.zero, r);
                // 毛先から毒の雫が垂れる
                ElementFx.Recipe drip = ElementFx.Defaults;
                drip.shape = ParticleSystemShapeType.Sphere; drip.radius = radius * 0.9f; drip.local = false;
                drip.rate = 6f; drip.life = new Vector2(0.5f, 0.8f); drip.speed = new Vector2(0f, 0.05f);
                drip.size = new Vector2(0.025f, 0.045f); drip.gravity = 1.2f; drip.alphaBlend = true;
                drip.stretch = true; drip.stretchScale = 0.06f; drip.fadeIn = 0.05f;
                drip.colorA = new Color(0.25f, 0.5f, 1f, 0.95f); drip.colorB = new Color(0.7f, 0.9f, 1f, 0.95f);
                _fx2[i] = ElementFx.Build("HairPoisonDrips", null, Vector3.zero, drip);
                break;
            case ElementKind.Grass:
                // 草（2026-11-16）: 若葉色の光の粒と、髪から小さな葉がひらひら落ちる
                r.rate = 10f; r.life = new Vector2(0.6f, 1.1f); r.speed = new Vector2(0f, 0.08f);
                r.size = new Vector2(0.02f, 0.045f); r.drift = new Vector3(0f, 0.15f, 0f); r.noise = 0.3f;
                r.colorA = new Color(0.9f, 1f, 0.7f, 0.9f); r.colorB = new Color(0.4f, 0.95f, 0.35f, 0.9f);
                _fx[i] = ElementFx.Build("HairGrassMotes", null, Vector3.zero, r);
                ElementFx.Recipe gl = ElementFx.Defaults;
                gl.shape = ParticleSystemShapeType.Sphere; gl.radius = radius; gl.local = false;
                gl.rate = 3f; gl.life = new Vector2(1f, 1.5f); gl.speed = new Vector2(0f, 0.05f);
                gl.size = new Vector2(0.03f, 0.05f); gl.gravity = 0.12f; gl.noise = 0.5f; gl.alphaBlend = true; gl.randomRotation = true;
                gl.colorA = new Color(0.55f, 0.9f, 0.3f, 0.95f); gl.colorB = new Color(0.2f, 0.6f, 0.15f, 0.95f);
                _fx2[i] = ElementFx.Build("HairGrassLeaves", null, Vector3.zero, gl);
                break;
            default:
                // 霜のきらめき（白〜水色が瞬く）
                r.rate = 14f; r.life = new Vector2(0.3f, 0.6f); r.speed = new Vector2(0f, 0.05f);
                r.size = new Vector2(0.02f, 0.045f); r.randomRotation = true; r.fadeIn = 0.15f; r.fadeOut = 0.5f;
                r.colorA = Color.white; r.colorB = new Color(0.6f, 0.88f, 1f, 1f);
                _fx[i] = ElementFx.Build("HairFrostGlints", null, Vector3.zero, r);
                // 冷気が髪から垂れる
                ElementFx.Recipe mist = ElementFx.Defaults;
                mist.shape = ParticleSystemShapeType.Sphere; mist.radius = radius; mist.local = false;
                mist.rate = 4f; mist.life = new Vector2(0.8f, 1.2f); mist.speed = new Vector2(0f, 0.05f);
                mist.size = new Vector2(0.1f, 0.18f); mist.drift = new Vector3(0f, -0.25f, 0f); mist.alphaBlend = true; mist.sizeEnd = 2f;
                mist.colorA = new Color(0.9f, 0.97f, 1f, 0.22f); mist.colorB = new Color(0.65f, 0.85f, 1f, 0.18f);
                _fx2[i] = ElementFx.Build("HairColdMist", null, Vector3.zero, mist);
                break;
        }
    }

    static ElementKind First(ElementMask mask)
    {
        foreach (ElementKind k in ElementKinds.All)
            if (mask.Has(k)) return k;
        return ElementKind.Thunder;
    }

    bool EnsureMaterial()
    {
        if (_mat != null)
            return true;
        if (_hair == null)
        {
            foreach (SkinnedMeshRenderer r in transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (r.name == HairRendererName) { _hair = r; break; }
            if (_hair == null)
                return false;
        }
        Material src = _hair.sharedMaterial;
        if (src == null || !src.HasProperty(HairColorId))
            return false;
        if (s_hairMask == null)
        {
            s_hairMask = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "HairMaskAll", hideFlags = HideFlags.DontSave };
            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0f, 0f, 1f, 1f);
            s_hairMask.SetPixels(px);
            s_hairMask.Apply();
        }
        // 元はマスク染めを切った材質を、ビルドでも染めの形が残るよう Resources の型（染めを入れた TX の複製）から作る
        Material template = Resources.Load<Material>("Combat/HairTintTemplate");
        _mat = new Material(template != null ? template : src) { name = src.name + " (Hair Tint)", hideFlags = HideFlags.DontSave };
        _mat.EnableKeyword("_MASKTINT_ON");
        _mat.SetFloat("_UseMaskTint", 1f);
        if (template == null || template.GetTexture(MaskId) == null)
            _mat.SetTexture(MaskId, s_hairMask);
        _mat.SetFloat(StrengthId, 0f);
        _hair.sharedMaterial = _mat;
        return true;
    }
}
