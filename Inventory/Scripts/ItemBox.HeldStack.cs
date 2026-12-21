using UnityEngine;

/// <summary>
/// マイクラ風の持ち物操作（2026-10-08）で使う、スタックの分割・合流。
/// 対象は「ふつうの重なる品」（maxStack &gt; 1、魔石・乗り物ではない）だけ。
/// </summary>
public partial class ItemBox
{
    /// <summary>UI 枠がふつうの重なる品なら true。</summary>
    public bool TryGetPlainStack(int uiSlot, out string itemId, out int count, out int maxStack)
    {
        itemId = "";
        count = 0;
        maxStack = 1;

        string raw = GetUiSlotRaw(uiSlot);
        if (string.IsNullOrEmpty(raw)
            || MagicStoneSlotCodec.IsEncoded(raw)
            || VehicleSlotCodec.IsContinuationSlot(raw)
            || VehicleSlotCodec.TryParseInstanceId(raw, out _))
            return false;

        if (!ItemStackCodec.TryParse(raw, out itemId, out count))
        {
            itemId = raw;
            count = 1;
        }

        ItemData data = GetItemData(itemId);
        if (data == null || data.IsVehicle || MagicStoneRules.IsMagicStone(data) || data.maxStack <= 1)
            return false;

        maxStack = data.maxStack;
        return true;
    }

    void SetPlainStack(int uiSlot, string itemId, int count)
    {
        SetUiSlotRaw(uiSlot, count <= 0 ? "" : count > 1 ? ItemStackCodec.Encode(itemId, count) : itemId);
    }

    bool CanPlaceItemAt(int uiSlot, string itemId)
    {
        if (!IsUiSlotUnlocked(uiSlot))
            return false;
        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlot) && !ItemHotbarRules.CanPlaceInHotbar(itemId, this))
            return false;
        return ItemBoxUiSlots.IsHotbarUiSlot(uiSlot) || ItemBoxUiSlots.IsBackpackUiSlot(uiSlot);
    }

    /// <summary>
    /// <paramref name="from"/> から <paramref name="amount"/> 個を <paramref name="to"/> へ。
    /// 行き先は空か同じ品。入りきらない分は元に残る。動いた数を返す（0 なら何もしていない）。
    /// </summary>
    public int MovePartialStack(int from, int to, int amount)
    {
        if (from == to || amount <= 0)
            return 0;
        if (!TryGetPlainStack(from, out string id, out int fromCount, out int max))
            return 0;
        if (!CanPlaceItemAt(to, id))
            return 0;

        int toCount = 0;
        string toId = GetUiSlotItemId(to);
        if (!string.IsNullOrEmpty(toId))
        {
            if (!TryGetPlainStack(to, out string tid, out toCount, out _) || tid != id)
                return 0;
        }

        int moved = Mathf.Min(Mathf.Min(amount, fromCount), max - toCount);
        if (moved <= 0)
            return 0;

        SetPlainStack(to, id, toCount + moved);
        SetPlainStack(from, id, fromCount - moved);
        NotifyInventoryChanged();
        return moved;
    }

    /// <summary>同じ重なる品どうしか。</summary>
    public bool IsSamePlainStack(int a, int b) =>
        TryGetPlainStack(a, out string ia, out _, out _)
        && TryGetPlainStack(b, out string ib, out _, out _)
        && ia == ib;
}
