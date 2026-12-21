using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// インタラクション一覧の1行。
/// アクセントバー / キーキャップは不足していれば実行時に自動生成するため、
/// Prefab 側は Background / Icon / Label / KeyHint だけ用意されていればよい。
/// </summary>
[DisallowMultipleComponent]
public class InteractionListRowUI : MonoBehaviour
{
    [SerializeField] Image background;
    [Tooltip("Icon オブジェクトの Image コンポーネント")]
    [SerializeField] Image icon;
    [Tooltip("Label オブジェクトの TextMeshProUGUI（Layout Element ではない）")]
    [SerializeField] TextMeshProUGUI label;
    [Tooltip("KeyHint オブジェクトの TextMeshProUGUI")]
    [SerializeField] TextMeshProUGUI keyHint;
    [SerializeField] float rowHeight = 44f;

    [Header("自動生成される装飾（通常は触らない）")]
    [SerializeField] Image accentBar;
    [SerializeField] Image keyCapBackground;

    CanvasGroup group;
    HorizontalLayoutGroup contentLayout;
    RectTransform selfRect;
    int basePaddingLeft;
    bool paddingCaptured;
    bool structureReady;

    InteractionListTheme theme;
    bool selectedState;
    bool snapNext = true;
    bool settled = true;

    float currentSlide;
    float currentScale = 1f;
    float currentAlpha = 1f;
    Color currentBackgroundColor;
    Color currentLabelColor;
    float currentAccentAlpha;

    public bool HasValidBindings => label != null;

    void Awake()
    {
        ResolveBindingsIfNeeded();
    }

