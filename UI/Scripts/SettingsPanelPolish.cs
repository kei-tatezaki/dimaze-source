using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 設定画面の見た目の底上げ（2026-11-14 本人「設定画面のクオリティが低いから上げておいて」）。
/// プレハブ（Main Canvas の SettingsPanel）は触らず、開いた時に実行時で整える。
///
/// <list type="bullet">
/// <item>画面いっぱいだった枠を中央の 1400×900 に（行が横に間延びして、右半分が空いていた）</item>
/// <item>上に題「設定」。閉じるボタンをタブの列から右上へ（タブの 1 つに見えていた）</item>
/// <item>選んでいるタブに金の下線。タブの幅は字の長さに合わせる（英語・ポルトガル語で詰まらないように）</item>
/// <item>つまみを長く（420→560）、数字をつまみのすぐ右に。見出しを金色の明朝に</item>
/// <item>下に操作の案内（パッド: LB/RB でタブ・B で閉じる）。暗幕を濃く（後ろの HUD が透けて読めていた）</item>
/// </list>
/// 戻す: <see cref="Enabled"/> = false（次に開いた時から前の見た目）。
/// </summary>
[DisallowMultipleComponent]
public sealed partial class SettingsPanelPolish : MonoBehaviour
{
    public static bool Enabled = true;

    const float DialogMaxW = 1400f, DialogMaxH = 900f;
    const float HeaderH = 92f, TabBarH = 56f, FooterH = 56f;

    static readonly string[] PanelNames = { "GeneralPanel", "AudioPanel", "KeyMousePanel", "ControllerPanel", "VideoPanel", "PlayPanel" };
    static readonly string[] TabNames = { "GeneralTabButton", "AudioButton", "KeyMouseTabButton", "ControllerTabButton", "VideoTabButton", "PlayTabButton" };

    RectTransform _dialog, _tabBar, _divider, _content, _close;
    TextMeshProUGUI _title, _titleOrnament, _footer;
    readonly List<Button> _tabs = new List<Button>();
    readonly Dictionary<Button, Image> _bars = new Dictionary<Button, Image>();
    readonly Dictionary<string, Transform> _panels = new Dictionary<string, Transform>();
    bool _built;
    readonly List<Button> _segButtons = new List<Button>();
    float _segScanAt;
    readonly Dictionary<Button, KeyValuePair<string, float>> _tabWidth = new Dictionary<Button, KeyValuePair<string, float>>();

    // ── 付ける（プレハブを触らないので、場面が読まれたら探して付ける）──
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AttachAll();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => AttachAll();

