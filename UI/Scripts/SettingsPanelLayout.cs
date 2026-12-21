using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Valorant 風設定パネルの寸法・レイアウト。
/// 上部横タブ + 全幅コンテンツ + スクロール範囲制限。
/// </summary>
public static class SettingsPanelLayout
{
    public const float DialogWidth = 1100f;
    public const float DialogHeight = 640f;
    public const float HeaderHeight = 0f;
    public const float TabBarHeight = SettingsPanelTheme.TabBarHeight;
    public const float TabDividerHeight = SettingsPanelTheme.TabDividerHeight;
    public const float RowHeight = SettingsPanelTheme.RowHeight;
    public const float LabelWidth = 380f;
    public const float ModeButtonWidth = SettingsPanelTheme.SegmentButtonWidth;
    public const float ModeButtonHeight = SettingsPanelTheme.SegmentButtonHeight;
    public const float ContentPaddingH = SettingsPanelTheme.ContentPaddingH;
    public const float ContentPaddingV = SettingsPanelTheme.ContentPaddingV;
    public const float RowSpacing = SettingsPanelTheme.RowSpacing;

    // 旧シェル互換
    public const float ShellPadding = 0f;
    public const float TabColumnWidth = 168f;
    public const float ColumnGap = 8f;
    public const float TabHeight = TabBarHeight;

    public static float ContentAreaWidth => DialogWidth - ContentPaddingH * 2f;

    public static void ApplyShell(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        ApplyDialog(settingsRoot);
        ApplyValorantShell(settingsRoot);
        ApplyTabs(settingsRoot);
        ApplyScrollBounds(settingsRoot);

        Transform contentFrame = FindDeep(settingsRoot, "ContentFrame");
        if (contentFrame is RectTransform contentRt)
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
    }

    public static void ApplyScrollBounds(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        ApplyAllScrollViews(settingsRoot);
    }

    public static void Apply(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        ApplyShell(settingsRoot);
        ApplyAllRows(settingsRoot);
    }

    /// <summary>手置き TabBar を動かさず、背景色・Content・行だけ Valorant 風に整える。</summary>
    public static void ApplyContentVisuals(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        ApplyDialogColors(settingsRoot);
        ApplyContentFrame(FindDeep(settingsRoot, "ContentFrame"));
        ApplyAllScrollViews(settingsRoot);
        ApplyAllRows(settingsRoot);
    }

    static void ApplyDialogColors(Transform settingsRoot)
    {
        Image rootImage = settingsRoot.GetComponent<Image>();
        if (rootImage != null)
            rootImage.color = SettingsPanelTheme.DimOverlay;

        Transform dialog = FindDeep(settingsRoot, "SettingsDialog");
        if (dialog == null)
            return;

        Image dialogImage = dialog.GetComponent<Image>();
        if (dialogImage != null)
            dialogImage.color = SettingsPanelTheme.DialogBackground;
    }

    static void ApplyDialog(Transform settingsRoot)
    {
        Transform dialog = FindDeep(settingsRoot, "SettingsDialog");
        if (dialog is not RectTransform dialogRt)
            return;

        dialogRt.anchorMin = Vector2.zero;
        dialogRt.anchorMax = Vector2.one;
        dialogRt.pivot = new Vector2(0.5f, 0.5f);
        dialogRt.offsetMin = new Vector2(SettingsPanelTheme.DialogMarginLeft, SettingsPanelTheme.DialogMarginBottom);
        dialogRt.offsetMax = new Vector2(-SettingsPanelTheme.DialogMarginRight, -SettingsPanelTheme.DialogMarginTop);

        Image dialogImage = dialog.GetComponent<Image>();
        if (dialogImage != null)
            dialogImage.color = SettingsPanelTheme.DialogBackground;
    }

    static void ApplyValorantShell(Transform settingsRoot)
    {
        Transform dialog = FindDeep(settingsRoot, "SettingsDialog");
        if (dialog == null)
            return;

        ApplyTabBar(FindTabBar(settingsRoot));
        ApplyTabDivider(FindDeep(settingsRoot, "TabDivider"));
        ApplyContentFrame(FindDeep(settingsRoot, "ContentFrame"));

        // 旧 TabColumn レイアウトは Valorant シェル構築後も残る場合がある
        Transform legacyBody = dialog.Find("Body");
        if (legacyBody != null)
            legacyBody.gameObject.SetActive(false);
    }

