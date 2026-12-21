using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// アイテムボックス等で割り振れるステータス定義一覧。Inspector で行を足せばいつでも stat を追加できる。
/// </summary>
[CreateAssetMenu(fileName = "PlayerStatCatalog", menuName = "Combat/Player Stat Catalog")]
public class PlayerStatCatalog : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        [Tooltip("内部 ID（例: power, speed, defense）。英小文字推奨。")]
        public string statId = "power";

        [Tooltip("UI 表示名")]
        public string displayName = "Power";

        public PlayerStatApplyTarget applyTarget = PlayerStatApplyTarget.Attack;

        [Tooltip("1 ポイントあたりのボーナス量")]
        public float bonusPerPoint = 1f;

        [Tooltip("Stamina 用: 1 ポイントあたりの回復速度ボーナス（/秒）。0 なら未使用。")]
        public float secondaryBonusPerPoint;

        [Min(0)]
        [Tooltip("このステータスに振れる最大ポイント（0=無制限）")]
        public int maxAllocatedPoints;
    }

    [SerializeField] List<Entry> entries = new()
    {
        new Entry { statId = "power", displayName = "Power", applyTarget = PlayerStatApplyTarget.Attack, bonusPerPoint = 1f },
        new Entry { statId = "speed", displayName = "Speed", applyTarget = PlayerStatApplyTarget.MoveSpeed, bonusPerPoint = 0.15f },
        new Entry { statId = "stamina", displayName = "Stamina", applyTarget = PlayerStatApplyTarget.Stamina, bonusPerPoint = 5f, secondaryBonusPerPoint = 0.2f },
    };

    public IReadOnlyList<Entry> Entries => entries;

    public Entry Find(string statId)
    {
        if (string.IsNullOrEmpty(statId) || entries == null)
            return null;

        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (e != null && string.Equals(e.statId, statId, StringComparison.OrdinalIgnoreCase))
                return e;
        }

        return null;
    }
}
