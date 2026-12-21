using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ボス <see cref="Health"/> を <c>Main Canvas</c> 上の大きなバーに出す。
/// <para>
/// 2026-10-17 作り直し（本人「HP バーも他の敵と同じ感じで作りこんでくれ」）:
/// 雑魚の画面上部バー（<see cref="EnemyTargetScreenHealthBar"/>）と同じ作法でそろえ、ボスらしく一段格上げした。
/// - 名前の行: 二つ名（小さく）＋名前（大きく）を中央に。左右に真鍮の菱形と外へ消える線
/// - バー: 落ち影 → 下地 → 削れ跡（0.45 秒待ってから縮む）→ HP（暗い赤 → 明るい赤のグラデ）→ ツヤ → 25% の目盛り → 先端の明るい線 → 被弾の白い閃き → 真鍮の縁 → 両端の菱形の留め具
/// - 動き: 被弾で白く光って横に揺れる（削った割合で強く）／残り 25% で赤が脈打つ／戦闘の始まりに上から降りてきて、HP が左から満ちる
/// - ダウンゲージ（あれば）をバーの下に短く。ダウン中は「ダウン」
/// - 撃破: 削れ跡を 0 まで流しきってから消える
/// - 出ている間は所持金の表示を下げる
/// </para>
/// <para>
/// Health への接続は前と同じく見えない Slider を <see cref="Health.BindHpSlider"/> で渡す（頭上バーなど他の仕組みが hpSlider を見ているため）。
/// 見た目はこの部品が Health の値を直接読んで描く。<see cref="styledBar"/> を OFF にすると前の版の平らなバーに戻る。
/// </para>
/// </summary>
[DefaultExecutionOrder(-20)]
[RequireComponent(typeof(Health))]
public class BossScreenHealthBar : MonoBehaviour
{
    /// <summary>バーをどこに出すか。</summary>
    public enum BossBarPlacement
    {
        /// <summary>Main Canvas 直下の画面上部中央。ボス戦の大きなバー。</summary>
        ScreenTop = 0,

        /// <summary>PlayerPanel 配下。従来のプレイヤー HP 下に並べる小さなバー。</summary>
        PlayerPanel = 1,
    }

    [Header("参照解決（空なら名前検索）")]
    [SerializeField] RectTransform hudParentOverride;
    [SerializeField] string mainCanvasObjectName = "Main Canvas";
    [SerializeField] string playerPanelObjectName = "PlayerPanel";

    [Header("配置")]
    [Tooltip("ScreenTop = 画面上部中央にワイドなボスバー。PlayerPanel = 従来のプレイヤー HP 下。")]
    [SerializeField] BossBarPlacement placement = BossBarPlacement.ScreenTop;
    [Tooltip("ScreenTop 時のバーサイズ（Canvas 単位）。")]
    [SerializeField] Vector2 screenTopBarSize = new Vector2(760f, 22f);
    [Tooltip("ScreenTop 時の画面上端からの余白。")]
    [SerializeField, Min(0f)] float screenTopMargin = 42f;

    [Header("作り込んだバー（2026-10-17）")]
    [Tooltip("ON: 雑魚の画面上部バーと同じ作法の、名前・真鍮の縁・削れ跡・閃き・揺れ付きのバー。OFF: 前の版の平らなバー。")]
    [SerializeField] bool styledBar = true;
    [Tooltip("二つ名（日本語）。空なら出さない。")]
    [SerializeField] string epithetJa = "";
    [Tooltip("二つ名（英語）。空なら出さない。")]
    [SerializeField] string epithetEn = "";
    [Tooltip("幅。プレイヤーの HP バー（右端 x≈610 / 1920）に掛からないよう 580 以下（雑魚の画面上部バーは 540）。")]
    [SerializeField] float styledWidth = 560f;
    [SerializeField] float styledTopMargin = 20f;
    [Tooltip("戦闘の始まりに HP が左から満ちる秒数。0 で満ちる演出なし。")]
    [SerializeField, Min(0f)] float fillInSeconds = 1.1f;
    [Tooltip("出ている間、所持金の表示をこれだけ下げる。")]
    [SerializeField] float walletShift = 112f;

    [Header("生成 UI")]
    [Tooltip("親直下に作るルート名。複数ボス時はインスタンスIDを付与して一意にする。")]
    [SerializeField] string bossBarRootBaseName = "BossHpBarRoot";
    [Tooltip("PlayerPanel 配置時のバーサイズ。")]
    [SerializeField] Vector2 barSize = new Vector2(260f, 20f);
    [Tooltip("PlayerPanel 配置時のローカル座標。上寄せアンカー基準のオフセット。")]
    [SerializeField] Vector2 anchoredPosition = new Vector2(0f, -48f);

