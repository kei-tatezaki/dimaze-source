using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 持ち物の「スキル」タブ（SkillPanel）と、持ち物 / スキルのタブを Main Canvas.prefab に焼く（2026-10-05）。
///
/// <para>
/// 何度実行してもよい（SkillPanel の中身は毎回作り直す。タブの板も作り直す）。
/// 実行時には位置を書き換えないので、焼いたあとは Inspector で動かして保存すればそのまま出る。
/// </para>
///
/// 配置（1920×1080 基準・ItemBoxPanel と同じ枠の中）
/// - 左上: タブ [Q/LB] [持ち物] [スキル ×16] [E/RB]（旧「持ち物」見出しの位置。見出しは隠す）
/// - 左上: ホイールの 4 枠（横並び 235×200）。上に「ストック合計・使用中」の 1 行
/// - 左下: 控え（2 列 × 4 段、495×84）。ドラッグ＆ドロップで入れ替え（2026-10-08）
/// - 右: 詳細の札（装備欄と同じ位置・同じ枠の絵。タブを替えても枠が動かない）
/// </summary>
public static class SkillPanelLayoutSetup
{
    const string PrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    const float LeftX = 55f;
    const float TabY = -64f;
    const float TabHeight = 60f;
    const float RowWidth = 1000f;
    const float RowHeight = 118f;
    const float RowGap = 14f;

    [MenuItem("RogueAI/UI/Build Skill Panel")]
    public static void Build()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[SkillPanelLayoutSetup] Play 中は実行しない。止めてから実行してください。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Transform backpack = FindDeep(root.transform, "BackPackPanel");
            var itemBox = backpack != null ? backpack.Find("ItemBoxPanel") as RectTransform : null;
            var skill = backpack != null ? backpack.Find("SkillPanel") as RectTransform : null;
            if (itemBox == null || skill == null)
            {
                Debug.LogError("[SkillPanelLayoutSetup] BackPackPanel/ItemBoxPanel か SkillPanel が見つからない。");
                return;
            }

            Image equipment = itemBox.Find("EquipmentPanel")?.GetComponent<Image>();
            BuildTabs(backpack, itemBox, skill);
            BuildSkillPanel(skill, itemBox, equipment);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Debug.Log("[SkillPanelLayoutSetup] SkillPanel とタブを Main Canvas.prefab に焼きました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ── タブ ─────────────────────────────

    static void BuildTabs(Transform backpack, RectTransform itemBox, RectTransform skill)
    {
        var header = backpack.Find("BackpackTabs") as RectTransform;
        if (header == null)
            header = NewRect("BackpackTabs", backpack);
        CopyRect(header, itemBox);
        header.SetSiblingIndex(Mathf.Max(itemBox.GetSiblingIndex(), skill.GetSiblingIndex()) + 1);

        Transform oldTitle = itemBox.Find("Title");
        if (oldTitle != null)
            oldTitle.gameObject.SetActive(false);

        Button items = FindDeep(backpack, "ItemBoxButton")?.GetComponent<Button>();
        Button skills = FindDeep(backpack, "SkillButton")?.GetComponent<Button>();
        if (items == null || skills == null)
        {
            Debug.LogError("[SkillPanelLayoutSetup] ItemBoxButton / SkillButton が見つからない。");
            return;
        }

        RectTransform prevHost = Recreate(header, "PrevGlyph");
        Place(prevHost, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(LeftX, TabY), new Vector2(40f, 36f));

        float x = LeftX + 48f;
        TMP_Text itemsLabel = SetupTab(items, header, x, 230f, withCount: false, out _);
        x += 230f + 10f;
        TMP_Text skillsLabel = SetupTab(skills, header, x, 280f, withCount: true, out TMP_Text count);
        x += 280f + 8f;

        RectTransform nextHost = Recreate(header, "NextGlyph");
        Place(nextHost, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, TabY), new Vector2(48f, 36f));

        var ui = GetOrAdd<BackpackTabHeaderUI>(header.gameObject);
        ui.itemsLabel = itemsLabel;
        ui.skillsLabel = skillsLabel;
        ui.skillsCount = count;
        ui.prevGlyphHost = prevHost;
        ui.nextGlyphHost = nextHost;
        EditorUtility.SetDirty(ui);
    }

