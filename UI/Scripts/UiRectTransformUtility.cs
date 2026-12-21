using UnityEngine;

/// <summary>
/// UI RectTransform の共通レイアウト補助。
/// </summary>
public static class UiRectTransformUtility
{
    public static void StretchFill(RectTransform rect)
    {
        if (rect == null)
            return;

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
    }
}
