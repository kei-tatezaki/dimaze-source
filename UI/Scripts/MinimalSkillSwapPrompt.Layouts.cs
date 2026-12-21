using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 入れ替え UI の形の案（2026-11-13 深夜）。本人 11-12 22:43「今切り替えとか、すぐに判断できない。
/// もっと UI を見やすくするか、瞬時にできるくらいキーを大きく見せたほうがいい」。
///
/// <list type="bullet">
/// <item>0 = 今の形（画面上部の横長の窓・小さいキーの札・操作は下の 1 行の文）</item>
/// <item>1 = 案 A「大きなキー」: 照準のすぐ上。札の左に大きなキー（52px）。「養分にする」も札にして並べる</item>
/// <item>2 = 案 B「見比べ」: 左に新しい魔法を大きく、右に入れ替え先のつぼみを縦に並べる。下に「養分にする」の札</item>
/// <item>3 = 案 C「キーだけ」: 照準の上の細い帯。アイコンとその下の特大のキー（60px）だけ。文字は最小</item>
/// </list>
/// 選んでもらうまでは 0 のまま（<see cref="Layout"/>）。写真は DIMAZE/最小版/入れ替え UI の案を撮る。
/// 設計: design/ゴロツキの隙_ナックル_最初の部屋_入れ替えUI_1112.md §4
/// </summary>
public sealed partial class MinimalSkillSwapPrompt
{
    /// <summary>0 = 今の形 / 1 = 案 A 大きなキー / 2 = 案 B 見比べ / 3 = 案 C キーだけ。</summary>
    public static int Layout = 3;   // 2026-11-13 08:39 本人「案は C が理想に近いな」

    RectTransform _feedChip;
    TextMeshProUGUI _newName;

    static readonly Color FeedGreen = new Color(0.45f, 0.9f, 0.45f, 1f);
    static readonly Color FeedGreenDeep = new Color(0.16f, 0.32f, 0.17f, 0.95f);

    /// <summary>形を変える（開いていれば作り直して開き直す）。案の写真を撮るため。</summary>
    public static void DebugSetLayout(int layout)
    {
        Layout = Mathf.Clamp(layout, 0, 3);
        if (s_instance == null) return;
        if (s_instance._canvas != null) Destroy(s_instance._canvas.gameObject);
        s_instance._canvas = null;
        s_instance._cards.Clear();
        s_instance._feedChip = null;
        s_instance._newName = null;
        s_instance._guideRoot = null;
        if (s_instance._pending != null)
        {
            var reg = PlayerSkillRegistry.FindPlayerInstance();
            s_instance.Build();
            s_instance.Fill(reg);
            s_instance._canvas.gameObject.SetActive(true);
            s_instance._canvas.enabled = true;
        }
    }

