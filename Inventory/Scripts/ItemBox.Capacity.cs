using UnityEngine;

/// <summary>
/// バックパック（ホットバー除外）の使用状況を集計する API。
/// HUD の容量リングなど、見た目の「埋まり具合」を出す用途で使う。
/// </summary>
public partial class ItemBox
{
    /// <summary>
    /// 解放済みバックパックスロットのうち埋まっている数。ホットバー（Slot0〜9）は含まない。
    /// </summary>
    public int GetUsedInventorySlotCount()
    {
        int limit = GetUsableInventorySlotLimit();
        int used = 0;

        for (int i = 0; i < limit; i++)
        {
            // 車両の継続スロットも「占有中」として数える（UI 上の埋まり具合と一致させるため）。
            if (!string.IsNullOrEmpty(GetInventorySlotRaw(i)))
                used++;
        }

        return used;
    }

    /// <summary>解放済みバックパックスロットの空き数。</summary>
    public int GetFreeInventorySlotCount() =>
        Mathf.Max(0, GetUsableInventorySlotLimit() - GetUsedInventorySlotCount());

    /// <summary>実際に使えるバックパックスロット数（解放数と実リスト長の小さい方）。</summary>
    public int GetUsableInventoryCapacity() => GetUsableInventorySlotLimit();

    /// <summary>バックパックの使用率 0〜1。ホットバーは含まない。</summary>
    public float GetInventoryFillRatio()
    {
        int limit = GetUsableInventorySlotLimit();
        if (limit <= 0)
            return 0f;

        return Mathf.Clamp01(GetUsedInventorySlotCount() / (float)limit);
    }

    /// <summary>解放済みバックパックが満杯かどうか。</summary>
    public bool IsInventoryFull()
    {
        int limit = GetUsableInventorySlotLimit();
        return limit > 0 && GetUsedInventorySlotCount() >= limit;
    }
}
