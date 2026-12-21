using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>レシピの一覧（Resources/Crafting/Recipes/ を全部読む）。</summary>
public static class CraftCatalog
{
    static List<CraftRecipeDefinition> s_all;

    public static IReadOnlyList<CraftRecipeDefinition> All
    {
        get
        {
            if (s_all == null)
            {
                s_all = new List<CraftRecipeDefinition>(Resources.LoadAll<CraftRecipeDefinition>("Crafting/Recipes"));
                s_all.Sort((a, b) => a.sortOrder != b.sortOrder ? a.sortOrder.CompareTo(b.sortOrder) : string.CompareOrdinal(a.recipeId, b.recipeId));
                var seen = new HashSet<string>();
                foreach (var r in s_all)
                    if (!seen.Add(r.recipeId))
                        Debug.LogError($"[CraftCatalog] レシピの ID が重なっている: {r.recipeId}（{r.name}）");
            }
            return s_all;
        }
    }

    public static CraftRecipeDefinition Find(string recipeId)
    {
        foreach (var r in All) if (r.recipeId == recipeId) return r;
        return null;
    }

    /// <summary>この物を元にできる Evolve のレシピ（持ち物の画面で「合成できる」を出す用）。</summary>
    public static IEnumerable<CraftRecipeDefinition> EvolutionsOf(string baseItemId)
    {
        foreach (var r in All)
            if (r.kind == CraftRecipeDefinition.Kind.Evolve && r.baseItemId == baseItemId) yield return r;
    }

    public static void Reload() => s_all = null;
}

/// <summary>
/// 合成する。持ち物（アイテム欄＋バックパック）から素材を数えて取り、元の武器を差し替える／新しく作る。
/// 設計: design/拠点_塔の聖域_直して広げる_設計.md §8
/// </summary>
public static class CraftService
{
    public enum Result { Ok, Locked, MissingBase, MissingMaterials, NotEnoughGold, NoRoom, Unknown }

    const int EquipSlotWeapon = 0;

    public static bool IsUnlocked(CraftRecipeDefinition r) =>
        r != null && (string.IsNullOrEmpty(r.requiresStationId) || SanctumProgressStore.GetLevel(r.requiresStationId) >= r.requiresLevel);

    static int UiSlotCount(ItemBox box) => ItemBoxUiSlots.HotbarCount + box.GetUnlockedInventorySlotCount();

    static string IdOf(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        if (ItemStackCodec.TryParse(raw, out string sid, out _)) return sid;
        if (WeaponRaritySlotCodec.IsEncoded(raw)) return WeaponRaritySlotCodec.ResolveItemId(raw);
        return raw;
    }

    /// <summary>持ち物にある素材の数。</summary>
    public static int CountItem(ItemBox box, string itemId)
    {
        if (box == null || string.IsNullOrEmpty(itemId)) return 0;
        int n = 0;
        for (int ui = 0; ui < UiSlotCount(box); ui++)
        {
            if (!box.IsUiSlotUnlocked(ui)) continue;
            string raw = box.GetUiSlotRaw(ui);
            if (IdOf(raw) != itemId) continue;
            n += Mathf.Max(1, box.GetUiSlotStackCount(ui));
        }
        return n;
    }

    /// <summary>元の物の置き場。ui &gt;= 0 なら持ち物の枠、-1 なら装備中の武器。</summary>
    static bool FindBase(ItemBox box, string baseItemId, out int ui, out string raw)
    {
        ui = -1; raw = null;
        if (box == null || string.IsNullOrEmpty(baseItemId)) return false;
        string eq = box.GetEquippedItemId(EquipSlotWeapon);
        if (IdOf(eq) == baseItemId) { raw = eq; return true; }
        for (int i = 0; i < UiSlotCount(box); i++)
        {
            if (!box.IsUiSlotUnlocked(i)) continue;
            string r = box.GetUiSlotRaw(i);
            if (IdOf(r) == baseItemId) { ui = i; raw = r; return true; }
        }
        return false;
    }