    static void ApplyTabBar(Transform tabBar)
    {
        if (tabBar is not RectTransform tabBarRt)
            return;

        tabBarRt.anchorMin = new Vector2(0f, 1f);
        tabBarRt.anchorMax = new Vector2(1f, 1f);
        tabBarRt.pivot = new Vector2(0.5f, 1f);
        tabBarRt.anchoredPosition = Vector2.zero;
        tabBarRt.sizeDelta = new Vector2(0f, TabBarHeight);

        HorizontalLayoutGroup layout = tabBar.GetComponent<HorizontalLayoutGroup>();
        if (layout != null)
        {
            layout.padding = new RectOffset(
                (int)SettingsPanelTheme.TabBarPaddingH,
                (int)SettingsPanelTheme.TabBarPaddingH,
                0,
                0);
            layout.spacing = SettingsPanelTheme.TabBarSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
        }
    }

    static void ApplyTabDivider(Transform divider)
    {
        if (divider is not RectTransform dividerRt)
            return;

        dividerRt.anchorMin = new Vector2(0f, 1f);
        dividerRt.anchorMax = new Vector2(1f, 1f);
        dividerRt.pivot = new Vector2(0.5f, 1f);
        dividerRt.anchoredPosition = new Vector2(0f, -TabBarHeight);
        dividerRt.sizeDelta = new Vector2(-48f, TabDividerHeight);

        Image image = divider.GetComponent<Image>();
        if (image != null)
            image.color = SettingsPanelTheme.TabDivider;
    }

    static void ApplyContentFrame(Transform contentFrame)
    {
        if (contentFrame is not RectTransform frameRt)
            return;

        float topInset = TabBarHeight + TabDividerHeight;
        frameRt.anchorMin = Vector2.zero;
        frameRt.anchorMax = Vector2.one;
        frameRt.pivot = new Vector2(0.5f, 0.5f);
        frameRt.offsetMin = new Vector2(0f, 0f);
        frameRt.offsetMax = new Vector2(0f, -topInset);
    }

    static void ApplyTabs(Transform settingsRoot)
    {
        Transform tabBar = FindTabBar(settingsRoot);
        Transform tabColumn = FindDeep(settingsRoot, "TabColumn");
        Transform tabParent = tabBar != null ? tabBar : tabColumn;
        if (tabParent == null)
            return;

        // CloseButton はタブと同じ寸法・同じラベル体裁だが、選択下線は付けない
        // （SettingsPanelCloseButtonUI が色を持つ）。
        ApplyTabButton(tabParent.Find("CloseButton"), ensureTabVisual: false);
        ApplyTabButton(tabParent.Find("BackButton"));
        ApplyTabButton(tabParent.Find("GeneralTabButton"));
        ApplyTabButton(tabParent.Find("PlayTabButton"));
        ApplyTabButton(tabParent.Find("KeyMouseTabButton"));
        ApplyTabButton(tabParent.Find("ControllerTabButton"));
        ApplyTabButton(tabParent.Find("VideoTabButton"));
        ApplyTabButton(tabParent.Find("AudioButton"));
    }

    /// <summary>
    /// 手置き時代の名残で "tabbar"（小文字）のことがある。SettingsMenuPanel は
    /// 実行時に大小無視で拾えるが、整形側が見つけられないと寸法が一切当たらない。
    /// </summary>
    public static Transform FindTabBar(Transform settingsRoot)
    {
        Transform tabBar = FindDeep(settingsRoot, "TabBar");
        if (tabBar != null)
            return tabBar;

        Transform dialog = FindDeep(settingsRoot, "SettingsDialog") ?? settingsRoot;
        for (int i = 0; i < dialog.childCount; i++)
        {
            Transform child = dialog.GetChild(i);
            if (string.Equals(child.name, "tabbar", System.StringComparison.OrdinalIgnoreCase))
                return child;
        }

        return null;
    }

