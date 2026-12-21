/// <summary>アイテムのレア度。UI・ドロップ演出・経済の基準。</summary>
public enum ItemRarity
{
    Common = 0,
    Uncommon = 1,
    Rare = 2,
    Epic = 3,
    Legendary = 4,
}

public static class ItemRarityPalette
{
    // 色は UiTheme（真鍮と墨）に揃える。原色寄りだと真鍮の画面の中でレア度だけ浮く。
    public static UnityEngine.Color GetAccentColor(ItemRarity rarity) =>
        rarity switch
        {
            ItemRarity.Uncommon => UiTheme.RarityUncommon,
            ItemRarity.Rare => UiTheme.RarityRare,
            ItemRarity.Epic => UiTheme.RarityEpic,
            ItemRarity.Legendary => UiTheme.RarityLegendary,
            _ => UiTheme.RarityCommon,
        };

    public static UnityEngine.Color GetFeedBackground(ItemRarity rarity)
    {
        UnityEngine.Color accent = GetAccentColor(rarity);
        UnityEngine.Color bg = UnityEngine.Color.Lerp(UiTheme.Ink, accent, 0.14f);
        bg.a = 0.86f;
        return bg;
    }
}