    [Header("HP バーの色")]
    [Tooltip("HP バーを赤のグラデーションで塗る。OFF なら hpFlatColor の単色。")]
    [SerializeField] bool useRedGradient = true;
    // 色は UiTheme：残量ゼロ側は深い赤、満タン側はプレイヤーの HP と同じ明るい赤。
    static Color gradientLeftColor => new(0.29f, 0.04f, 0.03f, 1f);
    static Color gradientRightColor => UiTheme.HpLight;
    static Color hpFlatColor => UiTheme.Hp;

    [Header("挙動")]
    [SerializeField] bool hideBarOnDeath = true;
    [SerializeField] float findRetrySeconds = 5f;

    Health health;
    GameObject barRoot;
    bool builtHierarchy;
    float stopRetryAt;
    bool loggedMissingHud;

    void Awake()
    {
        health = GetComponent<Health>();
        stopRetryAt = Time.time + findRetrySeconds;
        TryBindOrBuild();
    }

    void Start()
    {
        // ボスは DIMAZE/Character のリムを赤にする
        Dimaze.Look.EnemyCharacterLook.ApplyBoss(gameObject);

        if (hideBarOnDeath && health != null)
            health.OnDeath.AddListener(OnBossDeathHideBar);
    }

    void Update()
    {
        if (health == null)
            return;
        if (health.hpSlider == null)
        {
            if (Time.time > stopRetryAt)
            {
                if (!loggedMissingHud)
                {
                    loggedMissingHud = true;
                    Debug.LogWarning(
                        $"[BossScreenHealthBar] 「{mainCanvasObjectName}」→「{playerPanelObjectName}」を {findRetrySeconds:0.#} 秒以内に見つけられませんでした。Persistent ブートストラップに Main Canvas があるか確認してください。",
                        this);
                }
                return;
            }
            TryBindOrBuild();
            return;
        }
        if (_styledBuilt)
            UpdateStyled();
    }

    void OnDisable()
    {
        if (_styledBuilt && _root != null)
            _root.gameObject.SetActive(false);
        RestoreWallet();
    }

    void OnEnable()
    {
        if (_styledBuilt && _root != null)
            _root.gameObject.SetActive(true);
    }

    void OnDestroy()
    {
        if (health != null)
            health.OnDeath.RemoveListener(OnBossDeathHideBar);
        RestoreWallet();
        if (builtHierarchy && barRoot != null)
        {
            Destroy(barRoot);
            barRoot = null;
        }
    }

    void OnBossDeathHideBar()
    {
        // 作り込んだバーは削れ跡を流しきってから自分で消える
        if (_styledBuilt)
        {
            _deathTime = Time.unscaledTime;
            return;
        }
        if (barRoot != null)
            barRoot.SetActive(false);
    }

    void TryBindOrBuild()
    {
        if (health == null || health.hpSlider != null)
            return;

        bool screenTop = placement == BossBarPlacement.ScreenTop;

        RectTransform parent = hudParentOverride;
        if (parent == null)
            parent = screenTop ? ResolveCanvasRootOrNull() : ResolvePlayerPanelOrNull();

        if (parent == null)
            return;

        string uniqueRootName = $"{bossBarRootBaseName}_{GetInstanceID()}";
        Transform existing = parent.Find(uniqueRootName);
        if (existing != null)
            Destroy(existing.gameObject);

        if (screenTop && styledBar)
        {
            BuildStyled(parent, uniqueRootName);
            return;
        }

        Vector2 useSize = screenTop ? screenTopBarSize : barSize;
        Vector2 usePosition = screenTop ? new Vector2(0f, -screenTopMargin) : anchoredPosition;

        barRoot = new GameObject(uniqueRootName);
        barRoot.layer = parent.gameObject.layer;
        RectTransform rootRt = barRoot.AddComponent<RectTransform>();
        rootRt.SetParent(parent, false);
        rootRt.anchorMin = new Vector2(0.5f, 1f);
        rootRt.anchorMax = new Vector2(0.5f, 1f);
        rootRt.pivot = new Vector2(0.5f, 1f);
        rootRt.sizeDelta = new Vector2(useSize.x, useSize.y);
        rootRt.anchoredPosition = usePosition;
        rootRt.localScale = Vector3.one;

        Sprite hpSprite = useRedGradient
            ? GetGradientSprite(gradientLeftColor, gradientRightColor)
            : GetUiWhiteSprite();
        Color hpColor = useRedGradient ? Color.white : hpFlatColor;

        RectTransform hpRt = CreateChildBarRect(rootRt, "HpSlot", 0f, useSize.y);
        Slider slider = BuildSliderUnder(hpRt, "BossHpSlider", hpColor, hpSprite, useRedGradient);
        builtHierarchy = true;
        health.BindHpSlider(slider);
    }

