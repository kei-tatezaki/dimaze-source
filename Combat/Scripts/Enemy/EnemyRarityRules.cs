using UnityEngine;

/// <summary>
/// 敵の個体レア度。武器と同じ <see cref="ItemRarity"/> を使う。
///
/// 設計:
///   - 出現率は武器より桁違いに低い。層ごとの体数上限は設けず、確率だけで決める。
///   - Uncommon 以上は「一つ下のレア度の武器」を必ず装備する（装備できる敵なら）。
///   - ステータスはレア度ごとに段階的（Uncommon 2倍 〜 Legendary 5倍）。
///   - 武器を持てない敵は、代わりにドロップ数が同じ倍率で増える。
/// </summary>
public static class EnemyRarityRules
{
    /// <summary>これ以上深くしても出現率は上がらない。</summary>
    public const int MaxDepthForWeighting = 20;

    // ───────────────────────────────────────────────
    //  倍率
    // ───────────────────────────────────────────────

    /// <summary>
    /// レア度で HP・攻撃・防御を上げるか。2026-10-02 に OFF（敵の体力は増やさない・自分）。
    /// 倍率の表（下）はドロップ数の倍率としてだけ使う。
    /// </summary>
    public const bool ScaleStatsByRarity = false;

    /// <summary>HP・攻撃・防御に掛かる倍率。</summary>
    public static float GetStatMultiplier(ItemRarity rarity) =>
        WeaponRarityRules.Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 2f,
            ItemRarity.Rare => 3f,
            ItemRarity.Epic => 4f,
            ItemRarity.Legendary => 5f,
            _ => 1f,
        };

    /// <summary>武器を持てない敵のドロップ数に掛かる倍率。</summary>
    public static float GetLootMultiplier(ItemRarity rarity) => GetStatMultiplier(rarity);

    /// <summary>この敵が装備する武器のレア度。自分より一段下。</summary>
    public static ItemRarity GetEquippedWeaponRarity(ItemRarity enemyRarity)
    {
        ItemRarity r = WeaponRarityRules.Clamp(enemyRarity);
        if (r <= ItemRarity.Uncommon)
            return ItemRarity.Common;

        return (ItemRarity)((int)r - 1);
    }

    // ───────────────────────────────────────────────
    //  抽選
    // ───────────────────────────────────────────────

    /// <summary>
    /// 抽選重み。深さの指数で伸ばす。
    ///
    /// 浅い層でも 0 にはしないが、桁が違うので実質出会わない。
    /// 「絶対に出ない」より「ごくまれに出る」の方が、引いたときの価値が高い。
    ///   depth 2  : Legendary 約 0.001%（10万体に1体）
    ///   depth 10 : Legendary 約 0.07%
    ///   depth 20 : Legendary 約 0.8%
    /// </summary>
    public static float GetWeight(ItemRarity rarity, int depth)
    {
        ItemRarity r = WeaponRarityRules.Clamp(rarity);
        if (r == ItemRarity.Common)
            return 100f;

        float d = Mathf.Clamp(depth, 0, MaxDepthForWeighting);

        // base × growth^depth。base が浅い層での薄さ、growth が深さの効き方。
        float baseWeight;
        float growth;
        switch (r)
        {
            case ItemRarity.Uncommon:  baseWeight = 0.80f;   growth = 1.13f; break;
            case ItemRarity.Rare:      baseWeight = 0.10f;   growth = 1.18f; break;
            case ItemRarity.Epic:      baseWeight = 0.020f;  growth = 1.24f; break;
            case ItemRarity.Legendary: baseWeight = 0.006f;  growth = 1.28f; break;
            default: return 0f;
        }

        return baseWeight * Mathf.Pow(growth, d);
    }

    /// <summary>
    /// スポーン時に1体分のレア度を引く。
    ///
    /// 層ごとの体数上限は持たない。1体ごとに独立して確率で決まるので、
    /// 運が良ければ同じ層に Legendary が複数出ることもある。
    /// 期待値は GetWeight の重みそのままで、深いほど特別個体が増える。
    /// </summary>
    public static ItemRarity RollForSpawn(int depth) => RollWeighted(depth);

    static ItemRarity RollWeighted(int depth)
    {
        float total = 0f;
        for (int r = 0; r <= (int)ItemRarity.Legendary; r++)
            total += GetWeight((ItemRarity)r, depth);

        if (total <= 0f)
            return ItemRarity.Common;

        float roll = Random.value * total;
        float acc = 0f;
        for (int r = 0; r <= (int)ItemRarity.Legendary; r++)
        {
            acc += GetWeight((ItemRarity)r, depth);
            if (roll <= acc)
                return (ItemRarity)r;
        }

        return ItemRarity.Common;
    }
}
