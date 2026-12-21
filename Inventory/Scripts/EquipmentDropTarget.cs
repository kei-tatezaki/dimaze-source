using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 武器装備枠のドロップ先（インベントリから武器を装備）。
/// </summary>
public class EquipmentDropTarget : MonoBehaviour, IDropHandler
{
    [Tooltip("控え武器枠のドロップ先として使う（OFF なら手の武器枠）")]
    [SerializeField] bool reserveWeaponSlot;

    public void OnDrop(PointerEventData eventData)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
        {
            DragRuntimeState.Clear();
            return;
        }

        if (DragRuntimeState.Kind != DragRuntimeState.SourceKind.Inventory) return;
        var box = ItemBox.instance;
        if (box == null) return;

        bool changed = reserveWeaponSlot
            ? box.EquipReserveWeaponFromInventory(DragRuntimeState.InventorySlotIndex)
            : box.EquipWeaponFromInventory(DragRuntimeState.InventorySlotIndex);
        DragRuntimeState.Clear();

        if (changed && ItemBoxUI.instance != null)
            ItemBoxUI.instance.RefreshAllSlotsUI();
    }
}

