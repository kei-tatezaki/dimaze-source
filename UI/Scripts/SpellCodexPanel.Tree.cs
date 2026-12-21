using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// スペルイーターの枝の画面（2026-11-13・<see cref="SpellEaterTree"/>）。バックパックの「スペルイーター」タブを開いている間だけ、魔法図鑑の代わりに出る（<see cref="ItemBoxUI.IsEaterTabShowing"/> を見て切り替える）。
///
/// <para>
/// 本人 13:22「最初から上げるべきものが分かってた方がやりやすい」→ 全部の枝と、上げると何が変わるかを最初から見せる。
/// 真ん中にスペルイーターのつぼみ（右下の丸と同じ絵と緑の輪）。上下左右に 4 本の枝（長さ・吸い込み・つぼみ・生え直し）、各 3 段。
/// 開いた段は枝の色で光る。次に開ける段は、ポイントがあれば点滅する。
/// </para>
/// <para>
/// 11-13 夜（本人 16:58・17:12）: 右は「今の姿」＝手から外れたスペルイーターを撮った絵（<see cref="SpellEaterTreePreview"/>）と 4 つの数字。
/// 節をタップすると右の下に中身。<b>もう一度タップで解放</b>。取った節は<b>ダブルクリックでオン・オフ</b>（段ごとにばらばら・ポイントは戻らない）。
/// 次に伸ばせる「長さ」「吸い込み」を選んでいる間は、絵が「今」と「解放すると」を交互に見せる。パッドは A＝タップ、X＝オン・オフ。
/// </para>
/// <para>
/// 11-14: 5 本目の茎「胃袋」（図鑑で 5 種類食べると生える）、大輪の上に共鳴の段（隣の大輪 2 つで開く・ポイント 3）、
/// いちばん上に頂上「満開」（共鳴 3 つ・ポイント 5）。目・味覚の茎はまだ無いので、その 2 つの共鳴は「？」で見せるだけ。
/// </para>
/// </summary>
public sealed partial class SpellCodexPanel
{
    RectTransform _treeRoot;
    bool _treeOpen;
    Image _treeRing;
    TextMeshProUGUI _treeLevel, _treeName, _treeNow, _treeNext, _treePoints, _treeRaiseLabel, _treeState, _treeAction, _treeHint, _treePreviewTag;
    RawImage _treePreviewImg;
    SpellEaterTreePreview _preview;
    readonly TextMeshProUGUI[] _chipText = new TextMeshProUGUI[SpellEaterTree.BranchCount];
    readonly Image[] _chipIcon = new Image[SpellEaterTree.BranchCount];
    int _treeSelLv;                 // 選んだ段（1〜3）。0 = 何も選んでいない（右は今の姿だけ）
    int _lastClickKey = -1; float _lastClickAt = -9f;
    string _treeFlash; float _treeFlashAt = -9f;
    const float DoubleClickSeconds = 0.35f;
    Button _treeRaise;
    readonly Image[,] _nodes = new Image[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];
    readonly TextMeshProUGUI[,] _nodeText = new TextMeshProUGUI[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];
    readonly Image[,] _links = new Image[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];
    SpellEaterTree.Branch _treeSel = SpellEaterTree.Branch.Reach;
    readonly Image[,] _nodeIcon = new Image[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];
    readonly Image[,] _nodeRim = new Image[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];   // 「？」・その先の節の縁
    Image _treeSelIcon;
    // 共鳴（0〜5）と頂上（6）。_treeSp >= 0 の間はそれを選んでいる（_treeSelLv は 0）
    const int SummitIndex = SpellEaterTree.ResonanceCount;
    int _treeSp = -1;
    readonly Image[] _spNodes = new Image[SpellEaterTree.ResonanceCount + 1];
    readonly TextMeshProUGUI[] _spText = new TextMeshProUGUI[SpellEaterTree.ResonanceCount + 1];
    readonly System.Collections.Generic.List<Image>[] _spLinks = new System.Collections.Generic.List<Image>[SpellEaterTree.ResonanceCount + 1];
    TextMeshProUGUI _stomachLock;
    RectTransform _treeField, _guideBubble;
    TextMeshProUGUI _guideText, _capLabel;
    readonly TextMeshProUGUI[,] _nodeQ = new TextMeshProUGUI[SpellEaterTree.BranchCount, SpellEaterTree.NodesPerBranch];
    readonly Image[] _capHalo = new Image[SpellEaterTree.BranchCount];
    int _guideB = -1, _guideLv;
    readonly System.Collections.Generic.HashSet<Image> _guideLinks = new System.Collections.Generic.HashSet<Image>();

    // ── 枝分かれの木の形（2026-11-14）。左から 胃袋・生え直し・長さ（真ん中の幹）・吸い込み・つぼみ。大輪は同じ高さに並ぶ ──
    static readonly Vector2 TreeRootPos = new Vector2(-40f, 82f);
    const float TreeCapY = 495f;
    static readonly Vector2[,] TreeNodePos =
    {
        { new Vector2(-40f, 175f),  new Vector2(-50f, 262f),  new Vector2(-45f, 372f),  new Vector2(-40f, TreeCapY) },   // 長さ（幹）
        { new Vector2(100f, 238f),  new Vector2(150f, 312f),  new Vector2(168f, 398f),  new Vector2(170f, TreeCapY) },   // 吸い込み（長さ 1 から）
        { new Vector2(258f, 292f),  new Vector2(330f, 348f),  new Vector2(372f, 412f),  new Vector2(382f, TreeCapY) },   // つぼみ（吸い込み 1 から）
        { new Vector2(-188f, 302f), new Vector2(-215f, 364f), new Vector2(-228f, 425f), new Vector2(-230f, TreeCapY) },  // 生え直し（長さ 2 から）
        { new Vector2(-330f, 345f), new Vector2(-395f, 390f), new Vector2(-432f, 440f), new Vector2(-442f, TreeCapY) },  // 胃袋（生え直し 1 から）
    };
    static Vector2 ParentPoint(SpellEaterTree.Branch b) => SpellEaterTree.HasParent(b) ? TreeNodePos[(int)SpellEaterTree.ParentBranch(b), SpellEaterTree.ParentLevel(b) - 1] : TreeRootPos;

    enum NodeVis { Hidden, Mystery, Next, Owned }
    /// <summary>節の見え方: 取った／次に伸ばせる（手前が取れている）／「？」（手前が次に伸ばせる）／隠す。</summary>
    static NodeVis VisOf(SpellEaterTree.Branch b, int lv)
    {
        int have = SpellEaterTree.Level(b);
        if (lv <= have) return NodeVis.Owned;
        if (lv == have + 1 && (have > 0 || SpellEaterTree.PrereqMet(b))) return NodeVis.Next;
        if (lv == have + 2 && (have > 0 || SpellEaterTree.PrereqMet(b))) return NodeVis.Mystery;
        if (lv == 1 && SpellEaterTree.HasParent(b) && VisOf(SpellEaterTree.ParentBranch(b), SpellEaterTree.ParentLevel(b)) == NodeVis.Next) return NodeVis.Mystery;
        return NodeVis.Hidden;
    }
    static readonly Color ResColor = new Color(1f, 0.86f, 0.55f, 1f);     // 共鳴: 明るい金
    static readonly Color SummitColor = new Color(1f, 0.7f, 0.9f, 1f);    // 満開: 桃色

