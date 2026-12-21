using UnityEngine;

/// <summary>
/// スロットグリッド用。列・行・スロット用スプライトを保持。
/// Main Canvas の SlotGrid / HotbarSlotRow / BackpackSlotGrid にアタッチ（データ保持のみ）。
/// </summary>
public class ItemSlotGrid : MonoBehaviour
{
    [Tooltip("列数")]
    public int columns = 10;
    [Tooltip("行数")]
    public int rows = 4;
    [Tooltip("スロット背景用スプライト")]
    public Sprite slotSprite;
    [Tooltip("アイコン未設定時のフォールバック")]
    public Sprite itemIconFallback;

    [Header("分割レイアウト（任意）")]
    [Tooltip("Slot0〜9 の親。未設定時は子 Transform 名 HotbarSlotRow を検索")]
    public RectTransform hotbarSlotRow;
    [Tooltip("Slot10〜39 の親。未設定時は子 Transform 名 BackpackSlotGrid を検索")]
    public RectTransform backpackSlotGrid;

    public const int HotbarUiRows = 1;
    public const int BackpackUiRows = 3;

    void Awake() => ResolveSplitLayoutRefsIfMissing();

    public void ResolveSplitLayoutRefsIfMissing()
    {
        if (hotbarSlotRow == null)
        {
            Transform found = transform.Find("HotbarSlotRow");
            if (found != null)
                hotbarSlotRow = found as RectTransform;
        }

        if (backpackSlotGrid == null)
        {
            Transform found = transform.Find("BackpackSlotGrid");
            if (found != null)
                backpackSlotGrid = found as RectTransform;
        }
    }
}
