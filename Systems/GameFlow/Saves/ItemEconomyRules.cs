using System.Collections.Generic;

/// <summary>ItemData の売買価格判定。0 価格は取引不可。</summary>
public static class ItemEconomyRules
{
    public static bool CanSell(ItemData data) =>
        data != null && data.baseSellPrice > 0;

    public static bool CanBuy(ItemData data) =>
        data != null && data.baseBuyPrice > 0;

    public static int GetSellPrice(ItemData data) =>
        data != null ? data.baseSellPrice : 0;

    public static int GetSellPrice(ItemData data, int magicStoneLevel) =>
        MagicStoneRules.IsMagicStone(data)
            ? MagicStoneRules.GetSellPrice(data, magicStoneLevel)
            : GetSellPrice(data);

    public static int GetSellPriceForInventorySlot(ItemBox box, int slotIndex)
    {
        if (box == null || slotIndex < 0)
            return 0;

        string itemId = box.GetInventoryItemId(slotIndex);
        ItemData data = box.GetItemData(itemId);
        if (!CanSell(data))
            return 0;

        // 武器はレア度で売値が跳ね上がる。
        if (WeaponRarityRules.SupportsRarity(data))
            return WeaponRarityRules.GetSellPrice(data, box.GetInventoryWeaponRarity(slotIndex));

        return GetSellPrice(data, box.GetInventoryMagicStoneLevel(slotIndex));
    }

    /// <summary>
    /// UI 枠（0〜9 アイテムバー／10〜 バックパック）の売値。
    ///
    /// <para>
    /// バックパック番号版と違い**アイテムバーも引ける**。売却はスロットを丸ごと空にするので、
    /// 積んである分（ポーション×5 など）は個数分の値段にする。
    /// 1個ぶんしか払わないと、まとめ買いした品を売った瞬間に損をする。
    /// </para>
    /// </summary>
    public static int GetSellPriceForUiSlot(ItemBox box, int uiSlotIndex)
    {
        int stackCount = box != null ? box.GetUiSlotStackCount(uiSlotIndex) : 0;
        if (stackCount < 1)
            stackCount = 1;

        return GetUnitSellPriceForUiSlot(box, uiSlotIndex) * stackCount;
    }

    /// <summary>
    /// UI 枠の<b>1 個ぶん</b>の売値。個数を選んで売るときの計算の土台。
    ///
    /// <para>
    /// 個数指定の売却が入るまでは「枠を丸ごと」しか無く、単価を単体で要求する場所が無かった。
    /// 部分売却は必ず単価 × 個数で出す ―― 枠の合計から割り戻すと、
    /// レア度の丸めが入ったときに 1 個あたりの値段がずれる。
    /// </para>
    /// </summary>
    public static int GetUnitSellPriceForUiSlot(ItemBox box, int uiSlotIndex)
    {
        if (box == null || uiSlotIndex < 0)
            return 0;

        string itemId = box.GetUiSlotItemId(uiSlotIndex);
        ItemData data = box.GetItemData(itemId);
        if (!CanSell(data))
            return 0;

        return WeaponRarityRules.SupportsRarity(data)
            ? WeaponRarityRules.GetSellPrice(data, box.GetUiWeaponRarity(uiSlotIndex))
            : GetSellPrice(data, box.GetUiMagicStoneLevel(uiSlotIndex));
    }

    public static int GetBuyPrice(ItemData data) =>
        data != null ? data.baseBuyPrice : 0;

    public static int ResolveBuyPrice(ItemData data, int priceOverride)
    {
        if (priceOverride > 0)
            return priceOverride;

        return GetBuyPrice(data);
    }

    public static bool CanBuyEntry(ItemData data, int priceOverride) =>
        data != null && ResolveBuyPrice(data, priceOverride) > 0;

    public static string FormatSellPriceLine(ItemData data, int magicStoneLevel = -1) =>
        FormatSellPriceLine(data, magicStoneLevel, ItemRarity.Common);

    /// <summary>
    /// 持ち物に出す価格行。<b>売却額だけ</b>にしてある。
    ///
    /// <para>
    /// 購入額は購買棚で見えるし、そこでしか使わない。手持ちの品を眺めているときに
    /// 「買うといくら」は決断に関係しない ―― 読む行が増えるだけ損になる。
    /// </para>
    /// </summary>
    public static string FormatSellPriceLine(ItemData data, int magicStoneLevel, ItemRarity rarity)
    {
        if (data == null)
            return string.Empty;

        if (!CanSell(data))
            return GameStrings.Get("economy.trade.sell_unavailable");

        int sellPrice = WeaponRarityRules.SupportsRarity(data)
            ? WeaponRarityRules.GetSellPrice(data, rarity)
            : magicStoneLevel >= 0 ? GetSellPrice(data, magicStoneLevel) : GetSellPrice(data);

        return GameStrings.Format("economy.trade.sell_line", sellPrice);
    }

    public static string BuildInventoryInfoText(ItemData data, int magicStoneLevel = -1) =>
        BuildInventoryInfoText(data, magicStoneLevel, ItemRarity.Common);

    public static string BuildInventoryInfoText(ItemData data, int magicStoneLevel, ItemRarity rarity) =>
        BuildInventoryInfoText(data, magicStoneLevel, rarity, WeaponRarityRules.NeutralRoll);

    public static string BuildInventoryInfoText(ItemData data, int magicStoneLevel, ItemRarity rarity, int roll) =>
        BuildInventoryInfoText(data, magicStoneLevel, rarity, roll, null);

