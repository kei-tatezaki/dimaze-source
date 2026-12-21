using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 入れ替えのガイド（2026-11-13 深夜）。<b>ガイドがオン（<see cref="GameSettings.GameplayGuideEnabled"/>）で、初めて入れ替え UI が出た時だけ</b>、
/// 時間を止めて（0 倍）入れ替え UI の上に説明を重ねる。
///
/// <para>
/// 本人 11-12「チュートリアルガイドも追加で作って、最初は時間を止めよう」→「初めて入れ替え UI が出た時」「ガイドをオンにしている時だけ」。
/// 普段の入れ替え UI は時間を止めない（0.25 倍）。止めるのはこの 1 回だけ。
/// </para>
///
/// 閉じ方: 1・2…/G（パッドは RB/LB）を押すと、ガイドを閉じてそのまま選んだことになる。Space・Enter・A は閉じるだけ（そこから普段の 6 秒）。
/// 見たかどうかはガイドの記録（<see cref="GameplayGuideDirector.MarkBeatSeen"/>・スロットごと）に残す。ガイドのリセットでまた出る。
/// </summary>
public sealed partial class MinimalSkillSwapPrompt
{
    public const string GuideBeatId = "spell_swap";
    const int NormalSortingOrder = 900;
    const int GuideSortingOrder = 32650;   // 照準の輪（32600）より手前・カーソル（32767）より奥

    RectTransform _guideRoot;
    bool _guideOpen;
    float _guideOpenedAt;

    public static bool IsGuideOpen => s_instance != null && s_instance._guideOpen;

    /// <summary>通しチェックが自分で確かめるとき以外は出さない、のためのスイッチ。</summary>
    public static bool GuideSuppressed;

    public static void DebugCloseGuide() { if (s_instance != null) s_instance.CloseGuide(); }

    bool ShouldShowGuide()
    {
        if (GuideSuppressed || !GameSettings.GameplayGuideEnabled || GameplayGuideDirector.IsDebugSuppressed) return false;
        return !GameplayGuideDirector.HasSeenBeat(GuideBeatId);
    }

    void OpenGuideIfFirst()
    {
        if (_guideOpen || !ShouldShowGuide()) return;
        _guideOpen = true;
        _guideOpenedAt = Time.unscaledTime;
        GameplayGuideDirector.MarkBeatSeen(GuideBeatId);
        BuildGuide();
        _guideRoot.gameObject.SetActive(true);
        // ガイドの間は窓ごと一番手前へ（スペルイーターの照準・技の枠・図鑑の通知が 900 より手前にあり、説明の上に重なって暗くもならなかった・2026-11-13）
        if (_canvas != null) _canvas.sortingOrder = GuideSortingOrder;
        Time.timeScale = 0f;
        Debug.Log("[SpellSwap] 初めての入れ替え: ガイドを出して時間を止めた");
    }

