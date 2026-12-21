using System.Collections.Generic;
using UnityEngine;

/// <summary>設備の一覧（Resources/Sanctum/Stations/ を全部読む）。設備を足すときはアセットを置くだけ。</summary>
public static class SanctumCatalog
{
    static List<SanctumStationDefinition> s_all;

    public static IReadOnlyList<SanctumStationDefinition> All
    {
        get
        {
            if (s_all == null)
            {
                s_all = new List<SanctumStationDefinition>(Resources.LoadAll<SanctumStationDefinition>("Sanctum/Stations"));
                s_all.Sort((a, b) => a.sortOrder != b.sortOrder ? a.sortOrder.CompareTo(b.sortOrder) : string.CompareOrdinal(a.stationId, b.stationId));
                var seen = new HashSet<string>();
                foreach (var d in s_all)
                    if (!seen.Add(d.stationId))
                        Debug.LogError($"[SanctumCatalog] 設備の ID が重なっている: {d.stationId}（{d.name}）");
            }
            return s_all;
        }
    }

    public static SanctumStationDefinition Find(string stationId)
    {
        foreach (var d in All) if (d.stationId == stationId) return d;
        return null;
    }

    public static SanctumStationDefinition FindByPlot(string plotId)
    {
        foreach (var d in All) if (d.plotId == plotId) return d;
        return null;
    }

    public static void Reload() { s_all = null; SanctumEffects.MarkDirty(); }
}

/// <summary>
/// 今の聖域で効いている効果の合計。ゲーム側はここに聞くだけ（例: 体力の最大 = 基本 + SanctumEffects.Get("hp_max")）。
/// 段階 1〜今の段階までの効果を足し上げる。
/// </summary>
public static class SanctumEffects
{
    static Dictionary<string, float> s_totals;

    static SanctumEffects()
    {
        SanctumProgressStore.LevelChanged += (_, __) => MarkDirty();
    }

    public static void MarkDirty() => s_totals = null;

    public static float Get(string statId)
    {
        if (s_totals == null) Rebuild();
        return s_totals.TryGetValue(statId, out float v) ? v : 0f;
    }

    public static int GetInt(string statId) => Mathf.RoundToInt(Get(statId));
    public static bool Has(string statId) => Get(statId) > 0.0001f;

    static void Rebuild()
    {
        // Load 中の MarkDirty で s_totals が null になっても壊れないよう、ローカルで集めてから入れる
        var totals = new Dictionary<string, float>();
        foreach (var d in SanctumCatalog.All)
        {
            int level = Mathf.Min(SanctumProgressStore.GetLevel(d.stationId), d.MaxLevel);
            for (int i = 1; i <= level; i++)
            {
                var st = d.stages[i];
                if (st == null || st.effects == null) continue;
                foreach (var e in st.effects)
                {
                    if (e == null || string.IsNullOrEmpty(e.statId)) continue;
                    totals.TryGetValue(e.statId, out float cur);
                    totals[e.statId] = cur + e.amount;
                }
            }
        }
        s_totals = totals;
    }
}
