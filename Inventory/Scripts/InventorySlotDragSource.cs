using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// インベントリスロット（Slot0〜・ホットバー含む）のドラッグ元。
/// 2026-10-08: ドラッグ＆ドロップを戻した。中身はクリック移動の仕組みを使う（<see cref="InventoryDragDrop"/>）。
/// </summary>
public class InventorySlotDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public void OnBeginDrag(PointerEventData eventData)
    {
        ItemBox box = ItemBox.instance;
        InventorySlotClickInfo info = this.GetComponentOrNull<InventorySlotClickInfo>() ?? GetComponentInParent<InventorySlotClickInfo>();
        if (box == null || info == null || info.slotIndex < 0)
            return;

        string id = box.GetUiSlotItemId(info.slotIndex);
        if (string.IsNullOrEmpty(id))
            return;

        InventoryDragDrop.Begin(eventData, id);
    }

    public void OnDrag(PointerEventData eventData) => InventoryDragDrop.Drag(eventData);

    public void OnEndDrag(PointerEventData eventData)
    {
        InventorySlotClickInfo info = this.GetComponentOrNull<InventorySlotClickInfo>() ?? GetComponentInParent<InventorySlotClickInfo>();
        InventoryDragDrop.Finish(eventData, info != null ? info.gameObject : gameObject);
        DragRuntimeState.Clear();
    }
}