    // ── 枝の画面の見え方の色（2026-11-18 暗くて先が見えない対策。数字を直すならここ）。背景は (0.05, 0.04, 0.035) ──
    static readonly Color NodeMysteryFill = new Color(0.30f, 0.27f, 0.25f, 1f);   // 「？」の節の丸（枝の色を 25% 混ぜる）
    static readonly Color NodeMysteryRim = new Color(0.62f, 0.56f, 0.48f, 1f);    // 「？」の節の縁
    static readonly Color NodeMysteryText = new Color(0.92f, 0.86f, 0.74f, 1f);   // 「？」の字
    static readonly Color LinkMystery = new Color(0.38f, 0.34f, 0.30f, 1f);       // 「？」へつながる線
    static readonly Color NodeFarFill = new Color(0.20f, 0.18f, 0.17f, 1f);       // その先（形だけ見える節）の丸
    static readonly Color NodeFarRim = new Color(0.40f, 0.36f, 0.32f, 1f);        // その先の縁
    static readonly Color NodeFarText = new Color(0.60f, 0.56f, 0.50f, 1f);       // その先の「？」の字
    static readonly Color LinkFar = new Color(0.28f, 0.25f, 0.23f, 1f);           // その先へつながる線
    static readonly Color CapHaloFar = new Color(0.40f, 0.36f, 0.32f, 0.8f);      // その先の大輪の外の輪（金は取れる所だけ）
    static readonly Color NodeOffFill = new Color(0.34f, 0.31f, 0.29f, 1f);       // 取ったがオフの節の丸
    static readonly Color NodeLockedText = new Color(0.62f, 0.58f, 0.52f, 1f);    // 胃袋が生えていない節の字
    static readonly Color NodeLockedIcon = new Color(0.50f, 0.46f, 0.42f, 1f);    // 同じくアイコン
    const float NextFillK = 0.55f;                                                // 次に伸ばせる節の丸: 枝の色の何割
    const float NextLinkK = 0.5f;                                                 // 次に伸ばせる節への線: 枝の色の何割
    const float NextBlinkLo = 0.45f, NextBlinkHi = 1.0f;                          // ポイントが足りる時の点滅（暗い側・明るい側）

    // 枝のアイコン（本人 16:22「アイコンを生成した方が良くない？字より視覚的に分かった方がいい」）。
    // Resources/SpellEaterTreeIcons の白い絵（長さ＝手のひらから伸びるつぼみ・吸い込み＝渦・つぼみ＝3 つのつぼみ・生え直し＝芽と回る矢印）を枝の色に塗って使う
    static readonly string[] BranchIconName = { "tree_reach", "tree_suction", "tree_buds", "tree_regrow", "tree_stomach" };
    static readonly Sprite[] s_branchIcons = new Sprite[SpellEaterTree.BranchCount];
    public static Sprite BranchIcon(SpellEaterTree.Branch b)
    {
        int i = (int)b;
        if (s_branchIcons[i] != null) return s_branchIcons[i];
        var tex = Resources.Load<Texture2D>("SpellEaterTreeIcons/" + BranchIconName[i]);
        if (tex == null) return null;
        s_branchIcons[i] = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        return s_branchIcons[i];
    }

    static readonly Vector2[] BranchDir = { new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(0f, -1f) };   // 長さ←・吸い込み↑・つぼみ→・生え直し↓
    static readonly Color[] BranchColor =
    {
        new Color(1f, 0.62f, 0.3f, 1f),    // 長さ: 橙
        new Color(0.45f, 0.85f, 1f, 1f),   // 吸い込み: 水色（吸える物の色）
        new Color(0.85f, 0.55f, 1f, 1f),   // つぼみ: 紫（スペルイーターの色）
        new Color(0.5f, 0.95f, 0.5f, 1f),  // 生え直し: 緑
        new Color(1f, 0.5f, 0.58f, 1f),    // 胃袋: 赤み（2026-11-14）
    };

    public static bool IsTreeOpen => s_instance != null && s_instance._treeOpen && s_instance._root != null && s_instance._root.gameObject.activeInHierarchy;

    /// <summary>チュートリアル用: 図鑑（スキルタブの中身）が出ているか。</summary>
    public static bool IsShownForTutorial => s_instance != null && s_instance._root != null && s_instance._root.gameObject.activeInHierarchy;

    /// <summary>チュートリアル用: 枝の画面が開いているか。</summary>
    public static bool IsTreeOpenForTutorial => IsTreeOpen;

    /// <summary>チュートリアル用: 枝の画面全体の矩形（おすすめの節が無い時の代わり）。開いていなければ null。</summary>
    public static RectTransform TreeAreaRectForTutorial => IsTreeOpen && s_instance._treeRoot != null ? s_instance._treeRoot : null;

    /// <summary>チュートリアル用: 今おすすめの節（「ここを伸ばす」の吹き出しが指す節）の矩形。無ければ null。</summary>
    public static RectTransform TreeRecommendedNodeRectForTutorial
    {
        get
        {
            var s = s_instance;
            if (s == null || !s._treeOpen || s._guideB < 0 || s._guideLv < 1 || s._guideLv > SpellEaterTree.NodesPerBranch) return null;
            Image n = s._nodes[s._guideB, s._guideLv - 1];
            return n != null && n.gameObject.activeInHierarchy ? n.rectTransform : null;
        }
    }