    static TMP_Text SetupTab(Button button, RectTransform header, float x, float width, bool withCount, out TMP_Text count)
    {
        var rt = (RectTransform)button.transform;
        rt.SetParent(header, false);
        Place(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, TabY), new Vector2(width, TabHeight));
        rt.localScale = Vector3.one;

        for (int i = rt.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(rt.GetChild(i).gameObject);

        var plate = button.GetComponent<Image>();
        plate.sprite = UiTheme.PlateCham;
        plate.type = Image.Type.Sliced;
        plate.color = Color.white;
        plate.raycastTarget = true;
        button.targetGraphic = plate;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Image border = NewImage("Border", rt, UiTheme.FrameCham, UiTheme.Brass);
        Stretch(border.rectTransform, 0f);

        TMP_Text label = NewText("Label", rt, UiTheme.FontHeading, 30f, TextAlignmentOptions.Center, UiTheme.TextBody,
            withCount ? "スキル" : "持ち物");
        Stretch(label.rectTransform, 0f);
        label.fontStyle = FontStyles.Normal;

        count = null;
        if (withCount)
        {
            label.rectTransform.offsetMin = new Vector2(18f, 0f);
            label.rectTransform.offsetMax = new Vector2(-96f, 0f);
            count = NewText("Count", rt, UiTheme.FontNumeric, 26f, TextAlignmentOptions.MidlineRight, UiTheme.Brass, "×16");
            Place(count.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(88f, 40f));
        }

        return label;
    }

    // ── スキル画面（2026-10-08 ホイール 4 枠＋控え） ─────────────

    const float WheelTop = -214f;
    const float WheelCardW = 235f;
    const float WheelCardH = 200f;
    const float WheelGap = 20f;
    const float ReserveHeadingY = -428f;
    const float ReserveTop = -468f;
    const float ReserveCellW = 495f;
    const float ReserveCellH = 72f;
    const float ReserveGapX = 10f;
    const float ReserveGapY = 8f;

