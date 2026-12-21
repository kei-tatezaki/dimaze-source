/// <summary>セーブ／ミニマップ用の安定モジュール ID（depth + 層内 index）。</summary>
public static class DungeonModuleKey
{
    // ミニマップが毎フレーム呼ぶので、同じ組み合わせの文字列は作り直さない（2026-10-17 軽量化）
    static readonly System.Collections.Generic.Dictionary<long, string> s_cache = new System.Collections.Generic.Dictionary<long, string>();

    public static string Format(int depth, int moduleIndex)
    {
        long k = ((long)depth << 32) ^ (uint)moduleIndex;
        if (!s_cache.TryGetValue(k, out string s))
        {
            s = depth + ":" + moduleIndex;
            s_cache[k] = s;
        }
        return s;
    }

    public static bool TryParse(string key, out int depth, out int moduleIndex)
    {
        depth = 0;
        moduleIndex = -1;
        if (string.IsNullOrEmpty(key))
            return false;

        int colon = key.IndexOf(':');
        if (colon <= 0 || colon >= key.Length - 1)
            return false;

        if (!int.TryParse(key.Substring(0, colon), out depth))
            return false;

        if (!int.TryParse(key.Substring(colon + 1), out moduleIndex))
            return false;

        return moduleIndex >= 0;
    }
}
