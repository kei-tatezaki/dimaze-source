using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スプライト背景を CSS object-fit: cover 相当で親 RectTransform 全体を覆う。
/// UI 子要素を持つ親には付けない（背景専用リーフにのみ使用）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
[ExecuteAlways]
public sealed class UiFullScreenCoverImage : MonoBehaviour
{
    RectTransform _rect;
    Image _image;

    void Awake() => Apply();

    void OnEnable() => Apply();

    void OnRectTransformDimensionsChange() => Apply();

#if UNITY_EDITOR
    void OnValidate()
    {
        if (!isActiveAndEnabled)
            return;

        Apply();
    }
#endif

    void Apply()
    {
        if (_rect == null)
            _rect = transform as RectTransform;
        if (_image == null)
            _image = GetComponent<Image>();

        if (_rect == null || _image == null)
            return;

        UiRectTransformUtility.StretchFill(_rect);
        _rect.localScale = Vector3.one;

        if (_image.sprite == null)
            return;

        var parentRect = _rect.parent as RectTransform;
        if (parentRect == null)
            return;

        float parentW = parentRect.rect.width;
        float parentH = parentRect.rect.height;
        if (parentW <= 0f || parentH <= 0f)
            return;

        Vector2 spriteSize = _image.sprite.rect.size;
        if (spriteSize.x <= 0f || spriteSize.y <= 0f)
            return;

        float spriteAspect = spriteSize.x / spriteSize.y;
        float parentAspect = parentW / parentH;

        if (spriteAspect > parentAspect)
            _rect.localScale = new Vector3(spriteAspect / parentAspect, 1f, 1f);
        else
            _rect.localScale = new Vector3(1f, parentAspect / spriteAspect, 1f);

        _image.preserveAspect = false;
    }
}
