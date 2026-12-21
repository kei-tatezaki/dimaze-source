using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ごろつきの殻の板（2026-10-28 本人「見た目は幼虫に鎧をつけた感じ。それを剥がせないかな」）。
///
/// <para>
/// ・背中の帯の板（8 枚＋棘）。殴るたびに当たった所から亀裂が広がり、殻の固さが尽きると全部いっぺんに剥がれて落ちる。二度と戻らない
///   （本人「割れる時は鎧全部無くして。まばらに割れるのはだめ」）<br/>
/// ・板の下は柔らかい幼虫の体（板を少し縮めて内側へ沈めた、薄い桃色の節）。顔も同じ色（目だけ残す）<br/>
/// ・殻がある間はダメージが少し減る。剥がさなくても倒せる<br/>
/// ・**奪った技でしか削れない**（2026-11-09 本人「殴っても結構すぐ割れる。それ無くしてスキルだけで割れる様にしよう」）。
///   剣・会心・剣で入ったよろけ・剣で割れた属性の鎧では削れない。技は 2 発で割れる<br/>
/// ・反対の属性の技（炎の鎧に氷の突進・氷の鎧に炎の突進）は一撃で割る<br/>
/// ・割れたら属性の鎧（<see cref="EnemyElementArmor"/>）も戻らない
/// </para>
/// メッシュは個体ごとの複製: 番号 0 = 残っている板、1 = 顔の付いた体、2 = 剥がれた所の柔らかい節。
/// ひびは骨を共有する重ね描き（<c>DIMAZE/ShellCrack</c>）で、板ごとに _Crack を入れる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-60)]   // EnemyHitFlash（120）と属性の鎧の見た目より先にメッシュと材質を差し替える
public sealed partial class GorotsukiShellPlates : MonoBehaviour, IDamageAmountModifier, IGuaranteedCriticalSource
{
    [Header("固さ")]
    [Tooltip("殻全体の固さ。尽きると全部いっぺんに剥がれる。")]
    [SerializeField, Min(0.5f)] float shellHp = 6f;
    [Tooltip("普通の一撃で削る量。")]
    [SerializeField, Min(0f)] float hitDamage = 1.5f;
    [Tooltip("技・会心の一撃で削る量。")]
    [SerializeField, Min(0f)] float strongHitDamage = 3f;
    [Tooltip("よろけた瞬間に削る量。")]
    [SerializeField, Min(0f)] float stunDamage = 2f;
    [Tooltip("剣が殻に当たったとき、削れないことを伝える反応（ShellHit）を出すか。")]
    [SerializeField] bool swordCrackFx = false;
    [Header("耐久（2026-11-12 本人「甲羅の耐久値をつけよう」→「鉱石と同じ」）")]
    [Tooltip("ON: 剣・拳でも削れる（鉱石と同じ: 剣 2・素手 1。技は strongHitDamage）。耐久の升目を頭の上に出す。OFF: 技だけで削れる（11/9 の決め）")]
    [SerializeField] bool meleeChipsShell = true;
    [Tooltip("剣（普通の一撃）で削る量。鉱石と同じ 2")]
    [SerializeField, Min(0f)] float meleeShellDamage = 2f;
    [Tooltip("耐久の升目を頭の上に出す（鉱石の耐久バーと同じ見た目）")]
    [SerializeField] bool showDurabilityBar = true;
    [Tooltip("殻が全部剥がれたら、この秒数ダウンして目を回す（頭の上に「？」と星）。ダメージはダウンの倍率")]
    [SerializeField, Min(0f)] float shellBreakDownSeconds = 5f;
    [Tooltip("殻がある間のダメージ倍率。")]
    [SerializeField, Range(0.1f, 1f)] float armoredDamageMultiplier = 0.7f;

    [Header("見た目")]
    [SerializeField] Shader crackShader;
    [Tooltip("殻の板の材質（リアル調の甲殻 M_GoroShell。元の絵＋傷の法線）。空なら体の材質のまま。")]
    [SerializeField] Material shellMaterial;
    [Tooltip("板の下の柔らかい体（と顔）の材質。リアル調の黒い皮（M_GoroSkin）。目は元の絵から発光で乗せる。空なら体の材質の色違い。")]
    [SerializeField] Material skinMaterial;
    [Tooltip("目の発光の強さ。")]
    [SerializeField, Min(0f)] float eyeEmission = 2.2f;
    [Tooltip("skinMaterial が空のときの柔らかい体の色。")]
    [SerializeField] Color softColor = new Color(1f, 0.78f, 0.72f, 1f);
    [Tooltip("柔らかい節を板から内側へ沈める量（メッシュの単位）。")]
    [SerializeField, Min(0f)] float softInset = 0.035f;
    [Tooltip("柔らかい節を板の真ん中へ縮める割合。")]
    [SerializeField, Range(0.5f, 1f)] float softShrink = 0.97f;
    [Tooltip("剥がれた板が割れる欠片の数。")]
    [SerializeField, Range(1, 5)] int shardsPerPlate = 3;
    [SerializeField, Min(0.3f)] float shardLife = 2.4f;
    [Header("割れた瞬間のつや（洗いたての皿）")]
    [SerializeField] Shader sheenShader;
    [Tooltip("体を走る光の帯の秒数。")]
    [SerializeField, Min(0.1f)] float sheenSeconds = 0.6f;
    [Tooltip("キラッと光る星の材質（空なら ElementCatalog の加算粒に星の絵）。")]
    [SerializeField] Material sparkleMaterial;
    [SerializeField] Texture2D sparkleTexture;
    [SerializeField, Min(0)] int sparkleCount = 10;
    [Tooltip("殻が割れた瞬間のひるみ（秒）。このあと逃げ出す。")]
    [SerializeField, Min(0f)] float breakStunSeconds = 0.9f;

    [Header("音")]
    [SerializeField] AudioClip crackClip;
    [SerializeField, Range(0f, 1f)] float crackVolume = 0.45f;
    [SerializeField] AudioClip breakClip;
    [SerializeField, Range(0f, 1f)] float breakVolume = 0.8f;
    [SerializeField] bool logPlates;

    static readonly int CrackId = Shader.PropertyToID("_Crack");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    static readonly Dictionary<Texture, Texture2D> s_eyeMaps = new Dictionary<Texture, Texture2D>();
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    // ------------------------------------------------------------------ 元メッシュごとの下ごしらえ

    sealed class Template
    {
        public Mesh Mesh;            // 元の頂点＋柔らかい節の頂点。三角形は個体ごとに入れる
        public Mesh CrackMesh;       // 板ごとに 1 番号。UV3 に休みの姿勢の位置
        public int BandCount;
        public int[][] PlateTris;    // 帯ごと（棘を含む）
        public int[][] SoftTris;     // 帯ごとの柔らかい節
        public int[] BodyTris;
        public int[][] PlateVerts;   // 帯ごとの頂点（元の番号。棘を含む）
        public Vector3[] BandCenter; // メッシュの空間
        public int[] BandBone;
        public bool[] ArmorMask;     // 体（顔）以外
        public Vector3[] Verts;
        public Vector3[] Normals;
        public BoneWeight[] Weights;
        public Matrix4x4[] Bind;
    }

