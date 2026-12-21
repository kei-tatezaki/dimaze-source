using UnityEngine;

/// <summary>
/// インベントリ slot 0〜9（ホットバー専用リスト）のルール。
/// </summary>
public static class ItemHotbarRules
{
    public const int SlotCount = 10;

    public static bool IsHotbarSlot(int slotIndex) =>
        slotIndex >= 0 && slotIndex < SlotCount;

    /// <summary>ホットバーに置けるのは装備系以外の使用アイテムのみ。</summary>
    public static bool CanPlaceInHotbar(ItemData data)
    {
        if (data == null)
            return false;

        if (data.IsWeapon || data.IsArmor || data.IsShield || data.IsVehicle || data.IsSkillBook)
            return false;

        // 復活アイテムは死亡時に自動消費される想定のため、手動使用のホットバーには置かせない。
        if (data.IsReviveItem)
            return false;


        return data.IsConsumable
            || data.IsScroll
            || data.IsVehicleFuelItem
            || data.ResolvedContextAction == ItemBoxContextAction.Use;
    }

    public static bool CanPlaceInHotbar(string itemId, ItemBox box)
    {
        if (box == null || string.IsNullOrEmpty(itemId))
            return false;

        return CanPlaceInHotbar(box.GetItemData(itemId));
    }
}
