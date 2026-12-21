using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スロット上に一瞬出す色フラッシュ（移動不可フィードバック等）。フェードして自壊する。
/// インベントリ表示中は timeScale=0 なので unscaledDeltaTime を使う。
/// </summary>
[DisallowMultipleComponent]
public class InventorySlotFlash : MonoBehaviour
{
    [SerializeField] float lifeSeconds = 0.45f;

    Image img;
    Color baseColor;
    float elapsed;

    void Awake()
    {
        img = GetComponent<Image>();
        if (img != null)
            baseColor = img.color;
    }

    void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        if (img != null)
        {
            Color c = baseColor;
            c.a = baseColor.a * (1f - Mathf.Clamp01(elapsed / Mathf.Max(0.05f, lifeSeconds)));
            img.color = c;
        }
        if (elapsed >= lifeSeconds)
            Destroy(gameObject);
    }
}
