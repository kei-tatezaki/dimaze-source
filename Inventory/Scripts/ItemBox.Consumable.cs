using UnityEngine;

public partial class ItemBox
{
    public bool CanDropInventorySlot(int slotIndex) => InventoryDropService.CanDropFromSlot(slotIndex);

    /// <summary>スタック・魔石 Lv 対応。1 個分だけスロットから減らす。</summary>
    public bool TryRemoveOneFromInventorySlot(int slotIndex)
    {
        if (slotIndex < 0 || inventoryItemIds == null || slotIndex >= inventoryItemIds.Count)
            return false;

        string raw = GetInventorySlotRaw(slotIndex);
        if (string.IsNullOrEmpty(raw))
            return false;

        if (VehicleSlotCodec.TryParseInstanceId(raw, out _)
            || VehicleSlotCodec.IsContinuationSlot(raw))
            return false;

        if (MagicStoneSlotCodec.TryParse(raw, out string magicItemId, out int level, out int count))
        {
            if (count <= 1)
                inventoryItemIds[slotIndex] = "";
            else
                inventoryItemIds[slotIndex] = MagicStoneSlotCodec.Encode(magicItemId, level, count - 1);

            NotifyInventoryChanged();
            return true;
        }

        if (ItemStackCodec.TryParse(raw, out string stackItemId, out int stackCount))
        {
            if (stackCount <= 1)
                inventoryItemIds[slotIndex] = "";
            else
                inventoryItemIds[slotIndex] = ItemStackCodec.Encode(stackItemId, stackCount - 1);

            NotifyInventoryChanged();
            return true;
        }

        inventoryItemIds[slotIndex] = "";
        NotifyInventoryChanged();
        return true;
    }
}
