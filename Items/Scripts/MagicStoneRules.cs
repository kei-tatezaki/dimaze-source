using UnityEngine;

/// <summary>魔石のレベル・売却価格。XP 蓄積は使わない。</summary>
public static class MagicStoneRules
{
    public const string ItemIdPrefix = "magic_stone_";
    public const string FaintItemId = "magic_stone_faint";
    public const float LevelExponent = 1.35f;

    public static bool IsMagicStone(ItemData data) =>
        data != null && data.IsMagicStone;

    public static bool IsMagicStoneId(string itemId) =>
        !string.IsNullOrEmpty(itemId)
        && itemId.StartsWith(ItemIdPrefix, System.StringComparison.Ordinal);

    public static int ClampLevel(int level) => Mathf.Max(1, level);

    /// <summary>
    /// 敵レベル機能は廃止したので常に Lv1。
    /// 魔石のレベル自体は仕組みとして残してあるので、
    /// 別の基準（層の深さ等）で伸ばしたくなったらここを変える。
    /// </summary>
    public static int LevelFromEnemyLevel(int enemyLevel) => 1;

    /// <summary>旧セーブの ms:item:xp 値を Lv へ変換（読み込み時のみ）。</summary>
    public static int LegacyStorageValueToLevel(int storedValue)
    {
        if (storedValue <= 1)
            return 1;

        // 旧 XP 体系: floor(xp / 4) + 1
        return ClampLevel(Mathf.FloorToInt(storedValue / 4f) + 1);
    }

    public static int GetSellPrice(ItemData data, int level)
    {
        if (data == null || data.baseSellPrice <= 0)
            return 0;

        level = ClampLevel(level);

        // レア度付きの魔石は、武器と同じ倍率で売値が跳ね上がる。
        if (UsesRarityTiers(data))
            return Mathf.Max(1, Mathf.RoundToInt(
                data.baseSellPrice * WeaponRarityRules.GetSellPriceMultiplier(RarityFromLevel(level))));
        return Mathf.Max(1, Mathf.RoundToInt(data.baseSellPrice * Mathf.Pow(level, LevelExponent)));
    }

    // ───────────────────────────────────────────────
    //  レア度付きの魔石（2026-09-24〜 Banja鉱石）
    // ───────────────────────────────────────────────

    public const string BanjaOreItemId = "banja_ore";

    /// <summary>
    /// 拾うたびにレア度（コモン〜レジェンダリー）が抽選される魔石か。
    ///
    /// <b>レア度は魔石の Lv に載せて持つ。</b>Lv1=コモン … Lv5=レジェンダリー。
    /// 魔石の Lv は敵レベル廃止後ずっと 1 固定で空いていたうえ、
    /// 「Lv ごとに別の枠へ重ねる」「セーブに残す」仕組みが既にあるので、
    /// レア度の違う鉱石が混ざらず、セーブ形式も変えずに済む（旧セーブの鉱石は Lv1＝コモン）。
    /// </summary>
    public static bool UsesRarityTiers(ItemData data) =>
        data != null && data.IsMagicStone && data.itemId == BanjaOreItemId;

    public static ItemRarity RarityFromLevel(int level) =>
        WeaponRarityRules.Clamp((ItemRarity)(ClampLevel(level) - 1));

    public static int LevelFromRarity(ItemRarity rarity) =>
        (int)WeaponRarityRules.Clamp(rarity) + 1;

    /// <summary>武器と同じ重み（層が深いほど上位が出る）でレア度を引く。</summary>
    public static ItemRarity RollRarity(int depth, int depthBonus = 0, ItemRarity minRarity = ItemRarity.Common)
    {
        ItemRarity floor = WeaponRarityRules.Clamp(minRarity);
        int effectiveDepth = Mathf.Max(0, depth) + Mathf.Max(0, depthBonus);

        float total = 0f;
        for (ItemRarity r = floor; r <= WeaponRarityRules.MaxRarity; r++)
            total += WeaponRarityRules.GetWeight(r, effectiveDepth);

        if (total <= 0f)
            return floor;

        float roll = Random.value * total;
        float acc = 0f;
        for (ItemRarity r = floor; r <= WeaponRarityRules.MaxRarity; r++)
        {
            acc += WeaponRarityRules.GetWeight(r, effectiveDepth);
            if (roll <= acc)
                return r;
        }

        return floor;
    }

    public static string FormatLevelLabel(int level) => "Lv." + ClampLevel(level);

    public static string GetStackGroupKey(string itemId, int level)
    {
        if (string.IsNullOrEmpty(itemId))
            return string.Empty;

        return itemId + "|L" + ClampLevel(level);
    }
}
