using UnityEngine;

public partial class ItemBox
{
    public int GetHotbarStackCount(int hotbarIndex)
    {
        string raw = GetHotbarSlotRaw(hotbarIndex);
        if (MagicStoneSlotCodec.TryParse(raw, out _, out _, out int magicCount))
            return magicCount;

        if (ItemStackCodec.TryParse(raw, out _, out int count))
            return count;

        return string.IsNullOrEmpty(GetHotbarItemId(hotbarIndex)) ? 0 : 1;
    }

    public bool CanAddDroppedItemToHotbarFirst(string itemId, int magicStoneLevel = -1)
    {
        if (!ItemHotbarRules.CanPlaceInHotbar(itemId, this))
            return false;

        ItemData data = GetItemData(itemId);
        if (data == null)
            return false;

        if (MagicStoneRules.IsMagicStone(data))
            return CanAddMagicStoneToHotbar(itemId, magicStoneLevel);

        if (data.maxStack > 1)
            return CanAddStackableToHotbar(itemId, 1, data.maxStack);

        return CanAddSingleItemToHotbar(itemId);
    }

    public bool TryAddDroppedItemToHotbarFirst(string itemId, int magicStoneLevel = -1)
    {
        EnsureHotbarSlotCapacity();
        if (!ItemHotbarRules.CanPlaceInHotbar(itemId, this))
            return false;

        ItemData data = GetItemData(itemId);
        if (data == null)
            return false;

        if (MagicStoneRules.IsMagicStone(data))
            return TryAddMagicStoneToHotbar(itemId, magicStoneLevel);

        if (data.maxStack > 1)
            return TryAddStackableToHotbar(itemId, 1, data.maxStack);

        return TryAddSingleItemToHotbar(itemId);
    }

    bool CanAddSingleItemToHotbar(string itemId)
    {
        int unlocked = GetUnlockedHotbarSlotCount();
        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
        {
            if (string.IsNullOrEmpty(GetHotbarSlotRaw(i)))
                return true;
        }

        return false;
    }

    bool TryAddSingleItemToHotbar(string itemId)
    {
        EnsureHotbarSlotCapacity();
        int unlocked = GetUnlockedHotbarSlotCount();
        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
        {
            if (!string.IsNullOrEmpty(GetHotbarSlotRaw(i)))
                continue;

            SetHotbarSlotRaw(i, itemId);
            if (GetHotbarItemId(i) != itemId)
                continue;

            NotifyInventoryChanged();
            PlayerItemHotbarHud.RefreshIfActive();
            PlayerItemHotbarHud.PlaySlotPulseIfActive(i);
            return true;
        }

        return false;
    }

    bool CanAddStackableToHotbar(string itemId, int countToAdd, int maxStack)
    {
        EnsureHotbarSlotCapacity();
        if (hotbarItemIds == null || countToAdd <= 0)
            return false;

        int remaining = countToAdd;
        int unlocked = GetUnlockedHotbarSlotCount();

        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount && remaining > 0; i++)
        {
            string raw = GetHotbarSlotRaw(i);
            if (!TryGetStackableSlotContribution(raw, itemId, out int slotCount))
                continue;
            if (slotCount >= maxStack)
                continue;

            int add = Mathf.Min(remaining, maxStack - slotCount);
            remaining -= add;
        }

        while (remaining > 0)
        {
            if (FindFirstEmptyHotbarSlotIndex() < 0)
                return false;

            int place = Mathf.Min(remaining, maxStack);
            remaining -= place;
        }

