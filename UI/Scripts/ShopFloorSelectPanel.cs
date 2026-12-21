using UnityEngine;

/// <summary>
/// 廃止: 階層選択 UI。ダンジョン再入場はショップ内ゲートの通過演出を使う。
/// </summary>
[DisallowMultipleComponent]
public sealed class ShopFloorSelectPanel : MonoBehaviour
{
    void Awake()
    {
        enabled = false;
        gameObject.SetActive(false);
    }
}