    public static void AttachAll()
    {
        foreach (var p in FindObjectsByType<SettingsMenuPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (p != null && p.GetComponent<SettingsPanelPolish>() == null)
                p.gameObject.AddComponent<SettingsPanelPolish>();
    }

    /// <summary>SettingsMenuPanel.OnEnable から呼ぶ（場面の読み込みで付け損ねても、開く時に必ず付く）。</summary>
    public static void EnsureOn(SettingsMenuPanel panel)
    {
        if (panel != null && Enabled && panel.GetComponent<SettingsPanelPolish>() == null)
            panel.gameObject.AddComponent<SettingsPanelPolish>();
    }

    // 設定を開いている間は HUD（顔・体力・道具の列・地図・目標・所持金）を消す。暗幕の上で明るく残っていた（2026-11-14 体験版の点検）
    static readonly string[] HudNames = { "PlayerPanel", "DungeonRunHudPanel", "QuestTrackerHud", "PlayerItemHotbarHud", "ComboFlowHud", "PlayerWalletGoldHud", "QuestCenterBanner", "ManaOverlay" };
    readonly List<KeyValuePair<CanvasGroup, float>> _hiddenHud = new List<KeyValuePair<CanvasGroup, float>>();

    void HideHud()
    {
        _hiddenHud.Clear();
        var parent = transform.parent;
        if (parent == null) return;
        foreach (var n in HudNames)
        {
            var t = parent.Find(n);
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            // ?? は Unity の「中身の無い物」を null と見なさない（エディタで ManaOverlay に CanvasGroup が無い時に例外が出ていた 2026-11-15）
            var cg = t.GetComponent<CanvasGroup>();
            if (cg == null) cg = t.gameObject.AddComponent<CanvasGroup>();
            _hiddenHud.Add(new KeyValuePair<CanvasGroup, float>(cg, cg.alpha));
            cg.alpha = 0f;
        }
    }

    void RestoreHud()
    {
        foreach (var kv in _hiddenHud) if (kv.Key != null && kv.Key.alpha == 0f) kv.Key.alpha = kv.Value;
        _hiddenHud.Clear();
    }

    void OnDisable()
    {
        RestoreHud();
        // 確認を出したまま閉じた → 閉じられた＝見えているので「このまま」（前は数えが止まり、次に開いた瞬間に戻っていた）
        if (_confirm != null && _confirm.gameObject.activeSelf) EndConfirm(true);
    }

    void OnEnable()
    {
        if (!Enabled) return;
        if (!_built) Build();
        Relayout();
        transform.SetAsLastSibling();   // 財布の表示（後ろの兄弟）が上に乗っていた
        HideHud();
    }

    void Build()
    {
        _dialog = transform.Find("SettingsDialog") as RectTransform;
        if (_dialog == null) return;
        _tabBar = _dialog.Find("TabBar") as RectTransform;
        _divider = _dialog.Find("TabDivider") as RectTransform;
        _content = _dialog.Find("ContentFrame") as RectTransform;
        if (_tabBar == null || _content == null) return;

        var closeT = _tabBar.Find("CloseButton") ?? _tabBar.Find("BackButton");
        if (closeT != null)
        {
            closeT.SetParent(_dialog, false);
            _close = closeT as RectTransform;
        }
        else _close = (_dialog.Find("CloseButton") ?? _dialog.Find("BackButton")) as RectTransform;

        foreach (Transform c in _tabBar)
        {
            var b = c.GetComponent<Button>();
            if (b == null) continue;
            _tabs.Add(b);
            AddBar(b);
        }
        var hl = _tabBar.GetComponent<HorizontalLayoutGroup>();
        if (hl != null) { hl.spacing = 6f; hl.padding = new RectOffset(28, 28, 0, 0); hl.childAlignment = TextAnchor.MiddleLeft; }

        _title = MakeText("PolishTitle", _dialog, UiTheme.FontHeading, 40f, UiTheme.BrassLight, TextAlignmentOptions.MidlineLeft);
        Place(_title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(56f, -HeaderH * 0.5f - 6f), new Vector2(420f, 56f));
        _titleOrnament = MakeText("PolishTitleOrnament", _dialog, UiTheme.FontNumeric, 16f, UiTheme.BrassDim, TextAlignmentOptions.MidlineLeft);
        _titleOrnament.characterSpacing = 12f;
        Place(_titleOrnament.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(150f, -HeaderH * 0.5f - 2f), new Vector2(300f, 30f));

        _footer = MakeText("PolishFooter", _dialog, UiTheme.FontBody, 18f, UiTheme.TextSub, TextAlignmentOptions.MidlineLeft);
        var fr = _footer.rectTransform;
        fr.anchorMin = new Vector2(0f, 0f); fr.anchorMax = new Vector2(1f, 0f); fr.pivot = new Vector2(0.5f, 0f);
        fr.offsetMin = new Vector2(56f, 14f); fr.offsetMax = new Vector2(-56f, 14f + FooterH - 20f);
        var line = new GameObject("PolishFooterLine", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        line.transform.SetParent(_dialog, false); line.raycastTarget = false; line.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.45f);
        var lr = line.rectTransform; lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 0f); lr.pivot = new Vector2(0.5f, 0f);
        lr.offsetMin = new Vector2(48f, FooterH); lr.offsetMax = new Vector2(-48f, FooterH + 1f);

        foreach (var n in PanelNames) { var p = _content.Find(n); if (p != null) _panels[n] = p; }

        // つまみを長く・数字をすぐ右に／見出しを金の明朝に（1 回だけ）
        foreach (var s in _content.GetComponentsInChildren<Slider>(true))
        {
            var le = s.GetComponent<LayoutElement>();
            if (le != null && le.preferredWidth > 0f && le.preferredWidth < 560f) le.preferredWidth = 560f;
            var val = s.transform.parent != null ? s.transform.parent.Find("ValueLabel") : null;
            var vle = val != null ? val.GetComponent<LayoutElement>() : null;
            if (vle != null) vle.preferredWidth = 160f;
            var vt = val != null ? val.GetComponent<TMP_Text>() : null;
            if (vt != null) { vt.fontSize = 22f; vt.color = UiTheme.BrassLight; }
        }
        foreach (var t in _content.GetComponentsInChildren<TMP_Text>(true))
        {
            if (!t.name.StartsWith("SectionHeader")) continue;
            t.font = UiTheme.FontHeading; t.fontSize = 26f; t.color = UiTheme.Brass;
            var under = new GameObject("PolishUnderline", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            under.transform.SetParent(t.transform, false); under.raycastTarget = false; under.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.55f);
            var ur = under.rectTransform; ur.anchorMin = new Vector2(0f, 0f); ur.anchorMax = new Vector2(1f, 0f); ur.pivot = new Vector2(0.5f, 0f);
            ur.offsetMin = new Vector2(0f, 6f); ur.offsetMax = new Vector2(0f, 7f);
        }

        BuildExtras();   // 足した行・画面タブ・説明欄・確認（SettingsPanelPolish.Rows.cs）

        var dim = GetComponent<Image>();
        // 暗幕の絵（Background）は真ん中が抜けていて、後ろの HUD・部屋が明るいまま見えていた → 絵を外して一色にする
        if (dim != null) { dim.sprite = null; dim.color = new Color(0.02f, 0.015f, 0.01f, 0.82f); }
        _built = true;
    }

