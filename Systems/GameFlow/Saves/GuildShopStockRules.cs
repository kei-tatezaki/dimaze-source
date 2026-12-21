using System.Collections.Generic;
using UnityEngine;

/// <summary>Run セーブ上のショップ在庫。Catalog の初期在庫から減算していく。</summary>
public static class GuildShopStockRules
{
    public static int GetRemainingStock(RunSaveData run, GuildShopCatalogEntry entry)
    {
        if (entry == null || !entry.HasLimitedStock)
            return int.MaxValue;

        if (run == null)
            return Mathf.Max(0, entry.stock);

        string key = entry.ResolveEntryKey();
        if (string.IsNullOrEmpty(key))
            return 0;

        GuildShopStockSave save = FindStock(run, key);
        return save != null ? Mathf.Max(0, save.remaining) : Mathf.Max(0, entry.stock);
    }

    public static bool HasStock(RunSaveData run, GuildShopCatalogEntry entry) =>
        GetRemainingStock(run, entry) > 0;

    public static bool TryConsumeStock(RunSaveData run, GuildShopCatalogEntry entry, int amount, out string failReason)
    {
        failReason = null;
        if (entry == null || amount <= 0)
        {
            failReason = GameStrings.T("購入対象がありません。", "Nothing to buy.", "Nada para comprar.");
            return false;
        }

        if (!entry.HasLimitedStock)
            return true;

        if (run == null)
        {
            failReason = GameStrings.T("Run データがありません。", "No run data.", "Sem dados da expedição.");
            return false;
        }

        string key = entry.ResolveEntryKey();
        if (string.IsNullOrEmpty(key))
        {
            failReason = GameStrings.T("商品 ID が不正です。", "Invalid item ID.", "ID de item inválido.");
            return false;
        }

        GuildShopStockSave save = FindStock(run, key);
        int remaining = save != null ? save.remaining : entry.stock;
        if (remaining < amount)
        {
            failReason = GameStrings.T("在庫がありません。", "Out of stock.", "Sem estoque.");
            return false;
        }

        if (save == null)
        {
            save = new GuildShopStockSave { entryKey = key, remaining = entry.stock };
            EnsureStockList(run).Add(save);
        }

        save.remaining = remaining - amount;
        return true;
    }

    public static string FormatStockLabel(RunSaveData run, GuildShopCatalogEntry entry)
    {
        if (entry == null)
            return string.Empty;

        if (!entry.HasLimitedStock)
            return GameStrings.Get("economy.stock_infinite");

        int remaining = GetRemainingStock(run, entry);
        return GameStrings.Format("economy.stock_left", remaining);
    }

    static List<GuildShopStockSave> EnsureStockList(RunSaveData run)
    {
        if (run.guildShopStock == null)
            run.guildShopStock = new List<GuildShopStockSave>();

        return run.guildShopStock;
    }

    static GuildShopStockSave FindStock(RunSaveData run, string entryKey)
    {
        if (run?.guildShopStock == null || string.IsNullOrEmpty(entryKey))
            return null;

        List<GuildShopStockSave> list = run.guildShopStock;
        for (int i = 0; i < list.Count; i++)
        {
            GuildShopStockSave save = list[i];
            if (save != null && save.entryKey == entryKey)
                return save;
        }

        return null;
    }
}
