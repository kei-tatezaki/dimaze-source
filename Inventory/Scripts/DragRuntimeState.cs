/// <summary>
/// ドラッグ中の一時情報。
/// </summary>
public static class DragRuntimeState
{
    public enum SourceKind
    {
        None,
        Inventory,
        WeaponSlot,
        LeftHandSlot,
        BodySlot
    }

    public static SourceKind Kind = SourceKind.None;
    public static int InventorySlotIndex = -1;
    public static int BodySlotIndex = -1;
    public static string ItemId = "";

    public static void BeginFromInventory(int slotIndex, string itemId)
    {
        Kind = SourceKind.Inventory;
        InventorySlotIndex = slotIndex;
        BodySlotIndex = -1;
        ItemId = itemId ?? "";
    }

    public static void BeginFromWeapon(string itemId)
    {
        Kind = SourceKind.WeaponSlot;
        InventorySlotIndex = -1;
        BodySlotIndex = -1;
        ItemId = itemId ?? "";
    }

    public static void BeginFromLeftHand(string itemId)
    {
        Kind = SourceKind.LeftHandSlot;
        InventorySlotIndex = -1;
        BodySlotIndex = -1;
        ItemId = itemId ?? "";
    }

    public static void BeginFromBody(int bodySlotIndex, string itemId)
    {
        Kind = SourceKind.BodySlot;
        InventorySlotIndex = -1;
        BodySlotIndex = bodySlotIndex;
        ItemId = itemId ?? "";
    }

    public static void Clear()
    {
        Kind = SourceKind.None;
        InventorySlotIndex = -1;
        BodySlotIndex = -1;
        ItemId = "";
    }
}