    /// <summary>図鑑の上に枝の画面を作る（図鑑を作った直後に 1 回）。</summary>
    void BuildTree()
    {
        var bg = SpellEaterUiKit.Img("SpellEaterTree", _root, new Color(0.05f, 0.04f, 0.035f, 1f));
        bg.raycastTarget = true;
        _treeRoot = bg.rectTransform;
        _treeRoot.anchorMin = Vector2.zero; _treeRoot.anchorMax = Vector2.one;
        _treeRoot.offsetMin = new Vector2(30f, 30f); _treeRoot.offsetMax = new Vector2(-30f, -150f);
        SpellEaterUiKit.Border(_treeRoot, UiTheme.BrassDim, 1f);

        // ── 左: 枝分かれの木（2026-11-14 本人「だんだん枝分かれするスキルツリーにして、これから開放するんだよって道しるべをしてあげたい」）──
        // 根元から 長さ 1 が伸び、そこから枝が分かれていく（親子は SpellEaterTree.ParentBranch）。開いた節の 1 つ先は形と名前、2 つ先は「？」、その先は隠す。
        // 次に伸ばすおすすめの節へ、根元から金の線（道しるべ）と吹き出し
        var field = SpellEaterUiKit.Rect("Field", _treeRoot);
        field.anchorMin = new Vector2(0f, 0f); field.anchorMax = new Vector2(0.6f, 1f); field.offsetMin = Vector2.zero; field.offsetMax = Vector2.zero;
        _treeField = field;
        const float core = 110f, node = 52f, cap = 70f;
        // 線（節より先に作って後ろに置く）
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
            for (int lv = 0; lv < SpellEaterTree.NodesPerBranch; lv++)
            {
                Vector2 from = lv == 0 ? ParentPoint((SpellEaterTree.Branch)b) : TreeNodePos[b, lv - 1];
                Vector2 to = TreeNodePos[b, lv];
                float trimA = lv == 0 && !SpellEaterTree.HasParent((SpellEaterTree.Branch)b) ? core * 0.5f : (lv == 0 ? node * 0.5f : node * 0.5f);
                float trimB = lv == SpellEaterTree.NodesPerBranch - 1 ? cap * 0.5f : node * 0.5f;
                _links[b, lv] = Line(field, from, to, trimA, trimB, 7f);
            }
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
        {
            var br = (SpellEaterTree.Branch)b;
            bool leftSide = TreeNodePos[b, 0].x < TreeRootPos.x - 60f;   // 左に伸びる枝は値を左に書く
            for (int lv = 0; lv < SpellEaterTree.NodesPerBranch; lv++)
            {
                bool isCap = lv == SpellEaterTree.NodesPerBranch - 1;
                float size = isCap ? cap : node;
                Vector2 pos = TreeNodePos[b, lv];
                if (isCap)
                {
                    // 大輪は金の輪で囲む（ポイント 2）
                    var halo = SpellEaterUiKit.Img("CapRing" + b, field, new Color(0.95f, 0.78f, 0.35f, 0.9f), SpellEaterUiKit.Ring);
                    var hrt = halo.rectTransform; hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0f);
                    hrt.anchoredPosition = pos; hrt.sizeDelta = new Vector2(size + 16f, size + 16f);
                    halo.raycastTarget = false;
                    _capHalo[b] = halo;
                }
                var n = SpellEaterUiKit.Img("Node" + b + lv, field, Color.white, SpellEaterUiKit.Circle);
                n.raycastTarget = true;
                var nrt = n.rectTransform; nrt.anchorMin = nrt.anchorMax = new Vector2(0.5f, 0f);
                nrt.anchoredPosition = pos; nrt.sizeDelta = new Vector2(size, size);
                var btn = n.gameObject.AddComponent<Button>(); btn.targetGraphic = n;
                var nav = btn.navigation; nav.mode = Navigation.Mode.Automatic; btn.navigation = nav;
                int lvNode = lv + 1;
                btn.onClick.AddListener(() => OnNodeClick(br, lvNode));
                // パッドの十字で動いた時は選ぶだけ（マウスのクリックでも選ばれるが、その時はクリックの方で扱う）
                var hover = n.gameObject.AddComponent<TileHover>();
                hover.OnEnter = () => { var m = Mouse.current; if (m != null && m.leftButton.isPressed) return; _treeSel = br; _treeSelLv = lvNode; _treeSp = -1; _dirty = true; };
                // 縁（「？」・その先の節だけ RefreshTree で出す。アイコンや字の後ろ）
                var rim = SpellEaterUiKit.Img("Rim", nrt, NodeMysteryRim, SpellEaterUiKit.Ring);
                SpellEaterUiKit.Stretch(rim.rectTransform, -1f); rim.raycastTarget = false; rim.enabled = false;
                var ic = SpellEaterUiKit.Img("Icon", nrt, Color.white, BranchIcon(br));
                SpellEaterUiKit.Stretch(ic.rectTransform, isCap ? 11f : 8f); ic.preserveAspect = true; ic.enabled = ic.sprite != null;
                var q = SpellEaterUiKit.Text("Q", nrt, "?", isCap ? 30f : 26f, NodeMysteryText);
                q.fontStyle = FontStyles.Bold;
                SpellEaterUiKit.Stretch(q.rectTransform); q.raycastTarget = false;
                // 値は節の横に（左へ伸びる枝は左、ほかは右）。大輪の名前は節の上
                var t = SpellEaterUiKit.Text("V", nrt, "", 15f, Color.white, isCap ? TextAlignmentOptions.Bottom : leftSide ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                var tr = t.rectTransform;
                if (isCap) { tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 1f); tr.pivot = new Vector2(0.5f, 0f); tr.anchoredPosition = new Vector2(0f, 10f); tr.sizeDelta = new Vector2(96f, 22f); }
                else if (leftSide) { tr.anchorMin = tr.anchorMax = new Vector2(0f, 0.5f); tr.pivot = new Vector2(1f, 0.5f); tr.anchoredPosition = new Vector2(-6f, 0f); tr.sizeDelta = new Vector2(70f, 22f); }
                else { tr.anchorMin = tr.anchorMax = new Vector2(1f, 0.5f); tr.pivot = new Vector2(0f, 0.5f); tr.anchoredPosition = new Vector2(6f, 0f); tr.sizeDelta = new Vector2(70f, 22f); }
                t.enableAutoSizing = true; t.fontSizeMin = 11f; t.fontSizeMax = 15f;
                _nodes[b, lv] = n; _nodeText[b, lv] = t; _nodeIcon[b, lv] = ic; _nodeQ[b, lv] = q; _nodeRim[b, lv] = rim;
            }
            if (br == SpellEaterTree.Branch.Stomach)
            {
                // 生え直しまで伸びたが図鑑が足りない間: 「図鑑 n/5 種類で生える」
                _stomachLock = SpellEaterUiKit.Text("StomachLock", field, "", 13f, UiTheme.TextMuted);
                var slr = _stomachLock.rectTransform; slr.anchorMin = slr.anchorMax = new Vector2(0.5f, 0f);
                slr.anchoredPosition = TreeNodePos[b, 0] + new Vector2(-50f, -40f); slr.sizeDelta = new Vector2(170f, 20f);   // 右へ寄せると生え直しの「4秒」と重なった（11-14）
            }
        }
        BuildResonanceRow(field);
        // 根元: つぼみと緑の輪
        Vector2 corePos = TreeRootPos;
        var track = SpellEaterUiKit.Img("CoreTrack", field, new Color(0f, 0f, 0f, 0.6f), SpellEaterUiKit.ThickRing);
        Bottom(track.rectTransform, corePos, core);
        _treeRing = SpellEaterUiKit.Img("CoreRing", field, new Color(0.45f, 0.95f, 0.45f, 1f), SpellEaterUiKit.ThickRing);
        _treeRing.type = Image.Type.Filled; _treeRing.fillMethod = Image.FillMethod.Radial360; _treeRing.fillOrigin = (int)Image.Origin360.Top;
        Bottom(_treeRing.rectTransform, corePos, core);
        Bottom(SpellEaterUiKit.Img("CoreDisc", field, new Color(0.16f, 0.07f, 0.26f, 1f), SpellEaterUiKit.Circle).rectTransform, corePos, core * 0.74f);
        var bud = SpellEaterUiKit.Img("CoreBud", field, Color.white, MinimalSkillSwapPrompt.BudSprite());
        bud.preserveAspect = true; bud.enabled = bud.sprite != null;
        Bottom(bud.rectTransform, corePos, core * 0.95f);
        var rootLbl = Loc(SpellEaterUiKit.Text("RootLabel", field, "", 14f, UiTheme.TextMuted), () => GameStrings.T("根元", "Root", "Raiz"));
        var rlr = rootLbl.rectTransform; rlr.anchorMin = rlr.anchorMax = new Vector2(0.5f, 0f); rlr.anchoredPosition = corePos + new Vector2(0f, -core * 0.5f - 12f); rlr.sizeDelta = new Vector2(100f, 20f);
        var capLbl = Loc(SpellEaterUiKit.Text("CapLabel", field, "", 15f, new Color(0.95f, 0.78f, 0.35f, 1f), TextAlignmentOptions.MidlineLeft), () => GameStrings.T("大輪", "Bloom", "Flor") + CostTag(SpellEaterTree.CapstoneCost));
        var clr = capLbl.rectTransform; clr.anchorMin = clr.anchorMax = new Vector2(0.5f, 0f); clr.pivot = new Vector2(0f, 0.5f); clr.anchoredPosition = new Vector2(432f, TreeCapY - 44f);   // つぼみの大輪の右下（真横だと大輪に触れていた） clr.sizeDelta = new Vector2(130f, 22f);
        _capLabel = capLbl;
        // 道しるべの吹き出し（おすすめの節の横）
        var gb = SpellEaterUiKit.Img("GuideBubble", field, new Color(0.13f, 0.1f, 0.06f, 0.96f));
        _guideBubble = gb.rectTransform; _guideBubble.anchorMin = _guideBubble.anchorMax = new Vector2(0.5f, 0f);
        _guideBubble.sizeDelta = new Vector2(170f, 50f); gb.raycastTarget = false;
        SpellEaterUiKit.Border(_guideBubble, new Color(0.95f, 0.76f, 0.3f, 1f), 1.5f);
        _guideText = SpellEaterUiKit.Text("Text", _guideBubble, "", 14f, new Color(1f, 0.92f, 0.7f, 1f));
        SpellEaterUiKit.Stretch(_guideText.rectTransform, 6f); _guideText.enableAutoSizing = true; _guideText.fontSizeMin = 10f; _guideText.fontSizeMax = 14f;