        return true;
    }

    bool TryAddStackableToHotbar(string itemId, int countToAdd, int maxStack)
    {
        EnsureHotbarSlotCapacity();
        if (!CanAddStackableToHotbar(itemId, countToAdd, maxStack))
            return false;

        if (hotbarItemIds == null || countToAdd <= 0)
            return false;

        int remaining = countToAdd;
        int unlocked = GetUnlockedHotbarSlotCount();
        int lastTouchedIndex = -1;

        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount && remaining > 0; i++)
        {
            string raw = GetHotbarSlotRaw(i);
            if (!TryGetStackableSlotContribution(raw, itemId, out int slotCount))
                continue;
            if (slotCount >= maxStack)
                continue;

            int add = Mathf.Min(remaining, maxStack - slotCount);
            SetStackSlotInHotbar(i, itemId, slotCount + add);
            remaining -= add;
            lastTouchedIndex = i;
        }

        while (remaining > 0)
        {
            int empty = FindFirstEmptyHotbarSlotIndex();
            if (empty < 0)
                break;

            int place = Mathf.Min(remaining, maxStack);
            SetStackSlotInHotbar(empty, itemId, place);
            remaining -= place;
            lastTouchedIndex = empty;
        }

        if (remaining < countToAdd)
        {
            NotifyInventoryChanged();
            if (lastTouchedIndex >= 0)
                PlayerItemHotbarHud.PlaySlotPulseIfActive(lastTouchedIndex);
            PlayerItemHotbarHud.RefreshIfActive();
            return remaining == 0;
        }

        return false;
    }

    bool CanAddMagicStoneToHotbar(string itemId, int magicStoneLevel)
    {
        EnsureHotbarSlotCapacity();
        if (FindFirstEmptyHotbarSlotIndex() >= 0)
            return true;

        int level = magicStoneLevel > 0 ? magicStoneLevel : MagicStoneRules.LevelFromEnemyLevel(1);
        int unlocked = GetUnlockedHotbarSlotCount();
        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
        {
            if (MagicStoneSlotCodec.TryParse(GetHotbarSlotRaw(i), out string existingId, out int existingLevel, out int count)
                && existingId == itemId
                && existingLevel == level)
                return true;
        }

        return false;
    }

    bool TryAddMagicStoneToHotbar(string itemId, int magicStoneLevel)
    {
        EnsureHotbarSlotCapacity();
        int level = magicStoneLevel > 0 ? magicStoneLevel : MagicStoneRules.LevelFromEnemyLevel(1);
        int unlocked = GetUnlockedHotbarSlotCount();

        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
        {
            if (!MagicStoneSlotCodec.TryParse(GetHotbarSlotRaw(i), out string existingId, out int existingLevel, out int count))
                continue;
            if (existingId != itemId || existingLevel != level)
                continue;

            SetHotbarSlotRaw(i, MagicStoneSlotCodec.Encode(itemId, level, count + 1));
            NotifyInventoryChanged();
            PlayerItemHotbarHud.RefreshIfActive();
            PlayerItemHotbarHud.PlaySlotPulseIfActive(i);
            return true;
        }

        int empty = FindFirstEmptyHotbarSlotIndex();
        if (empty < 0)
            return false;

        SetHotbarSlotRaw(empty, MagicStoneSlotCodec.Encode(itemId, level, 1));
        NotifyInventoryChanged();
        PlayerItemHotbarHud.RefreshIfActive();
        PlayerItemHotbarHud.PlaySlotPulseIfActive(empty);
        return true;
    }

    int FindFirstEmptyHotbarSlotIndex()
    {
        EnsureHotbarSlotCapacity();
        int unlocked = GetUnlockedHotbarSlotCount();
        for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
        {
            if (string.IsNullOrEmpty(GetHotbarSlotRaw(i)))
                return i;
        }

        return -1;
    }

    void SetStackSlotInHotbar(int hotbarIndex, string itemId, int count)
    {
        SetHotbarSlotRaw(hotbarIndex, count > 1 ? ItemStackCodec.Encode(itemId, count) : itemId);
    }

    public bool CanMoveBackpackItem(int fromSlot, int toSlot)
    {
        if (fromSlot == toSlot)
            return false;

        string fromId = GetInventoryItemId(fromSlot);
        string toId = GetInventoryItemId(toSlot);
        if (string.IsNullOrEmpty(fromId) && string.IsNullOrEmpty(toId))
            return false;

        return true;
    }
}
