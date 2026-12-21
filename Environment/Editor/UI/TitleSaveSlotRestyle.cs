#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// タイトルのセーブ選択画面を組み直す（2026-10-14）。メニュー: RogueAI / UI / Restyle Save Slots (UiTheme)。
/// TitleScene を開いた状態で実行する。何度実行しても同じ結果。
///
/// 方針（R.E.P.O. のセーブ画面を参考）: 文字を大きく・数を絞る。小さいマスを並べず、記録は「項目名 …… 値」の 1 行ずつ。
///   左: SLOT 01 ／ 第 N 層（特大）＋状態 ／ 死亡回数の赤いブロック ／ プレイ時間・最終プレイ
///   右: 記録の一覧（7 行）
///   下: 操作ガイド（左）／ 続きから・削除（右）
/// </summary>
public static class TitleSaveSlotRestyle
{
    const string MenuPath = "RogueAI/UI/Restyle Save Slots (UiTheme)";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";

    const float ContentW = 1280f, ContentH = 820f;
    const float CardW = 1200f, CardH = 580f, CardTop = -100f;
    const float Pad = 56f;
    const float LeftW = 470f;
    const float RightX = Pad + LeftW + 72f;          // 598
    const float RightW = CardW - Pad - RightX;       // 546
    const float RowTop = -74f, RowH = 52f;
    const float FooterY = -486f, FooterH = 64f;

    [MenuItem(MenuPath)]
    static void RunFromMenu()
    {
        EditorUtility.DisplayDialog("Restyle Save Slots", Run(), "OK");
    }

    public static string Run()
    {
        Scene scene = SceneManager.GetSceneByPath(TitleScenePath);
        if (!scene.IsValid() || !scene.isLoaded)
            return "TitleScene を開いてから実行してください。";

        int rows = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (TitleSaveSlotPanelUI panel in root.GetComponentsInChildren<TitleSaveSlotPanelUI>(true))
                rows += RestylePanel(panel);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        return "セーブ選択画面を組み直しました（行 " + rows + "）。シーンを保存してください。";
    }

