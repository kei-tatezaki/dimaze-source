using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スクロール詠唱中の 1 行通知（左下）の見た目。
/// プレハブ UI/Resources/RuntimeUi/ItemUseCastBannerView.prefab（位置や色はこれを直接直す。2026-10-13）。
/// 出し入れは <see cref="ItemUseCastBannerUI"/>。
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemUseCastBannerView : MonoBehaviour, IBakedUi
{
    public const int SortOrder = 60015;

    public CanvasGroup canvasGroup;
    public TMP_Text label;

    public void BakeLayout()
    {
        GameObject root = gameObject;
        if (root.GetComponent<RectTransform>() == null)
            root.AddComponent<RectTransform>();

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(root.transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortOrder;
        UiCanvasScalerUtility.Apply(canvasGo.GetComponent<CanvasScaler>());

        var rowGo = new GameObject("Row", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        rowGo.transform.SetParent(canvasGo.transform, false);
        var rowRt = rowGo.GetComponent<RectTransform>();
        rowRt.anchorMin = new Vector2(0f, 0f);
        rowRt.anchorMax = new Vector2(0f, 0f);
        rowRt.pivot = new Vector2(0f, 0f);
        rowRt.anchoredPosition = new Vector2(24f, 96f);
        rowRt.sizeDelta = new Vector2(420f, 44f);
        rowGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
        canvasGroup = rowGo.GetComponent<CanvasGroup>();

        var go = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(rowGo.transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(12f, 6f);
        rt.offsetMax = new Vector2(-12f, -6f);
        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
            tmp.font = TMP_Settings.defaultFontAsset;
        tmp.fontSize = 22f;
        tmp.fontStyle = FontStyles.Normal;
        tmp.color = new Color(0.95f, 0.95f, 0.95f, 1f);
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
        label = tmp;
    }
}
