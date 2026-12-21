using UnityEngine;

/// <summary>
/// インベントリ raw: ms:itemId:level または ms:itemId:level:count
/// </summary>
public static class MagicStoneSlotCodec
{
    const string Prefix = "ms:";

    public static bool IsEncoded(string raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(Prefix, System.StringComparison.Ordinal);

    public static string Encode(string itemId, int level, int count = 1)
    {
        if (string.IsNullOrEmpty(itemId))
            return string.Empty;

        level = MagicStoneRules.ClampLevel(level);
        count = Mathf.Max(1, count);
        return count <= 1
            ? Prefix + itemId + ":" + level
            : Prefix + itemId + ":" + level + ":" + count;
    }

    public static bool TryParse(string raw, out string itemId, out int level, out int count)
    {
        itemId = string.Empty;
        level = 1;
        count = 1;

        if (!IsEncoded(raw))
            return false;

        string body = raw.Substring(Prefix.Length);
        string[] parts = body.Split(':');
        if (parts.Length < 2)
            return false;

        if (parts.Length >= 3
            && int.TryParse(parts[parts.Length - 1], out int parsedCount)
            && int.TryParse(parts[parts.Length - 2], out int parsedLevel))
        {
            count = Mathf.Max(1, parsedCount);
            level = MagicStoneRules.ClampLevel(parsedLevel);
            itemId = string.Join(":", parts, 0, parts.Length - 2);
            // "ms:" で始まる時点で魔石として保存された値。id の接頭辞では判定しない
            // （banja_ore のような magic_stone_ 以外の魔石カテゴリが引けなかった）。
            return !string.IsNullOrEmpty(itemId);
        }

        if (!int.TryParse(parts[parts.Length - 1], out int storedValue))
            return false;

        itemId = string.Join(":", parts, 0, parts.Length - 1);
        if (string.IsNullOrEmpty(itemId))
            return false;

        // 旧 XP 値 or 新 Lv 値（count なし）
        level = MagicStoneRules.LegacyStorageValueToLevel(storedValue);
        count = 1;
        return true;
    }
}