    static int RestylePanel(TitleSaveSlotPanelUI panel)
    {
        Undo.RegisterFullObjectHierarchyUndo(panel.gameObject, "Restyle Save Slots");

        // 暗幕。色空間が Linear なので UI の黒は数値より薄く見える。0.96 で背景がうっすら残る程度。
        Image dim = panel.GetComponent<Image>();
        if (dim != null)
        {
            dim.sprite = null;
            dim.color = new Color(0.035f, 0.028f, 0.024f, 0.96f);
        }

        RectTransform content = (RectTransform)panel.transform.Find("Content");
        content.sizeDelta = new Vector2(ContentW, ContentH);

        var title = content.Find("Title")?.GetComponent<TMP_Text>();
        if (title != null)
        {
            Place((RectTransform)title.transform, new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(CardW, 72f), new Vector2(0.5f, 1f));
            UiThemeStyler.StyleHeading(title, 44f);
            title.alignment = TextAlignmentOptions.Center;
            title.characterSpacing = 8f;
        }
        Image rule = Ensure<Image>(content, "TitleRule");
        UiThemeStyler.StyleRule(rule);
        rule.raycastTarget = false;
        Place(rule.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -78f), new Vector2(380f, 2f), new Vector2(0.5f, 0.5f));
        for (int side = -1; side <= 1; side += 2)
        {
            Image d = Ensure<Image>(content, side < 0 ? "TitleRuleDiamondL" : "TitleRuleDiamondR");
            d.sprite = UiTheme.Diamond;
            d.color = UiTheme.Brass;
            d.raycastTarget = false;
            d.preserveAspect = true;
            Place(d.rectTransform, new Vector2(0.5f, 1f), new Vector2(side * 196f, -78f), new Vector2(12f, 12f), new Vector2(0.5f, 0.5f));
        }
        Image mid = Ensure<Image>(content, "TitleRuleDiamondC");
        mid.sprite = UiTheme.DiamondFrame != null ? UiTheme.DiamondFrame : UiTheme.Diamond;
        mid.color = UiTheme.BrassLight;
        mid.raycastTarget = false;
        mid.preserveAspect = true;
        Place(mid.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -78f), new Vector2(16f, 16f), new Vector2(0.5f, 0.5f));

        Button close = content.Find("CloseButton")?.GetComponent<Button>();
        if (close != null)
        {
            Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(300f, 68f), new Vector2(0.5f, 0f));
            UiThemeStyler.StyleButton(close, UiThemeButton.Variant.Normal, 26f, headingFont: true);
        }

        int count = 0;
        foreach (TitleSaveSlotRowUI row in content.GetComponentsInChildren<TitleSaveSlotRowUI>(true))
        {
            RestyleRow(row);
            count++;
        }
        return count;
    }

    static void RestyleRow(TitleSaveSlotRowUI row)
    {
        RectTransform card = (RectTransform)row.transform;
        Place(card, new Vector2(0.5f, 1f), new Vector2(0f, CardTop), new Vector2(CardW, CardH), new Vector2(0.5f, 1f));
        UiThemeStyler.StylePanel(card.GetComponent<Image>(), 0.98f);

        var so = new SerializedObject(row);
        Button play = so.FindProperty("actionButton").objectReferenceValue as Button;
        Button del = so.FindProperty("deleteButton").objectReferenceValue as Button;
        Button toggle = so.FindProperty("guideToggleButton").objectReferenceValue as Button;
        Button reset = so.FindProperty("guideResetButton").objectReferenceValue as Button;
        var progress = so.FindProperty("guideProgressText").objectReferenceValue as TMP_Text;

        // 前の版の部品は全部隠す。使う物だけ下で出し直す（Ensure が表示を戻す）。
        var keep = new HashSet<Transform>();
        foreach (Component c in new Component[] { play, del, toggle, reset, progress })
            if (c != null) keep.Add(c.transform);
        foreach (Transform child in card)
            if (!keep.Contains(child)) child.gameObject.SetActive(false);

        // ---------------------------------------------------------------- 左
        TMP_Text slotTag = EnsureText(card, "SlotTag");
        PlaceTL(slotTag.rectTransform, Pad, -40f, LeftW, 24f);
        UiTheme.StyleNumeric(slotTag, UiTheme.Brass);
        slotTag.fontSize = 18f;
        slotTag.characterSpacing = 20f;
        slotTag.alignment = TextAlignmentOptions.MidlineLeft;
        slotTag.text = "SLOT 01";

        TMP_Text header = EnsureText(card, "Header");
        PlaceTL(header.rectTransform, Pad, -66f, LeftW, 84f);
        UiThemeStyler.StyleHeading(header, 64f);
        header.color = UiTheme.TextStrong;
        header.alignment = TextAlignmentOptions.BottomLeft;
        header.richText = true;
        header.textWrappingMode = TextWrappingModes.NoWrap;
        header.enableAutoSizing = true;
        header.fontSizeMin = 40f;
        header.fontSizeMax = 64f;
        header.text = "第 5 層";

        // 死亡回数のブロック
        RectTransform hero = Ensure<RectTransform>(card, "DeathBlock");
        PlaceTL(hero, Pad, -176f, LeftW, 168f);
        Image heroPlate = Ensure<Image>(card, "DeathBlock");
        heroPlate.sprite = UiTheme.PlateCham;
        heroPlate.type = Image.Type.Sliced;
        heroPlate.color = new Color(0.32f, 0.09f, 0.07f, 0.9f);
        heroPlate.raycastTarget = false;
        Image heroFrame = Ensure<Image>(hero, "Frame");
        Stretch(heroFrame.rectTransform);
        heroFrame.sprite = UiTheme.FrameCham;
        heroFrame.type = Image.Type.Sliced;
        heroFrame.color = UiTheme.WithAlpha(UiTheme.Hp, 0.95f);
        heroFrame.raycastTarget = false;

        TMP_Text heroLabel = EnsureText(hero, "Label");
        PlaceTL(heroLabel.rectTransform, 28f, -22f, 200f, 32f);
        UiThemeStyler.StyleBody(heroLabel, UiTheme.HpLight, bold: true);
        heroLabel.fontSize = 24f;
        heroLabel.alignment = TextAlignmentOptions.MidlineLeft;
        heroLabel.text = "死亡回数";

        TMP_Text heroValue = EnsureText(hero, "Value");
        // 自動縮小は使わない（書体の行の高さが大きく、枠に収めようとして半分ほどに縮んでいた）。
        PlaceTL(heroValue.rectTransform, 26f, -46f, LeftW - 52f, 84f);
        UiThemeStyler.StyleBody(heroValue, UiTheme.TextStrong, bold: true);
        heroValue.fontSize = 72f;
        heroValue.verticalAlignment = VerticalAlignmentOptions.Middle;
        heroValue.overflowMode = TextOverflowModes.Overflow;
        heroValue.alignment = TextAlignmentOptions.MidlineLeft;
        heroValue.textWrappingMode = TextWrappingModes.NoWrap;
        heroValue.text = "17";

        TMP_Text heroSub = EnsureText(hero, "Sub");
        PlaceTL(heroSub.rectTransform, 28f, -128f, LeftW - 56f, 28f);
        UiThemeStyler.StyleBody(heroSub, new Color(0.93f, 0.80f, 0.76f, 1f));
        heroSub.fontSize = 21f;
        heroSub.alignment = TextAlignmentOptions.MidlineLeft;
        heroSub.textWrappingMode = TextWrappingModes.NoWrap;
        heroSub.text = "18 回目の命　・　今の命 21:52";

        TMP_Text sub = EnsureText(card, "Sub");
        PlaceTL(sub.rectTransform, Pad, -368f, LeftW, 76f);
        UiThemeStyler.StyleBody(sub, UiTheme.TextBody);
        sub.fontSize = 24f;
        sub.lineSpacing = 12f;
        sub.alignment = TextAlignmentOptions.TopLeft;
        sub.text = "プレイ時間　4:23:41\n最終プレイ　10/14 04:13";

        // 縦の仕切り
        Image divider = Ensure<Image>(card, "Divider");
        divider.sprite = null;
        divider.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.6f);
        divider.raycastTarget = false;
        PlaceTL(divider.rectTransform, RightX - 36f, -44f, 1f, 410f);

        // ---------------------------------------------------------------- 右: 記録の一覧
        RectTransform records = Ensure<RectTransform>(card, "Records");
        PlaceTL(records, 0f, 0f, CardW, CardH);

        TMP_Text recTitle = EnsureText(records, "Caption");
        PlaceTL(recTitle.rectTransform, RightX, -40f, RightW, 24f);
        UiTheme.StyleNumeric(recTitle, UiTheme.Brass);
        recTitle.fontSize = 18f;
        recTitle.characterSpacing = 20f;
        recTitle.alignment = TextAlignmentOptions.MidlineLeft;
        recTitle.text = "RECORDS";

        int n = TitleSaveSlotRowUI.StatKeys.Length;
        var labels = new TMP_Text[n];
        var values = new TMP_Text[n];
        for (int i = 0; i < n; i++)
        {
            float y = RowTop - i * RowH;
            RectTransform line = Ensure<RectTransform>(records, "Row" + i);
            PlaceTL(line, RightX, y, RightW, RowH);

            Image sep = Ensure<Image>(line, "Sep");
            sep.sprite = null;
            sep.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.35f);
            sep.raycastTarget = false;
            PlaceTL(sep.rectTransform, 0f, -RowH + 1f, RightW, 1f);

            bool isLast = i == n - 1;   // 最後の死
            TMP_Text label = EnsureText(line, "Label");
            PlaceTL(label.rectTransform, 0f, 0f, 190f, RowH);
            UiThemeStyler.StyleBody(label, UiTheme.TextSub);
            label.fontSize = 23f;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.text = TitleSaveSlotRowUI.StatKeys[i];

            TMP_Text value = EnsureText(line, "Value");
            PlaceTL(value.rectTransform, 190f, 0f, RightW - 190f, RowH);
            UiThemeStyler.StyleBody(value, isLast ? UiTheme.HpLight : UiTheme.TextStrong, bold: true);
            value.fontSize = isLast ? 22f : 28f;
            value.enableAutoSizing = true;
            value.fontSizeMin = 16f;
            value.fontSizeMax = isLast ? 22f : 28f;
            value.alignment = TextAlignmentOptions.MidlineRight;
            value.textWrappingMode = TextWrappingModes.NoWrap;
            value.overflowMode = TextOverflowModes.Ellipsis;
            value.text = "0";

            labels[i] = label;
            values[i] = value;
        }

        // ---------------------------------------------------------------- 下
        Image footerRule = Ensure<Image>(card, "FooterRule");
        footerRule.sprite = null;
        footerRule.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.6f);
        footerRule.raycastTarget = false;
        PlaceTL(footerRule.rectTransform, Pad, FooterY + 22f, CardW - Pad * 2f, 1f);

        TMP_Text guideCaption = EnsureText(card, "GuideCaption");
        PlaceTL(guideCaption.rectTransform, Pad, FooterY, 130f, FooterH);
        UiThemeStyler.StyleBody(guideCaption, UiTheme.TextSub);
        guideCaption.fontSize = 20f;
        guideCaption.alignment = TextAlignmentOptions.MidlineLeft;
        guideCaption.text = "操作ガイド";

        if (toggle != null)
        {
            PlaceTL((RectTransform)toggle.transform, Pad + 130f, FooterY - 8f, 170f, 48f);
            UiThemeStyler.StyleButton(toggle, UiThemeButton.Variant.Normal, 19f);
        }
        if (reset != null)
        {
            PlaceTL((RectTransform)reset.transform, Pad + 312f, FooterY - 8f, 110f, 48f);
            UiThemeStyler.StyleButton(reset, UiThemeButton.Variant.Quiet, 17f);
        }
        if (progress != null)
        {
            PlaceTL(progress.rectTransform, Pad + 432f, FooterY, 100f, FooterH);
            UiThemeStyler.StyleBody(progress, UiTheme.TextSub, bold: true);
            progress.fontSize = 20f;
            progress.alignment = TextAlignmentOptions.MidlineLeft;
        }

        TMP_Text actionLabel = null;
        if (play != null)
        {
            PrepareTextButton(play, out actionLabel);
            PlaceTL((RectTransform)play.transform, CardW - Pad - 340f, FooterY, 340f, FooterH);
            UiThemeStyler.StyleButton(play, UiThemeButton.Variant.Accent, 30f, headingFont: true);
            actionLabel.characterSpacing = 6f;
            actionLabel.text = "続きから";
        }
        TMP_Text deleteLabel = null;
        if (del != null)
        {
            PrepareTextButton(del, out deleteLabel);
            PlaceTL((RectTransform)del.transform, CardW - Pad - 340f - 16f - 190f, FooterY, 190f, FooterH);
            UiThemeStyler.StyleButton(del, UiThemeButton.Variant.Quiet, 22f);
            deleteLabel.text = "削除";
        }
        foreach (Component c in new Component[] { toggle, reset, progress, play, del })
            if (c != null) c.transform.SetAsLastSibling();

        // ---------------------------------------------------------------- 参照
        so.FindProperty("slotTagText").objectReferenceValue = slotTag;
        so.FindProperty("headerText").objectReferenceValue = header;
        so.FindProperty("subText").objectReferenceValue = sub;
        so.FindProperty("statsRoot").objectReferenceValue = records.gameObject;
        so.FindProperty("heroLabel").objectReferenceValue = heroLabel;
        so.FindProperty("heroValue").objectReferenceValue = heroValue;
        so.FindProperty("heroSub").objectReferenceValue = heroSub;
        SetArray(so.FindProperty("statLabels"), labels);
        SetArray(so.FindProperty("statValues"), values);
        so.FindProperty("lastDeathText").objectReferenceValue = null;   // 一覧の最後の行に入れた
        so.FindProperty("actionLabel").objectReferenceValue = actionLabel;
        so.FindProperty("deleteLabel").objectReferenceValue = deleteLabel;
        so.FindProperty("guideCaption").objectReferenceValue = guideCaption;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void PrepareTextButton(Button button, out TMP_Text label)
    {
        UiTextMenuButton menuStyle = button.GetComponent<UiTextMenuButton>();
        if (menuStyle != null)
            Undo.DestroyObjectImmediate(menuStyle);
        foreach (Transform child in button.transform)
        {
            if (child.name != UiThemeStyler.FrameChildName && child.name != "Label" && child.GetComponent<Image>() != null)
                child.gameObject.SetActive(false);
        }
        label = EnsureText(button.transform, "Label");
        Stretch(label.rectTransform);
        label.raycastTarget = false;
        button.GetComponent<Image>().color = Color.white;
    }

    // ------------------------------------------------------------ 道具

    static T Ensure<T>(Transform parent, string name) where T : Component
    {
        Transform t = parent.Find(name);
        GameObject go;
        if (t == null)
        {
            go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            Undo.RegisterCreatedObjectUndo(go, "Restyle Save Slots");
            go.transform.SetParent(parent, false);
        }
        else
        {
            go = t.gameObject;
        }
        go.SetActive(true);
        T c = go.GetComponent<T>();
        if (c == null)
            c = go.AddComponent<T>();
        return c;
    }

    static TMP_Text EnsureText(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        if (t != null && t.GetComponent<TMP_Text>() != null)
        {
            t.gameObject.SetActive(true);
            TMP_Text existing = t.GetComponent<TMP_Text>();
            existing.enableAutoSizing = false;
            existing.characterSpacing = 0f;
            existing.lineSpacing = 0f;
            return existing;
        }
        TextMeshProUGUI text = Ensure<TextMeshProUGUI>(parent, name);
        text.raycastTarget = false;
        return text;
    }

    static void Place(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size, Vector2 pivot)
    {
        r.anchorMin = anchor;
        r.anchorMax = anchor;
        r.pivot = pivot;
        r.anchoredPosition = pos;
        r.sizeDelta = size;
        r.localScale = Vector3.one;
    }

    static void PlaceTL(RectTransform r, float x, float y, float w, float h) =>
        Place(r, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, h), new Vector2(0f, 1f));

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
        r.localScale = Vector3.one;
    }

    static void SetArray(SerializedProperty prop, TMP_Text[] items)
    {
        prop.arraySize = items.Length;
        for (int i = 0; i < items.Length; i++)
            prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
    }
}
#endif