    void BuildGuide()
    {
        if (_guideRoot != null) { FillGuideText(); return; }
        // 窓の下に重ねる（窓そのものは隠さない。押すキーを見ながら読めるように）
        // 0.55 だと、色をリニアで混ぜるので見た目は 3 割ほどしか暗くならなかった（写真で測った・2026-11-13）→ 0.78 で見た目およそ半分
        var dim = SpellEaterUiKit.Img("GuideDim", _canvas.transform, new Color(0f, 0f, 0f, 0.78f));
        SpellEaterUiKit.Stretch(dim.rectTransform);
        dim.rectTransform.SetSiblingIndex(0);   // 窓より奥
        // 説明の板は透かさない（後ろの技の枠・図鑑の通知が透けて、文字に重なって見えた）
        Color boxColor = UiTheme.HudPanel; boxColor.a = 0.97f;
        var box = SpellEaterUiKit.Img("GuideBox", dim.rectTransform, boxColor).rectTransform;
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f); box.pivot = new Vector2(0.5f, 1f);
        box.anchoredPosition = new Vector2(0f, -70f); box.sizeDelta = new Vector2(820f, 250f);   // 照準より下（照準と窓を隠さない）
        SpellEaterUiKit.Border(box, UiTheme.Brass, 2f);
        var head = SpellEaterUiKit.Text("Head", box, "", 28f, UiTheme.BrassLight);
        head.rectTransform.anchorMin = new Vector2(0f, 1f); head.rectTransform.anchorMax = new Vector2(1f, 1f); head.rectTransform.pivot = new Vector2(0.5f, 1f);
        head.rectTransform.anchoredPosition = new Vector2(0f, -16f); head.rectTransform.sizeDelta = new Vector2(-40f, 40f);
        var body = SpellEaterUiKit.Text("Body", box, "", 23f, UiTheme.TextBody, TextAlignmentOptions.TopLeft);
        body.rectTransform.anchorMin = Vector2.zero; body.rectTransform.anchorMax = Vector2.one;
        body.rectTransform.offsetMin = new Vector2(48f, 44f); body.rectTransform.offsetMax = new Vector2(-40f, -66f);
        body.enableWordWrapping = true; body.lineSpacing = 12f;
        var foot = SpellEaterUiKit.Text("Foot", box, "", 18f, UiTheme.TextSub);
        foot.rectTransform.anchorMin = new Vector2(0f, 0f); foot.rectTransform.anchorMax = new Vector2(1f, 0f); foot.rectTransform.pivot = new Vector2(0.5f, 0f);
        foot.rectTransform.anchoredPosition = new Vector2(0f, 12f); foot.rectTransform.sizeDelta = new Vector2(-40f, 28f);
        foot.enableAutoSizing = true; foot.fontSizeMin = 13f; foot.fontSizeMax = 18f;   // 長い文言でも板からはみ出さない
        _guideRoot = dim.rectTransform;
        FillGuideText();
    }

    void FillGuideText()
    {
        if (_guideRoot == null) return;
        bool pad = ActionGlyph.IsPad;
        int n = _cards.Count;
        var box = _guideRoot.Find("GuideBox");
        box.Find("Head").GetComponent<TextMeshProUGUI>().text = GameStrings.T("つぼみが満杯。どれと入れ替える？", "Buds are full. Swap which one?", "Botões cheios. Trocar qual?");
        // 短く（2026-11-18）。押せるキーだけ残す。図鑑の案内と、時間が止まっている説明は外した
        string sep = GameStrings.T("：", ": ", ": ");
        box.Find("Body").GetComponent<TextMeshProUGUI>().text = pad
            ? "<color=#E6C47A>" + GameStrings.T("十字↑↓ で選んで RB", "D-pad ↑↓ then RB", "Direcional ↑↓ e depois RB") + "</color>" + sep + SwapLine + "\n"
              + "<color=#73E673>LB</color>" + sep + GuideFeedLine
            : "<color=#E6C47A>1" + (n > 1 ? GameStrings.T("〜", "–", "–") + n : "") + "</color>" + sep + SwapLine + "\n"
              + "<color=#73E673>G</color>" + sep + GuideFeedLine;
        string closeKey = pad ? "A" : GameStrings.T("Space", "Space", "Espaço");
        box.Find("Foot").GetComponent<TextMeshProUGUI>().text = GameStrings.T("{0} で閉じる（{1} 秒たつと強化に回る）", "{0} to close (feeds the Spell Eater after {1} s)", "{0} para fechar (alimenta o Spell Eater após {1} s)")
            .Replace("{0}", closeKey).Replace("{1}", Mathf.RoundToInt(AutoSeconds).ToString());
    }

    static string SwapLine => GameStrings.T("そのつぼみと入れ替える", "Swap into that bud", "Trocar nesse botão");

    static string GuideFeedLine => GameStrings.T("食べて強化に回す", "Eat it to power up", "Devorar para fortalecer");

    /// <summary>ガイドが出ている間の Update。true を返したら普段の処理（キーで選ぶ）へ進む。</summary>
    bool TickGuide()
    {
        if (!_guideOpen) return true;
        Time.timeScale = 0f;
        _openedAt += Time.unscaledDeltaTime;   // 止まっている間は残り時間も減らさない
        if (Time.unscaledTime - _guideOpenedAt < 0.35f) return false;   // 食べた瞬間に押していたキーで閉じない
        var kb = Keyboard.current; var pad = Gamepad.current;
        bool closeOnly = (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
                         || (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame));
        bool choose = (kb != null && (kb.digit1Key.wasPressedThisFrame || kb.digit2Key.wasPressedThisFrame || kb.digit3Key.wasPressedThisFrame
                                      || kb.digit4Key.wasPressedThisFrame || kb.gKey.wasPressedThisFrame))
                      || (pad != null && (pad.rightShoulder.wasPressedThisFrame || pad.leftShoulder.wasPressedThisFrame));
        if (closeOnly || choose)
        {
            CloseGuide();
            return choose;   // 選ぶキーなら、同じフレームでそのまま選ぶ
        }
        return false;
    }

    void CloseGuide()
    {
        if (!_guideOpen) return;
        _guideOpen = false;
        if (_guideRoot != null) _guideRoot.gameObject.SetActive(false);
        if (_canvas != null) _canvas.sortingOrder = NormalSortingOrder;
        if (_pending != null && !OtherPauseActive) Time.timeScale = SlowScale;
    }

    /// <summary>通しチェック・写真用: 見たかどうかの記録を消す（次の入れ替え UI でまた出る）。</summary>
    public static void DebugForgetGuide()
    {
        var store = typeof(GameplayGuideDirector);
        var f = store.GetField("SeenBeats", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var set = f != null ? f.GetValue(null) as System.Collections.Generic.HashSet<string> : null;
        if (set != null) set.Remove(GuideBeatId);
    }
}