    void AddBar(Button b)
    {
        var bar = new GameObject("ActiveBar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        bar.transform.SetParent(b.transform, false);
        bar.raycastTarget = false;
        bar.color = UiTheme.Brass;
        var br = bar.rectTransform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
        br.pivot = new Vector2(0.5f, 0f);
        br.anchoredPosition = new Vector2(0f, 2f);
        br.sizeDelta = new Vector2(80f, 3f);
        _bars[b] = bar;
    }

    void Relayout()
    {
        if (!_built) return;
        var parent = _dialog.parent as RectTransform;
        float pw = parent != null ? parent.rect.width : 1920f, ph = parent != null ? parent.rect.height : 1080f;
        _dialog.anchorMin = _dialog.anchorMax = new Vector2(0.5f, 0.5f);
        _dialog.pivot = new Vector2(0.5f, 0.5f);
        _dialog.anchoredPosition = Vector2.zero;
        _dialog.sizeDelta = new Vector2(Mathf.Min(DialogMaxW, pw - 96f), Mathf.Min(DialogMaxH, ph - 64f));

        _tabBar.anchorMin = new Vector2(0f, 1f); _tabBar.anchorMax = new Vector2(1f, 1f); _tabBar.pivot = new Vector2(0.5f, 1f);
        _tabBar.offsetMin = new Vector2(20f, -HeaderH - TabBarH); _tabBar.offsetMax = new Vector2(-20f, -HeaderH);
        if (_divider != null)
        {
            _divider.anchorMin = new Vector2(0f, 1f); _divider.anchorMax = new Vector2(1f, 1f); _divider.pivot = new Vector2(0.5f, 1f);
            _divider.offsetMin = new Vector2(48f, -HeaderH - TabBarH - 2f); _divider.offsetMax = new Vector2(-48f, -HeaderH - TabBarH);
        }
        _content.anchorMin = Vector2.zero; _content.anchorMax = Vector2.one; _content.pivot = new Vector2(0.5f, 0.5f);
        _content.offsetMin = new Vector2(0f, FooterH + 4f); _content.offsetMax = new Vector2(0f, -HeaderH - TabBarH - 10f);
        if (_close != null)
        {
            _close.anchorMin = _close.anchorMax = new Vector2(1f, 1f); _close.pivot = new Vector2(1f, 0.5f);
            _close.anchoredPosition = new Vector2(-40f, -HeaderH * 0.5f - 4f); _close.sizeDelta = new Vector2(160f, 48f);
            var ci = _close.GetComponent<Image>();
            if (ci != null) ci.color = UiTheme.WithAlpha(UiTheme.SurfaceLight, 0.55f);
        }
    }

    void LateUpdate()
    {
        if (!_built || !Enabled) return;
        int active = -1;
        for (int i = 0; i < PanelNames.Length; i++)
            if (_panels.TryGetValue(PanelNames[i], out var p) && p != null && p.gameObject.activeSelf) { active = i; break; }

        // 選ぶボタン（言語・操作など）: ボタンの色の仕組みを切ったあとも、前の暗い色掛けが残っていて、選んだ金が茶色・選んでいない方が真っ黒に見えていた
        // （毎フレーム全部を探すと重いので、選ぶボタンの一覧は 0.5 秒ごとに取り直す。言語のボタンは開いた後で足されるため）
        if (Time.unscaledTime >= _segScanAt)
        {
            _segScanAt = Time.unscaledTime + 0.5f;
            _segButtons.Clear();
            foreach (var g in _content.GetComponentsInChildren<HorizontalLayoutGroup>(false))
                if (g.name == "SegmentGroup")
                    foreach (Transform c in g.transform) { var sb = c.GetComponent<Button>(); if (sb != null) _segButtons.Add(sb); }
        }
        foreach (var sb in _segButtons)
        {
            if (sb == null || sb.transition != Selectable.Transition.None || sb.targetGraphic == null) continue;
            if (sb.targetGraphic.canvasRenderer.GetColor() != Color.white) sb.targetGraphic.canvasRenderer.SetColor(Color.white);
        }

        foreach (var b in _tabs)
        {
            if (b == null) continue;
            var label = b.GetComponentInChildren<TMP_Text>(true);
            bool on = active >= 0 && b.name == TabNames[active];
            // 幅は字が変わった時だけ測る（言語の切り替え）
            string txt = label != null ? label.text : "";
            if (!_tabWidth.TryGetValue(b, out var tw) || tw.Key != txt)
            {
                if (label != null) label.fontSize = 24f;   // 表示する大きさで測る（小さい字のまま測って「Mouse/Keyboard」が札からはみ出した 2026-11-15）
                tw = new KeyValuePair<string, float>(txt, label != null ? label.GetPreferredValues(txt).x : 120f);
                _tabWidth[b] = tw;
                var le = b.GetComponent<LayoutElement>();
                if (le != null) le.preferredWidth = Mathf.Max(132f, tw.Value + 52f);
            }
            float w = tw.Value;
            if (label != null)
            {
                label.color = on ? UiTheme.BrassLight : Hovered(b) ? UiTheme.TextStrong : UiTheme.TextMuted;
                label.fontSize = 24f;
            }
            if (_bars.TryGetValue(b, out var bar) && bar != null)
            {
                bar.enabled = on;
                bar.rectTransform.sizeDelta = new Vector2(w + 16f, 3f);
            }
        }

        _title.text = GameStrings.T("設定", "Settings", "Configurações");
        // 日本語のときだけ英語の飾り文字を添える（層の名前と同じ作法）
        _titleOrnament.text = GameStrings.IsLatin ? "" : "SETTINGS";
        _titleOrnament.rectTransform.anchoredPosition = new Vector2(56f + _title.preferredWidth + 22f, _titleOrnament.rectTransform.anchoredPosition.y);
        _footer.text = ActionGlyph.IsPad
            ? GameStrings.T("<color=#F0D6A4>LB / RB</color>  タブ　　<color=#F0D6A4>B</color>  閉じる", "<color=#F0D6A4>LB / RB</color>  Tabs     <color=#F0D6A4>B</color>  Close", "<color=#F0D6A4>LB / RB</color>  Abas     <color=#F0D6A4>B</color>  Fechar")
            : GameStrings.T("<color=#F0D6A4>Q / E</color>  タブ　　<color=#F0D6A4>Esc</color>  閉じる", "<color=#F0D6A4>Q / E</color>  Tabs     <color=#F0D6A4>Esc</color>  Close", "<color=#F0D6A4>Q / E</color>  Abas     <color=#F0D6A4>Esc</color>  Fechar");
        TickExtras();
    }

    /// <summary>マウスが乗っている・パッドで選んでいる（上書きで元の色替えが消えるので、ここで出す）。</summary>
    static bool Hovered(Button b)
    {
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && es.currentSelectedGameObject == b.gameObject && UiInputMode.IsSelectionMode) return true;
        var m = UnityEngine.InputSystem.Mouse.current;
        if (m == null) return false;
        var canvas = b.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)b.transform, m.position.ReadValue(), cam);
    }

    static TextMeshProUGUI MakeText(string name, Transform parent, TMP_FontAsset font, float size, Color c, TextAlignmentOptions align)
    {
        var t = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        t.transform.SetParent(parent, false);
        if (font != null) t.font = font;
        t.fontSize = size; t.color = c; t.alignment = align; t.raycastTarget = false;
        t.enableWordWrapping = false;
        return t;
    }

    static void Place(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
    }
}
