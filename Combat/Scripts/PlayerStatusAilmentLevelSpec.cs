using System;
using UnityEngine;

[Serializable]
public struct PlayerStatusAilmentLevelSpec
{
    [Min(1)] public int level;
    [Min(0.1f)] public float durationSeconds;
    [Tooltip("1 tick あたり MaxHP に対するダメージ割合（%）。")]
    [Min(0f)] public float maxHpPercentPerTick;
    [Min(0.05f)] public float tickIntervalSeconds;
}
