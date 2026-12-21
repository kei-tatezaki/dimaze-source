using System.Collections.Generic;
using UnityEngine;

public partial class ItemBox
{
    public int GetInventoryStackCount(int slotIndex)
    {
        string raw = GetInventorySlotRaw(slotIndex);
        if (MagicStoneSlotCodec.TryParse(raw, out _, out _, out int magicCount))
            return magicCount;

        if (ItemStackCodec.TryParse(raw, out _, out int count))
            return count;

        return string.IsNullOrEmpty(GetInventoryItemId(slotIndex)) ? 0 : 1;
    }

    public void ConsolidateInventoryStacks()
    {
        if (inventoryItemIds == null)
            return;

        var before = new List<string>(inventoryItemIds);
        ConsolidateMagicStoneStacks();
        ConsolidateStackableItemStacks();

        if (!InventorySlotsEqual(before, inventoryItemIds))
            NotifyInventoryChanged();
    }

    static bool InventorySlotsEqual(List<string> a, List<string> b)
    {
        if (a == null || b == null)
            return a == b;

        if (a.Count != b.Count)
            return false;

        for (int i = 0; i < a.Count; i++)
        {
            if ((a[i] ?? "") != (b[i] ?? ""))
                return false;
        }

        return true;
    }

    public void ConsolidateStackableItemStacks()
    {
        if (inventoryItemIds == null)
            return;

        // itemId -> そのアイテムが入っている「既存スロット」の並び（手前から）
        var slotsByItem = new Dictionary<string, List<int>>();
        for (int i = 0; i < inventoryItemIds.Count; i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (string.IsNullOrEmpty(raw))
                continue;

            if (MagicStoneSlotCodec.IsEncoded(raw)
                || VehicleSlotCodec.IsContinuationSlot(raw)
                || VehicleSlotCodec.TryParseInstanceId(raw, out _))
                continue;

            if (!ItemStackCodec.TryParse(raw, out string itemId, out _))
                itemId = raw;

            ItemData data = GetItemData(itemId);
            if (data == null || data.IsVehicle || MagicStoneRules.IsMagicStone(data) || data.maxStack <= 1)
                continue;

            if (!slotsByItem.TryGetValue(itemId, out var list))
            {
                list = new List<int>();
                slotsByItem[itemId] = list;
            }
            list.Add(i);
        }

        // 同種スタックが2つ以上あるときだけ、その既存スロット内でマージする。
        // 単独スタックは触らない＝手動で置いた位置を維持する（先頭への詰め直しをしない）。
        foreach (var kv in slotsByItem)
        {
            List<int> slots = kv.Value;
            if (slots.Count <= 1)
                continue;

            ItemData data = GetItemData(kv.Key);
            if (data == null)
                continue;

            int maxStack = Mathf.Max(1, data.maxStack);

            int total = 0;
            foreach (int idx in slots)
            {
                string raw = inventoryItemIds[idx] ?? "";
                total += ItemStackCodec.TryParse(raw, out _, out int c) ? c : 1;
            }

            int remaining = total;
            foreach (int idx in slots)
            {
                int place = Mathf.Min(remaining, maxStack);
                if (place > 0)
                {
                    SetStackSlotInInventory(idx, kv.Key, place);
                    remaining -= place;
                }
                else
                {
                    inventoryItemIds[idx] = "";
                }
            }
        }
    }

    bool TryAddStackableToInventory(string itemId, int countToAdd, int maxStack)
    {
        if (!CanAddStackableToInventory(itemId, countToAdd, maxStack))
        {
            Debug.LogWarning("[ItemBox] インベントリが満杯です。");
            return false;
        }

        if (inventoryItemIds == null || countToAdd <= 0)
            return false;

        int remaining = countToAdd;

        for (int i = 0; i < GetUsableInventorySlotLimit() && remaining > 0; i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (!TryGetStackableSlotContribution(raw, itemId, out int slotCount))
                continue;
            if (slotCount >= maxStack)
                continue;

            int add = Mathf.Min(remaining, maxStack - slotCount);
            SetStackSlotInInventory(i, itemId, slotCount + add);
            remaining -= add;
        }

        while (remaining > 0)
        {
            int empty = FindFirstEmptyInventorySlotIndex();
            if (empty < 0)
                break;

            int place = Mathf.Min(remaining, maxStack);
            SetStackSlotInInventory(empty, itemId, place);
            remaining -= place;
        }

        if (remaining < countToAdd)
        {
            NotifyInventoryChanged();
            return remaining == 0;
        }

        Debug.LogWarning("[ItemBox] インベントリが満杯です。");
        return false;
    }

    bool CanAddStackableToInventory(string itemId, int countToAdd, int maxStack)
    {
        if (inventoryItemIds == null || countToAdd <= 0)
            return false;

        int remaining = countToAdd;

        for (int i = 0; i < GetUsableInventorySlotLimit() && remaining > 0; i++)
        {
            string raw = inventoryItemIds[i] ?? "";
            if (!TryGetStackableSlotContribution(raw, itemId, out int slotCount))
                continue;
            if (slotCount >= maxStack)
                continue;

            int add = Mathf.Min(remaining, maxStack - slotCount);
            remaining -= add;
        }

        while (remaining > 0)
        {
            if (FindFirstEmptyInventorySlotIndex() < 0)
                return false;

            int place = Mathf.Min(remaining, maxStack);
            remaining -= place;
        }

        return true;
    }

    void PlaceStackableCounts(string itemId, int totalCount, int maxStack)
    {
        int remaining = totalCount;
        while (remaining > 0)
        {
            int empty = FindFirstEmptyInventorySlotIndex();
            if (empty < 0)
                break;

            int place = Mathf.Min(remaining, maxStack);
            SetStackSlotInInventory(empty, itemId, place);
            remaining -= place;
        }
    }

    public int FindFirstEmptyInventorySlotIndex()
    {
        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            if (string.IsNullOrEmpty(inventoryItemIds[i]))
                return i;
        }

        return -1;
    }

    void SetStackSlotInInventory(int slotIndex, string itemId, int count)
    {
        inventoryItemIds[slotIndex] = count > 1 ? ItemStackCodec.Encode(itemId, count) : itemId;
    }

    static bool TryGetStackableSlotContribution(string raw, string itemId, out int count)
    {
        if (ItemStackCodec.TryParse(raw, out string stackItemId, out count))
            return stackItemId == itemId;

        if (raw == itemId)
        {
            count = 1;
            return true;
        }

        count = 0;
        return false;
    }
}
