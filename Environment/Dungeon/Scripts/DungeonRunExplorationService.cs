using System.Collections.Generic;

/// <summary>ラン中のダンジョン探索状態（ミニマップ fog）。HUD とセーブが共有する。</summary>
public static class DungeonRunExplorationService
{
    static readonly DungeonMapExplorationState StateInternal = new();

    public static DungeonMapExplorationState State => StateInternal;

    public static void ResetForNewRun() => StateInternal.ClearAll();

    public static void LoadRunKeys(IEnumerable<string> keys) => StateInternal.LoadRunKeys(keys);
}
