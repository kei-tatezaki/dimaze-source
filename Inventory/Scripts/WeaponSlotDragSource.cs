using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 武器装備枠からのドラッグ元（インベントリへ戻す）。
/// </summary>
public class WeaponSlotDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        var box = ItemBox.instance;
        if (box == null) return;
        var id = box.GetEquippedWeaponItemId();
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