    // ══════════════════════════════════════════════════════════════ 作り込んだバー

    const float FrameH = 30f, FillInset = 5f, NameH = 40f, EpithetH = 18f, DownH = 7f, DownGap = 6f;
    const float RuleLength = 140f;

    bool _styledBuilt;
    RectTransform _canvas, _root, _content, _wallet;
    CanvasGroup _group;
    Image _fill, _residueImg, _flash, _edge, _downFill, _glow;
    RectTransform _downBar, _ruleL, _ruleR, _diaL, _diaR;
    TextMeshProUGUI _name, _epithet, _numbers, _downLabel;
    EnemyDownGauge _gauge;
    EnemyDownStateController _downState;
    float _residue = 1f, _residueHoldUntil, _lastRatio = 1f, _flashUntil, _shakeUntil, _shakeAmp;
    float _shown, _fillIn = -1f, _deathTime = -1f;

    /// <summary>戦闘の始まりに HP が満ちる演出が終わり、バーが出きった（体験版の終わりの合図に使う）。</summary>
    public bool FillInComplete { get; private set; }
    bool _walletKnown;
    Vector2 _walletBase;
    GameLanguage _lang = (GameLanguage)(-1);

    float Ratio() => health != null ? Mathf.Clamp01(health.CurrentHealth / Mathf.Max(1f, health.maxHealth)) : 0f;

    void BuildStyled(RectTransform parent, string rootName)
    {
        _canvas = parent;
        float totalH = EpithetH + NameH + FrameH + DownGap + DownH;
        var rootGo = new GameObject(rootName, typeof(RectTransform));
        rootGo.layer = parent.gameObject.layer;
        barRoot = rootGo;
        _root = (RectTransform)rootGo.transform;
        _root.SetParent(parent, false);
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 1f);
        _root.pivot = new Vector2(0.5f, 1f);
        _root.sizeDelta = new Vector2(styledWidth, totalH);
        _root.anchoredPosition = new Vector2(0f, -styledTopMargin);
        _group = rootGo.AddComponent<CanvasGroup>();
        _group.interactable = false; _group.blocksRaycasts = false; _group.alpha = 0f;

        _content = NewRect("Content", _root);
        Stretch(_content, 0f);

        // ── 二つ名と名前 ──
        RectTransform epi = NewRect("EpithetRow", _content);
        TopRow(epi, 0f, EpithetH);
        _epithet = NewText(epi, "Epithet", TextAlignmentOptions.Center, 15f, UiTheme.WithAlpha(UiTheme.Brass, 0.95f));
        _epithet.characterSpacing = 4f;

        RectTransform nameRow = NewRect("NameRow", _content);
        TopRow(nameRow, EpithetH, NameH);
        _name = NewText(nameRow, "Name", TextAlignmentOptions.Center, 32f, UiTheme.TextStrong);
        _name.characterSpacing = 6f;
        _ruleL = NewRule(nameRow, "RuleLeft", true);
        _ruleR = NewRule(nameRow, "RuleRight", false);
        _diaL = NewDiamond(nameRow, "DiamondLeft", 13f);
        _diaR = NewDiamond(nameRow, "DiamondRight", 13f);
        _downLabel = NewText(nameRow, "DownLabel", TextAlignmentOptions.Right, 22f, EnemyHpBarSkin.DownFill);
        _downLabel.gameObject.SetActive(false);

        // ── HP バー ──
        RectTransform bar = NewRect("Bar", _content);
        TopRow(bar, EpithetH + NameH, FrameH);

        Image shadow = NewImage(bar, "Shadow", new Color(0f, 0f, 0f, 0.5f));
        Stretch(shadow.rectTransform, -4f);
        shadow.rectTransform.anchoredPosition = new Vector2(0f, -4f);

        // 被弾・残りわずかで縁の外がうっすら赤く光る
        _glow = NewImage(bar, "Glow", new Color(1f, 0.2f, 0.12f, 0f));
        Stretch(_glow.rectTransform, -6f);
        if (UiTheme.PlateCham != null) { _glow.sprite = UiTheme.PlateCham; _glow.type = Image.Type.Sliced; _glow.pixelsPerUnitMultiplier = 1f; }

        Image plate = NewImage(bar, "Plate", UiTheme.Ink);
        Stretch(plate.rectTransform, 0f);
        if (UiTheme.PlateCham != null)
        {
            plate.sprite = UiTheme.PlateCham; plate.type = Image.Type.Sliced; plate.pixelsPerUnitMultiplier = 2f;
            plate.color = new Color(0.14f, 0.11f, 0.1f, 1f);
        }

