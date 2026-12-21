using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 「一般」「音量」タブの行（スライダー・選択ボタン）を、キーコンフィグの行と同じ体裁にそろえる。
///
/// <para>
/// これらの行は手置きのまま残っていて、キーコンフィグ側だけが整形されていた。結果、
/// ・スライダーが Unity 既定の白いバーのまま、行いっぱいに伸びて数値が遠くに離れる
/// ・選択ボタン（日本語／English など）は行の右端に寄り、スライダーと列がそろわない
/// ・行の縞模様が無いので、どこまでが 1 行なのか分からない
/// という「作りかけ」の見え方になっていた。
/// </para>
///
/// <para>
/// 列の基準はキーコンフィグと同じ。ラベル 380 → 操作列（スライダー 420／選択ボタン 152×2）→ 数値。
/// </para>
/// </summary>
public static class SettingsPanelValueRowsPolishSetup
{
    const string Menu = "RogueAI/UI/Polish Settings Rows (General + Audio)";

    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string SettingsPanelPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/SettingsPanel.prefab";

    const float SliderColumnWidth = 420f;
    const float SliderHeight = 44f;
    const float TrackHeight = 10f;
    const float HandleSize = 24f;
    const float ValueLabelWidth = 150f;
    const float SegmentButtonWidth = SettingsPanelTheme.SegmentButtonWidth; // 152
    const float SegmentButtonHeight = 44f;

    static readonly Color RowEven = new Color(1f, 1f, 1f, 0.028f);
    static readonly Color RowOdd = new Color(1f, 1f, 1f, 0.065f);
    static readonly Color TrackColor = new Color(0.16f, 0.19f, 0.24f, 1f);
    static readonly Color FillColor = SettingsPanelTheme.TabActive;          // 金
    static readonly Color HandleColor = new Color(1f, 0.96f, 0.86f, 1f);
    static readonly Color ValueColor = new Color(0.96f, 0.78f, 0.28f, 1f);   // 数値も金で、バーと対で読ませる

    // 選択ボタン: 青 → タブと同じ金へ。選択中は暗い文字で塗りを主役にする。
    static readonly Color SegmentSelected = SettingsPanelTheme.TabActive;
    static readonly Color SegmentUnselected = new Color(0.21f, 0.27f, 0.34f, 1f);
    static readonly Color SegmentHover = new Color(0.28f, 0.35f, 0.43f, 1f);
    static readonly Color SegmentSelectedLabel = new Color(0.07f, 0.09f, 0.12f, 1f);
    static readonly Color SegmentUnselectedLabel = new Color(0.78f, 0.80f, 0.84f, 1f);

    [MenuItem(Menu, false, 27)]
    public static void PolishAll()
    {
        int rows = 0;
        rows += PolishPrefab(MainCanvasPrefabPath);
        rows += PolishPrefab(SettingsPanelPrefabPath);
        Debug.Log($"[SettingsPanelValueRowsPolishSetup] 整えた行: {rows}");
    }

