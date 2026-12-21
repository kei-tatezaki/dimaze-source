/// <summary>一般アイテムのスタック数をインベントリ raw 文字列に埋め込む。</summary>
public static class ItemStackCodec
{
    const string Prefix = "stk:";

    public static bool IsEncoded(string raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(Prefix, System.StringComparison.Ordinal);

    public static string Encode(string itemId, int count)
    {
        if (string.IsNullOrEmpty(itemId))
            return string.Empty;

        count = UnityEngine.Mathf.Max(1, count);
        return Prefix + itemId + ":" + count;
    }

    public static bool TryParse(string raw, out string itemId, out int count)
    {
        itemId = string.Empty;
        count = 0;
        if (!IsEncoded(raw))
            return false;

        string body = raw.Substring(Prefix.Length);
        int lastColon = body.LastIndexOf(':');
        if (lastColon <= 0 || lastColon >= body.Length - 1)
            return false;

        itemId = body.Substring(0, lastColon);
        if (string.IsNullOrEmpty(itemId))
            return false;

        if (!int.TryParse(body.Substring(lastColon + 1), out count))
            return false;

        count = UnityEngine.Mathf.Max(1, count);
        return true;
    }
}
