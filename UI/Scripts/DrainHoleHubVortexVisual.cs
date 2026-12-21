using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD のドレインホール（ホイールの軸）の「動く渦」（2026-10-26）。
///
/// 本人「ドレインホールに自然に目がいかない」。前は静止画のアイコンで、周りの空き枠の同心円と区別がつかなかった。
/// ここでは <c>DIMAZE/UI/VortexHub</c>（本物の渦と同じ作りの喉と縁）を Image の材質にして、
/// 状態に合わせて回す・開く・光らせる:
///
///   待機          … ゆっくり回って呼吸する（周辺視野が「動くもの」として拾う）
///   飲める攻撃あり … 速く回り、縁がシャードと同じ色で脈打ち、外へ輪が広がる（中央の「吸える！」の輪と同じ拍）
///   溜め          … 喉が半分開く
///   開いている    … 速く回って喉が全開、縁が明るい
///   飲んだ瞬間    … 一閃して大きい輪が広がる
///   クールダウン  … 沈んで灰色、ほぼ止まる
///
/// 色・回転・開きは Image の材質（複製）に毎フレーム書く。Image.color（PlayerDimDecoyCooldownHud が
/// 準備完了／CT／合図で塗り替える）はシェーダーの頂点色として上から掛かるので、そちらの合図も残る。
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainHoleHubVortexVisual : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("渦を描く Image（DimDecoyCooldownHud/Icon）。材質は複製して使う。")]
    [SerializeField] Image vortexImage;
    [Tooltip("DIMAZE/UI/VortexHub の材質。空なら Image の材質をそのまま複製する。")]
    [SerializeField] Material vortexMaterial;
    [Tooltip("広がる輪を置く親（空なら自分）。輪は渦の後ろに置く。")]
    [SerializeField] RectTransform pulseParent;

    [Header("回転（rad/s）と流れ")]
    [SerializeField] float spinIdle = 0.45f;
    [SerializeField] float spinIncoming = 1.4f;
    [SerializeField] float spinCharging = 2.4f;
    [SerializeField] float spinOpen = 4.6f;
    [SerializeField] float spinCooldown = 0.18f;
    [SerializeField] float flowIdle = 0.55f;
    [SerializeField] float flowIncoming = 1.2f;
    [SerializeField] float flowCharging = 1.9f;
    [SerializeField] float flowOpen = 3.4f;
    [SerializeField] float flowCooldown = 0.25f;

    [Header("明るさ")]
    [Tooltip("待機の呼吸: 基準 ± 振幅、1 秒あたりの回数")]
    [SerializeField] float glowBase = 0.95f;
    [SerializeField] float glowBreath = 0.12f;
    [SerializeField] float breathsPerSecond = 0.55f;
    [Tooltip("飲める攻撃が来ている間の脈。PlayerDimDecoyCooldownHud.incomingGlowPulsesPerSecond と同じ拍にすること")]
    [SerializeField] float incomingPulsesPerSecond = 3.2f;
    [SerializeField] float incomingGlowAdd = 0.55f;
    [SerializeField] float openGlow = 1.35f;
    [SerializeField] float absorbFlash = 1.9f;
    [SerializeField] float absorbFlashSeconds = 0.55f;
    [SerializeField] float cooldownGlow = 0.62f;

    [Header("広がる輪（ソナー）")]
    [Tooltip("飲める攻撃が来ている間に輪を出す拍（1 秒あたり）。中央の DrainHoleCenterPrompt.ringPulsesPerSecond と同じにする")]
    [SerializeField] float sonarPulsesPerSecond = 1.6f;
    [SerializeField] Color sonarColor = new(0.55f, 0.85f, 1f, 1f);
    [SerializeField] Color absorbRingColor = new(0.765f, 0.659f, 1f, 1f);
    [SerializeField, Min(0.1f)] float sonarSeconds = 0.75f;
    [SerializeField, Min(1f)] float sonarEndScale = 1.75f;
    [SerializeField, Range(0f, 1f)] float sonarAlpha = 0.7f;

    // 2026-11-11 本人「スペルイーターのアイコンを変えて、吸えるものが近くにある時は開花して、ない時は普通に閉じる様にすれば？」
    // 渦の上に、スペルイーターのつぼみ（Resources/SpellEaterBudIcon の 16 コマ。つぼみのモデルを開いて描き出した）を重ねる。
    // 開き具合は SpellEaterVisual.Bloom（手の甲のつぼみと同じ値）。渦は暗くして後ろの穴として残す。外へ広がる輪（吸える合図）は出さない。
    [Header("つぼみのアイコン")]
    [SerializeField] bool useBudIcon = true;
    [SerializeField] string budIconResources = "SpellEaterBudIcon";
    [SerializeField, Range(0.3f, 1.3f)] float budIconScale = 1.05f;
    [SerializeField, Range(0f, 1f)] float budBackdropGlow = 0.35f;
    [SerializeField] Color budCoreColor = new(0.6f, 0.92f, 1f, 1f);
    /// <summary>つぼみのアイコンが出ている（他の「吸える」合図はこれを見て止める）。</summary>
    public static bool BudIconActive { get; private set; }
    Sprite[] _budFrames;
    Image _budImage, _budCore;
    bool _budTried;

    static readonly int SpinId = Shader.PropertyToID("_Spin");
    static readonly int FlowId = Shader.PropertyToID("_Flow");
    static readonly int OpenId = Shader.PropertyToID("_Open");
    static readonly int GlowId = Shader.PropertyToID("_Glow");
    static readonly int CoolId = Shader.PropertyToID("_Cool");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");

    Material _mat;
    PlayerDrainHoleSkill _skill;
    float _nextLookup;
    float _spin, _flow;
    float _spinSpeed, _flowSpeed;
    float _open, _cool, _glow, _pulse;
    float _absorbFlashT = -1f;
    float _sonarPhasePrev;
    bool _wasIncoming;

    sealed class Ring
    {
        public RectTransform rect;
        public Image image;
        public float t;
        public float seconds;
        public float endScale;
        public float alpha;
        public Color color;
        public bool active;
    }

    readonly System.Collections.Generic.List<Ring> _rings = new();

    void Awake()
    {
        if (vortexImage == null)
        {
            Transform icon = transform.Find("DimDecoyCooldownHud/Icon");
            if (icon != null)
                vortexImage = icon.GetComponent<Image>();
        }
        if (pulseParent == null)
            pulseParent = transform as RectTransform;
    }

    void OnEnable()
    {
        EnsureMaterial();
        PlayerDrainHoleSkill.AnyAbsorbed += HandleAbsorbed;
        _spinSpeed = spinIdle;
        _flowSpeed = flowIdle;
        _glow = glowBase;
    }

    void OnDisable()
    {
        BudIconActive = false;
        PlayerDrainHoleSkill.AnyAbsorbed -= HandleAbsorbed;
    }

    void OnDestroy()
    {
        if (_mat != null)
            Destroy(_mat);
    }

    void EnsureMaterial()
    {
        if (_mat != null || vortexImage == null)
            return;
        Material src = vortexMaterial != null ? vortexMaterial : vortexImage.material;
        if (src == null)
            return;
        _mat = new Material(src) { name = src.name + " (hub)", hideFlags = HideFlags.DontSave };
        vortexImage.material = _mat;
    }

    void HandleAbsorbed()
    {
        _absorbFlashT = 0f;
        SpawnRing(absorbRingColor, sonarSeconds * 1.1f, sonarEndScale * 1.25f, 0.9f);
    }

    PlayerDrainHoleSkill ResolveSkill()
    {
        if (_skill != null && _skill.isActiveAndEnabled)
            return _skill;
        if (Time.unscaledTime < _nextLookup)
            return null;
        _nextLookup = Time.unscaledTime + 0.5f;
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        _skill = player != null ? player.GetComponentInChildren<PlayerDrainHoleSkill>() : null;
        return _skill;
    }

    void LateUpdate()
    {
        EnsureMaterial();
        if (_mat == null)
            return;

        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;
        PlayerDrainHoleSkill skill = ResolveSkill();

        bool granted = DrainHoleGrantState.IsGranted;
        bool open = skill != null && skill.IsNetActive;
        bool charging = skill != null && skill.IsCharging && !open;
        bool cooling = skill != null && !open && !charging && skill.CooldownRemainingSeconds > 0.001f;
        bool incoming = granted && !open && !charging && !cooling && AbsorbableThreatSignal.IsActive;

        // ── 回転・流れの目標 ──
        float spinTarget = spinIdle, flowTarget = flowIdle;
        if (open) { spinTarget = spinOpen; flowTarget = flowOpen; }
        else if (charging) { spinTarget = spinCharging; flowTarget = flowCharging; }
        else if (cooling) { spinTarget = spinCooldown; flowTarget = flowCooldown; }
        else if (incoming) { spinTarget = spinIncoming; flowTarget = flowIncoming; }
        float k = 1f - Mathf.Exp(-dt * (open ? 10f : 4f));
        _spinSpeed = Mathf.Lerp(_spinSpeed, spinTarget, k);
        _flowSpeed = Mathf.Lerp(_flowSpeed, flowTarget, k);
        _spin += _spinSpeed * dt;
        _flow += _flowSpeed * dt;
        // 積算値は大きくなりすぎると精度が落ちるので折り返す（渦の見た目は周期的なので継ぎ目は出ない）
        if (_spin > 6.2831853f * 400f) _spin -= 6.2831853f * 400f;
        if (_flow > 1000f) _flow -= 1000f;

        // ── 開き ──
        float openTarget = open ? 1f : charging ? 0.45f : 0f;
        _open = Mathf.Lerp(_open, openTarget, 1f - Mathf.Exp(-dt * 9f));

        // ── 沈み（CT）──
        _cool = Mathf.MoveTowards(_cool, cooling ? 1f : 0f, dt * 3.5f);

        // ── 明るさ ──
        float glow = glowBase + glowBreath * Mathf.Sin(now * breathsPerSecond * 6.2831853f);
        float pulse = 0f;
        if (incoming)
        {
            float ph = Mathf.PingPong(now * incomingPulsesPerSecond, 1f);
            ph = ph * ph * (3f - 2f * ph);
            glow += incomingGlowAdd * ph;
            pulse = ph;
        }
        if (open)
            glow = Mathf.Max(glow, openGlow);
        if (cooling)
            glow = Mathf.Lerp(glow, cooldownGlow, _cool);
        if (_absorbFlashT >= 0f)
        {
            _absorbFlashT += dt;
            float f = 1f - Mathf.Clamp01(_absorbFlashT / Mathf.Max(0.05f, absorbFlashSeconds));
            f *= f;
            glow += absorbFlash * f;
            pulse = Mathf.Max(pulse, f);
            if (_absorbFlashT >= absorbFlashSeconds)
                _absorbFlashT = -1f;
        }
        bool bud = EnsureBudIcon();
        if (bud)
        {
            glow *= budBackdropGlow;   // 渦は暗い穴として後ろに残す
            if (!open) pulse = Mathf.Max(0f, pulse - (incoming ? 1f : 0f));
        }
        _glow = Mathf.Lerp(_glow, glow, 1f - Mathf.Exp(-dt * 14f));
        _pulse = pulse;
        if (bud) TickBudIcon(now, cooling);

        _mat.SetFloat(SpinId, _spin);
        _mat.SetFloat(FlowId, _flow);
        _mat.SetFloat(OpenId, _open);
        _mat.SetFloat(GlowId, _glow);
        _mat.SetFloat(CoolId, _cool);
        _mat.SetFloat(PulseId, _pulse);

        // ── ソナー（中央の合図と同じ拍で外へ輪）──
        if (incoming && !bud)
        {
            float phase = Mathf.Repeat(now * sonarPulsesPerSecond, 1f);
            if (!_wasIncoming || phase < _sonarPhasePrev)
                SpawnRing(sonarColor, sonarSeconds, sonarEndScale, sonarAlpha);
            _sonarPhasePrev = phase;
        }
        _wasIncoming = incoming;

        TickRings(dt);
    }

    // ── つぼみのアイコン ──────────────────────────────

    bool EnsureBudIcon()
    {
        if (!useBudIcon || vortexImage == null) return false;
        if (_budImage != null) { BudIconActive = true; return true; }
        if (_budTried) return false;
        _budTried = true;
        var list = Resources.LoadAll<Sprite>(budIconResources);
        if (list == null || list.Length == 0) return false;
        System.Array.Sort(list, (x, y) => string.CompareOrdinal(x.name, y.name));
        _budFrames = list;
        RectTransform icon = vortexImage.rectTransform;
        _budImage = MakeChildImage("SpellEaterBudIcon", icon, _budFrames[0], budIconScale);
        _budImage.preserveAspect = true;
        // 開いた芯の光（閉じている間は出ない）
        _budCore = MakeChildImage("SpellEaterBudCore", icon, vortexImage.sprite, 0.3f);
        _budCore.rectTransform.anchoredPosition += new Vector2(0f, icon.rect.height * 0.1f);
        _budCore.color = new Color(budCoreColor.r, budCoreColor.g, budCoreColor.b, 0f);
        BudIconActive = true;
        return true;
    }

    static Image MakeChildImage(string name, RectTransform icon, Sprite sprite, float scale)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(icon.parent, false);
        rt.SetSiblingIndex(icon.GetSiblingIndex() + 1);
        // Icon は親いっぱいに伸ばす作りのこともあるので、中心に寄せた固定の大きさにする（sizeDelta をそのまま写すと倍になった）
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        Vector3 c = icon.parent.InverseTransformPoint(icon.TransformPoint(icon.rect.center));
        rt.anchoredPosition = new Vector2(c.x, c.y) - ((RectTransform)icon.parent).rect.center;
        rt.sizeDelta = icon.rect.size * scale;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        return img;
    }

    void TickBudIcon(float now, bool cooling)
    {
        float b = SpellEaterVisual.Bloom;
        float e = b * b * (3f - 2f * b);
        // 開いている間はゆっくり息をする（最後の数コマを行き来する）
        float breath = e > 0.95f ? 0.06f * (0.5f + 0.5f * Mathf.Sin(now * 5.5f)) : 0f;
        int n = _budFrames.Length;
        int idx = Mathf.Clamp(Mathf.RoundToInt((e - breath) * (n - 1)), 0, n - 1);
        if (_budImage.sprite != _budFrames[idx]) _budImage.sprite = _budFrames[idx];
        float age = SpellEaterVisual.BloomAge;
        float pop = age >= 0f && age < 0.22f ? Mathf.Sin(age / 0.22f * Mathf.PI) * 0.12f : 0f;   // 気づいた瞬間ピクッ
        // 描き出したコマは開くほど大きく写っているので、開くほど縮めて枠に収める（閉じ 1.0 → 開き 0.74）
        _budImage.rectTransform.localScale = Vector3.one * (Mathf.Lerp(1f, 0.74f, e) * (1f + pop));
        // 色: CT の間は沈んだ灰色（渦の合図の色も上から掛ける）
        Color vc = vortexImage.color;
        Color c = Color.Lerp(Color.white, new Color(0.45f, 0.45f, 0.5f, 1f), _cool);
        _budImage.color = new Color(c.r * Mathf.Lerp(1f, vc.r, 0.5f), c.g * Mathf.Lerp(1f, vc.g, 0.5f), c.b * Mathf.Lerp(1f, vc.b, 0.5f), vc.a);
        float coreA = Mathf.Clamp01((e - 0.35f) / 0.65f) * (0.75f + 0.25f * Mathf.Sin(now * 9f));
        _budCore.color = new Color(budCoreColor.r, budCoreColor.g, budCoreColor.b, coreA * vc.a);
        _budCore.rectTransform.localScale = Vector3.one * (0.8f + 0.35f * e + pop);
    }

    // ── 広がる輪 ──────────────────────────────────────

    void SpawnRing(Color color, float seconds, float endScale, float alpha)
    {
        if (pulseParent == null)
            return;
        Ring ring = null;
        for (int i = 0; i < _rings.Count; i++)
        {
            if (!_rings[i].active) { ring = _rings[i]; break; }
        }
        if (ring == null)
        {
            var go = new GameObject("HubSonarRing", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(pulseParent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            // 渦の後ろ（最初の子）に置く。前に出すと渦の上を白い線が横切る
            rt.SetAsFirstSibling();
            var img = go.GetComponent<Image>();
            img.sprite = UiRingSprite.Ring();
            img.raycastTarget = false;
            ring = new Ring { rect = rt, image = img };
            _rings.Add(ring);
        }
        RectTransform parentRect = pulseParent;
        float size = Mathf.Max(parentRect.rect.width, parentRect.rect.height);
        ring.rect.sizeDelta = new Vector2(size, size);
        ring.t = 0f;
        ring.seconds = Mathf.Max(0.05f, seconds);
        ring.endScale = endScale;
        ring.alpha = alpha;
        ring.color = color;
        ring.active = true;
        ring.rect.gameObject.SetActive(true);
        ring.rect.localScale = Vector3.one;
    }

    void TickRings(float dt)
    {
        for (int i = 0; i < _rings.Count; i++)
        {
            Ring ring = _rings[i];
            if (!ring.active)
                continue;
            ring.t += dt;
            float u = Mathf.Clamp01(ring.t / ring.seconds);
            float eased = 1f - (1f - u) * (1f - u);
            float s = Mathf.Lerp(1f, ring.endScale, eased);
            ring.rect.localScale = new Vector3(s, s, 1f);
            Color c = ring.color;
            c.a = ring.alpha * (1f - u) * (1f - u);
            ring.image.color = c;
            if (u >= 1f)
            {
                ring.active = false;
                ring.rect.gameObject.SetActive(false);
            }
        }
    }
}
