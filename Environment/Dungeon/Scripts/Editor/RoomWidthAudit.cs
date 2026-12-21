using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の中の通り道の幅を測る（2026-11-10 本人「部屋の中の通路は最低でもごろつきが二体スポーンできる広さが必要」）。
    /// 部屋の prefab を別のシーンに出し、0.5m おきの床の点で「どれだけ太い柱（カプセル）が立てられるか」を測る。
    /// 通り道の真ん中（両側より太い点）で、太さ×2 が基準（4.4m）より細い所を「狭い」とする。
    /// トンネル（出入口の外）は数えない。上から見た色の地図も書き出す（赤: 2m 未満・橙: 4.4m 未満・緑: 広い）。
    /// </summary>
    public static class RoomWidthAudit
    {
        public const float NeedWidth = 4.4f;   // ゴロツキ（体の幅 1.4m・動くのに 1.9m）2 体
        const float Cell = 0.5f;
        public static bool MainFloorOnly = true;

        public struct Narrow { public Vector3 pos; public float width; }

        public static string Run(string prefabPath, string pngPath, List<Narrow> outNarrow = null)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (pf == null) return "missing " + prefabPath;
            var scene = EditorSceneManager.NewPreviewScene();
            var go = (GameObject)Object.Instantiate(pf);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var ps = scene.GetPhysicsScene();
            try
            {
                var narrow = Measure(go, ps, pngPath);
                if (outNarrow != null) outNarrow.AddRange(narrow);
                narrow.Sort((a, b) => a.width.CompareTo(b.width));
                var sb = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": 狭い所 " + narrow.Count + " か所");
                for (int i = 0; i < narrow.Count && i < 6; i++) sb.Append(" [" + narrow[i].width.ToString("F1") + "m @" + narrow[i].pos.ToString("F0") + "]");
                return sb.ToString();
            }
            finally
            {
                Object.DestroyImmediate(go);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }


        /// <summary>部屋（ルート go、物理シーン ps）の狭い所を測る。pngPath があれば地図も書く。</summary>
        public static List<Narrow> Measure(GameObject go, PhysicsScene ps, string pngPath)
        {
                Physics.SyncTransforms();
                // トンネルの範囲（数えない）
                var tunnels = new List<Bounds>();
                foreach (var dw in go.GetComponentsInChildren<DungeonDoorway>(true))
                    foreach (var t in dw.tunnelParts)
                        if (t != null) foreach (var r in t.GetComponentsInChildren<Renderer>(true)) { var b = r.bounds; b.Expand(new Vector3(0.3f, 2f, 0.3f)); tunnels.Add(b); }
                Bounds all = new Bounds(go.transform.position, Vector3.zero); bool first = true;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                    if (first) { all = r.bounds; first = false; } else all.Encapsulate(r.bounds);
                }
                int nx = Mathf.CeilToInt(all.size.x / Cell), nz = Mathf.CeilToInt(all.size.z / Cell);
                // 各セルの一番上の歩ける床だけ（多層は上から見えるもの）
                var floorY = new float[nx, nz]; var rad = new float[nx, nz]; var ok = new bool[nx, nz];
                var buf = new Collider[8];
                for (int ix = 0; ix < nx; ix++)
                    for (int iz = 0; iz < nz; iz++)
                    {
                        Vector3 o = new Vector3(all.min.x + (ix + 0.5f) * Cell, all.max.y + 1f, all.min.z + (iz + 0.5f) * Cell);
                        float yTop = o.y; bool found = false; Vector3 p = o;
                        for (int guard = 0; guard < 8 && !found; guard++)
                        {
                            if (!ps.Raycast(new Vector3(o.x, yTop, o.z), Vector3.down, out RaycastHit h, yTop - all.min.y + 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) break;
                            // 頭上 2.2m が空いている平らな床
                            string hn = h.collider.name.ToLowerInvariant();
                            bool roof = hn.Contains("ceil") || hn.Contains("roof") || hn.Contains("beam") || hn.Contains("header");
                            if (!roof && h.normal.y > 0.97f && !ps.Raycast(h.point + Vector3.up * 0.05f, Vector3.up, 2.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                            { p = h.point; found = true; }
                            else yTop = h.point.y - 0.05f;
                        }
                        if (!found) continue;
                        bool inTunnel = false;
                        foreach (var tb in tunnels) if (tb.Contains(p + Vector3.up * 0.5f)) { inTunnel = true; break; }
                        if (inTunnel) continue;
                        ok[ix, iz] = true; floorY[ix, iz] = p.y;
                        // 幅 = 4 つの向き（0/45/90/135°）で「前の壁まで＋後ろの壁まで」の一番短いもの。
                        // ただし通り道として数えるのは、その直角の向きが前後とも 2m 以上開いている所だけ（壁のくぼみ・角は数えない）
                        float best = 99f;
                        foreach (float hgt in new[] { 1.0f, 1.8f })
                        {
                            var f1s = new float[4]; var f2s = new float[4];
                            for (int a4 = 0; a4 < 4; a4++)
                            {
                                Vector3 d = Quaternion.Euler(0f, a4 * 45f, 0f) * Vector3.forward;
                                Vector3 c0 = p + Vector3.up * hgt;
                                f1s[a4] = ps.Raycast(c0, d, out RaycastHit h1, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? h1.distance : 12f;
                                f2s[a4] = ps.Raycast(c0, -d, out RaycastHit h2, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? h2.distance : 12f;
                            }
                            for (int a4 = 0; a4 < 4; a4++)
                            {
                                int pp = (a4 + 2) % 4;
                                if (f1s[pp] < 2f || f2s[pp] < 2f) continue;
                                best = Mathf.Min(best, f1s[a4] + f2s[a4]);
                            }
                        }
                        best *= 0.5f;
                        rad[ix, iz] = best;
                    }
                // 狭い通り道（通り道の真ん中の点）
                var narrow = new List<Narrow>();
                int ridgeNarrow = 0;
                for (int ix = 1; ix < nx - 1; ix++)
                    for (int iz = 1; iz < nz - 1; iz++)
                    {
                        if (!ok[ix, iz]) continue;
                        float r = rad[ix, iz];
                        if (r * 2f < 1.2f || r * 2f >= NeedWidth) continue;
                        // 敵が出るのは主な床（出入口の高さ ±1.2m）だけ。段・棚・穴の底は登る・落ちる場所なので数えない
                        if (MainFloorOnly && Mathf.Abs(floorY[ix, iz] - go.transform.position.y) > 1.2f) continue;
                        // 壁から 0.6m 以内（主人公が立てない所）は数えない
                        {
                            Vector3 cp = new Vector3(all.min.x + (ix + 0.5f) * Cell, floorY[ix, iz], all.min.z + (iz + 0.5f) * Cell);
                            if (ps.OverlapCapsule(cp + Vector3.up * 0.9f, cp + Vector3.up * 1.6f, 0.55f, buf, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) > 0) continue;
                        }
                        // 通り道に沿って続いている（どちらかの向きに同じくらいの太さの点が続く）
                        ridgeNarrow++;
                        var pos = new Vector3(all.min.x + (ix + 0.5f) * Cell, floorY[ix, iz], all.min.z + (iz + 0.5f) * Cell);
                        bool near = false;
                        for (int k = 0; k < narrow.Count; k++)
                            if ((narrow[k].pos - pos).sqrMagnitude < 4f) { near = true; if (r * 2f < narrow[k].width) narrow[k] = new Narrow { pos = pos, width = r * 2f }; break; }
                        if (!near) narrow.Add(new Narrow { pos = pos, width = r * 2f });
                    }
                // 地図
                if (!string.IsNullOrEmpty(pngPath))
                {
                    int px = 6;
                    var tex = new Texture2D(nx * px, nz * px, TextureFormat.RGB24, false);
                    var bg = new Color(0.12f, 0.12f, 0.14f);
                    var colsArr = new Color[nx * px * nz * px];
                    for (int i = 0; i < colsArr.Length; i++) colsArr[i] = bg;
                    tex.SetPixels(colsArr);
                    for (int ix = 0; ix < nx; ix++)
                        for (int iz = 0; iz < nz; iz++)
                        {
                            if (!ok[ix, iz]) continue;
                            float w = rad[ix, iz] * 2f;
                            Color c = w < 2f ? new Color(0.9f, 0.2f, 0.2f) : w < NeedWidth ? new Color(0.95f, 0.6f, 0.15f) : new Color(0.3f, 0.75f, 0.35f);
                            c *= Mathf.Lerp(0.7f, 1.1f, Mathf.InverseLerp(all.min.y, all.max.y, floorY[ix, iz]));
                            for (int a = 0; a < px - 1; a++) for (int b = 0; b < px - 1; b++) tex.SetPixel(ix * px + a, iz * px + b, c);
                        }
                    foreach (var nn in narrow)
                    {
                        int cx = (int)((nn.pos.x - all.min.x) / Cell) * px, cz = (int)((nn.pos.z - all.min.z) / Cell) * px;
                        for (int a = -px; a <= px * 2; a++) { tex.SetPixel(cx + a, cz + px / 2, Color.white); tex.SetPixel(cx + px / 2, cz + a, Color.white); }
                    }
                    tex.Apply();
                    System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
                return narrow;
        }

        /// <summary>狭い所を作っている物の名前（狭い所ごとに一番短い向きの前後で当たった物）を数える。</summary>
        public static string Culprits(string prefabPath)
        {
            var narrow = new List<Narrow>();
            Run(prefabPath, null, narrow);
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var scene = EditorSceneManager.NewPreviewScene();
            var go = (GameObject)Object.Instantiate(pf);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var ps = scene.GetPhysicsScene();
            var count = new Dictionary<string, int>();
            try
            {
                Physics.SyncTransforms();
                foreach (var nn in narrow)
                {
                    float bestSum = 99f; string a = "", b = "";
                    for (int a4 = 0; a4 < 4; a4++)
                    {
                        Vector3 d = Quaternion.Euler(0f, a4 * 45f, 0f) * Vector3.forward;
                        Vector3 c0 = nn.pos + Vector3.up * 1.0f;
                        bool h1 = ps.Raycast(c0, d, out RaycastHit r1, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        bool h2 = ps.Raycast(c0, -d, out RaycastHit r2, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        float sum = (h1 ? r1.distance : 12f) + (h2 ? r2.distance : 12f);
                        if (sum < bestSum) { bestSum = sum; a = h1 ? Root(r1.collider.transform, go.transform) : "-"; b = h2 ? Root(r2.collider.transform, go.transform) : "-"; }
                    }
                    foreach (var k in new[] { a, b }) count[k] = (count.ContainsKey(k) ? count[k] : 0) + 1;
                }
            }
            finally { Object.DestroyImmediate(go); EditorSceneManager.ClosePreviewScene(scene); }
            var list = new List<KeyValuePair<string, int>>(count);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            var sb = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + " (" + narrow.Count + "): ");
            for (int i = 0; i < list.Count && i < 10; i++) sb.Append(list[i].Key + "×" + list[i].Value + " ");
            return sb.ToString();
        }

        /// <summary>動かしてよい小物（名前の一部）。狭い所を作っていたら部屋から外す。柱・手すり・壁・床は外さない。</summary>
        public static string[] Removable = { "rubble", "statuehead", "coffin", "sarcoph", "candle", "banner", "pot", "barrel", "crate", "bone", "skull", "debris", "fallen", "rock", "urn", "brazier", "bench", "table", "cart", "sack", "box" };
        public static string[] Keep = { "wall", "floor", "column", "pillar", "rail", "stair", "ramp", "ledge", "door", "tunnel", "socket", "bridge", "arch", "gate", "pit", "chest", "spawn", "climber", "niche", "altar" };

        static GameObject RemovableOwner(Transform t, Transform room)
        {
            for (Transform x = t; x != null && x != room; x = x.parent)
            {
                string n = x.name.ToLowerInvariant();
                bool keep = false; foreach (var k in Keep) if (n.Contains(k)) { keep = true; break; }
                if (keep) return null;
                foreach (var r in Removable) if (n.Contains(r)) return x.gameObject;
            }
            return null;
        }

        /// <summary>狭い所の両側に当たった小物を外す（最大 6 回くり返す）。apply=false なら外す物の一覧だけ。</summary>
        public static string Declutter(string prefabPath, bool apply)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var ps = root.scene.GetPhysicsScene();
            var removed = new Dictionary<string, int>(); var blockers = new Dictionary<string, int>();
            int before = -1, after = -1;
            try
            {
                for (int pass = 0; pass < 6; pass++)
                {
                    var narrow = Measure(root, ps, null);
                    if (before < 0) before = narrow.Count;
                    after = narrow.Count;
                    var kill = new HashSet<GameObject>();
                    blockers.Clear();
                    foreach (var nn in narrow)
                    {
                        float bestSum = 99f; Collider ca = null, cb = null;
                        foreach (float hgt in new[] { 1.0f, 1.8f })
                            for (int a4 = 0; a4 < 4; a4++)
                            {
                                Vector3 d = Quaternion.Euler(0f, a4 * 45f, 0f) * Vector3.forward;
                                Vector3 c0 = nn.pos + Vector3.up * hgt;
                                bool h1 = ps.Raycast(c0, d, out RaycastHit r1, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                                bool h2 = ps.Raycast(c0, -d, out RaycastHit r2, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                                float sum = (h1 ? r1.distance : 12f) + (h2 ? r2.distance : 12f);
                                if (sum < bestSum) { bestSum = sum; ca = h1 ? r1.collider : null; cb = h2 ? r2.collider : null; }
                            }
                        foreach (var c in new[] { ca, cb })
                        {
                            if (c == null) continue;
                            var own = RemovableOwner(c.transform, root.transform);
                            if (own != null) kill.Add(own);
                            else { string k = Root(c.transform, root.transform); blockers[k] = (blockers.ContainsKey(k) ? blockers[k] : 0) + 1; }
                        }
                    }
                    if (kill.Count == 0) break;
                    foreach (var k in kill)
                    {
                        if (k == null) continue;
                        string key = System.Text.RegularExpressions.Regex.Replace(k.name, @"[_ ]?\(?\d+\)?$", "");
                        removed[key] = (removed.ContainsKey(key) ? removed[key] : 0) + 1;
                        if (PrefabUtility.IsPartOfPrefabInstance(k) && !PrefabUtility.IsOutermostPrefabInstanceRoot(k)) k.SetActive(false);
                        else Object.DestroyImmediate(k);
                    }
                    Physics.SyncTransforms();
                }
                if (apply) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            var sb = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": " + before + "→" + after + " 外す:");
            foreach (var kv in removed) sb.Append(" " + kv.Key + "×" + kv.Value);
            var bl = new List<KeyValuePair<string, int>>(blockers); bl.Sort((x, y) => y.Value.CompareTo(x.Value));
            sb.Append(" ／残り:"); for (int i = 0; i < bl.Count && i < 6; i++) sb.Append(" " + bl[i].Key + "×" + bl[i].Value);
            return sb.ToString();
        }

        static string Root(Transform t, Transform room)
        {
            // 部屋の直下の子か、その下の名前（数字は外す）
            // 入れ物（Handmade・Dress など）の下は、入れ物の直下の子の名前にする
            Transform x = t;
            while (x.parent != null && x.parent != room)
            {
                string pn = x.parent.name;
                if (pn == "Dress" || pn == "TowerDress" || pn == "CryptDress" || pn.EndsWith("Dress")) break;
                if (x.parent.parent == room && pn != "Handmade") break;
                x = x.parent;
            }
            return System.Text.RegularExpressions.Regex.Replace(x.name, @"[_ ]?\(?\d+\)?$", "");
        }

        static bool Same(bool[,] ok, float[,] y, int ax, int az, int bx, int bz) => ok[bx, bz] && Mathf.Abs(y[ax, az] - y[bx, bz]) < 0.3f;
    }
}
