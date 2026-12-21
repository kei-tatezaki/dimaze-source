using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面 UI の CanvasScaler をプロジェクト標準（1920x1080・Match 0.5）に揃える。
/// </summary>
public static class UiCanvasScalerUtility
{
    public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);
    public const float MatchWidthOrHeight = 0.5f;

    public static bool IsScreenSpaceCanvas(Canvas canvas)
    {
        return canvas != null
            && canvas.renderMode != RenderMode.WorldSpace;
    }

    public static void Apply(CanvasScaler scaler)
    {
        if (scaler == null)
            return;

        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = MatchWidthOrHeight;
    }

    public static CanvasScaler Apply(GameObject canvasRoot)
    {
        if (canvasRoot == null)
            return null;

        var scaler = canvasRoot.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = canvasRoot.AddComponent<CanvasScaler>();

        Apply(scaler);
        return scaler;
    }
}