        RectTransform fillArea = NewRect("FillArea", bar);
        Stretch(fillArea, FillInset);
        Image track = NewImage(fillArea, "Track", UiTheme.GaugeTrack);
        Stretch(track.rectTransform, 0f);
        _residueImg = NewFilled(fillArea, "Residue", UiTheme.HpResidue);
        _fill = NewFilled(fillArea, "Fill", Color.white);
        _fill.sprite = HpGradientSprite();

        Image shine = NewImage(fillArea, "Shine", new Color(1f, 1f, 1f, 0.13f));
        shine.rectTransform.anchorMin = new Vector2(0f, 0.55f);
        shine.rectTransform.anchorMax = Vector2.one;
        shine.rectTransform.offsetMin = shine.rectTransform.offsetMax = Vector2.zero;

        for (int i = 1; i < 4; i++)
        {
            Image tick = NewImage(fillArea, "Tick" + i, new Color(0f, 0f, 0f, 0.4f));
            RectTransform tr = tick.rectTransform;
            tr.anchorMin = new Vector2(i * 0.25f, 0f); tr.anchorMax = new Vector2(i * 0.25f, 1f);
            tr.pivot = new Vector2(0.5f, 0.5f); tr.sizeDelta = new Vector2(2f, 0f); tr.anchoredPosition = Vector2.zero;
        }

        _edge = NewImage(fillArea, "Edge", new Color(1f, 0.92f, 0.82f, 0.9f));
        RectTransform er = _edge.rectTransform;
        er.anchorMin = new Vector2(0f, 0f); er.anchorMax = new Vector2(0f, 1f); er.pivot = new Vector2(0.5f, 0.5f); er.sizeDelta = new Vector2(2f, 0f);

        _flash = NewFilled(fillArea, "Flash", new Color(1f, 1f, 1f, 0f));

        Image frame = NewImage(bar, "Frame", UiTheme.Brass);
        Stretch(frame.rectTransform, 0f);
        if (UiTheme.FrameCham != null)
        {
            frame.sprite = UiTheme.FrameCham; frame.type = Image.Type.Sliced; frame.pixelsPerUnitMultiplier = 2f;
            frame.fillCenter = false; frame.color = Color.white;
        }
        else frame.enabled = false;

        // 両端の留め具（ボスの札の格）
        foreach (float side in new[] { 0f, 1f })
        {
            RectTransform cap = NewDiamond(bar, side < 0.5f ? "CapLeft" : "CapRight", 18f);
            cap.anchorMin = cap.anchorMax = new Vector2(side, 0.5f);
            cap.anchoredPosition = Vector2.zero;
            Image inner = NewImage(cap, "Gem", new Color(0.55f, 0.08f, 0.06f, 1f));
            if (UiTheme.Diamond != null) inner.sprite = UiTheme.Diamond; else inner.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            inner.rectTransform.anchorMin = inner.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            inner.rectTransform.sizeDelta = new Vector2(9f, 9f);
        }

        _numbers = NewText(bar, "Numbers", TextAlignmentOptions.Right, 16f, UiTheme.TextStrong);
        Stretch(_numbers.rectTransform, 0f);
        _numbers.rectTransform.offsetMax = new Vector2(-16f, 0f);

        // 名前と二つ名は見出しの書体（日本語: しっぽり明朝）。英語のときは LatinFontSwap が Cinzel Decorative に替える。
        // LatinFontRole で書体を決め打ちにする（決め打ちが無いと、写したマテリアルのアトラスが合わず文字が崩れた）
        SetFont(_name, UiTheme.FontHeading);
        SetFont(_epithet, UiTheme.FontHeading);
        _name.gameObject.AddComponent<LatinFontRole>().role = LatinFontRole.Role.Display;
        _epithet.gameObject.AddComponent<LatinFontRole>().role = LatinFontRole.Role.Display;
        SetFont(_numbers, UiTheme.FontNumeric);
        _numbers.gameObject.AddComponent<LatinFontRole>().role = LatinFontRole.Role.Serif;

        // ── ダウンゲージ ──
        _downBar = NewRect("DownBar", _content);
        _downBar.anchorMin = new Vector2(0.12f, 1f); _downBar.anchorMax = new Vector2(0.88f, 1f);
        _downBar.pivot = new Vector2(0.5f, 1f);
        _downBar.sizeDelta = new Vector2(0f, DownH);
        _downBar.anchoredPosition = new Vector2(0f, -(EpithetH + NameH + FrameH + DownGap));
        Image downFrame = NewImage(_downBar, "Frame", UiTheme.Ink);
        Stretch(downFrame.rectTransform, 0f);
        Image downTrack = NewImage(_downBar, "Track", EnemyHpBarSkin.DownTrack);
        Stretch(downTrack.rectTransform, 1.5f);
        _downFill = NewFilled(_downBar, "Fill", EnemyHpBarSkin.DownFill);
        Stretch(_downFill.rectTransform, 1.5f);
        _downFill.fillAmount = 0f;