    static readonly Dictionary<Mesh, Template> s_templates = new Dictionary<Mesh, Template>();
    static Material s_crackMat;

    Template _t;
    SkinnedMeshRenderer _r;
    SkinnedMeshRenderer _crackR;
    Mesh _mesh;
    Mesh _armorShell;
    Material _softMat;
    Material _shellMat;
    SkinnedMeshRenderer _sheenR;
    Mesh _sheenMesh;
    Material _sheenMat;
    float _sheenStart = -10f;
    ParticleSystem _sparkle;
    Material _sparkleMat;
    int _sparkleLeft;
    float _nextSparkle;
    bool _bigGlintPending;
    float _bigGlintAt;
    static readonly int SweepId = Shader.PropertyToID("_Sweep");
    float _hp;
    float[] _localCrack;   // 板ごとの、当たった所から広がるひび
    bool _peeled;
    bool _built;
    bool _crackDirty = true;
    MaterialPropertyBlock _mpb;
    Health _health;
    EnemyCombatVitality _vitality;
    EnemyElementArmor _armor;
    bool _wasStunned;
    float _noStunPeelUntil;
    Vector3 _lastHit;
    int _lastHitFrame = -10;
    float _lastHitTime = -10f;
    float _lastSkillHitTime = -10f;
    readonly List<int> _tris = new List<int>(4096);

    public int PlateCount => _t != null ? _t.BandCount : 0;
    public bool IsPeeled => _peeled;
    public int RemainingPlates => _t == null || _peeled ? 0 : _t.BandCount;
    public float ShellHp => _hp;
    public bool[] ArmorMask => _t != null ? _t.ArmorMask : null;
    /// <summary>板ごとのひびの量（0〜1）。殻全体の削れ具合の半分＋当たった所の近くほど濃い。</summary>
    public float CrackOf(int i) => _t == null || _peeled ? 0f : Mathf.Clamp01((1f - _hp / shellHp) * 0.55f + _localCrack[i] + BrinkCrackOf(i));

    /// <summary>ひびが入った（false）・全部剥がれた（true）。</summary>
    public event System.Action<bool> ShellHit;

    // ── 耐久の升目（鉱石の耐久バーをそのまま使う）──
    ShellDurabilityGauge _durability;

