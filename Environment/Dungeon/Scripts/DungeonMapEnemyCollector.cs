using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// ミニマップに表示する生存中の敵位置を収集する。
/// </summary>
public static class DungeonMapEnemyCollector
{
    static EnemyCombatVitality[] s_enemies;
    static float s_enemiesAt = -999f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_enemies = null;
        s_enemiesAt = -999f;
    }

    public static void Collect(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration,
        List<Vector3> outPositions)
    {
        outPositions.Clear();

        // 敵の一覧は 0.5 秒ごとに取り直す（毎フレームの FindObjectsByType は重い）。位置は毎フレーム今の値を読む
        float now = Time.unscaledTime;
        if (s_enemies == null || now - s_enemiesAt > 0.5f || now < s_enemiesAt)
        {
            s_enemies = Object.FindObjectsByType<EnemyCombatVitality>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            s_enemiesAt = now;
        }
        EnemyCombatVitality[] enemies = s_enemies;
        for (int i = 0; i < enemies.Length; i++)
        {
            EnemyCombatVitality enemy = enemies[i];
            if (enemy == null || !enemy.isActiveAndEnabled || !enemy.gameObject.activeInHierarchy)
                continue;
            if (enemy.IsDead)
                continue;

            Vector3 position = enemy.transform.position;
            position.y = 0f;

            if (!ShouldShowOnMap(position, modules, depth, exploration))
                continue;

            outPositions.Add(position);
        }
    }

    static bool ShouldShowOnMap(
        Vector3 worldPosition,
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration)
    {
        if (exploration == null)
            return true;

        if (modules == null || modules.Count == 0)
            return false;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.ContainsWorldPositionXZ(worldPosition))
                continue;

            return exploration.IsExplored(module, depth, modules);
        }

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || module.kind != ModuleKind.Start)
                continue;

            if (exploration.IsExplored(module, depth, modules))
                return true;
        }

        return false;
    }
}