    void ResolveBindingsIfNeeded()
    {
        selfRect = transform as RectTransform;

        if (background == null)
            background = GetComponent<Image>();
        if (label == null)
        {
            Transform tr = transform.Find("Label");
            if (tr != null)
                label = tr.GetComponent<TextMeshProUGUI>();
        }
        if (keyHint == null)
        {
            Transform tr = transform.Find("KeyHint");
            if (tr != null)
                keyHint = tr.GetComponent<TextMeshProUGUI>();
        }
        if (icon == null)
        {
            Transform tr = transform.Find("Icon");
            if (tr != null)
                icon = tr.GetComponent<Image>();
        }

        if (group == null)
        {
            group = GetComponent<CanvasGroup>();
            if (group == null)
                group = gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        if (contentLayout == null)
            contentLayout = GetComponent<HorizontalLayoutGroup>();

        if (contentLayout != null && !paddingCaptured)
        {
            basePaddingLeft = contentLayout.padding.left;
            paddingCaptured = true;
        }
    }

    /// <summary>アクセントバーとキーキャップを（無ければ）生成する。</summary>
    void EnsureDecorations()
    {
        if (structureReady)
            return;

        structureReady = true;

        if (background != null)
        {
            // 真鍮・暗の縁＋墨の地（UiTheme.Row）。選択中は上に RowSelected を重ねてフェードさせる。
            Sprite rowSprite = UiTheme.Row;
            background.sprite = rowSprite != null ? rowSprite : InteractionListSprites.Rounded;
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = rowSprite != null ? 1f : 1.6f;
        }

        if (accentBar == null)
        {
            Transform existing = transform.Find("AccentBar");
            accentBar = existing != null
                ? existing.GetComponent<Image>()
                : CreateAccentBar();
        }

        if (keyHint != null && keyCapBackground == null)
            BuildKeyCap();
    }

    /// <summary>
    /// 選択中の行に重ねる真鍮の縁（行いっぱい）と、左端の菱形。
    /// かつては左端の縦線（アクセントバー）だったが、真鍮の枠で囲むほうが他の画面の選択表現と揃う。
    /// </summary>
    Image CreateAccentBar()
    {
        var go = new GameObject("AccentBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;

        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.SetAsFirstSibling();
        StretchToRow(rt);

        var ignore = go.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;

        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        Sprite selectedSprite = UiTheme.RowSelected;
        img.sprite = selectedSprite != null ? selectedSprite : InteractionListSprites.Pill;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1f;

        Sprite diamond = UiTheme.Diamond;
        if (diamond != null)
        {
            var bulletGo = new GameObject("Bullet", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bulletGo.layer = gameObject.layer;
            var brt = (RectTransform)bulletGo.transform;
            brt.SetParent(rt, false);
            brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = new Vector2(9f, 0f);
            brt.sizeDelta = new Vector2(9f, 9f);
            var bullet = bulletGo.GetComponent<Image>();
            bullet.sprite = diamond;
            bullet.color = UiTheme.BrassLight;
            bullet.raycastTarget = false;
        }

        return img;
    }

    static void StretchToRow(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    /// <summary>
    /// KeyHint の背後に角丸バッジを敷く。
    /// Prefab 構造を壊さないよう再親子化はせず、兄弟として KeyHint の矩形に追従させる。
    /// </summary>
    void BuildKeyCap()
    {
        Transform existing = transform.Find("KeyCap");
        if (existing != null)
        {
            keyCapBackground = existing.GetComponent<Image>();
            return;
        }

        var go = new GameObject("KeyCap", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;

        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        // KeyHint の直前に置いて背面に描画させる
        rt.SetSiblingIndex(keyHint.transform.GetSiblingIndex());

        var ignore = go.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;

        keyCapBackground = go.GetComponent<Image>();
        keyCapBackground.raycastTarget = false;
        Sprite keyCapSprite = UiTheme.KeyCap;
        keyCapBackground.sprite = keyCapSprite != null ? keyCapSprite : InteractionListSprites.Rounded;
        keyCapBackground.type = Image.Type.Sliced;
        keyCapBackground.pixelsPerUnitMultiplier = keyCapSprite != null ? 2f : 6f;

        keyHint.alignment = TextAlignmentOptions.Center;
        keyHint.textWrappingMode = TextWrappingModes.NoWrap;
        keyHint.overflowMode = TextOverflowModes.Overflow;
        keyHint.raycastTarget = false;
    }

    /// <summary>KeyCap を KeyHint の矩形にぴったり重ねる。</summary>
    void SyncKeyCapRect()
    {
        if (keyCapBackground == null || keyHint == null)
            return;

        RectTransform src = keyHint.rectTransform;
        RectTransform dst = keyCapBackground.rectTransform;

        dst.anchorMin = src.anchorMin;
        dst.anchorMax = src.anchorMax;
        dst.pivot = src.pivot;
        dst.anchoredPosition = src.anchoredPosition;
        dst.sizeDelta = src.sizeDelta;
    }

    public void Apply(
        string displayLabel,
        Sprite displayIcon,
        bool selected,
        string keyHintText,
        InteractionListTheme listTheme)
    {
        ResolveBindingsIfNeeded();
        EnsureDecorations();

        theme = listTheme;
        selectedState = selected;

        EnsureRowHeight();
        ApplyStaticShape();

        if (label != null)
        {
            label.gameObject.SetActive(true);
            label.text = displayLabel ?? string.Empty;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            // 太さは疑似太字ではなく書体で切り替える（Zen Kaku Gothic New Medium / Bold）。
            label.font = selected ? UiTheme.FontBodyBold : UiTheme.FontBody;
            label.fontStyle = FontStyles.Normal;
            label.ForceMeshUpdate();
        }

        string key = selected && !string.IsNullOrEmpty(keyHintText)
            ? NormalizeKeyHintText(keyHintText)
            : string.Empty;

        bool showKey = !string.IsNullOrEmpty(key);
        if (keyCapBackground != null)
            keyCapBackground.gameObject.SetActive(showKey);
        if (keyHint != null)
        {
            keyHint.gameObject.SetActive(showKey);
            keyHint.text = key;
            keyHint.font = UiTheme.FontNumeric;
            keyHint.fontStyle = FontStyles.Normal;
            keyHint.color = theme.keyCapTextColor;
        }
        if (keyCapBackground != null && showKey)
            keyCapBackground.color = theme.keyCapBackgroundColor;

        if (icon != null)
        {
            bool hasIcon = displayIcon != null;
            icon.gameObject.SetActive(hasIcon);
            icon.enabled = hasIcon;
            icon.sprite = hasIcon ? displayIcon : null;
            if (hasIcon)
                icon.color = Color.white;
        }

        settled = false;
        if (snapNext)
        {
            snapNext = false;
            SnapToTarget();
        }
        ApplyVisualState();

        if (selfRect != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(selfRect);

        SyncKeyCapRect();
    }

    void ApplyStaticShape()
    {
        if (accentBar != null)
        {
            StretchToRow(accentBar.rectTransform);
            accentBar.color = theme.accentColor;
        }

        if (keyHint != null)
        {
            var layout = keyHint.GetComponent<LayoutElement>();
            if (layout == null)
                layout = keyHint.gameObject.AddComponent<LayoutElement>();

            layout.minWidth = theme.keyCapWidth;
            layout.preferredWidth = theme.keyCapWidth;
            layout.flexibleWidth = 0f;
            layout.minHeight = theme.keyCapHeight;
            layout.preferredHeight = theme.keyCapHeight;
            layout.flexibleHeight = 0f;
        }
    }

    void Update()
    {
        if (settled || theme == null)
            return;

        float t = 1f - Mathf.Exp(-theme.rowLerpSpeed * Time.unscaledDeltaTime);

        currentSlide = Mathf.Lerp(currentSlide, TargetSlide, t);
        currentScale = Mathf.Lerp(currentScale, TargetScale, t);
        currentAlpha = Mathf.Lerp(currentAlpha, TargetAlpha, t);
        currentAccentAlpha = Mathf.Lerp(currentAccentAlpha, TargetAccentAlpha, t);
        currentBackgroundColor = Color.Lerp(currentBackgroundColor, TargetBackgroundColor, t);
        currentLabelColor = Color.Lerp(currentLabelColor, TargetLabelColor, t);

        if (Mathf.Abs(currentSlide - TargetSlide) < 0.05f
            && Mathf.Abs(currentScale - TargetScale) < 0.002f
            && Mathf.Abs(currentAlpha - TargetAlpha) < 0.004f)
        {
            SnapToTarget();
            settled = true;
        }

        ApplyVisualState();
        SyncKeyCapRect();
    }

    float TargetSlide => selectedState ? theme.selectedSlideX : 0f;
    float TargetScale => selectedState ? theme.selectedScale : 1f;
    float TargetAlpha => selectedState ? 1f : theme.unselectedAlpha;
    float TargetAccentAlpha => selectedState ? 1f : 0f;
    Color TargetBackgroundColor => selectedState ? theme.selectedRowBackgroundColor : theme.rowBackgroundColor;
    Color TargetLabelColor => selectedState ? theme.selectedTextColor : theme.normalTextColor;

    void SnapToTarget()
    {
        currentSlide = TargetSlide;
        currentScale = TargetScale;
        currentAlpha = TargetAlpha;
        currentAccentAlpha = TargetAccentAlpha;
        currentBackgroundColor = TargetBackgroundColor;
        currentLabelColor = TargetLabelColor;
    }

    void ApplyVisualState()
    {
        if (background != null)
            background.color = currentBackgroundColor;

        if (label != null)
            label.color = currentLabelColor;

        if (group != null)
            group.alpha = currentAlpha;

        if (accentBar != null)
        {
            Color c = theme.accentColor;
            c.a *= currentAccentAlpha;
            accentBar.color = c;
            accentBar.enabled = currentAccentAlpha > 0.01f;
        }

        transform.localScale = new Vector3(currentScale, currentScale, 1f);

        if (contentLayout != null)
        {
            int desired = basePaddingLeft + Mathf.RoundToInt(currentSlide);
            if (contentLayout.padding.left != desired)
            {
                contentLayout.padding.left = desired;
                if (selfRect != null)
                    LayoutRebuilder.MarkLayoutForRebuild(selfRect);
            }
        }
    }

    void EnsureRowHeight()
    {
        LayoutElement layout = GetComponent<LayoutElement>();
        if (layout == null)
            layout = gameObject.AddComponent<LayoutElement>();

        layout.minHeight = rowHeight;
        layout.preferredHeight = rowHeight;
        layout.flexibleHeight = 0f;
    }

    public void SetActiveRow(bool active)
    {
        if (active && !gameObject.activeSelf)
            snapNext = true;

        gameObject.SetActive(active);
    }

    static string NormalizeKeyHintText(string hint)
    {
        if (string.IsNullOrEmpty(hint))
            return string.Empty;

        string text = hint.Trim();
        if (text.StartsWith("[") && text.EndsWith("]") && text.Length >= 3)
            text = text.Substring(1, text.Length - 2).Trim();

        return text.ToUpperInvariant();
    }
}
