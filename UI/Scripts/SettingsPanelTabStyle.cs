using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// TitleScene / MenuPanel のボタンに合わせた設定タブ見た目。
/// </summary>
public static class SettingsPanelTabStyle
{
    public static void ApplyTitleStyle(Transform tab) => ApplyTitleStyle(tab, true);

    /// <param name="ensureTabVisual">
    /// CloseButton のように「タブと同じ体裁だが選択下線は持たない」ボタンでは false。
    /// SettingsTabButtonUI を付けると SettingsPanelCloseButtonUI と色を奪い合う。
    /// </param>
    public static void ApplyTitleStyle(Transform tab, bool ensureTabVisual)
    {
        if (tab == null)
            return;

        ApplyButtonChrome(tab);
        ApplyLabel(tab);

        if (ensureTabVisual)
            EnsureTabVisual(tab);
    }

    static void ApplyButtonChrome(Transform tab)
    {
        Image image = tab.GetComponent<Image>();
        if (image == null)
            return;

        image.color = new Color(0.12f, 0.13f, 0.16f, 0f);
        image.raycastTarget = true;

        Button button = tab.GetComponent<Button>();
        if (button != null)
            button.transition = Selectable.Transition.None;
    }

    static void ApplyLabel(Transform tab)
    {
        TextMeshProUGUI label = tab.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (label == null)
            label = tab.GetComponentInChildren<TextMeshProUGUI>(true);

        if (label == null)
            return;

        RectTransform labelRt = label.rectTransform;
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = new Vector2(SettingsPanelTheme.TabLabelPaddingH, 0f);
        labelRt.offsetMax = new Vector2(-SettingsPanelTheme.TabLabelPaddingH, 0f);

        label.fontSize = SettingsPanelTheme.TabFontSize;
        label.alignment = TextAlignmentOptions.Center;
        // 手置き時代の名残でマージンが残っていることがある（-187.68 等）。
        // margin は rect ではなく**文字の描画領域**をずらすので、
        // ボタンの当たり判定・ホバー枠はそのままに文字だけが横へ逃げる。
        label.margin = Vector4.zero;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.color = SettingsPanelTheme.TabInactive;
        // 文字が当たり判定を持つと、レイキャストが Label で止まってタブ本体まで届かない。
        // 当たり判定は親の Image（透明・raycastTarget=true）が持つ。
        label.raycastTarget = false;

        string stringKey = SettingsPanelTheme.GetTabStringKey(tab.name);
        if (!string.IsNullOrEmpty(stringKey))
        {
            LocalizedText localized = label.GetComponent<LocalizedText>();
            if (localized == null)
                localized = label.gameObject.AddComponent<LocalizedText>();

            localized.SetKey(stringKey);
        }
    }

    static void EnsureTabVisual(Transform tab)
    {
        if (tab.GetComponent<SettingsTabButtonUI>() == null)
            tab.gameObject.AddComponent<SettingsTabButtonUI>();
    }
}