    /// <summary>武器のオプション（2026-10-12）込みの説明。</summary>
    public static string BuildInventoryInfoText(ItemData data, int magicStoneLevel, ItemRarity rarity, int roll, WeaponAffixSet affixes)
    {
        if (data == null)
            return string.Empty;

        bool hasRarity = WeaponRarityRules.SupportsRarity(data);

        // レア度付きの魔石（Banja鉱石）は、Lv の代わりにレア度を名前に添える（Lv＝レア度なので二重に出さない）。
        bool stoneHasRarity = MagicStoneRules.UsesRarityTiers(data);

        string name = hasRarity
            ? WeaponRarityRules.FormatDisplayName(data, rarity)
            : stoneHasRarity
                ? WeaponRarityRules.FormatDisplayName(data, MagicStoneRules.RarityFromLevel(magicStoneLevel))
                : data.ResolveDisplayName();


        if (MagicStoneRules.IsMagicStone(data) && magicStoneLevel >= 0 && !stoneHasRarity)
            name += "  " + MagicStoneRules.FormatLevelLabel(magicStoneLevel);

        // 名前 → 何が起きるか → 味付け → いくらで売れるか の順。
        // 決断に効く順に並べる。価格は最後でいい。
        var lines = new List<string> { name };

        string statLines = hasRarity
            ? FormatWeaponStatLines(WeaponStatSnapshot.Resolve(data, rarity, roll))
            : FormatWeaponStatLines(data);
        if (!string.IsNullOrEmpty(statLines))
            lines.Add(statLines);

        if (hasRarity && affixes != null && !affixes.IsEmpty)
            lines.Add(affixes.DescribeLines());

        string effectLines = FormatUseEffectLines(data);
        if (!string.IsNullOrEmpty(effectLines))
            lines.Add(effectLines);

        string description = data.ResolveDescription();
        if (!string.IsNullOrEmpty(description))
            lines.Add(description);

        string price = FormatSellPriceLine(data, magicStoneLevel, rarity);
        if (!string.IsNullOrEmpty(price))
            lines.Add(price);

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 「使うと何が起きるか」の行。効果そのものに喋らせる。
    ///
    /// <para>
    /// 説明を ItemData に手書きさせると、回復量を 5 → 8 に変えたときに説明だけ 5 のまま残る。
    /// プレイヤーから見れば、それは「効果が壊れている」のと区別がつかない。
    /// </para>
    /// </summary>
    static string FormatUseEffectLines(ItemData data)
    {
        var lines = new List<string>();

        if (data.useEffects != null)
        {
            for (int i = 0; i < data.useEffects.Length; i++)
            {
                ItemUseEffect effect = data.useEffects[i];
                if (effect == null)
                    continue;

                string line = effect.DescribeForTooltip();
                if (!string.IsNullOrEmpty(line) && !lines.Contains(line))
                    lines.Add(line);
            }
        }

        // 使用効果ではないが、持っているだけで効くもの。持ち物では同じ「何が起きるか」の欄に出す。
        if (data.IsReviveItem)
        {
            lines.Add(GameStrings.Format(
                "item.effect.revive",
                UnityEngine.Mathf.RoundToInt(data.reviveHealthRatio * 100f)));
        }

        if (data.IsVehicleFuelItem)
        {
            lines.Add(GameStrings.Format(
                "item.effect.fuel",
                FormatStatValue(data.consumableFuelRestore)));
        }

        if (data.IsSkillBook)
        {
            lines.Add(GameStrings.Format(
                "item.effect.skillbook",
                data.skillDefinition.ResolveDisplayName()));
        }

        return string.Join("\n", lines);
    }

    /// <summary>レア度倍率込みのステータス行。</summary>
    static string FormatWeaponStatLines(WeaponStatSnapshot snapshot)
    {
        if (!snapshot.IsValid)
            return string.Empty;

        var lines = new List<string>();
        // 2026-10-12: プレイヤーの攻撃力は武器ごとの固定値（レア度では変わらない）。それをそのまま出す。
        if (snapshot.Data.IsWeapon && snapshot.Data.playerFixedAttack >= 0f)
            lines.Add(GameStrings.Format("item.weapon.attack_value", FormatStatValue(snapshot.Data.playerFixedAttack)));
        else if (snapshot.Power != 0f)
            lines.Add(GameStrings.Format("item.weapon.attack_line", FormatStatValue(snapshot.Power)));
        if (snapshot.Defense != 0f)
            lines.Add(GameStrings.Format("item.weapon.defense_line", FormatStatValue(snapshot.Defense)));

        return string.Join("\n", lines);
    }

    /// <summary>武器・防具の説明に載せるステータス上昇行（攻撃力/魔力/防御）。</summary>
    static string FormatWeaponStatLines(ItemData data)
    {
        if (data == null || !(data.IsWeapon || data.IsArmor))
            return string.Empty;

        var lines = new List<string>();
        if (data.weaponPower != 0f)
            lines.Add(GameStrings.Format("item.weapon.attack_line", FormatStatValue(data.weaponPower)));
        if (data.weaponDefenseBonus != 0f)
            lines.Add(GameStrings.Format("item.weapon.defense_line", FormatStatValue(data.weaponDefenseBonus)));

        return string.Join("\n", lines);
    }

    static string FormatStatValue(float value)
    {
        if (System.Math.Abs(value - System.Math.Round(value)) < 0.05)
            return ((int)System.Math.Round(value)).ToString();
        return value.ToString("0.#");
    }

    public static void CollectBuyableItems(List<ItemData> dst)
    {
        dst.Clear();
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return;

        box.CollectRegisteredItemData(dst);
        for (int i = dst.Count - 1; i >= 0; i--)
        {
            if (!CanBuy(dst[i]))
                dst.RemoveAt(i);
        }
    }
}