    static void BuildSkillPanel(RectTransform panel, RectTransform itemBox, Image equipment)
    {
        CopyRect(panel, itemBox);
        var bg = panel.GetComponent<Image>();
        var itemBoxBg = itemBox.GetComponent<Image>();
        if (bg != null && itemBoxBg != null)
        {
            bg.sprite = itemBoxBg.sprite;
            bg.color = itemBoxBg.color;
            bg.raycastTarget = true;
        }

        for (int i = panel.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(panel.GetChild(i).gameObject);

        var ui = GetOrAdd<SkillPanelUI>(panel.gameObject);

        // 見出しの線と 1 行の要約（持ち物の ItemBoxBrassRule / ListText と同じ位置）
        Image rule = NewImage("SkillBrassRule", panel, null, new Color(0.54f, 0.42f, 0.21f, 1f));
        var srcRule = itemBox.Find("ItemBoxBrassRule") as RectTransform;
        if (srcRule != null)
            CopyRect(rule.rectTransform, srcRule);
        else
            Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(LeftX, -110f), new Vector2(1010f, 2f));

        ui.summaryLabel = NewText("Summary", panel, UiTheme.FontBody, 19f, TextAlignmentOptions.TopLeft, UiTheme.TextSub,
            "ストック 合計 16　・　使用中: 火球");
        TopLeft(ui.summaryLabel.rectTransform, LeftX, -126f, RowWidth, 30f);

        // ── ホイール ──
        ui.wheelHeading = NewText("WheelHeading", panel, UiTheme.FontHeading, 26f, TextAlignmentOptions.BottomLeft, UiTheme.BrassLight, "ホイール");
        TopLeft(ui.wheelHeading.rectTransform, LeftX, -164f, 200f, 40f);
        ui.wheelHint = NewText("WheelHint", panel, UiTheme.FontBody, 17f, TextAlignmentOptions.BottomRight, UiTheme.TextMuted,
            "戦闘で撃てるのはここに入れたスキルだけ");
        TopLeft(ui.wheelHint.rectTransform, LeftX + 200f, -168f, RowWidth - 200f, 32f);

        RectTransform wheel = NewRect("Wheel", panel);
        TopLeft(wheel, LeftX, WheelTop, RowWidth, WheelCardH);

        string[] numerals = { "I", "II", "III", "IV" };
        ui.wheelCells = new SkillPanelCellUI[4];
        for (int i = 0; i < 4; i++)
            ui.wheelCells[i] = BuildWheelCard(wheel, i, numerals[i]);

        // ── 控え ──
        ui.reserveHeading = NewText("ReserveHeading", panel, UiTheme.FontHeading, 26f, TextAlignmentOptions.BottomLeft, UiTheme.BrassLight, "控え　3 / 8");
        TopLeft(ui.reserveHeading.rectTransform, LeftX, ReserveHeadingY, 300f, 40f);
        ui.reserveHint = NewText("ReserveHint", panel, UiTheme.FontBody, 17f, TextAlignmentOptions.BottomRight, UiTheme.TextMuted,
            "ドラッグでホイールへ");
        TopLeft(ui.reserveHint.rectTransform, LeftX + 300f, ReserveHeadingY - 4f, RowWidth - 300f, 32f);

        int capacity = PlayerSkillRegistry.DefaultReserveCapacity;
        int rows = (capacity + 1) / 2;
        float areaH = rows * ReserveCellH + (rows - 1) * ReserveGapY;
        Image areaBg = NewImage("ReserveArea", panel, null, new Color(0f, 0f, 0f, 0.001f));
        areaBg.raycastTarget = true;   // 隙間に落としても控えへ
        TopLeft(areaBg.rectTransform, LeftX, ReserveTop, RowWidth, areaH);
        var area = areaBg.gameObject.AddComponent<SkillPanelCellUI>();
        area.kind = SkillPanelCellUI.CellKind.ReserveArea;
        area.index = -1;
        ui.reserveArea = area;

        ui.reserveCells = new SkillPanelCellUI[capacity];
        for (int i = 0; i < capacity; i++)
            ui.reserveCells[i] = BuildReserveCell(areaBg.rectTransform, i);

        BuildDetail(panel, ui, equipment);

        // ドラッグ中にカーソルへ付くアイコン（最前面）
        Image ghost = NewImage("DragGhost", panel, null, new Color(1f, 1f, 1f, 0.9f));
        ghost.type = Image.Type.Simple;
        ghost.preserveAspect = true;
        ghost.rectTransform.anchorMin = ghost.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        ghost.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        ghost.rectTransform.sizeDelta = new Vector2(104f, 104f);
        ghost.gameObject.SetActive(false);
        ui.dragGhost = ghost;

        EditorUtility.SetDirty(ui);
    }

    static Button AddCellButton(RectTransform rt, Image background)
    {
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.82f, 0.82f, 0.82f, 1f);
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        colors.disabledColor = new Color(0.82f, 0.82f, 0.82f, 1f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        return button;
    }

    static Image AddDropHighlight(RectTransform rt)
    {
        Image hl = NewImage("DropHighlight", rt, UiTheme.FrameCham, UiTheme.BrassLight);
        Stretch(hl.rectTransform, -4f);
        hl.enabled = false;
        return hl;
    }

