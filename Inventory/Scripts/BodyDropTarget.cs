using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 体装備スロットのドロップ先マーカー（将来のドラッグ実装用）。
/// </summary>
public class BodyDropTarget : MonoBehaviour, IDropHandler
{
    public void OnDrop(PointerEventData eventData)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
        {
            DragRuntimeState.Clear();
            return;
        }

        var box = ItemBox.instance;
        var body = this.GetComponentOrNull<EquipmentSlotBody>() ?? GetComponentInParent<EquipmentSlotBody>();
        if (box == null || body == null) return;

        bool changed = false;

        if (DragRuntimeState.Kind == DragRuntimeState.SourceKind.Inventory)
        {
            changed = box.EquipBodyFromInventory(DragRuntimeState.InventorySlotIndex, body.slotIndex);
        }
        else if (DragRuntimeState.Kind == DragRuntimeState.SourceKind.BodySlot)
        {
            if (DragRuntimeState.BodySlotIndex != body.slotIndex)
            {
                changed = box.SwapBodySlots(DragRuntimeState.BodySlotIndex, body.slotIndex);
            }
        }

        DragRuntimeState.Clear();

        if (changed && ItemBoxUI.instance != null)
            ItemBoxUI.instance.RefreshAllSlotsUI();
    }
}