    /// <summary>Build() の最後: 窓の位置と大きさを案に合わせる。</summary>
    void ApplyLayoutFrame()
    {
        if (Layout == 0) return;
        // どの案も照準（画面の真ん中）のすぐ上に置く（今は上 150px で、照準から目を離さないと読めなかった）
        _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 0.5f);
        _panel.pivot = new Vector2(0.5f, 0f);
        switch (Layout)
        {
            case 1:
                _panel.anchoredPosition = new Vector2(0f, 70f); _panel.sizeDelta = new Vector2(860f, 214f);
                _cardsRoot.anchoredPosition = new Vector2(0f, -70f); _cardsRoot.sizeDelta = new Vector2(-40f, 100f);
                _hint.fontSize = 17f; _hint.color = UiTheme.TextSub; _hint.rectTransform.anchoredPosition = new Vector2(0f, 22f);
                break;
            case 2:
                _panel.anchoredPosition = new Vector2(0f, 60f); _panel.sizeDelta = new Vector2(760f, 300f);
                _newSwatch.rectTransform.sizeDelta = new Vector2(120f, 120f);
                _title.fontSize = 18f; _title.color = UiTheme.TextSub; _title.alignment = TextAlignmentOptions.Center;
                _title.rectTransform.anchorMin = _title.rectTransform.anchorMax = new Vector2(0f, 1f); _title.rectTransform.pivot = new Vector2(0.5f, 1f);
                _title.rectTransform.anchoredPosition = new Vector2(120f, -14f); _title.rectTransform.sizeDelta = new Vector2(220f, 28f);
                _newName = SpellEaterUiKit.Text("NewName", _panel, "", 24f, UiTheme.BrassLight);
                _newName.rectTransform.anchorMin = _newName.rectTransform.anchorMax = new Vector2(0f, 1f); _newName.rectTransform.pivot = new Vector2(0.5f, 1f);
                _newName.rectTransform.anchoredPosition = new Vector2(120f, -186f); _newName.rectTransform.sizeDelta = new Vector2(220f, 64f);
                _newName.enableWordWrapping = true; _newName.enableAutoSizing = true; _newName.fontSizeMin = 16f; _newName.fontSizeMax = 24f;
                var arrow = SpellEaterUiKit.Text("Arrow", _panel, "→", 44f, UiTheme.Brass);
                arrow.rectTransform.anchorMin = arrow.rectTransform.anchorMax = new Vector2(0f, 1f);
                arrow.rectTransform.anchoredPosition = new Vector2(262f, -120f); arrow.rectTransform.sizeDelta = new Vector2(60f, 60f);
                _cardsRoot.anchorMin = _cardsRoot.anchorMax = new Vector2(0f, 1f); _cardsRoot.pivot = new Vector2(0f, 1f);
                _cardsRoot.anchoredPosition = new Vector2(300f, -18f); _cardsRoot.sizeDelta = new Vector2(440f, 240f);
                _hint.fontSize = 16f; _hint.color = UiTheme.TextSub; _hint.rectTransform.anchoredPosition = new Vector2(0f, 26f);
                break;
            case 3:
                _panel.anchoredPosition = new Vector2(0f, 64f); _panel.sizeDelta = new Vector2(640f, 222f);
                _panel.GetComponent<Image>().color = new Color(0.05f, 0.04f, 0.06f, 0.72f);
                _newSwatch.rectTransform.anchoredPosition = new Vector2(76f, -78f); _newSwatch.rectTransform.sizeDelta = new Vector2(96f, 96f);
                _title.fontSize = 15f; _title.color = UiTheme.BrassLight; _title.alignment = TextAlignmentOptions.Center;
                _title.rectTransform.anchorMin = _title.rectTransform.anchorMax = new Vector2(0f, 1f); _title.rectTransform.pivot = new Vector2(0.5f, 1f);
                _title.rectTransform.anchoredPosition = new Vector2(76f, -132f); _title.rectTransform.sizeDelta = new Vector2(150f, 44f);
                _title.enableWordWrapping = true;
                var div = SpellEaterUiKit.Img("Divider", _panel, UiTheme.WithAlpha(UiTheme.Brass, 0.5f));
                div.rectTransform.anchorMin = div.rectTransform.anchorMax = new Vector2(0f, 1f); div.rectTransform.pivot = new Vector2(0.5f, 1f);
                div.rectTransform.anchoredPosition = new Vector2(160f, -18f); div.rectTransform.sizeDelta = new Vector2(2f, 186f);
                _cardsRoot.anchorMin = _cardsRoot.anchorMax = new Vector2(0f, 1f); _cardsRoot.pivot = new Vector2(0f, 1f);
                _cardsRoot.anchoredPosition = new Vector2(176f, -10f); _cardsRoot.sizeDelta = new Vector2(450f, 200f);
                _hint.gameObject.SetActive(false);
                _timerLabel.fontSize = 14f; _timerLabel.rectTransform.anchoredPosition = new Vector2(-10f, -24f);   // 帯の外（右下）へ
                break;
        }
        _newSwatch.rectTransform.anchoredPosition = LayoutIconHome;
        _iconHome = LayoutIconHome;
    }

    Vector3 LayoutIconHome => Layout == 2 ? new Vector3(120f, -112f, 0f) : Layout == 3 ? new Vector3(76f, -70f, 0f) : new Vector3(52f, -44f, 0f);

    /// <summary>Fill() の代わり（案 1〜3）。札の作りは今の形と同じ名前（Bud・Bud/Icon・Label）にして、結果の余韻をそのまま使う。</summary>
    void FillLayout(PlayerSkillRegistry reg)
    {
        int n = Mathf.Clamp(SpellEaterMinimalRules.SkillCapacity, 1, 4);
        bool pad = ActionGlyph.IsPad;
        string mana = SpellCodexPanel.ManaPerUse(_pending);
        if (Layout == 1) _title.text = GameStrings.T("新しい魔法陣", "New circle", "Novo círculo") + "  " + SpellEaterUiKit.JpName(_pending) + "   <size=20><color=#BAAD9C>" + mana + "</color></size>";
        else if (Layout == 2) { _title.text = GameStrings.T("新しい魔法陣", "New circle", "Novo círculo"); _newName.text = SpellEaterUiKit.JpName(_pending) + "\n<size=70%><color=#BAAD9C>" + mana + "</color></size>"; }
        else _title.text = SpellEaterUiKit.JpName(_pending);

        for (int i = 0; i < n; i++)
        {
            PlayerSkillDefinition cur = reg != null ? reg.GetWheelSkillAt(i) : null;
            RectTransform card = Layout == 1 ? CardA(i, n, cur) : Layout == 2 ? CardB(i, n, cur) : CardC(i, n, cur);
            _cards.Add(card);
        }
        _feedChip = Layout == 1 ? FeedA(n) : Layout == 2 ? FeedB(n) : FeedC(n);
        SetLayoutKeys(pad);
        Highlight();
    }

    // ---------------------------------------------------------------- 案 A 大きなキー

    const float AW = 250f, AH = 100f, AGap = 14f;

    float AFeedW => 190f;
    float ATotal(int n) => n * AW + n * AGap + AFeedW;

    RectTransform CardA(int i, int n, PlayerSkillDefinition cur)
    {
        var card = SpellEaterUiKit.Img("Card" + i, _cardsRoot, UiTheme.SurfaceLight).rectTransform;
        card.anchorMin = card.anchorMax = new Vector2(0.5f, 1f); card.pivot = new Vector2(0f, 1f);
        card.anchoredPosition = new Vector2(-ATotal(n) * 0.5f + i * (AW + AGap), 0f); card.sizeDelta = new Vector2(AW, AH);
        KeyHost(card, new Vector2(40f, 0f));
        Bud(card, cur, new Vector2(108f, 0f), 62f);
        Label(card, cur, 146f, 22f);
        return card;
    }

    RectTransform FeedA(int n)
    {
        var chip = SpellEaterUiKit.Img("Feed", _cardsRoot, FeedGreenDeep).rectTransform;
        chip.anchorMin = chip.anchorMax = new Vector2(0.5f, 1f); chip.pivot = new Vector2(0f, 1f);
        chip.anchoredPosition = new Vector2(-ATotal(n) * 0.5f + n * (AW + AGap), 0f); chip.sizeDelta = new Vector2(AFeedW, AH);
        SpellEaterUiKit.Border(chip, UiTheme.WithAlpha(FeedGreen, 0.8f), 2f);
        KeyHost(chip, new Vector2(40f, 0f));
        var t = SpellEaterUiKit.Text("Label", chip, GameStrings.T("スペルイーター強化", "Feed the Spell Eater", "Alimentar o Spell Eater") + "\n<size=80%>+" + SpellEaterGrowth.NutrientFeed + "</size>", 24f, FeedGreen, TextAlignmentOptions.Left);
        t.enableAutoSizing = true; t.fontSizeMin = 13f; t.fontSizeMax = 24f;
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = new Vector2(84f, 0f); t.rectTransform.offsetMax = new Vector2(-6f, 0f);
        return chip;
    }

    // ---------------------------------------------------------------- 案 B 見比べ

    const float BH = 62f, BGap = 8f;

    RectTransform CardB(int i, int n, PlayerSkillDefinition cur)
    {
        var card = SpellEaterUiKit.Img("Card" + i, _cardsRoot, UiTheme.SurfaceLight).rectTransform;
        card.anchorMin = new Vector2(0f, 1f); card.anchorMax = new Vector2(1f, 1f); card.pivot = new Vector2(0.5f, 1f);
        card.anchoredPosition = new Vector2(0f, -i * (BH + BGap)); card.sizeDelta = new Vector2(0f, BH);
        KeyHost(card, new Vector2(32f, 0f));
        Bud(card, cur, new Vector2(90f, 0f), 50f);
        Label(card, cur, 124f, 21f, oneLine: true);
        return card;
    }

    RectTransform FeedB(int n)
    {
        var chip = SpellEaterUiKit.Img("Feed", _cardsRoot, FeedGreenDeep).rectTransform;
        chip.anchorMin = new Vector2(0f, 1f); chip.anchorMax = new Vector2(1f, 1f); chip.pivot = new Vector2(0.5f, 1f);
        chip.anchoredPosition = new Vector2(0f, -n * (BH + BGap) - 6f); chip.sizeDelta = new Vector2(0f, 52f);
        SpellEaterUiKit.Border(chip, UiTheme.WithAlpha(FeedGreen, 0.8f), 2f);
        KeyHost(chip, new Vector2(32f, 0f));
        var t = SpellEaterUiKit.Text("Label", chip, FeedLine(), 21f, FeedGreen, TextAlignmentOptions.Left);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = new Vector2(70f, 0f); t.rectTransform.offsetMax = new Vector2(-6f, 0f);
        return chip;
    }

    // ---------------------------------------------------------------- 案 C キーだけ

    const float CW = 120f;

    RectTransform CardC(int i, int n, PlayerSkillDefinition cur)
    {
        var card = SpellEaterUiKit.Img("Card" + i, _cardsRoot, new Color(1f, 1f, 1f, 0f)).rectTransform;
        card.anchorMin = card.anchorMax = new Vector2(0f, 1f); card.pivot = new Vector2(0f, 1f);
        card.anchoredPosition = new Vector2(i * (CW + 8f), 0f); card.sizeDelta = new Vector2(CW, 200f);
        var bud = Bud(card, cur, Vector2.zero, 78f);
        bud.rectTransform.anchorMin = bud.rectTransform.anchorMax = new Vector2(0.5f, 1f); bud.rectTransform.anchoredPosition = new Vector2(0f, -46f);
        var t = SpellEaterUiKit.Text("Label", card, cur != null ? SpellEaterUiKit.JpName(cur) : SpellCodexPanel.EmptyLabel, 17f, UiTheme.TextBody);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 1f); t.rectTransform.anchoredPosition = new Vector2(0f, -98f); t.rectTransform.sizeDelta = new Vector2(CW + 4f, 22f);
        t.enableAutoSizing = true; t.fontSizeMin = 12f; t.fontSizeMax = 17f;
        KeyHost(card, Vector2.zero, new Vector2(0.5f, 1f), new Vector2(0f, -152f));   // 名前の下（重ねない）
        return card;
    }

    RectTransform FeedC(int n)
    {
        var card = SpellEaterUiKit.Img("Feed", _cardsRoot, new Color(1f, 1f, 1f, 0f)).rectTransform;
        card.anchorMin = card.anchorMax = new Vector2(0f, 1f); card.pivot = new Vector2(0f, 1f);
        card.anchoredPosition = new Vector2(n * (CW + 8f) + 6f, 0f); card.sizeDelta = new Vector2(CW, 200f);
        // 右下のスペルイーターの丸（つぼみの絵＋緑の経験値の輪）をそのまま小さくして、
        // 「選ぶと輪がここまで伸びる」を明るく点滅する輪で見せる（本人 12:14「アイコンが必要。経験値バーをそのまま付けて、これくらい伸びますよって見せる」）
        BuildGrowthPreview(card, 78f, new Vector2(0f, -46f));
        // 「養分」ではピンとこない（本人 12:00「スペルイーター強化でよくない？」）
        var t = SpellEaterUiKit.Text("Label", card, GameStrings.T("スペルイーター強化", "Feed the Spell Eater", "Alimentar o Spell Eater"), 15f, FeedGreen);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 1f); t.rectTransform.anchoredPosition = new Vector2(0f, -98f); t.rectTransform.sizeDelta = new Vector2(CW + 24f, 22f);
        t.enableAutoSizing = true; t.fontSizeMin = 11f; t.fontSizeMax = 15f;
        KeyHost(card, Vector2.zero, new Vector2(0.5f, 1f), new Vector2(0f, -152f));
        return card;
    }

    // ---------------------------------------------------------------- スペルイーターの成長の見本（今 → 選んだ後）

    Image _pvNow, _pvAfter;
    TextMeshProUGUI _pvExtra;
    float _pvNowFill, _pvAfterFill;
    static Sprite s_budSprite;
    static bool s_budSpriteTried;

    internal static Sprite BudSprite()
    {
        if (s_budSpriteTried) return s_budSprite;
        s_budSpriteTried = true;
        var list = Resources.LoadAll<Sprite>("SpellEaterBudIcon");   // 右下の丸と同じつぼみの絵（DrainHoleHubVortexVisual）
        if (list != null && list.Length > 0)
        {
            System.Array.Sort(list, (x, y) => string.CompareOrdinal(x.name, y.name));
            s_budSprite = list[0];
        }
        return s_budSprite;
    }

    void BuildGrowthPreview(RectTransform card, float size, Vector2 pos)
    {
        RectTransform Place(Graphic g, float scale)
        {
            var rt = g.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(size * scale, size * scale);
            return rt;
        }
        Place(SpellEaterUiKit.Img("PvTrack", card, new Color(0f, 0f, 0f, 0.55f), SpellEaterUiKit.ThickRing), 1f);
        _pvAfter = SpellEaterUiKit.Img("PvAfter", card, new Color(0.75f, 1f, 0.75f, 1f), SpellEaterUiKit.ThickRing);
        _pvNow = SpellEaterUiKit.Img("PvNow", card, new Color(0.45f, 0.95f, 0.45f, 1f), SpellEaterUiKit.ThickRing);
        foreach (var r in new[] { _pvAfter, _pvNow })
        {
            r.type = Image.Type.Filled; r.fillMethod = Image.FillMethod.Radial360; r.fillOrigin = (int)Image.Origin360.Top; r.fillClockwise = true;
            Place(r, 1f);
        }
        Place(SpellEaterUiKit.Img("PvDisc", card, new Color(0.16f, 0.07f, 0.26f, 1f), SpellEaterUiKit.Circle), 0.74f);
        var bud = SpellEaterUiKit.Img("PvBud", card, Color.white, BudSprite());
        bud.preserveAspect = true;
        bud.enabled = bud.sprite != null;
        Place(bud, 0.92f);
        // 伸びて段が上がる時・魔力に変わる時だけ、右上に一言
        _pvExtra = SpellEaterUiKit.Text("PvExtra", card, "", 15f, new Color(0.75f, 1f, 0.75f, 1f));
        var ex = _pvExtra.rectTransform;
        ex.anchorMin = ex.anchorMax = new Vector2(0.5f, 1f); ex.pivot = new Vector2(0f, 0.5f);
        ex.anchoredPosition = pos + new Vector2(size * 0.34f, size * 0.44f); ex.sizeDelta = new Vector2(90f, 22f);
        _pvExtra.alignment = TextAlignmentOptions.Left;
        _pvExtra.enableAutoSizing = true; _pvExtra.fontSizeMin = 11f; _pvExtra.fontSizeMax = 15f;
        ComputeGrowthPreview();
    }

    /// <summary>今の輪と、スペルイーター強化を選んだ後の輪（<see cref="SpellEaterGrowth.AddNutrient"/> と同じ決まりで先に計算する）。</summary>
    void ComputeGrowthPreview()
    {
        if (_pvNow == null) return;
        int gain = SpellEaterGrowth.NutrientFeed;
        string extra = "";
        if (SpellEaterGrowth.Maxed)
        {
            _pvNowFill = _pvAfterFill = 1f;
            extra = "+" + Mathf.RoundToInt(gain * SpellEaterGrowth.ManaPerOverflowNutrient) + " " + GameStrings.T("魔力", "mana", "mana");
        }
        else
        {
            int need = Mathf.Max(1, SpellEaterGrowth.NeedForNext);
            int now = SpellEaterGrowth.Nutrient, after = now + gain;
            _pvNowFill = Mathf.Clamp01(now / (float)need);
            _pvAfterFill = Mathf.Clamp01(after / (float)need);
            if (after >= need) extra = GameStrings.T("ポイント +1", "+1 point", "+1 ponto");   // 輪が一周 → スペルイーターのレベルが上がって、枝を伸ばすポイント（2026-11-13 ツリー）
        }
        _pvNow.fillAmount = _pvNowFill;
        _pvAfter.fillAmount = _pvAfterFill;
        _pvExtra.text = extra;
        bool stopped = SpellEaterGrowth.AtCap && _pvNowFill >= 0.999f;
        _pvNow.color = stopped ? new Color(0.55f, 0.55f, 0.55f, 0.95f) : new Color(0.45f, 0.95f, 0.45f, 1f);
    }

    /// <summary>開いている間（毎フレーム）: 伸びる分の輪を明るく点滅させる。</summary>
    void TickGrowthPreview()
    {
        if (_pvAfter == null) return;
        float k = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 0.9f);
        var c = _pvAfter.color; c.a = Mathf.Lerp(0.3f, 1f, k); _pvAfter.color = c;
        if (_pvExtra != null) { var e = _pvExtra.color; e.a = Mathf.Lerp(0.6f, 1f, k); _pvExtra.color = e; }
    }

    // ---------------------------------------------------------------- 部品

    Image Bud(RectTransform card, PlayerSkillDefinition cur, Vector2 pos, float size)
    {
        var dot = SpellEaterUiKit.Img("Bud", card, SpellEaterUiKit.SpellColor(cur), SpellEaterUiKit.Ring);
        dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        dot.rectTransform.anchoredPosition = pos; dot.rectTransform.sizeDelta = new Vector2(size, size);
        if (cur == null) dot.color = new Color(1f, 1f, 1f, 0.25f);
        if (cur != null && cur.icon != null)
        {
            var ic = SpellEaterUiKit.Img("Icon", dot.rectTransform, Color.white);
            SpellEaterUiKit.Stretch(ic.rectTransform, size * 0.14f); ic.sprite = cur.icon; ic.preserveAspect = true;
        }
        return dot;
    }

    void Label(RectTransform card, PlayerSkillDefinition cur, float left, float size, bool oneLine = false)
    {
        string text = cur == null ? SpellCodexPanel.EmptyLabel
            : oneLine ? SpellEaterUiKit.JpName(cur) + "   <size=75%><color=#BAAD9C>" + Mathf.RoundToInt(cur.ManaUnit) + " " + GameStrings.T("魔力", "mana", "mana") + "</color></size>"
            : CardLabel(cur);
        var t = SpellEaterUiKit.Text("Label", card, text, size, UiTheme.TextStrong, TextAlignmentOptions.Left);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = new Vector2(left, 0f); t.rectTransform.offsetMax = new Vector2(-6f, 0f);
        t.enableAutoSizing = true; t.fontSizeMin = 13f; t.fontSizeMax = size;
    }

    static void KeyHost(RectTransform parent, Vector2 pos) => KeyHost(parent, pos, new Vector2(0f, 0.5f), pos);

    static void KeyHost(RectTransform parent, Vector2 unused, Vector2 anchor, Vector2 pos)
    {
        var host = SpellEaterUiKit.Rect("KeyHost", parent);
        host.anchorMin = host.anchorMax = anchor; host.pivot = new Vector2(0.5f, 0.5f);
        host.anchoredPosition = pos; host.sizeDelta = Vector2.zero;
    }

    float KeyHeight => Layout == 3 ? 76f : Layout == 2 ? 58f : 70f;

    /// <summary>
    /// 大きなキーの札を作り直す（キーボードとパッドを持ち替えたとき・パッドで選び直したとき）。
    /// キーボード: 1・2…と G。パッド: 選んでいるつぼみにだけ RB、養分は LB（十字で選ぶので、ほかのつぼみには付けない）。
    /// </summary>
    void SetLayoutKeys(bool pad)
    {
        _padHint = pad;
        for (int i = 0; i < _cards.Count; i++)
        {
            var host = _cards[i] != null ? _cards[i].Find("KeyHost") as RectTransform : null;
            if (host == null) continue;
            string key = pad ? (i == _sel ? "RB" : null) : (i + 1).ToString();
            if (key == null) { ClearHost(host); continue; }
            ActionGlyph.Rebuild(host, key, pad, KeyHeight, SpellEaterUiKit.Font);
        }
        var feedHost = _feedChip != null ? _feedChip.Find("KeyHost") as RectTransform : null;
        if (feedHost != null) ActionGlyph.Rebuild(feedHost, pad ? "LB" : "G", pad, KeyHeight, SpellEaterUiKit.Font);
        if (_hint != null)
            _hint.text = pad
                ? GameStrings.T("十字↑↓ つぼみを選ぶ    LB 長押し いつも強化", "D-pad ↑↓ choose a bud    Hold LB: always feed", "Direcional ↑↓ escolhe um botão    Segure LB: sempre alimentar")
                : GameStrings.T("T 長押し いつも強化（図鑑の設定）", "Hold T: always feed (Codex setting)", "Segure T: sempre alimentar (opção do Códice)");
    }

    /// <summary>「スペルイーター強化（つぼみが育つ +N）」。</summary>
    static string FeedLine() => GameStrings.T("スペルイーター強化（つぼみが育つ  +{0}）", "Feed the Spell Eater (buds grow  +{0})", "Alimentar o Spell Eater (os botões crescem  +{0})").Replace("{0}", SpellEaterGrowth.NutrientFeed.ToString());

    static void ClearHost(RectTransform host)
    {
        for (int c = host.childCount - 1; c >= 0; c--) Destroy(host.GetChild(c).gameObject);
    }

    void HighlightLayout()
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            var img = _cards[i].GetComponent<Image>();
            bool on = i == _sel && _padHint;   // キーボードは押すキーで選ぶので、どれも同じに見せる
            if (Layout == 3) img.color = on ? new Color(0.85f, 0.65f, 0.3f, 0.28f) : new Color(1f, 1f, 1f, 0f);
            else img.color = on ? UiTheme.BrassDeep : UiTheme.SurfaceLight;
            _cards[i].localScale = on ? new Vector3(1.04f, 1.04f, 1f) : Vector3.one;
        }
        if (_padHint) SetLayoutKeys(true);
    }
}
