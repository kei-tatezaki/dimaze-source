using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 入れ替え UI（2026-11-12 設計 §3: design/スペルイーターの成長と入れ替えUI_設計_1112.md）。
/// 違う魔法陣を食べて、つぼみが全部埋まっているときに出す。<b>窓で時間を止めない</b>（08:15 の詰みの反省）。
/// 時間を 0.25 倍にして画面上部に出す。動ける・メニューも開ける。6 秒で自動的に養分。
/// キーボード: 1〜4 = そのつぼみと入れ替える／G = 養分にする／T 長押し = この魔法はいつも養分（図鑑の設定）
/// ゲームパッド: 十字 上下 = つぼみを選ぶ／RB = 入れ替える／LB = 養分にする（長押し 0.5 秒でいつも養分）
/// </summary>
[DefaultExecutionOrder(9000)]
public sealed partial class MinimalSkillSwapPrompt : MonoBehaviour
{
    public static float SlowScale = 0.25f;
    public static float AutoSeconds = 6f;
    public static float HoldSeconds = 0.5f;

    static MinimalSkillSwapPrompt s_instance;
    PlayerSkillDefinition _pending;
    float _openedAt = -1f, _restoreScale = 1f, _holdStart = -1f;
    int _sel;

    Canvas _canvas;
    RectTransform _panel, _cardsRoot;
    Image _newIcon;
    TextMeshProUGUI _title, _hint, _timerLabel;
    Image _timerFill, _newSwatch;
    readonly System.Collections.Generic.List<RectTransform> _cards = new System.Collections.Generic.List<RectTransform>();
    // 選んだ結果の余韻（2026-11-12 夜）。前は押した瞬間に窓が消えるだけで、選べたのか・どこへ入ったのか分からなかった。
    // 入れ替え: 新しい魔法のアイコンが選んだつぼみへ飛んで収まり、札が金に光る。養分: アイコンが緑になって縮み、「養分 +n」。
    public static float ResultSeconds = 0.42f;
    float _resultAt = -1f; int _resultIndex = -1; bool _resultSwap;
    Vector3 _iconFrom, _iconHome = new Vector3(52f, -44f, 0f);
    CanvasGroup _group;
    bool _padHint;

    public static bool IsOpen => s_instance != null && s_instance._pending != null;
    /// <summary>入れ替え待ちの魔法（無ければ null）。図鑑がこれを選んだ状態で開く。</summary>
    public static PlayerSkillDefinition PendingSkill => s_instance != null ? s_instance._pending : null;

    /// <summary>開いていれば今すぐ養分にして閉じる（通しチェック用）。</summary>
    public static void FeedNow(string why)
    {
        if (!IsOpen) return;
        var reg = PlayerSkillRegistry.FindPlayerInstance();
        if (reg == null) { s_instance.Close(); return; }   // 主人公がいない（場面の切り替え中）: 閉じるだけ
        s_instance.DoFeed(reg, why);
    }

    public static void Show(PlayerSkillDefinition skill)
    {
        if (skill == null) return;
        if (s_instance == null)
        {
            var go = new GameObject("__SpellSwapPrompt");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<MinimalSkillSwapPrompt>();
        }
        s_instance.Open(skill);
    }

    void Open(PlayerSkillDefinition skill)
    {
        if (_pending == null) _restoreScale = Time.timeScale > 0.05f ? Time.timeScale : 1f;
        _pending = skill;
        _openedAt = Time.unscaledTime;
        _resultAt = -1f;
        _holdStart = -1f;
        var reg = PlayerSkillRegistry.FindPlayerInstance();
        _sel = 0;
        Build();
        Fill(reg);
        _canvas.gameObject.SetActive(true);
        _canvas.enabled = !MenuUp;
        SpellCodex.RecordSeen(skill.skillId);
        OpenGuideIfFirst();   // 初めての 1 回だけ時間を止めて説明（ガイドがオンのとき）
    }