    static void ApplyTabButton(Transform tab, bool ensureTabVisual = true)
    {
        if (tab is not RectTransform tabRt)
            return;

        float tabWidth = SettingsPanelTheme.GetTabWidth(tab.name);

        tabRt.localScale = Vector3.one;
        tabRt.anchorMin = new Vector2(0f, 0f);
        tabRt.anchorMax = new Vector2(0f, 1f);
        tabRt.pivot = new Vector2(0f, 0.5f);
        tabRt.anchoredPosition = Vector2.zero;
        tabRt.sizeDelta = new Vector2(tabWidth, 0f);

        LayoutElement element = tab.GetComponentOrNull<LayoutElement>() ?? tab.gameObject.AddComponent<LayoutElement>();
        element.ignoreLayout = false;
        element.minWidth = tabWidth;
        element.preferredWidth = tabWidth;
        element.minHeight = TabBarHeight;
        element.preferredHeight = TabBarHeight;
        element.flexibleWidth = 0f;
        element.flexibleHeight = 0f;

        SettingsPanelTabStyle.ApplyTitleStyle(tab, ensureTabVisual);
    }

    static void ApplyAllScrollViews(Transform settingsRoot)
    {
        ApplyPanelScroll(settingsRoot, "GeneralPanel");
        ApplyPanelScroll(settingsRoot, "PlayPanel");
        ApplyPanelScroll(settingsRoot, "KeyMousePanel");
        ApplyPanelScroll(settingsRoot, "ControllerPanel");
        ApplyPanelScroll(settingsRoot, "VideoPanel");
        ApplyPanelScroll(settingsRoot, "AudioPanel");
    }

    static void ApplyPanelScroll(Transform settingsRoot, string panelName)
    {
        Transform panel = FindDeep(settingsRoot, panelName);
        if (panel == null)
            return;

        if (panel is RectTransform panelRt)
        {
            panelRt.anchorMin = Vector2.zero;
            panelRt.anchorMax = Vector2.one;
            panelRt.offsetMin = Vector2.zero;
            panelRt.offsetMax = Vector2.zero;
        }

        Transform scroll = panel.Find("Scroll View") ?? panel.Find("Scroll View ");
        if (scroll is not RectTransform scrollRt)
            return;

        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = Vector2.zero;
        scrollRt.offsetMax = Vector2.zero;

        Image scrollImage = scroll.GetComponent<Image>();
        if (scrollImage != null)
            scrollImage.color = new Color(0f, 0f, 0f, 0f);

        ScrollRect scrollRect = scroll.GetComponent<ScrollRect>();
        if (scrollRect != null)
        {
            scrollRect.horizontal = false;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
        }

        Transform viewport = scroll.Find("Viewport");
        if (viewport is RectTransform viewportRt)
        {
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = Vector2.zero;
        }

        Transform content = viewport != null ? viewport.Find("Content") : null;
        if (content is not RectTransform contentRt)
            return;

        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot = new Vector2(0.5f, 1f);
        contentRt.anchoredPosition = Vector2.zero;

        VerticalLayoutGroup contentLayout = content.GetComponent<VerticalLayoutGroup>();
        if (contentLayout != null)
        {
            contentLayout.padding = new RectOffset(
                (int)ContentPaddingH,
                (int)ContentPaddingH,
                (int)ContentPaddingV,
                (int)ContentPaddingV);
            contentLayout.spacing = RowSpacing;
            contentLayout.childAlignment = TextAnchor.UpperLeft;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;
        }

        if (viewport is RectTransform vpRt)
            contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, vpRt.rect.width);

        LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
    }

    static void ApplyAllRows(Transform settingsRoot)
    {
        foreach (Transform child in settingsRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child == null || !child.name.StartsWith("SettingRow_"))
                continue;

            ApplyRow(child);
        }
    }

    static void ApplyRow(Transform row)
    {
        if (row is not RectTransform rowRt)
            return;

        rowRt.sizeDelta = new Vector2(0f, RowHeight);

        HorizontalLayoutGroup rowLayout = row.GetComponent<HorizontalLayoutGroup>();
        if (rowLayout != null)
        {
            rowLayout.spacing = 16f;
            rowLayout.childAlignment = TextAnchor.MiddleLeft;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = true;
        }

        LayoutElement rowElement = row.GetComponentOrNull<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
        rowElement.minHeight = RowHeight;
        rowElement.preferredHeight = RowHeight;
        rowElement.flexibleWidth = 1f;

        for (int i = 0; i < row.childCount; i++)
            ApplyRowChild(row.GetChild(i));

        Transform segmented = row.Find("SegmentedControl");
        if (segmented != null)
        {
            for (int i = 0; i < segmented.childCount; i++)
                ApplySegmentButton(segmented.GetChild(i));
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(rowRt);
    }

    static void ApplySegmentButton(Transform child)
    {
        if (child is not RectTransform childRt)
            return;

        Button button = child.GetComponent<Button>();
        if (button == null)
            return;

        LayoutElement element = child.GetComponentOrNull<LayoutElement>() ?? child.gameObject.AddComponent<LayoutElement>();
        childRt.sizeDelta = new Vector2(ModeButtonWidth, ModeButtonHeight);
        element.minWidth = ModeButtonWidth;
        element.preferredWidth = ModeButtonWidth;
        element.minHeight = ModeButtonHeight;
        element.preferredHeight = ModeButtonHeight;
        element.flexibleWidth = 0f;

        TextMeshProUGUI label = child.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            label.fontSize = SettingsPanelTheme.RowControlFontSize;
            label.color = SettingsPanelTheme.RowLabel;
        }
    }

    static void ApplyRowChild(Transform child)
    {
        if (child is not RectTransform childRt)
            return;

        LayoutElement element = child.GetComponentOrNull<LayoutElement>() ?? child.gameObject.AddComponent<LayoutElement>();

        if (child.GetComponent<Button>() != null)
        {
            childRt.sizeDelta = new Vector2(ModeButtonWidth, 0f);
            element.minWidth = ModeButtonWidth;
            element.preferredWidth = ModeButtonWidth;
            element.minHeight = ModeButtonHeight;
            element.preferredHeight = ModeButtonHeight;
            return;
        }

        // スライダー右の数値表示。**行ラベルより先に見る。**
        // TMP_Text というだけで Label 扱いにすると幅 380 を取ってしまい、
        // スライダーが潰れて数値が行の右端へ飛ぶ。
        if (child.name == "ValueLabel")
        {
            ApplyRowText(childRt, element, SettingsPanelTheme.ValueLabelWidth, TextAlignmentOptions.MidlineRight);
            return;
        }

        if (child.GetComponent<TMP_Text>() != null || child.name == "Label")
        {
            ApplyRowText(childRt, element, LabelWidth, TextAlignmentOptions.MidlineLeft);
            return;
        }

        if (child.name == "SegmentedControl" || child.name == "SegmentGroup" || child.GetComponent<Slider>() != null)
        {
            element.flexibleWidth = 1f;
            element.minHeight = SettingsPanelTheme.SliderHeight;
            element.preferredHeight = SettingsPanelTheme.SliderHeight;
        }
    }

    /// <summary>
    /// 行内のテキスト（ラベル・数値）。高さを行高に固定しないと LayoutElement の
    /// minHeight が -1 のままで rect の高さが 0 になり、文字が行の上へずり上がる。
    /// </summary>
    static void ApplyRowText(RectTransform rt, LayoutElement element, float width, TextAlignmentOptions alignment)
    {
        rt.sizeDelta = new Vector2(width, RowHeight);
        element.minWidth = width;
        element.preferredWidth = width;
        element.flexibleWidth = 0f;
        element.minHeight = RowHeight;
        element.preferredHeight = RowHeight;

        TMP_Text text = rt.GetComponent<TMP_Text>();
        if (text == null)
            return;

        text.fontSize = SettingsPanelTheme.RowLabelFontSize;
        text.color = SettingsPanelTheme.RowLabel;
        text.alignment = alignment;
        text.margin = Vector4.zero;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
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