    static SkillPanelCellUI BuildWheelCard(RectTransform parent, int index, string numeral)
    {
        RectTransform rt = NewRect("Slot" + (index + 1), parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(WheelCardW, WheelCardH);
        rt.anchoredPosition = new Vector2(WheelCardW * 0.5f + index * (WheelCardW + WheelGap), -WheelCardH * 0.5f);

        var cell = rt.gameObject.AddComponent<SkillPanelCellUI>();
        cell.kind = SkillPanelCellUI.CellKind.Wheel;
        cell.index = index;

        Image background = NewImage("Background", rt, UiTheme.Row, Color.white);
        Stretch(background.rectTransform, 0f);
        background.raycastTarget = true;
        cell.background = background;
        cell.button = AddCellButton(rt, background);

        Image accent = NewImage("ActiveAccent", rt, null, UiTheme.Brass);
        Place(accent.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 6f), new Vector2(-36f, 5f));
        cell.activeAccent = accent;

        cell.indexLabel = NewText("Index", rt, UiTheme.FontNumeric, 24f, TextAlignmentOptions.TopLeft, UiTheme.TextMuted, numeral);
        TopLeft(cell.indexLabel.rectTransform, 14f, -8f, 60f, 34f);

        Image frame = NewImage("IconFrame", rt, UiTheme.Slot, Color.white);
        frame.rectTransform.anchorMin = frame.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        frame.rectTransform.pivot = new Vector2(0.5f, 1f);
        frame.rectTransform.anchoredPosition = new Vector2(0f, -30f);
        frame.rectTransform.sizeDelta = new Vector2(108f, 108f);
        cell.iconFrame = frame;

        Image icon = NewImage("Icon", frame.rectTransform, null, Color.white);
        icon.type = Image.Type.Simple;
        icon.preserveAspect = true;
        Stretch(icon.rectTransform, 15f);
        cell.icon = icon;

        // ストック数は枠の右下の外（アイコンに重ねない）
        cell.stockValue = NewText("StockValue", rt, UiTheme.FontNumeric, 26f, TextAlignmentOptions.BottomRight, UiTheme.Brass, "×3");
        Place(cell.stockValue.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -138f), new Vector2(62f, 34f));
        cell.stockValue.rectTransform.pivot = new Vector2(1f, 0f);
        cell.stockValue.rectTransform.anchoredPosition = new Vector2(-8f, -138f);
        cell.stockValue.enableAutoSizing = true;
        cell.stockValue.fontSizeMin = 16f;
        cell.stockValue.fontSizeMax = 26f;

