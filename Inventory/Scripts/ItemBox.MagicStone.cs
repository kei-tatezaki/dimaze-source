using System.Collections.Generic;
using UnityEngine;

public partial class ItemBox
{
    public int GetInventoryMagicStoneLevel(int slotIndex)
    {
        if (MagicStoneSlotCodec.TryParse(GetInventorySlotRaw(slotIndex), out _, out int level, out _))
            return level;

        string itemId = GetInventoryItemId(slotIndex);
        return MagicStoneRules.IsMagicStone(GetItemData(itemId)) ? 1 : 0;
    }

    public int GetInventoryMagicStoneCount(int slotIndex)
    {
        if (MagicStoneSlotCodec.TryParse(GetInventorySlotRaw(slotIndex), out _, out _, out int count))
            return count;

        return string.IsNullOrEmpty(GetInventoryItemId(slotIndex)) ? 0 : 1;
    }

    public bool CanAddMagicStoneToInventory(string itemId, int level = -1)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = GetItemData(itemId);
        if (!MagicStoneRules.IsMagicStone(data))
            return CanAddItemToInventory(itemId);

        // 魔石は消費アイテムではないので、ホットバーには入れない（ItemHotbarRules に従う）
        if (ItemHotbarRules.CanPlaceInHotbar(data) && CanAddMagicStoneToHotbar(itemId, level))
            return true;

        if (inventoryItemIds == null)
            return false;

        level = MagicStoneRules.ClampLevel(level < 0 ? 1 : level);
        int maxStack = Mathf.Max(1, data.maxStack);

        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (!MagicStoneSlotCodec.TryParse(raw, out string parsedId, out int slotLevel, out int slotCount))
                continue;

            if (parsedId == itemId && slotLevel == level && slotCount < maxStack)
                return true;
        }

        return FindFirstEmptyInventorySlotIndex() >= 0;
    }

    public bool TryAddMagicStoneToInventory(string itemId, int level = -1)
    {
        if (!CanAddMagicStoneToInventory(itemId, level))
        {
            Debug.LogWarning("[ItemBox] インベントリが満杯です。");
            return false;
        }

        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = GetItemData(itemId);
        if (!MagicStoneRules.IsMagicStone(data))
            return TryAddItemToInventory(itemId);

        if (ItemHotbarRules.CanPlaceInHotbar(data) && TryAddMagicStoneToHotbar(itemId, level))
            return true;

        if (inventoryItemIds == null)
            return false;

        level = MagicStoneRules.ClampLevel(level < 0 ? 1 : level);
        int maxStack = Mathf.Max(1, data.maxStack);

        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (!MagicStoneSlotCodec.TryParse(raw, out string parsedId, out int slotLevel, out int slotCount))
                continue;

            if (parsedId != itemId || slotLevel != level || slotCount >= maxStack)
                continue;

            inventoryItemIds[i] = MagicStoneSlotCodec.Encode(itemId, level, slotCount + 1);
            NotifyInventoryChanged();
            return true;
        }

        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            if (!string.IsNullOrEmpty(inventoryItemIds[i]))
                continue;

            inventoryItemIds[i] = MagicStoneSlotCodec.Encode(itemId, level, 1);
            NotifyInventoryChanged();
            return true;
        }

        Debug.LogWarning("[ItemBox] インベントリが満杯です。");
        return false;
    }

    public void ConsolidateMagicStoneStacks()
    {
        if (inventoryItemIds == null)
            return;

        var totals = new Dictionary<string, (string itemId, int level, int count)>();
        for (int i = 0; i < inventoryItemIds.Count; i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (!MagicStoneSlotCodec.TryParse(raw, out string itemId, out int level, out int count))
                continue;

            string key = MagicStoneRules.GetStackGroupKey(itemId, level);
            if (!totals.TryGetValue(key, out var entry))
                totals[key] = (itemId, level, count);
            else
                totals[key] = (itemId, level, entry.count + count);

            inventoryItemIds[i] = "";
        }

        foreach (KeyValuePair<string, (string itemId, int level, int count)> kv in totals)
        {
            ItemData data = GetItemData(kv.Value.itemId);
            int maxStack = data != null ? Mathf.Max(1, data.maxStack) : 99;
            PlaceMagicStoneCounts(kv.Value.itemId, kv.Value.level, kv.Value.count, maxStack);
        }
    }

    void PlaceMagicStoneCounts(string itemId, int level, int totalCount, int maxStack)
    {
        int remaining = totalCount;
        while (remaining > 0)
        {
            int empty = FindFirstEmptyInventorySlotIndex();
            if (empty < 0)
                break;

            int place = Mathf.Min(remaining, maxStack);
            inventoryItemIds[empty] = MagicStoneSlotCodec.Encode(itemId, level, place);
            remaining -= place;
        }
    }

    public bool CanAddDroppedItemToInventory(string itemId, int magicStoneLevel = -1)
    {
        if (CanAddDroppedItemToHotbarFirst(itemId, magicStoneLevel))
            return true;

        ItemData data = GetItemData(itemId);
        if (MagicStoneRules.IsMagicStone(data))
            return CanAddMagicStoneToInventory(itemId, magicStoneLevel);

        return CanAddItemToInventory(itemId);
    }

    public bool TryAddDroppedItemToInventory(string itemId, int magicStoneLevel = -1)
    {
        if (TryAddDroppedItemToHotbarFirst(itemId, magicStoneLevel))
            return true;

        ItemData data = GetItemData(itemId);
        if (MagicStoneRules.IsMagicStone(data))
            return TryAddMagicStoneToInventory(itemId, magicStoneLevel);

        return TryAddItemToInventory(itemId);
    }
}
