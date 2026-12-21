using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 体験版の終わりの画面の見た目（暗幕・見出し・本文・クリア時間・ボタン）。
/// プレハブ UI/Resources/RuntimeUi/DemoEndingCanvasView.prefab（位置や色はこれを直接直す。2026-10-13）。
/// 動き（尺・セーブ削除・遷移）と文言は <see cref="DemoEndingSequenceController"/>。
///
/// TGS 版はボタンを出さず（<see cref="buttonsRoot"/> を隠す）、記録・告知・QR を <see cref="tgsSlot"/> に実行時に足す。
/// </summary>
[DisallowMultipleComponent]
public sealed class DemoEndingCanvasView : MonoBehaviour, IBakedUi
{
    /// <summary>自前カーソルの直下に潜り込ませる（GameOver と同じ理由）。</summary>
    public const int CanvasSortingOrder = 32759;

    public Canvas canvas;
    [Tooltip("暗幕。GameOverBlackoutHold が持ち越すので、階層の一番上の Image にしておくこと")]
    public Image fadeImage;
    public CanvasGroup panelGroup;
    public TextMeshProUGUI header;
    public TextMeshProUGUI body;
    public TextMeshProUGUI clearTimeLabel;
    public RectTransform tgsSlot;
    public GameObject buttonsRoot;
    public Button wishlistButton;
    public TextMeshProUGUI wishlistLabel;
    public Button toTitleButton;
    public TextMeshProUGUI toTitleLabel;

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

        // 下の HUD へのクリック貫通を止めるため、暗幕自体をブロッカーにする。
        fadeImage = GameOverCanvasView.CreateFullScreenImage(root.transform, "Fade", new Color(0f, 0f, 0f, 0f));
        fadeImage.raycastTarget = true;

        BuildPanel(root.transform);
    }

    void BuildPanel(Transform parent)
    {
        var go = new GameObject("Panel");
        go.transform.SetParent(parent, false);
        GameOverCanvasView.StretchFull(go.AddComponent<RectTransform>());
        panelGroup = go.AddComponent<CanvasGroup>();

        var content = new GameObject("Content");
        content.transform.SetParent(go.transform, false);

        var contentRect = content.AddComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0.5f, 0.5f);
        contentRect.anchorMax = new Vector2(0.5f, 0.5f);
        contentRect.pivot = new Vector2(0.5f, 0.5f);
        contentRect.anchoredPosition = Vector2.zero;

        var layout = content.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.spacing = 26f;

        var fitter = content.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        header = GameOverCanvasView.CreateText(content.transform, "Header", "体験版はここまで", 68f, FontStyles.Bold);
        header.color = new Color(0.96f, 0.94f, 0.90f, 1f);
        header.alignment = TextAlignmentOptions.Center;

        body = GameOverCanvasView.CreateText(content.transform, "Body", "この先で、ボスと戦える。", 34f, FontStyles.Normal);
        body.color = new Color(0.80f, 0.78f, 0.74f, 1f);
        body.alignment = TextAlignmentOptions.Center;

        // クリア時間。本文より一段落として、記録であることが分かる見た目にする。
        clearTimeLabel = GameOverCanvasView.CreateText(content.transform, "ClearTime", string.Empty, 28f, FontStyles.Normal);
        clearTimeLabel.color = new Color(0.62f, 0.60f, 0.56f, 1f);
        clearTimeLabel.alignment = TextAlignmentOptions.Center;

        // TGS 版の記録・告知・QR が入る枠（TGS 版のときだけ中身を足して出す）。
        var slot = new GameObject("TgsBlock");
        slot.transform.SetParent(content.transform, false);
        tgsSlot = slot.AddComponent<RectTransform>();
        var slotLayout = slot.AddComponent<VerticalLayoutGroup>();
        slotLayout.childAlignment = TextAnchor.MiddleCenter;
        slotLayout.childControlWidth = true;
        slotLayout.childControlHeight = true;
        slotLayout.childForceExpandWidth = false;
        slotLayout.childForceExpandHeight = false;
        slotLayout.spacing = 26f;
        slot.SetActive(false);

        buttonsRoot = new GameObject("Buttons");
        buttonsRoot.transform.SetParent(content.transform, false);
        buttonsRoot.AddComponent<RectTransform>();
        var buttonsLayout = buttonsRoot.AddComponent<HorizontalLayoutGroup>();
        buttonsLayout.childAlignment = TextAnchor.MiddleCenter;
        buttonsLayout.childControlWidth = true;
        buttonsLayout.childControlHeight = true;
        buttonsLayout.childForceExpandWidth = false;
        buttonsLayout.childForceExpandHeight = false;
        buttonsLayout.spacing = 24f;
        buttonsLayout.padding = new RectOffset(0, 0, 18, 0);

        wishlistButton = CreateButton(buttonsRoot.transform, "WishlistButton", out wishlistLabel);
        // 死亡画面と同じく真鍮色にして「タイトルへ」と並んでも埋もれないようにする（2026-10-27）。
        var wishlistColors = wishlistButton.colors;
        wishlistColors.normalColor = UiTheme.Brass;
        wishlistColors.highlightedColor = UiTheme.BrassLight;
        wishlistColors.selectedColor = UiTheme.BrassLight;
        wishlistColors.pressedColor = UiTheme.BrassDim;
        wishlistColors.disabledColor = UiTheme.Brass;
        wishlistButton.colors = wishlistColors;
        wishlistLabel.fontStyle = FontStyles.Bold;
        wishlistLabel.color = UiTheme.TextOnBrass;
        toTitleButton = CreateButton(buttonsRoot.transform, "ToTitleButton", out toTitleLabel);
        toTitleLabel.text = "タイトルへ";

        go.SetActive(false);
    }

    static Button CreateButton(Transform parent, string name, out TextMeshProUGUI label)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(340f, 68f);

        // ColorBlock は targetGraphic の色に乗算されるので、下地は白にしておく。
        var image = go.AddComponent<Image>();
        image.color = Color.white;

        var button = go.AddComponent<Button>();
        button.targetGraphic = image;

        var colors = button.colors;
        colors.normalColor = new Color(0.13f, 0.12f, 0.12f, 0.92f);
        colors.highlightedColor = new Color(0.30f, 0.28f, 0.26f, 0.96f);
        colors.pressedColor = new Color(0.09f, 0.08f, 0.08f, 1f);
        colors.selectedColor = new Color(0.30f, 0.28f, 0.26f, 0.96f);
        colors.disabledColor = new Color(0.13f, 0.12f, 0.12f, 0.92f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        var layoutElement = go.AddComponent<LayoutElement>();
        layoutElement.preferredWidth = 340f;
        layoutElement.preferredHeight = 68f;

        label = GameOverCanvasView.CreateText(go.transform, "Label", string.Empty, 30f, FontStyles.Normal);
        label.color = new Color(0.94f, 0.92f, 0.90f, 1f);
        label.alignment = TextAlignmentOptions.Center;
        GameOverCanvasView.StretchFull(label.rectTransform);

        return button;
    }
}