    public static Result CanCraft(ItemBox box, CraftRecipeDefinition r, Func<int, bool> canAffordGold)
    {
        if (box == null || r == null || string.IsNullOrEmpty(r.resultItemId) || box.GetItemData(r.resultItemId) == null) return Result.Unknown;
        if (!IsUnlocked(r)) return Result.Locked;
        if (r.kind == CraftRecipeDefinition.Kind.Evolve && !FindBase(box, r.baseItemId, out _, out _)) return Result.MissingBase;
        if (r.materials != null)
            foreach (var m in r.materials)
                if (m != null && !string.IsNullOrEmpty(m.itemId) && CountItem(box, m.itemId) < m.count) return Result.MissingMaterials;
        if (r.goldCost > 0 && (canAffordGold == null || !canAffordGold(r.goldCost))) return Result.NotEnoughGold;
        return Result.Ok;
    }

    /// <summary>合成する。trySpendGold は「払えたら true」。</summary>
    public static Result TryCraft(ItemBox box, CraftRecipeDefinition r, Func<int, bool> canAffordGold, Func<int, bool> trySpendGold)
    {
        var res = CanCraft(box, r, canAffordGold);
        if (res != Result.Ok) return res;

        // 新しく作るときは、素材を取ったあとに置き場があるかを先に確かめる（取ってから満杯で失う事故を防ぐ）
        if (r.kind == CraftRecipeDefinition.Kind.Forge && !box.CanAddItemToInventory(r.resultItemId) && !MaterialsFreeASlot(box, r))
            return Result.NoRoom;

        if (r.goldCost > 0 && !trySpendGold(r.goldCost)) return Result.NotEnoughGold;

        if (r.materials != null)
            foreach (var m in r.materials)
                if (m != null && !string.IsNullOrEmpty(m.itemId)) RemoveItems(box, m.itemId, m.count);

        if (r.kind == CraftRecipeDefinition.Kind.Evolve)
        {
            FindBase(box, r.baseItemId, out int ui, out string baseRaw);
            string newRaw = BuildEvolvedRaw(baseRaw, r);
            if (ui >= 0) box.SetUiSlotRaw(ui, newRaw);
            else { box.SetEquippedItemId(EquipSlotWeapon, newRaw); box.NotifyEquipmentChangedPublic(); }
            box.NotifyInventoryChangedPublic();
        }
        else if (!box.TryAddItemToInventory(r.resultItemId))
        {
            Debug.LogWarning($"[CraftService] {r.resultItemId} を持ち物に入れられなかった");
            return Result.NoRoom;
        }
        return Result.Ok;
    }

    static string BuildEvolvedRaw(string baseRaw, CraftRecipeDefinition r)
    {
        if (r.keepRarity && WeaponRaritySlotCodec.TryParse(baseRaw, out _, out ItemRarity rarity, out int roll))
        {
            string affix = r.keepAffixes ? WeaponRaritySlotCodec.ResolveAffixCode(baseRaw) : string.Empty;
            return WeaponRaritySlotCodec.Encode(r.resultItemId, rarity, roll, affix);
        }
        return r.resultItemId;
    }

    static bool MaterialsFreeASlot(ItemBox box, CraftRecipeDefinition r)
    {
        if (r.materials == null) return false;
        foreach (var m in r.materials)
            if (m != null && !string.IsNullOrEmpty(m.itemId) && CountItem(box, m.itemId) == m.count) return true;
        return false;
    }

    /// <summary>持ち物から素材を取る（拠点の修繕・チェストからも使う。2026-11-17 に公開）。</summary>
    public static void RemoveItems(ItemBox box, string itemId, int count)
    {
        for (int ui = UiSlotCount(box) - 1; ui >= 0 && count > 0; ui--)
        {
            if (!box.IsUiSlotUnlocked(ui) || IdOf(box.GetUiSlotRaw(ui)) != itemId) continue;
            while (count > 0 && IdOf(box.GetUiSlotRaw(ui)) == itemId && box.TryRemoveOneFromUiSlot(ui)) count--;
        }
    }
}
