using System;
using UnityEngine;

/// <summary>スロット拡張の段階と価格。Catalog に登録し、ポーチページが参照する。</summary>
[Serializable]
public sealed class SlotExpansionTierEntry
{
    [Tooltip("この段階購入後のスロット総数")]
    [Min(1)] public int slotCount = 4;

    [Tooltip("この段階へ進むのに必要な所持金")]
    [Min(0)] public int clearPointCost = 100;
}

[CreateAssetMenu(fileName = "SlotExpansionCatalog", menuName = "RogueAI/Slot Expansion Catalog")]
public sealed class SlotExpansionCatalog : ScriptableObject
{
    [Header("ホットバー（アイテムバー）")]
    [Min(1)] public int defaultHotbarSlots = 3;
    [Min(1)] public int maxHotbarSlots = 10;

    [Header("ホットバー価格（2次関数）")]
    [Tooltip("cost = base + linear * step + quadratic * step^2。step は次に買う拡張回数（1 始まり）")]
    [Min(0)] public int hotbarCostBase = 20;
    [Min(0)] public int hotbarCostLinear = 5;
    [Min(0)] public int hotbarCostQuadratic = 5;

    [Header("バックパック")]
    [Min(1)] public int defaultBackpackSlots = 3;
    [Min(1)] public int maxBackpackSlots = 30;

    [Header("バックパック価格（2次関数）")]
    [Min(0)] public int backpackCostBase = 20;
    [Min(0)] public int backpackCostLinear = 5;
    [Min(0)] public int backpackCostQuadratic = 1;

    [Header("レガシー（未使用）")]
    public SlotExpansionTierEntry[] hotbarTiers = Array.Empty<SlotExpansionTierEntry>();
    public SlotExpansionTierEntry[] backpackTiers = Array.Empty<SlotExpansionTierEntry>();

    public int NormalizeHotbarUnlocked(int value) =>
        Mathf.Clamp(Mathf.Max(defaultHotbarSlots, value), defaultHotbarSlots, maxHotbarSlots);

    public int NormalizeBackpackUnlocked(int value) =>
        Mathf.Clamp(Mathf.Max(defaultBackpackSlots, value), defaultBackpackSlots, maxBackpackSlots);

    public bool TryGetNextHotbarPurchase(int currentUnlocked, out int nextSlotCount, out int clearPointCost) =>
        TryGetNextPurchase(
            currentUnlocked,
            defaultHotbarSlots,
            maxHotbarSlots,
            hotbarCostBase,
            hotbarCostLinear,
            hotbarCostQuadratic,
            out nextSlotCount,
            out clearPointCost);

    public bool TryGetNextBackpackPurchase(int currentUnlocked, out int nextSlotCount, out int clearPointCost) =>
        TryGetNextPurchase(
            currentUnlocked,
            defaultBackpackSlots,
            maxBackpackSlots,
            backpackCostBase,
            backpackCostLinear,
            backpackCostQuadratic,
            out nextSlotCount,
            out clearPointCost);

    public bool TryGetNextHotbarTier(int currentUnlocked, out SlotExpansionTierEntry tier)
    {
        tier = null;
        if (!TryGetNextHotbarPurchase(currentUnlocked, out int nextSlotCount, out int clearPointCost))
            return false;

        tier = new SlotExpansionTierEntry
        {
            slotCount = nextSlotCount,
            clearPointCost = clearPointCost,
        };
        return true;
    }

    public bool TryGetNextBackpackTier(int currentUnlocked, out SlotExpansionTierEntry tier)
    {
        tier = null;
        if (!TryGetNextBackpackPurchase(currentUnlocked, out int nextSlotCount, out int clearPointCost))
            return false;

        tier = new SlotExpansionTierEntry
        {
            slotCount = nextSlotCount,
            clearPointCost = clearPointCost,
        };
        return true;
    }

    public int ComputeHotbarExpansionCost(int currentUnlocked) =>
        ComputeExpansionCost(currentUnlocked, defaultHotbarSlots, hotbarCostBase, hotbarCostLinear, hotbarCostQuadratic);

    public int ComputeBackpackExpansionCost(int currentUnlocked) =>
        ComputeExpansionCost(currentUnlocked, defaultBackpackSlots, backpackCostBase, backpackCostLinear, backpackCostQuadratic);

    static bool TryGetNextPurchase(
        int currentUnlocked,
        int defaultSlots,
        int maxSlots,
        int costBase,
        int costLinear,
        int costQuadratic,
        out int nextSlotCount,
        out int clearPointCost)
    {
        nextSlotCount = 0;
        clearPointCost = 0;
        if (currentUnlocked >= maxSlots)
            return false;

        nextSlotCount = currentUnlocked + 1;
        clearPointCost = ComputeExpansionCost(currentUnlocked, defaultSlots, costBase, costLinear, costQuadratic);
        return true;
    }

    public static int ComputeExpansionCost(int currentUnlocked, int defaultSlots, int costBase, int costLinear, int costQuadratic)
    {
        int step = Mathf.Max(1, currentUnlocked - defaultSlots + 1);
        long cost = (long)costBase + (long)costLinear * step + (long)costQuadratic * step * step;
        return (int)Mathf.Clamp(cost, 1, int.MaxValue);
    }
}