        // ── 右: 今の姿（手から外れたスペルイーター）と、選んだ節の中身 ──
        var side = SpellEaterUiKit.Img("Side", _treeRoot, UiTheme.HudPanel).rectTransform;
        side.anchorMin = new Vector2(0.6f, 0f); side.anchorMax = new Vector2(1f, 1f); side.offsetMin = new Vector2(10f, 20f); side.offsetMax = new Vector2(-20f, -20f);
        SpellEaterUiKit.Border(side, UiTheme.BrassDim, 1.5f);
        _treeLevel = SideText(side, "Level", -14f, 56f, 22f, UiTheme.TextBody);
        // 今の姿の絵
        var pic = SpellEaterUiKit.Rect("Preview", side);
        pic.anchorMin = new Vector2(0f, 1f); pic.anchorMax = new Vector2(1f, 1f); pic.pivot = new Vector2(0.5f, 1f);
        pic.offsetMin = new Vector2(20f, -76f - 300f); pic.offsetMax = new Vector2(-20f, -76f);
        SpellEaterUiKit.Border(pic, UiTheme.BrassDim, 1f);
        if (_preview == null) _preview = SpellEaterTreePreview.Create();
        var rawGo = new GameObject("Image", typeof(RectTransform), typeof(RawImage));
        rawGo.transform.SetParent(pic, false);
        _treePreviewImg = rawGo.GetComponent<RawImage>();
        _treePreviewImg.texture = _preview.Texture; _treePreviewImg.raycastTarget = false;
        SpellEaterUiKit.Stretch(_treePreviewImg.rectTransform, 2f);
        _treePreviewTag = SpellEaterUiKit.Text("Tag", pic, "", 20f, UiTheme.TextStrong, TextAlignmentOptions.TopLeft);
        var tgr = _treePreviewTag.rectTransform; tgr.anchorMin = new Vector2(0f, 1f); tgr.anchorMax = new Vector2(1f, 1f); tgr.pivot = new Vector2(0f, 1f);
        tgr.offsetMin = new Vector2(14f, -40f); tgr.offsetMax = new Vector2(-14f, -10f);
        var note = Loc(SpellEaterUiKit.Text("Note", pic, "", 14f, UiTheme.TextMuted, TextAlignmentOptions.BottomRight), () => GameStrings.T("水色の輪 = 吸い込める範囲　目盛り = 1m", "Blue ring = suction  ·  tick = 1 m", "Azul = sucção  ·  marca = 1 m"));
        var nr = note.rectTransform; nr.anchorMin = new Vector2(0f, 0f); nr.anchorMax = new Vector2(1f, 0f); nr.pivot = new Vector2(1f, 0f);
        nr.offsetMin = new Vector2(14f, 8f); nr.offsetMax = new Vector2(-14f, 30f);
        // 4 つの数字（今効いている値）
        var chips = SpellEaterUiKit.Rect("Chips", side);
        chips.anchorMin = new Vector2(0f, 1f); chips.anchorMax = new Vector2(1f, 1f); chips.pivot = new Vector2(0.5f, 1f);
        chips.offsetMin = new Vector2(20f, -384f - 50f); chips.offsetMax = new Vector2(-20f, -384f);
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
        {
            var cell = SpellEaterUiKit.Img("Chip" + b, chips, new Color(0.11f, 0.1f, 0.09f, 1f)).rectTransform;
            float nb = SpellEaterTree.BranchCount;
            cell.anchorMin = new Vector2(b / nb, 0f); cell.anchorMax = new Vector2((b + 1) / nb, 1f);
            cell.offsetMin = new Vector2(b == 0 ? 0f : 3f, 0f); cell.offsetMax = new Vector2(b == SpellEaterTree.BranchCount - 1 ? 0f : -3f, 0f);
            var ic = SpellEaterUiKit.Img("Icon", cell, BranchColor[b], BranchIcon((SpellEaterTree.Branch)b));
            ic.preserveAspect = true; ic.enabled = ic.sprite != null;
            var icr = ic.rectTransform; icr.anchorMin = icr.anchorMax = new Vector2(0f, 0.5f); icr.pivot = new Vector2(0f, 0.5f);
            icr.anchoredPosition = new Vector2(5f, 0f); icr.sizeDelta = new Vector2(28f, 28f);
            var tx = SpellEaterUiKit.Text("V", cell, "", 18f, UiTheme.TextStrong, TextAlignmentOptions.MidlineLeft);
            var txr = tx.rectTransform; txr.anchorMin = Vector2.zero; txr.anchorMax = Vector2.one; txr.offsetMin = new Vector2(36f, 2f); txr.offsetMax = new Vector2(-3f, -2f);
            tx.enableAutoSizing = true; tx.fontSizeMin = 12f; tx.fontSizeMax = 18f;
            _chipIcon[b] = ic; _chipText[b] = tx;
        }
        // 選んだ節の中身
        _treeName = SideText(side, "Name", -448f, 44f, 32f, UiTheme.TextStrong);
        _treeName.rectTransform.offsetMin += new Vector2(56f, 0f);
        _treeSelIcon = SpellEaterUiKit.Img("SelIcon", side, Color.white);
        var sir = _treeSelIcon.rectTransform; sir.anchorMin = sir.anchorMax = new Vector2(0f, 1f); sir.pivot = new Vector2(0f, 1f);
        sir.anchoredPosition = new Vector2(24f, -444f); sir.sizeDelta = new Vector2(48f, 48f); _treeSelIcon.preserveAspect = true;
        _treeState = SideText(side, "State", -496f, 30f, 20f, UiTheme.TextBody);
        _treeNow = SideText(side, "Now", -528f, 32f, 22f, UiTheme.TextBody);
        _treeNext = SideText(side, "Next", -562f, 58f, 20f, new Color(0.75f, 1f, 0.75f, 1f));   // 大輪の説明は 2 行になる
        _treeAction = SideText(side, "Action", -624f, 30f, 19f, UiTheme.BrassLight);
        _treeHint = SideText(side, "Hint", -448f, 160f, 21f, UiTheme.TextMuted);
        _treePoints = SideText(side, "Points", -14f, 30f, 22f, UiTheme.BrassLight);
        _treePoints.alignment = TextAlignmentOptions.TopRight;
        var rb = SpellEaterUiKit.Img("Raise", side, UiTheme.SurfaceLight);
        rb.raycastTarget = true;
        var rrt = rb.rectTransform; rrt.anchorMin = new Vector2(0f, 0f); rrt.anchorMax = new Vector2(1f, 0f); rrt.pivot = new Vector2(0.5f, 0f);
        rrt.anchoredPosition = new Vector2(0f, 18f); rrt.sizeDelta = new Vector2(-48f, 52f);
        SpellEaterUiKit.Border(rrt, UiTheme.Brass, 2f);
        _treeRaise = rb.gameObject.AddComponent<Button>(); _treeRaise.targetGraphic = rb;
        _treeRaise.onClick.AddListener(ActOnSelected);
        _treeRaiseLabel = SpellEaterUiKit.Text("Label", rrt, "", 22f, UiTheme.TextStrong);
        SpellEaterUiKit.Stretch(_treeRaiseLabel.rectTransform);

