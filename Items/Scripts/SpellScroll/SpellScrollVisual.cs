using UnityEngine;

/// <summary>
/// 魔法のスクロールの見た目（紙・上下の軸・光る魔法陣）。2026-10-07。
///
/// <para>
/// 使ったときに浮かぶ紙（<see cref="SpellScrollCaster"/>）と、床に落ちているアイテムの両方がこのプレハブを使う。
/// 部品は <c>RogueAI/Items/Build Spell Scroll Prefabs</c>（Editor/Items/SpellScrollPrefabSetup.cs）で作ってある。
/// </para>
///
/// <para>
/// 開き具合（<see cref="SetOpen"/>）は「紙を縮める」のではなく「軸が離れて紙の見える範囲が広がる」で見せる ――
/// 紙の高さを変えつつ、貼る絵の範囲（UV）も同じ割合で中央から切り出すので、魔法陣の絵が潰れない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class SpellScrollVisual : MonoBehaviour
{
    [Header("部品")]
    public Transform topRoller;
    public Transform bottomRoller;
    [Tooltip("紙の表（魔法陣が描いてある面。撃つ向き＝ +Z を向く）。")]
    public Renderer sheet;
    [Tooltip("紙の裏（使った人の側＝ -Z を向く）。無地に魔法陣が薄く透ける絵。")]
    public Renderer sheetBack;
    [Tooltip("紙の表に重ねる光る魔法陣（加算の Quad）。")]
    public Renderer glow;
    [Tooltip("撃った瞬間に広がる光の輪（加算の Quad・任意）。")]
    public Renderer flashRing;

    [Header("寸法（m・見た目の倍率 1 のとき）")]
    [Min(0.05f)] public float sheetWidth = 0.5f;
    [Min(0.05f)] public float sheetHeight = 0.62f;

    [Header("光")]
    [ColorUsage(false, true)] public Color glowColor = new(0.3f, 1.5f, 4f, 1f);
    [ColorUsage(false, true)] public Color flashColor = new(2f, 3.2f, 5f, 1f);

    [Header("落ちているときの魔法陣")]
    [Tooltip("床に落ちているとき、紙の上で魔法陣が回る速さ（度/秒）。使ったときの動きはスクロール定義（SpellScrollDefinition.circle）が決める。")]
    public float idleSpinDegrees = 40f;

    [Header("燃えて消える（撃ち終わったあと・2026-10-07）")]
    [Tooltip("燃え始めてから全部消えるまで（秒）。")]
    [Min(0.1f)] public float burnSeconds = 1.3f;
    [Tooltip("着火点（紙の UV）。真ん中＝魔法が抜けた所から焼け広がる。")]
    public Vector2 ignitionUv = new(0.5f, 0.5f);
    [Tooltip("軸が炭になったときの色。")]
    public Color charColor = new(0.06f, 0.05f, 0.045f, 1f);
    [Tooltip("火の粉（燃える縁から上へ舞う）の 1 秒あたりの数。")]
    [Min(0f)] public float emberRate = 90f;
    [Tooltip("灰（燃える縁から剥がれて落ちる）の 1 秒あたりの数。")]
    [Min(0f)] public float ashRate = 40f;
    [ColorUsage(false, true)] public Color emberColor = new(2.4f, 0.9f, 0.25f, 1f);
    public Color ashColor = new(0.13f, 0.12f, 0.11f, 0.9f);

    [Header("落ちているとき")]
    [Tooltip("床に落ちているとき（Start 時にプレイヤーの子でないとき）の開き具合と光。")]
    [Range(0f, 1f)] public float idleOpen = 0.78f;
    [Range(0f, 1f)] public float idleGlow = 0.25f;
    [Tooltip("ON: Start で落ちているときの姿にする（開き具合・光の脈）。浮かぶ紙（SpellScrollCaster）は StripPhysics を呼んで自分で動かすので、こちらは効かない。")]
    public bool applyIdleOnStart = true;

    static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
    static readonly int MainTexSt = Shader.PropertyToID("_MainTex_ST");
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BurnId = Shader.PropertyToID("_Burn");
    static readonly int IgnitionId = Shader.PropertyToID("_Ignition");

    MaterialPropertyBlock _sheetBlock;
    MaterialPropertyBlock _glowBlock;
    MaterialPropertyBlock _flashBlock;
    float _open = 1f;
    float _glow;
    float _flashTime = -1f;
    bool _driven;

    const float FlashSeconds = 0.35f;

    // 魔法陣
    float _spin;
    float _glowBaseSize = 0.4f;
    bool _circleDriven;

    /// <summary>紙に描いてある魔法陣の直径（この見た目のローカル単位）。</summary>
    public float CircleBaseDiameter => _glowBaseSize;

    /// <summary>光る魔法陣の中心（ワールド）。魔法はここから出す。</summary>
    public Vector3 CircleWorldPosition => glow != null ? glow.transform.position : transform.position;

    // 燃え
    float _burn = -1f;
    Renderer[] _rollerRenderers;
    Color[] _rollerBaseColors;
    MaterialPropertyBlock _rollerBlock;
    ParticleSystem _embers;
    ParticleSystem _ash;
    static Material s_ashMaterial;

    /// <summary>燃え始めたか。</summary>
    public bool IsBurning => _burn >= 0f;

    /// <summary>燃えきったか（紙も軸も見えなくなった）。</summary>
    public bool IsBurnedOut => _burn >= 1f;

    void Start()
    {
        if (applyIdleOnStart && !_driven)
        {
            SetOpen(idleOpen);
            SetGlow(idleGlow);
        }

        if (flashRing != null && _flashTime < 0f)
            flashRing.enabled = false;
    }

    void Update()
    {
        if (!_driven)
        {
            // 落ちているとき: 光がゆっくり脈打つ
            float pulse = idleGlow * (0.75f + 0.25f * Mathf.Sin(Time.time * 2.6f));
            ApplyGlow(pulse);
        }

        if (!_circleDriven && glow != null && glow.enabled)
        {
            _spin += idleSpinDegrees * Time.deltaTime;
            SetCircleOnPaper(_spin, drive: false);
        }

        UpdateFlash();
        UpdateBurn();
    }

    // ── 魔法陣の置き方（スクロールの動きから呼ばれる） ─────────────

    /// <summary>紙に描いてある位置のまま（表側）。</summary>
    public void SetCircleOnPaper(float spinDegrees, bool drive = true)
    {
        SetCircleLocalPose(new Vector3(0f, 0f, 0.006f), spinDegrees, _glowBaseSize, drive);
        if (glow != null)
            glow.enabled = sheetHeight * _open > 0.004f;
    }

    /// <summary>
    /// 紙を基準に置く（この見た目のローカル座標・ローカルの直径）。表（+Z）を向いて、Z 軸まわりに回る。
    /// </summary>
    public void SetCircleLocalPose(Vector3 localPosition, float spinDegrees, float localDiameter, bool drive = true)
    {
        if (glow == null)
            return;

        _circleDriven |= drive;
        glow.enabled = true;
        Transform g = glow.transform;
        g.localPosition = localPosition;
        g.localRotation = Quaternion.Euler(0f, 180f, spinDegrees);
        g.localScale = new Vector3(localDiameter, localDiameter, 1f);
        PlaceFlashRing();
    }

    /// <summary>
    /// ワールドに置く（紙から離れた魔法陣。地面へ降りて広がるときなど）。
    /// <paramref name="faceNormal"/> は魔法陣の面の向き（地面なら上）。直径はワールドの m。
    /// </summary>
    public void SetCircleWorldPose(Vector3 worldPosition, Vector3 faceNormal, float spinDegrees, float worldDiameter)
    {
        if (glow == null)
            return;

        _circleDriven = true;
        glow.enabled = true;
        Transform g = glow.transform;
        if (faceNormal.sqrMagnitude < 1e-6f)
            faceNormal = Vector3.up;
        // Quad の表は -Z。面の向き = -forward になるように置く（材質は両面なのでどちらでも見える）。
        g.SetPositionAndRotation(worldPosition, Quaternion.LookRotation(-faceNormal.normalized) * Quaternion.Euler(0f, 0f, spinDegrees));
        Vector3 parentScale = g.parent != null ? g.parent.lossyScale : Vector3.one;
        float s = worldDiameter / Mathf.Max(0.0001f, parentScale.x);
        g.localScale = new Vector3(s, s, 1f);
        PlaceFlashRing();
    }

    /// <summary>魔法陣を出す・隠す。</summary>
    public void SetCircleVisible(bool visible)
    {
        if (glow != null)
            glow.enabled = visible;
    }

    void PlaceFlashRing()
    {
        if (flashRing == null || glow == null)
            return;

        Transform g = glow.transform;
        // 光の輪は魔法陣と同じ面に、ほんの少し表側へ（回転はさせない）
        flashRing.transform.position = g.position - g.forward * 0.006f;
        flashRing.transform.rotation = g.rotation;
    }

    // ── 燃えて消える ─────────────────────────

    /// <summary>燃え始める。紙は着火点から焼け広がって炭になり、縁から火の粉と灰が出る。軸も焦げて崩れる。</summary>
    public void BeginBurn()
    {
        if (_burn >= 0f)
            return;

        _driven = true;
        _burn = 0f;
        CacheRollers();
        CreateBurnParticles();
        ApplyBurn(0f);
    }

    void UpdateBurn()
    {
        if (_burn < 0f || _burn >= 1f)
            return;

        _burn = Mathf.Min(1f, _burn + Time.deltaTime / Mathf.Max(0.1f, burnSeconds));
        ApplyBurn(_burn);
        EmitAlongFront(_burn);

        if (_burn >= 1f)
            ReleaseParticles();
    }

    void ApplyBurn(float b)
    {
        // 紙: シェーダーの _Burn（表と裏で同じ着火点・同じ進み。裏の絵は左右反転なので着火点の X も反転）
        SetBurn(sheet, b, ignitionUv);
        SetBurn(sheetBack, b, new Vector2(1f - ignitionUv.x, ignitionUv.y));

        // 魔法陣の光は燃え始めで消えていく
        ApplyGlow(_glow * Mathf.Clamp01(1f - b * 3f));

        // 軸: 先に焦げて黒くなり、後半で崩れて消える
        if (_rollerRenderers != null)
        {
            float charK = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(b / 0.55f));
            _rollerBlock ??= new MaterialPropertyBlock();
            for (int i = 0; i < _rollerRenderers.Length; i++)
            {
                Renderer r = _rollerRenderers[i];
                if (r == null)
                    continue;
                r.GetPropertyBlock(_rollerBlock);
                _rollerBlock.SetColor(BaseColor, Color.Lerp(_rollerBaseColors[i], charColor, charK));
                r.SetPropertyBlock(_rollerBlock);
            }

            float crumble = Mathf.Clamp01((b - 0.72f) / 0.28f);
            float s = 1f - crumble * crumble;
            foreach (Transform roller in new[] { topRoller, bottomRoller })
            {
                if (roller == null)
                    continue;
                roller.localScale = new Vector3(1f, s, s);
                roller.gameObject.SetActive(s > 0.02f);
            }
        }
    }

    void SetBurn(Renderer r, float b, Vector2 ignition)
    {
        if (r == null)
            return;
        _sheetBlock ??= new MaterialPropertyBlock();
        r.GetPropertyBlock(_sheetBlock);
        _sheetBlock.SetFloat(BurnId, b);
        _sheetBlock.SetVector(IgnitionId, new Vector4(ignition.x, ignition.y, 0f, 0f));
        r.SetPropertyBlock(_sheetBlock);
    }

    void CacheRollers()
    {
        var list = new System.Collections.Generic.List<Renderer>();
        foreach (Transform roller in new[] { topRoller, bottomRoller })
        {
            if (roller != null)
                list.AddRange(roller.GetComponentsInChildren<Renderer>(true));
        }

        _rollerRenderers = list.ToArray();
        _rollerBaseColors = new Color[_rollerRenderers.Length];
        for (int i = 0; i < _rollerRenderers.Length; i++)
        {
            Material m = _rollerRenderers[i].sharedMaterial;
            _rollerBaseColors[i] = m != null && m.HasProperty(BaseColor) ? m.GetColor(BaseColor) : Color.white;
        }
    }

    /// <summary>
    /// 燃える縁の上に火の粉と灰を出す。縁の位置はシェーダーと同じ式（着火点からの距離）でおおよそ求め、
    /// ぎざぎざぶんは位置を少し散らしてごまかす。燃え終わった所からは出さない。
    /// </summary>
    void EmitAlongFront(float b)
    {
        if (sheet == null || (_embers == null && _ash == null))
            return;

        const float noiseAmount = 0.38f;
        const float band = 0.14f + 0.04f;
        float t = b * (1f + band) - band;
        // field ≒ dist/0.85 * (1-n) + 0.5n を t について解く（ノイズの平均 0.5）
        float radius = Mathf.Max(0f, (t - noiseAmount * 0.5f) / (1f - noiseAmount) * 0.85f) + 0.03f;

        Transform st = sheet.transform;
        float w = st.lossyScale.x;
        float h = st.lossyScale.y;

        EmitBurst(_embers, emberRate, radius, w, h, st, up: 0.6f, out _);
        EmitBurst(_ash, ashRate, radius + 0.04f, w, h, st, up: 0.1f, out _);
    }

    void EmitBurst(ParticleSystem ps, float rate, float radius, float w, float h, Transform st, float up, out int emitted)
    {
        emitted = 0;
        if (ps == null || rate <= 0f)
            return;

        int count = Mathf.FloorToInt(rate * Time.deltaTime + Random.value);
        for (int i = 0; i < count; i++)
        {
            float a = Random.value * Mathf.PI * 2f;
            float r = radius * Random.Range(0.92f, 1.12f);
            float u = ignitionUv.x + Mathf.Cos(a) * r;
            float v = ignitionUv.y + Mathf.Sin(a) * r / 1.25f;
            if (u < 0f || u > 1f || v < 0f || v > 1f)
                continue;

            // 紙の板は中心原点・幅 1 の Quad。表は Y に 180 度回っているので、ワールドの位置は板の変換に任せる。
            Vector3 local = new(u - 0.5f, v - 0.5f, 0f);
            Vector3 world = st.TransformPoint(local);
            var p = new ParticleSystem.EmitParams
            {
                position = world,
                velocity = Vector3.up * up + Random.insideUnitSphere * 0.35f,
                applyShapeToPosition = false,
            };
            ps.Emit(p, 1);
            emitted++;
        }
    }

    void CreateBurnParticles()
    {
        _embers = CreateParticles("Embers", VfxSoftParticle.SharedAdditive,
            new Vector2(0.35f, 0.8f), new Vector2(0.012f, 0.035f), emberColor, new Color(1f, 0.25f, 0.05f, 1f), -0.35f);
        _ash = CreateParticles("Ash", AshMaterial(),
            new Vector2(0.7f, 1.3f), new Vector2(0.018f, 0.045f), ashColor, new Color(ashColor.r, ashColor.g, ashColor.b, 0f), 0.35f);
    }

    ParticleSystem CreateParticles(string name, Material material, Vector2 life, Vector2 size, Color start, Color end, float gravity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 5f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startSpeed = 0f;
        main.startColor = start;
        main.gravityModifier = gravity;
        main.maxParticles = 400;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
            new[] { new GradientAlphaKey(start.a, 0f), new GradientAlphaKey(start.a, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.4f;
        noise.frequency = 1.6f;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    /// <summary>燃え終わったら火の粉と灰を切り離して、舞い終わってから消す（紙が消えても粒は残る）。</summary>
    void ReleaseParticles()
    {
        foreach (ParticleSystem ps in new[] { _embers, _ash })
        {
            if (ps == null)
                continue;
            ps.transform.SetParent(null, true);
            Destroy(ps.gameObject, 1.6f);
        }

        _embers = null;
        _ash = null;
    }

    void OnDestroy()
    {
        // 燃えている途中で消されたときも粒だけは残して自然に消す
        ReleaseParticles();
    }

    static Material AshMaterial()
    {
        if (s_ashMaterial != null)
            return s_ashMaterial;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        s_ashMaterial = new Material(shader) { name = "SpellScrollAsh (runtime)" };
        VfxSoftParticle.Configure(s_ashMaterial);
        // 加算ではなく普通の半透明（黒い灰は加算だと見えない）
        if (s_ashMaterial.HasProperty("_Blend"))
        {
            s_ashMaterial.SetFloat("_Surface", 1f);
            s_ashMaterial.SetFloat("_Blend", 0f);
            s_ashMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            s_ashMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            s_ashMaterial.SetInt("_ZWrite", 0);
            s_ashMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            s_ashMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            s_ashMaterial.DisableKeyword("_ADDITIVE_ON");
            s_ashMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        return s_ashMaterial;
    }

    /// <summary>開き具合（0 = 巻いたまま、1 = 全部開いた）。</summary>
    public void SetOpen(float open01)
    {
        _open = Mathf.Max(0f, open01);
        float h = sheetHeight * _open;

        if (topRoller != null)
            topRoller.localPosition = new Vector3(0f, h * 0.5f, 0f);
        if (bottomRoller != null)
            bottomRoller.localPosition = new Vector3(0f, -h * 0.5f, 0f);

        bool visible = h > 0.004f;
        float shown = Mathf.Clamp01(_open);
        Vector4 st = new(1f, shown, 0f, (1f - shown) * 0.5f);

        ApplySheet(sheet, visible, h, st);
        ApplySheet(sheetBack, visible, h, st);

        _glowBaseSize = Mathf.Min(sheetWidth, h) * 0.86f;
        if (glow != null && !_circleDriven)
        {
            glow.enabled = visible;
            SetCircleOnPaper(_spin, drive: false);
        }
    }

    void ApplySheet(Renderer r, bool visible, float h, Vector4 st)
    {
        if (r == null)
            return;

        r.enabled = visible;
        r.transform.localScale = new Vector3(sheetWidth, Mathf.Max(0.001f, h), 1f);
        _sheetBlock ??= new MaterialPropertyBlock();
        r.GetPropertyBlock(_sheetBlock);
        _sheetBlock.SetVector(BaseMapSt, st);
        _sheetBlock.SetVector(MainTexSt, st);
        r.SetPropertyBlock(_sheetBlock);
    }

    /// <summary>魔法陣の光の強さ（0〜1）。</summary>
    public void SetGlow(float glow01)
    {
        _driven = true;
        ApplyGlow(glow01);
    }

    void ApplyGlow(float glow01)
    {
        _glow = Mathf.Clamp01(glow01);
        if (glow == null)
            return;

        Color c = glowColor * _glow;
        c.a = _glow;
        _glowBlock ??= new MaterialPropertyBlock();
        glow.GetPropertyBlock(_glowBlock);
        _glowBlock.SetColor(BaseColor, c);
        _glowBlock.SetColor(ColorId, c);
        glow.SetPropertyBlock(_glowBlock);
    }

    /// <summary>撃った瞬間の光の輪。</summary>
    public void PlayFireFlash()
    {
        _driven = true;
        _flashTime = 0f;
        if (flashRing != null)
            flashRing.enabled = true;
    }

    void UpdateFlash()
    {
        if (flashRing == null || _flashTime < 0f)
            return;

        _flashTime += Time.deltaTime;
        float k = Mathf.Clamp01(_flashTime / FlashSeconds);
        float baseSize = glow != null ? glow.transform.localScale.x : Mathf.Min(sheetWidth, sheetHeight);
        float size = baseSize * Mathf.Lerp(0.9f, 1.8f, 1f - (1f - k) * (1f - k));
        flashRing.transform.localScale = new Vector3(size, size, 1f);

        Color c = flashColor * (1f - k);
        c.a = 1f - k;
        _flashBlock ??= new MaterialPropertyBlock();
        flashRing.GetPropertyBlock(_flashBlock);
        _flashBlock.SetColor(BaseColor, c);
        _flashBlock.SetColor(ColorId, c);
        flashRing.SetPropertyBlock(_flashBlock);

        if (k >= 1f)
        {
            flashRing.enabled = false;
            _flashTime = -1f;
        }
    }

    /// <summary>浮かぶ紙として使うとき、当たり判定を外す（弾や体に当たらないように）。</summary>
    public void StripPhysics()
    {
        _driven = true;
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
            Destroy(c);
    }
}
