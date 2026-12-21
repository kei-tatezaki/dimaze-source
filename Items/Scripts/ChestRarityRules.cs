using UnityEngine;

/// <summary>
/// 宝箱のレア度の数値ルール。<see cref="ItemRarity"/> をそのまま使う。
///
/// ■ 考え方
/// <b>宝箱のレア度 ＝ 中から出る武器の最低レア度</b>。
/// 金の宝箱を開けたらレジェンダリーが出る、が例外なく成り立つ。
/// 「見た目で中身が分かる」ことが、わざわざ寄り道して開けに行く理由になる。
/// 賭けはディムグリフの側にあるので、宝箱は素直に当たり外れが見えてよい
/// （`design/層イベント_壺とディムグリフ_設計.md` §4 の方針と同じ）。
///
/// ■ 壺との住み分け
/// 壺はコイン目当てで数を壊すもの。宝箱は層に数個しかなく、装備が出るもの。
/// どちらも <see cref="LootBurstDropSpawner"/> に乗っているが、狙う体験が違う。
///
/// ■ 抽選
/// <see cref="WeaponRarityRules"/> と同じ形で、深い層ほど上位の重みだけが増える。
/// Common は据え置きなので、深層でも鉄の宝箱は出る。
/// </summary>
public static class ChestRarityRules
{
    /// <summary>これ以上深くしても抽選確率は変わらない。</summary>
    public const int MaxDepthForWeighting = 20;

    public static ItemRarity Clamp(ItemRarity rarity)
    {
        if (rarity < ItemRarity.Common)
            return ItemRarity.Common;
        if (rarity > ItemRarity.Legendary)
            return ItemRarity.Legendary;
        return rarity;
    }

    // ───────────────────────────────────────────────
    //  抽選
    // ───────────────────────────────────────────────

    /// <summary>
    /// depth に応じた抽選重み。武器のレア度より上位を渋くしてある
    /// （宝箱は層に数個しか無いので、同じ確率だと金が出すぎる）。
    ///
    /// depth 0:  鉄 78% / 緑 17% / 銀 4.2% / 紫 0.8% / 金 0.1%
    /// depth 10: 鉄 48% / 緑 30% / 銀 15%  / 紫 5.4% / 金 1.4%
    /// </summary>
    public static float GetWeight(ItemRarity rarity, int depth)
    {
        float d = Mathf.Clamp(depth, 0, MaxDepthForWeighting);
        return Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 22f + 4.0f * d,
            ItemRarity.Rare => 5.4f + 2.6f * d,
            ItemRarity.Epic => 1.0f + 1.0f * d,
            ItemRarity.Legendary => 0.13f + 0.27f * d,
            _ => 100f,
        };
    }

    /// <summary>
    /// 宝箱 1 個ぶんのレア度を引く。
    /// <paramref name="depthBonus"/> は「実際より深い層として扱う」下駄。
    /// 強制戦闘のクリア報酬など、特別な宝箱を良くするのに使う。
    /// </summary>
    public static ItemRarity Roll(int depth, int depthBonus = 0)
    {
        int effective = Mathf.Max(0, depth) + Mathf.Max(0, depthBonus);

        float total = 0f;
        for (ItemRarity r = ItemRarity.Common; r <= ItemRarity.Legendary; r++)
            total += GetWeight(r, effective);

        float roll = Random.value * total;
        float acc = 0f;
        for (ItemRarity r = ItemRarity.Common; r <= ItemRarity.Legendary; r++)
        {
            acc += GetWeight(r, effective);
            if (roll <= acc)
                return r;
        }

        return ItemRarity.Common;
    }

    /// <summary>System.Random 版。配置(<c>DungeonChestPlacer</c>)は座標シードで決めたいので必要。</summary>
    public static ItemRarity Roll(System.Random rng, int depth, int depthBonus = 0)
    {
        if (rng == null)
            return Roll(depth, depthBonus);

        int effective = Mathf.Max(0, depth) + Mathf.Max(0, depthBonus);

        float total = 0f;
        for (ItemRarity r = ItemRarity.Common; r <= ItemRarity.Legendary; r++)
            total += GetWeight(r, effective);

        float roll = (float)rng.NextDouble() * total;
        float acc = 0f;
        for (ItemRarity r = ItemRarity.Common; r <= ItemRarity.Legendary; r++)
        {
            acc += GetWeight(r, effective);
            if (roll <= acc)
                return r;
        }

        return ItemRarity.Common;
    }

    // ───────────────────────────────────────────────
    //  中身
    // ───────────────────────────────────────────────

    /// <summary>
    /// この宝箱から出る武器の最低レア度。これがこの仕組みの本体。
    /// 銀の宝箱からコモンの剣が出ることは無い。
    /// </summary>
    public static ItemRarity GetWeaponRarityFloor(ItemRarity rarity) => Clamp(rarity);

    /// <summary>
    /// 最低保証の上にさらに乗せる「深さの下駄」。
    /// これが無いと、レジェンダリー箱の中身が毎回きっかり下限に張り付く。
    /// </summary>
    public static int GetWeaponDepthBonus(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 1,
            ItemRarity.Rare => 3,
            ItemRarity.Epic => 5,
            ItemRarity.Legendary => 8,
            _ => 0,
        };

    /// <summary>
    /// 1 個出したあと、もう 1 回引く確率。レア度が上がるほど「量」も増える。
    /// 質だけ上げて量が同じだと、開けた瞬間の画が変わらない。
    ///
    /// 期待個数は 1/(1-p)。鉄 1.5 個 / 緑 1.7 / 銀 2.0 / 紫 2.4 / 金 2.9。
    /// 金をこれ以上上げると、レジェンダリー武器が一度に 4 本出て価値が薄まる。
    /// </summary>
    // 2026-11-09 本人「報酬がデカすぎる。フォートナイトの宝箱開けてる感がある」→ 1 箱 1 個にした（引き足しなし）。
    // 前の値: 鉄 0.35 / 緑 0.42 / 銀 0.50 / 紫 0.58 / 金 0.65（期待 1.5〜2.9 個）
    public static float GetContinueDropChance(ItemRarity rarity) => 0f;

    // ───────────────────────────────────────────────
    //  見た目・表示
    // ───────────────────────────────────────────────

    /// <summary>素体の名前。見た目は 鉄 / 銀 / 金 の 3 系統しかない。</summary>
    public static string GetBodyName(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Rare or ItemRarity.Epic => "銀",
            ItemRarity.Legendary => "金",
            _ => "鉄",
        };

    /// <summary>ビーコンの光・粒子・UI に使う色。武器のレア度色と同じものを使う。</summary>
    public static Color GetAccentColor(ItemRarity rarity) =>
        ItemRarityPalette.GetAccentColor(Clamp(rarity));

    /// <summary>ビーコンの目立ち具合。上位ほど遠くからでも分かる。</summary>
    public static float GetBeaconStrength(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 1.1f,
            ItemRarity.Rare => 1.35f,
            ItemRarity.Epic => 1.6f,
            ItemRarity.Legendary => 2.0f,
            _ => 1.0f,
        };

    public static string GetRarityLabel(ItemRarity rarity) =>
        WeaponRarityRules.GetRarityLabel(Clamp(rarity));
}
