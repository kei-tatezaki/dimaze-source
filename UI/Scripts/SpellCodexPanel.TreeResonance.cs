using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// スペルイーターの枝の上の段: 共鳴 6 つと頂上「満開」（2026-11-14）。
/// 共鳴は隣り合う 2 本の大輪の間（ひし形）。両方の大輪を咲かせるとポイント 3 で開く。頂上は共鳴 3 つでポイント 5。
/// 目・味覚の茎はまだ無いので、その 2 つの共鳴は「？」で見せるだけ（開けない）。
/// 操作は茎の節と同じ: タップで中身 → もう一度で開く／取ったらダブルクリック（パッドは X）でオン・オフ。
/// 設計: design/スペルイーターの枝_全体図_チート級まで_1113.md
/// </summary>
public sealed partial class SpellCodexPanel
{
    // 11-14 枝分かれ: 共鳴は 2 つの大輪のまん中の上、満開はさらに上。目・味覚の 2 つ（茎がまだ無い）は出さない
    const float ResRise = 100f, SummitRise = 105f, ResSize = 42f, SummitSize = 84f;
    static Vector2 ResPos(int r)
    {
        var res = (SpellEaterTree.Resonance)r;
        float x = (TreeNodePos[(int)SpellEaterTree.ResonanceLeft(res), 3].x + TreeNodePos[(int)SpellEaterTree.ResonanceRight(res), 3].x) * 0.5f;
        return new Vector2(x, TreeCapY + ResRise);
    }
    static Vector2 SummitPos => new Vector2(-35f, TreeCapY + ResRise + SummitRise);

