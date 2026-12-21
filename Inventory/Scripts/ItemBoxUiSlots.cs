/// <summary>
/// バックパック UI（Slot0〜39）と ItemBox 内部ストレージの対応。
/// Slot0〜9 = ホットバー、Slot10〜39 = バックパック。
/// </summary>
public static class ItemBoxUiSlots
{
    public const int HotbarCount = 10;
    public const int BackpackMax = 30;
    public const int UiCount = HotbarCount + BackpackMax;

    public static bool IsHotbarUiSlot(int uiSlotIndex) =>
        uiSlotIndex >= 0 && uiSlotIndex < HotbarCount;

    public static bool IsBackpackUiSlot(int uiSlotIndex) =>
        uiSlotIndex >= HotbarCount && uiSlotIndex < UiCount;

    public static int ToHotbarIndex(int uiSlotIndex) => uiSlotIndex;

    public static int ToBackpackIndex(int uiSlotIndex) => uiSlotIndex - HotbarCount;

    public static int HotbarToUiIndex(int hotbarIndex) => hotbarIndex;

    public static int BackpackToUiIndex(int backpackIndex) => HotbarCount + backpackIndex;
}
