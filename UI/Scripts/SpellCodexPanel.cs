using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 魔法図鑑（2026-11-12 設計 §5）。最小版では、バックパックの「スキル」タブの上に重ねて出す（スキル一覧の代わり）。
/// 2026-11-12 昼 本人「図鑑はアイコン並べよう？ほかのゲームの図鑑を参考にして」→ アイコンの升目にした。
///   参考: ポケモン図鑑（番号つきの升目・まだ会っていないのは影）、Hollow Knight の狩人の日誌（左で選ぶ・右に大きく絵と説明）、
///         Hades のコーデックス（集めた数 n / 全部 を上に出す）
/// 上: 集めた数・今のつぼみ・成長・魔法陣ボーナス。左: アイコンの升目（まだ＝黒い影と「？」／見た＝くすんだ色／食べた＝色つき・食べた回数）。
/// 右: 選んだ魔法の大きなアイコン・番号・名前・属性・説明と「すぐ養分にする」。
/// 記録は SpellCodex（死んでも周回をまたいでも残る）。
/// </summary>
public sealed partial class SpellCodexPanel : MonoBehaviour
{
    static SpellCodexPanel s_instance;
    static readonly HashSet<string> s_newIds = new HashSet<string>();
    bool _wasShown;
    float _nextHostFind;
    SkillPanelUI _host;
    RectTransform _root, _grid;
    TextMeshProUGUI _header, _count, _detailNo, _detailTitle, _detailTag, _detailBody;
    Image _detailIcon, _detailIconBack; TextMeshProUGUI _detailIconQ;
    Button _autoBtn; TextMeshProUGUI _autoLabel;
    readonly List<PlayerSkillDefinition> _skills = new List<PlayerSkillDefinition>();
    readonly List<Tile> _tiles = new List<Tile>();
    PlayerSkillDefinition _selected;
    bool _dirty = true;

    sealed class Tile
    {
        public PlayerSkillDefinition Skill;
        public RectTransform Rt;
        public Image Frame, Icon, Strip, Leaf, Equipped, New;
        public TextMeshProUGUI No, Q, Count, Letter;
        public Outline Select;
    }

    /// <summary>開いた時は食べた魔法を選んでおく。false で前の動き（いつも 1 番）。</summary>
    public static bool OpenOnEatenSpell = true;

