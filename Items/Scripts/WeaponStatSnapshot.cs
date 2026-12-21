using UnityEngine;

/// <summary>
/// 「ItemData（ベース値）＋レア度」を解決した実効ステータス。
/// 装備の反映・UI 表示・売値はすべてこれを経由する。
///
/// ItemData の値を直接読むと必ず Common 相当になるため、
/// レア度が絡む箇所では ItemData ではなくこの構造体を受け渡すこと。
/// </summary>
public readonly struct WeaponStatSnapshot
{
    public readonly ItemData Data;
    public readonly ItemRarity Rarity;

    /// <summary>個体値 0〜100。同じレア度でもここで数値に差が出る。</summary>
    public readonly int Roll;

    /// <summary>攻撃力加算（レア度倍率込み）。</summary>
    public readonly float Power;

    /// <summary>防御加算（レア度倍率込み）。</summary>
    public readonly float Defense;

    /// <summary>貫通力（レア度倍率込み）。相手の防御力をこの値だけ無視する。</summary>
    public readonly float Penetration;

    /// <summary>攻撃倍率。武器種のアイデンティティなのでレア度では変化しない。</summary>
    public readonly float AttackMultiplier;

    public bool IsValid => Data != null;

    WeaponStatSnapshot(ItemData data, ItemRarity rarity, int roll, float power, float defense, float penetration, float attackMultiplier)
    {
        Data = data;
        Rarity = rarity;
        Roll = roll;
        Power = power;
        Defense = defense;
        Penetration = penetration;
        AttackMultiplier = attackMultiplier;
    }

    public static WeaponStatSnapshot Empty =>
        new(null, ItemRarity.Common, WeaponRarityRules.NeutralRoll, 0f, 0f, 0f, 1f);

    public static WeaponStatSnapshot Resolve(ItemData data, ItemRarity rarity) =>
        Resolve(data, rarity, WeaponRarityRules.NeutralRoll);

    public static WeaponStatSnapshot Resolve(ItemData data, ItemRarity rarity, int roll)
    {
        if (data == null)
            return Empty;

        roll = WeaponRarityRules.ClampRoll(roll);

        // レア度の公称倍率 × 個体値の係数。武器以外は常に等倍。
        float multiplier = WeaponRarityRules.SupportsRarity(data)
            ? WeaponRarityRules.GetStatMultiplier(rarity, roll)
            : 1f;

        float attackMultiplier = data.weaponAttackMultiplier > 0f ? data.weaponAttackMultiplier : 1f;

        return new WeaponStatSnapshot(
            data,
            WeaponRarityRules.Clamp(rarity),
            roll,
            data.weaponPower * multiplier,
            data.weaponDefenseBonus * multiplier,
            data.weaponPenetration * multiplier,
            attackMultiplier);
    }

    /// <summary>スロット raw（wr:... または素の itemId）から直接解決する。</summary>
    public static WeaponStatSnapshot ResolveFromRaw(ItemBox box, string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return Empty;

        ItemBox resolved = box != null ? box : ItemBox.ResolveInstance();
        if (resolved == null)
            return Empty;

        string itemId = WeaponRaritySlotCodec.ResolveItemId(raw);
        return Resolve(
            resolved.GetItemData(itemId),
            WeaponRaritySlotCodec.ResolveRarity(raw),
            WeaponRaritySlotCodec.ResolveRoll(raw));
    }

    /// <summary>
    /// 装備 UI 用。攻撃倍率込みの Power ボーナス。
    /// <see cref="ItemData.ResolveEquipmentAttackBonus"/> のレア度対応版。
    /// </summary>
    public float ResolveEquipmentAttackBonus(float attackWithoutEquipment)
    {
        if (Data == null || !Data.IsWeapon)
            return 0f;

        return (attackWithoutEquipment + Power) * AttackMultiplier - attackWithoutEquipment;
    }

    /// <summary>装備 UI 用。ステータス別のボーナス（Attack は倍率込み）。</summary>
    public float ResolveEquipmentBonus(PlayerStatApplyTarget target, float statWithoutEquipment)
    {
        if (Data == null || (!Data.IsWeapon && !Data.IsShield))
            return 0f;

        return target switch
        {
            PlayerStatApplyTarget.Attack => Data.IsWeapon ? ResolveEquipmentAttackBonus(statWithoutEquipment) : 0f,
            PlayerStatApplyTarget.Defense => Defense,
            _ => 0f,
        };
    }

    public string ResolveDisplayName() => WeaponRarityRules.FormatDisplayName(Data, Rarity);

    /// <summary>個体値の良し悪し表示（例: "+8%"）。中央付近なら空文字。</summary>
    public string ResolveQualityLabel()
    {
        if (!WeaponRarityRules.SupportsRarity(Data))
            return string.Empty;

        float percent = WeaponRarityRules.GetVariancePercent(Roll);
        if (Mathf.Abs(percent) < 0.5f)
            return string.Empty;

        return (percent > 0f ? "+" : "") + percent.ToString("0") + "%";
    }

    public Color ResolveAccentColor() => WeaponRarityRules.GetAccentColor(Rarity);

    public int ResolveSellPrice() =>
        WeaponRarityRules.SupportsRarity(Data)
            ? WeaponRarityRules.GetSellPrice(Data, Rarity)
            : (Data != null ? Data.baseSellPrice : 0);
}