    static int PolishPrefab(string prefabPath)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null)
            return 0;

        int rows = 0;
        try
        {
            rows += PolishPanel(FindDeep(root.transform, "GeneralPanel"));
            rows += PolishPanel(FindDeep(root.transform, "AudioPanel"));
            rows += PolishPanel(FindDeep(root.transform, "PlayPanel"));

            if (rows > 0)
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        return rows;
    }

    static int PolishPanel(Transform panel)
    {
        if (panel == null)
            return 0;

        Transform content = FindDeep(panel, "Content");
        if (content == null)
            return 0;

        int index = 0;
        for (int i = 0; i < content.childCount; i++)
        {
            Transform row = content.GetChild(i);
            if (!row.name.StartsWith("SettingRow_"))
                continue;

            PolishRow(row, index++);
        }

        EditorUtility.SetDirty(panel.gameObject);
        return index;
    }

    static void PolishRow(Transform row, int index)
    {
        if (row is not RectTransform rowRt)
            return;

        // 行の器。縞模様が無いと、行の切れ目が読めない。
        Image background = row.GetComponentOrNull<Image>() ?? row.gameObject.AddComponent<Image>();
        Color stripe = index % 2 == 0 ? RowEven : RowOdd;
        background.color = stripe;
        background.sprite = null;
        // ホバーを拾うために当たり判定を持たせる。スライダーやボタンは手前なので邪魔しない。
        background.raycastTarget = true;

        // パッドの選択色・マウスのホバー色を、その行の縞模様を基準に置き直す。
        // ここを既定のままにすると、選択が外れたときに **縞模様ごと透明に塗り潰される。**
        SettingsRowNav nav = row.GetComponent<SettingsRowNav>();
        if (nav != null)
        {
            SerializedObject navSo = new SerializedObject(nav);
            navSo.FindProperty("highlightImage").objectReferenceValue = background;
            navSo.FindProperty("normalColor").colorValue = stripe;
            navSo.FindProperty("selectedColor").colorValue = Brighten(stripe, 0.16f);
            SerializedProperty hover = navSo.FindProperty("hoverColor");
            if (hover != null)
                hover.colorValue = Brighten(stripe, 0.07f);
            navSo.ApplyModifiedPropertiesWithoutUndo();
        }

        HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
        if (layout != null)
        {
            layout.spacing = 16f;
            layout.padding = new RectOffset(20, 20, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
        }

        LayoutElement rowElement = row.GetComponentOrNull<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
        rowElement.minHeight = SettingsPanelTheme.RowHeight;
        rowElement.preferredHeight = SettingsPanelTheme.RowHeight;
        rowElement.flexibleWidth = 1f;
        rowRt.sizeDelta = new Vector2(rowRt.sizeDelta.x, SettingsPanelTheme.RowHeight);

        for (int i = 0; i < row.childCount; i++)
        {
            Transform child = row.GetChild(i);
            if (child.name == "GamepadSelectionOutline")
                continue;

            if (child.GetComponent<Slider>() != null)
            {
                PolishSlider(child);
                continue;
            }

            if (child.name == "SegmentGroup" || child.name == "SegmentedControl")
            {
                PolishSegmentGroup(child);
                continue;
            }

            if (child.name == "ValueLabel")
            {
                PolishValueLabel(child);
                continue;
            }

            if (child.GetComponent<TMP_Text>() != null)
                PolishRowLabel(child);
        }

        PolishSegmentLogicColors(row);
        LayoutRebuilder.ForceRebuildLayoutImmediate(rowRt);
    }

    static void PolishRowLabel(Transform label)
    {
        if (label is not RectTransform labelRt)
            return;

        LayoutElement element = label.GetComponentOrNull<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
        element.minWidth = SettingsPanelLayout.LabelWidth;
        element.preferredWidth = SettingsPanelLayout.LabelWidth;
        element.flexibleWidth = 0f;
        element.minHeight = SettingsPanelTheme.RowHeight;
        element.preferredHeight = SettingsPanelTheme.RowHeight;
        labelRt.sizeDelta = new Vector2(SettingsPanelLayout.LabelWidth, SettingsPanelTheme.RowHeight);

        TMP_Text text = label.GetComponent<TMP_Text>();
        if (text == null)
            return;

        text.fontSize = SettingsPanelTheme.RowLabelFontSize;
        text.color = SettingsPanelTheme.RowLabel;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.margin = Vector4.zero;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
    }

    static void PolishValueLabel(Transform value)
    {
        if (value is not RectTransform valueRt)
            return;

        LayoutElement element = value.GetComponentOrNull<LayoutElement>() ?? value.gameObject.AddComponent<LayoutElement>();
        element.minWidth = ValueLabelWidth;
        element.preferredWidth = ValueLabelWidth;
        element.flexibleWidth = 0f;
        element.minHeight = SettingsPanelTheme.RowHeight;
        element.preferredHeight = SettingsPanelTheme.RowHeight;
        valueRt.sizeDelta = new Vector2(ValueLabelWidth, SettingsPanelTheme.RowHeight);

        TMP_Text text = value.GetComponent<TMP_Text>();
        if (text == null)
            return;

        // バーのすぐ右に置く。行の右端に飛ばすと、どのバーの数字か目で追うことになる。
        text.fontSize = SettingsPanelTheme.RowControlFontSize;
        text.color = ValueColor;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.margin = Vector4.zero;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
    }

    static void PolishSlider(Transform sliderTr)
    {
        if (sliderTr is not RectTransform sliderRt)
            return;

        Slider slider = sliderTr.GetComponent<Slider>();

        LayoutElement element = sliderTr.GetComponentOrNull<LayoutElement>() ?? sliderTr.gameObject.AddComponent<LayoutElement>();
        element.minWidth = SliderColumnWidth;
        element.preferredWidth = SliderColumnWidth;
        element.flexibleWidth = 0f;
        element.minHeight = SliderHeight;
        element.preferredHeight = SliderHeight;
        element.flexibleHeight = 0f;
        sliderRt.sizeDelta = new Vector2(SliderColumnWidth, SliderHeight);

        // 溝: 細い角丸。行いっぱいの太い白バーをやめる。
        Transform background = sliderTr.Find("Background");
        if (background is RectTransform backgroundRt)
        {
            backgroundRt.anchorMin = new Vector2(0f, 0.5f);
            backgroundRt.anchorMax = new Vector2(1f, 0.5f);
            backgroundRt.pivot = new Vector2(0.5f, 0.5f);
            backgroundRt.anchoredPosition = Vector2.zero;
            backgroundRt.sizeDelta = new Vector2(0f, TrackHeight);

            Image image = background.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = BuiltinSprite("UI/Skin/UISprite.psd");
                image.type = Image.Type.Sliced;
                image.color = TrackColor;
            }
        }

        // 現在値の塗り
        Transform fillArea = sliderTr.Find("Fill Area");
        if (fillArea is RectTransform fillAreaRt)
        {
            fillAreaRt.anchorMin = new Vector2(0f, 0.5f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.5f);
            fillAreaRt.pivot = new Vector2(0.5f, 0.5f);
            fillAreaRt.anchoredPosition = Vector2.zero;
            fillAreaRt.sizeDelta = new Vector2(-HandleSize, TrackHeight);
        }

        Transform fill = fillArea != null ? fillArea.Find("Fill") : null;
        if (fill is RectTransform fillRt)
        {
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.offsetMin = new Vector2(-HandleSize * 0.5f, 0f);
            fillRt.offsetMax = new Vector2(HandleSize * 0.5f, 0f);

            Image image = fill.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = BuiltinSprite("UI/Skin/UISprite.psd");
                image.type = Image.Type.Sliced;
                image.color = FillColor;
            }

            if (slider != null)
                slider.fillRect = fillRt;
        }

        // つまみ
        // Slider は毎フレーム、つまみの縦アンカーを 0〜1 に塗り替える（横だけを値で動かす作り）。
        // つまり**つまみの高さ＝この枠の高さ**になるので、枠そのものを丸の直径にしておく。
        // ここを行の高さのままにすると、丸ではなく縦長の楕円になる。
        Transform handleArea = sliderTr.Find("Handle Slide Area");
        if (handleArea is RectTransform handleAreaRt)
        {
            handleAreaRt.anchorMin = new Vector2(0f, 0.5f);
            handleAreaRt.anchorMax = new Vector2(1f, 0.5f);
            handleAreaRt.pivot = new Vector2(0.5f, 0.5f);
            handleAreaRt.anchoredPosition = Vector2.zero;
            handleAreaRt.sizeDelta = new Vector2(-HandleSize, HandleSize);
        }

        Transform handle = handleArea != null ? handleArea.Find("Handle") : null;
        if (handle is RectTransform handleRt)
        {
            handleRt.anchorMin = new Vector2(0f, 0.5f);
            handleRt.anchorMax = new Vector2(0f, 0.5f);
            handleRt.pivot = new Vector2(0.5f, 0.5f);
            handleRt.sizeDelta = new Vector2(HandleSize, HandleSize);

            Image image = handle.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = BuiltinSprite("UI/Skin/Knob.psd");
                image.type = Image.Type.Simple;
                image.color = Color.white;

                if (slider != null)
                {
                    slider.handleRect = handleRt;
                    slider.targetGraphic = image;
                }
            }
        }

        if (slider == null)
            return;

        slider.direction = Slider.Direction.LeftToRight;
        slider.transition = Selectable.Transition.ColorTint;

        ColorBlock colors = slider.colors;
        colors.normalColor = HandleColor;
        colors.highlightedColor = Color.white;
        colors.pressedColor = FillColor;
        colors.selectedColor = HandleColor;
        colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        slider.colors = colors;
    }

    static void PolishSegmentGroup(Transform group)
    {
        if (group is not RectTransform groupRt)
            return;

        HorizontalLayoutGroup layout = group.GetComponent<HorizontalLayoutGroup>();
        if (layout != null)
        {
            layout.spacing = SettingsPanelTheme.SegmentSpacing;
            // 右端に寄せると、上のスライダーと列がそろわない。左そろえで「操作列」を作る。
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }

        LayoutElement element = group.GetComponentOrNull<LayoutElement>() ?? group.gameObject.AddComponent<LayoutElement>();
        element.minWidth = SliderColumnWidth;
        element.preferredWidth = SliderColumnWidth;
        element.flexibleWidth = 0f;
        element.minHeight = SegmentButtonHeight;
        element.preferredHeight = SegmentButtonHeight;
        groupRt.sizeDelta = new Vector2(SliderColumnWidth, SegmentButtonHeight);

        for (int i = 0; i < group.childCount; i++)
        {
            Transform option = group.GetChild(i);
            if (option is not RectTransform optionRt)
                continue;

            LayoutElement optionElement = option.GetComponentOrNull<LayoutElement>() ?? option.gameObject.AddComponent<LayoutElement>();
            optionElement.minWidth = SegmentButtonWidth;
            optionElement.preferredWidth = SegmentButtonWidth;
            optionElement.flexibleWidth = 0f;
            optionElement.minHeight = SegmentButtonHeight;
            optionElement.preferredHeight = SegmentButtonHeight;
            optionElement.flexibleHeight = 0f;
            optionRt.sizeDelta = new Vector2(SegmentButtonWidth, SegmentButtonHeight);

            Image image = option.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = BuiltinSprite("UI/Skin/UISprite.psd");
                image.type = Image.Type.Sliced;
            }

            TMP_Text label = option.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.fontSize = SettingsPanelTheme.RowControlFontSize;
                label.alignment = TextAlignmentOptions.Center;
            }
        }
    }

    /// <summary>
    /// 選択色は各行のスクリプトが毎回塗り直すので、シリアライズ済みの値そのものを書き換える。
    /// 青 1 色だけ浮いていたのを、タブと同じ金にそろえる。
    /// </summary>
    static void PolishSegmentLogicColors(Transform row)
    {
        foreach (MonoBehaviour logic in row.GetComponents<MonoBehaviour>())
        {
            if (logic == null)
                continue;

            SerializedObject so = new SerializedObject(logic);
            SerializedProperty selected = so.FindProperty("selectedModeColor");
            if (selected == null)
                continue;

            selected.colorValue = SegmentSelected;
            SetColor(so, "unselectedModeColor", SegmentUnselected);
            SetColor(so, "unselectedHoverColor", SegmentHover);
            SetColor(so, "selectedLabelColor", SegmentSelectedLabel);
            SetColor(so, "unselectedLabelColor", SegmentUnselectedLabel);
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    static void SetColor(SerializedObject so, string propertyName, Color color)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.colorValue = color;
    }

    static Color Brighten(Color baseColor, float addedAlpha) =>
        new Color(1f, 1f, 1f, Mathf.Clamp01(baseColor.a + addedAlpha));

    static Sprite BuiltinSprite(string path)
    {
        Sprite sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>(path);
        if (sprite == null)
            Debug.LogWarning($"[SettingsPanelValueRowsPolishSetup] 組み込みスプライトが見つかりません: {path}");

        return sprite;
    }

    static Transform FindDeep(Transform parent, string objectName)
    {
        if (parent == null)
            return null;

        if (parent.name == objectName)
            return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform found = FindDeep(parent.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
