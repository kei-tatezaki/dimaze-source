/// <summary>
/// インベントリ／装備スロットの raw 文字列にレア度と個体値を埋める。
/// 形式: wr:itemId:rarity:roll
///
/// roll は 0〜100 の個体値。同じレア度でも数値に差を出すための乱数で、
/// 値そのものではなく roll だけを保存する（＝後から倍率を変えても破綻しない）。
///
/// Common かつ roll が中央値のときは素の itemId のまま返す。これにより
///   - 旧セーブ（プレフィックス無し）は自動的に Common・個体値ふつうとして読める
///   - 既存データを触らずに導入できる
/// </summary>
public static class WeaponRaritySlotCodec
{
    const string Prefix = "wr:";

    /// <summary>
    /// オプション（2026-10-12）の区切り。形式: wr:itemId:rarity:roll|atk.6,crt.4
    /// 区切りより前は従来どおりなので、オプションの無い古いセーブはそのまま読める。
    /// </summary>
    const char AffixSeparator = '|';

    /// <summary>raw から「|」以降（オプション）を外した部分。</summary>
    static string StripAffix(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return raw;
        int bar = raw.IndexOf(AffixSeparator);
        return bar >= 0 ? raw.Substring(0, bar) : raw;
    }

    /// <summary>オプションの文字列（atk.6,crt.4）。無ければ空文字。</summary>
    public static string ResolveAffixCode(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;
        int bar = raw.IndexOf(AffixSeparator);
        return bar >= 0 ? raw.Substring(bar + 1) : string.Empty;
    }

    public static WeaponAffixSet ResolveAffixes(string raw) =>
        WeaponAffixSet.Parse(ResolveAffixCode(raw));

    /// <summary>オプション込みでエンコードする。オプションが空なら従来の形。</summary>
    public static string Encode(string itemId, ItemRarity rarity, int roll, string affixCode)
    {
        if (string.IsNullOrEmpty(affixCode))
            return Encode(itemId, rarity, roll);
        if (string.IsNullOrEmpty(itemId))
            return string.Empty;

        rarity = WeaponRarityRules.Clamp(rarity);
        roll = WeaponRarityRules.ClampRoll(roll);
        return Prefix + itemId + ":" + (int)rarity + ":" + roll + AffixSeparator + affixCode;
    }

    public static bool IsEncoded(string raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(Prefix, System.StringComparison.Ordinal);

    /// <summary>Common かつ個体値が中央値のときはプレフィックスを付けない。</summary>
    public static string Encode(string itemId, ItemRarity rarity, int roll)
    {
        if (string.IsNullOrEmpty(itemId))
            return string.Empty;

        rarity = WeaponRarityRules.Clamp(rarity);
        roll = WeaponRarityRules.ClampRoll(roll);

        if (rarity == ItemRarity.Common && roll == WeaponRarityRules.NeutralRoll)
            return itemId;

        return Prefix + itemId + ":" + (int)rarity + ":" + roll;
    }

    public static string Encode(string itemId, ItemRarity rarity) =>
        Encode(itemId, rarity, WeaponRarityRules.NeutralRoll);

    public static bool TryParse(string raw, out string itemId, out ItemRarity rarity, out int roll)
    {
        itemId = string.Empty;
        rarity = ItemRarity.Common;
        roll = WeaponRarityRules.NeutralRoll;

        if (!IsEncoded(raw))
            return false;

        string body = StripAffix(raw).Substring(Prefix.Length);
        string[] parts = body.Split(':');
        if (parts.Length < 2)
            return false;

        // 新形式: wr:itemId:rarity:roll
        if (parts.Length >= 3
            && int.TryParse(parts[parts.Length - 1], out int parsedRoll)
            && int.TryParse(parts[parts.Length - 2], out int parsedRarity))
        {
            itemId = string.Join(":", parts, 0, parts.Length - 2);
            if (string.IsNullOrEmpty(itemId))
                return false;

            rarity = WeaponRarityRules.Clamp((ItemRarity)parsedRarity);
            roll = WeaponRarityRules.ClampRoll(parsedRoll);
            return true;
        }

        // 旧形式: wr:itemId:rarity（個体値の導入前に保存されたもの）
        if (int.TryParse(parts[parts.Length - 1], out int rarityOnly))
        {
            itemId = string.Join(":", parts, 0, parts.Length - 1);
            if (string.IsNullOrEmpty(itemId))
                return false;

            rarity = WeaponRarityRules.Clamp((ItemRarity)rarityOnly);
            roll = WeaponRarityRules.NeutralRoll;
            return true;
        }

        return false;
    }

    public static bool TryParse(string raw, out string itemId, out ItemRarity rarity) =>
        TryParse(raw, out itemId, out rarity, out _);

    /// <summary>raw からレア度だけ取り出す。エンコードされていなければ Common。</summary>
    public static ItemRarity ResolveRarity(string raw) =>
        TryParse(raw, out _, out ItemRarity rarity, out _) ? rarity : ItemRarity.Common;

    /// <summary>raw から個体値だけ取り出す。エンコードされていなければ中央値。</summary>
    public static int ResolveRoll(string raw) =>
        TryParse(raw, out _, out _, out int roll) ? roll : WeaponRarityRules.NeutralRoll;

    /// <summary>raw から itemId だけ取り出す。エンコードされていなければ raw をそのまま返す。</summary>
    public static string ResolveItemId(string raw) =>
        TryParse(raw, out string itemId, out _, out _) ? itemId : raw;

    /// <summary>既存 raw のレア度だけ差し替える（個体値は維持）。</summary>
    public static string WithRarity(string raw, ItemRarity rarity) =>
        Encode(ResolveItemId(raw), rarity, ResolveRoll(raw), ResolveAffixCode(raw));
}
