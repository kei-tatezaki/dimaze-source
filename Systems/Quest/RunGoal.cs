using System;
using DungeonGen;
using UnityEngine;

/// <summary>
/// ランの間ずっと出す「メインの目標」。いつも「次のボス層」を指す（2026-10-15）。
///
///   1〜4 層 : 5 層へ向かえ
///   5 層    : 5 層の主を倒せ
///   6〜9 層 : 10 層へ向かえ …
///
/// 層の中の目標（鍵を手に入れろ・ゲートへ進め）は <see cref="MainObjectives"/> が持つ。
/// こちらは文言を決めるだけで、達成の判定はしない（層に入るたびに作り直す）。
/// </summary>
public static class RunGoal
{
    static int s_depth = -1;

    /// <summary>今の層（0 始まり）が変わった。ダンジョンを出たときは -1 で呼ばれる。</summary>
    public static event Action Changed;

    /// <summary>今の層（0 始まり）。ダンジョンの外では -1。</summary>
    public static int Depth => s_depth;

    public static bool HasGoal => s_depth >= 0 && DungeonBossFloorRule.Interval > 0;

    /// <summary>目指しているボス層の番号（1 始まり）。目標が無いときは 0。</summary>
    public static int TargetFloorNumber
    {
        get
        {
            if (!HasGoal)
                return 0;
            int interval = DungeonBossFloorRule.Interval;
            int floor = s_depth + 1;
            return ((floor + interval - 1) / interval) * interval;
        }
    }

    /// <summary>今いるのがボス層か。</summary>
    public static bool OnBossFloor => HasGoal && DungeonBossFloorRule.IsBossDepth(s_depth);

    public static void SetDepth(int depth)
    {
        if (depth == s_depth)
            return;
        s_depth = depth;
        Changed?.Invoke();
    }

    public static void Clear() => SetDepth(-1);

    /// <summary>画面に出す文言。目標が無ければ空。</summary>
    public static string ResolveText()
    {
        if (!HasGoal)
            return "";
        return QuestText.Resolve(OnBossFloor ? "quest.goal.boss" : "quest.goal.reach",
            new object[] { TargetFloorNumber });
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_depth = -1;
        Changed = null;
    }
}
