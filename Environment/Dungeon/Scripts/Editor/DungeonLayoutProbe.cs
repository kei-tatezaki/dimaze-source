// 自動生成レイアウトの計測用（Editor専用）。生成結果をグラフ化して
// 部屋数 / 接続数 / 閉路数 / ゴール手前がループ上か を数える。
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using DungeonGen;

public static class DungeonLayoutProbe
{
    static FieldInfo F(string n) => typeof(ModularDungeonGenerator)
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);

    public class Stats
    {
        public int modules, edges, cycles, approach;
        public bool goalOnLoop;
    }

    public static string Run(string profilePath, int seedFrom, int seedCount,
                             int roomCountOverride, int linearGrowthOverride, int generateLoopsOverride)
    {
        var profile = AssetDatabase.LoadAssetAtPath<DungeonLayerProfile>(profilePath);
        if (profile == null) return "profile not found: " + profilePath;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== " + System.IO.Path.GetFileNameWithoutExtension(profilePath)
            + " room=" + roomCountOverride + " linear=" + linearGrowthOverride + " loops=" + generateLoopsOverride);
        sb.AppendLine("seed | mod | edge | cycle | approach | ゴール手前がループ上");

        int okCount = 0, multi = 0, sumCycle = 0;
        for (int s = seedFrom; s < seedFrom + seedCount; s++)
        {
            var host = new GameObject("__probe");
            var gen = host.AddComponent<ModularDungeonGenerator>();
            gen.ApplyProfile(profile);
            gen.randomizeSeed = false;
            gen.seed = s;
            if (roomCountOverride > 0) F("roomCount").SetValue(gen, roomCountOverride);
            if (linearGrowthOverride >= 0) F("linearGrowth").SetValue(gen, linearGrowthOverride == 1);
            if (generateLoopsOverride >= 0) F("generateLoops").SetValue(gen, generateLoopsOverride == 1);

            bool ok = gen.GenerateFirstLayer(host.transform, Vector3.zero, s, 12);
            if (ok)
            {
                Stats st = Measure(gen);
                sb.AppendLine(s + " | " + st.modules + " | " + st.edges + " | " + st.cycles
                    + " | " + st.approach + " | " + (st.goalOnLoop ? "○" : "×"));
                okCount++; sumCycle += st.cycles;
                if (st.goalOnLoop) multi++;
            }
            else sb.AppendLine(s + " | 生成失敗");

            gen.ClearOutput();
            Object.DestroyImmediate(host);
        }

        sb.AppendLine("--- 成功 " + okCount + "/" + seedCount
            + " / 平均閉路 " + (okCount > 0 ? (sumCycle / (float)okCount).ToString("F2") : "-")
            + " / ゴール手前がループ上 " + multi + "/" + okCount);
        return sb.ToString();
    }

    /// <summary>層1を作ってから、その階段を起点に層2を作る（本番の2層目以降と同じ経路）。</summary>
    public static string RunFromStair(string profile1Path, string profile2Path, int seedFrom, int seedCount)
    {
        var p1 = AssetDatabase.LoadAssetAtPath<DungeonLayerProfile>(profile1Path);
        var p2 = AssetDatabase.LoadAssetAtPath<DungeonLayerProfile>(profile2Path);
        if (p1 == null || p2 == null) return "profile not found";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== FromStair " + System.IO.Path.GetFileNameWithoutExtension(profile1Path)
            + " -> " + System.IO.Path.GetFileNameWithoutExtension(profile2Path));
        sb.AppendLine("seed | mod | edge | cycle | approach | ゴール手前がループ上");

        int okCount = 0, multi = 0, sumCycle = 0;
        for (int s = seedFrom; s < seedFrom + seedCount; s++)
        {
            var host1 = new GameObject("__probeL1");
            var g1 = host1.AddComponent<ModularDungeonGenerator>();
            g1.ApplyProfile(p1);
            g1.randomizeSeed = false; g1.seed = s;
            bool ok1 = g1.GenerateFirstLayer(host1.transform, Vector3.zero, s, 12);

            if (!ok1) { sb.AppendLine(s + " | 層1が生成失敗"); g1.ClearOutput(); Object.DestroyImmediate(host1); continue; }

            var placed1 = (List<DungeonModule>)F("_placed").GetValue(g1);
            DungeonModule stair = null;
            for (int i = 0; i < placed1.Count; i++)
                if (placed1[i] != null && placed1[i].kind == ModuleKind.Stair) { stair = placed1[i]; break; }

            if (stair == null) { sb.AppendLine(s + " | 層1に階段なし"); g1.ClearOutput(); Object.DestroyImmediate(host1); continue; }

            var host2 = new GameObject("__probeL2");
            host2.transform.position = new Vector3(0f, -30f, 0f);
            var g2 = host2.AddComponent<ModularDungeonGenerator>();
            g2.ApplyProfile(p2);
            g2.randomizeSeed = false; g2.seed = s;
            bool ok2 = g2.GenerateFromStair(host2.transform, stair, placed1, s, 12);

            if (ok2)
            {
                Stats st = Measure(g2);
                sb.AppendLine(s + " | " + st.modules + " | " + st.edges + " | " + st.cycles
                    + " | " + st.approach + " | " + (st.goalOnLoop ? "○" : "×"));
                okCount++; sumCycle += st.cycles;
                if (st.goalOnLoop) multi++;
            }
            else sb.AppendLine(s + " | 層2が生成失敗");

            g2.ClearOutput();
            g1.ClearOutput();
            Object.DestroyImmediate(host2);
            Object.DestroyImmediate(host1);
        }

        sb.AppendLine("--- 成功 " + okCount + "/" + seedCount
            + " / 平均閉路 " + (okCount > 0 ? (sumCycle / (float)okCount).ToString("F2") : "-")
            + " / ゴール手前がループ上 " + multi + "/" + okCount);
        return sb.ToString();
    }

    static Stats Measure(ModularDungeonGenerator gen)
    {
        var st = new Stats();
        var placed = (List<DungeonModule>)F("_placed").GetValue(gen);
        var ca = (List<DungeonSocket>)F("_connectedSocketA").GetValue(gen);
        var cb = (List<DungeonSocket>)F("_connectedSocketB").GetValue(gen);

        var index = new Dictionary<DungeonModule, int>();
        for (int i = 0; i < placed.Count; i++) if (placed[i] != null) index[placed[i]] = i;

        var edges = new List<int[]>();
        var seen = new HashSet<long>();
        for (int i = 0; i < ca.Count && i < cb.Count; i++)
        {
            if (ca[i] == null || cb[i] == null) continue;
            var ma = ca[i].GetComponentInParent<DungeonModule>();
            var mb = cb[i].GetComponentInParent<DungeonModule>();
            if (ma == null || mb == null || ma == mb) continue;
            int ia, ib;
            if (!index.TryGetValue(ma, out ia) || !index.TryGetValue(mb, out ib)) continue;
            long key = (long)Mathf.Min(ia, ib) * 100000 + Mathf.Max(ia, ib);
            if (!seen.Add(key)) continue;
            edges.Add(new int[] { ia, ib });
        }

        int n = placed.Count;
        int startIdx = -1, goalIdx = -1;
        for (int i = 0; i < placed.Count; i++)
        {
            if (placed[i] == null) continue;
            if (placed[i].kind == ModuleKind.Start && startIdx < 0) startIdx = i;
            if (placed[i].kind == ModuleKind.Stair && goalIdx < 0) goalIdx = i;
        }

        st.modules = n;
        st.edges = edges.Count;
        st.cycles = edges.Count - n + Components(n, edges);

        for (int gi = 0; gi < edges.Count; gi++)
        {
            int gnb = -1;
            if (edges[gi][0] == goalIdx) gnb = edges[gi][1];
            else if (edges[gi][1] == goalIdx) gnb = edges[gi][0];
            if (gnb < 0) continue;

            for (int k = 0; k < edges.Count; k++)
            {
                int other = -1;
                if (edges[k][0] == gnb) other = edges[k][1];
                else if (edges[k][1] == gnb) other = edges[k][0];
                if (other < 0 || other == goalIdx) continue;
                if (MaxEdgeDisjointPaths(n, edges, gnb, other) >= 2) st.goalOnLoop = true;
            }

            for (int si = 0; si < edges.Count; si++)
            {
                int snb = -1;
                if (edges[si][0] == startIdx) snb = edges[si][1];
                else if (edges[si][1] == startIdx) snb = edges[si][0];
                if (snb < 0 || snb == gnb) continue;
                st.approach = Mathf.Max(st.approach, MaxEdgeDisjointPaths(n, edges, snb, gnb));
            }
        }

        return st;
    }

    static int Components(int n, List<int[]> edges)
    {
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        for (int i = 0; i < edges.Count; i++)
        {
            int a = Find(parent, edges[i][0]);
            int b = Find(parent, edges[i][1]);
            if (a != b) parent[b] = a;
        }
        var roots = new HashSet<int>();
        for (int i = 0; i < n; i++) roots.Add(Find(parent, i));
        return roots.Count;
    }

    static int Find(int[] p, int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }

    static int MaxEdgeDisjointPaths(int n, List<int[]> edges, int s, int t)
    {
        if (s == t || s < 0 || t < 0) return 0;
        var cap = new int[n, n];
        for (int i = 0; i < edges.Count; i++) { cap[edges[i][0], edges[i][1]] = 1; cap[edges[i][1], edges[i][0]] = 1; }
        int flow = 0;
        for (int iter = 0; iter < 32; iter++)
        {
            var prev = new int[n];
            for (int i = 0; i < n; i++) prev[i] = -1;
            prev[s] = s;
            var q = new Queue<int>();
            q.Enqueue(s);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                for (int v = 0; v < n; v++)
                    if (prev[v] < 0 && cap[u, v] > 0) { prev[v] = u; q.Enqueue(v); }
            }
            if (prev[t] < 0) break;
            int cur = t;
            while (cur != s) { int p = prev[cur]; cap[p, cur]--; cap[cur, p]++; cur = p; }
            flow++;
        }
        return flow;
    }
}
