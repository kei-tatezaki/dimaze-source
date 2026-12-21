using UnityEngine;

/// <summary>
/// ミニマップ／拡大地図の「宝物庫の石像」と「封印されし部屋（宝物庫）」の印（2026-11-16）。
/// 絵は Resources/Minimap/ の PNG。テクスチャの読み込み設定に関係なく使えるよう、ここで Sprite にする。
/// </summary>
public static class DungeonMapVaultIcons
{
    static Sprite s_statue, s_vault;
    static bool s_loaded;

    public static Sprite Statue { get { Load(); return s_statue; } }
    public static Sprite Vault { get { Load(); return s_vault; } }

    static void Load()
    {
        if (s_loaded)
            return;
        s_loaded = true;
        s_statue = Make("Minimap/MinimapVaultStatue");
        s_vault = Make("Minimap/MinimapVault");
    }

    static Sprite Make(string path)
    {
        var sprite = Resources.Load<Sprite>(path);
        if (sprite != null)
            return sprite;
        var tex = Resources.Load<Texture2D>(path);
        if (tex == null)
            return null;
        return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
    }
}
