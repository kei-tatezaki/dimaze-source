using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// シーン内 Canvas のスケーラーを起動時に標準設定へ補正する（ビルド解像度差の保険）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasScaler))]
[DefaultExecutionOrder(-200)]
public class UiCanvasScalerBootstrap : MonoBehaviour
{
    void Awake()
    {
        var canvas = GetComponent<Canvas>();
        if (!UiCanvasScalerUtility.IsScreenSpaceCanvas(canvas))
            return;

        UiCanvasScalerUtility.Apply(GetComponent<CanvasScaler>());
    }
}