        _treeRoot.gameObject.SetActive(false);
    }

    static void Center(RectTransform rt, float size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(size, size);
    }

    static TextMeshProUGUI SideText(RectTransform side, string name, float y, float h, float size, Color c)
    {
        var t = SpellEaterUiKit.Text(name, side, "", size, c, TextAlignmentOptions.TopLeft);
        var rt = t.rectTransform; rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0f, 1f);
        rt.offsetMin = new Vector2(28f, y - h); rt.offsetMax = new Vector2(-24f, y);
        t.enableWordWrapping = true;
        return t;
    }

    static void Bottom(RectTransform rt, Vector2 pos, float size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(size, size);
    }

    void SetTreeOpen(bool open)
    {
        _treeOpen = open;
        if (_treeRoot != null) _treeRoot.gameObject.SetActive(open);
        if (!open) { _treeSelLv = 0; _treeSp = -1; }   // 開き直したら、また今の姿だけから
        _dirty = true;
    }

    void LateUpdateTreePreview()
    {
        if (_preview == null) return;
        bool vis = _treeOpen && _treeRoot != null && _treeRoot.gameObject.activeInHierarchy;
        _preview.Visible = vis;
        if (!vis) return;
        if (_treePreviewImg != null && _treePreviewImg.texture != _preview.Texture) _treePreviewImg.texture = _preview.Texture;   // 入れ物を作り直した時
        int reach = SpellEaterTree.EffectiveLevel(SpellEaterTree.Branch.Reach);
        int suck = SpellEaterTree.EffectiveLevel(SpellEaterTree.Branch.Suction);
        string tag = GameStrings.T("今の姿", "Now", "Agora");
        // 次に伸ばせる「長さ」「吸い込み」を選んでいる間は、今 ⇄ 解放すると を交互に見せる（本人 12:23「伸びる範囲を点滅させる」）
        bool showNext = false;
        int mouths = 0;   // 0 = 今のまま
        if (_treeSelLv > 0 && _treeSelLv <= SpellEaterTree.MaxLevelPerBranch && _treeSelLv == SpellEaterTree.Level(_treeSel) + 1
            && (_treeSel == SpellEaterTree.Branch.Reach || _treeSel == SpellEaterTree.Branch.Suction || _treeSel == SpellEaterTree.Branch.Buds))
        {
            showNext = Mathf.FloorToInt(Time.unscaledTime / 0.9f) % 2 == 1;
            if (_treeSel == SpellEaterTree.Branch.Buds)
            {
                // つぼみ: 解放すると口が 1 つ増える（本人 21:36「蕾が増えるごとに開く口が増える」）
                if (showNext) mouths = Mathf.Min(SpellEaterTree.MouthCount + 1, SpellEaterTree.MouthAngles.Length);
            }
            else
            {
                int nextEff = (_treeSel == SpellEaterTree.Branch.Reach ? reach : suck) + 1;
                if (showNext) { if (_treeSel == SpellEaterTree.Branch.Reach) reach = nextEff; else suck = nextEff; }
            }
            tag = showNext ? "<color=#F2C14E>" + GameStrings.T("解放すると", "After unlock", "Após liberar") + "</color>" : GameStrings.T("今の姿", "Now", "Agora") + "  <size=15><color=#9A9A9A>⇄ " + GameStrings.T("解放すると", "After unlock", "Após liberar") + "</color></size>";
        }
        _preview.ReachLevel = reach; _preview.SuctionLevel = suck; _preview.MouthCount = mouths;
        _preview.SuctionGhost = showNext && _treeSel == SpellEaterTree.Branch.Suction;
        if (_treePreviewTag != null) _treePreviewTag.text = tag;
    }

    /// <summary>節をタップ: 選ぶ（中身が出る）→ 同じ節をもう一度で解放。取った節はダブルクリックでオン・オフ。</summary>
    void OnNodeClick(SpellEaterTree.Branch b, int lv)
    {
        int key = (int)b * 10 + lv;
        float now = Time.unscaledTime;
        bool dbl = key == _lastClickKey && now - _lastClickAt < DoubleClickSeconds;
        _lastClickKey = key; _lastClickAt = now;
        bool wasSelected = _treeSel == b && _treeSelLv == lv && _treeSp < 0;
        _treeSel = b; _treeSelLv = lv; _treeSp = -1;
        int have = SpellEaterTree.Level(b);
        if (lv <= have) { if (dbl) ToggleSelected(); }
        else if (lv == have + 1 && wasSelected) { RaiseSelected(); _lastClickKey = -1; }   // 解放した直後の 3 回目のクリックでオフにならないように
        _dirty = true;
    }

    /// <summary>右下の札・パッドの A（札にいる時）: 選んだ節に合った操作。</summary>
    void ActOnSelected()
    {
        if (_treeSp >= 0) { ActOnSpecial(); return; }
        if (_treeSelLv <= 0) return;
        int have = SpellEaterTree.Level(_treeSel);
        if (_treeSelLv <= have) ToggleSelected();
        else if (_treeSelLv == have + 1) RaiseSelected();
    }

    void RaiseSelected()
    {
        if (_treeSelLv != SpellEaterTree.Level(_treeSel) + 1) return;
        // 形だけ見えている先の枝（手前の枝がまだ）は伸ばせない。理由を出す
        if (SpellEaterTree.BranchUnlocked(_treeSel) && !SpellEaterTree.BranchReachable(_treeSel))
        {
            Flash(GameStrings.T("先に {0} を伸ばす", "Grow {0} first", "Faça {0} crescer antes").Replace("{0}", SpellEaterTree.BranchName(SpellEaterTree.ParentBranch(_treeSel))));
            _dirty = true;
            return;
        }
        if (SpellEaterTree.TryRaise(_treeSel))
        {
            _raisePopAt = Time.unscaledTime; _raisePopBranch = (int)_treeSel; _raisePopLevel = _treeSelLv - 1;
            Flash(_treeSelLv == SpellEaterTree.CapstoneLevel ? SpellEaterTree.BloomLabel(SpellEaterTree.CapstoneName(_treeSel)) + GameStrings.T("が咲いた！", " has bloomed!", " desabrochou!") : TierLabel(_treeSel, _treeSelLv) + GameStrings.T("を解放！", " unlocked!", " liberado!"));
            SpellEaterLevelUpFx.PlayRaise(_treeSel);
            SpellEaterLevelUpFx.Burst(_nodes[(int)_treeSel, _treeSelLv - 1].rectTransform, BranchColor[(int)_treeSel], 16, 110f, 0.75f);
        }
        else Flash(!SpellEaterTree.BranchUnlocked(_treeSel) ? GameStrings.T("胃袋はまだ生えていない ― ", "The Stomach hasn't grown yet — ", "O Estômago ainda não cresceu — ") + SpellEaterTree.StomachGrowHint()
            : SpellEaterTree.Points < SpellEaterTree.NextCost(_treeSel) ? NotEnoughPoints : GameStrings.T("これ以上は伸びない", "It can't grow any further", "Não pode crescer mais"));
        _dirty = true;
    }

    void ToggleSelected()
    {
        if (_treeSelLv <= 0 || _treeSelLv > SpellEaterTree.Level(_treeSel)) return;
        // つぼみを減らすと魔法が入っている所が消える → 入っている間はオフにさせない
        if (_treeSel == SpellEaterTree.Branch.Buds && _treeSelLv <= SpellEaterTree.MaxLevelPerBranch && SpellEaterTree.IsOn(_treeSel, _treeSelLv))
        {
            var reg = PlayerSkillRegistry.FindPlayerInstance();
            int after = SpellEaterTree.BudsByLevel[Mathf.Max(0, SpellEaterTree.EffectiveLevel(_treeSel) - 1)];
            if (reg != null && after < SpellEaterGrowth.Buds && reg.GetWheelSkillAt(SpellEaterGrowth.Buds - 1) != null)
            {
                Flash(GameStrings.T("いちばん後ろのつぼみに魔法が入っているのでオフにできない", "Can't turn this off: the last bud holds a spell", "Não dá para desligar: o último botão guarda um feitiço"));
                _dirty = true;
                return;
            }
        }
        SpellEaterTree.ToggleNode(_treeSel, _treeSelLv);
        Flash(TierLabel(_treeSel, _treeSelLv) + (SpellEaterTree.IsOn(_treeSel, _treeSelLv) ? GameStrings.T("をオン", ": ON", ": LIGADO") : GameStrings.T("をオフ", ": OFF", ": DESLIGADO")));
        _dirty = true;
    }

    void Flash(string msg) { _treeFlash = msg; _treeFlashAt = Time.unscaledTime; }

    /// <summary>通しチェック・写真用。branch を渡すと、その枝の次の段（無ければ最後の段）を選ぶ。</summary>
    public static void DebugSetTreeOpen(bool open, int branch = -1)
    {
        if (s_instance == null) return;
        var box = ItemBoxUI.instance;
        bool viaTab = box != null && ItemBoxUI.IsInventoryOpen;
        if (viaTab)
        {
            if (open) box.ShowEaterTab(); else box.ShowSkillTab();   // 枝はタブで開く（Update の見張りも合わせるが、すぐ見えるようここでも）
        }
        s_instance.SetTreeOpen(viaTab ? ItemBoxUI.IsEaterTabShowing : open);   // バックパックが閉じている時は従来どおり直接切り替え（次の Update で見張りが戻す）
        if (branch >= 0)
        {
            var b = (SpellEaterTree.Branch)branch;
            s_instance._treeSel = b; s_instance._treeSelLv = Mathf.Min(SpellEaterTree.Level(b) + 1, SpellEaterTree.NodesPerBranch);
        }
    }
    /// <summary>通しチェック用: 節をクリックしたのと同じ。</summary>
    public static void DebugClickNode(int branch, int lv) { if (s_instance != null) s_instance.OnNodeClick((SpellEaterTree.Branch)branch, lv); }
    public static void DebugClearSelection() { if (s_instance != null) { s_instance._treeSelLv = 0; s_instance._treeSp = -1; s_instance._dirty = true; } }
    /// <summary>通しチェック用: 共鳴（0〜5）・頂上（6）をクリックしたのと同じ。</summary>
    public static void DebugClickSpecial(int idx) { if (s_instance != null) s_instance.OnSpecialClick(idx); }
    public static int DebugSelectedLevel => s_instance != null ? s_instance._treeSelLv : -1;

    float _raisePopAt = -1f; int _raisePopBranch = -1, _raisePopLevel = -1;

    /// <summary>毎フレーム（図鑑が出ている間）。パッドの X でオン・オフ・点滅。</summary>
    void TickTree()
    {
        if (_treeRoot == null) return;
        var pad = Gamepad.current;
        if (_treeOpen && pad != null && pad.buttonWest.wasPressedThisFrame && _treeSp < 0 && _treeSelLv > 0 && _treeSelLv <= SpellEaterTree.Level(_treeSel)) ToggleSelected();
        if (_treeOpen && pad != null && pad.buttonWest.wasPressedThisFrame && _treeSp >= 0 && SpecialOwned(_treeSp)) ToggleSpecial();
        float blink = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 0.9f);
        if (!_treeOpen) return;

        // 次に開ける段の点滅・開いた瞬間のパッと
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
        {
            int have = SpellEaterTree.Level((SpellEaterTree.Branch)b);
            if (SpellEaterTree.CanRaise((SpellEaterTree.Branch)b))
            {
                var n = _nodes[b, have];
                Color c = BranchColor[b];
                n.color = Color.Lerp(new Color(c.r * NextBlinkLo, c.g * NextBlinkLo, c.b * NextBlinkLo, 1f), new Color(c.r * NextBlinkHi, c.g * NextBlinkHi, c.b * NextBlinkHi, 1f), blink);
            }
            for (int lv = 0; lv < SpellEaterTree.NodesPerBranch; lv++)
            {
                bool pop = b == _raisePopBranch && lv == _raisePopLevel && Time.unscaledTime - _raisePopAt < 0.35f;
                float k = pop ? Mathf.Sin((Time.unscaledTime - _raisePopAt) / 0.35f * Mathf.PI) : 0f;
                bool sel = _treeSp < 0 && b == (int)_treeSel && lv + 1 == _treeSelLv;
                _nodes[b, lv].rectTransform.localScale = Vector3.one * ((sel ? 1.16f : 1f) + 0.35f * k);
            }
        }
        TickSpecials(blink);
        TickGuide(blink);
        if (_treeNext != null) { var c = _treeNext.color; c.a = Mathf.Lerp(0.35f, 1f, blink); _treeNext.color = c; }
        if (_treeAction != null && _treeFlash != null && Time.unscaledTime - _treeFlashAt < 2.5f) _treeAction.text = "<color=#FFF1C9>" + _treeFlash + "</color>";
        KeepTreePadFocus();
    }

    void RefreshTree()
    {
        if (_treeRoot == null || !_treeOpen) return;
        int pts = SpellEaterTree.Points;
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
        {
            var br = (SpellEaterTree.Branch)b;
            int have = SpellEaterTree.Level(br);
            Color c = BranchColor[b];
            var offC = NodeOffFill;
            bool unlocked = SpellEaterTree.BranchUnlocked(br);
            for (int lv = 0; lv < SpellEaterTree.NodesPerBranch; lv++)
            {
                NodeVis vis = VisOf(br, lv + 1);
                // 2026-11-18: 隠さない。その先の節も形だけ見せる（名前・効き目・アイコンは出さない）
                bool far = vis == NodeVis.Hidden;
                _nodes[b, lv].gameObject.SetActive(true);
                _links[b, lv].gameObject.SetActive(true);
                if (lv == SpellEaterTree.NodesPerBranch - 1 && _capHalo[b] != null)
                {
                    _capHalo[b].gameObject.SetActive(true);
                    _capHalo[b].color = far ? CapHaloFar : new Color(0.95f, 0.78f, 0.35f, 0.9f);
                }
                bool owned = vis == NodeVis.Owned;
                bool mystery = vis == NodeVis.Mystery;
                bool on = SpellEaterTree.IsOn(br, lv + 1);
                bool next = vis == NodeVis.Next && unlocked;
                bool locked = vis == NodeVis.Next && !unlocked;   // 胃袋: 手前まで来たが図鑑が足りない
                bool q = mystery || far;                          // 「？」で出す節
                _nodes[b, lv].color = owned ? (on ? c : offC) : next ? new Color(c.r * NextFillK, c.g * NextFillK, c.b * NextFillK, 1f) : locked ? NodeFarFill : mystery ? Color.Lerp(NodeMysteryFill, c, 0.25f) : NodeFarFill;
                _links[b, lv].color = owned && on ? c : next ? new Color(c.r * NextLinkK, c.g * NextLinkK, c.b * NextLinkK, 1f) : far ? LinkFar : LinkMystery;
                if (_nodeRim[b, lv] != null) { _nodeRim[b, lv].enabled = q || locked; _nodeRim[b, lv].color = mystery ? NodeMysteryRim : NodeFarRim; }
                _nodeQ[b, lv].gameObject.SetActive(q);
                _nodeQ[b, lv].color = mystery ? NodeMysteryText : NodeFarText;
                _nodeIcon[b, lv].enabled = !q && _nodeIcon[b, lv].sprite != null;
                _nodeText[b, lv].text = q ? "" : owned && !on ? "OFF" : lv + 1 == SpellEaterTree.CapstoneLevel ? SpellEaterTree.CapstoneName(br) : ShortValue(br, lv + 1);
                _nodeText[b, lv].color = owned ? (on ? c : new Color(0.6f, 0.57f, 0.52f, 1f)) : next ? new Color(c.r, c.g, c.b, 0.85f) : NodeLockedText;
                _nodeIcon[b, lv].color = owned ? (on ? new Color(0.08f, 0.06f, 0.05f, 1f) : new Color(0.45f, 0.42f, 0.38f, 1f)) : next ? new Color(c.r, c.g, c.b, 0.95f) : NodeLockedIcon;
            }
            if (br == SpellEaterTree.Branch.Stomach && _stomachLock != null && VisOf(br, 1) != NodeVis.Next) _stomachLock.text = "";
            else if (br == SpellEaterTree.Branch.Stomach && _stomachLock != null)
                _stomachLock.text = unlocked ? "" : GameStrings.T("図鑑 {0} 種類で生える", "Grows at {0} in Codex", "Cresce com {0} no Códice").Replace("{0}", SpellEaterTree.StomachUnlockKinds.ToString()) + "（" + Mathf.Min(SpellEaterCodexKinds(), SpellEaterTree.StomachUnlockKinds) + "/" + SpellEaterTree.StomachUnlockKinds + "）";
            int eff = SpellEaterTree.EffectiveLevel(br);
            _chipText[b].text = ShortValue(br, eff) + (SpellEaterTree.CapstoneOn(br) ? " <size=13><color=#F2C14E>" + GameStrings.T("大輪", "Bloom", "Flor") + "</color></size>" : "") + (eff < Mathf.Min(have, SpellEaterTree.MaxLevelPerBranch) ? " <size=13><color=#9A9A9A>" + GameStrings.T("OFF あり", "some OFF", "algum OFF") + "</color></size>" : "");
            _chipIcon[b].color = c;
        }
        _treeRing.fillAmount = SpellEaterGrowth.Progress01;
        _treeLevel.text = GameStrings.T("スペルイーター  Lv ", "Spell Eater  Lv ", "Spell Eater  Nv ") + SpellEaterTree.EaterLevel
            + "\n<size=17><color=#9A9A9A>" + (SpellEaterGrowth.Maxed ? GameStrings.T("全部の枝が伸びきった（強化は魔力になる）", "Every branch is fully grown (growth turns into mana)", "Todos os ramos cresceram por completo (o crescimento vira mana)") : GameStrings.T("次のポイントまで  強化 ", "Next point: growth ", "Próximo ponto: crescimento ") + SpellEaterGrowth.Nutrient + " / " + SpellEaterGrowth.NeedForNext) + "</color></size>";
        _treePoints.text = PointsLabel(pts);
        RefreshSpecials();
        RefreshGuide(pts);

        bool has = _treeSelLv > 0 || _treeSp >= 0;
        _treeHint.gameObject.SetActive(!has);
        _treeName.gameObject.SetActive(has); _treeSelIcon.gameObject.SetActive(has); _treeState.gameObject.SetActive(has);
        _treeNow.gameObject.SetActive(has); _treeNext.gameObject.SetActive(has); _treeAction.gameObject.SetActive(has);
        _treeRaise.gameObject.SetActive(has);
        if (!has)
        {
            _treeHint.text = (ActionGlyph.IsPad ? GameStrings.T("節を選ぶと、ここに中身が出る。\nもう一度 A で解放。取った節は X でオン・オフ。", "Select a node to see what it does here.\nPress A again to unlock. Toggle owned nodes with X.", "Selecione um nó para ver aqui o que ele faz.\nPressione A de novo para liberar. Liga/desliga nós obtidos com X.") : GameStrings.T("節をタップすると、ここに中身が出る。\nもう一度タップで解放。取った節はダブルクリックでオン・オフ（ポイントは戻らない）。", "Click a node to see what it does here.\nClick again to unlock. Double-click owned nodes to toggle them (points aren't refunded).", "Clique num nó para ver aqui o que ele faz.\nClique de novo para liberar. Clique duas vezes nos nós obtidos para ligar/desligar (os pontos não voltam)."))
                + (pts > 0 ? "\n\n<color=#E6C47A>" + PointsLabel(pts) + GameStrings.T(" ― 金の線の先の芽を伸ばせる", " — grow the bud at the end of the gold line", " — faça crescer o broto no fim da linha dourada") + "</color>" : "\n\n<color=#9A9A9A>" + GameStrings.T("魔法陣を食べて根元の緑の輪を一周させると、ポイントが 1 つ増える", "Eat circles to fill the green ring at the root and gain a point", "Devore círculos para completar o anel verde na raiz e ganhar um ponto") + "</color>");
            return;
        }
        if (_treeSp >= 0) { RefreshSpecialSide(pts); return; }
        var sel = _treeSel; int slv = _treeSelLv; int haveSel = SpellEaterTree.Level(sel);
        bool sOwned = slv <= haveSel, sOn = SpellEaterTree.IsOn(sel, slv), sNext = slv == haveSel + 1;
        string col = ColorUtility.ToHtmlStringRGB(BranchColor[(int)sel]);
        _treeSelIcon.sprite = BranchIcon(sel); _treeSelIcon.enabled = _treeSelIcon.sprite != null; _treeSelIcon.color = BranchColor[(int)sel];
        bool sCap = slv == SpellEaterTree.CapstoneLevel;
        int cost = SpellEaterTree.CostOf(slv);
        _treeName.text = "<color=#" + col + ">" + SpellEaterTree.BranchName(sel) + "</color>  <size=22>" + (sCap ? "<color=#F2C14E>" + SpellEaterTree.BloomLabel(SpellEaterTree.CapstoneName(sel)) + "</color>" : TierWord(slv)) + "</size>";
        bool sLocked = !SpellEaterTree.BranchUnlocked(sel);
        _treeState.text = sLocked ? "<color=#9A9A9A>" + GameStrings.T("まだ生えていない ― ", "Not grown yet — ", "Ainda não cresceu — ") + SpellEaterTree.StomachGrowHint() + "</color>"
            : sOwned ? (sOn ? "<color=#" + col + ">" + GameStrings.T("取った・効いている", "Owned, active", "Obtido, ativo") + "</color>" : "<color=#9A9A9A>" + GameStrings.T("取った・オフ", "Owned, off", "Obtido, desligado") + "</color>")
            : !SpellEaterTree.BranchReachable(sel) ? "<color=#9A9A9A>" + GameStrings.T("まだ（先に {0} まで）", "Locked (needs {0})", "Bloqueado (requer {0})").Replace("{0}", TierLabel(SpellEaterTree.ParentBranch(sel), SpellEaterTree.ParentLevel(sel))) + "</color>"
            : sNext ? "<color=#F2C14E>" + GameStrings.T("次に伸ばせる", "Ready to grow", "Pronto para crescer") + "</color>" : "<color=#9A9A9A>" + GameStrings.T("まだ（手前の段を先に）", "Locked (unlock the tier before it first)", "Bloqueado (libere o nível anterior antes)") + "</color>";
        _treeNow.text = GameStrings.T("今　　", "Now: ", "Agora: ") + SpellEaterTree.EffectText(sel, SpellEaterTree.EffectiveLevel(sel)) + (SpellEaterTree.CapstoneOn(sel) && !sCap ? GameStrings.T("＋大輪", " + Bloom", " + Flor") : "");
        _treeNext.text = GameStrings.T("この段　", "This tier: ", "Este nível: ") + SpellEaterTree.EffectText(sel, slv);
        string act; bool can;
        if (sOwned) { act = ToggleHint(sOn); can = true; }
        else if (sLocked) { act = NotGrownYet; can = false; }
        else if (!SpellEaterTree.BranchReachable(sel)) { act = GameStrings.T("先に {0} を伸ばす", "Grow {0} first", "Faça {0} crescer antes").Replace("{0}", SpellEaterTree.BranchName(SpellEaterTree.ParentBranch(sel))); can = false; }
        else if (sNext && pts >= cost) { act = (ActionGlyph.IsPad ? GameStrings.T("もう一度 A で解放", "Press A again to unlock", "Pressione A de novo para liberar") : GameStrings.T("もう一度タップで解放", "Click again to unlock", "Clique de novo para liberar")) + CostTag(cost); can = true; }
        else if (sNext) { act = NotEnoughPoints; can = false; }
        else { act = GameStrings.T("手前の段を先に解放する", "Unlock the tier before it first", "Libere o nível anterior antes"); can = false; }
        _treeAction.text = act;
        _treeRaise.interactable = can;
        _treeRaiseLabel.text = sOwned ? (sOn ? TurnOff : TurnOn) : sLocked ? NotGrownYet : sNext ? (pts >= cost ? GameStrings.T("解放", "Unlock", "Liberar") + CostTag(cost) : NotEnoughPointsShort) : GameStrings.T("まだ解放できない", "Can't unlock yet", "Ainda não pode liberar");
        _treeRaiseLabel.color = can ? UiTheme.TextStrong : UiTheme.TextMuted;
    }

    /// <summary>
    /// 道しるべ（2026-11-14）: 次に伸ばすおすすめの節へ、根元から金の線と吹き出し。
    /// おすすめ＝伸ばせる節のうち、いちばん伸ばしていない茎（同じなら 長さ → 吸い込み → つぼみ → 生え直し → 胃袋）。大輪は段を全部取った後。
    /// ポイントが無い時は、線を薄くして「あと強化 n でポイント」。
    /// </summary>
    void RefreshGuide(int pts)
    {
        foreach (var l in _guideLinks) if (l != null) l.rectTransform.localScale = Vector3.one;
        _guideLinks.Clear();
        _guideB = -1;
        int bestScore = int.MaxValue;
        int[] order = { 0, 1, 2, 3, 4 };
        foreach (int b in order)
        {
            var br = (SpellEaterTree.Branch)b;
            int have = SpellEaterTree.Level(br);
            if (have >= SpellEaterTree.CapstoneLevel || VisOf(br, have + 1) != NodeVis.Next || !SpellEaterTree.BranchUnlocked(br)) continue;
            int score = have * 10 + (have + 1 == SpellEaterTree.CapstoneLevel ? 25 : 0);
            if (score < bestScore) { bestScore = score; _guideB = b; _guideLv = have + 1; }
        }
        if (_guideB < 0) { _guideBubble.gameObject.SetActive(false); return; }
        // 根元からその節までの線
        var cur = (SpellEaterTree.Branch)_guideB; int upto = _guideLv;
        while (true)
        {
            for (int lv = 0; lv < upto; lv++) _guideLinks.Add(_links[(int)cur, lv]);
            if (!SpellEaterTree.HasParent(cur)) break;
            upto = SpellEaterTree.ParentLevel(cur); cur = SpellEaterTree.ParentBranch(cur);
        }
        bool afford = pts >= SpellEaterTree.CostOf(_guideLv);
        Vector2 pos = TreeNodePos[_guideB, _guideLv - 1];
        _guideBubble.gameObject.SetActive(true);
        _guideBubble.pivot = new Vector2(0.5f, 0.5f);
        _guideBubble.anchoredPosition = PlaceGuideBubble(pos, pos.x < TreeRootPos.x - 60f);
        var br2 = (SpellEaterTree.Branch)_guideB;
        string what = _guideLv == SpellEaterTree.CapstoneLevel ? SpellEaterTree.BloomLabel(SpellEaterTree.CapstoneName(br2)) : TierLabel(br2, _guideLv);
        _guideText.text = afford ? "<b>" + GameStrings.T("ここを伸ばす", "Grow this", "Cresça aqui") + "</b>\n<size=12>" + what + "</size>"
            : "<b>" + GameStrings.T("次はここ", "Next up", "Próximo") + "</b>\n<size=12>" + (SpellEaterGrowth.Maxed ? what : GameStrings.T("あと強化 {0} でポイント", "{0} more growth for a point", "Mais {0} de crescimento por um ponto").Replace("{0}", Mathf.Max(0, SpellEaterGrowth.NeedForNext - SpellEaterGrowth.Nutrient).ToString())) + "</size>";
    }

    /// <summary>吹き出しの置き場所: 枠からはみ出さず、見えている節に重ならない所（11-14 写真で左端の外へ出た・隣の「？」に被った）。</summary>
    Vector2 PlaceGuideBubble(Vector2 node, bool preferLeft)
    {
        const float hw = 85f, hh = 25f;
        float halfW = _treeField != null && _treeField.rect.width > 10f ? _treeField.rect.width * 0.5f : 558f;
        float fieldH = _treeField != null && _treeField.rect.height > 10f ? _treeField.rect.height : 760f;
        float s = preferLeft ? -1f : 1f;
        Vector2[] offs =
        {
            new Vector2(s * 125f, 34f), new Vector2(-s * 125f, 34f), new Vector2(s * 125f, -34f), new Vector2(-s * 125f, -34f),
            new Vector2(0f, 72f), new Vector2(0f, -72f), new Vector2(s * 125f, 95f), new Vector2(-s * 125f, 95f),
            new Vector2(s * 150f, 0f), new Vector2(-s * 150f, 0f),
            new Vector2(0f, -110f), new Vector2(0f, 120f), new Vector2(s * 125f, -100f), new Vector2(-s * 125f, -100f),
        };
        Vector2 fallback = Vector2.zero; bool haveFallback = false;
        foreach (var o in offs)
        {
            Vector2 c = node + o;
            c.x = Mathf.Clamp(c.x, -halfW + hw + 6f, halfW - hw - 6f);
            c.y = Mathf.Clamp(c.y, hh + 6f, fieldH - hh - 6f);
            if (!haveFallback) { fallback = c; haveFallback = true; }
            if (!BubbleHitsNode(c, hw, hh)) return c;
        }
        return fallback;
    }

    static bool BubbleHitsNode(Vector2 c, float hw, float hh)
    {
        bool Hit(Vector2 p, float r)
        {
            float dx = Mathf.Max(Mathf.Abs(p.x - c.x) - hw, 0f), dy = Mathf.Max(Mathf.Abs(p.y - c.y) - hh, 0f);
            return dx * dx + dy * dy < r * r;
        }
        if (Hit(TreeRootPos, 58f)) return true;
        for (int b = 0; b < SpellEaterTree.BranchCount; b++)
            for (int lv = 1; lv <= SpellEaterTree.CapstoneLevel; lv++)
                if (Hit(TreeNodePos[b, lv - 1], lv == SpellEaterTree.CapstoneLevel ? 42f : 32f)) return true;
        return false;
    }

    /// <summary>道しるべの線を光らせる（TickTree から）。</summary>
    void TickGuide(float blink)
    {
        if (_guideB < 0) return;
        bool afford = SpellEaterTree.Points >= SpellEaterTree.CostOf(_guideLv);
        var gold = new Color(1f, 0.82f, 0.35f, 1f);
        foreach (var l in _guideLinks)
        {
            if (l == null || !l.gameObject.activeSelf) continue;
            l.color = afford ? Color.Lerp(gold * 0.55f, gold, blink) : new Color(gold.r, gold.g, gold.b, 0.35f);
            l.rectTransform.localScale = new Vector3(1f, afford ? 1.4f : 1f, 1f);
        }
        if (_guideBubble != null && _guideBubble.gameObject.activeSelf)
            _guideBubble.localScale = Vector3.one * (afford ? 1f + 0.04f * blink : 1f);
    }

    // ── 3 言語の決まり文句（2026-11-14）──
    static string TierWord(int lv) => GameStrings.T(lv + " 段目", "Tier " + lv, "Nível " + lv);
    /// <summary>「長さ 2 段目」。</summary>
    static string TierLabel(SpellEaterTree.Branch b, int lv) => GameStrings.T(SpellEaterTree.BranchName(b) + " " + lv + " 段目", SpellEaterTree.BranchName(b) + " Tier " + lv, SpellEaterTree.BranchName(b) + " Nível " + lv);
    static string PointsLabel(int pts) => GameStrings.T("ポイント  ", "Points  ", "Pontos  ") + pts;
    /// <summary>「（ポイント 2）」。</summary>
    static string CostTag(int cost) => GameStrings.T("（ポイント " + cost + "）", " (" + cost + (cost == 1 ? " pt)" : " pts)"), " (" + cost + (cost == 1 ? " pt)" : " pts)"));
    static string NotEnoughPoints => GameStrings.T("ポイントが足りない（魔法陣を食べて輪を一周させる）", "Not enough points (eat circles to fill the ring)", "Pontos insuficientes (devore círculos para completar o anel)");
    static string NotEnoughPointsShort => GameStrings.T("ポイントが足りない", "Not enough points", "Pontos insuficientes");
    static string NotGrownYet => GameStrings.T("まだ生えていない", "Not grown yet", "Ainda não cresceu");
    static string TurnOn => GameStrings.T("オンにする", "Turn on", "Ligar");
    static string TurnOff => GameStrings.T("オフにする", "Turn off", "Desligar");
    /// <summary>取った節のオン・オフの案内。</summary>
    static string ToggleHint(bool on) => ActionGlyph.IsPad
        ? GameStrings.T("X でオン・オフ（ポイントは戻らない）", "X to toggle (points aren't refunded)", "X para ligar/desligar (os pontos não voltam)")
        : GameStrings.T("ダブルクリックで" + (on ? "オフ" : "オン") + "（ポイントは戻らない）", "Double-click to turn " + (on ? "off" : "on") + " (points aren't refunded)", "Clique duas vezes para " + (on ? "desligar" : "ligar") + " (os pontos não voltam)");

    /// <summary>節の中の短い値（その段まで伸ばした時の値）。</summary>
    static string ShortValue(SpellEaterTree.Branch b, int level)
    {
        level = Mathf.Clamp(level, 0, SpellEaterTree.MaxLevelPerBranch);
        if (b == SpellEaterTree.Branch.Reach && level == 0) return GameStrings.T("手のひら", "Palm", "Palma");
        switch (b)
        {
            case SpellEaterTree.Branch.Reach: return "×" + SpellEaterTree.SizeScaleByLevel[level].ToString("0.0#");   // 口の大きさ（届く距離も一緒に伸びる）
            case SpellEaterTree.Branch.Suction: return SpellEaterTree.SuctionRadiusByLevel[level].ToString("0.#") + "m";
            case SpellEaterTree.Branch.Buds: return SpellEaterTree.BudsByLevel[level] + GameStrings.T("つ", "", "");
            case SpellEaterTree.Branch.Stomach: return level == 0 ? "—" : level == 1 ? GameStrings.T("魔力↑", "Mana↑", "Mana↑") : level == 2 ? GameStrings.T("閉じない", "Stays open", "Fica aberta") : GameStrings.T("回復", "Restore", "Recupera");
            default: return SpellEaterTree.MissCooldownByLevel[level].ToString("0.#") + GameStrings.T("秒", "s", "s");
        }
    }

    void KeepTreePadFocus()
    {
        if (ActionGlyph.IsPad == false) return;
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es == null) return;
        var cur = es.currentSelectedGameObject;
        if (cur != null && cur.transform.IsChildOf(_treeRoot)) return;
        if (_treeSp >= 0 && _spNodes[_treeSp] != null) { var sb = _spNodes[_treeSp].GetComponent<Button>(); if (sb != null) UiEventSystemUtility.FocusSelectable(sb); return; }
        int b = (int)_treeSel;
        int lv = _treeSelLv > 0 ? _treeSelLv - 1 : Mathf.Min(SpellEaterTree.Level(_treeSel), SpellEaterTree.NodesPerBranch - 1);
        var btn = _nodes[b, lv].GetComponent<Button>();
        if (btn != null) UiEventSystemUtility.FocusSelectable(btn);
    }
}
