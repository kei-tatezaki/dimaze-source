using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 流れ（コンボ）の表示。アイテムホットバーのすぐ上、画面中央に一段だけ出す。
///
/// <para>
/// 出すものは4つ。菱形3つ＝流れの段、大きい数字＝合計ダメージ、四角3つ＝ためた攻撃の段、
/// 細い線＝残り時間。%は当てた瞬間だけ出て消える。文字のラベルは出さない（英語対応が要らない）。
/// </para>
/// <para>
/// 背景の板は使わない。主人公の脛の前を横切るので、板を敷くと体が隠れる。
/// 流れが終わったら完全に消し、戦っていない間は何も残さない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class ComboFlowHud : MonoBehaviour
{
    enum Phase { Hidden, Showing, Live, Confirm, Break }

    [Header("配置")]
    [SerializeField] Vector2 rootAnchoredPosition = new(0f, 150f);
    [SerializeField] Vector2 rootSize = new(600f, 96f);

    [Header("大きさ")]
    [SerializeField, Min(8f)] float digitHeight = 46f;
    [SerializeField, Min(4f)] float diamondSize = 15f;
    [SerializeField, Min(4f)] float diamondSpacing = 26f;
    [Tooltip("ためた攻撃の段を四角で出すか。段を持ち越さない設計にしたので既定はオフ。")]
    [SerializeField] bool showStackPips = false;
    [SerializeField, Min(2f)] float pipSize = 9f;
    [SerializeField, Min(2f)] float pipSpacing = 13f;
    [SerializeField, Min(20f)] float timerWidth = 220f;
    [SerializeField, Min(1f)] float timerHeight = 3f;
    [Tooltip("倍率の文字の大きさ。")]
    [SerializeField, Min(8f)] float tagFontSize = 34f;

    [Tooltip("流れの段を菱形で出すか。倍率の数字と重複だと感じたら切る。")]
    [SerializeField] bool showFlowDiamonds = true;

    [Header("色")]
    [SerializeField] Color stage0Color = new(1f, 1f, 1f, 1f);
    [SerializeField] Color stage1Color = new(1f, 1f, 1f, 1f);
    [SerializeField] Color stage2Color = new(0.55f, 0.90f, 1f, 1f);
    [SerializeField] Color stage3Color = new(1f, 0.82f, 0.35f, 1f);

    [SerializeField] Color outlineColor = new(0.06f, 0.05f, 0.12f, 1f);
    [SerializeField] Color tagWeakColor = new(0.72f, 0.72f, 0.72f, 1f);
    [SerializeField] Color tagNormalColor = Color.white;
    [SerializeField] Color tagFinisherColor = new(1f, 0.78f, 0.35f, 1f);
    [SerializeField] Color breakColor = new(0.55f, 0.55f, 0.58f, 1f);

    [Header("動き（秒）")]
    [SerializeField, Min(0f)] float showSeconds = 0.15f;
    [SerializeField, Min(0f)] float showRise = 12f;
    [SerializeField, Min(0f)] float countUpSeconds = 0.15f;
    [SerializeField, Min(0f)] float tagSeconds = 0.5f;
    [SerializeField, Min(0f)] float confirmHoldSeconds = 0.6f;
    [SerializeField, Min(0f)] float confirmFadeSeconds = 0.3f;
    [SerializeField, Min(0f)] float breakSeconds = 0.4f;

    // 上限なしになったので桁を増やしておく。合計が5桁になっても切れない。
    const int MaxDigits = 8;

    RectTransform _root;
    CanvasGroup _group;
    readonly List<Image> _diamonds = new();
    readonly List<Image> _pips = new();
    readonly List<Image> _digitOutlines = new();
    readonly List<Image> _digitFills = new();
    RectTransform _digitRoot;
    RectTransform _pipRoot;
    Image _timerTrough;
    Image _timerFill;
    Image _ring;
    TextMeshProUGUI _tag;
    TextMeshProUGUI _fallbackTotal;

    Sprite[] _digitOutlineSprites;
    Sprite[] _digitFillSprites;
    Sprite _dotOutlineSprite;
    Sprite _dotFillSprite;
    Sprite _whiteSprite;
    Sprite _dotSprite;

    Phase _phase = Phase.Hidden;
    float _phaseTime;
    float _shownTotal;
    float _punch;
    float _ringTime = -1f;
    float _shownMultiplier = 1f;
    float _multiplierPunch;
    float _pulse;
    // 当てた一撃の段の倍率（×0.8 / ×1.0 / ×1.4）。当てた瞬間だけ出て消える。-1 で非表示。
    float _tagTime = -1f;
    float _tagPercent;
    bool _tagFinisher;
    SimpleSwordAttack _playerAttack;
    float _playerSearchCooldown;

    void Awake()
    {
        _root = GetComponent<RectTransform>();
        _group = GetComponent<CanvasGroup>();
        if (_group == null)
            _group = gameObject.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        ApplyRootLayout();
        LoadDigitSprites();
        BuildChildren();
        SetVisible(false);
    }

    void OnEnable()
    {
        ComboFlowState.Changed += HandleChanged;
        ComboFlowState.StageRaised += HandleStageRaised;
        ComboFlowState.HitLanded += HandleHitLanded;
        ComboFlowState.Broke += HandleBroke;
        ComboFlowState.Expired += HandleExpired;
    }

    void OnDisable()
    {
        ComboFlowState.Changed -= HandleChanged;
        ComboFlowState.StageRaised -= HandleStageRaised;
        ComboFlowState.HitLanded -= HandleHitLanded;
        ComboFlowState.Broke -= HandleBroke;
        ComboFlowState.Expired -= HandleExpired;
    }

    void ApplyRootLayout()
    {
        _root.anchorMin = new Vector2(0.5f, 0f);
        _root.anchorMax = new Vector2(0.5f, 0f);
        _root.pivot = new Vector2(0.5f, 0f);
        _root.anchoredPosition = rootAnchoredPosition;
        _root.sizeDelta = rootSize;
    }

    void LoadDigitSprites()
    {
        DamagePopup source = Resources.Load<DamagePopup>("Combat/DamagePopup_Container");
        if (source == null)
            return;

        if (source.outlineSprites != null && source.outlineSprites.Length >= 10)
            _digitOutlineSprites = source.outlineSprites;
        if (source.fillSprites != null && source.fillSprites.Length >= 10)
            _digitFillSprites = source.fillSprites;
        _dotOutlineSprite = source.decimalPointOutlineSprite;
        _dotFillSprite = source.decimalPointFillSprite;
    }

    Sprite WhiteSprite()
    {
        if (_whiteSprite != null)
            return _whiteSprite;

        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color[16];
        for (int i = 0; i < px.Length; i++)
            px[i] = Color.white;
        tex.SetPixels(px);
        tex.Apply();
        _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
        return _whiteSprite;
    }

    /// <summary>小数点用の丸。ダメージ数字側に点のスプライトが無いので自前で作る。</summary>
    Sprite DotSprite()
    {
        if (_dotSprite != null)
            return _dotSprite;

        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                float a = Mathf.Clamp01((r - d) / 1.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        _dotSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        return _dotSprite;
    }

    Image CreateImage(string imageName, Transform parent, Vector2 size, Vector2 pos)
    {
        var go = new GameObject(imageName, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = pos;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.sprite = WhiteSprite();
        return img;
    }

    void BuildChildren()
    {
        // 流れの段（菱形3つ・上の行）
        for (int i = 0; showFlowDiamonds && i < 3; i++)
        {
            float x = (i - 1) * diamondSpacing;
            Image d = CreateImage("Stage" + (i + 1), _root, Vector2.one * diamondSize, new Vector2(x, 30f));
            d.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _diamonds.Add(d);
        }

        // 段が上がったときに広がる光の輪
        _ring = CreateImage("StageRing", _root, Vector2.one * diamondSize, new Vector2(0f, 30f));
        _ring.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        _ring.enabled = false;

        // 合計（数字）
        var digitGo = new GameObject("Total", typeof(RectTransform));
        _digitRoot = (RectTransform)digitGo.transform;
        _digitRoot.SetParent(_root, false);
        _digitRoot.anchorMin = _digitRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _digitRoot.pivot = new Vector2(0.5f, 0.5f);
        _digitRoot.sizeDelta = Vector2.zero;
        _digitRoot.anchoredPosition = new Vector2(0f, -6f);

        if (_digitOutlineSprites != null && _digitFillSprites != null)
        {
            for (int i = 0; i < MaxDigits; i++)
            {
                Image outline = CreateImage("D" + i + "_Outline", _digitRoot, Vector2.one * digitHeight, Vector2.zero);
                outline.color = outlineColor;
                Image fill = CreateImage("D" + i + "_Fill", _digitRoot, Vector2.one * digitHeight, Vector2.zero);
                _digitOutlines.Add(outline);
                _digitFills.Add(fill);
            }
        }
        else
        {
            _fallbackTotal = CreateLabel("TotalFallback", _digitRoot, digitHeight, Vector2.zero);
        }

        // ためた攻撃の段（四角3つ）— 段を持ち越さない設計にしたので既定では出さない
        var pipGo = new GameObject("Stack", typeof(RectTransform));
        _pipRoot = (RectTransform)pipGo.transform;
        _pipRoot.SetParent(_root, false);
        _pipRoot.anchorMin = _pipRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _pipRoot.pivot = new Vector2(0f, 0.5f);
        _pipRoot.sizeDelta = Vector2.zero;
        if (showStackPips)
        {
            for (int i = 0; i < 3; i++)
                _pips.Add(CreateImage("Pip" + (i + 1), _pipRoot, Vector2.one * pipSize, new Vector2(i * pipSpacing, 0f)));
        }

        // 倍率タグ（当てた瞬間だけ）
        _tag = CreateLabel("Tag", _root, tagFontSize, Vector2.zero);

        // 残り時間
        _timerTrough = CreateImage("TimerTrough", _root, new Vector2(timerWidth, timerHeight), new Vector2(0f, -36f));
        _timerTrough.color = new Color(1f, 1f, 1f, 0.15f);
        _timerFill = CreateImage("TimerFill", _root, new Vector2(timerWidth, timerHeight), new Vector2(0f, -36f));
        _timerFill.type = Image.Type.Filled;
        _timerFill.fillMethod = Image.FillMethod.Horizontal;
        _timerFill.fillOrigin = (int)Image.OriginHorizontal.Left;
    }

    TextMeshProUGUI CreateLabel(string labelName, Transform parent, float size, Vector2 pos)
    {
        var go = new GameObject(labelName, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(160f, size * 1.4f);
        rect.anchoredPosition = pos;
        var label = go.GetComponent<TextMeshProUGUI>();
        label.fontSize = size;
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.alignment = TextAlignmentOptions.Left;
        TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UiTheme/Fonts/Cinzel-Bold SDF");
        if (font != null)
            label.font = font;
        label.outlineWidth = 0.22f;
        label.outlineColor = outlineColor;
        return label;
    }

    void HandleChanged()
    {
        if (!ComboFlowState.IsActive)
        {
            // 途切れ・時間切れの合図なしに消された（シーンが替わったときの ClearSilently など）。
            // ここで何もしないと「0.0」のまま画面に残っていた（2026-10-27 本人「コンボの UI が残ることがある」）。
            if (_phase == Phase.Showing || _phase == Phase.Live)
                BeginPhase(Phase.Break);
            return;
        }

        if (_phase == Phase.Hidden || _phase == Phase.Confirm || _phase == Phase.Break)
        {
            _shownTotal = 0f;
            SetVisible(true);
            BeginPhase(Phase.Showing);
        }

        _punch = Mathf.Max(_punch, 0.12f);
    }

    void HandleStageRaised(int stage)
    {
        _ringTime = 0f;
        _punch = Mathf.Max(_punch, 0.18f);
    }

    void HandleHitLanded(float stagePercent, bool isFinisher)
    {
        // 2026-10-12: 流れで火力が伸びなくなったので、右には『いま当てた一撃の倍率』を出す（前のやり方に戻した）。
        // ％が 0（スキルなど）は出さない。
        if (stagePercent > 0f)
        {
            _tagPercent = stagePercent;
            _tagFinisher = isFinisher;
            _tagTime = 0f;
            _multiplierPunch = Mathf.Max(_multiplierPunch, isFinisher ? 0.3f : 0.18f);
        }

        if (isFinisher)
            _punch = Mathf.Max(_punch, 0.25f);
    }

    void HandleBroke()
    {
        if (_phase == Phase.Hidden)
            return;
        BeginPhase(Phase.Break);
    }

    void HandleExpired()
    {
        if (_phase == Phase.Hidden)
            return;
        BeginPhase(Phase.Confirm);
    }

    void BeginPhase(Phase phase)
    {
        _phase = phase;
        _phaseTime = 0f;
    }

    void SetVisible(bool visible)
    {
        _group.alpha = visible ? 1f : 0f;
        if (!visible)
        {
            _phase = Phase.Hidden;
            _root.anchoredPosition = rootAnchoredPosition;
            _shownMultiplier = 1f;
            _multiplierPunch = 0f;
            _tagTime = -1f;
            _ringTime = -1f;
            _punch = 0f;
        }
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        _phaseTime += dt;
        _pulse += dt;

        if (_phase == Phase.Hidden)
            return;

        // 保険: 表示中なのにコンボが続いていなければ消す（合図を取りこぼしたとき。無効化中に途切れた等）
        if ((_phase == Phase.Showing || _phase == Phase.Live) && !ComboFlowState.IsActive)
            BeginPhase(Phase.Break);

        if (_phase == Phase.Showing)
        {
            float t = showSeconds > 0f ? Mathf.Clamp01(_phaseTime / showSeconds) : 1f;
            _group.alpha = t;
            _root.anchoredPosition = rootAnchoredPosition + new Vector2(0f, -showRise * (1f - t));
            if (t >= 1f)
                BeginPhase(Phase.Live);
        }
        else if (_phase == Phase.Live)
        {
            _group.alpha = 1f;
            _root.anchoredPosition = rootAnchoredPosition;
        }
        else if (_phase == Phase.Confirm)
        {
            // 白く光って止まり、上へ消える。
            if (_phaseTime <= confirmHoldSeconds)
            {
                float flash = Mathf.Clamp01(1f - _phaseTime / 0.12f);
                ApplyColor(Color.Lerp(ResolveStageColor(), Color.white, flash));
                _group.alpha = 1f;
            }
            else
            {
                float t = confirmFadeSeconds > 0f
                    ? Mathf.Clamp01((_phaseTime - confirmHoldSeconds) / confirmFadeSeconds) : 1f;
                _group.alpha = 1f - t;
                _root.anchoredPosition = rootAnchoredPosition + new Vector2(0f, 18f * t);
                if (t >= 1f)
                    SetVisible(false);
            }
        }
        else if (_phase == Phase.Break)
        {
            float t = breakSeconds > 0f ? Mathf.Clamp01(_phaseTime / breakSeconds) : 1f;
            ApplyColor(breakColor);
            float shake = Mathf.Sin(_phaseTime * 70f) * 6f * (1f - t);
            _group.alpha = 1f - t;
            _root.anchoredPosition = rootAnchoredPosition + new Vector2(shake, -22f * t);
            if (t >= 1f)
                SetVisible(false);
        }

        if (_phase == Phase.Hidden)
            return;

        TickTotal(dt);
        TickDiamonds();
        TickPips();
        TickTimer();
        TickMultiplier(dt);
        TickRing(dt);
    }

    Color ResolveStageColor()
    {
        int stage = ComboFlowState.Stage;
        if (stage >= 4)
        {
            // 段4以上は色そのものが段の代わり。並びは ComboFlowPalette。
            return ComboFlowPalette.Resolve(stage, _pulse);
        }

        if (stage >= 3)
            return stage3Color;
        if (stage == 2)
            return stage2Color;
        if (stage == 1)
            return stage1Color;
        return stage0Color;
    }

    void ApplyColor(Color c)
    {
        for (int i = 0; i < _digitFills.Count; i++)
            _digitFills[i].color = c;
        if (_fallbackTotal != null)
            _fallbackTotal.color = c;
        for (int i = 0; i < _pips.Count; i++)
            _pips[i].color = new Color(c.r, c.g, c.b, _pips[i].color.a);
        if (_timerFill != null)
            _timerFill.color = new Color(c.r, c.g, c.b, 0.85f);
    }

    void TickTotal(float dt)
    {
        float target = ComboFlowState.TotalDamage;
        if (_phase == Phase.Live || _phase == Phase.Showing)
        {
            float speed = Mathf.Max(8f, Mathf.Abs(target - _shownTotal) / Mathf.Max(0.01f, countUpSeconds));
            _shownTotal = Mathf.MoveTowards(_shownTotal, target, speed * dt);
        }

        _punch = Mathf.MoveTowards(_punch, 0f, dt * 1.4f);
        float scale = 1f + _punch;
        _digitRoot.localScale = new Vector3(scale, scale, 1f);

        LayoutTotal(DamagePopup.IntegerNumbers ? Mathf.RoundToInt(Mathf.Max(0f, _shownTotal)).ToString() : Mathf.Max(0f, _shownTotal).ToString("F1"));   // 2026-11-16 整数

        if (_phase == Phase.Live || _phase == Phase.Showing)
            ApplyColor(ResolveStageColor());
    }

    /// <summary>ダメージ数字と同じスプライト書体で合計を並べる。中央そろえ。</summary>
    void LayoutTotal(string text)
    {
        if (_fallbackTotal != null)
        {
            _fallbackTotal.text = text;
            _fallbackTotal.rectTransform.anchoredPosition = new Vector2(-digitHeight * text.Length * 0.25f, 0f);
            LayoutRightSide(digitHeight * text.Length * 0.25f);
            return;
        }

        float advanceDigit = digitHeight * 0.58f;
        float advanceDot = digitHeight * 0.30f;

        int used = 0;
        float width = 0f;
        for (int i = 0; i < text.Length && used < MaxDigits; i++)
        {
            width += text[i] == '.' ? advanceDot : advanceDigit;
            used++;
        }

        float x = -width * 0.5f;
        used = 0;
        for (int i = 0; i < text.Length && used < MaxDigits; i++)
        {
            char c = text[i];
            float adv = c == '.' ? advanceDot : advanceDigit;
            Image outline = _digitOutlines[used];
            Image fill = _digitFills[used];
            outline.enabled = true;
            fill.enabled = true;

            if (c == '.')
            {
                outline.sprite = _dotOutlineSprite != null ? _dotOutlineSprite : DotSprite();
                fill.sprite = _dotFillSprite != null ? _dotFillSprite : DotSprite();
                float dotSize = digitHeight * 0.20f;
                outline.rectTransform.sizeDelta = Vector2.one * dotSize * 1.08f;
                fill.rectTransform.sizeDelta = Vector2.one * dotSize;
                Vector2 dotPos = new(x + adv * 0.5f, -digitHeight * 0.34f);
                outline.rectTransform.anchoredPosition = dotPos;
                fill.rectTransform.anchoredPosition = dotPos;
            }
            else
            {
                int n = Mathf.Clamp(c - '0', 0, 9);
                outline.sprite = _digitOutlineSprites[n];
                fill.sprite = _digitFillSprites[n];
                outline.rectTransform.sizeDelta = Vector2.one * digitHeight * 1.08f;
                fill.rectTransform.sizeDelta = Vector2.one * digitHeight;
                Vector2 pos = new(x + adv * 0.5f, 0f);
                outline.rectTransform.anchoredPosition = pos;
                fill.rectTransform.anchoredPosition = pos;
            }

            x += adv;
            used++;
        }

        for (int i = used; i < _digitOutlines.Count; i++)
        {
            _digitOutlines[i].enabled = false;
            _digitFills[i].enabled = false;
        }

        LayoutRightSide(width * 0.5f);
    }

    /// <summary>合計の右に、四角の目盛りと％タグを並べる。</summary>
    void LayoutRightSide(float totalHalfWidth)
    {
        float pipX = totalHalfWidth + 22f;
        _pipRoot.anchoredPosition = new Vector2(pipX, -6f);
        float tagX = showStackPips ? pipX + pipSpacing * 3f + 14f : pipX;
        _tag.rectTransform.anchoredPosition = new Vector2(tagX, -6f);
    }

    void TickDiamonds()
    {
        if (_diamonds.Count == 0)
            return;

        int stage = ComboFlowState.Stage;
        Color c = ResolveStageColor();
        for (int i = 0; i < _diamonds.Count; i++)
        {
            bool lit = i < stage;
            float alpha = lit ? 1f : 0.22f;
            if (lit && stage >= 3)
                alpha = 0.75f + 0.25f * Mathf.Sin(_pulse * (5f + Mathf.Min(6f, (stage - 3) * 1.2f))); // 段3以上は脈打つ。上に行くほど速い
            _diamonds[i].color = new Color(c.r, c.g, c.b, alpha);
        }
    }

    void TickPips()
    {
        if (!showStackPips || _pips.Count == 0)
            return;

        if (_playerAttack == null)
        {
            // 毎フレーム探すと重い。見つかるまで 0.5 秒おきに探す。
            _playerSearchCooldown -= Time.unscaledDeltaTime;
            if (_playerSearchCooldown <= 0f)
            {
                _playerSearchCooldown = 0.5f;
                _playerAttack = FindFirstObjectByType<SimpleSwordAttack>();
            }
        }

        int banked = _playerAttack != null ? _playerAttack.PendingComboStageIndex : 0;
        Color c = ResolveStageColor();
        for (int i = 0; i < _pips.Count; i++)
        {
            bool lit = i < banked;
            _pips[i].color = new Color(c.r, c.g, c.b, lit ? 0.95f : 0.18f);
        }
    }

    void TickTimer()
    {
        _timerFill.fillAmount = ComboFlowState.RemainingRatio;

        // 残りが少ないと赤みを帯びて点滅する。
        if (ComboFlowState.RemainingRatio < 0.27f)
        {
            float blink = 0.55f + 0.45f * Mathf.Sin(_pulse * 18f);
            _timerFill.color = new Color(1f, 0.35f, 0.3f, blink);
        }

        // 時計が止まっているあいだは線を暗くする（スキル中・持ち物を開けている間）。
        if (ComboFlowClock.IsHeld)
        {
            Color tc = _timerFill.color;
            _timerFill.color = new Color(tc.r, tc.g, tc.b, tc.a * 0.45f);
        }
    }

    /// <summary>
    /// コンボで増えた倍率を出す。1.00 から始まり、続くほど伸びる。
    ///
    /// <para>
    /// 一発ごとの段の％（80/100/140）は出さない。コンボの最後が重いのは遊べば分かることで、
    /// 見たいのは『いま自分がどれだけ伸ばせているか』の方だから。
    /// </para>
    /// </summary>
    void TickMultiplier(float dt)
    {
        _multiplierPunch = Mathf.MoveTowards(_multiplierPunch, 0f, dt * 1.6f);

        if (_tagTime < 0f || _tagPercent <= 0f)
        {
            _tag.enabled = false;
            return;
        }

        _tagTime += dt;
        float life = Mathf.Max(0.05f, tagSeconds);
        float t = Mathf.Clamp01(_tagTime / life);

        _tag.enabled = true;
        _tag.text = "×" + (_tagPercent / 100f).ToString("0.0#");

        Color c;
        if (_phase == Phase.Break)
            c = breakColor;
        else if (_tagFinisher)
            c = tagFinisherColor;
        else if (_tagPercent < 99.99f)
            c = tagWeakColor;
        else
            c = tagNormalColor;

        // 前半はそのまま、後半で消える。
        float alpha = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
        c.a *= Mathf.Clamp01(alpha);
        _tag.color = c;

        float scale = 1f + _multiplierPunch;
        _tag.rectTransform.localScale = new Vector3(scale, scale, 1f);

        if (t >= 1f)
            _tagTime = -1f;
    }

    void TickRing(float dt)
    {
        if (_ringTime < 0f)
        {
            _ring.enabled = false;
            return;
        }

        _ringTime += dt;
        float t = Mathf.Clamp01(_ringTime / 0.35f);
        _ring.enabled = true;
        float size = diamondSize * (1f + t * 2.2f);
        _ring.rectTransform.sizeDelta = new Vector2(size, size);
        int stage = Mathf.Clamp(ComboFlowState.Stage, 1, 3);
        _ring.rectTransform.anchoredPosition = new Vector2((stage - 2) * diamondSpacing, 30f);
        Color c = ResolveStageColor();
        _ring.color = new Color(c.r, c.g, c.b, 0.55f * (1f - t));
        if (t >= 1f)
            _ringTime = -1f;
    }
}
