using UnityEngine;

/// <summary>
/// 武器のレア度の数値ルール。ItemData をベース値とみなし、レア度を乗数レイヤーとして重ねる。
///
/// 設計メモ:
///   - 伸ばすのは加算値（weaponPower / weaponDefenseBonus / weaponPenetration）だけ。
///     weaponAttackMultiplier は武器種のアイデンティティなので触らない。
///     攻撃計算が (素攻撃 + weaponPower) × weaponAttackMultiplier なので、
///     倍率側をレア度で掛けるとプレイヤーの素の攻撃力にも乗って終盤で発散する。
///   - 層（depth）が深くなると上位レア度の重みだけが増える。Common は消えない。
/// </summary>
public static class WeaponRarityRules
{
    /// <summary>これ以上深くしても抽選確率は変わらない（青天井の暴走を防ぐ）。</summary>
    public const int MaxDepthForWeighting = 20;

    public const ItemRarity MaxRarity = ItemRarity.Legendary;

    /// <summary>レア度がステータスに効くのは武器だけ（盾・防具は対象外）。</summary>
    public static bool SupportsRarity(ItemData data) =>
        data != null && data.IsWeapon;

    public static bool SupportsRarity(string itemId, ItemBox box)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemBox resolved = box != null ? box : ItemBox.ResolveInstance();
        return resolved != null && SupportsRarity(resolved.GetItemData(itemId));
    }

    public static ItemRarity Clamp(ItemRarity rarity)
    {
        if (rarity < ItemRarity.Common)
            return ItemRarity.Common;
        if (rarity > MaxRarity)
            return MaxRarity;
        return rarity;
    }

    // ───────────────────────────────────────────────
    //  ステータス倍率
    // ───────────────────────────────────────────────

    // ───────────────────────────────────────────────
    //  個体値（同じレア度でも数値に差を出す）
    // ───────────────────────────────────────────────

    /// <summary>個体値の範囲は 0〜100。</summary>
    public const int MinRoll = 0;
    public const int MaxRoll = 100;

    /// <summary>個体値の中央値。旧セーブや未指定はこの値として扱う（＝倍率ぴったり）。</summary>
    public const int NeutralRoll = 50;

    /// <summary>
    /// 個体値による振れ幅。0.12 なら公称倍率の ±12%。
    /// レア度間で数値が重ならない程度に抑えてある
    /// （例: Rare 上限 2.46 &lt; Epic 下限 2.90）。
    /// </summary>
    public const float StatVariance = 0.12f;

    public static int ClampRoll(int roll) => Mathf.Clamp(roll, MinRoll, MaxRoll);

    /// <summary>個体値を引く。</summary>
    public static int RollVariance() => Random.Range(MinRoll, MaxRoll + 1);

    /// <summary>個体値による係数（0.88〜1.12）。</summary>
    public static float GetVarianceFactor(int roll) =>
        Mathf.Lerp(1f - StatVariance, 1f + StatVariance, ClampRoll(roll) / (float)MaxRoll);

    /// <summary>個体値の良し悪し（-12%〜+12%）。UI 表示用。</summary>
    public static float GetVariancePercent(int roll) =>
        (GetVarianceFactor(roll) - 1f) * 100f;

    // ───────────────────────────────────────────────
    //  ステータス倍率
    // ───────────────────────────────────────────────

    /// <summary>
    /// レア度の公称倍率。Legendary = 5倍を終点に、ほぼ等比（公比およそ 1.5）で刻む。
    /// 実際の値はこれに個体値の係数が掛かる。
    /// </summary>
    public static float GetStatMultiplier(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 1.5f,
            ItemRarity.Rare => 2.2f,
            ItemRarity.Epic => 3.3f,
            ItemRarity.Legendary => 5.0f,
            _ => 1.0f,
        };

    /// <summary>
    /// 新しいレア度の倍率（design/数値の作り直し §4.1 案）。1 発全体に掛ける小さな伸び。
    /// 敵の呪文（WizardFireBoltAttack.spellBaseDamage）と、プレイヤーの武器の固定攻撃力
    /// （PlayerEquipmentSync: 武器の固定攻撃力 × この倍率）が使う。
    /// プレイヤーの武器は、旧表（GetStatMultiplier: 最大 5 倍）ではもう伸びない。
    /// </summary>
    public static float GetAttackMultiplierV2(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 1.08f,
            ItemRarity.Rare => 1.16f,
            ItemRarity.Epic => 1.25f,
            ItemRarity.Legendary => 1.35f,
            _ => 1.0f,
        };

    /// <summary>個体値込みの実効倍率。weaponPower などに掛ける。</summary>
    public static float GetStatMultiplier(ItemRarity rarity, int roll) =>
        GetStatMultiplier(rarity) * GetVarianceFactor(roll);

    /// <summary>売値に掛ける倍率。ステータス倍率より急にして「当たり」の価値を出す。</summary>
    public static float GetSellPriceMultiplier(ItemRarity rarity) =>
        Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 1.8f,
            ItemRarity.Rare => 3.5f,
            ItemRarity.Epic => 7.0f,
            ItemRarity.Legendary => 15.0f,
            _ => 1.0f,
        };

    public static int GetSellPrice(ItemData data, ItemRarity rarity)
    {
        if (data == null || data.baseSellPrice <= 0)
            return 0;

        return Mathf.Max(1, Mathf.RoundToInt(data.baseSellPrice * GetSellPriceMultiplier(rarity)));
    }

    // ───────────────────────────────────────────────
    //  抽選
    // ───────────────────────────────────────────────

    /// <summary>
    /// depth に応じた抽選重み。Common は据え置きで、上位だけが深さで増える。
    /// depth 0:  Common 71% / Uncommon 21% / Rare 5.7% / Epic 1.1% / Legendary 0.1%
    /// depth 10: Common 38% / Uncommon 35% / Rare 18%  / Epic 6.7% / Legendary 1.8%
    /// </summary>
    public static float GetWeight(ItemRarity rarity, int depth)
    {
        float d = Mathf.Clamp(depth, 0, MaxDepthForWeighting);
        return Clamp(rarity) switch
        {
            ItemRarity.Uncommon => 30f + 6.0f * d,
            ItemRarity.Rare => 8f + 4.0f * d,
            ItemRarity.Epic => 1.5f + 1.6f * d,
            ItemRarity.Legendary => 0.2f + 0.45f * d,
            _ => 100f,
        };
    }

    /// <summary>
    /// レア度を抽選する。<paramref name="depthBonus"/> は「実際より深い層として扱う」下駄で、
    /// 精鋭敵・強制戦闘部屋の報酬などで当たりを出やすくするのに使う。
    /// </summary>
    public static ItemRarity Roll(ItemData data, int depth, int depthBonus = 0,
                                  ItemRarity minRarity = ItemRarity.Common)
    {
        if (!SupportsRarity(data))
            return ItemRarity.Common;

        int effectiveDepth = Mathf.Max(0, depth) + Mathf.Max(0, depthBonus);

        // ItemData.rarity は「そのアイテムの最低レア度」として扱う。
        // 固有装備を Legendary で作っておけば、拾っても Common に落ちない。
        //
        // minRarity は出どころ側が要求する下限（宝箱のレア度など）。
        // 強い方を採る。銀の宝箱からコモンの剣が出ないのはここで保証している。
        ItemRarity floor = Clamp(data.rarity);
        ItemRarity requested = Clamp(minRarity);
        if (requested > floor)
            floor = requested;

        float total = 0f;
        for (ItemRarity r = floor; r <= MaxRarity; r++)
            total += GetWeight(r, effectiveDepth);

        if (total <= 0f)
            return floor;

        float roll = Random.value * total;
        float acc = 0f;
        for (ItemRarity r = floor; r <= MaxRarity; r++)
        {
            acc += GetWeight(r, effectiveDepth);
            if (roll <= acc)
                return r;
        }

        return floor;
    }

    /// <summary>レア度と個体値をまとめて引く。</summary>
    public static void RollInstance(ItemData data, int depth, out ItemRarity rarity, out int roll, int depthBonus = 0)
    {
        rarity = Roll(data, depth, depthBonus);
        roll = SupportsRarity(data) ? RollVariance() : NeutralRoll;
    }

    /// <summary>現在の層を解決する。ダンジョン外（ギルド等）は 0。</summary>
    public static int ResolveCurrentDepth(Transform source = null)
    {
        if (source != null)
        {
            int fromHierarchy = DungeonRunLootRoot.InferDepthFromHierarchy(source);
            if (fromHierarchy >= 0)
                return fromHierarchy;
        }

        DungeonRunController controller = DungeonRunController.FindActive();
        return controller != null ? Mathf.Max(0, controller.CurrentDepth) : 0;
    }

    // ───────────────────────────────────────────────
    //  表示
    // ───────────────────────────────────────────────

    public static string GetRarityLabel(ItemRarity rarity)
    {
        string key = "item.rarity." + Clamp(rarity).ToString().ToLowerInvariant();
        if (GameStrings.TryGet(key, out string localized))
            return localized;

        return Clamp(rarity) switch
        {
            ItemRarity.Uncommon => "アンコモン",
            ItemRarity.Rare => "レア",
            ItemRarity.Epic => "エピック",
            ItemRarity.Legendary => "レジェンダリー",
            _ => "コモン",
        };
    }

    /// <summary>名前にレア度を添える。日本語「鉄の剣《コモン》」／英語「Iron Sword [Common]」。</summary>
    public static string FormatWithRarity(string name, ItemRarity rarity)
    {
        string label = GetRarityLabel(Clamp(rarity));
        if (GameStrings.TryGet("item.rarity.name_format", out string format))
        {
            try { return string.Format(format, name, label); }
            catch (System.FormatException) { }
        }
        return name + "《" + label + "》";
    }

    public static Color GetAccentColor(ItemRarity rarity) =>
        ItemRarityPalette.GetAccentColor(Clamp(rarity));

    /// <summary>すべてのレア度で名前にレア度を添える（Common も含む）。</summary>
    public static string FormatDisplayName(ItemData data, ItemRarity rarity)
    {
        if (data == null)
            return string.Empty;

        return FormatWithRarity(data.ResolveDisplayName(Clamp(rarity)), rarity);
    }
}
