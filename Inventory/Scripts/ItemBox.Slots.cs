using System.Collections.Generic;
using UnityEngine;

public partial class ItemBox
{
    [Header("アイテムバー（ホットバー）")]
    [SerializeField] List<string> hotbarItemIds = new()
    {
        "", "", "", "", "", "", "", "", "", "",
    };

    public int HotbarSlotCount => hotbarItemIds != null ? hotbarItemIds.Count : 0;

    public int UiSlotCount => ItemBoxUiSlots.UiCount;

    public void EnsureInventorySlotCapacity()
    {
        EnsureHotbarSlotCapacity();
        EnsureBackpackSlotCapacity();
    }

    void EnsureHotbarSlotCapacity()
    {
        if (hotbarItemIds == null)
            hotbarItemIds = new List<string>();

        while (hotbarItemIds.Count < ItemHotbarRules.SlotCount)
            hotbarItemIds.Add("");
    }

    void EnsureBackpackSlotCapacity()
    {
        if (inventoryItemIds == null)
            return;

        while (inventoryItemIds.Count < GameSlotSaveData.MaxInventorySlots)
            inventoryItemIds.Add("");
    }

    public bool IsUiSlotUnlocked(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex) < GetUnlockedHotbarSlotCount();

        if (!ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return false;

        return ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex) < GetUnlockedInventorySlotCount();
    }

    public bool IsExpandedUiSlot(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
        {
            int hotbarIndex = ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex);
            return hotbarIndex >= GameSlotSaveData.DefaultHotbarSlots
                && hotbarIndex < GetUnlockedHotbarSlotCount();
        }

        if (!ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return false;

        int backpackIndex = ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex);
        return backpackIndex >= GameSlotSaveData.DefaultInventorySlots
            && backpackIndex < GetUnlockedInventorySlotCount();
    }

    public string GetHotbarSlotRaw(int hotbarIndex)
    {
        if (hotbarIndex < 0 || hotbarItemIds == null || hotbarIndex >= hotbarItemIds.Count)
            return "";

        return hotbarItemIds[hotbarIndex] ?? "";
    }

    public string GetHotbarItemId(int hotbarIndex) =>
        GetItemIdFromRaw(GetHotbarSlotRaw(hotbarIndex));

    public void SetHotbarSlotRaw(int hotbarIndex, string raw)
    {
        if (hotbarIndex < 0)
            return;

        EnsureHotbarSlotCapacity();
        if (hotbarItemIds == null)
            return;

        while (hotbarItemIds.Count <= hotbarIndex)
            hotbarItemIds.Add("");

        hotbarItemIds[hotbarIndex] = raw ?? "";
    }

    public string GetUiSlotRaw(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return GetHotbarSlotRaw(ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex));

        if (ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return GetInventorySlotRaw(ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex));

        return "";
    }

    public string GetUiSlotItemId(int uiSlotIndex) =>
        GetItemIdFromRaw(GetUiSlotRaw(uiSlotIndex));

    /// <summary>UIスロットのスタック数（空なら0、非スタック品は1）。</summary>
    public int GetUiSlotStackCount(int uiSlotIndex)
    {
        string raw = GetUiSlotRaw(uiSlotIndex);
        if (string.IsNullOrEmpty(GetItemIdFromRaw(raw)))
            return 0;

        if (MagicStoneSlotCodec.TryParse(raw, out _, out _, out int magicCount))
            return magicCount;

        if (ItemStackCodec.TryParse(raw, out _, out int count))
            return count;

        return 1;
    }

    public void SetUiSlotRaw(int uiSlotIndex, string raw)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            SetHotbarSlotRaw(ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex), raw);
        else if (ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            SetInventoryItemId(ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex), raw);
    }

    /// <summary>
    /// UI 枠を丸ごと空にする（売却用）。
    ///
    /// <para>
    /// バックパックは <see cref="ClearInventorySlot"/> に委譲（乗り物の連結枠の始末もそこにある）。
    /// アイテムバーは連結枠を持たないので、ここで直接空にする。
    /// **この経路が無かったせいで、アイテムバーの品は売却対象外になっていた。**
    /// </para>
    /// </summary>
    public bool ClearUiSlot(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return ClearInventorySlot(ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex));

        if (!ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return false;

        int hotbarIndex = ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex);
        string raw = GetHotbarSlotRaw(hotbarIndex);
        if (string.IsNullOrEmpty(raw))
            return false;

        // 乗り物はアイテムバーに置けない規則（ItemHotbarRules）だが、
        // 万一入っていても連結枠の始末がここに無いので触らない。
        if (VehicleSlotCodec.IsContinuationSlot(raw)
            || VehicleSlotCodec.TryParseInstanceId(raw, out _))
            return false;

        SetHotbarSlotRaw(hotbarIndex, "");
        NotifyInventoryChanged();
        return true;
    }

    public int ResolveUiContextSlot(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return uiSlotIndex;

        int backpackIndex = ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex);
        int resolved = ResolveInventoryContextSlot(backpackIndex);
        return resolved >= 0 ? ItemBoxUiSlots.BackpackToUiIndex(resolved) : -1;
    }

    public bool MoveUiSlotItem(int fromUi, int toUi)
    {
        if (fromUi < 0 || toUi < 0 || fromUi == toUi)
            return false;

        if (!IsUiSlotUnlocked(fromUi) || !IsUiSlotUnlocked(toUi))
            return false;

        if (!CanMoveUiSlotItem(fromUi, toUi))
            return false;

        string fromRaw = GetUiSlotRaw(fromUi);
        string toRaw = GetUiSlotRaw(toUi);
        SetUiSlotRaw(fromUi, toRaw);
        SetUiSlotRaw(toUi, fromRaw);
        NotifyInventoryChanged();
        return true;
    }

    public bool CanMoveUiSlotItem(int fromUi, int toUi)
    {
        if (fromUi == toUi)
            return false;

        string fromId = GetUiSlotItemId(fromUi);
        string toId = GetUiSlotItemId(toUi);

        if (ItemBoxUiSlots.IsHotbarUiSlot(toUi)
            && !string.IsNullOrEmpty(fromId)
            && !ItemHotbarRules.CanPlaceInHotbar(fromId, this))
            return false;

        if (ItemBoxUiSlots.IsHotbarUiSlot(fromUi)
            && !string.IsNullOrEmpty(toId)
            && !ItemHotbarRules.CanPlaceInHotbar(toId, this))
            return false;

        if (ItemBoxUiSlots.IsHotbarUiSlot(fromUi) || ItemBoxUiSlots.IsHotbarUiSlot(toUi))
            return true;

        return CanMoveBackpackItem(
            ItemBoxUiSlots.ToBackpackIndex(fromUi),
            ItemBoxUiSlots.ToBackpackIndex(toUi));
    }

    public bool TryRemoveOneFromUiSlot(int uiSlotIndex)
    {
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return TryRemoveOneFromHotbarSlot(ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex));

        if (ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return TryRemoveOneFromInventorySlot(ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex));

        return false;
    }

    public int GetUiMagicStoneLevel(int uiSlotIndex) =>
        ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex)
            ? GetHotbarMagicStoneLevel(ItemBoxUiSlots.ToHotbarIndex(uiSlotIndex))
            : GetInventoryMagicStoneLevel(ItemBoxUiSlots.ToBackpackIndex(uiSlotIndex));

    public int GetHotbarMagicStoneLevel(int hotbarIndex)
    {
        if (MagicStoneSlotCodec.TryParse(GetHotbarSlotRaw(hotbarIndex), out _, out int level, out _))
            return level;

        string itemId = GetHotbarItemId(hotbarIndex);
        return MagicStoneRules.IsMagicStone(GetItemData(itemId)) ? 1 : 0;
    }

    public bool TryRemoveOneFromHotbarSlot(int hotbarIndex)
    {
        if (hotbarIndex < 0 || hotbarItemIds == null || hotbarIndex >= hotbarItemIds.Count)
            return false;

        string raw = GetHotbarSlotRaw(hotbarIndex);
        if (string.IsNullOrEmpty(raw))
            return false;

        if (VehicleSlotCodec.TryParseInstanceId(raw, out _)
            || VehicleSlotCodec.IsContinuationSlot(raw))
            return false;

        if (MagicStoneSlotCodec.TryParse(raw, out string magicItemId, out int level, out int count))
        {
            if (count <= 1)
                hotbarItemIds[hotbarIndex] = "";
            else
                hotbarItemIds[hotbarIndex] = MagicStoneSlotCodec.Encode(magicItemId, level, count - 1);

            NotifyInventoryChanged();
            return true;
        }

        if (ItemStackCodec.TryParse(raw, out string stackItemId, out int stackCount))
        {
            if (stackCount <= 1)
                hotbarItemIds[hotbarIndex] = "";
            else
                hotbarItemIds[hotbarIndex] = ItemStackCodec.Encode(stackItemId, stackCount - 1);

            NotifyInventoryChanged();
            return true;
        }

        hotbarItemIds[hotbarIndex] = "";
        NotifyInventoryChanged();
        return true;
    }

    public void ClearHotbarForRunRestore()
    {
        if (hotbarItemIds == null)
            return;

        for (int i = 0; i < hotbarItemIds.Count; i++)
            hotbarItemIds[i] = "";
    }

    string GetItemIdFromRaw(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return "";

        if (WeaponRaritySlotCodec.TryParse(raw, out string rarityItemId, out _))
            return rarityItemId;

        if (MagicStoneSlotCodec.TryParse(raw, out string magicItemId, out _, out _))
            return magicItemId;

        if (ItemStackCodec.TryParse(raw, out string stackItemId, out _))
            return stackItemId;

        if (VehicleSlotCodec.IsContinuationSlot(raw))
            return "";

        if (VehicleSlotCodec.TryParseInstanceId(raw, out string instanceId))
        {
            VehicleInstanceData vehicle = GetVehicleInstance(instanceId);
            return vehicle != null ? vehicle.itemId : "";
        }

        return raw;
    }
}
