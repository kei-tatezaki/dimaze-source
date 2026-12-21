using UnityEngine;

/// <summary>アイテム使用 1 回分のコンテキスト。</summary>
public readonly struct ItemUseContext
{
    public ItemUseContext(ItemData item, Transform user, int inventorySlotIndex, ItemBox itemBox)
    {
        Item = item;
        User = user;
        InventorySlotIndex = inventorySlotIndex;
        ItemBox = itemBox;
    }

    public ItemData Item { get; }
    public Transform User { get; }
    public int InventorySlotIndex { get; }
    public ItemBox ItemBox { get; }
}
