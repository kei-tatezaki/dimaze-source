using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 状態異常 1 種類分の DoT パラメータ。レベルごとに持続時間と MaxHP 割合を設定する。
/// </summary>
[CreateAssetMenu(fileName = "PlayerStatusAilment", menuName = "Combat/Player Status Ailment")]
public class PlayerStatusAilmentDefinition : ScriptableObject
{
    [SerializeField] PlayerStatusAilmentKind kind = PlayerStatusAilmentKind.Burn;
    [SerializeField] string displayName = "Burn";
    [SerializeField] bool bypassDefense = true;

    [Tooltip("継続ダメージで飛び出す数字を出さない。既定は ON。\n\n"
        + "敵を殴ったときの数字と同じ見た目で毎秒出ると、"
        + "『与えた』のか『食らった』のか読み分けられなくなる。"
        + "継続ダメージ量は HP バーの削れ跡と HUD アイコンの脈で伝える。")]
    [SerializeField] bool suppressFloatingNumbers = true;
    [SerializeField] List<PlayerStatusAilmentLevelSpec> levels = new()
    {
        new PlayerStatusAilmentLevelSpec
        {
            level = 1,
            durationSeconds = 5f,
            maxHpPercentPerTick = 1f,
            tickIntervalSeconds = 1f,
        },
        new PlayerStatusAilmentLevelSpec
        {
            level = 2,
            durationSeconds = 7f,
            maxHpPercentPerTick = 2f,
            tickIntervalSeconds = 1f,
        },
        new PlayerStatusAilmentLevelSpec
        {
            level = 3,
            durationSeconds = 10f,
            maxHpPercentPerTick = 3f,
            tickIntervalSeconds = 0.8f,
        },
    };

    public PlayerStatusAilmentKind Kind => kind;
    public string DisplayName => displayName;
    public bool BypassDefense => bypassDefense;
    public bool SuppressFloatingNumbers => suppressFloatingNumbers;
    public IReadOnlyList<PlayerStatusAilmentLevelSpec> Levels => levels;

    public bool TryResolveLevel(int requestedLevel, out PlayerStatusAilmentLevelSpec spec)
    {
        spec = default;
        if (levels == null || levels.Count == 0)
            return false;

        int clamped = Mathf.Max(1, requestedLevel);
        PlayerStatusAilmentLevelSpec? best = null;
        for (int i = 0; i < levels.Count; i++)
        {
            PlayerStatusAilmentLevelSpec candidate = levels[i];
            if (candidate.level <= clamped)
            {
                if (best == null || candidate.level >= best.Value.level)
                    best = candidate;
            }
        }

        if (best == null)
        {
            spec = levels[0];
            return spec.durationSeconds > 0f && spec.maxHpPercentPerTick > 0f;
        }

        spec = best.Value;
        return spec.durationSeconds > 0f && spec.maxHpPercentPerTick > 0f;
    }

    public int MaxLevel
    {
        get
        {
            int max = 1;
            if (levels == null)
                return max;

            for (int i = 0; i < levels.Count; i++)
                max = Mathf.Max(max, levels[i].level);

            return max;
        }
    }
}
