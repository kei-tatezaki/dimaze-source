using System;
using UnityEngine;

[Serializable]
public sealed class GuildShopCatalogEntry
{
    [Tooltip("販売する ItemData")]
    public ItemData item;

    [Tooltip("0 なら ItemData.baseBuyPrice を使用")]
    [Min(0)] public int priceOverride;

    [Tooltip("-1 で無限在庫。0 以上で Run 中の残数を管理")]
    public int stock = -1;

    [Header("品ぞろえの抽選（カタログの lineupSize > 0 のとき）")]
    [Tooltip("毎回かならず並べる")]
    public bool alwaysListed;

    [Tooltip("抽選の重み。0 なら抽選では出ない（alwaysListed なら並ぶ）")]
    [Min(0f)] public float weight = 1f;

    // ── その回の品ぞろえで決めた武器のレア度（2026-10-12）。候補カタログには保存しない ──
    [NonSerialized] public bool hasRolledWeaponRarity;
    [NonSerialized] public ItemRarity rolledWeaponRarity;
    [NonSerialized] public int rolledWeaponRoll = WeaponRarityRules.NeutralRoll;

    /// <summary>品ぞろえ用の写し。武器ならここでレア度を完全ランダム（5 段階から等確率）に決める。</summary>
    public GuildShopCatalogEntry CloneForLineup()
    {
        var copy = new GuildShopCatalogEntry
        {
            item = item,
            priceOverride = priceOverride,
            stock = stock == 0 ? 1 : stock,   // 並べる品は 1 個以上
            alwaysListed = alwaysListed,
            weight = weight,
        };

        if (item != null && WeaponRarityRules.SupportsRarity(item))
        {
            var values = (ItemRarity[])Enum.GetValues(typeof(ItemRarity));
            copy.hasRolledWeaponRarity = true;
            copy.rolledWeaponRarity = WeaponRarityRules.Clamp(values[UnityEngine.Random.Range(0, values.Length)]);
            copy.rolledWeaponRoll = WeaponRarityRules.RollVariance();
        }

        return copy;
    }

    /// <summary>店頭に出す名前（武器はレア度込み）。</summary>
    public string ResolveShownName()
    {
        if (item == null)
            return string.Empty;
        return hasRolledWeaponRarity
            ? WeaponRarityRules.FormatDisplayName(item, rolledWeaponRarity)
            : item.ResolveDisplayName();
    }

    public bool HasLimitedStock => stock >= 0;

    public string ResolveEntryKey()
    {
        if (item == null || string.IsNullOrEmpty(item.itemId))
            return string.Empty;

        return item.itemId;
    }

    public int ResolvePrice()
    {
        if (item == null)
            return 0;

        int basePrice = ItemEconomyRules.ResolveBuyPrice(item, priceOverride);

        // 2026-11-17: ポーションは、層が上がるほど高くなる（本人「ポーションは固定にして、層が高くなればどんどん高く」）。
        // 稼ぎも層ごとに増えるので、いつ買っても同じくらいの重さにする。
        if (basePrice > 0 && IsPotion(item))
            basePrice = Mathf.RoundToInt(basePrice * PotionPriceMultiplier() / 10f) * 10;

        // 2026-10-12: 武器は品ぞろえで決めたレア度ぶん高くする（売値と同じ倍率）。
        // 同じにしておかないと、上位レア度は「買ってすぐ売る」だけで儲かってしまう。
        if (hasRolledWeaponRarity && basePrice > 0)
        {
            float scaled = basePrice * WeaponRarityRules.GetSellPriceMultiplier(rolledWeaponRarity);
            return Mathf.Max(basePrice, Mathf.RoundToInt(scaled / 10f) * 10);
        }

        return basePrice;
    }

    /// <summary>ポーションの値上がり（1 層ぶん）。0.25 = 層ごとに元の値段の 25% ずつ上がる。</summary>
    public const float PotionPricePerFloor = 0.25f;

    public static bool IsPotion(ItemData data) =>
        data != null && !string.IsNullOrEmpty(data.itemId) && data.itemId.EndsWith("_potion", StringComparison.Ordinal);

    /// <summary>1 層を抜けた後の拠点（次に入るのが 2 層目）が元の値段。そこから層ごとに上がる。</summary>
    public static float PotionPriceMultiplier()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || session.ActiveSave == null || session.ActiveSave.run == null)
            return 1f;
        int floorsPast = Mathf.Max(0, session.ActiveSave.run.dungeonDepth - 1);
        return 1f + PotionPricePerFloor * floorsPast;
    }

    public bool IsValidForSale()
    {
        if (item == null || string.IsNullOrEmpty(item.itemId))
            return false;

        return ResolvePrice() > 0;
    }
}

/// <summary>
/// ショップの購入品カタログ。Create → RogueAI / Guild Shop Catalog。
/// <see cref="lineupSize"/> が 1 以上なら、これは「品ぞろえの候補」になり、
/// 拠点（ShopScene）に入るたびに <see cref="ShopLineupService"/> がここから並べる品を選び直す。
/// </summary>
[CreateAssetMenu(fileName = "GuildShopCatalog", menuName = "RogueAI/Guild Shop Catalog")]
public sealed class GuildShopCatalog : ScriptableObject
{
    public GuildShopCatalogEntry[] entries = Array.Empty<GuildShopCatalogEntry>();

    [Tooltip("一度に並べる品の数（alwaysListed を含む）。0 なら候補を全部並べる（抽選しない）")]
    [Min(0)] public int lineupSize;

    [Tooltip("並べる数の上限（2026-10-12）。lineupSize〜これの間でランダム。lineupSize 以下なら lineupSize 固定。")]
    [Min(0)] public int lineupSizeMax;

    /// <summary>今回並べる数。</summary>
    public int ResolveLineupCount() =>
        lineupSizeMax > lineupSize ? UnityEngine.Random.Range(lineupSize, lineupSizeMax + 1) : lineupSize;

    public bool HasRotation => lineupSize > 0;

    public int EntryCount => entries != null ? entries.Length : 0;

    public GuildShopCatalogEntry GetEntry(int index)
    {
        if (entries == null || index < 0 || index >= entries.Length)
            return null;

        return entries[index];
    }
}
