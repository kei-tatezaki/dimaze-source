using DungeonGen;
using UnityEngine;

/// <summary>
/// 層の性格（2026-10-15）。名前・副題は GameStrings の floor.name.{depth} / floor.sub.{depth}。
///
///   1 層 目覚めの層     … 今まで通り（討伐）
///   2 層 亡き者の層     … ウィザードだけ（部屋の型「亡き者」。DungeonRoomTemplatePool_Default）
///   3 層 魔法仕掛けの層 … 床の魔法陣の罠（<see cref="MagicSigilTrap"/>）。鍵は祭壇。拾うと罠が起きて敵が湧く
///   4 層 静寂の層       … 音が消える。敵はいない。番人（<see cref="SilentWarden"/>）が 1 体だけ徘徊。鍵は祭壇
///   5 層 ボス
///
/// 今は最初の 5 層だけ。6 層より先は従来どおり（Normal）。
/// </summary>
public static class DungeonFloorTheme
{
    public enum Theme
    {
        Normal = 0,
        Waking = 1,
        Fallen = 2,
        Rigged = 3,
        Silent = 4,
        Boss = 5,
    }

    /// <summary>
    /// 体験版（1・2 層＋ボス層）: 2 層「亡き者の層」の鍵を祭壇に置き、取ると待ち伏せの敵が湧く（3 層の仕組みを流用。2026-10-20）。
    /// OFF で前のまま（ウィザードの鍵持ちを倒す）。
    /// </summary>
#if DIMAZE_DEMO
    public static bool FallenAltarAmbush = true;
#else
    public static bool FallenAltarAmbush = false;
#endif

    public static Theme For(int depth)
    {
        // ボス層を先に見る（体験版はボス層が 3 層目＝depth 2 になるので、層の性格より優先する）
        if (depth >= 0 && DungeonBossFloorRule.IsBossDepth(depth))
            return Theme.Boss;
        // 撮影ラン（2026-10-31）: 層の性格は使わない（普通の迷宮・野外）
        if (DungeonGen.VideoShootRun.SuppressFloorThemes)
            return Theme.Normal;
        switch (depth)
        {
            case 0: return Theme.Waking;
            case 1: return Theme.Fallen;
            case 2: return Theme.Rigged;
            case 3: return Theme.Silent;
            default:
                return depth >= 0 && DungeonBossFloorRule.IsBossDepth(depth) ? Theme.Boss : Theme.Normal;
        }
    }

    /// <summary>鍵を敵に持たせず、祭壇に置く層か。</summary>
    public static bool UsesKeyAltar(int depth)
    {
        Theme t = For(depth);
        return t == Theme.Rigged || t == Theme.Silent || (t == Theme.Fallen && FallenAltarAmbush);
    }

    /// <summary>祭壇の鍵を取ったら罠が起きて敵が湧く層か。</summary>
    public static bool AltarTriggersAmbush(int depth)
    {
        Theme t = For(depth);
        return t == Theme.Rigged || (t == Theme.Fallen && FallenAltarAmbush);
    }

    /// <summary>普通の敵を出さない層か（番人だけ）。</summary>
    public static bool SuppressNormalSpawn(int depth) => For(depth) == Theme.Silent;

    public static bool IsSilent(int depth) => For(depth) == Theme.Silent;

    // ---------------------------------------------------------------- 音

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        RunGoal.Changed -= HandleDepthChanged;
        RunGoal.Changed += HandleDepthChanged;
        HandleDepthChanged();
    }

    static void HandleDepthChanged()
    {
        // 静寂の層では風も曲も消える。聞こえるのは自分と番人の足音だけ
        GameBgmController.FloorSilence01 = IsSilent(RunGoal.Depth) ? 0f : 1f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => GameBgmController.FloorSilence01 = 1f;
}
