using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// 現フロアでプレイヤーが踏破した <see cref="DungeonModule"/> を記録する。
/// </summary>
public sealed class DungeonMapExplorationState
{
    readonly HashSet<string> exploredKeys = new();
    readonly HashSet<string> allSavedKeys = new();
    int trackedDepth = int.MinValue;
    int trackedLayoutRevision = int.MinValue;
    int trackedLayoutId = int.MinValue;
    int changeToken;

    public int ChangeToken => changeToken;

    public IReadOnlyCollection<string> AllSavedKeys => allSavedKeys;

    public ICollection<string> ExploredKeysForRendering => exploredKeys;

    public void ClearAll()
    {
        exploredKeys.Clear();
        allSavedKeys.Clear();
        trackedDepth = int.MinValue;
        trackedLayoutRevision = int.MinValue;
        trackedLayoutId = int.MinValue;
        changeToken++;
    }

    public void LoadRunKeys(IEnumerable<string> keys)
    {
        allSavedKeys.Clear();
        if (keys == null)
        {
            changeToken++;
            return;
        }

        foreach (string key in keys)
        {
            if (!string.IsNullOrEmpty(key))
                allSavedKeys.Add(key);
        }

        changeToken++;
    }

    public void ResetForLayer(int depth, int layoutRevision, IReadOnlyList<DungeonModule> modules)
    {
        // 2026-11-06 本人「ミニマップがたびたび勝手に解放される」:
        // この記録はゲームを起動している間ずっと残る（static）。死んで層を作り直すと、
        // 作り直し番号（layoutRevision）がまた同じ値から数え直されるので「同じ層」と見なされ、前の層で開いた部屋が残っていた。
        // また部屋の鍵（depth:部屋番号）は間取りが変わっても同じなので、前の層で通った部屋と同じ番号の部屋が最初から開いていた。
        // → 部屋の実物（生成されたモジュール）が変わったら、新しい層として数え直し、その深さの古い記録も捨てる。
        int layoutId = ComputeLayoutId(modules);
        if (depth == trackedDepth && layoutRevision == trackedLayoutRevision && layoutId == trackedLayoutId)
            return;

        trackedDepth = depth;
        trackedLayoutRevision = layoutRevision;
        trackedLayoutId = layoutId;
        exploredKeys.Clear();
        ForgetSavedKeysForDepth(depth);
        changeToken++;

        if (modules == null)
            return;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;

            string key = DungeonModuleKey.Format(depth, i);
            // 層の修飾（ディムグリフ「地図」）で最初から全部見えている
            // 聖域の円窓を最後まで直すと（map_reveal が 3 段階分）全層で最初から全部見える
            // 円窓 1 段目: 出口（階段部屋）、2 段目: 宝箱のある部屋（宝物庫含む）が最初から見える
            bool isExit = module.kind == ModuleKind.Stair;
            bool hasTreasure = module.kind == ModuleKind.Vault || module.GetComponentInChildren<WorldTreasureChest>(true) != null;
            if (LayerRunState.RevealWholeMap || ShouldRevealAtStart(SanctumEffects.GetInt("map_reveal"), isExit, hasTreasure) || allSavedKeys.Contains(key) || module.kind == ModuleKind.Start)
                exploredKeys.Add(key);
        }
    }

    /// <summary>聖域の円窓の段階で、この部屋を最初から見せるか（3 段目は全部屋）。</summary>
    public static bool ShouldRevealAtStart(int mapRevealLevel, bool isExit, bool hasTreasure)
    {
        if (mapRevealLevel >= 3) return true;
        if (mapRevealLevel >= 2 && hasTreasure) return true;
        return mapRevealLevel >= 1 && isExit;
    }

    static int ComputeLayoutId(IReadOnlyList<DungeonModule> modules)
    {
        if (modules == null || modules.Count == 0)
            return 0;
        unchecked
        {
            int h = modules.Count * 397;
            for (int i = 0; i < modules.Count; i++)
                h = h * 31 + (modules[i] != null ? modules[i].GetInstanceID() : 0);
            return h;
        }
    }

    void ForgetSavedKeysForDepth(int depth)
    {
        string prefix = depth + ":";
        allSavedKeys.RemoveWhere(k => k.StartsWith(prefix, System.StringComparison.Ordinal));
    }

    public bool IsExplored(DungeonModule module, int depth, IReadOnlyList<DungeonModule> modules)
    {
        if (module == null || modules == null)
            return false;

        int index = IndexOfModule(modules, module);
        if (index < 0)
            return false;

        return exploredKeys.Contains(DungeonModuleKey.Format(depth, index));
    }

    public bool TryRevealAt(Vector3 worldPosition, int depth, IReadOnlyList<DungeonModule> modules)
    {
        if (modules == null || modules.Count == 0)
            return false;

        bool anyNew = false;
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible() || IsExplored(module, depth, modules))
                continue;

            if (!module.ContainsWorldPositionXZ(worldPosition))
                continue;

            MarkExplored(depth, i);
            anyNew = true;
        }

        return anyNew;
    }

    void MarkExplored(int depth, int moduleIndex)
    {
        string key = DungeonModuleKey.Format(depth, moduleIndex);
        if (!exploredKeys.Add(key))
            return;

        allSavedKeys.Add(key);
        changeToken++;
        RoomNewlyExplored?.Invoke(depth, moduleIndex);
    }

    public event System.Action<int, int> RoomNewlyExplored;

    static int IndexOfModule(IReadOnlyList<DungeonModule> modules, DungeonModule module)
    {
        for (int i = 0; i < modules.Count; i++)
        {
            if (modules[i] == module)
                return i;
        }

        return -1;
    }
}