    void BuildResonanceRow(RectTransform field)
    {
        var sumPos = SummitPos;
        for (int r = 0; r < SpellEaterTree.ResonanceCount; r++)
        {
            _spLinks[r] = new System.Collections.Generic.List<Image>();
            var res = (SpellEaterTree.Resonance)r;
            if (!SpellEaterTree.ResonanceExists(res)) continue;
            var rp = ResPos(r);
            _spLinks[r].Add(Line(field, TreeNodePos[(int)SpellEaterTree.ResonanceLeft(res), 3], rp, 60f, ResSize * 0.6f));
            _spLinks[r].Add(Line(field, TreeNodePos[(int)SpellEaterTree.ResonanceRight(res), 3], rp, 60f, ResSize * 0.6f));
        }
        _spLinks[SummitIndex] = new System.Collections.Generic.List<Image>();
        _summitLinkRes.Clear();
        for (int r = 0; r < SpellEaterTree.ResonanceCount; r++)
            if (SpellEaterTree.ResonanceExists((SpellEaterTree.Resonance)r))
            {
                _spLinks[SummitIndex].Add(Line(field, ResPos(r), sumPos, ResSize * 0.6f, SummitSize * 0.5f + 4f));
                _summitLinkRes.Add(r);
            }

        for (int r = 0; r < SpellEaterTree.ResonanceCount; r++)
        {
            var res = (SpellEaterTree.Resonance)r;
            if (!SpellEaterTree.ResonanceExists(res)) continue;
            var n = SpellEaterUiKit.Img("Res" + r, field, Color.white);
            n.raycastTarget = true;
            var nrt = n.rectTransform; nrt.anchorMin = nrt.anchorMax = new Vector2(0.5f, 0f);
            nrt.anchoredPosition = ResPos(r); nrt.sizeDelta = new Vector2(ResSize, ResSize);
            nrt.localRotation = Quaternion.Euler(0f, 0f, 45f);   // ひし形
            AddSpecialButton(n, r);
            var t = Loc(SpellEaterUiKit.Text("Name", field, "", 14f, ResColor), () => SpellEaterTree.ResonanceName(res));
            var tr = t.rectTransform; tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 0f);
            tr.anchoredPosition = ResPos(r) + new Vector2(0f, 38f); tr.sizeDelta = new Vector2(120f, 22f);
            t.raycastTarget = false;
            _spNodes[r] = n; _spText[r] = t;
        }
        // 頂上
        var halo = SpellEaterUiKit.Img("SummitRing", field, new Color(1f, 0.75f, 0.9f, 0.9f), SpellEaterUiKit.Ring);
        var hrt = halo.rectTransform; hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0f);
        hrt.anchoredPosition = sumPos; hrt.sizeDelta = new Vector2(SummitSize + 18f, SummitSize + 18f); halo.raycastTarget = false;
        _summitHalo = halo;
        var s = SpellEaterUiKit.Img("Summit", field, Color.white, SpellEaterUiKit.Circle);
        s.raycastTarget = true;
        var srt = s.rectTransform; srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0f);
        srt.anchoredPosition = sumPos; srt.sizeDelta = new Vector2(SummitSize, SummitSize);
        AddSpecialButton(s, SummitIndex);
        var bud = SpellEaterUiKit.Img("Bud", srt, Color.white, MinimalSkillSwapPrompt.BudSprite());
        SpellEaterUiKit.Stretch(bud.rectTransform, 12f); bud.preserveAspect = true; bud.enabled = bud.sprite != null; bud.raycastTarget = false;
        var st = Loc(SpellEaterUiKit.Text("Name", field, "", 15f, SummitColor, TextAlignmentOptions.MidlineLeft), () => SpecialName(SummitIndex) + CostTag(SpellEaterTree.SummitCost));
        var stt = st.rectTransform; stt.anchorMin = stt.anchorMax = new Vector2(0.5f, 0f); stt.pivot = new Vector2(0f, 0.5f);
        stt.anchoredPosition = sumPos + new Vector2(SummitSize * 0.5f + 16f, 0f); stt.sizeDelta = new Vector2(230f, 22f);
        _spNodes[SummitIndex] = s; _spText[SummitIndex] = st;
        var rl = Loc(SpellEaterUiKit.Text("ResLabel", field, "", 15f, ResColor, TextAlignmentOptions.MidlineLeft), () => GameStrings.T("共鳴", "Resonance", "Ressonância") + CostTag(SpellEaterTree.ResonanceCost));
        var rlt = rl.rectTransform; rlt.anchorMin = rlt.anchorMax = new Vector2(0.5f, 0f); rlt.pivot = new Vector2(0f, 0.5f);
        rlt.anchoredPosition = new Vector2(330f, TreeCapY + ResRise); rlt.sizeDelta = new Vector2(170f, 22f);
        _resLabel = rl;
    }
    Image _summitHalo;
    TextMeshProUGUI _resLabel;
    /// <summary>頂上への線それぞれが、どの共鳴から伸びているか（見えない共鳴への線は消す。11-14 写真で何も無い所へ線が伸びていた）。</summary>
    readonly System.Collections.Generic.List<int> _summitLinkRes = new System.Collections.Generic.List<int>();

    /// <summary>共鳴が見えるか: 両側の大輪のどちらかが次に伸ばせる・取った。満開: 共鳴が 1 つでも見える。</summary>
    static bool SpecialVisible(int i)
    {
        if (i == SummitIndex)
        {
            for (int r = 0; r < SpellEaterTree.ResonanceCount; r++) if (SpellEaterTree.ResonanceExists((SpellEaterTree.Resonance)r) && SpellEaterTree.ResonanceReady((SpellEaterTree.Resonance)r)) return true;
            return SpellEaterTree.ResonanceOwnedCount > 0;
        }
        var res = (SpellEaterTree.Resonance)i;
        if (!SpellEaterTree.ResonanceExists(res)) return false;
        var a = VisOf(SpellEaterTree.ResonanceLeft(res), SpellEaterTree.CapstoneLevel);
        var b = VisOf(SpellEaterTree.ResonanceRight(res), SpellEaterTree.CapstoneLevel);
        return a == NodeVis.Owned || b == NodeVis.Owned;
    }

    void AddSpecialButton(Image n, int idx)
    {
        var btn = n.gameObject.AddComponent<Button>(); btn.targetGraphic = n;
        var nav = btn.navigation; nav.mode = Navigation.Mode.Automatic; btn.navigation = nav;
        btn.onClick.AddListener(() => OnSpecialClick(idx));
        var hover = n.gameObject.AddComponent<TileHover>();
        hover.OnEnter = () => { var m = Mouse.current; if (m != null && m.leftButton.isPressed) return; _treeSp = idx; _treeSelLv = 0; _dirty = true; };
    }

    static Image Line(RectTransform parent, Vector2 a, Vector2 b, float trimA, float trimB) => Line(parent, a, b, trimA, trimB, 4f);

    static Image Line(RectTransform parent, Vector2 a, Vector2 b, float trimA, float trimB, float thickness)
    {
        Vector2 d = b - a; float len = d.magnitude;
        Vector2 u = len > 0.01f ? d / len : Vector2.up;
        a += u * trimA; b -= u * trimB; d = b - a; len = Mathf.Max(1f, d.magnitude);
        var img = SpellEaterUiKit.Img("Link", parent, Color.white);
        img.raycastTarget = false;
        var rt = img.rectTransform; rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = (a + b) * 0.5f; rt.sizeDelta = new Vector2(len, thickness);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        return img;
    }

    static int SpellEaterCodexKinds() => SpellCodex.EatenKinds;

    // ── 状態 ──
    static bool SpecialExists(int i) => i == SummitIndex || SpellEaterTree.ResonanceExists((SpellEaterTree.Resonance)i);
    static bool SpecialOwned(int i) => i == SummitIndex ? SpellEaterTree.SummitOwned : SpellEaterTree.ResonanceOwned((SpellEaterTree.Resonance)i);
    static bool SpecialOn(int i) => i == SummitIndex ? SpellEaterTree.SummitOn : SpellEaterTree.ResonanceOn((SpellEaterTree.Resonance)i);
    static bool SpecialSwitchedOff(int i) => i == SummitIndex ? SpellEaterTree.SummitSwitchedOff : SpellEaterTree.ResonanceSwitchedOff((SpellEaterTree.Resonance)i);
    static bool SpecialReady(int i) => i == SummitIndex ? SpellEaterTree.SummitReady : SpellEaterTree.ResonanceReady((SpellEaterTree.Resonance)i);
    static int SpecialCost(int i) => i == SummitIndex ? SpellEaterTree.SummitCost : SpellEaterTree.ResonanceCost;
    static bool SpecialCanOpen(int i) => i == SummitIndex ? SpellEaterTree.CanOpenSummit : SpellEaterTree.CanOpenResonance((SpellEaterTree.Resonance)i);
    static Color SpecialColor(int i) => i == SummitIndex ? SummitColor : ResColor;
    static string SpecialName(int i) => i == SummitIndex
        ? GameStrings.T("頂上「" + SpellEaterTree.SummitName + "」", "Summit: " + SpellEaterTree.SummitName, "Cume: " + SpellEaterTree.SummitName)
        : GameStrings.T("共鳴「" + SpellEaterTree.ResonanceName((SpellEaterTree.Resonance)i) + "」", "Resonance: " + SpellEaterTree.ResonanceName((SpellEaterTree.Resonance)i), "Ressonância: " + SpellEaterTree.ResonanceName((SpellEaterTree.Resonance)i));
    static string SpecialText(int i) => i == SummitIndex ? SpellEaterTree.SummitText : SpellEaterTree.ResonanceText((SpellEaterTree.Resonance)i);

    void OnSpecialClick(int idx)
    {
        int key = 100 + idx;
        float now = Time.unscaledTime;
        bool dbl = key == _lastClickKey && now - _lastClickAt < DoubleClickSeconds;
        _lastClickKey = key; _lastClickAt = now;
        bool wasSelected = _treeSp == idx;
        _treeSp = idx; _treeSelLv = 0;
        if (SpecialOwned(idx)) { if (dbl) ToggleSpecial(); }
        else if (wasSelected) { OpenSpecial(); _lastClickKey = -1; }
        _dirty = true;
    }

    void ActOnSpecial()
    {
        if (_treeSp < 0) return;
        if (SpecialOwned(_treeSp)) ToggleSpecial(); else OpenSpecial();
    }

    void OpenSpecial()
    {
        int i = _treeSp;
        bool ok = i == SummitIndex ? SpellEaterTree.TryOpenSummit() : SpellEaterTree.TryOpenResonance((SpellEaterTree.Resonance)i);
        if (ok)
        {
            Flash(SpecialName(i) + (i == SummitIndex ? GameStrings.T("が咲いた！", " has bloomed!", " desabrochou!") : GameStrings.T("が開いた！", " opened!", " aberta!")));
            SpellEaterLevelUpFx.PlayLevelUp();
            SpellEaterLevelUpFx.Burst(_spNodes[i].rectTransform, SpecialColor(i), i == SummitIndex ? 28 : 18, i == SummitIndex ? 170f : 120f, 0.85f);
        }
        else if (!SpecialExists(i)) Flash(GameStrings.T("目と味覚の茎がまだ無い", "The Eye and Taste stems don't exist yet", "Os caules do Olho e do Paladar ainda não existem"));
        else if (!SpecialReady(i)) Flash(i == SummitIndex ? GameStrings.T("共鳴を {0} つ開くと咲かせられる", "Open {0} Resonances to make it bloom", "Abra {0} Ressonâncias para fazê-lo desabrochar").Replace("{0}", SpellEaterTree.SummitNeedResonances.ToString()) : GameStrings.T("両側の大輪を先に咲かせる", "Make the Blooms on both sides bloom first", "Faça as Flores dos dois lados desabrocharem antes"));
        else Flash(GameStrings.T("ポイントが足りない（共鳴は {0}・満開は {1}）", "Not enough points (Resonance {0}, Summit {1})", "Pontos insuficientes (Ressonância {0}, Cume {1})").Replace("{0}", SpellEaterTree.ResonanceCost.ToString()).Replace("{1}", SpellEaterTree.SummitCost.ToString()));
        _dirty = true;
    }

    void ToggleSpecial()
    {
        int i = _treeSp;
        if (i < 0 || !SpecialOwned(i)) return;
        if (i == SummitIndex) SpellEaterTree.ToggleSummit(); else SpellEaterTree.ToggleResonance((SpellEaterTree.Resonance)i);
        Flash(SpecialName(i) + (SpecialSwitchedOff(i) ? GameStrings.T("をオフ", ": OFF", ": DESLIGADO") : GameStrings.T("をオン", ": ON", ": LIGADO")));
        _dirty = true;
    }

    // ── 見た目 ──
    void RefreshSpecials()
    {
        var offC = NodeOffFill;
        var dark = NodeFarFill;   // 未解放（まだ開けない）共鳴・満開: 背景に沈まない暗さ
        bool anyRes = false;
        for (int i = 0; i <= SummitIndex; i++)
        {
            if (_spNodes[i] == null) continue;
            bool vis = SpecialVisible(i);
            if (i < SummitIndex && vis) anyRes = true;
            _spNodes[i].gameObject.SetActive(vis);
            if (_spText[i] != null) _spText[i].gameObject.SetActive(vis);
            if (_spLinks[i] != null) foreach (var l in _spLinks[i]) if (l != null) l.gameObject.SetActive(vis);
            if (i == SummitIndex && _summitHalo != null) _summitHalo.gameObject.SetActive(vis);
            if (!vis) continue;
            Color c = SpecialColor(i);
            bool owned = SpecialOwned(i), ready = SpecialReady(i) && SpecialExists(i);
            _spNodes[i].color = !SpecialExists(i) ? NodeFarFill
                : owned ? (SpecialSwitchedOff(i) ? offC : SpecialOn(i) ? c : Color.Lerp(c, offC, 0.55f))   // 取ったが大輪がオフ → くすむ
                : ready ? new Color(c.r * NextFillK, c.g * NextFillK, c.b * NextFillK, 1f) : dark;
            if (i < SummitIndex && _spText[i] != null)
                _spText[i].color = !SpecialExists(i) ? NodeFarText : owned || ready ? c : NodeLockedText;
            if (_spLinks[i] != null)
                foreach (var l in _spLinks[i])
                    if (l != null) l.color = owned && SpecialOn(i) ? new Color(c.r, c.g, c.b, 0.9f) : ready ? new Color(c.r * NextLinkK, c.g * NextLinkK, c.b * NextLinkK, 1f) : LinkMystery;
        }
        var sl = _spLinks[SummitIndex];
        if (sl != null && _spNodes[SummitIndex] != null && _spNodes[SummitIndex].gameObject.activeSelf)
            for (int k = 0; k < sl.Count && k < _summitLinkRes.Count; k++)
                if (sl[k] != null) sl[k].gameObject.SetActive(SpecialVisible(_summitLinkRes[k]));
        if (_resLabel != null) _resLabel.gameObject.SetActive(anyRes);
        if (_capLabel != null)
        {
            _capLabel.gameObject.SetActive(true);   // 大輪は形だけ常に見えるので、札も常に出す（11-18）
        }
    }

    void TickSpecials(float blink)
    {
        for (int i = 0; i <= SummitIndex; i++)
        {
            if (_spNodes[i] == null) continue;
            if (SpecialCanOpen(i))
            {
                Color c = SpecialColor(i);
                _spNodes[i].color = Color.Lerp(new Color(c.r * NextBlinkLo, c.g * NextBlinkLo, c.b * NextBlinkLo, 1f), new Color(c.r * NextBlinkHi, c.g * NextBlinkHi, c.b * NextBlinkHi, 1f), blink);
            }
            _spNodes[i].rectTransform.localScale = Vector3.one * (_treeSp == i ? 1.16f : 1f);
        }
    }

    void RefreshSpecialSide(int pts)
    {
        int i = _treeSp;
        bool exists = SpecialExists(i), owned = SpecialOwned(i), on = SpecialOn(i), ready = SpecialReady(i) && exists;
        int cost = SpecialCost(i);
        string col = ColorUtility.ToHtmlStringRGB(SpecialColor(i));
        _treeSelIcon.enabled = false;
        _treeName.text = "<color=#" + col + ">" + (exists ? SpecialName(i) : GameStrings.T("共鳴「？」", "Resonance: ?", "Ressonância: ?")) + "</color>";
        string need;
        if (i == SummitIndex) need = GameStrings.T("共鳴を {0} つ開く（今 {1}）", "Open {0} Resonances (now {1})", "Abra {0} Ressonâncias (agora {1})").Replace("{0}", SpellEaterTree.SummitNeedResonances.ToString()).Replace("{1}", SpellEaterTree.ResonanceOwnedCount.ToString());
        else
        {
            var r = (SpellEaterTree.Resonance)i;
            need = exists ? GameStrings.T("{0} と {1} の大輪を咲かせる", "Bring the {0} and {1} Blooms to bloom", "Faça desabrochar as Flores de {0} e {1}").Replace("{0}", SpellEaterTree.BranchName(SpellEaterTree.ResonanceLeft(r))).Replace("{1}", SpellEaterTree.BranchName(SpellEaterTree.ResonanceRight(r))) : GameStrings.T("目・味覚の茎が生えたら", "Once the Eye and Taste stems grow", "Quando os caules do Olho e do Paladar crescerem");
        }
        _treeState.text = !exists ? "<color=#9A9A9A>" + GameStrings.T("まだ無い（目・味覚の茎がまだ生えていない）", "Not yet (the Eye and Taste stems haven't grown)", "Ainda não (os caules do Olho e do Paladar não cresceram)") + "</color>"
            : owned ? (on ? "<color=#" + col + ">" + GameStrings.T("開いた・効いている", "Open, active", "Aberta, ativa") + "</color>" : SpecialSwitchedOff(i) ? "<color=#9A9A9A>" + GameStrings.T("開いた・オフ", "Open, off", "Aberta, desligada") + "</color>" : "<color=#9A9A9A>" + GameStrings.T("開いた・つながる大輪がオフ", "Open, a linked Bloom is off", "Aberta, uma Flor ligada está desligada") + "</color>")
            : ready ? "<color=#F2C14E>" + GameStrings.T("開ける", "Ready to open", "Pronta para abrir") + "</color>" : "<color=#9A9A9A>" + GameStrings.T("まだ（", "Locked (", "Bloqueada (") + need + GameStrings.T("）", ")", ")") + "</color>";
        _treeNow.text = GameStrings.T("条件　", "Needs: ", "Requer: ") + need;
        _treeNext.text = GameStrings.T("中身　", "Effect: ", "Efeito: ") + SpecialText(i);
        string act; bool can;
        if (owned) { act = ToggleHint(!SpecialSwitchedOff(i)); can = true; }
        else if (ready && pts >= cost) { act = (ActionGlyph.IsPad ? GameStrings.T("もう一度 A で開く", "Press A again to open", "Pressione A de novo para abrir") : GameStrings.T("もう一度タップで開く", "Click again to open", "Clique de novo para abrir")) + CostTag(cost); can = true; }
        else if (ready) { act = GameStrings.T("ポイントが足りない（{0} いる）", "Not enough points (need {0})", "Pontos insuficientes (precisa de {0})").Replace("{0}", cost.ToString()); can = false; }
        else { act = need; can = false; }
        _treeAction.text = act;
        _treeRaise.interactable = can;
        _treeRaiseLabel.text = owned ? (SpecialSwitchedOff(i) ? TurnOn : TurnOff) : ready ? (pts >= cost ? GameStrings.T("開く", "Open", "Abrir") + CostTag(cost) : NotEnoughPointsShort) : GameStrings.T("まだ開けない", "Can't open yet", "Ainda não pode abrir");
        _treeRaiseLabel.color = can ? UiTheme.TextStrong : UiTheme.TextMuted;
    }
}
