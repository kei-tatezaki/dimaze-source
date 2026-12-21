using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 手で作った部屋の出入口を、新しい形（開口 8m・折れ曲がりトンネル・霧の幕・塞ぐ板つき）に作り替える（2026-11-09）。
    ///
    /// 部屋ごとに部品の作りが違うので、名前ではなく位置で扱う:
    ///   1. ソケットの向きから辺を決め、部屋の床の端（壁の線）を測る
    ///   2. 壁の線より外（古いトンネル）と、壁の線の上で出入口 10m にかかる物（壁の板・アーチ・松明）を消す
    ///   3. 残った壁と開口のあいだを、隣の壁の材質の柱で埋め、開口の上に鴨居を渡す
    ///   4. PlainRoomVariantBuilder.BuildTunnel で新しいトンネルを付ける（既存のソケットを動かして使う）
    /// keep に名前を渡した物の下は消さない（最初の部屋のレバーで開く門など）。
    /// </summary>
    public static class WideDoorwayRetrofit
    {
        public static string Retrofit(string prefabPath, string[] keep = null, bool header = true)
        {
            var kit = AssetDatabase.LoadAssetAtPath<GameObject>(PlainRoomVariantBuilder.SourcePrefabPath);
            if (kit == null) return "kit missing";
            PlainRoomVariantBuilder.EnsureMistMaterial();
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var log = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": ");
            try
            {
                if (root.GetComponentsInChildren<DungeonDoorway>(true).Length > 0)
                    return log + "already";
                var ctx = new PlainRoomVariantBuilder.BuildContext(kit.transform, root.transform);
                var sockets = new List<DungeonSocket>();
                foreach (var s in root.GetComponentsInChildren<DungeonSocket>(true))
                    if (s.GetType() == typeof(DungeonSocket)) sockets.Add(s);

                foreach (var s in sockets)
                {
                    Vector3 lp = root.transform.InverseTransformPoint(s.transform.position);
                    Vector3 f = root.transform.InverseTransformDirection(s.transform.forward);
                    float theta = Mathf.Round(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg / 90f) * 90f;
                    Quaternion inv = Quaternion.Euler(0f, -theta, 0f);
                    Vector3 q = inv * lp;
                    float c = Mathf.Round(q.x);
                    float nS = q.z;

                    // 壁の線: 出入口から横に離れた床の、外向きの端
                    float hn = float.NegativeInfinity;
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        string nm = r.name.ToLowerInvariant();
                        if (!nm.Contains("floor") || nm.Contains("corr") || nm.Contains("tunnel")) continue;
                        Rect2 b = Frame(root.transform, r.bounds, inv);
                        // 出入口の正面（古いトンネルの床がある所）は数えず、横に離れた床で測る
                        if (Mathf.Abs(b.tCenter - c) < 3.5f) continue;
                        if (b.nMax > nS + 0.5f) continue;
                        hn = Mathf.Max(hn, b.nMax);
                    }
                    if (float.IsInfinity(hn)) { log.Append($"[{s.name}: floor?] "); continue; }
                    hn = Mathf.Round(hn * 2f) * 0.5f;

                    // 壁の高さ
                    float H = 0f; Material wallMat = null; float bestD = 99f;
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Rect2 b = Frame(root.transform, r.bounds, inv);
                        if (b.nCenter < hn - 1.2f || b.nCenter > hn + 0.4f) continue;
                        if (b.yMin > 0.3f || b.ySize < 2.5f) continue;
                        float d = Mathf.Abs(b.tCenter - c);
                        if (d < 5.5f || d > 12f) continue;
                        H = Mathf.Max(H, b.yMax);
                        if (d < bestD) { bestD = d; wallMat = r.sharedMaterial; }
                    }
                    if (H < 2f) H = 6f;

                    // 消す
                    var kill = new List<GameObject>();
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    {
                        if (t == root.transform || t == s.transform || s.transform.IsChildOf(t)) continue;
                        if (Kept(t, keep)) continue;
                        if (t.GetComponent<DungeonSocket>() != null) continue;
                        var rend = t.GetComponent<Renderer>();
                        var col = t.GetComponent<Collider>();
                        bool point = t.GetComponent<Light>() != null || t.name.StartsWith("Torch") || t.GetComponent<DungeonWatcherPerch>() != null;
                        Vector3 cw;
                        if (rend != null) cw = rend.bounds.center;
                        else if (col != null) cw = col.bounds.center;
                        else if (point) cw = t.position;
                        else continue;
                        Vector3 cq = inv * root.transform.InverseTransformPoint(cw);
                        float dt = Mathf.Abs(cq.x - c);
                        bool outside = cq.z > hn + 0.3f && dt < 7.5f;
                        bool band = cq.z >= hn - 1.0f && cq.z <= hn + 0.3f && dt < (point ? 6f : 4.99f);
                        if (outside || band) kill.Add(t.gameObject);
                    }
                    int killed = 0;
                    foreach (var g in kill) if (g != null) { Object.DestroyImmediate(g); killed++; }

                    // 残った壁の端
                    float lEdge = c - 5f, rEdge = c + 5f;
                    float bestL = float.NegativeInfinity, bestR = float.PositiveInfinity;
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Rect2 b = Frame(root.transform, r.bounds, inv);
                        if (b.nCenter < hn - 1.0f || b.nCenter > hn + 0.3f || b.yMin > 0.3f || b.ySize < 2.5f) continue;
                        if (b.tCenter < c && b.tMax <= c - 3.9f) bestL = Mathf.Max(bestL, b.tMax);
                        if (b.tCenter > c && b.tMin >= c + 3.9f) bestR = Mathf.Min(bestR, b.tMin);
                    }
                    if (!float.IsInfinity(bestL) && bestL > c - 9f) lEdge = Mathf.Min(bestL, c - 4f);
                    if (!float.IsInfinity(bestR) && bestR < c + 9f) rEdge = Mathf.Max(bestR, c + 4f);

                    string tag = SideName(theta) + "W";
                    float openH = Mathf.Min(PlainRoomVariantBuilder.OpenHeight, H);
                    var dw = PlainRoomVariantBuilder.BuildTunnel(ctx, tag, theta, c, hn, openH, s.transform);
                    Quaternion rotS = Quaternion.Euler(0f, theta, 0f);
                    if (c - 4f - lEdge > 0.05f) Box(root.transform, $"Jamb_{tag}_L", rotS, (lEdge + c - 4f) * 0.5f, hn - 0.25f, c - 4f - lEdge + 0.1f, 0f, H, wallMat);
                    if (rEdge - (c + 4f) > 0.05f) Box(root.transform, $"Jamb_{tag}_R", rotS, (rEdge + c + 4f) * 0.5f, hn - 0.25f, rEdge - c - 4f + 0.1f, 0f, H, wallMat);
                    if (header && H - openH > 0.05f)
                        dw.openingParts.Add(Box(root.transform, $"Header_{tag}", rotS, c, hn - 0.25f, 8.2f, openH, H, wallMat));
                    PlainRoomVariantBuilder.AddFills(ctx, dw, tag, theta, c, hn - 0.25f, H / 4f);
                    log.Append($"[{s.name} θ{theta} c{c} hn{hn} H{H} killed{killed} edges {lEdge}..{rEdge}] ");
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                return log.ToString();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// つなぎ足し（洞窟の部屋など、壁が 1 つのメッシュで穴を広げられない部屋）。
        /// 元のトンネル（幅 4m）の先＝今のソケットの所に、幅 4m → 8m の口を作って新しいトンネルを付ける。
        /// </summary>
        public static string RetrofitAdapter(string prefabPath, float oldTunnelWidth, float oldTunnelHeight)
        {
            var kit = AssetDatabase.LoadAssetAtPath<GameObject>(PlainRoomVariantBuilder.SourcePrefabPath);
            PlainRoomVariantBuilder.EnsureMistMaterial();
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var log = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + " adapter: ");
            try
            {
                if (root.GetComponentsInChildren<DungeonDoorway>(true).Length > 0) return log + "already";
                var ctx = new PlainRoomVariantBuilder.BuildContext(kit.transform, root.transform);
                foreach (var s in root.GetComponentsInChildren<DungeonSocket>(true))
                {
                    if (s.GetType() != typeof(DungeonSocket)) continue;
                    Vector3 lp = root.transform.InverseTransformPoint(s.transform.position);
                    Vector3 f = root.transform.InverseTransformDirection(s.transform.forward);
                    float theta = Mathf.Round(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg / 90f) * 90f;
                    Quaternion inv = Quaternion.Euler(0f, -theta, 0f);
                    Vector3 q = inv * lp;
                    float c = q.x, hn = q.z;
                    Vector3 oldLocal = s.transform.localPosition;
                    // 元のトンネルの材質
                    Material mat = null; float best = 99f;
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        float d = Vector3.Distance(root.transform.InverseTransformPoint(r.bounds.center), lp);
                        if (d < best && r.name.StartsWith("Tunnel")) { best = d; mat = r.sharedMaterial; }
                    }
                    string tag = SideName(theta) + "A";
                    float h = PlainRoomVariantBuilder.OpenHeight;
                    var dw = PlainRoomVariantBuilder.BuildTunnel(ctx, tag, theta, c, hn, h, s.transform);
                    dw.legacyClose = true;
                    dw.legacySocketLocal = oldLocal;
                    Quaternion rotS = Quaternion.Euler(0f, theta, 0f);
                    float ow = oldTunnelWidth * 0.5f;
                    dw.openingParts.Add(Box(root.transform, $"AdapterJamb_{tag}_L", rotS, c - (4.2f + ow) * 0.5f, hn - 0.25f, 4.2f - ow, 0f, h, mat));
                    dw.openingParts.Add(Box(root.transform, $"AdapterJamb_{tag}_R", rotS, c + (4.2f + ow) * 0.5f, hn - 0.25f, 4.2f - ow, 0f, h, mat));
                    dw.openingParts.Add(Box(root.transform, $"AdapterHeader_{tag}", rotS, c, hn - 0.25f, oldTunnelWidth + 0.2f, oldTunnelHeight, h, mat));
                    log.Append($"[{s.name} θ{theta} c{c} hn{hn}] ");
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                return log.ToString();
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static bool Kept(Transform t, string[] keep)
        {
            if (keep == null) return false;
            for (var p = t; p != null; p = p.parent)
                foreach (var k in keep) if (p.name == k) return true;
            return false;
        }

        static string SideName(float theta)
        {
            int i = ((Mathf.RoundToInt(theta / 90f) % 4) + 4) % 4;
            return new[] { "N", "E", "S", "W" }[i];
        }

        static GameObject Box(Transform root, string name, Quaternion rotS, float t, float n, float width, float y0, float y1, Material mat)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.SetParent(root, false);
            g.transform.localPosition = rotS * new Vector3(t, (y0 + y1) * 0.5f, n);
            g.transform.localRotation = rotS;
            g.transform.localScale = new Vector3(width, y1 - y0, 0.5f);
            if (mat != null) g.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return g;
        }

        struct Rect2 { public float tMin, tMax, nMin, nMax, yMin, yMax; public float tCenter => (tMin + tMax) * 0.5f; public float nCenter => (nMin + nMax) * 0.5f; public float ySize => yMax - yMin; }

        static Rect2 Frame(Transform root, Bounds wb, Quaternion inv)
        {
            var r = new Rect2 { tMin = 1e9f, tMax = -1e9f, nMin = 1e9f, nMax = -1e9f, yMin = 1e9f, yMax = -1e9f };
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 q = inv * root.InverseTransformPoint(p);
                r.tMin = Mathf.Min(r.tMin, q.x); r.tMax = Mathf.Max(r.tMax, q.x);
                r.nMin = Mathf.Min(r.nMin, q.z); r.nMax = Mathf.Max(r.nMax, q.z);
                r.yMin = Mathf.Min(r.yMin, q.y); r.yMax = Mathf.Max(r.yMax, q.y);
            }
            return r;
        }
    }
}
