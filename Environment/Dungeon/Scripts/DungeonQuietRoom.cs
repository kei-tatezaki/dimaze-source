using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 敵を出さない静かな部屋の目印（2026-11-09 登攀者の礼拝堂）。
    /// DungeonEnemySpawnPlanner.ShouldSkipModule がこれを見て、この部屋を敵の配置から外す。
    /// </summary>
    public sealed class DungeonQuietRoom : MonoBehaviour
    {
    }
}