        // ── Health に渡す見えない Slider（値の受け皿。頭上バーなどが hpSlider を見ている） ──
        RectTransform hidden = NewRect("HealthBinding", _root);
        Stretch(hidden, 0f);
        hidden.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
        Slider slider = BuildSliderUnder(hidden, "BossHpSlider", Color.white, GetUiWhiteSprite(), true);
        builtHierarchy = true;
        _styledBuilt = true;
        _gauge = GetComponent<EnemyDownGauge>();
        _downState = GetComponent<EnemyDownStateController>();
        _residue = _lastRatio = Ratio();
        health.BindHpSlider(slider);
    }

    void UpdateStyled()
    {
        float now = Time.unscaledTime;
        if (_lang != GameSettings.CurrentLanguage)
        {
            _lang = GameSettings.CurrentLanguage;
            bool ja = _lang == GameLanguage.Japanese;
            _name.text = ResolveName() + EnemyTargetScreenHealthBar.WeakSuffix(health);   // 2026-11-18 夜 弱点を名前の後ろに小さく
            string ep = ja ? epithetJa : epithetEn;
            _epithet.text = string.IsNullOrEmpty(ep) ? "" : (ja ? ep : ep.ToUpperInvariant());
            _downLabel.text = GameStrings.Get("enemy.bar.down");
            _name.ForceMeshUpdate();
            PlaceOrnaments();
        }

        // 出し入れ: HUD が隠れている（登場演出中）間は 0。戦いが始まったら降りてきて、HP が左から満ちる
        bool hudHidden = GameplayHudVisibility.IsHidden;
        bool dead = health.IsDead;
        bool visible = !hudHidden && (!dead || (_deathTime >= 0f && now - _deathTime < 2.2f));
        if (visible && _fillIn < 0f && !dead)
            _fillIn = now;
        _shown = Mathf.MoveTowards(_shown, visible ? 1f : 0f, Time.unscaledDeltaTime * 4f);
        _group.alpha = Smooth(_shown);

        float ratio = Ratio();
        // 満ちる演出の間は、表示の上限を時間で上げていく（その間の被弾は満ちきってから見せる）
        float fillCap = 1f;
        if (fillInSeconds > 0.01f && _fillIn >= 0f)
        {
            float u = Mathf.Clamp01((now - _fillIn - 0.25f) / fillInSeconds);
            fillCap = 1f - Mathf.Pow(1f - u, 3f);
        }
        else if (_fillIn < 0f) fillCap = 0f;
        float shownRatio = Mathf.Min(ratio, fillCap);
        bool fillingIn = fillCap < 0.999f;
        FillInComplete = _fillIn >= 0f && !fillingIn && _shown >= 0.999f;

        if (!fillingIn && ratio < _lastRatio - 0.0001f)
        {
            float chunk = _lastRatio - ratio;
            _flashUntil = now + 0.14f;
            _shakeUntil = now + 0.24f;
            _shakeAmp = Mathf.Clamp(4f + chunk * 70f, 4f, 14f);
        }
        if (!fillingIn) _lastRatio = ratio;

        _fill.fillAmount = shownRatio;
        if (fillingIn) _residue = shownRatio;
        else if (shownRatio < _residue - 0.0001f)
        {
            if (now > _residueHoldUntil + 0.6f) _residueHoldUntil = now + 0.45f;
            if (now >= _residueHoldUntil || dead) _residue = Mathf.MoveTowards(_residue, shownRatio, Time.unscaledDeltaTime * (dead ? 0.6f : 0.8f));
        }
        else _residue = shownRatio;
        _residueImg.fillAmount = _residue;

        float innerW = styledWidth - FillInset * 2f;
        _edge.rectTransform.anchoredPosition = new Vector2(innerW * shownRatio, 0f);
        _edge.enabled = shownRatio > 0.002f && shownRatio < 0.998f;
        // 満ちている最中は先端を強く光らせる
        _edge.color = fillingIn ? new Color(1f, 0.97f, 0.9f, 1f) : new Color(1f, 0.92f, 0.82f, 0.9f);
        _edge.rectTransform.sizeDelta = new Vector2(fillingIn ? 4f : 2f, 0f);

        Color tint = Color.white;
        float lowPulse = 0f;
        if (!fillingIn && ratio <= 0.25f && ratio > 0f)
        {
            lowPulse = 0.5f + 0.5f * Mathf.Sin(now * 9f);
            tint = Color.Lerp(Color.white, new Color(1f, 0.82f, 0.78f), lowPulse);
        }
        _fill.color = tint;

        float flash = Mathf.Clamp01((_flashUntil - now) / 0.14f);
        _flash.fillAmount = Mathf.Max(shownRatio, _residue);
        _flash.color = new Color(1f, 1f, 1f, 0.7f * flash);
        _glow.color = new Color(1f, 0.2f, 0.12f, Mathf.Max(0.35f * flash, 0.18f * lowPulse));

        UpdateDown(now);
        _numbers.text = Mathf.CeilToInt(health.CurrentHealth) + " / " + Mathf.CeilToInt(health.maxHealth);
        _numbers.alpha = fillingIn ? 0f : 1f;

        float shake = 0f;
        if (now < _shakeUntil)
        {
            float k = (_shakeUntil - now) / 0.24f;
            shake = Mathf.Sin(now * 90f) * _shakeAmp * k * k;
        }
        _content.anchoredPosition = new Vector2(shake, (1f - Smooth(_shown)) * 16f);

        // 所持金を下げる
        if (_wallet == null && _canvas != null)
        {
            Transform w = _canvas.Find("PlayerWalletGoldHud");
            if (w != null) { _wallet = (RectTransform)w; _walletBase = _wallet.anchoredPosition; _walletKnown = true; }
        }
        if (_wallet != null && _walletKnown)
            _wallet.anchoredPosition = _walletBase + new Vector2(0f, -walletShift * Smooth(_shown));

        if (dead && _shown <= 0.001f && hideBarOnDeath)
            _root.gameObject.SetActive(false);
    }

    static TMP_FontAsset s_latinDisplay;
    static TMP_FontAsset LoadLatinDisplay()
    {
        if (s_latinDisplay == null) s_latinDisplay = Resources.Load<TMP_FontAsset>("UiTheme/Fonts/CinzelDecorative-Bold SDF");
        return s_latinDisplay != null ? s_latinDisplay : UiTheme.FontNumeric;
    }

    static void SetFont(TextMeshProUGUI t, TMP_FontAsset f)
    {
        if (t == null || f == null) return;
        t.font = f;
        t.fontSharedMaterial = f.material;
        t.fontStyle = FontStyles.Normal;
    }

    void UpdateDown(float now)
    {
        bool has = _gauge != null;
        _downBar.gameObject.SetActive(has);
        // 魔力切れ（止まっているだけで会心の付かない状態）は「ダウン」と出さない。文字だけ「魔力切れ」にして、帯は普段どおり（2026-11-18）
        bool manaOut = _downState != null && _downState.IsStaggerOnly;
        bool downed = _downState != null && _downState.IsDowned && !manaOut;
        _downLabel.gameObject.SetActive(downed || manaOut);
        if (downed || manaOut)
            _downLabel.text = GameStrings.Get(manaOut ? "enemy.bar.manaout" : "enemy.bar.down");   // 同じ文字なら TMP は作り直さない
        if (manaOut)
            _downLabel.alpha = 0.9f;
        if (!has) return;
        float r = downed ? 1f : _gauge.FillRatio;
        _downFill.fillAmount = r;
        Color c = EnemyHpBarSkin.DownFill;
        if (downed)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 10f);
            _downFill.color = Color.Lerp(c, Color.white, 0.35f + 0.35f * pulse);
            _downLabel.alpha = 0.75f + 0.25f * pulse;
        }
        else
        {
            float pulse = r > 0.8f ? (0.5f + 0.5f * Mathf.Sin(now * 8f)) * (r - 0.8f) / 0.2f : 0f;
            _downFill.color = Color.Lerp(c, Color.white, 0.4f * pulse);
        }
    }

    void RestoreWallet()
    {
        if (_wallet != null && _walletKnown)
            _wallet.anchoredPosition = _walletBase;
    }

    string ResolveName()
    {
        CombatDisplayName named = GetComponentInParent<CombatDisplayName>();
        if (named == null) named = GetComponentInChildren<CombatDisplayName>(true);
        string n = named != null ? named.Resolve() : null;
        if (string.IsNullOrEmpty(n)) n = CombatDisplayName.CleanObjectName(name) ?? name;
        return GameSettings.CurrentLanguage == GameLanguage.Japanese ? n : n.ToUpperInvariant();
    }

    void PlaceOrnaments()
    {
        float half = Mathf.Min(_name.preferredWidth, styledWidth - 2f * (RuleLength * 0.5f + 40f)) * 0.5f;
        float d = half + 20f;
        _diaL.anchoredPosition = new Vector2(-d, 0f);
        _diaR.anchoredPosition = new Vector2(d, 0f);
        _ruleL.anchoredPosition = new Vector2(-d - 12f, 0f);
        _ruleR.anchoredPosition = new Vector2(d + 12f, 0f);
    }

    static float Smooth(float t) => t * t * (3f - 2f * t);

    static void TopRow(RectTransform r, float y, float h)
    {
        r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.sizeDelta = new Vector2(0f, h);
        r.anchoredPosition = new Vector2(0f, -y);
    }

    RectTransform NewRule(RectTransform parent, string n, bool left)
    {
        Image img = NewImage(parent, n, UiTheme.WithAlpha(UiTheme.Brass, 0.85f));
        if (UiTheme.FadeRight != null) img.sprite = UiTheme.FadeRight;
        RectTransform r = img.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.pivot = new Vector2(0f, 0.5f);
        r.sizeDelta = new Vector2(RuleLength, 2f);
        if (left) r.localScale = new Vector3(-1f, 1f, 1f);
        return r;
    }

    RectTransform NewDiamond(RectTransform parent, string n, float size)
    {
        Image img = NewImage(parent, n, UiTheme.Brass);
        if (UiTheme.Diamond != null) img.sprite = UiTheme.Diamond;
        else img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        RectTransform r = img.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(size, size);
        return r;
    }

    TextMeshProUGUI NewText(RectTransform parent, string n, TextAlignmentOptions align, float size, Color color)
    {
        RectTransform r = NewRect(n, parent);
        Stretch(r, 0f);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset font = UiTheme.FontBodyBold;
        if (font != null) { t.font = font; t.fontSharedMaterial = font.material; }
        t.fontSize = size; t.color = color; t.alignment = align;
        t.raycastTarget = false; t.enableWordWrapping = false;
        // 縁取りは付けない（outlineWidth はマテリアルの複製を作り、後で書体を替えるとアトラスがずれて文字が崩れた）
        return t;
    }

    static void Stretch(RectTransform r, float inset)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.pivot = new Vector2(0.5f, 0.5f);
        r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
    }

    static RectTransform NewRect(string n, Transform parent)
    {
        var go = new GameObject(n, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var r = (RectTransform)go.transform;
        r.SetParent(parent, false);
        return r;
    }

    static Image NewImage(RectTransform parent, string n, Color color)
    {
        RectTransform r = NewRect(n, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = GetUiWhiteSprite();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Image NewFilled(RectTransform parent, string n, Color color)
    {
        Image img = NewImage(parent, n, color);
        Stretch(img.rectTransform, 0f);
        img.type = Image.Type.Filled;
        img.fillMethod = Image.FillMethod.Horizontal;
        img.fillOrigin = 0;
        img.fillAmount = 1f;
        return img;
    }

    static Sprite s_hpGradient;
    static Sprite HpGradientSprite()
    {
        if (s_hpGradient != null) return s_hpGradient;
        UiTheme.GaugeEndpoints(UiTheme.Hp, out Color left, out Color right);
        const int w = 128, h = 16;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int y = 0; y < h; y++)
        {
            float lift = Mathf.Lerp(0.82f, 1.12f, y / (h - 1f));
            for (int x = 0; x < w; x++)
            {
                Color c = Color.Lerp(left, right, x / (w - 1f));
                tex.SetPixel(x, y, new Color(c.r * lift, c.g * lift, c.b * lift, 1f));
            }
        }
        tex.Apply();
        s_hpGradient = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        s_hpGradient.hideFlags = HideFlags.HideAndDontSave;
        return s_hpGradient;
    }

    // ══════════════════════════════════════════════════════════════ 前の版（styledBar = false）

    static RectTransform CreateChildBarRect(RectTransform parent, string name, float yFromTop, float height)
    {
        GameObject go = new GameObject(name);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.sizeDelta = new Vector2(0f, height);
        rt.anchoredPosition = new Vector2(0f, -yFromTop);
        return rt;
    }

    RectTransform ResolveCanvasRootOrNull()
    {
        GameObject canvasGo = string.IsNullOrEmpty(mainCanvasObjectName) ? null : GameObject.Find(mainCanvasObjectName);
        return canvasGo != null ? canvasGo.transform as RectTransform : null;
    }

    RectTransform ResolvePlayerPanelOrNull()
    {
        GameObject canvasGo = string.IsNullOrEmpty(mainCanvasObjectName) ? null : GameObject.Find(mainCanvasObjectName);
        if (canvasGo == null) return null;
        Transform panel = FindChildRecursive(canvasGo.transform, playerPanelObjectName);
        return panel != null ? panel as RectTransform : null;
    }

    static Transform FindChildRecursive(Transform root, string targetName)
    {
        if (root == null || string.IsNullOrEmpty(targetName)) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform hit = FindChildRecursive(root.GetChild(i), targetName);
            if (hit != null) return hit;
        }
        return null;
    }

    static Slider BuildSliderUnder(RectTransform root, string sliderName, Color fillColor, Sprite fillSprite, bool useFilledType)
    {
        Sprite white = GetUiWhiteSprite();

        GameObject sliderGo = new GameObject(sliderName);
        RectTransform sliderRt = sliderGo.AddComponent<RectTransform>();
        sliderRt.SetParent(root, false);
        sliderRt.anchorMin = Vector2.zero; sliderRt.anchorMax = Vector2.one;
        sliderRt.offsetMin = Vector2.zero; sliderRt.offsetMax = Vector2.zero;

        Slider slider = sliderGo.AddComponent<Slider>();
        slider.transition = Selectable.Transition.None;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.minValue = 0f;
        slider.interactable = false;

        GameObject bgGo = new GameObject("Background");
        RectTransform bgRt = bgGo.AddComponent<RectTransform>();
        bgRt.SetParent(sliderRt, false);
        bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
        Image bgImg = bgGo.AddComponent<Image>();
        Sprite plate = UiTheme.PlateCham;
        bgImg.sprite = plate != null ? plate : white;
        bgImg.type = plate != null ? Image.Type.Sliced : Image.Type.Simple;
        bgImg.pixelsPerUnitMultiplier = 2f;
        bgImg.color = plate != null ? UiTheme.BrassDim : UiTheme.GaugeTrack;
        bgImg.raycastTarget = false;

        if (plate != null)
        {
            var trackGo = new GameObject("Track", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var trackRt = (RectTransform)trackGo.transform;
            trackRt.SetParent(bgRt, false);
            trackRt.anchorMin = Vector2.zero; trackRt.anchorMax = Vector2.one;
            trackRt.offsetMin = new Vector2(1.5f, 1.5f); trackRt.offsetMax = new Vector2(-1.5f, -1.5f);
            var trackImg = trackGo.GetComponent<Image>();
            trackImg.sprite = plate; trackImg.type = Image.Type.Sliced; trackImg.pixelsPerUnitMultiplier = 2f;
            trackImg.color = UiTheme.GaugeTrack; trackImg.raycastTarget = false;
        }

        GameObject fillAreaGo = new GameObject("Fill Area");
        RectTransform fillAreaRt = fillAreaGo.AddComponent<RectTransform>();
        fillAreaRt.SetParent(sliderRt, false);
        fillAreaRt.anchorMin = Vector2.zero; fillAreaRt.anchorMax = Vector2.one;
        fillAreaRt.offsetMin = new Vector2(3f, 2f); fillAreaRt.offsetMax = new Vector2(-3f, -2f);

        GameObject fillGo = new GameObject("Fill");
        RectTransform fillRt = fillGo.AddComponent<RectTransform>();
        fillRt.SetParent(fillAreaRt, false);
        Image fillImg = fillGo.AddComponent<Image>();
        fillImg.sprite = fillSprite != null ? fillSprite : white;
        fillImg.color = fillColor;
        fillImg.raycastTarget = false;

        if (useFilledType)
        {
            fillRt.anchorMin = Vector2.zero; fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero; fillRt.offsetMax = Vector2.zero;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 1f;
        }
        else
        {
            fillRt.anchorMin = new Vector2(0f, 0f); fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.pivot = new Vector2(0f, 0.5f);
            fillRt.sizeDelta = Vector2.zero; fillRt.anchoredPosition = Vector2.zero;
        }

        slider.fillRect = fillRt;
        slider.targetGraphic = fillImg;
        slider.direction = Slider.Direction.LeftToRight;
        return slider;
    }

    static Sprite s_gradientSprite;
    static Color s_gradientLeft;
    static Color s_gradientRight;

    static Sprite GetGradientSprite(Color left, Color right)
    {
        if (s_gradientSprite != null && s_gradientLeft == left && s_gradientRight == right)
            return s_gradientSprite;
        const int width = 128;
        var tex = new Texture2D(width, 1, TextureFormat.RGBA32, false)
        {
            name = "BossHpGradient", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
        };
        for (int i = 0; i < width; i++)
            tex.SetPixel(i, 0, Color.Lerp(left, right, i / (float)(width - 1)));
        tex.Apply();
        s_gradientSprite = Sprite.Create(tex, new Rect(0f, 0f, width, 1f), new Vector2(0.5f, 0.5f), 100f);
        s_gradientSprite.hideFlags = HideFlags.HideAndDontSave;
        s_gradientLeft = left; s_gradientRight = right;
        return s_gradientSprite;
    }

    static Sprite s_whiteSprite;

    static Sprite GetUiWhiteSprite()
    {
        if (s_whiteSprite != null) return s_whiteSprite;
        Texture2D tex = Texture2D.whiteTexture;
        s_whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        return s_whiteSprite;
    }
}
