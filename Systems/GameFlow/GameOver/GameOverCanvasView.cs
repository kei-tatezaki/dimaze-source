using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ゲームオーバー画面の見た目（暗幕・YOU DIED・リザルト）。
/// プレハブ UI/Resources/RuntimeUi/GameOverCanvasView.prefab（位置や色はこれを直接直す。2026-10-13）。
/// 動き（尺・入力・遷移）は <see cref="GameOverSequenceController"/>。
///
/// HARD / EASY どちらの部品も入れてあり、表示のたびにコントローラが出し分ける
/// （EASY だけ「やり直す」、見出しの文言、体験版だけウィッシュリストの段）。
/// TGS 版の告知と QR は <see cref="tgsSlot"/> に、TGS 版のときだけ実行時に足す。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameOverCanvasView : MonoBehaviour, IBakedUi
{
    /// <summary>自前カーソル（32767）の直下。</summary>
    public const int CanvasSortingOrder = 32760;

    public Canvas canvas;
    [Tooltip("暗幕。GameOverBlackoutHold が持ち越すので、階層の一番上の Image にしておくこと")]
    public Image fadeImage;

    [Header("YOU DIED")]
    public CanvasGroup youDiedGroup;
    public TextMeshProUGUI youDiedLabel;
    public TextMeshProUGUI skipHint;

    [Header("リザルト")]
    public CanvasGroup resultGroup;
    public TextMeshProUGUI header;
    public TextMeshProUGUI causeLine;
    public TextMeshProUGUI subtitle;
    public GameObject depthRow;
    public TextMeshProUGUI depthLabel;
    public TextMeshProUGUI depthValue;
    public TextMeshProUGUI timeLabel;
    public TextMeshProUGUI timeValue;
    public GameObject killsRow, spellsRow;
    public TextMeshProUGUI killsLabel, killsValue, spellsLabel, spellsValue;
    // 残る物（通算の最深層・拠点に預けた素材。2026-11-18）
    public GameObject deepestRow, storedRow;
    public TextMeshProUGUI deepestLabel, deepestValue, storedLabel, storedValue;
    public RectTransform tgsSlot;
    public Button retryButton;
    public TextMeshProUGUI retryLabel;
    public Button toTitleButton;
    public TextMeshProUGUI toTitleLabel;

    [Header("ウィッシュリスト（体験版だけ）")]
    public GameObject wishlistBlock;
    public TextMeshProUGUI wishlistCaption;
    public Button wishlistButton;
    public TextMeshProUGUI wishlistLabel;

    /// <summary>文言を今の言語で入れ直す。</summary>
    public void ApplyStrings(bool permadeath)
    {
        youDiedLabel.text = GameStrings.Get("gameover.you_died");
        skipHint.text = GameStrings.Get("gameover.skip_hint");
        header.text = GameStrings.Get(permadeath ? "gameover.header" : "gameover.header.retry");
        subtitle.text = GameStrings.Get(permadeath ? "gameover.subtitle" : "gameover.subtitle.retry");
        depthLabel.text = GameStrings.Get("gameover.depth");
        timeLabel.text = GameStrings.Get("gameover.elapsed");
        if (killsLabel != null) killsLabel.text = GameStrings.T("倒した敵", "Enemies Defeated", "Inimigos Derrotados");
        if (spellsLabel != null) spellsLabel.text = GameStrings.T("食べた魔法", "Spells Eaten", "Feitiços Devorados");
        if (deepestLabel != null) deepestLabel.text = GameStrings.T("最深到達", "Deepest Floor", "Andar Mais Fundo");
        if (storedLabel != null) storedLabel.text = GameStrings.T("拠点に預けた素材", "Materials in Sanctum Storage", "Materiais Guardados na Base");
        retryLabel.text = GameStrings.Get("gameover.retry");
        toTitleLabel.text = GameStrings.Get("gameover.to_title");
        wishlistCaption.text = GameStrings.Get(WishlistPrompt.DeathSubKey);
        wishlistLabel.text = WishlistPrompt.ButtonLabel;
    }

    // ---------------------------------------------------------------- 組み立て（プレハブを焼くとき）

    public void BakeLayout()
    {
        GameObject root = gameObject;
        if (root.GetComponent<RectTransform>() == null)
            root.AddComponent<RectTransform>();

        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;
        root.AddComponent<GraphicRaycaster>();
        UiCanvasScalerUtility.Apply(root);

        // 下位 Canvas（HUD 等）へのクリック貫通を止めるため、暗幕自体をレイキャストブロッカーにする。
        fadeImage = CreateFullScreenImage(root.transform, "Fade", new Color(0f, 0f, 0f, 0f));
        fadeImage.raycastTarget = true;

        BuildYouDied(root.transform);
        BuildResult(root.transform);
        ApplyStrings(true);
    }

    void BuildYouDied(Transform parent)
    {
        var go = new GameObject("YouDied");
        go.transform.SetParent(parent, false);
        StretchFull(go.AddComponent<RectTransform>());
        youDiedGroup = go.AddComponent<CanvasGroup>();
        youDiedGroup.alpha = 0f;
        youDiedGroup.blocksRaycasts = false;
        youDiedGroup.interactable = false;

        youDiedLabel = CreateText(go.transform, "Label", "YOU DIED", 132f, FontStyles.Bold);
        youDiedLabel.color = new Color(0.69f, 0.09f, 0.09f, 1f);
        youDiedLabel.characterSpacing = 18f;
        youDiedLabel.alignment = TextAlignmentOptions.Center;

        RectTransform labelRect = youDiedLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0.5f, 0.5f);
        labelRect.anchorMax = new Vector2(0.5f, 0.5f);
        labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.anchoredPosition = Vector2.zero;
        labelRect.sizeDelta = new Vector2(1600f, 220f);

        skipHint = CreateText(go.transform, "SkipHint", string.Empty, 26f, FontStyles.Normal);
        skipHint.color = new Color(1f, 1f, 1f, 1f);
        skipHint.alignment = TextAlignmentOptions.Center;
        skipHint.alpha = 0f;

        RectTransform hintRect = skipHint.rectTransform;
        hintRect.anchorMin = new Vector2(0.5f, 0f);
        hintRect.anchorMax = new Vector2(0.5f, 0f);
        hintRect.pivot = new Vector2(0.5f, 0f);
        hintRect.anchoredPosition = new Vector2(0f, 90f);
        hintRect.sizeDelta = new Vector2(900f, 40f);

        go.SetActive(false);
    }

    void BuildResult(Transform parent)
    {
        var go = new GameObject("ResultPanel");
        go.transform.SetParent(parent, false);
        StretchFull(go.AddComponent<RectTransform>());
        resultGroup = go.AddComponent<CanvasGroup>();
        resultGroup.alpha = 0f;
        resultGroup.blocksRaycasts = false;
        resultGroup.interactable = false;

        var content = new GameObject("Content");
        content.transform.SetParent(go.transform, false);
        var contentRect = content.AddComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0.5f, 0.5f);
        contentRect.anchorMax = new Vector2(0.5f, 0.5f);
        contentRect.pivot = new Vector2(0.5f, 0.5f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = new Vector2(1000f, 0f);

        var layout = content.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.spacing = 18f;

        var fitter = content.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        header = CreateText(content.transform, "Header", string.Empty, 32f, FontStyles.Normal);
        header.color = new Color(0.62f, 0.60f, 0.58f, 1f);
        header.alignment = TextAlignmentOptions.Center;
        AddPreferredHeight(header.gameObject, 46f);

        causeLine = CreateText(content.transform, "CauseLine", string.Empty, 54f, FontStyles.Bold);
        causeLine.color = new Color(0.94f, 0.92f, 0.90f, 1f);
        causeLine.alignment = TextAlignmentOptions.Center;
        causeLine.textWrappingMode = TextWrappingModes.Normal;
        // 敵名が長くて 2 行になったとき下の Divider と重ならないよう、下限だけ決めて上には伸ばす。
        AddFlexibleHeight(causeLine.gameObject, 84f);

        subtitle = CreateText(content.transform, "Subtitle", string.Empty, 30f, FontStyles.Normal);
        subtitle.color = new Color(0.72f, 0.30f, 0.30f, 1f);
        subtitle.alignment = TextAlignmentOptions.Center;
        AddPreferredHeight(subtitle.gameObject, 44f);

        CreateSpacer(content.transform, 14f);
        CreateDivider(content.transform);

        var rows = new GameObject("StatRows");
        rows.transform.SetParent(content.transform, false);
        rows.AddComponent<RectTransform>();
        var rowsLayout = rows.AddComponent<VerticalLayoutGroup>();
        rowsLayout.childAlignment = TextAnchor.UpperCenter;
        rowsLayout.childControlWidth = true;
        rowsLayout.childControlHeight = true;
        rowsLayout.childForceExpandWidth = true;
        rowsLayout.childForceExpandHeight = false;
        rowsLayout.spacing = 8f;
        rowsLayout.padding = new RectOffset(120, 120, 12, 12);

        depthRow = CreateStatRow(rows.transform, "Row_Depth", out depthLabel, out depthValue);
        CreateStatRow(rows.transform, "Row_Time", out timeLabel, out timeValue);
        // この命で倒した敵・食べた魔法（2026-11-16。他のゲームの死亡画面は「何をしたか」を並べる。前は階層と時間だけだった）
        killsRow = CreateStatRow(rows.transform, "Row_Kills", out killsLabel, out killsValue);
        spellsRow = CreateStatRow(rows.transform, "Row_Spells", out spellsLabel, out spellsValue);
        deepestRow = CreateStatRow(rows.transform, "Row_Deepest", out deepestLabel, out deepestValue);
        storedRow = CreateStatRow(rows.transform, "Row_Stored", out storedLabel, out storedValue);

        CreateDivider(content.transform);

        // TGS 版の告知と QR が入る枠（TGS 版のときだけ中身を足して出す）。
        var slot = new GameObject("TgsNotice");
        slot.transform.SetParent(content.transform, false);
        tgsSlot = slot.AddComponent<RectTransform>();
        var slotLayout = slot.AddComponent<VerticalLayoutGroup>();
        slotLayout.childAlignment = TextAnchor.UpperCenter;
        slotLayout.childControlWidth = true;
        slotLayout.childControlHeight = true;
        slotLayout.childForceExpandWidth = false;
        slotLayout.childForceExpandHeight = false;
        slotLayout.spacing = 10f;
        slotLayout.padding = new RectOffset(0, 0, 16, 4);
        slot.SetActive(false);

        CreateSpacer(content.transform, 24f);

        var buttons = new GameObject("Buttons");
        buttons.transform.SetParent(content.transform, false);
        buttons.AddComponent<RectTransform>();
        var buttonsLayout = buttons.AddComponent<HorizontalLayoutGroup>();
        buttonsLayout.childAlignment = TextAnchor.MiddleCenter;
        buttonsLayout.childControlWidth = false;
        buttonsLayout.childControlHeight = false;
        buttonsLayout.childForceExpandWidth = false;
        buttonsLayout.childForceExpandHeight = false;
        buttonsLayout.spacing = 32f;
        AddPreferredHeight(buttons, 76f);

        // EASY は「やり直す」を先頭に置き、初期フォーカスもこちら。HARD では隠す。
        retryButton = CreateButton(buttons.transform, "Btn_Retry", out retryLabel);
        toTitleButton = CreateButton(buttons.transform, "Btn_ToTitle", out toTitleLabel);

        BuildWishlistBlock(content.transform);

        go.SetActive(false);
    }

    /// <summary>
    /// 体験版のウィッシュリスト導線。「タイトルへ」の下に、一段小さく置く。
    /// 主役は「タイトルへ」のまま。初期フォーカスも変えない。
    /// </summary>
    void BuildWishlistBlock(Transform parent)
    {
        wishlistBlock = new GameObject("Wishlist");
        wishlistBlock.transform.SetParent(parent, false);
        wishlistBlock.AddComponent<RectTransform>();
        var blockLayout = wishlistBlock.AddComponent<VerticalLayoutGroup>();
        blockLayout.childAlignment = TextAnchor.UpperCenter;
        blockLayout.childControlWidth = true;
        blockLayout.childControlHeight = true;
        blockLayout.childForceExpandWidth = true;
        blockLayout.childForceExpandHeight = false;
        blockLayout.spacing = 18f;

        CreateSpacer(wishlistBlock.transform, 10f);

        wishlistCaption = CreateText(wishlistBlock.transform, "WishlistCaption", string.Empty, 23f, FontStyles.Normal);
        // 2026-10-12: 遊んだ人に対してウィッシュリストが少なかった（約1,000人で33件）ので、目に入る色にした。
        wishlistCaption.color = UiTheme.BrassLight;
        wishlistCaption.alignment = TextAlignmentOptions.Center;
        AddPreferredHeight(wishlistCaption.gameObject, 32f);

        var row = new GameObject("WishlistRow");
        row.transform.SetParent(wishlistBlock.transform, false);
        row.AddComponent<RectTransform>();
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.childAlignment = TextAnchor.MiddleCenter;
        rowLayout.childControlWidth = false;
        rowLayout.childControlHeight = false;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childForceExpandHeight = false;
        AddPreferredHeight(row, 56f);

        wishlistButton = CreateButton(row.transform, "Btn_Wishlist", out wishlistLabel);

        // 「タイトルへ」(300x68 / 30pt) より一回り小さく。
        var rect = (RectTransform)wishlistButton.transform;
        rect.sizeDelta = new Vector2(300f, 52f);
        var element = wishlistButton.GetComponent<LayoutElement>();
        element.preferredWidth = 300f;
        element.preferredHeight = 52f;

        // 地を真鍮色にして「タイトルへ」と並んでも埋もれないようにする（初期フォーカスは変えない）。
        var colors = wishlistButton.colors;
        colors.normalColor = UiTheme.Brass;
        colors.highlightedColor = UiTheme.BrassLight;
        colors.selectedColor = UiTheme.BrassLight;
        colors.pressedColor = UiTheme.BrassDim;
        colors.disabledColor = UiTheme.Brass;
        wishlistButton.colors = colors;

        wishlistLabel.fontSize = 24f;
        wishlistLabel.fontStyle = FontStyles.Bold;
        wishlistLabel.color = UiTheme.TextOnBrass;
    }

    /// <summary>
    /// 焼いたプレハブ（UI/Resources/RuntimeUi/GameOverCanvasView.prefab）には「倒した敵」「食べた魔法」の行が無いので、
    /// 時間の行を写して足す（2026-11-16。プレハブは触らない）。
    /// </summary>
    public void EnsureExtraRows()
    {
        if (timeValue == null) return;
        Transform timeRow = timeValue.transform.parent;
        if (timeRow == null) return;
        if (killsRow == null) killsRow = CopyRow(timeRow, "Row_Kills", 1, out killsLabel, out killsValue);
        if (spellsRow == null) spellsRow = CopyRow(timeRow, "Row_Spells", 2, out spellsLabel, out spellsValue);
        if (deepestRow == null) deepestRow = CopyRow(timeRow, "Row_Deepest", 3, out deepestLabel, out deepestValue);
        if (storedRow == null) storedRow = CopyRow(timeRow, "Row_Stored", 4, out storedLabel, out storedValue);
    }

    static GameObject CopyRow(Transform src, string name, int offset, out TextMeshProUGUI label, out TextMeshProUGUI valueText)
    {
        GameObject row = Instantiate(src.gameObject, src.parent, false);
        row.name = name;
        row.transform.SetSiblingIndex(src.GetSiblingIndex() + offset);
        Transform l = row.transform.Find("Label"), v = row.transform.Find("Value");
        label = l != null ? l.GetComponent<TextMeshProUGUI>() : null;
        valueText = v != null ? v.GetComponent<TextMeshProUGUI>() : null;
        return row;
    }

    static GameObject CreateStatRow(Transform parent, string name, out TextMeshProUGUI label, out TextMeshProUGUI valueText)
    {
        var row = new GameObject(name);
        row.transform.SetParent(parent, false);
        row.AddComponent<RectTransform>();

        var layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        AddPreferredHeight(row, 44f);

        label = CreateText(row.transform, "Label", string.Empty, 30f, FontStyles.Normal);
        label.color = new Color(0.66f, 0.64f, 0.62f, 1f);
        label.alignment = TextAlignmentOptions.MidlineLeft;

        valueText = CreateText(row.transform, "Value", string.Empty, 32f, FontStyles.Normal);
        valueText.color = new Color(0.94f, 0.92f, 0.90f, 1f);
        valueText.alignment = TextAlignmentOptions.MidlineRight;

        return row;
    }

    static Button CreateButton(Transform parent, string name, out TextMeshProUGUI label)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(300f, 68f);

        // ColorBlock は targetGraphic の色に乗算される。ハイライトで明るくできるよう下地は白にしておく。
        var image = go.AddComponent<Image>();
        image.color = Color.white;

        var button = go.AddComponent<Button>();
        button.targetGraphic = image;

        var colors = button.colors;
        colors.normalColor = new Color(0.13f, 0.12f, 0.12f, 0.92f);
        colors.highlightedColor = new Color(0.30f, 0.28f, 0.26f, 0.96f);
        colors.pressedColor = new Color(0.09f, 0.08f, 0.08f, 1f);
        colors.selectedColor = new Color(0.30f, 0.28f, 0.26f, 0.96f);
        // 表示直後の入力ロック中も見た目は通常のまま（グレーアウトの点滅を避ける）。
        colors.disabledColor = new Color(0.13f, 0.12f, 0.12f, 0.92f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        var layoutElement = go.AddComponent<LayoutElement>();
        layoutElement.preferredWidth = 300f;
        layoutElement.preferredHeight = 68f;

        label = CreateText(go.transform, "Label", string.Empty, 30f, FontStyles.Normal);
        label.color = new Color(0.94f, 0.92f, 0.90f, 1f);
        label.alignment = TextAlignmentOptions.Center;
        StretchFull(label.rectTransform);

        return button;
    }

    // ---------------------------------------------------------------- 部品（TGS 版の告知でも使う）

    public static TextMeshProUGUI CreateText(Transform parent, string name, string text, float fontSize, FontStyles style)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();

        var tmp = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
            tmp.font = TMP_Settings.defaultFontAsset;

        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        return tmp;
    }

    public static Image CreateFullScreenImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        StretchFull(go.AddComponent<RectTransform>());

        var image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static void CreateSpacer(Transform parent, float height)
    {
        var go = new GameObject("Spacer");
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        AddPreferredHeight(go, height);
    }

    static void CreateDivider(Transform parent)
    {
        var go = new GameObject("Divider");
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();

        var image = go.AddComponent<Image>();
        image.color = new Color(1f, 1f, 1f, 0.12f);
        image.raycastTarget = false;
        AddPreferredHeight(go, 2f);
    }

    /// <summary>最低高さだけ確保し、内容が増えたぶんは伸びるようにする。</summary>
    static void AddFlexibleHeight(GameObject go, float minHeight)
    {
        var element = go.GetComponent<LayoutElement>();
        if (element == null)
            element = go.AddComponent<LayoutElement>();

        element.minHeight = minHeight;
        element.preferredHeight = -1f;
    }

    public static void AddPreferredHeight(GameObject go, float height)
    {
        var element = go.GetComponent<LayoutElement>();
        if (element == null)
            element = go.AddComponent<LayoutElement>();

        element.preferredHeight = height;
        element.minHeight = height;
    }

    public static void StretchFull(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }
}