    void Start()
    {
        // 最小版（2026-11-12）: 弱点の技でしか割れないので、削る耐久のバーは出さない
        if (showDurabilityBar && !SpellEaterMinimalRules.ShellOnlyBreaksByWeakness && _t != null && !_peeled && _durability == null)
        {
            var go = new GameObject("ShellDurability");
            go.transform.SetParent(transform, false);
            _durability = go.AddComponent<ShellDurabilityGauge>();
            _durability.Init(this);
            float top = 1.6f;
            if (_r != null) top = Mathf.Max(top, _r.bounds.max.y - transform.position.y);
            ElementalOreHpBar.Create(_durability, top / Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.y)) + 0.35f);
        }
    }

    /// <summary>升目の数（鉱石と同じ: 固さ 6 なら 6 升、剣 1 振りで 2 升）。</summary>
    public int DurabilityMax => Mathf.Max(1, Mathf.CeilToInt(shellHp - 0.001f));
    public int DurabilityRemaining => _peeled || _t == null ? 0 : Mathf.Max(0, Mathf.CeilToInt(_hp - 0.001f));

    void Awake()
    {
        _health = GetComponent<Health>();
        _vitality = GetComponent<EnemyCombatVitality>();
        _armor = GetComponent<EnemyElementArmor>();
        // 2026-11-18 ごろつきはダウンしただけでは会心にしない（殻が割れた後だけ）。GorotsukiManaDrainDown が付かない個体でも効くようここでも切る
        var downForCrit = GetComponent<EnemyDownStateController>();
        if (downForCrit != null)
            downForCrit.CriticalWhileDowned = false;
        _mpb = new MaterialPropertyBlock();
        EnsureBuilt();
    }

    void OnEnable()
    {
        if (_armor != null) _armor.Hit += OnArmorHit;
        if (_health != null) _health.ReresolveDamageGuards();
        if (_health != null && _health.OnDeath != null) _health.OnDeath.AddListener(OnDiedForGauntlet);
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += OnAbsorbedFrom;
    }

    // ゴロツキの籠手を落とす（2026-11-13。最初の 1 体は必ず・あとは 10%）
    void OnDiedForGauntlet()
    {
        GorotsukiGauntletDrop.OnGorotsukiDied(transform);
        // 倒れたら殻も弾け飛ぶ（2026-11-16 本人「ごろつきが死ぬ時も殻を弾けさせよう」）
        if (ShatterOnDeath && _t != null && !_peeled)
        {
            _dying = true;
            // 突進で倒したときは、殻の欠片を突進の向きの円錐へ飛ばす（2026-11-19）
            _rushKillDir = (RushKillTuning.Enabled && PlayerSpinChargeSkill.RushHitInProgress)
                ? PlayerSpinChargeSkill.RushHitDirection
                : Vector3.zero;
            try { PeelAll(Center(), "倒れた"); }
            finally { _rushKillDir = Vector3.zero; }
        }
    }

    Vector3 _rushKillDir;   // 突進で倒された瞬間だけ入る。ゼロなら今まで通り（2026-11-19）

    /// <summary>ON: 倒れたときに残っている殻を弾けさせる（2026-11-16）。</summary>
    public static bool ShatterOnDeath = true;
    bool _dying;

    void OnDisable()
    {
        if (_armor != null) _armor.Hit -= OnArmorHit;
        if (_health != null && _health.OnDeath != null) _health.OnDeath.RemoveListener(OnDiedForGauntlet);
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnAbsorbedFrom;
    }

    // 2026-11-06 本人「吸っただけで甲羅が割れるのはおかしい。吸っても割れないようにして」。
    // 魔法を吸われたあとのよろけ・ダウン（吸収スタン）では殻を削らない。よろけが解けるまで（最長 8 秒）守る。
    bool _absorbGuard;
    string _lastSourceName = "なし";
    float _absorbGuardSince;

    void OnAbsorbedFrom(Transform dealer)
    {
        if (dealer == null || dealer.root != transform.root) return;
        _absorbGuard = true;
        _absorbGuardSince = Time.time;
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_armorShell != null) Destroy(_armorShell);
        if (_softMat != null) Destroy(_softMat);
        if (_shellMat != null) Destroy(_shellMat);
        if (_sheenMesh != null) Destroy(_sheenMesh);
        if (_sheenMat != null) Destroy(_sheenMat);
        if (_sparkleMat != null) Destroy(_sparkleMat);
    }

    /// <summary>このメッシュ（体）を板つきに差し替えたか。属性の鎧の見た目が使う。</summary>
    public bool Owns(Renderer r)
    {
        EnsureBuilt();
        return _r != null && r == _r;
    }

    public void EnsureBuilt()
    {
        if (_built) return;
        _built = true;
        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r == null || r.sharedMesh == null) continue;
            Template t = GetTemplate(r.sharedMesh);
            if (t == null) continue;
            _t = t;
            _r = r;
            break;
        }
        if (_t == null)
        {
            Debug.LogWarning("[ShellPlates] 板に分けられる体が見つからない", this);
            return;
        }

        Material[] mats = _r.sharedMaterials;
        Material body = mats.Length > 0 ? mats[0] : null;
        _mesh = Instantiate(_t.Mesh);
        _mesh.name = _t.Mesh.name + "_Inst";
        _hp = shellHp;
        _localCrack = new float[_t.BandCount];
        _peeled = false;
        RebuildTris();
        _r.sharedMesh = _mesh;
        Material soft = SoftMaterial(body);
        Material plate = body;
        if (shellMaterial != null)
        {
            _shellMat = new Material(shellMaterial) { name = shellMaterial.name + "_Inst", hideFlags = HideFlags.DontSave };
            plate = _shellMat;
        }
        _r.sharedMaterials = new[] { plate, soft, soft };   // 顔も柔らかい体と同じ色（本人「顔の色と体の色同じに」）
        CreateCrackRenderer();
    }

    Material SoftMaterial(Material body)
    {
        if (body == null) return null;
        if (_softMat != null) return _softMat;
        Texture eyes = EyeMap(body.HasProperty(BaseMapId) ? body.GetTexture(BaseMapId) : null);
        Material m;
        if (skinMaterial != null)
        {
            // リアル調の黒い皮（2026-10-28 本人「肌は元の色の黒に。質感をリアル調に」）。目は元の絵の目だけを発光で乗せる
            m = new Material(skinMaterial) { name = skinMaterial.name + "_Inst", hideFlags = HideFlags.DontSave };
            if (eyes != null && m.HasProperty(EmissionMapId))
            {
                m.SetTexture(EmissionMapId, eyes);
                m.SetColor(EmissionColorId, Color.white * eyeEmission);
                m.EnableKeyword("_EMISSION");
            }
        }
        else
        {
            // 体の材質は個体ごとに複製されている（レア枠の縁取りなど）ので、柔らかい節の材質も個体ごとに持つ
            m = new Material(body) { name = body.name + "_SoftLarva", hideFlags = HideFlags.DontSave };
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, softColor);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, softColor);
            if (m.HasProperty(BaseMapId)) m.SetTexture(BaseMapId, null);
        }
        _softMat = m;
        return m;
    }

    /// <summary>殻の絵から目（鮮やかな桃色）だけ残して、ほかを黒にした絵（発光用）。</summary>
    static Texture2D EyeMap(Texture src)
    {
        if (src == null) return null;
        if (s_eyeMaps.TryGetValue(src, out Texture2D hit) && hit != null) return hit;
        int w = Mathf.Min(src.width, 512), h = Mathf.Min(src.height, 512);
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(src, rt);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = src.name + "_Eyes", hideFlags = HideFlags.DontSave };
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        Color32[] px = tex.GetPixels32();
        for (int i = 0; i < px.Length; i++)
        {
            Color32 c = px[i];
            // 目: 赤と青が強くて緑が弱い（桃色〜白）。それ以外は黒（発光しない）
            bool eye = c.r > 150 && c.b > 120 && c.g < c.r - 40;
            bool eyeCore = c.r > 230 && c.g > 200 && c.b > 230;   // 目の中心の白
            if (!eye && !eyeCore) px[i] = new Color32(0, 0, 0, 255);
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        s_eyeMaps[src] = tex;
        return tex;
    }

    void CreateCrackRenderer()
    {
        Shader sh = crackShader != null ? crackShader : Shader.Find("DIMAZE/ShellCrack");
        if (sh == null) return;
        if (s_crackMat == null) s_crackMat = new Material(sh) { name = "ShellCrack", hideFlags = HideFlags.DontSave };
        var go = new GameObject("ShellCrack_VFX");
        go.transform.SetParent(_r.transform.parent, false);
        go.transform.localPosition = _r.transform.localPosition;
        go.transform.localRotation = _r.transform.localRotation;
        go.transform.localScale = _r.transform.localScale;
        go.layer = _r.gameObject.layer;
        _crackR = go.AddComponent<SkinnedMeshRenderer>();
        _crackR.sharedMesh = _t.CrackMesh;
        _crackR.bones = _r.bones;
        _crackR.rootBone = _r.rootBone;
        _crackR.localBounds = _r.localBounds;
        _crackR.updateWhenOffscreen = _r.updateWhenOffscreen;
        var mats = new Material[_t.BandCount];
        for (int i = 0; i < mats.Length; i++) mats[i] = s_crackMat;
        _crackR.sharedMaterials = mats;
        _crackR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _crackR.receiveShadows = false;
        _crackR.enabled = false;
    }

    // ------------------------------------------------------------------ 毎フレーム

    void Update()
    {
        if (_t == null) return;
        bool dead = _health != null && _health.IsDead;
        if (dead)
        {
            if (_crackR != null && _crackR.enabled) _crackR.enabled = false;
            return;
        }

        // よろけ（殴られた瞬間の小さな怯みは別。殴りの削りと二重にしない）
        bool stunned = _vitality != null && _vitality.IsStunned;
        if (_absorbGuard && ((!stunned && Time.time - _absorbGuardSince > 0.5f) || Time.time - _absorbGuardSince > 8f))
            _absorbGuard = false;
        // よろけで削るのは、技で入ったよろけだけ（剣の連撃のよろけでは削らない）
        if (stunned && !_wasStunned && !_absorbGuard && Time.time >= _noStunPeelUntil && Time.time - _lastHitTime > 0.6f && stunDamage > 0f && !_peeled
            && Time.time - _lastSkillHitTime < 1.0f)
            DamageShell(stunDamage, RecentHitOrCenter(), false, "よろけ");
        _wasStunned = stunned;

        if (_crackDirty) ApplyCracks();
        TickCleanShine();
    }

    // ------------------------------------------------------------------ 割れた瞬間のつや

    void PlayCleanShine()
    {
        if (_r == null || _t == null) return;
        Shader sh = sheenShader != null ? sheenShader : Shader.Find("DIMAZE/CleanSheen");
        if (sh != null)
        {
            if (_sheenR == null)
            {
                _sheenMesh = Instantiate(_t.Mesh);
                _sheenMesh.name = _t.Mesh.name + "_Sheen";
                var tris = new List<int>(_t.BodyTris);
                for (int b = 0; b < _t.BandCount; b++) tris.AddRange(_t.SoftTris[b]);
                _sheenMesh.subMeshCount = 1;
                _sheenMesh.SetTriangles(tris, 0, false);
                var go = new GameObject("CleanSheen_VFX");
                go.transform.SetParent(_r.transform.parent, false);
                go.transform.localPosition = _r.transform.localPosition;
                go.transform.localRotation = _r.transform.localRotation;
                go.transform.localScale = _r.transform.localScale;
                go.layer = _r.gameObject.layer;
                _sheenR = go.AddComponent<SkinnedMeshRenderer>();
                _sheenR.sharedMesh = _sheenMesh;
                _sheenR.bones = _r.bones;
                _sheenR.rootBone = _r.rootBone;
                _sheenR.localBounds = _r.localBounds;
                _sheenR.updateWhenOffscreen = _r.updateWhenOffscreen;
                _sheenMat = new Material(sh) { name = "CleanSheen", hideFlags = HideFlags.DontSave };
                _sheenR.sharedMaterial = _sheenMat;
                _sheenR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _sheenR.receiveShadows = false;
            }
            _sheenR.enabled = true;
            _sheenStart = Time.time;
        }
        if (sparkleCount > 0 && EnsureSparkle())
        {
            _sparkleLeft = sparkleCount;
            _nextSparkle = Time.time + 0.05f;
            _bigGlintPending = true;
            _bigGlintAt = Time.time + sheenSeconds * 0.85f;   // 光の筋が通り過ぎたら、てっぺんで大きく「キラーン」
        }
    }

    bool EnsureSparkle()
    {
        if (_sparkle != null) return true;
        Material src = sparkleMaterial;
        if (src == null)
        {
            ElementCatalog cat = ElementCatalog.Instance;
            if (cat == null || cat.particleAdditive == null) return false;
            _sparkleMat = new Material(cat.particleAdditive) { name = "ShellSparkle", hideFlags = HideFlags.DontSave };
            if (sparkleTexture != null)
            {
                if (_sparkleMat.HasProperty("_BaseMap")) _sparkleMat.SetTexture("_BaseMap", sparkleTexture);
                if (_sparkleMat.HasProperty("_MainTex")) _sparkleMat.SetTexture("_MainTex", sparkleTexture);
            }
            src = _sparkleMat;
        }
        var go = new GameObject("ShellSparkle_VFX");
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;
        _sparkle = go.AddComponent<ParticleSystem>();
        var main = _sparkle.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = false;
        main.loop = false;
        main.maxParticles = 64;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.32f);
        main.startSpeed = 0f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var em = _sparkle.emission; em.enabled = false;
        var sh = _sparkle.shape; sh.enabled = false;
        var sz = _sparkle.sizeOverLifetime; sz.enabled = true;
        var curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0f));
        sz.size = new ParticleSystem.MinMaxCurve(1f, curve);
        var col = _sparkle.colorOverLifetime; col.enabled = true;
        var grad = new Gradient();
        main.startColor = new Color(2.2f, 2.3f, 2.6f, 1f);   // 加算で白く飛ぶように明るく（灰色に見えない）
        grad.SetKeys(new[] { new GradientColorKey(new Color(1f, 1f, 1f), 0f), new GradientColorKey(new Color(0.85f, 0.95f, 1f), 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
        var rot = _sparkle.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = src;
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.sortingFudge = -10f;
        return true;
    }

    void TickCleanShine()
    {
        if (_sheenR != null && _sheenR.enabled)
        {
            float k = (Time.time - _sheenStart) / sheenSeconds;
            if (k >= 1f) _sheenR.enabled = false;
            else
            {
                // 休みの姿勢の x は ±0.45 くらい。帯の傾き分も含めて端から端へ
                float sweep = Mathf.Lerp(-1.2f, 1.2f, Mathf.SmoothStep(0f, 1f, k));
                _sheenR.GetPropertyBlock(_mpb);
                _mpb.SetFloat(SweepId, sweep);
                _sheenR.SetPropertyBlock(_mpb);
            }
        }
        if (_bigGlintPending && _sparkle != null && Time.time >= _bigGlintAt)
        {
            _bigGlintPending = false;
            // 一番上の点で大きく光る
            Vector3[] w2 = SkinAll(out Vector3[] n2, true);
            int top = 0;
            for (int i = 1; i < w2.Length; i++) if (w2[i].y > w2[top].y) top = i;
            var big = new ParticleSystem.EmitParams
            {
                position = w2[top] + Vector3.up * 0.08f + (Camera.main != null ? -Camera.main.transform.forward * 0.2f : Vector3.zero),
                startSize = 0.95f,
                startLifetime = 0.55f,
                rotation = 0f,
                velocity = Vector3.zero,
                applyShapeToPosition = false,
            };
            _sparkle.Emit(big, 1);
        }
        if (_sparkleLeft > 0 && _sparkle != null && Time.time >= _nextSparkle)
        {
            _nextSparkle = Time.time + Random.Range(0.02f, 0.06f);
            _sparkleLeft--;
            // 体の表面の点（焼いたメッシュから）
            // 体の表面の点（上を向いた面を優先。下側で光っても見えない）
            Vector3[] world = SkinAll(out Vector3[] nrm, true);
            int v = -1;
            for (int tries = 0; tries < 24; tries++)
            {
                int c = Random.Range(0, world.Length);
                if (nrm[c].y > 0.15f) { v = c; break; }
            }
            if (v < 0) return;
            var ep = new ParticleSystem.EmitParams
            {
                position = world[v] + nrm[v] * 0.05f,
                velocity = nrm[v] * 0.15f + Vector3.up * 0.12f,
                applyShapeToPosition = false,
            };
            _sparkle.Emit(ep, 1);
        }
    }

    void ApplyCracks()
    {
        _crackDirty = false;
        if (_crackR == null) return;
        bool any = false;
        for (int i = 0; i < _t.BandCount; i++)
        {
            float c = CrackOf(i);
            if (c > 0.001f) any = true;
            _crackR.GetPropertyBlock(_mpb, i);
            _mpb.SetFloat(CrackId, c);
            _crackR.SetPropertyBlock(_mpb, i);
        }
        _crackR.enabled = any;
    }

    Vector3 Center() => _r != null ? _r.bounds.center : transform.position + Vector3.up * 0.6f;

    Vector3 RecentHitOrCenter() => Time.frameCount - _lastHitFrame <= 2 ? _lastHit : Center();

    // ------------------------------------------------------------------ ダメージ

    /// <summary>殻が割れた後（二度と戻らない）は、プレイヤーの一撃が全部会心（2026-11-18 本人「ごろつきだと殻が割れるとクリティカル」）。死んだ後は対象外。</summary>
    public bool GuaranteesCritical(in DamageHitContext context) =>
        _peeled && !(_health != null && _health.IsDead);

    public float ModifyIncomingDamage(float amount, in DamageHitContext context)
    {
        if (amount <= 0f || _t == null || _peeled || context.IsDamageOverTime)
            return amount;
        if (_health != null && _health.IsDead)
            return amount;

        Vector3 at = context.WorldHitPoint ?? Center();
        _lastSourceName = context.DamageSource != null ? context.DamageSource.name : "なし";
        _lastHit = at;
        _lastHitFrame = Time.frameCount;
        _lastHitTime = Time.time;

        // 反対の属性の技（炎の鎧に氷・氷の鎧に炎）は一撃で割る
        if (_armor != null && context.IsSkillDamage && !SpellEaterMinimalRules.ShellNeverBreaks
            && EnemyElementArmor.Classify(_armor.Element, context.Elements) == ArmorHitRelation.Weakness)
        {
            PeelAll(at, "弱点の技");
            return amount;
        }

        // 割れる寸前の殻（最初の檻の間・2026-11-14）: 突進 1 回で割れる（本人 06:18「突進だけ」）
        if (_brink && context.IsSkillDamage && (PlayerSpinChargeSkill.RushHitInProgress || !BrinkRushOnly))
        {
            PeelAll(at, "割れる寸前の殻");
            return amount;
        }

        // 拳は殻を通らない（2026-11-14 本人「殻が割れた場合は拳でもダメージが入るように」→ 割れる前は 0）
        if (SpellEaterMinimalRules.ShellBlocksBareHands && SimpleSwordAttack.BareHandHitInProgress && !context.IsSkillDamage)
        {
            ShellHit?.Invoke(false);
            // 0 ダメージだと体力が減らないので、眠っているゴロツキが起きなかった → 殴られたら起きる
            var sleeper = GetComponent<GorotsukiCombatAI>();
            if (sleeper != null && sleeper.IsSleeping) sleeper.WakeUp(context.DamageSource);
            return 0f;
        }

        // 技だけが殻を削る（剣・会心では削れない。殻の上から体へのダメージは減るだけで通る）
        _lastSkillHitTime = context.IsSkillDamage ? Time.time : _lastSkillHitTime;
        // 最小版（2026-11-12 本人「殻は弱点属性じゃなかったら割れないようにしよう」）: 弱点でなければ削らない（ひびの手応えだけ）
        if (SpellEaterMinimalRules.ShellOnlyBreaksByWeakness)
            ShellHit?.Invoke(false);
        else if (context.IsSkillDamage)
            DamageShell(strongHitDamage, at, true, null);
        else if (meleeChipsShell)
            DamageShell(meleeShellDamage, at, true, "剣");
        else if (swordCrackFx)
            ShellHit?.Invoke(false);
        return amount * armoredDamageMultiplier * DungeonGen.FloorTraits.ShellDamageMul;   // 殻の層でさらに硬い
    }

    void OnArmorHit(ArmorHitRelation rel, bool broken)
    {
        if (!broken || _t == null || _peeled) return;
        if (SpellEaterMinimalRules.ShellNeverBreaks) return;   // 最小版（2026-11-13）: 割れない
        if (SpellEaterMinimalRules.ShellOnlyBreaksByWeakness && rel != ArmorHitRelation.Weakness) return;   // 最小版: 弱点でなければ割れない
        if (Time.time - _lastSkillHitTime > 0.3f) return;   // 剣で属性の鎧が割れても、殻は割れない（技のときだけ）
        _noStunPeelUntil = Time.time + 0.5f;   // 割れたよろけで、重ねて削らない
        PeelAll(RecentHitOrCenter(), "鎧が割れた");
    }

    /// <summary>殻を削る。当たった所に近い板ほどひびが濃くなり、固さが尽きたら全部剥がれる。</summary>
    void DamageShell(float d, Vector3 at, bool sound, string why)
    {
        if (_t == null || _peeled || d <= 0f) return;
        if (SpellEaterMinimalRules.ShellNeverBreaks) { if (sound) Play(crackClip, crackVolume, at, Random.Range(0.95f, 1.1f)); ShellHit?.Invoke(false); return; }   // 最小版: 割れない（手応えだけ）
        _hp -= d;
        _crackDirty = true;
        if (_hp <= 0.001f)
        {
            PeelAll(at, why ?? "固さが尽きた");
            return;
        }
        // 当たった所から広がるひび（一番近い板に強く、隣に弱く）
        int b = Nearest(at);
        float k = d / shellHp;
        if (b >= 0)
        {
            _localCrack[b] = Mathf.Min(1f, _localCrack[b] + k * 1.6f);
            if (b - 1 >= 0) _localCrack[b - 1] = Mathf.Min(1f, _localCrack[b - 1] + k * 0.7f);
            if (b + 1 < _t.BandCount) _localCrack[b + 1] = Mathf.Min(1f, _localCrack[b + 1] + k * 0.7f);
        }
        if (sound)
            Play(crackClip, crackVolume, at, Random.Range(0.95f, 1.1f));
        ShellHit?.Invoke(false);
        if (logPlates) Debug.Log($"[ShellPlates] {name}: {why ?? "ひび"} {d}。残り {_hp:0.0}/{shellHp}");
    }

    /// <summary>殻を全部いっぺんに剥がす（まばらには剥がれない）。</summary>
    public void PeelAll(Vector3 at, string why = null)
    {
        if (_t == null || _peeled) return;
        // 2026-11-06 何で割れたかを必ず残す（「吸っただけで割れる」の確認用）
        Debug.Log($"[ShellPlates] {name}: 殻が剥がれた（{why ?? "?"}）最後に当たったもの={_lastSourceName} 吸収の守り={_absorbGuard}", this);
        Vector3[] world = SkinAll(out Vector3[] nrm);
        _peeled = true;
        _hp = 0f;
        _crackDirty = true;
        RebuildTris();
        if (_armor != null)
            _armor.BlockReform();   // 殻が剥がれたら属性の鎧も戻らない（本人「割れたらまた着ることはない」）
        // 割れたらしばらくダウンして目を回す（2026-11-12 本人「甲羅を壊されたらしばらくダウン」「ダウンは基本？でくるくる」）。
        // 目を回す見た目は GorotsukiManaDrainDown（ダウンは全部目を回す）。ダウン側の止め演出は出さない
        var down = GetComponent<EnemyDownStateController>();
        if (_dying) { }   // 倒れたときは弾けるだけ（ダウン・ひるみは無し）
        else if (shellBreakDownSeconds > 0f && down != null && !(_vitality != null && _vitality.IsDead))
        {
            down.BeginScriptedDown(shellBreakDownSeconds + (_brink ? BrinkExtraDownSeconds : 0f), presentation: false);   // 「？」は GorotsukiManaDrainDown が出す
        }
        else if (_vitality != null && !_vitality.IsDead && !_vitality.IsStunned)
            _vitality.TryBeginForcedTimedStun(breakStunSeconds);   // ダウンの部品が無い敵は今までどおり少しひるむ
        if (_durability != null) Destroy(_durability.gameObject);
        for (int pass = 0; pass < (_brink ? 2 : 1); pass++)   // 割れる寸前の殻は欠片を倍に
            for (int b = 0; b < _t.BandCount; b++)
                SpawnShards(b, world, nrm, at);
        PlayCleanShine();
        Play(breakClip, breakVolume, at, Random.Range(0.92f, 1.08f));
        OnPeeledForImpact(at);
        ShellHit?.Invoke(true);
        if (logPlates) Debug.Log($"[ShellPlates] {name}: {why}で殻が全部剥がれた");
    }

    int Nearest(Vector3 world)
    {
        int best = -1;
        float bestD = float.MaxValue;
        Transform[] bones = _r.bones;
        for (int i = 0; i < _t.BandCount; i++)
        {
            float d = (BandWorldCenter(i, bones) - world).sqrMagnitude;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    Vector3 BandWorldCenter(int b, Transform[] bones)
    {
        int bi = _t.BandBone[b];
        if (bones == null || bi < 0 || bi >= bones.Length || bones[bi] == null)
            return _r.transform.TransformPoint(_t.BandCenter[b]);
        return bones[bi].localToWorldMatrix.MultiplyPoint3x4(_t.Bind[bi].MultiplyPoint3x4(_t.BandCenter[b]));
    }

    // ------------------------------------------------------------------ メッシュ

    void RebuildTris()
    {
        _tris.Clear();
        for (int b = 0; b < _t.BandCount; b++)
            if (!_peeled) _tris.AddRange(_t.PlateTris[b]);
        _mesh.SetTriangles(_tris, 0, false);
        _tris.Clear();
        for (int b = 0; b < _t.BandCount; b++)
            if (_peeled) _tris.AddRange(_t.SoftTris[b]);
        _mesh.SetTriangles(_tris, 2, false);
        if (_armorShell != null) FillArmorShell();
    }

    /// <summary>属性の鎧の膜（氷の殻など）に使うメッシュ。残っている板＋剥がれた所の柔らかい節。剥がれるたびに更新する。</summary>
    public Mesh ArmorShellMesh
    {
        get
        {
            EnsureBuilt();
            if (_t == null) return null;
            if (_armorShell == null)
            {
                _armorShell = Instantiate(_t.Mesh);
                _armorShell.name = _t.Mesh.name + "_ArmorShell";
                _armorShell.subMeshCount = 1;
                FillArmorShell();
            }
            return _armorShell;
        }
    }

    /// <summary>
    /// 殻の板（棘を含む）だけを、骨の無い普通のメッシュとして取り出す。休みの姿勢・元のメッシュの空間のまま（2026-11-13・ゴロツキの籠手の見た目）。
    /// bodyCenter は柔らかい体の真ん中（殻の内側がどちらかを決めるのに使う）。
    /// </summary>
    public Mesh BakePlatesMesh(out Vector3 bodyCenter)
    {
        EnsureBuilt();
        bodyCenter = Vector3.zero;
        if (_t == null) return null;
        Vector2[] srcUv = _t.Mesh.uv;
        var map = new Dictionary<int, int>();
        var verts = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>();
        for (int b = 0; b < _t.BandCount; b++)
            foreach (int i in _t.PlateTris[b])
            {
                if (!map.TryGetValue(i, out int j))
                {
                    j = verts.Count; map[i] = j;
                    verts.Add(_t.Verts[i]);
                    nrm.Add(i < _t.Normals.Length ? _t.Normals[i] : Vector3.up);
                    uv.Add(srcUv != null && i < srcUv.Length ? srcUv[i] : Vector2.zero);
                }
                tris.Add(j);
            }
        int bodyN = 0;
        foreach (int i in _t.BodyTris) { bodyCenter += _t.Verts[i]; bodyN++; }
        if (bodyN > 0) bodyCenter /= bodyN;
        var m = new Mesh { name = "GorotsukiShellPlates_Baked" };
        if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(verts); m.SetNormals(nrm); m.SetUVs(0, uv); m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }

    void FillArmorShell()
    {
        var list = new List<int>(4096);
        for (int b = 0; b < _t.BandCount; b++)
            list.AddRange(_peeled ? _t.SoftTris[b] : _t.PlateTris[b]);
        _armorShell.SetTriangles(list, 0, false);
    }

    Vector3[] SkinAll(out Vector3[] normals, bool includeBody = false)
    {
        Transform[] bones = _r.bones;
        Matrix4x4[] m = new Matrix4x4[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            m[i] = bones[i] != null ? bones[i].localToWorldMatrix * _t.Bind[i] : _r.transform.localToWorldMatrix;
        int n = _t.Verts.Length;
        var world = new Vector3[n];
        normals = new Vector3[n];
        for (int v = 0; v < n; v++)
        {
            if (!includeBody && !_t.ArmorMask[v]) continue;
            BoneWeight w = _t.Weights[v];
            Vector3 p = _t.Verts[v];
            Vector3 q = _t.Normals[v];
            Vector3 wp = m[w.boneIndex0].MultiplyPoint3x4(p) * w.weight0;
            Vector3 wn = m[w.boneIndex0].MultiplyVector(q) * w.weight0;
            if (w.weight1 > 0f) { wp += m[w.boneIndex1].MultiplyPoint3x4(p) * w.weight1; wn += m[w.boneIndex1].MultiplyVector(q) * w.weight1; }
            if (w.weight2 > 0f) { wp += m[w.boneIndex2].MultiplyPoint3x4(p) * w.weight2; wn += m[w.boneIndex2].MultiplyVector(q) * w.weight2; }
            if (w.weight3 > 0f) { wp += m[w.boneIndex3].MultiplyPoint3x4(p) * w.weight3; wn += m[w.boneIndex3].MultiplyVector(q) * w.weight3; }
            world[v] = wp;
            normals[v] = wn.normalized;
        }
        return world;
    }

    void SpawnShards(int b, Vector3[] world, Vector3[] nrm, Vector3 at)
    {
        int[] tris = _t.PlateTris[b];
        if (tris.Length < 3) return;
        Vector3 center = BandWorldCenter(b, _r.bones);
        Vector3 body = Center();
        Vector3 axis = transform.right;
        // 三角形を横の位置で shardsPerPlate 個に分ける
        float lo = float.MaxValue, hi = float.MinValue;
        int triCount = tris.Length / 3;
        var key = new float[triCount];
        for (int t = 0; t < triCount; t++)
        {
            Vector3 c = (world[tris[t * 3]] + world[tris[t * 3 + 1]] + world[tris[t * 3 + 2]]) / 3f;
            float s = Vector3.Dot(c - center, axis);
            key[t] = s;
            lo = Mathf.Min(lo, s);
            hi = Mathf.Max(hi, s);
        }
        int pieces = Mathf.Max(1, shardsPerPlate);
        float span = Mathf.Max(1e-4f, hi - lo);
        Material mat = _r.sharedMaterials.Length > 0 ? _r.sharedMaterials[0] : null;
        Color tint = ShardTint();
        float floorY = transform.position.y;
        for (int p = 0; p < pieces; p++)
        {
            var map = new Dictionary<int, int>();
            var vs = new List<Vector3>();
            var ns = new List<Vector3>();
            var uvs = new List<Vector2>();
            var idx = new List<int>();
            Vector3 sum = Vector3.zero;
            for (int t = 0; t < triCount; t++)
            {
                int piece = Mathf.Min(pieces - 1, Mathf.FloorToInt((key[t] - lo) / span * pieces));
                if (piece != p) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = tris[t * 3 + k];
                    if (!map.TryGetValue(v, out int ni))
                    {
                        ni = vs.Count;
                        map[v] = ni;
                        vs.Add(world[v]);
                        ns.Add(nrm[v]);
                        uvs.Add(v < _uv.Length ? _uv[v] : Vector2.zero);
                        sum += world[v];
                    }
                    idx.Add(ni);
                }
            }
            if (idx.Count < 3) continue;
            Vector3 pivot = sum / vs.Count;
            float radius = 0f;
            for (int i = 0; i < vs.Count; i++)
            {
                vs[i] -= pivot;
                radius = Mathf.Max(radius, vs[i].magnitude);
            }
            var mesh = new Mesh { name = "GoroShellShard" };
            mesh.SetVertices(vs);
            mesh.SetNormals(ns);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(idx, 0, true);

            var go = new GameObject("GoroShellShard_Vfx");
            go.transform.position = pivot;
            go.layer = _r.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (tint != Color.white && mat != null)
            {
                var block = new MaterialPropertyBlock();
                if (mat.HasProperty(BaseColorId)) block.SetColor(BaseColorId, mat.GetColor(BaseColorId) * tint);
                mr.SetPropertyBlock(block);
            }

            Vector3 outDir = (pivot - body);
            outDir = outDir.sqrMagnitude > 1e-4f ? outDir.normalized : Vector3.up;
            Vector3 away = pivot - at; away.y = 0f;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : outDir;
            Vector3 vel = (outDir * 0.9f + away * 0.6f + Vector3.up * Random.Range(0.7f, 1.2f)).normalized * Random.Range(2.6f, 4.4f);
            if (_rushKillDir.sqrMagnitude > 1e-6f)
            {
                // 突進の向きへ、左右に割れて弾く（2026-11-19。真ん中は空ける ―― 突き抜けるプレイヤーとカメラにかぶるため）
                Vector3 cone = Quaternion.AngleAxis(RushKillTuning.SplitYaw(RushKillTuning.ShellConeMinDegrees, RushKillTuning.ShellConeDegrees), Vector3.up) * _rushKillDir.normalized;
                vel = (cone + Vector3.up * Random.Range(0.35f, 0.8f)).normalized * Random.Range(2.6f, 4.4f) * RushKillTuning.ShellSpeedScale;
            }
            go.AddComponent<ShellPlateDebris>().Init(mesh, vel, Random.onUnitSphere, Random.Range(300f, 720f), floorY, shardLife * Random.Range(0.85f, 1.15f), radius);
        }
    }

    Vector2[] _uvCache;
    Vector2[] _uv
    {
        get
        {
            if (_uvCache == null) _uvCache = _t.Mesh.uv;
            return _uvCache;
        }
    }

    Color ShardTint()
    {
        if (_armor == null || !_armor.IsArmored) return Color.white;
        return EnemyElementArmorVisual.BaseTintOf(_armor.Element);
    }

    void Play(AudioClip clip, float volume, Vector3 at, float pitch)
    {
        if (clip == null) return;
        CombatOneShotAudio.PlayAtPoint(clip, at, volume, pitch * 0.98f, pitch * 1.02f, emitWorldSound: false, spatialBlend: 0.8f);
    }

    // ------------------------------------------------------------------ 下ごしらえ

    Template GetTemplate(Mesh src)
    {
        if (s_templates.TryGetValue(src, out Template hit)) return hit;
        Template t = null;
        try { t = BuildTemplate(src); }
        catch (System.Exception e) { Debug.LogWarning("[ShellPlates] 板に分けられなかった: " + e.Message); }
        s_templates[src] = t;
        return t;
    }

    Template BuildTemplate(Mesh src)
    {
        if (!src.isReadable || src.subMeshCount != 1) return null;
        Vector3[] v = src.vertices;
        Vector3[] nr = src.normals;
        Vector4[] tg = src.tangents;
        Vector2[] uv = src.uv;
        BoneWeight[] bw = src.boneWeights;
        Matrix4x4[] bind = src.bindposes;
        int[] tri = src.triangles;
        int n = v.Length;
        if (bw.Length != n || bind.Length == 0) return null;

        int[] par = new int[n];
        for (int i = 0; i < n; i++) par[i] = i;
        int Find(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) par[a] = b; }
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < n; i++)
        {
            var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 1e4f), Mathf.RoundToInt(v[i].y * 1e4f), Mathf.RoundToInt(v[i].z * 1e4f));
            if (weld.TryGetValue(k, out int j)) Union(i, j); else weld[k] = i;
        }
        for (int i = 0; i + 2 < tri.Length; i += 3) { Union(tri[i], tri[i + 1]); Union(tri[i + 1], tri[i + 2]); }

        var comps = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            int c = Find(i);
            if (!comps.TryGetValue(c, out List<int> l)) comps[c] = l = new List<int>();
            l.Add(i);
        }
        if (comps.Count < 3) return null;

        Vector3 Ext(List<int> l)
        {
            Vector3 mn = v[l[0]], mx = v[l[0]];
            foreach (int i in l) { mn = Vector3.Min(mn, v[i]); mx = Vector3.Max(mx, v[i]); }
            return mx - mn;
        }
        Vector3 Mean(List<int> l)
        {
            Vector3 s = Vector3.zero;
            foreach (int i in l) s += v[i];
            return s / l.Count;
        }

        int body = -1; float bodyD = 0f, secondD = 0f;
        foreach (var kv in comps)
        {
            float d = Ext(kv.Value).magnitude;
            if (d > bodyD) { secondD = bodyD; bodyD = d; body = kv.Key; }
            else if (d > secondD) secondD = d;
        }
        if (body < 0 || bodyD < secondD * 1.25f) return null;

        int maxCount = 0;
        foreach (var kv in comps) if (kv.Key != body) maxCount = Mathf.Max(maxCount, kv.Value.Count);
        var bands = new List<int>();
        var spikes = new List<int>();
        foreach (var kv in comps)
        {
            if (kv.Key == body) continue;
            if (kv.Value.Count >= Mathf.Max(30, maxCount / 3)) bands.Add(kv.Key);
            else spikes.Add(kv.Key);
        }
        if (bands.Count < 2) return null;
        bands.Sort((a, b) => Mean(comps[b]).z.CompareTo(Mean(comps[a]).z));   // 頭から尻へ

        int bc = bands.Count;
        var compBand = new Dictionary<int, int>();
        var centers = new Vector3[bc];
        for (int b = 0; b < bc; b++) { compBand[bands[b]] = b; centers[b] = Mean(comps[bands[b]]); }
        foreach (int s in spikes)
        {
            Vector3 c = Mean(comps[s]);
            int best = 0; float bd = float.MaxValue;
            for (int b = 0; b < bc; b++) { float d = (centers[b] - c).sqrMagnitude; if (d < bd) { bd = d; best = b; } }
            compBand[s] = best;
        }

        // 柔らかい節: 帯（棘は除く）の頂点を複製して、角を丸め（ラプラシアン平滑化）、帯の真ん中へ縮め、内側へ沈める
        var adj = new List<int>[n];
        for (int i = 0; i + 2 < tri.Length; i += 3)
        {
            if (Find(tri[i]) == body) continue;
            for (int k = 0; k < 3; k++)
            {
                int a = tri[i + k], b2 = tri[i + (k + 1) % 3];
                if (adj[a] == null) adj[a] = new List<int>(6);
                if (adj[b2] == null) adj[b2] = new List<int>(6);
                if (!adj[a].Contains(b2)) adj[a].Add(b2);
                if (!adj[b2].Contains(a)) adj[b2].Add(a);
            }
        }
        var sv = (Vector3[])v.Clone();
        var sn = (Vector3[])nr.Clone();
        for (int it = 0; it < 10; it++)
        {
            var nv = (Vector3[])sv.Clone();
            var nn = (Vector3[])sn.Clone();
            for (int i = 0; i < n; i++)
            {
                if (adj[i] == null || adj[i].Count < 2) continue;
                Vector3 p = Vector3.zero, q = Vector3.zero;
                foreach (int j in adj[i]) { p += sv[j]; q += sn[j]; }
                nv[i] = Vector3.Lerp(sv[i], p / adj[i].Count, 0.6f);
                nn[i] = Vector3.Lerp(sn[i], q / adj[i].Count, 0.6f);
            }
            sv = nv; sn = nn;
        }
        var vOut = new List<Vector3>(v);
        var nOut = new List<Vector3>(nr);
        var tOut = tg.Length == n ? new List<Vector4>(tg) : null;
        var uOut = uv.Length == n ? new List<Vector2>(uv) : null;
        var wOut = new List<BoneWeight>(bw);
        var softIndex = new int[n];
        for (int i = 0; i < n; i++) softIndex[i] = -1;
        for (int b = 0; b < bc; b++)
        {
            Vector3 c = centers[b];
            foreach (int i in comps[bands[b]])
            {
                softIndex[i] = vOut.Count;
                Vector3 nn = i < sn.Length ? sn[i].normalized : Vector3.zero;
                vOut.Add(c + (sv[i] - c) * softShrink - nn * softInset);
                nOut.Add(nn);
                if (tOut != null) tOut.Add(tg[i]);
                if (uOut != null) uOut.Add(uv[i]);
                wOut.Add(bw[i]);
            }
        }

        var plateTris = new List<int>[bc];
        var softTris = new List<int>[bc];
        var plateVerts = new HashSet<int>[bc];
        for (int b = 0; b < bc; b++) { plateTris[b] = new List<int>(); softTris[b] = new List<int>(); plateVerts[b] = new HashSet<int>(); }
        var bodyTris = new List<int>();
        for (int i = 0; i + 2 < tri.Length; i += 3)
        {
            int c = Find(tri[i]);
            if (c == body) { bodyTris.Add(tri[i]); bodyTris.Add(tri[i + 1]); bodyTris.Add(tri[i + 2]); continue; }
            int b = compBand[c];
            for (int k = 0; k < 3; k++) { plateTris[b].Add(tri[i + k]); plateVerts[b].Add(tri[i + k]); }
            if (softIndex[tri[i]] >= 0 && softIndex[tri[i + 1]] >= 0 && softIndex[tri[i + 2]] >= 0)
            {
                softTris[b].Add(softIndex[tri[i]]);
                softTris[b].Add(softIndex[tri[i + 1]]);
                softTris[b].Add(softIndex[tri[i + 2]]);
            }
        }

        var mesh = new Mesh { name = src.name + "_Plates", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vOut);
        mesh.SetNormals(nOut);
        if (tOut != null) mesh.SetTangents(tOut);
        if (uOut != null) mesh.SetUVs(0, uOut);
        mesh.boneWeights = wOut.ToArray();
        mesh.bindposes = bind;
        mesh.subMeshCount = 3;
        var all = new List<int>();
        for (int b = 0; b < bc; b++) all.AddRange(plateTris[b]);
        mesh.SetTriangles(all, 0, false);
        mesh.SetTriangles(bodyTris, 1, false);
        mesh.SetTriangles(new List<int>(), 2, false);
        mesh.bounds = src.bounds;

        var crack = new Mesh { name = src.name + "_PlateCracks", hideFlags = HideFlags.DontSave };
        crack.SetVertices(v);
        crack.SetNormals(nr);
        crack.SetUVs(3, new List<Vector3>(v));
        crack.boneWeights = bw;
        crack.bindposes = bind;
        crack.subMeshCount = bc;
        for (int b = 0; b < bc; b++) crack.SetTriangles(plateTris[b], b, false);
        crack.bounds = src.bounds;

        var t = new Template
        {
            Mesh = mesh,
            CrackMesh = crack,
            BandCount = bc,
            PlateTris = new int[bc][],
            SoftTris = new int[bc][],
            BodyTris = bodyTris.ToArray(),
            PlateVerts = new int[bc][],
            BandCenter = centers,
            BandBone = new int[bc],
            ArmorMask = new bool[vOut.Count],
            Verts = v,
            Normals = nr,
            Weights = bw,
            Bind = bind,
        };
        for (int b = 0; b < bc; b++)
        {
            t.PlateTris[b] = plateTris[b].ToArray();
            t.SoftTris[b] = softTris[b].ToArray();
            t.PlateVerts[b] = new List<int>(plateVerts[b]).ToArray();
            // 帯が一番強く付いている骨
            var sum = new Dictionary<int, float>();
            foreach (int i in comps[bands[b]])
            {
                BoneWeight w = bw[i];
                void Add(int bi, float wt) { if (wt <= 0f) return; sum.TryGetValue(bi, out float s); sum[bi] = s + wt; }
                Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
            }
            int bestBone = 0; float bw0 = -1f;
            foreach (var kv in sum) if (kv.Value > bw0) { bw0 = kv.Value; bestBone = kv.Key; }
            t.BandBone[b] = bestBone;
        }
        for (int i = 0; i < vOut.Count; i++)
            t.ArmorMask[i] = i >= n || Find(i) != body;
        if (logPlates) Debug.Log($"[ShellPlates] {src.name}: 帯 {bc} 枚・棘 {spikes.Count} 本・体 {comps[body].Count} 頂点");
        return t;
    }
}