    const float TileSize = 132f, TileGap = 14f;
    const int Columns = 7;
    const float TabBandHeight = 112f;   // 上のタブの札の段の高さ
    RectTransform _tabBand;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__SpellCodexPanel");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellCodexPanel>();
        SpellCodex.Changed += () =>
        {
            if (SpellCodex.IsReloading) s_newIds.Clear();   // 前のスロットの「NEW」を持ち越さない
            if (s_instance != null) s_instance._dirty = true;
        };
        // 初めて食べた魔法は、図鑑を開いて見るまで「NEW」の赤い点（ポケモン図鑑・狩人の日誌の「新しい項目」）
        SpellCodex.FirstEaten += id => { s_newIds.Add(id); if (s_instance != null) s_instance._dirty = true; };
        SpellEaterGrowth.Changed += () => { if (s_instance != null) s_instance._dirty = true; };
    }

    void Update()
    {
        if (!SpellEaterMinimalRules.Enabled) { if (_root != null) _root.gameObject.SetActive(false); if (_tabBand != null) _tabBand.gameObject.SetActive(false); return; }
        if (_host == null)
        {
            if (Time.unscaledTime < _nextHostFind) return;   // 見つからない間（タイトルなど）毎フレーム全部を探さない
            _nextHostFind = Time.unscaledTime + 0.5f;
            _host = FindFirstObjectByType<SkillPanelUI>(FindObjectsInactive.Include);
            if (_host == null) return;
        }
        bool show = _host.isActiveAndEnabled && _host.gameObject.activeInHierarchy;
        if (_root == null && show) Build();
        if (_root == null) return;
        if (_root.gameObject.activeSelf != show) { _root.gameObject.SetActive(show); _dirty = true; }
        if (_tabBand != null && _tabBand.gameObject.activeSelf != show) _tabBand.gameObject.SetActive(show);
        // 枝の画面は「スペルイーター」タブを選んでいる間だけ（毎フレーム見る。作った直後の最初のフレームでも合う）
        if (show) { bool wantTree = ItemBoxUI.IsEaterTabShowing; if (_treeOpen != wantTree) SetTreeOpen(wantTree); }
        if (show && !_wasShown)
        {
            // 開いた時に「???（まだ見ていない）」の 1 番を選んでいると、右の大きな欄が空のまま。
            // 食べた魔法（新しく食べた物を優先）を選んだ状態で開く（2026-11-16）
            if (OpenOnEatenSpell && (_selected == null || SpellCodex.EatenCount(_selected.skillId) <= 0))
            {
                PlayerSkillDefinition pick = null;
                foreach (var s in _skills) if (s != null && s_newIds.Contains(s.skillId)) { pick = s; break; }
                if (pick == null) foreach (var s in _skills) if (s != null && SpellCodex.EatenCount(s.skillId) > 0) { pick = s; break; }
                if (pick != null) { _selected = pick; _dirty = true; }
            }
            // 入れ替え待ちの間にバッグを開いた＝見比べたい。新しい魔法を選んだ状態で開く
            var pend = MinimalSkillSwapPrompt.PendingSkill;
            if (pend != null && _skills.Contains(pend)) { _selected = pend; _dirty = true; }
        }
        if (show) _wasShown = true;
        else if (_wasShown) { _wasShown = false; s_newIds.Clear(); }   // 見て閉じたら「NEW」を消す
        if (show && (_dirty || Time.frameCount % 30 == 0)) { _dirty = false; Refresh(); RefreshTree(); }
        if (show) TickTree();
        LateUpdateTreePreview();
        if (show && !_treeOpen) KeepPadFocus();
    }

    static void Top(RectTransform rt, float x, float y, float h, float pivotX = 0f)
    {
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(pivotX, 1f);
        rt.anchoredPosition = new Vector2(x, y); rt.sizeDelta = new Vector2(-60f, h);
    }

    void Build()
    {
        var hostRect = _host.GetComponent<RectTransform>();
        var bg = SpellEaterUiKit.Img("SpellCodex", hostRect, new Color(0.06f, 0.05f, 0.04f, 1f));
        bg.raycastTarget = true;   // 下のスキル一覧を押せないように
        _root = bg.rectTransform; SpellEaterUiKit.Stretch(_root);
        // タブの札（持ち物／スキル／スペルイーター）を隠さない: 図鑑は札の段の下から始め、札の段には暗い帯だけ敷く。
        // 前は図鑑が札の上にかぶさっていて、スキルの画面ではタブが見えなかった（2026-11-18）
        _root.offsetMax = new Vector2(0f, -TabBandHeight);
        var band = SpellEaterUiKit.Img("TabBand", hostRect, new Color(0.06f, 0.05f, 0.04f, 1f));
        band.raycastTarget = true;
        var bandRt = band.rectTransform; bandRt.anchorMin = new Vector2(0f, 1f); bandRt.anchorMax = new Vector2(1f, 1f); bandRt.pivot = new Vector2(0.5f, 1f);
        bandRt.anchoredPosition = Vector2.zero; bandRt.sizeDelta = new Vector2(0f, TabBandHeight);
        bandRt.SetAsLastSibling();
        _tabBand = bandRt;
        _root.SetAsLastSibling();
        // スキル一覧の文字やタブの札が上に透けないよう、図鑑だけ手前に描く
        var cv = _root.gameObject.AddComponent<Canvas>(); cv.overrideSorting = true; cv.sortingOrder = 5;
        _root.gameObject.AddComponent<GraphicRaycaster>();

        // ── 上: 題・集めた数・つぼみ／成長／ボーナス ──
        var title = SpellEaterUiKit.Text("Title", _root, "", 34f, UiTheme.BrassLight, TextAlignmentOptions.Left);
        _titleText = title;
        Top(title.rectTransform, 30f, -16f, 44f);
        _count = SpellEaterUiKit.Text("Count", _root, "", 22f, UiTheme.TextStrong, TextAlignmentOptions.Left);
        Top(_count.rectTransform, 200f, -26f, 30f);
        var tabHint = SpellEaterUiKit.Text("TabHint", _root, "", 18f, UiTheme.TextBody, TextAlignmentOptions.Right);
        _tabHintText = tabHint;
        Top(tabHint.rectTransform, -30f, -24f, 30f, 1f);
        _header = SpellEaterUiKit.Text("Header", _root, "", 20f, UiTheme.TextBody, TextAlignmentOptions.TopLeft);
        _header.enableWordWrapping = true;
        Top(_header.rectTransform, 30f, -66f, 70f);

        // ── 左: アイコンの升目 ──
        var gridBack = SpellEaterUiKit.Img("GridBack", _root, new Color(0f, 0f, 0f, 0.25f)).rectTransform;
        gridBack.anchorMin = new Vector2(0f, 0f); gridBack.anchorMax = new Vector2(0.56f, 1f);
        gridBack.offsetMin = new Vector2(30f, 30f); gridBack.offsetMax = new Vector2(-10f, -150f);
        SpellEaterUiKit.Border(gridBack, UiTheme.BrassDim, 1f);
        _grid = SpellEaterUiKit.Rect("Grid", gridBack);
        SpellEaterUiKit.Stretch(_grid, 18f);
        var grid = _grid.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(TileSize, TileSize); grid.spacing = new Vector2(TileGap, TileGap);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount; grid.constraintCount = Columns;
        grid.childAlignment = TextAnchor.UpperCenter;

        // ── 右: 大きなアイコンと説明 ──
        var detail = SpellEaterUiKit.Img("Detail", _root, UiTheme.HudPanel).rectTransform;
        detail.anchorMin = new Vector2(0.56f, 0f); detail.anchorMax = new Vector2(1f, 1f);
        detail.offsetMin = new Vector2(10f, 30f); detail.offsetMax = new Vector2(-30f, -150f);
        SpellEaterUiKit.Border(detail, UiTheme.BrassDim, 1.5f);

        _detailIconBack = SpellEaterUiKit.Img("IconBack", detail, Color.white, SpellEaterUiKit.Circle);
        var ib = _detailIconBack.rectTransform; ib.anchorMin = ib.anchorMax = new Vector2(0f, 1f); ib.pivot = new Vector2(0f, 1f);
        ib.anchoredPosition = new Vector2(24f, -24f); ib.sizeDelta = new Vector2(170f, 170f);
        var ring = SpellEaterUiKit.Img("Ring", ib, UiTheme.Brass, SpellEaterUiKit.Ring); SpellEaterUiKit.Stretch(ring.rectTransform, -4f);
        _detailIcon = SpellEaterUiKit.Img("Icon", ib, Color.white); SpellEaterUiKit.Stretch(_detailIcon.rectTransform, 26f); _detailIcon.preserveAspect = true;
        _detailIconQ = SpellEaterUiKit.Text("Q", ib, "?", 80f, new Color(1f, 1f, 1f, 0.35f)); SpellEaterUiKit.Stretch(_detailIconQ.rectTransform);

        _detailNo = SpellEaterUiKit.Text("No", detail, "", 20f, UiTheme.TextMuted, TextAlignmentOptions.TopLeft);
        PlaceRightOfIcon(_detailNo.rectTransform, -30f, 26f);
        _detailTitle = SpellEaterUiKit.Text("DTitle", detail, "", 34f, UiTheme.TextStrong, TextAlignmentOptions.TopLeft);
        PlaceRightOfIcon(_detailTitle.rectTransform, -58f, 44f);
        _detailTag = SpellEaterUiKit.Text("Tag", detail, "", 20f, UiTheme.TextBody, TextAlignmentOptions.TopLeft);
        _detailTag.richText = true;
        PlaceRightOfIcon(_detailTag.rectTransform, -108f, 96f);
        _detailTag.enableWordWrapping = true;

        var line = SpellEaterUiKit.Img("Line", detail, UiTheme.BrassDim).rectTransform;
        line.anchorMin = new Vector2(0f, 1f); line.anchorMax = new Vector2(1f, 1f); line.pivot = new Vector2(0.5f, 1f);
        line.anchoredPosition = new Vector2(0f, -216f); line.sizeDelta = new Vector2(-48f, 1.5f);

        _detailBody = SpellEaterUiKit.Text("DBody", detail, "", 21f, UiTheme.TextBody, TextAlignmentOptions.TopLeft);
        _detailBody.enableWordWrapping = true;
        _detailBody.rectTransform.anchorMin = new Vector2(0f, 0f); _detailBody.rectTransform.anchorMax = new Vector2(1f, 1f);
        _detailBody.rectTransform.offsetMin = new Vector2(24f, 84f); _detailBody.rectTransform.offsetMax = new Vector2(-24f, -230f);

        var btnImg = SpellEaterUiKit.Img("AutoFeed", detail, UiTheme.SurfaceLight);
        btnImg.raycastTarget = true;
        btnImg.rectTransform.anchorMin = new Vector2(0f, 0f); btnImg.rectTransform.anchorMax = new Vector2(1f, 0f); btnImg.rectTransform.pivot = new Vector2(0.5f, 0f);
        btnImg.rectTransform.anchoredPosition = new Vector2(0f, 18f); btnImg.rectTransform.sizeDelta = new Vector2(-48f, 50f);
        SpellEaterUiKit.Border(btnImg.rectTransform, UiTheme.Brass, 1.5f);
        _autoBtn = btnImg.gameObject.AddComponent<Button>(); _autoBtn.targetGraphic = btnImg;
        _autoBtn.onClick.AddListener(() => { if (_selected != null && SpellCodex.EatenCount(_selected.skillId) > 0) SpellCodex.SetAutoFeed(_selected.skillId, !SpellCodex.IsAutoFeed(_selected.skillId)); });
        _autoLabel = SpellEaterUiKit.Text("Label", btnImg.rectTransform, "", 22f, UiTheme.TextStrong);
        SpellEaterUiKit.Stretch(_autoLabel.rectTransform);

        // ── 升目を作る ──
        _skills.Clear(); _tiles.Clear();
        var cat = Resources.Load<PlayerSkillDefinitionCatalog>(PlayerSkillDefinitionCatalog.ResourcePath);
        if (cat != null) foreach (var s in cat.skills) if (s != null && s.HasValidId && !_skills.Contains(s)) _skills.Add(s);
        for (int i = 0; i < _skills.Count; i++) _tiles.Add(MakeTile(_skills[i], i));
        if (_skills.Count > 0) _selected = _skills[0];
        BuildTree();   // スペルイーターの枝（SpellCodexPanel.Tree.cs）
    }

    /// <summary>
    /// パッドのとき、選んでいる所を図鑑の升目に置く。下のスキル一覧（隠れている）がフォーカスを取ると、
    /// 十字キーで見えない升を動かすことになり、図鑑が操作できなかった（2026-11-12）。
    /// </summary>
    void KeepPadFocus()
    {
        if (ActionGlyph.IsPad == false || _tiles.Count == 0) return;
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es == null) return;
        var cur = es.currentSelectedGameObject;
        if (cur != null && cur.transform.IsChildOf(_root)) return;
        Tile t = _tiles[0];
        foreach (var x in _tiles) if (x.Skill == _selected) { t = x; break; }
        var btn = t.Frame.GetComponent<Button>();
        if (btn != null) UiEventSystemUtility.FocusSelectable(btn);
    }

    static void PlaceRightOfIcon(RectTransform rt, float y, float h)
    {
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0f, 1f);
        rt.offsetMin = new Vector2(214f, y - h); rt.offsetMax = new Vector2(-24f, y);
    }

    Tile MakeTile(PlayerSkillDefinition s, int index)
    {
        var t = new Tile { Skill = s };
        t.Frame = SpellEaterUiKit.Img("Tile_" + s.skillId, _grid, UiTheme.SurfaceLight);
        t.Frame.raycastTarget = true;
        t.Rt = t.Frame.rectTransform;
        var b = t.Frame.gameObject.AddComponent<Button>(); b.targetGraphic = t.Frame;
        var nav = b.navigation; nav.mode = Navigation.Mode.Automatic; b.navigation = nav;
        b.onClick.AddListener(() => { _selected = s; _dirty = true; });
        // パッド・キーで升目に乗ったら、それを選ぶ（説明がすぐ変わる）。マウスはクリックで選ぶ
        var hover = t.Frame.gameObject.AddComponent<TileHover>(); hover.OnEnter = () => { if (_selected != s) { _selected = s; _dirty = true; } };
        t.Select = t.Frame.gameObject.AddComponent<Outline>(); t.Select.effectColor = UiTheme.BrassLight; t.Select.effectDistance = new Vector2(3f, -3f);

        // 下の属性の帯
        t.Strip = SpellEaterUiKit.Img("Strip", t.Rt, Color.white);
        t.Strip.rectTransform.anchorMin = new Vector2(0f, 0f); t.Strip.rectTransform.anchorMax = new Vector2(1f, 0f); t.Strip.rectTransform.pivot = new Vector2(0.5f, 0f);
        t.Strip.rectTransform.sizeDelta = new Vector2(0f, 5f);
        // アイコン（無い魔法は名前の 1 文字）
        t.Icon = SpellEaterUiKit.Img("Icon", t.Rt, Color.white); SpellEaterUiKit.Stretch(t.Icon.rectTransform, 20f); t.Icon.preserveAspect = true;
        t.Letter = SpellEaterUiKit.Text("Letter", t.Rt, "", 44f, Color.white); SpellEaterUiKit.Stretch(t.Letter.rectTransform, 10f);
        t.Q = SpellEaterUiKit.Text("Q", t.Rt, "?", 40f, new Color(1f, 1f, 1f, 0.3f)); SpellEaterUiKit.Stretch(t.Q.rectTransform);
        // 番号（左上）・NEW（右上の赤い点）・すぐ養分（右下の緑の点）・つぼみに入っている（左下の点）
        t.No = SpellEaterUiKit.Text("No", t.Rt, (index + 1).ToString("00"), 15f, UiTheme.TextMuted, TextAlignmentOptions.TopLeft);
        t.No.rectTransform.anchorMin = Vector2.zero; t.No.rectTransform.anchorMax = Vector2.one; t.No.rectTransform.offsetMin = new Vector2(7f, 0f); t.No.rectTransform.offsetMax = new Vector2(0f, -4f);
        t.Count = SpellEaterUiKit.Text("Count", t.Rt, "", 16f, UiTheme.TextStrong, TextAlignmentOptions.BottomRight);
        t.Count.rectTransform.anchorMin = Vector2.zero; t.Count.rectTransform.anchorMax = Vector2.one; t.Count.rectTransform.offsetMin = new Vector2(0f, 8f); t.Count.rectTransform.offsetMax = new Vector2(-7f, 0f);
        t.Leaf = SpellEaterUiKit.Img("Leaf", t.Rt, new Color(0.45f, 0.9f, 0.45f, 1f), SpellEaterUiKit.Circle);
        t.Leaf.rectTransform.anchorMin = t.Leaf.rectTransform.anchorMax = new Vector2(1f, 0f); t.Leaf.rectTransform.anchoredPosition = new Vector2(-13f, 16f); t.Leaf.rectTransform.sizeDelta = new Vector2(12f, 12f);
        t.New = SpellEaterUiKit.Img("New", t.Rt, new Color(1f, 0.32f, 0.28f, 1f), SpellEaterUiKit.Circle);
        t.New.rectTransform.anchorMin = t.New.rectTransform.anchorMax = new Vector2(1f, 1f); t.New.rectTransform.anchoredPosition = new Vector2(-12f, -12f); t.New.rectTransform.sizeDelta = new Vector2(14f, 14f);
        t.Equipped = SpellEaterUiKit.Img("Equipped", t.Rt, UiTheme.BrassLight, SpellEaterUiKit.Ring);
        t.Equipped.rectTransform.anchorMin = t.Equipped.rectTransform.anchorMax = new Vector2(0f, 0f); t.Equipped.rectTransform.anchoredPosition = new Vector2(14f, 16f); t.Equipped.rectTransform.sizeDelta = new Vector2(16f, 16f);
        return t;
    }

    TextMeshProUGUI _titleText, _tabHintText;   // 言語を替えたあと開き直しても直るよう Refresh で入れる

    /// <summary>作った時に一度だけ入れていた文字（見出し・注記）を、言語を替えても直るよう Refresh で入れ直す。</summary>
    readonly List<KeyValuePair<TextMeshProUGUI, System.Func<string>>> _locLabels = new List<KeyValuePair<TextMeshProUGUI, System.Func<string>>>();

    TextMeshProUGUI Loc(TextMeshProUGUI t, System.Func<string> text)
    {
        _locLabels.Add(new KeyValuePair<TextMeshProUGUI, System.Func<string>>(t, text));
        t.text = text();
        return t;
    }

    /// <summary>「使う敵: ゴロツキ、ウィザード」（見たことがある敵だけ）。</summary>
    static string UsersLine(PlayerSkillDefinition s)
    {
        var users = SpellCodex.UsersOf(s.skillId);
        return users.Count > 0 ? "\n<color=#BAAD9C>" + GameStrings.T("使う敵: ", "Used by: ", "Usado por: ") + string.Join(GameStrings.T("、", ", ", ", "), users) + "</color>" : "";
    }

    static string ElementName(PlayerSkillDefinition s)
    {
        switch (s.element)
        {
            case ElementMask.Fire: return GameStrings.T("火", "Fire", "Fogo");
            case ElementMask.Ice: return GameStrings.T("氷", "Ice", "Gelo");
            case ElementMask.Thunder: return GameStrings.T("雷", "Thunder", "Trovão");
            case ElementMask.Poison: return GameStrings.T("毒", "Poison", "Veneno");
        }
        return GameStrings.T("属性なし", "No element", "Sem elemento");
    }

    /// <summary>「（空き）」。</summary>
    public static string EmptyLabel => GameStrings.T("（空き）", "(empty)", "(vazio)");

    /// <summary>「1 回 N 魔力」。</summary>
    public static string ManaPerUse(PlayerSkillDefinition s) => s == null ? "" : GameStrings.T("1 回 {0} 魔力", "{0} mana per use", "{0} de mana por uso").Replace("{0}", Mathf.RoundToInt(s.ManaUnit).ToString());

    bool InBud(PlayerSkillRegistry reg, PlayerSkillDefinition s)
    {
        if (reg == null) return false;
        for (int i = 0; i < SpellEaterGrowth.Buds; i++) if (reg.GetWheelSkillAt(i) == s) return true;
        return false;
    }

    void Refresh()
    {
        var reg = PlayerSkillRegistry.FindPlayerInstance();

        // 上: 集めた数
        int eatenKinds = 0, seenKinds = 0;
        foreach (var s in _skills) { if (SpellCodex.EatenCount(s.skillId) > 0) eatenKinds++; if (SpellCodex.IsSeen(s.skillId)) seenKinds++; }
        foreach (var kv in _locLabels) if (kv.Key != null) kv.Key.text = kv.Value();
        if (_titleText != null)
        {
            _titleText.text = _treeOpen ? GameStrings.T("スペルイーター", "Spell Eater", "Spell Eater")
                : GameStrings.T("魔法図鑑", "Spell Codex", "Códice de Feitiços");
            // 題が長い言語（ポルトガル語）で数に重なった → 題の幅の右へずらす
            var cr = _count.rectTransform;
            cr.anchoredPosition = new Vector2(Mathf.Max(200f, 30f + _titleText.preferredWidth + 28f), cr.anchoredPosition.y);
        }
        if (_tabHintText != null) _tabHintText.text = "";   // タブの札の両脇にキーの絵があるので、文字の案内は出さない（2026-11-18）
        _count.gameObject.SetActive(!_treeOpen);   // 枝の画面では図鑑の「食べた n / 18」を出さない
        _count.text = GameStrings.T("食べた ", "Eaten ", "Devorados ") + eatenKinds + " / " + _skills.Count + "   <size=18><color=#9A9A9A>" + GameStrings.T("見た ", "Seen ", "Vistos ") + seenKinds + "</color></size>";

        // 上: つぼみ・成長・ボーナス
        var sb = new System.Text.StringBuilder();
        sb.Append(GameStrings.T("つぼみ ", "Buds ", "Botões "));
        for (int i = 0; i < SpellEaterGrowth.Buds; i++)
        {
            var s = reg != null ? reg.GetWheelSkillAt(i) : null;
            sb.Append("<color=#" + ColorUtility.ToHtmlStringRGB(SpellEaterUiKit.SpellColor(s)) + ">●</color>" + (s != null ? SpellEaterUiKit.JpName(s) : EmptyLabel) + "   ");
        }
        sb.Append("\n" + GameStrings.T("スペルイーター Lv ", "Spell Eater Lv ", "Spell Eater Nv ") + SpellEaterTree.EaterLevel + "  ");
        if (SpellEaterGrowth.Maxed) sb.Append(GameStrings.T("（枝は全部伸びた）", "(all branches grown)", "(todos os ramos cresceram)"));
        else sb.Append(GameStrings.T("次のポイントまで 強化 ", "Next point: growth ", "Próximo ponto: crescimento ") + SpellEaterGrowth.Nutrient + " / " + SpellEaterGrowth.NeedForNext);
        if (SpellEaterTree.Points > 0) sb.Append("  <color=#E6C47A>" + GameStrings.T("ポイント ", "Points ", "Pontos ") + SpellEaterTree.Points + "</color>");
        sb.Append(GameStrings.T("    魔法陣ボーナス: ", "    Circle bonus: ", "    Bônus de círculos: "));
        string[] names = { GameStrings.T("雷", "Thunder", "Trovão"), GameStrings.T("火", "Fire", "Fogo"), GameStrings.T("毒", "Poison", "Veneno"), GameStrings.T("氷", "Ice", "Gelo") }; bool anyBonus = false;
        for (int i = 0; i < 4; i++) { int n = SpellEaterGrowth.ElementCircles(i); if (n > 0) { anyBonus = true; sb.Append(names[i] + " +" + Mathf.RoundToInt(Mathf.Min(SpellEaterGrowth.ElementBonusMax, n * SpellEaterGrowth.ElementBonusPerCircle) * 100f) + "%  "); } }
        if (SpellEaterGrowth.ManaCapBonus > 0f) { anyBonus = true; sb.Append(GameStrings.T("魔力上限 +", "Max mana +", "Mana máx. +") + Mathf.RoundToInt(SpellEaterGrowth.ManaCapBonus)); }
        if (!anyBonus) sb.Append(GameStrings.T("なし", "none", "nenhum"));
        _header.text = sb.ToString();

        // 左: 升目
        foreach (var t in _tiles)
        {
            var s = t.Skill;
            int eaten = SpellCodex.EatenCount(s.skillId);
            bool seen = SpellCodex.IsSeen(s.skillId);
            Color col = SpellEaterUiKit.SpellColor(s);
            bool hasIcon = s.icon != null;
            t.Icon.sprite = s.icon;
            t.Icon.enabled = hasIcon && seen;
            // まだ＝何も出さず「？」。見た＝くすんだ影。食べた＝色つき
            t.Icon.color = eaten > 0 ? Color.white : new Color(0.32f, 0.3f, 0.28f, 1f);
            t.Letter.enabled = !hasIcon && seen;
            string nm = SpellEaterUiKit.JpName(s);
            t.Letter.text = string.IsNullOrEmpty(nm) ? "?" : nm.Substring(0, 1);
            t.Letter.color = eaten > 0 ? col : new Color(0.4f, 0.38f, 0.35f, 1f);
            t.Q.enabled = !seen;
            t.Strip.color = eaten > 0 ? col : seen ? new Color(col.r, col.g, col.b, 0.3f) : new Color(1f, 1f, 1f, 0.06f);
            t.Count.text = "";   // 「×5」は持っている数（ストック）に見えるので升目には出さない。食べた回数は右の説明だけ（2026-11-12 本人「なんで×があるん？ストックとかはないのに」）
            t.Leaf.enabled = eaten > 0 && SpellCodex.IsAutoFeed(s.skillId);
            t.New.enabled = s_newIds.Contains(s.skillId);
            t.Equipped.enabled = InBud(reg, s);
            bool sel = s == _selected;
            t.Frame.color = sel ? UiTheme.BrassDeep : eaten > 0 ? UiTheme.SurfaceLight : new Color(0.1f, 0.09f, 0.08f, 1f);
            t.Select.enabled = sel;
            t.No.color = sel ? new Color(1f, 0.95f, 0.82f, 1f) : UiTheme.TextMuted;   // 選んだ升は金の地で番号が沈んで読めなかった
            t.Rt.localScale = Vector3.one * (sel ? 1.06f : 1f);
        }

        // 右: 説明
        if (_selected != null)
        {
            var s = _selected;
            int eaten = SpellCodex.EatenCount(s.skillId);
            bool seen = SpellCodex.IsSeen(s.skillId);
            Color col = SpellEaterUiKit.SpellColor(s);
            int no = _skills.IndexOf(s) + 1;
            _detailNo.text = "No." + no.ToString("00");
            _detailTitle.text = seen ? SpellEaterUiKit.JpName(s) : "???";   // 全角の？は英語の字体に無く切れていた（2026-11-15）
            _detailIconBack.color = seen ? new Color(col.r * 0.35f, col.g * 0.35f, col.b * 0.35f, 1f) : new Color(0.08f, 0.07f, 0.06f, 1f);
            _detailIcon.sprite = s.icon;
            _detailIcon.enabled = seen && s.icon != null;
            _detailIcon.color = eaten > 0 ? Color.white : new Color(0.32f, 0.3f, 0.28f, 1f);
            _detailIconQ.enabled = !seen || s.icon == null;
            _detailIconQ.text = !seen ? "?" : (string.IsNullOrEmpty(SpellEaterUiKit.JpName(s)) ? "?" : SpellEaterUiKit.JpName(s).Substring(0, 1));
            _detailIconQ.color = !seen ? new Color(1f, 1f, 1f, 0.35f) : eaten > 0 ? col : new Color(0.45f, 0.42f, 0.38f, 1f);

            if (eaten > 0)
                _detailTag.text = "<color=#" + ColorUtility.ToHtmlStringRGB(col) + ">● " + ElementName(s) + "</color>    " + ManaPerUse(s)
                    + "\n" + GameStrings.T("食べた回数  ", "Times eaten  ", "Vezes devorado  ") + eaten + (InBud(reg, s) ? "    <color=#E6C47A>" + GameStrings.T("つぼみに入っている", "In a bud", "Num botão") + "</color>" : s == MinimalSkillSwapPrompt.PendingSkill ? "    <color=#E6C47A>" + GameStrings.T("入れ替え待ち（バッグを閉じると選べる）", "Waiting to swap (choose when you close the pack)", "Aguardando troca (escolha ao fechar a mochila)") + "</color>" : "") + UsersLine(s);
            else if (seen) _detailTag.text = "<color=#9A9A9A>" + GameStrings.T("見たことがある", "Seen before", "Já visto") + "</color>" + UsersLine(s);
            else _detailTag.text = "<color=#7D7264>" + GameStrings.T("まだ出会っていない", "Not encountered yet", "Ainda não encontrado") + "</color>";

            if (!seen) _detailBody.text = GameStrings.T("敵が詠唱する魔法陣をスペルイーターで食べると、ここに載る。", "Eat a circle an enemy is casting with the Spell Eater and it appears here.", "Devore com o Spell Eater um círculo que um inimigo está conjurando e ele aparece aqui.");
            else if (eaten <= 0)
            {
                // 誰が使うか分かっていれば、その敵を名指しする（狩人の日誌の「どこで会えるか」）
                var users = SpellCodex.UsersOf(s.skillId);
                _detailBody.text = users.Count > 0
                    ? GameStrings.T("見たことがある魔法。\n{0}が唱える魔法陣を食べると手に入り、説明と使い方がわかる。", "A spell you've seen.\nEat the circle {0} casts to learn it, along with what it does and how to use it.", "Um feitiço que você já viu.\nDevore o círculo que {0} conjura para aprendê-lo, junto com o que ele faz e como usar.").Replace("{0}", users[0])
                    : GameStrings.T("見たことがある魔法。\n魔法陣を食べると、説明と使い方がわかる。", "A spell you've seen.\nEat its circle to learn what it does and how to use it.", "Um feitiço que você já viu.\nDevore o círculo para saber o que ele faz e como usar.");
            }
            else _detailBody.text = SpellEaterUiKit.JpDesc(s);

            bool canToggle = eaten > 0;
            _autoBtn.interactable = canToggle;
            bool on = SpellCodex.IsAutoFeed(s.skillId);
            string autoName = GameStrings.T("すぐスペルイーター強化に回す：", "Always feed to the Spell Eater: ", "Sempre alimentar o Spell Eater: ");
            _autoLabel.text = !canToggle ? GameStrings.T("（食べると設定できる）", "(eat it to set this)", "(devore para configurar)") : on ? "<color=#73E673>●</color> " + autoName + "ON" : autoName + "OFF";
            _autoLabel.color = canToggle ? UiTheme.TextStrong : UiTheme.TextMuted;
        }
    }

    /// <summary>
    /// パッド・キーで升目が選ばれたときに知らせる。
    /// マウスが乗っただけでは選ばない（クリックで選ぶ）: 前は乗っただけで右の説明が変わり、
    /// 左で選んだ魔法の「すぐ強化」を押しに右へ動かす途中で、通った升目に切り替わって押せなかった（本人 11-13 16:22）。
    /// </summary>
    sealed class TileHover : MonoBehaviour, UnityEngine.EventSystems.ISelectHandler
    {
        public System.Action OnEnter;
        public void OnSelect(UnityEngine.EventSystems.BaseEventData e) => OnEnter?.Invoke();
    }
}
