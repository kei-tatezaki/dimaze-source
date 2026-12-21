using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 体装備スロットのドラッグ元マーカー（将来のドラッグ実装用）。
/// </summary>
public class BodySlotDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        var box = ItemBox.instance;
        var body = this.GetComponentOrNull<EquipmentSlotBody>() ?? GetComponentInParent<EquipmentSlotBody>();
        if (box == null || body == null) return;
        var id = box.GetEquippedBodyItemId(body.slotIndex);
        if (string.IsNullOrEmpty(id)) return;
        // 古いドロップ先（DragRuntimeState を見て装備する）は使わない。移動はクリック移動の規則で InventoryDragDrop が行う
        InventoryDragDrop.Begin(eventData, id);
    }

    public void OnDrag(PointerEventData eventData)
    {
        InventoryDragDrop.Drag(eventData);
    }
    public void OnEndDrag(PointerEventData eventData)
    {
        InventoryDragDrop.Finish(eventData, gameObject);
        DragRuntimeState.Clear();
    }
}