/// <summary>剥がれた殻の欠片。放物線で飛んで、床で跳ねて、縮んで消える。</summary>
public sealed class ShellPlateDebris : MonoBehaviour
{
    Mesh _mesh;
    Vector3 _vel;
    Vector3 _axis;
    float _spin;
    float _floorY;
    float _life;
    float _t;
    float _radius;
    bool _resting;

    public void Init(Mesh mesh, Vector3 velocity, Vector3 axis, float spinDegPerSec, float floorY, float life, float radius)
    {
        _mesh = mesh;
        _vel = velocity;
        _axis = axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.up;
        _spin = spinDegPerSec;
        _floorY = floorY;
        _life = life;
        _radius = Mathf.Max(0.02f, radius);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        _t += dt;
        if (!_resting)
        {
            _vel += Vector3.down * 14f * dt;
            Vector3 p = transform.position + _vel * dt;
            float rest = _floorY + _radius * 0.25f;
            if (p.y < rest)
            {
                p.y = rest;
                if (_vel.y < 0f)
                {
                    _vel.y = -_vel.y * 0.32f;
                    _vel.x *= 0.55f;
                    _vel.z *= 0.55f;
                    _spin *= 0.45f;
                    if (_vel.y < 0.5f) { _resting = true; _vel = Vector3.zero; }
                }
            }
            transform.position = p;
            transform.Rotate(_axis, _spin * dt, Space.World);
        }
        float k = Mathf.Clamp01((_life - _t) / 0.5f);
        transform.localScale = Vector3.one * k;
        if (_t >= _life) Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }
}


/// <summary>
/// 殻の耐久を、鉱石の耐久バー（<see cref="ElementalOreHpBar"/>）に見せるための窓口（2026-11-12）。
/// 敵の体の下の子に付く。剣の当たりからは見つからない（当たりは親をたどるので、子の部品は拾われない）＝二重に削られない。
/// 削るのは殻の本体（ダメージを受けたとき）だけ。ここからは削らない。
/// </summary>
public sealed class ShellDurabilityGauge : MonoBehaviour, IOreHittable
{
    GorotsukiShellPlates _plates;
    public void Init(GorotsukiShellPlates plates) => _plates = plates;
    public bool IsBroken => _plates == null || _plates.IsPeeled;
    public int Remaining => _plates != null ? _plates.DurabilityRemaining : 0;
    public int MaxDurability => _plates != null ? _plates.DurabilityMax : 1;
    public bool ApplyOreHit(int amount, Vector3 hitPoint, Transform attacker) => false;
}