    void Build()
    {
        if (_canvas != null) return;
        _canvas = SpellEaterUiKit.OverlayCanvas("SpellSwapCanvas", 900);
        _panel = SpellEaterUiKit.Img("Panel", _canvas.transform, UiTheme.HudPanel).rectTransform;
        _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 1f); _panel.pivot = new Vector2(0.5f, 1f);
        _panel.anchoredPosition = new Vector2(0f, -150f); _panel.sizeDelta = new Vector2(820f, 250f);
        SpellEaterUiKit.Border(_panel, UiTheme.Brass, 2f);
        _group = _panel.gameObject.AddComponent<CanvasGroup>();
        _group.blocksRaycasts = false; _group.interactable = false;
        // 新しい魔法のアイコン（属性の色の輪の上。図鑑と同じアイコン・2026-11-12 本人「図鑑はアイコン並べよう」に合わせた）
        _newSwatch = SpellEaterUiKit.Img("NewSwatch", _panel, Color.white, SpellEaterUiKit.Ring);
        _newSwatch.rectTransform.anchorMin = _newSwatch.rectTransform.anchorMax = new Vector2(0f, 1f);
        _newSwatch.rectTransform.anchoredPosition = new Vector2(52f, -44f); _newSwatch.rectTransform.sizeDelta = new Vector2(62f, 62f);
        _newIcon = SpellEaterUiKit.Img("NewIcon", _newSwatch.rectTransform, Color.white);
        SpellEaterUiKit.Stretch(_newIcon.rectTransform, 9f); _newIcon.preserveAspect = true;
        _title = SpellEaterUiKit.Text("Title", _panel, "", 30f, UiTheme.BrassLight, TextAlignmentOptions.Left);
        _title.rectTransform.anchorMin = new Vector2(0f, 1f); _title.rectTransform.anchorMax = new Vector2(1f, 1f); _title.rectTransform.pivot = new Vector2(0f, 1f);
        _title.rectTransform.anchoredPosition = new Vector2(96f, -20f); _title.rectTransform.sizeDelta = new Vector2(-116f, 46f);
        _cardsRoot = SpellEaterUiKit.Rect("Cards", _panel);
        _cardsRoot.anchorMin = new Vector2(0f, 1f); _cardsRoot.anchorMax = new Vector2(1f, 1f); _cardsRoot.pivot = new Vector2(0.5f, 1f);
        _cardsRoot.anchoredPosition = new Vector2(0f, -78f); _cardsRoot.sizeDelta = new Vector2(-40f, 84f);
        _hint = SpellEaterUiKit.Text("Hint", _panel, "", 22f, UiTheme.TextBody);
        _hint.rectTransform.anchorMin = new Vector2(0f, 0f); _hint.rectTransform.anchorMax = new Vector2(1f, 0f); _hint.rectTransform.pivot = new Vector2(0.5f, 0f);
        _hint.rectTransform.anchoredPosition = new Vector2(0f, 40f); _hint.rectTransform.sizeDelta = new Vector2(-30f, 34f);
        var track = SpellEaterUiKit.Img("TimerTrack", _panel, UiTheme.GaugeTrack);
        track.rectTransform.anchorMin = new Vector2(0f, 0f); track.rectTransform.anchorMax = new Vector2(1f, 0f);
        track.rectTransform.anchoredPosition = new Vector2(-50f, 18f); track.rectTransform.sizeDelta = new Vector2(-160f, 8f);
        _timerFill = SpellEaterUiKit.Img("TimerFill", track.transform, UiTheme.Brass);
        // 絵の無い Image は Filled にしても減らない（いつも満タンに見えていた）→ 右端の位置で長さを変える
        SpellEaterUiKit.Stretch(_timerFill.rectTransform);
        _timerLabel = SpellEaterUiKit.Text("TimerLabel", _panel, "", 18f, UiTheme.TextSub, TextAlignmentOptions.Right);
        _timerLabel.rectTransform.anchorMin = _timerLabel.rectTransform.anchorMax = new Vector2(1f, 0f); _timerLabel.rectTransform.pivot = new Vector2(1f, 0f);
        _timerLabel.rectTransform.anchoredPosition = new Vector2(-18f, 8f); _timerLabel.rectTransform.sizeDelta = new Vector2(150f, 26f);
        ApplyLayoutFrame();   // 案 A〜C（Layout が 0 なら今のまま）
    }

    void Fill(PlayerSkillRegistry reg)
    {
        _newSwatch.color = SpellEaterUiKit.SpellColor(_pending);
        _newSwatch.rectTransform.anchoredPosition = _iconHome; _newSwatch.rectTransform.localScale = Vector3.one; _newIcon.color = Color.white;
        if (_group != null) _group.alpha = 1f;
        _newIcon.sprite = _pending.icon;
        _newIcon.enabled = _pending.icon != null;
        _title.text = GameStrings.T("新しい魔法陣", "New circle", "Novo círculo") + "  " + SpellEaterUiKit.JpName(_pending) + "   <size=20><color=#BAAD9C>" + SpellCodexPanel.ManaPerUse(_pending) + "</color></size>";
        foreach (var c in _cards) if (c != null) Destroy(c.gameObject);
        _cards.Clear();
        if (_feedChip != null) { Destroy(_feedChip.gameObject); _feedChip = null; }
        if (Layout != 0) { FillLayout(reg); return; }
        int n = Mathf.Clamp(SpellEaterMinimalRules.SkillCapacity, 1, 4);
        float w = n <= 2 ? 300f : n == 3 ? 236f : 180f, gap = 14f,   // 名前が切れないよう、つぼみが少ないときは広く（2026-11-12）
            total = n * w + (n - 1) * gap;
        for (int i = 0; i < n; i++)
        {
            PlayerSkillDefinition cur = reg != null ? reg.GetWheelSkillAt(i) : null;
            var card = SpellEaterUiKit.Img("Card" + i, _cardsRoot, UiTheme.SurfaceLight).rectTransform;
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 1f); card.pivot = new Vector2(0f, 1f);
            card.anchoredPosition = new Vector2(-total * 0.5f + i * (w + gap), 0f); card.sizeDelta = new Vector2(w, 74f);
            // つぼみ: 中の魔法のアイコン（属性の色の輪）。空のつぼみは薄い輪だけ
            var dot = SpellEaterUiKit.Img("Bud", card, SpellEaterUiKit.SpellColor(cur), SpellEaterUiKit.Ring);
            dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = new Vector2(0f, 0.5f); dot.rectTransform.anchoredPosition = new Vector2(38f, 0f); dot.rectTransform.sizeDelta = new Vector2(58f, 58f);
            if (cur == null) dot.color = new Color(1f, 1f, 1f, 0.25f);
            if (cur != null && cur.icon != null)
            {
                var ic = SpellEaterUiKit.Img("Icon", dot.rectTransform, Color.white);
                SpellEaterUiKit.Stretch(ic.rectTransform, 8f); ic.sprite = cur.icon; ic.preserveAspect = true;
            }
            // 押すキーの札（左上）
            var key = SpellEaterUiKit.Img("Key", card, UiTheme.Brass);
            key.rectTransform.anchorMin = key.rectTransform.anchorMax = new Vector2(0f, 1f); key.rectTransform.pivot = new Vector2(0f, 1f);
            key.rectTransform.anchoredPosition = new Vector2(4f, -4f); key.rectTransform.sizeDelta = new Vector2(22f, 22f);
            var kt = SpellEaterUiKit.Text("K", key.rectTransform, (i + 1).ToString(), 16f, new Color(0.1f, 0.08f, 0.05f, 1f));
            SpellEaterUiKit.Stretch(kt.rectTransform);
            var t = SpellEaterUiKit.Text("Label", card, cur != null ? CardLabel(cur) : SpellCodexPanel.EmptyLabel, 22f, UiTheme.TextStrong, TextAlignmentOptions.Left);
            t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = new Vector2(76f, 0f); t.rectTransform.offsetMax = new Vector2(-6f, 0f);
            t.enableAutoSizing = true; t.fontSizeMin = 14f; t.fontSizeMax = 22f;
            _cards.Add(card);
        }
        SetHint(n);
        Highlight();
    }

    // パッドで遊んでいるのにキーボードの説明が出ていた → 使っている方の説明にする
    void SetHint(int n)
    {
        if (Layout != 0) { SetLayoutKeys(ActionGlyph.IsPad); HighlightLayout(); return; }
        _padHint = ActionGlyph.IsPad;
        _hint.text = _padHint
            ? GameStrings.T("十字↑↓ つぼみを選ぶ    RB 入れ替える    LB スペルイーター強化（+{0}）    LB 長押し いつも強化", "D-pad ↑↓ choose a bud    RB swap    LB feed the Spell Eater (+{0})    Hold LB: always feed", "Direcional ↑↓ escolhe um botão    RB troca    LB alimenta o Spell Eater (+{0})    Segure LB: sempre alimentar").Replace("{0}", SpellEaterGrowth.NutrientFeed.ToString())
            : GameStrings.T("1〜{1} そのつぼみと入れ替える    G スペルイーター強化（+{0}）    T 長押し いつも強化", "1–{1} swap into that bud    G feed the Spell Eater (+{0})    Hold T: always feed", "1–{1} troca nesse botão    G alimenta o Spell Eater (+{0})    Segure T: sempre alimentar").Replace("{0}", SpellEaterGrowth.NutrientFeed.ToString()).Replace("{1}", n.ToString());
        // 札の「1・2…」はキーボードの数字。パッドでは十字で選ぶので隠す
        foreach (var c in _cards) { var k = c != null ? c.Find("Key") : null; if (k != null) k.gameObject.SetActive(!_padHint); }
    }

    void Highlight()
    {
        if (Layout != 0) { HighlightLayout(); return; }
        for (int i = 0; i < _cards.Count; i++)
        {
            var img = _cards[i].GetComponent<Image>();
            img.color = i == _sel ? UiTheme.BrassDeep : UiTheme.SurfaceLight;
            _cards[i].localScale = i == _sel ? new Vector3(1.04f, 1.04f, 1f) : Vector3.one;
        }
    }

    // 吸収のスロー（PlayerAbsorbTimeSlowdown・実行順 500）が LateUpdate で時間を戻すので、入れ替え UI を開いた直後にゆっくりが解けていた
    // （2026-11-12 通しチェックで ts=1.25 を検出）。開いている間は LateUpdate でもう一度ゆっくりにする（実行順 9000 ＞ 500）。
    void LateUpdate()
    {
        if (_pending != null && OtherPauseActive) return;   // ポーズの時間はポーズに任せる
        if (_pending != null && _guideOpen) Time.timeScale = 0f;
        else if (_pending != null && Time.timeScale > SlowScale) Time.timeScale = SlowScale;
    }

    void Update()
    {
        if (_pending == null)
        {
            TickResult();
            // 選んだ余韻が終わったら、後ろに貯まった魔法陣を次に聞く（スタック・2026-11-13）
            if (_resultAt < 0f) { var r = PlayerSkillRegistry.FindPlayerInstance(); if (r != null && r.QueuedSwapCount > 0) r.PumpSwapQueue(); }
            return;
        }
        var reg = PlayerSkillRegistry.FindPlayerInstance();
        if (reg == null || reg.PendingSwapSkill == null) { Close(); return; }
        RefreshQueueBadge(reg);
        TickGrowthPreview();
        // メニュー（ポーズ・バッグ）を開いている間は、残り時間を止めて入力も受けない。窓も隠す（メニューの上に重なっていた）。
        // 前は本当の時間で数えていたので、メニューを開いている間に 6 秒が過ぎて勝手に養分になり、メニューで押した 1・G も効いていた
        // バッグ（図鑑）は時間を止めないが、図鑑を見比べて決めたい時に開くはずなので、開いている間も待つ
        // ガイドより先に見る（ポーズ中にガイドの Space・A が効いて、閉じた拍子に時間が動き出していた・2026-11-13 見回り）
        bool menu = MenuUp;
        if (_canvas != null && _canvas.enabled == menu) _canvas.enabled = !menu;
        if (menu) { _openedAt += Time.unscaledDeltaTime; _holdStart = -1f; return; }

        if (!TickGuide()) return;   // 初めてのガイドが出ている間は止めたまま待つ
        if (Time.timeScale > SlowScale) Time.timeScale = SlowScale;   // ゆっくり（止めない）

        var kb = Keyboard.current; var pad = Gamepad.current;
        int n = _cards.Count;
        int swapIndex = -1; bool feed = false, always = false;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame && n >= 1) swapIndex = 0;
            if (kb.digit2Key.wasPressedThisFrame && n >= 2) swapIndex = 1;
            if (kb.digit3Key.wasPressedThisFrame && n >= 3) swapIndex = 2;
            if (kb.digit4Key.wasPressedThisFrame && n >= 4) swapIndex = 3;
            if (kb.gKey.wasPressedThisFrame) feed = true;
            if (kb.tKey.wasPressedThisFrame) _holdStart = Time.unscaledTime;
            if (kb.tKey.isPressed && _holdStart > 0f && Time.unscaledTime - _holdStart >= HoldSeconds) always = true;
            if (kb.tKey.wasReleasedThisFrame) _holdStart = -1f;
        }
        if (pad != null)
        {
            if (pad.dpad.up.wasPressedThisFrame) { _sel = (_sel - 1 + n) % n; Highlight(); }
            if (pad.dpad.down.wasPressedThisFrame) { _sel = (_sel + 1) % n; Highlight(); }
            if (pad.rightShoulder.wasPressedThisFrame) swapIndex = _sel;
            if (pad.leftShoulder.wasPressedThisFrame) _holdStart = Time.unscaledTime;
            if (pad.leftShoulder.isPressed && _holdStart > 0f && Time.unscaledTime - _holdStart >= HoldSeconds) always = true;
            if (pad.leftShoulder.wasReleasedThisFrame && _holdStart > 0f) { feed = true; _holdStart = -1f; }
        }
        if (ActionGlyph.IsPad != _padHint) SetHint(n);
        float left = AutoSeconds - (Time.unscaledTime - _openedAt);
        if (_holdStart > 0f)
        {
            // 長押し中は「いつも養分」までの溜まり具合（何秒押せばいいか分からなかった）
            float h = Mathf.Clamp01((Time.unscaledTime - _holdStart) / HoldSeconds);
            SetBar(h); _timerFill.color = new Color(0.45f, 0.9f, 0.45f, 1f);
            _timerLabel.text = "<color=#73E673>" + GameStrings.T("いつも強化…", "Always feed…", "Sempre alimentar…") + "</color>";
        }
        else
        {
            SetBar(left / AutoSeconds); _timerFill.color = UiTheme.Brass;
            _timerLabel.text = GameStrings.T("{0} 秒で強化", "Feeds in {0} s", "Alimenta em {0} s").Replace("{0}", Mathf.CeilToInt(Mathf.Max(0f, left)).ToString());
        }
        if (left <= 0f) feed = true;

        if (always)
        {
            SpellCodex.SetAutoFeed(_pending.skillId, true);
            Debug.Log("[SpellSwap] いつも養分にする: " + SpellEaterUiKit.JpName(_pending));
            DoFeed(reg, "いつも強化にした");
        }
        else if (swapIndex >= 0)
        {
            string name = SpellEaterUiKit.JpName(_pending);
            var newSkill = _pending;
            reg.TryAcceptPendingSwap(swapIndex);
            // 覚えた時と同じく、少なくとも 1 発ぶんの魔力を入れる（満杯で入れ替えた時だけ魔力が入らず、覚えたのに撃てなかった・2026-11-13 見回り）
            if (newSkill != null && newSkill.carriesMagic && PlayerMana.Current < newSkill.ManaUnit)
                PlayerMana.Add(newSkill.ManaUnit - PlayerMana.Current, PlayerMana.Reason.AbsorbCircle, reg.transform.position + Vector3.up * 1.2f);
            Debug.Log("[SpellSwap] 入れ替えた: " + name + " → つぼみ " + (swapIndex + 1));
            Close();
            BeginResult(true, swapIndex, newSkill);
        }
        else if (feed) DoFeed(reg, "スペルイーター強化にした");
    }

    void DoFeed(PlayerSkillRegistry reg, string why)
    {
        reg.CancelPendingSwap();
        SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientFeed, why);
        Close();
        BeginResult(false, -1, null);
    }

    static bool MenuUp => UiCursorPolicy.ShouldUseMenuCursor() || ItemBoxUI.IsInventoryOpen;

    /// <summary>札の文字: 名前と 1 回の魔力（新しい魔法の魔力と見比べられるように）。</summary>
    static string CardLabel(PlayerSkillDefinition s)
        => SpellEaterUiKit.JpName(s) + "\n<size=70%><color=#BAAD9C>" + SpellCodexPanel.ManaPerUse(s) + "</color></size>";

    void SetBar(float v)
    {
        var rt = _timerFill.rectTransform;
        rt.anchorMax = new Vector2(Mathf.Clamp01(v), 1f);
    }

    void BeginResult(bool swapped, int index, PlayerSkillDefinition newSkill)
    {
        if (_canvas == null) return;
        _canvas.gameObject.SetActive(true);   // Close で隠したのを余韻の間だけ戻す
        _canvas.enabled = true;
        _resultAt = Time.unscaledTime; _resultSwap = swapped; _resultIndex = index;
        _iconFrom = _newSwatch.rectTransform.position;
        SetBar(0f);
        _timerLabel.text = swapped ? "<color=#E6C47A>" + GameStrings.T("つぼみ {0} に入れた", "Placed in bud {0}", "Colocado no botão {0}").Replace("{0}", (index + 1).ToString()) + "</color>" : "<color=#73E673>" + GameStrings.T("強化 +", "Growth +", "Crescimento +") + SpellEaterGrowth.NutrientFeed + "</color>";
        _hint.text = "";
        for (int i = 0; i < _cards.Count; i++)
            if (i != index) { _cards[i].GetComponent<Image>().color = Layout == 3 ? new Color(1f, 1f, 1f, 0f) : UiTheme.SurfaceLight; _cards[i].localScale = Vector3.one; }
        _resultSkill = newSkill; _resultLanded = false;
        SpellEaterMoodFx.PlaySwapResult(swapped);
    }

    PlayerSkillDefinition _resultSkill; bool _resultLanded;

    /// <summary>飛んできたアイコンが収まった瞬間に、札の中身を新しい魔法へ替える（どこに入ったかが残る）。</summary>
    void LandOnCard(int index, PlayerSkillDefinition newSkill)
    {
        if (index >= 0 && index < _cards.Count && newSkill != null)
        {
            var card = _cards[index];
            var bud = card.Find("Bud") != null ? card.Find("Bud").GetComponent<Image>() : null;
            if (bud != null) bud.color = SpellEaterUiKit.SpellColor(newSkill);
            var ic = card.Find("Bud/Icon") != null ? card.Find("Bud/Icon").GetComponent<Image>() : null;
            if (ic != null && newSkill.icon != null) ic.sprite = newSkill.icon;
            var label = card.Find("Label") != null ? card.Find("Label").GetComponent<TextMeshProUGUI>() : null;
            if (label != null) label.text = CardLabel(newSkill);
        }
    }

    void TickResult()
    {
        if (_resultAt < 0f || _canvas == null) return;
        float k = (Time.unscaledTime - _resultAt) / ResultSeconds;
        if (k >= 1f) { _resultAt = -1f; _canvas.gameObject.SetActive(false); return; }
        var sw = _newSwatch.rectTransform;
        if (_resultSwap && _resultIndex >= 0 && _resultIndex < _cards.Count)
        {
            // アイコンが選んだつぼみへ飛んで収まる（前半 55%）→ 札が金にふくらむ
            var card = _cards[_resultIndex];
            var bud = card.Find("Bud");
            Vector3 to = bud != null ? bud.position : card.position;
            float m = Mathf.Clamp01(k / 0.55f); float e = 1f - (1f - m) * (1f - m);
            sw.position = Vector3.Lerp(_iconFrom, to, e) + Vector3.up * Mathf.Sin(m * Mathf.PI) * 30f;
            sw.localScale = Vector3.one * Mathf.Lerp(1f, 0.9f, e) * (m < 1f ? 1f : 0f);
            if (m >= 1f && !_resultLanded) { _resultLanded = true; LandOnCard(_resultIndex, _resultSkill); }
            float p = Mathf.Clamp01((k - 0.5f) / 0.25f);
            var img = card.GetComponent<Image>();
            // 明るい金まで上げると白い名前が読めなかった → 中くらいの金まで
            img.color = Color.Lerp(UiTheme.BrassDeep, new Color(0.62f, 0.47f, 0.22f, 1f), Mathf.Sin(p * Mathf.PI));
            card.localScale = Vector3.one * (1f + 0.12f * Mathf.Sin(p * Mathf.PI));
        }
        else if (!_resultSwap)
        {
            // 養分: 緑になって縮み、下（右下の養分の輪の方）へ落ちる
            float e = k * k;
            sw.localScale = Vector3.one * Mathf.Lerp(1.15f, 0f, e);
            sw.position = _iconFrom + new Vector3(0f, -60f * e, 0f);
            _newIcon.color = Color.Lerp(Color.white, new Color(0.5f, 1f, 0.5f, 1f), Mathf.Clamp01(k * 3f));
            _newSwatch.color = Color.Lerp(_newSwatch.color, new Color(0.45f, 0.95f, 0.45f, 1f), Mathf.Clamp01(k * 3f));
        }
        if (_group != null) _group.alpha = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
    }

    void Close()
    {
        _guideOpen = false;
        if (_guideRoot != null) _guideRoot.gameObject.SetActive(false);
        if (_canvas != null) _canvas.sortingOrder = NormalSortingOrder;
        _pending = null;
        _queueShown = -1;
        if (_queueBadge != null) { _queueBadge.text = ""; _queueCardA.enabled = false; _queueCardB.enabled = false; }
        if (_canvas != null) _canvas.gameObject.SetActive(false);
        // 普段の速さへ（1 にすれば TimeScaleGuard が操作中の速さ 1.25 へ上げる。ヒットストップ中ならそちらに任せる）
        // ポーズ・ガイド・場面の切り替えで止めている時は触らない（止めた時間を勝手に動かしていた・2026-11-13 見回り）
        if (Time.timeScale <= SlowScale + 0.001f && !CombatHitStop.IsActive && !OtherPauseActive) Time.timeScale = 1f;
    }

    // ---- 後ろに貯まった数（新しい魔法のアイコンの右上に「+1」・後ろに札が重なって見える）----
    TextMeshProUGUI _queueBadge;
    Image _queueCardA, _queueCardB;
    int _queueShown = -1;

    void RefreshQueueBadge(PlayerSkillRegistry reg)
    {
        int n = reg != null ? reg.QueuedSwapCount : 0;
        if (n == _queueShown || _newSwatch == null) return;
        _queueShown = n;
        if (_queueBadge == null)
        {
            // 新しい魔法の輪の後ろに、ずらした輪を 2 枚（貯まっている札の束）
            // 輪は新しい魔法の輪と同じ親に置いて、輪のすぐ奥へ（子にすると輪より手前に描かれる）
            Transform parent = _newSwatch.rectTransform.parent;
            _queueCardB = SpellEaterUiKit.Img("QueueCardB", parent, new Color(0.55f, 0.47f, 0.36f, 0.85f), SpellEaterUiKit.Ring);
            _queueCardA = SpellEaterUiKit.Img("QueueCardA", parent, new Color(0.75f, 0.64f, 0.46f, 0.95f), SpellEaterUiKit.Ring);
            _queueBadge = SpellEaterUiKit.Text("QueueBadge", _newSwatch.rectTransform, "", 22f, UiTheme.BrassLight);
            var b = _queueBadge.rectTransform;
            b.anchorMin = b.anchorMax = new Vector2(1f, 1f); b.pivot = new Vector2(0f, 0.5f);
            b.anchoredPosition = new Vector2(8f, 6f); b.sizeDelta = new Vector2(60f, 28f);
            _queueBadge.alignment = TextAlignmentOptions.Left;
        }
        // 新しい魔法の輪の右上へずらして重ねる（輪の位置は案ごとに違うので毎回合わせる）
        RectTransform sw = _newSwatch.rectTransform;
        foreach (var (img, off) in new[] { (_queueCardB, 14f), (_queueCardA, 7f) })
        {
            var rt = img.rectTransform;
            rt.anchorMin = sw.anchorMin; rt.anchorMax = sw.anchorMax; rt.pivot = sw.pivot;
            rt.sizeDelta = sw.sizeDelta;
            rt.anchoredPosition = sw.anchoredPosition + new Vector2(off, off);
            rt.SetSiblingIndex(Mathf.Max(0, sw.GetSiblingIndex()));   // 輪のすぐ奥
        }
        _queueBadge.text = n > 0 ? "+" + n : "";
        _queueCardA.enabled = n >= 1;
        _queueCardB.enabled = n >= 2;
    }

    static bool OtherPauseActive => GameplayMenuPause.IsPaused || GameplayGuidePause.IsPaused || WorldSimulationPause.IsTimeFrozen || WorldSimulationPause.IsLoadHoldActive;
}
