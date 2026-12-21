using DungeonGen;

/// <summary>
/// 2 度目のマジャーク（深さ 9 以上のボス層＝10 層）を強化版にするためのルールと数値。
/// 5 層（深さ 4）と体験版（深さ 2 がボス層）は対象外。
/// </summary>
public static class BossEncoreRules
{
    /// <summary>false で強化を全部止める。</summary>
    public static bool Enabled = true;

    /// <summary>実機確認用。true なら深さに関わらず今のボスを強化版にする。</summary>
    public static bool ForceEncore = false;

    /// <summary>強化版になる最小の深さ（0 始まり）。</summary>
    public const int EncoreFromDepth = 9;

    /// <summary>最大 HP の倍率。</summary>
    public const float HpScale = 1.6f;

    /// <summary>技の待ち時間の倍率（小さいほど攻めが速い）。</summary>
    public const float AttackIntervalScale = 0.8f;

    /// <summary>純粋関数。深さとボス層かどうかだけで決まる。</summary>
    public static bool IsEncoreDepth(int depth, bool isBossDepth) =>
        depth >= EncoreFromDepth && isBossDepth;

    /// <summary>この深さのボスを強化版にするか。</summary>
    public static bool IsEncore(int depth) =>
        Enabled && (ForceEncore || IsEncoreDepth(depth, DungeonBossFloorRule.IsBossDepth(depth)));

    /// <summary>強化版の表示名。</summary>
    public static string DisplayName =>
        GameStrings.T("怒れるマジャーク", "Majak, Enraged", "Majak, Enfurecida");
}
