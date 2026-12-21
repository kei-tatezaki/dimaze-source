using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 既にある UI に UiTheme の見た目を当てる道具（2026-10-13）。配置（位置・大きさ）は変えない。
/// エディタの UiThemeRestyle がプレハブに焼き込むときに使う。実行時に組む部品（見本から複製するボタンなど）にも使える。
///
///   ボタン … 角を落とした板（UiPlateCham）＋真鍮の枠（UiFrameCham）＋ <see cref="UiThemeButton"/>
///   パネル … 二重の真鍮枠（UiPanelBrass）
///   行     … UiRow（選択中は UiRowSelected）
///   スロット … UiSlot（選択中は UiSlotSelected）
///   文字   … 見出しは明朝（Shippori）、本文はゴシック（Zen Kaku）、数字は Cinzel
/// </summary>
public static class UiThemeStyler
{
    public const string FrameChildName = "ThemeFrame";

    public static UiThemeButton StyleButton(Button button, UiThemeButton.Variant variant, float fontSize = 0f, bool headingFont = false)
    {
        if (button == null)
            return null;

        Image plate = button.GetComponent<Image>();
        if (plate == null)
            plate = button.gameObject.AddComponent<Image>();
        plate.sprite = UiTheme.PlateCham;
        plate.type = Image.Type.Sliced;
        plate.pixelsPerUnitMultiplier = 1f;
        plate.raycastTarget = true;

        button.targetGraphic = plate;
        button.transition = Selectable.Transition.None;

        Transform frameTf = button.transform.Find(FrameChildName);
        if (frameTf == null)
        {
            var go = new GameObject(FrameChildName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = button.gameObject.layer;
            go.transform.SetParent(button.transform, false);
            frameTf = go.transform;
        }
        Stretch((RectTransform)frameTf);
        frameTf.SetAsFirstSibling();   // 板の上・文字の下
        Image frame = frameTf.GetComponent<Image>();
        frame.sprite = UiTheme.FrameCham;
        frame.type = Image.Type.Sliced;
        frame.pixelsPerUnitMultiplier = 1f;
        frame.raycastTarget = false;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            TMP_FontAsset font = headingFont ? UiTheme.FontHeading : UiTheme.FontBodyBold;
            if (font != null)
                label.font = font;
            label.fontStyle = FontStyles.Normal;   // 太字の書体を使うので、さらに太らせない
            if (fontSize > 0f)
            {
                label.enableAutoSizing = false;
                label.fontSize = fontSize;
            }
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
        }

        UiThemeButton theme = button.GetComponent<UiThemeButton>();
        if (theme == null)
            theme = button.gameObject.AddComponent<UiThemeButton>();
        theme.variant = variant;
        theme.plate = plate;
        theme.frame = frame;
        theme.label = label;
        theme.Apply();
        return theme;
    }

    /// <summary>パネルの地を二重の真鍮枠にする。色は白（スプライトの色そのまま）に透明度だけ掛ける。</summary>
    public static void StylePanel(Image image, float alpha = 0.97f)
    {
        if (image == null)
            return;
        image.sprite = UiTheme.PanelBrass;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 1f;
        image.color = new Color(1f, 1f, 1f, alpha);
    }

    public static void StyleRow(Image image, bool selected = false)
    {
        if (image == null)
            return;
        image.sprite = selected ? UiTheme.RowSelected : UiTheme.Row;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 1f;
        image.color = Color.white;
    }

    public static void StyleSlot(Image image, bool selected = false)
    {
        if (image == null)
            return;
        image.sprite = selected ? UiTheme.SlotSelected : UiTheme.Slot;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = SliceScaleFor(image, 20f, 0.2f);
        image.color = Color.white;
    }

    /// <summary>
    /// 小さい枠に角の大きいスプライトを貼ると、角どうしがくっついて丸く見える。
    /// 角の幅が枠の短い辺の <paramref name="ratio"/> 以下になるよう、スライスの縮尺を上げる。
    /// </summary>
    public static float SliceScaleFor(Image image, float spriteBorder, float ratio)
    {
        Rect r = image.rectTransform.rect;
        float side = Mathf.Min(r.width, r.height);
        if (side <= 1f)
            return 1f;
        return Mathf.Max(1f, spriteBorder / (side * ratio));
    }

    public static void StyleHeading(TMP_Text text, float fontSize = 0f)
    {
        if (text == null)
            return;
        if (UiTheme.FontHeading != null)
            text.font = UiTheme.FontHeading;
        text.fontStyle = FontStyles.Normal;
        text.color = UiTheme.BrassLight;
        if (fontSize > 0f)
            text.fontSize = fontSize;
    }

    public static void StyleBody(TMP_Text text, Color? color = null, bool bold = false)
    {
        if (text == null)
            return;
        TMP_FontAsset font = bold ? UiTheme.FontBodyBold : UiTheme.FontBody;
        if (font != null)
            text.font = font;
        text.fontStyle = FontStyles.Normal;
        text.color = color ?? UiTheme.TextBody;
    }

    /// <summary>真鍮の細い線（区切り）。</summary>
    public static void StyleRule(Image image)
    {
        if (image == null)
            return;
        image.sprite = null;
        image.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.9f);
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
        r.localScale = Vector3.one;
    }
}
