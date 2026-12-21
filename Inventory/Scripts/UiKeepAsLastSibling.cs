using UnityEngine;

/// <summary>
/// 移動モードのハイライトが Icon 等に隠れないよう、毎フレーム最後尾の兄弟へ回す。
/// </summary>
[DisallowMultipleComponent]
public sealed class UiKeepAsLastSibling : MonoBehaviour
{
    void LateUpdate()
    {
        Transform parent = transform.parent;
        if (parent == null)
            return;

        if (transform.GetSiblingIndex() != parent.childCount - 1)
            transform.SetAsLastSibling();
    }
}