        cell.nameLabel = NewText("Name", rt, UiTheme.FontHeading, 22f, TextAlignmentOptions.Center, UiTheme.TextStrong, "火球");
        Place(cell.nameLabel.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 30f), new Vector2(-20f, 34f));
        cell.nameLabel.overflowMode = TextOverflowModes.Ellipsis;

        // 使用中の札: [発動キー] 使用中（右上）
        Image badge = NewImage("ActiveBadge", rt, UiTheme.PlateCham, new Color(UiTheme.Brass.r, UiTheme.Brass.g, UiTheme.Brass.b, 0.25f));
        Place(badge.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -8f), new Vector2(118f, 34f));
        badge.rectTransform.pivot = new Vector2(1f, 1f);
        badge.rectTransform.anchoredPosition = new Vector2(-8f, -8f);
        Image badgeBorder = NewImage("Border", badge.rectTransform, UiTheme.FrameCham, UiTheme.Brass);
        Stretch(badgeBorder.rectTransform, 0f);
        cell.activeBadge = badge.gameObject;

        RectTransform glyphHost = NewRect("GlyphHost", badge.rectTransform);
        Place(glyphHost, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(34f, 26f));
        glyphHost.pivot = new Vector2(0f, 0.5f);
        glyphHost.anchoredPosition = new Vector2(6f, 0f);
        cell.activeBadgeGlyphHost = glyphHost;

        cell.activeBadgeLabel = NewText("Label", badge.rectTransform, UiTheme.FontBodyBold, 16f, TextAlignmentOptions.Center, UiTheme.BrassLight, "使用中");
        Stretch(cell.activeBadgeLabel.rectTransform, 0f);
        cell.activeBadgeLabel.rectTransform.offsetMin = new Vector2(40f, 0f);
        cell.activeBadgeLabel.rectTransform.offsetMax = new Vector2(-6f, 0f);

        cell.dropHighlight = AddDropHighlight(rt);
        return cell;
    }

    static SkillPanelCellUI BuildReserveCell(RectTransform parent, int index)
    {
        int col = index % 2;
        int row = index / 2;
        RectTransform rt = NewRect("Reserve" + (index + 1), parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(ReserveCellW, ReserveCellH);
        rt.anchoredPosition = new Vector2(
            ReserveCellW * 0.5f + col * (ReserveCellW + ReserveGapX),
            -(ReserveCellH * 0.5f + row * (ReserveCellH + ReserveGapY)));

        var cell = rt.gameObject.AddComponent<SkillPanelCellUI>();
        cell.kind = SkillPanelCellUI.CellKind.Reserve;
        cell.index = index;

        Image background = NewImage("Background", rt, UiTheme.Row, Color.white);
        Stretch(background.rectTransform, 0f);
        background.raycastTarget = true;
        cell.background = background;
        cell.button = AddCellButton(rt, background);

        Image frame = NewImage("IconFrame", rt, UiTheme.Slot, Color.white);
        Place(frame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(60f, 60f));
        frame.rectTransform.pivot = new Vector2(0f, 0.5f);
        frame.rectTransform.anchoredPosition = new Vector2(10f, 0f);
        cell.iconFrame = frame;

        Image icon = NewImage("Icon", frame.rectTransform, null, Color.white);
        icon.type = Image.Type.Simple;
        icon.preserveAspect = true;
        Stretch(icon.rectTransform, 9f);
        cell.icon = icon;

        cell.nameLabel = NewText("Name", rt, UiTheme.FontHeading, 22f, TextAlignmentOptions.BottomLeft, UiTheme.TextStrong, "氷槍");
        Place(cell.nameLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(84f, 0f), new Vector2(290f, 34f));
        cell.nameLabel.rectTransform.pivot = new Vector2(0f, 0f);
        cell.nameLabel.rectTransform.anchoredPosition = new Vector2(84f, 0f);
        cell.nameLabel.overflowMode = TextOverflowModes.Ellipsis;

        cell.tagLabel = NewText("Tag", rt, UiTheme.FontBody, 16f, TextAlignmentOptions.TopLeft, UiTheme.VoidLight, "魔力の技");
        Place(cell.tagLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(84f, -2f), new Vector2(290f, 24f));
        cell.tagLabel.rectTransform.pivot = new Vector2(0f, 1f);
        cell.tagLabel.rectTransform.anchoredPosition = new Vector2(84f, -2f);

        cell.stockValue = NewText("StockValue", rt, UiTheme.FontNumeric, 32f, TextAlignmentOptions.MidlineRight, UiTheme.Brass, "×3");
        Place(cell.stockValue.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(110f, 44f));
        cell.stockValue.rectTransform.pivot = new Vector2(1f, 0.5f);
        cell.stockValue.rectTransform.anchoredPosition = new Vector2(-18f, 0f);

        cell.dropHighlight = AddDropHighlight(rt);
        return cell;
    }

    static void BuildDetail(RectTransform panel, SkillPanelUI ui, Image equipment)
    {
        Image card = NewImage("SkillDetail", panel, equipment != null ? equipment.sprite : UiTheme.PanelBrass,
            equipment != null ? equipment.color : Color.white);
        card.type = equipment != null ? equipment.type : Image.Type.Sliced;
        card.raycastTarget = true;
        if (equipment != null)
            CopyRect(card.rectTransform, equipment.rectTransform);
        else
            Place(card.rectTransform, Vector2.one, Vector2.one, new Vector2(-56f, -3f), new Vector2(746f, 856f));

        RectTransform content = NewRect("Content", card.rectTransform);
        Stretch(content, 0f);
        ui.detailContent = content.gameObject;

        Image frame = NewImage("IconFrame", content, UiTheme.SlotSelected, Color.white);
        TopLeft(frame.rectTransform, 72f, -72f, 164f, 164f);
        ui.detailIconFrame = frame;
        Image icon = NewImage("Icon", frame.rectTransform, null, Color.white);
        icon.type = Image.Type.Simple;
        icon.preserveAspect = true;
        Stretch(icon.rectTransform, 18f);
        ui.detailIcon = icon;

        ui.detailName = NewText("Name", content, UiTheme.FontHeading, 40f, TextAlignmentOptions.BottomLeft, UiTheme.TextStrong, "火球");
        TopLeft(ui.detailName.rectTransform, 262f, -80f, 412f, 72f);
        ui.detailName.enableAutoSizing = true;
        ui.detailName.fontSizeMin = 24f;
        ui.detailName.fontSizeMax = 40f;

        ui.detailTag = NewText("Tag", content, UiTheme.FontBody, 21f, TextAlignmentOptions.TopLeft, UiTheme.VoidLight, "魔力の技   ·   ホイール I");
        TopLeft(ui.detailTag.rectTransform, 262f, -160f, 412f, 34f);
        ui.detailTag.enableAutoSizing = true;
        ui.detailTag.fontSizeMin = 15f;
        ui.detailTag.fontSizeMax = 21f;

        Image rule = NewImage("Rule", content, null, UiTheme.BrassDim);
        TopLeft(rule.rectTransform, 72f, -266f, 602f, 2f);

        ui.detailDescription = NewText("Description", content, UiTheme.FontBody, 23f, TextAlignmentOptions.TopLeft, UiTheme.TextBody,
            "業火のウィザードの火球。着弾すると爆ぜて、周りも巻き込む。");
        TopLeft(ui.detailDescription.rectTransform, 72f, -292f, 602f, 190f);
        ui.detailDescription.enableWordWrapping = true;
        ui.detailDescription.lineSpacing = 12f;

        BuildStatRow(content, "StockRow", -500f, "ストック", "×3", out ui.stockCaption, out ui.stockValue);

        // ホイールの枠を見ているとき: [これを使う] [控えに戻す]
        ui.useButton = BuildDetailButton(content, "UseButton", new Vector2(-150f, 72f), new Vector2(280f, 68f), UiTheme.Brass,
            "これを使う", UiTheme.TextOnBrass, out ui.useButtonPlate, out ui.useButtonLabel);
        ui.reserveButton = BuildDetailButton(content, "ReserveButton", new Vector2(150f, 72f), new Vector2(280f, 68f), UiTheme.SurfaceLight,
            "控えに戻す", UiTheme.BrassLight, out ui.reserveButtonPlate, out ui.reserveButtonLabel);

        // 控えを見ているとき: 入れ方の案内（掴んで、ホイールの枠に置く）
        RectTransform picker = NewRect("ReserveGuide", content);
        Place(picker, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 72f), new Vector2(602f, 110f));
        picker.pivot = new Vector2(0.5f, 0f);
        picker.anchoredPosition = new Vector2(0f, 72f);
        ui.pickerRoot = picker.gameObject;

        Image guideBg = NewImage("Plate", picker, UiTheme.Row, new Color(1f, 1f, 1f, 0.45f));
        Stretch(guideBg.rectTransform, 0f);
        ui.pickerCaption = NewText("Caption", picker, UiTheme.FontBody, 21f, TextAlignmentOptions.Center, UiTheme.TextSub,
            "クリックで掴んで、ホイールの枠でもう一度クリック");
        Stretch(ui.pickerCaption.rectTransform, 0f);
        ui.pickerCaption.rectTransform.offsetMin = new Vector2(24f, 8f);
        ui.pickerCaption.rectTransform.offsetMax = new Vector2(-24f, -8f);
        ui.pickerCaption.enableWordWrapping = true;
        picker.gameObject.SetActive(false);

        RectTransform empty = NewRect("Empty", card.rectTransform);
        Stretch(empty, 0f);
        ui.detailEmpty = empty.gameObject;
        ui.detailEmptyTitle = NewText("Title", empty, UiTheme.FontHeading, 34f, TextAlignmentOptions.Bottom, UiTheme.TextSub, "スキルなし");
        Place(ui.detailEmptyTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(560f, 60f));
        ui.detailEmptyBody = NewText("Body", empty, UiTheme.FontBody, 21f, TextAlignmentOptions.Top, UiTheme.TextMuted,
            "敵の魔法をドレインホールで吸うと、ここに溜まる。");
        Place(ui.detailEmptyBody.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -40f), new Vector2(560f, 120f));
        ui.detailEmptyBody.enableWordWrapping = true;
        empty.gameObject.SetActive(false);
    }

    static Button BuildDetailButton(RectTransform parent, string name, Vector2 pos, Vector2 size, Color plateColor,
        string label, Color labelColor, out Image plateOut, out TMP_Text labelOut)
    {
        Image plate = NewImage(name, parent, UiTheme.PlateCham, plateColor);
        Place(plate.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), pos, size);
        plate.rectTransform.pivot = new Vector2(0.5f, 0f);
        plate.rectTransform.anchoredPosition = pos;
        plate.raycastTarget = true;
        var button = plate.gameObject.AddComponent<Button>();
        button.targetGraphic = plate;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.9f, 0.9f, 0.9f, 1f);
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.72f, 0.72f, 0.72f, 1f);
        colors.disabledColor = Color.white;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        Image border = NewImage("Border", plate.rectTransform, UiTheme.FrameCham, UiTheme.BrassLight);
        Stretch(border.rectTransform, 0f);
        plateOut = plate;
        labelOut = NewText("Label", plate.rectTransform, UiTheme.FontBodyBold, 24f, TextAlignmentOptions.Center, labelColor, label);
        Stretch(labelOut.rectTransform, 0f);
        labelOut.enableAutoSizing = true;
        labelOut.fontSizeMin = 16f;
        labelOut.fontSizeMax = 24f;
        labelOut.rectTransform.offsetMin = new Vector2(14f, 0f);
        labelOut.rectTransform.offsetMax = new Vector2(-14f, 0f);
        return button;
    }

    static void BuildStatRow(RectTransform parent, string name, float y, string caption, string value,
        out TMP_Text captionLabel, out TMP_Text valueLabel)
    {
        Image bg = NewImage(name, parent, UiTheme.Row, new Color(1f, 1f, 1f, 0.55f));
        TopLeft(bg.rectTransform, 72f, y, 602f, 52f);

        captionLabel = NewText("Caption", bg.rectTransform, UiTheme.FontBody, 21f, TextAlignmentOptions.MidlineLeft, UiTheme.TextSub, caption);
        Stretch(captionLabel.rectTransform, 0f);
        captionLabel.rectTransform.offsetMin = new Vector2(22f, 0f);
        captionLabel.rectTransform.offsetMax = new Vector2(-260f, 0f);

        valueLabel = NewText("Value", bg.rectTransform, UiTheme.FontNumeric, 28f, TextAlignmentOptions.MidlineRight, UiTheme.Brass, value);
        Place(valueLabel.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-22f, 0f), new Vector2(260f, 46f));
        valueLabel.rectTransform.pivot = new Vector2(1f, 0.5f);
        valueLabel.rectTransform.anchoredPosition = new Vector2(-22f, 0f);
    }

    // ── 小道具 ─────────────────────────────

    static Transform FindDeep(Transform root, string name)
    {
        if (root == null)
            return null;
        if (root.name == name)
            return root;
        foreach (Transform child in root)
        {
            Transform found = FindDeep(child, name);
            if (found != null)
                return found;
        }
        return null;
    }

    static T GetOrAdd<T>(GameObject go) where T : Component =>
        go.TryGetComponent(out T existing) ? existing : go.AddComponent<T>();

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    static RectTransform Recreate(Transform parent, string name)
    {
        Transform old = parent.Find(name);
        if (old != null)
            Object.DestroyImmediate(old.gameObject);
        return NewRect(name, parent);
    }

    static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
    {
        RectTransform rt = NewRect(name, parent);
        rt.gameObject.AddComponent<CanvasRenderer>();
        var image = rt.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static TMP_Text NewText(string name, Transform parent, TMP_FontAsset font, float size, TextAlignmentOptions align, Color color, string sample)
    {
        RectTransform rt = NewRect(name, parent);
        rt.gameObject.AddComponent<CanvasRenderer>();
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null)
            text.font = font;
        text.fontSize = size;
        text.alignment = align;
        text.color = color;
        text.text = sample;
        text.enableWordWrapping = false;
        text.raycastTarget = false;
        return text;
    }

    static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(anchorMin.x == anchorMax.x ? anchorMin.x : 0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    static void TopLeft(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    static void CopyRect(RectTransform dst, RectTransform src)
    {
        dst.anchorMin = src.anchorMin;
        dst.anchorMax = src.anchorMax;
        dst.pivot = src.pivot;
        dst.anchoredPosition = src.anchoredPosition;
        dst.sizeDelta = src.sizeDelta;
        dst.localScale = Vector3.one;
    }
}
