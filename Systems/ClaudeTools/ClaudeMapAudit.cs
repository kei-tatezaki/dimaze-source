#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using DungeonGen;
using UnityEngine;

/// <summary>
/// Claude の見回り（2026-11-10 本人「マップの問題が無限に出てくる。君も見直して新しい問題があったら報告して」）。
/// Play 中、今の層を機械的に調べて一覧にする。ゲームには使わない。
///   1. 階段: 見た目の段の面と、歩く当たり（下向きの光線）の高さを格子で比べる
///   2. 宝箱: 頭上の空き・前に立つ場所の空き
///   3. 壁掛けの明かり（松明・燭台）: 近くに壁が無い＝宙に浮いている
///   4. 床置きの物（火鉢・蝋燭・瓦礫・樽・壺など）: 下に床が無い／床から浮いている
/// 結果は Issues に入る（場所つき）。Shot(i) でその場所を撮る。
/// </summary>
public static class ClaudeMapAudit
{
    public struct Issue
    {
        public string kind, module, what;
        public Vector3 pos;
        public override string ToString() => kind + " | " + module + " | " + what + " @" + pos.ToString("F1");
    }

    public static readonly List<Issue> Issues = new List<Issue>();

    static string ModuleOf(Transform t)
    {
        var m = t.GetComponentInParent<DungeonModule>();
        return m != null ? m.name : "(層の外)";
    }

    static string PathOf(Transform t, int depth = 3)
    {
        var sb = new List<string>();
        for (var x = t; x != null && sb.Count < depth; x = x.parent) sb.Insert(0, x.name);
        return string.Join("/", sb);
    }

    public static string Run()
    {
        Issues.Clear();
        var sb = new StringBuilder();
        bool oldBack = Physics.queriesHitBackfaces;
        try
        {
            Physics.SyncTransforms();
            sb.Append(AuditStairs()).Append('\n');
            sb.Append(AuditChests()).Append('\n');
            sb.Append(AuditWallLights()).Append('\n');
            sb.Append(AuditFloorProps()).Append('\n');
        }
        finally { Physics.queriesHitBackfaces = oldBack; }
        sb.Append("issues=" + Issues.Count + "\n");
        for (int i = 0; i < Issues.Count && i < 80; i++) sb.Append(i + ": " + Issues[i] + "\n");
        return sb.ToString();
    }

    static bool IsPlayer(Collider c) => c != null && c.transform.root.CompareTag("Player");

    // ── 1. 階段 ──────────────
    static string AuditStairs()
    {
        int checkedN = 0, bad = 0;
        var seen = new HashSet<Renderer>();
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            string n = r.name.ToLowerInvariant();
            string pn = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
            if (!(n.Contains("stair") || pn.Contains("stair"))) continue;
            if (n.Contains("surface") || n.Contains("plinth") || n.Contains("step") && n.Contains("nav")) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            if (!seen.Add(r)) continue;
            checkedN++;
            // 見た目の面を測るための一時的な当たり
            var probeGo = new GameObject("[ClaudeStairProbe]");
            probeGo.layer = 31;
            probeGo.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            probeGo.transform.localScale = r.transform.lossyScale;
            var mc = probeGo.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            Physics.SyncTransforms();
            Bounds b = r.bounds;
            int miss = 0, deep = 0, high = 0, total = 0;
            Vector3 worst = b.center; float worstGap = 0f;
            for (int ix = 0; ix < 7; ix++)
                for (int iz = 0; iz < 7; iz++)
                {
                    Vector3 p = new Vector3(Mathf.Lerp(b.min.x, b.max.x, 0.12f + 0.76f * ix / 6f), b.max.y + 3f, Mathf.Lerp(b.min.z, b.max.z, 0.12f + 0.76f * iz / 6f));
                    Physics.queriesHitBackfaces = true;
                    if (!mc.Raycast(new Ray(p, Vector3.down), out RaycastHit vis, b.size.y + 6f)) continue;
                    if (vis.normal.y < 0.5f) continue;   // 段の上面だけ
                    total++;
                    Physics.queriesHitBackfaces = false;
                    // 歩く当たり（見た目の当たりと probe は除く。プレイヤーも除く）
                    float best = float.NegativeInfinity; bool any = false;
                    foreach (var h in Physics.RaycastAll(p, Vector3.down, b.size.y + 8f, ~(1 << 31), QueryTriggerInteraction.Ignore))
                    {
                        if (IsPlayer(h.collider)) continue;
                        if (h.point.y > best) { best = h.point.y; any = true; }
                    }
                    float gap = any ? vis.point.y - best : 99f;
                    if (!any || gap > 0.45f) { miss++; if (gap > worstGap) { worstGap = gap; worst = vis.point; } }
                    else if (gap < -0.45f) high++;
                    if (any && gap > 0.45f) deep++;
                }
            Object.DestroyImmediate(probeGo);
            if (total > 0 && (miss > total * 0.15f || high > total * 0.25f))
            {
                bad++;
                Issues.Add(new Issue { kind = "階段", module = ModuleOf(r.transform), pos = worst,
                    what = PathOf(r.transform) + " 段の面 " + total + " 点のうち 当たりが低すぎる/無い " + miss + "・高すぎる " + high + "（最大のずれ " + worstGap.ToString("F1") + "m）" });
            }
        }
        return "stairs checked=" + checkedN + " bad=" + bad;
    }

    // ── 2. 宝箱 ──────────────
    static string AuditChests()
    {
        int n = 0, bad = 0;
        foreach (var c in Object.FindObjectsByType<WorldTreasureChest>(FindObjectsSortMode.None))
        {
            if (c == null || !c.gameObject.activeInHierarchy) continue;
            n++;
            Vector3 p = c.transform.position;
            float ceil = 99f;
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.3f, Vector3.up, 20f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(c.transform) || IsPlayer(h.collider)) continue;
                ceil = Mathf.Min(ceil, h.distance + 0.3f);
            }
            // 前に立つ場所（宝箱の前 1.1m）
            bool blocked = true, groundUnder = false;
            foreach (var d in new[] { c.transform.forward, -c.transform.forward, c.transform.right, -c.transform.right })
            {
                Vector3 stand = p + d * 1.1f;
                bool bl = Physics.CheckCapsule(stand + Vector3.up * 0.45f, stand + Vector3.up * 1.55f, 0.32f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                bool gu = Physics.Raycast(stand + Vector3.up * 0.5f, Vector3.down, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (!bl && gu) { blocked = false; groundUnder = true; break; }
                if (gu) groundUnder = true;
            }
            // 当たりの無い天井（見た目だけ）も拾う
            float visCeil = 99f; string visName = "";
            foreach (var rr in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (rr == null || !rr.enabled || rr.transform.IsChildOf(c.transform) || rr is ParticleSystemRenderer || rr is LineRenderer) continue;
                Bounds rb = rr.bounds;
                if (rb.min.y < p.y + 0.5f || rb.min.y > p.y + 3f) continue;
                if (p.x < rb.min.x - 0.3f || p.x > rb.max.x + 0.3f || p.z < rb.min.z - 0.3f || p.z > rb.max.z + 0.3f) continue;
                if (rb.min.y - p.y < visCeil) { visCeil = rb.min.y - p.y; visName = rr.name; }
            }
            string why = "";
            if (ceil < 2.4f) why += "頭上 " + ceil.ToString("F1") + "m ";
            if (visCeil < 2.4f) why += "頭上に見た目の物 " + visName + " " + visCeil.ToString("F1") + "m ";
            if (blocked) why += "前に立てない ";
            if (!groundUnder) why += "前に床が無い ";
            if (why.Length > 0)
            {
                bad++;
                Issues.Add(new Issue { kind = "宝箱", module = ModuleOf(c.transform), pos = p, what = PathOf(c.transform) + " " + why });
            }
        }
        return "chests=" + n + " bad=" + bad;
    }

    // ── 3. 壁掛けの明かり ──────────────
    static readonly string[] WallLightNames = { "torch", "sconce", "candle_wall", "walllamp" };
    static string AuditWallLights()
    {
        int n = 0, bad = 0;
        var done = new HashSet<Transform>();
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l == null || !l.enabled || !l.gameObject.activeInHierarchy) continue;
            // 明かりを持つ一番近い「松明・燭台」の根
            Transform root = null;
            for (var x = l.transform; x != null; x = x.parent)
            {
                string nm = x.name.ToLowerInvariant();
                foreach (var w in WallLightNames) if (nm.Contains(w)) { root = x; break; }
                if (root != null) break;
                if (x.GetComponent<DungeonModule>() != null) break;
            }
            if (root == null || !done.Add(root)) continue;
            if (root.GetComponentInParent<DungeonModule>() == null) continue;
            n++;
            Vector3 c = l.transform.position;
            bool near = false;
            foreach (var col in Physics.OverlapSphere(c, 1.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (col.transform.IsChildOf(root) || IsPlayer(col)) continue;
                if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) continue;
                near = true; break;
            }
            // 床置き（下 0.6m 以内に床がある）なら壁は要らない
            bool onFloor = Physics.Raycast(c, Vector3.down, out RaycastHit fh, 2.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !fh.collider.transform.IsChildOf(root) && fh.distance < 2.0f && root.name.ToLowerInvariant().Contains("stand");
            if (!near && !onFloor)
            {
                bad++;
                Issues.Add(new Issue { kind = "浮いた明かり", module = ModuleOf(root), pos = c, what = PathOf(root) + " 1.4m 以内に壁が無い" });
            }
        }
        return "wallLights=" + n + " bad=" + bad;
    }

    // ── 4. 床置きの物 ──────────────
    static readonly string[] FloorPropNames = { "brazier", "barrel", "crate", "pot", "jar", "rubble", "bone", "candle", "sarcoph", "coffin", "urn", "statue", "pillar", "column" };
    static string AuditFloorProps()
    {
        int n = 0, bad = 0;
        var done = new HashSet<Transform>();
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            var mod = r.GetComponentInParent<DungeonModule>();
            if (mod == null) continue;
            // その物の根（モジュールの直下の子 or 名前が合う一番上）
            Transform root = null;
            for (var x = r.transform; x != null && x != mod.transform && root == null; x = x.parent)
            {
                string nm = x.name.ToLowerInvariant();
                foreach (var w in FloorPropNames) if (nm.Contains(w)) { root = x; break; }
            }
            if (root == null || !done.Add(root)) continue;
            // 置き物をまとめた入れ物（子が 3 つ以上）は 1 個ずつではないので数えない
            int kids = 0; foreach (Transform ch in root) if (ch.GetComponentInChildren<Renderer>() != null) kids++;
            if (kids >= 3) continue;
            string rn = root.name.ToLowerInvariant();
            if (rn.Contains("wall") || rn.Contains("shelf") || rn.Contains("hang") || rn.Contains("chain") || rn.Contains("ceil")) continue;
            n++;
            Bounds b = default; bool first = true;
            foreach (var rr in root.GetComponentsInChildren<Renderer>())
            {
                if (rr is ParticleSystemRenderer || rr is LineRenderer) continue;
                if (first) { b = rr.bounds; first = false; } else b.Encapsulate(rr.bounds);
            }
            if (first) continue;
            Vector3 c = new Vector3(b.center.x, b.min.y + 0.05f, b.center.z);
            float gap = 99f;
            foreach (var h in Physics.RaycastAll(c + Vector3.up * 0.3f, Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(root) || IsPlayer(h.collider)) continue;
                gap = Mathf.Min(gap, h.distance - 0.3f);
            }
            if (gap > 0.35f)
            {
                bad++;
                Issues.Add(new Issue { kind = "浮いた物", module = mod.name, pos = c, what = PathOf(root) + " 下の床まで " + (gap > 50f ? "無し" : gap.ToString("F1") + "m") });
            }
        }
        return "floorProps=" + n + " bad=" + bad;
    }


    // ── 5. 隙間（歩ける所から水平に光線を撃って、どの部屋の外へも抜けてしまう所）──────────────
    public static string AuditGaps()
    {
        var mods = Object.FindObjectsByType<DungeonModule>(FindObjectsSortMode.None);
        var boundsList = new List<Bounds>();
        foreach (var m in mods) if (m.gameObject.activeInHierarchy) { var b = m.WorldBounds(); b.Expand(0.6f); boundsList.Add(b); }
        int found = 0; var hitsAt = new List<Vector3>();
        foreach (var m in mods)
        {
            if (!m.gameObject.activeInHierarchy) continue;
            Bounds mb = m.WorldBounds();
            for (float x = mb.min.x + 0.5f; x < mb.max.x; x += 1.0f)
                for (float z = mb.min.z + 0.5f; z < mb.max.z; z += 1.0f)
                {
                    if (!UnityEngine.AI.NavMesh.SamplePosition(new Vector3(x, mb.min.y + 0.5f, z), out var nh, 0.6f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (UnityEngine.AI.NavMesh.FindClosestEdge(nh.position, out var edge, UnityEngine.AI.NavMesh.AllAreas) && edge.distance > 1.2f) continue;   // 端の近くだけ
                    for (int a = 0; a < 16; a++)
                    {
                        Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                        foreach (float hgt in new[] { 0.9f, 2.0f })
                        {
                            Vector3 o = nh.position + Vector3.up * hgt;
                            if (Physics.Raycast(o, d, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                            Vector3 end = o + d * 6f;
                            bool inside = false;
                            foreach (var b in boundsList) if (b.Contains(end)) { inside = true; break; }
                            if (inside) continue;
                            // 6m 先がどの部屋の箱の外 = 外の空へ抜けている
                            bool near = false;
                            foreach (var q in hitsAt) if ((q - o).sqrMagnitude < 9f) { near = true; break; }
                            if (near) continue;
                            hitsAt.Add(o);
                            found++;
                            Issues.Add(new Issue { kind = "隙間", module = m.name, pos = o + d * 0.8f, what = "高さ " + hgt + "m から外へ抜ける（向き " + (a * 22.5f) + "°）" });
                        }
                    }
                }
        }
        return "gaps=" + found;
    }

    // ── 6. 敵（主人公の所まで歩いて行けるか）──────────────
    public static string AuditEnemies()
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        int n = 0, bad = 0;
        foreach (var ag in Object.FindObjectsByType<UnityEngine.AI.NavMeshAgent>(FindObjectsSortMode.None))
        {
            if (ag == null || !ag.gameObject.activeInHierarchy) continue;
            if (ag.transform.root.CompareTag("Player")) continue;
            n++;
            var mod = ModuleNear(ag.transform.position);
            string why = "";
            if (!ag.isOnNavMesh) why += "NavMesh に乗っていない ";
            else
            {
                // 同じ部屋の床の真ん中（または主人公）まで
                Vector3 goal = mod != null ? mod.WorldBounds().center : (p != null ? p.transform.position : ag.transform.position);
                if (UnityEngine.AI.NavMesh.SamplePosition(new Vector3(goal.x, mod != null ? mod.WorldBounds().min.y + 0.3f : goal.y, goal.z), out var gh, 6f, ag.areaMask))
                {
                    var path = new UnityEngine.AI.NavMeshPath();
                    if (!UnityEngine.AI.NavMesh.CalculatePath(ag.nextPosition, gh.position, ag.areaMask, path) || path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete)
                        why += "部屋の床へ行けない(" + path.status + ") ";
                }
                float fy = mod != null ? mod.WorldBounds().min.y : 0f;
                if (ag.transform.position.y - fy > 2.5f) why += "床より " + (ag.transform.position.y - fy).ToString("F1") + "m 上 ";
            }
            if (why.Length > 0)
            {
                bad++;
                Issues.Add(new Issue { kind = "敵", module = mod != null ? mod.name : "-", pos = ag.transform.position, what = ag.name + " r=" + (ag.radius * ag.transform.lossyScale.x).ToString("F2") + " " + why });
            }
        }
        return "enemies=" + n + " bad=" + bad;
    }

    static DungeonModule ModuleNear(Vector3 p)
    {
        foreach (var m in Object.FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
        {
            var b = m.WorldBounds(); b.Expand(0.5f);
            if (b.Contains(p)) return m;
        }
        return null;
    }

    // ── 7. 狭さ（歩ける所の幅。端までの距離の 2 倍）──────────────
    public static string AuditNarrow()
    {
        var sb = new StringBuilder();
        foreach (var m in Object.FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
        {
            if (!m.gameObject.activeInHierarchy) continue;
            Bounds mb = m.WorldBounds();
            int total = 0, narrow = 0;
            Vector3 worst = mb.center; float worstW = 99f;
            for (float x = mb.min.x + 0.5f; x < mb.max.x; x += 1.0f)
                for (float z = mb.min.z + 0.5f; z < mb.max.z; z += 1.0f)
                {
                    if (!UnityEngine.AI.NavMesh.SamplePosition(new Vector3(x, mb.min.y + 0.5f, z), out var nh, 0.5f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (!UnityEngine.AI.NavMesh.FindClosestEdge(nh.position, out var e, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    total++;
                    // 「通り道の真ん中」だけ数える: 端からの距離が周り 1m の中で一番大きい点
                    float w = e.distance * 2f;
                    bool ridge = true;
                    foreach (var o in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                        if (UnityEngine.AI.NavMesh.SamplePosition(nh.position + o, out var nh2, 0.4f, UnityEngine.AI.NavMesh.AllAreas)
                            && UnityEngine.AI.NavMesh.FindClosestEdge(nh2.position, out var e2, UnityEngine.AI.NavMesh.AllAreas) && e2.distance > e.distance + 0.25f) ridge = false;
                    if (!ridge) continue;
                    if (w < 3.2f) { narrow++; if (w < worstW) { worstW = w; worst = nh.position; } }
                }
            if (total > 0 && narrow > 0)
            {
                sb.Append(m.name.Replace("(Clone)", "") + "[" + m.kind + "] 狭い通り道 " + narrow + " 点（一番狭い " + worstW.ToString("F1") + "m）\n");
                if (worstW < 2.6f) Issues.Add(new Issue { kind = "狭い", module = m.name, pos = worst, what = "通り道の幅 " + worstW.ToString("F1") + "m（NavMesh の端まで×2。ゴロツキは約 1.9m 要る）" });
            }
        }
        return sb.ToString();
    }

    // ── 8. 明るさ（部屋の真ん中の目の高さから 4 方向を撮って平均の明るさ）──────────────
    public static string AuditLight()
    {
        var sb = new StringBuilder();
        var go = new GameObject("[ClaudeLightCam]");
        var cam = go.AddComponent<Camera>();
        var main = Camera.main;
        if (main != null) { cam.CopyFrom(main); }
        cam.fieldOfView = 70f;
        var rt = new RenderTexture(160, 96, 24);
        cam.targetTexture = rt;
        var tex = new Texture2D(160, 96, TextureFormat.RGB24, false);
        foreach (var m in Object.FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
        {
            if (!m.gameObject.activeInHierarchy) continue;
            Bounds mb = m.WorldBounds();
            Vector3 c = new Vector3(mb.center.x, mb.min.y + 1.6f, mb.center.z);
            if (UnityEngine.AI.NavMesh.SamplePosition(c, out var nh, 6f, UnityEngine.AI.NavMesh.AllAreas)) c = nh.position + Vector3.up * 1.6f;
            float sum = 0f; int cnt = 0; float darkFrac = 0f;
            for (int a = 0; a < 4; a++)
            {
                go.transform.SetPositionAndRotation(c, Quaternion.Euler(8f, a * 90f, 0f));
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 160, 96), 0, 0); tex.Apply();
                var px = tex.GetPixels32();
                int dark = 0;
                foreach (var q in px)
                {
                    float l = (0.2126f * q.r + 0.7152f * q.g + 0.0722f * q.b) / 255f;
                    sum += l; cnt++;
                    if (l < 0.06f) dark++;
                }
                darkFrac += dark / (float)px.Length;
            }
            RenderTexture.active = null;
            float mean = sum / Mathf.Max(1, cnt);
            darkFrac /= 4f;
            sb.Append(m.name.Replace("(Clone)", "") + " 平均 " + mean.ToString("F2") + " 真っ暗 " + (darkFrac * 100f).ToString("F0") + "%\n");
        }
        rt.Release(); Object.Destroy(tex); Object.Destroy(go);
        return sb.ToString();
    }

    // ── 撮る ──────────────
    public static string Shot(int i, string file)
    {
        if (i < 0 || i >= Issues.Count) return "no issue";
        var iss = Issues[i];
        var go = new GameObject("[ClaudeAuditCam]");
        var cam = go.AddComponent<Camera>();
        cam.fieldOfView = 60f; cam.nearClipPlane = 0.05f;
        // 一番開けている方向から撮る
        Vector3 best = Vector3.back * 4f + Vector3.up * 1.5f; float bestD = 0f;
        for (int a = 0; a < 8; a++)
        {
            Vector3 d = Quaternion.Euler(0, a * 45f, 0) * Vector3.forward;
            float dist = Physics.Raycast(iss.pos + Vector3.up * 0.8f, d, out RaycastHit h, 5f) ? h.distance : 5f;
            if (dist > bestD) { bestD = dist; best = d * Mathf.Max(1.5f, dist - 0.4f) + Vector3.up * 0.8f; }
        }
        go.transform.position = iss.pos + best;
        go.transform.LookAt(iss.pos);
        var rt = new RenderTexture(960, 640, 24);
        cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(960, 640, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 960, 640), 0, 0); tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes(file, tex.EncodeToJPG(88));
        Object.Destroy(tex); rt.Release(); Object.Destroy(go);
        return "ok " + file;
    }
}

/// <summary>階段を実際に歩いて登れるか（Claude の見回り用）。下の端の手前から上へ W を押し続け、上の端まで着いたかを見る。</summary>
public sealed class ClaudeStairWalk : MonoBehaviour
{
    public static string Result = "";
    public static bool Busy;

    public static void Run()
    {
        if (Busy) return;
        var go = new GameObject("[ClaudeStairWalk]");
        go.AddComponent<ClaudeStairWalk>().StartCoroutine(go.GetComponent<ClaudeStairWalk>().Go());
    }

    System.Collections.IEnumerator Go()
    {
        Busy = true; Result = "";
        var sb = new System.Text.StringBuilder();
        var p = GameObject.FindGameObjectWithTag("Player");
        var kb = UnityEngine.InputSystem.Keyboard.current;
        var surfaces = new System.Collections.Generic.List<MeshCollider>();
        foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
            if (mc.name.EndsWith("_RampSurface") && mc.enabled && mc.gameObject.activeInHierarchy) surfaces.Add(mc);
        var gate = GameObject.Find("Stair_Flight");
        foreach (var mc in surfaces)
        {
            var v = mc.sharedMesh.vertices;
            Vector3 lo = Vector3.zero, hi = Vector3.zero; float ly = float.MaxValue, hy = float.MinValue;
            // 端の 2 頂点ずつの中点
            for (int i = 0; i + 1 < v.Length; i += 2)
            {
                Vector3 c = mc.transform.TransformPoint((v[i] + v[i + 1]) * 0.5f);
                if (c.y < ly) { ly = c.y; lo = c; }
                if (c.y > hy) { hy = c.y; hi = c; }
            }
            Vector3 dir = hi - lo; dir.y = 0f; dir.Normalize();
            // 下の端の手前の床
            Vector3 start = lo - dir * 1.6f + Vector3.up * 1.5f;
            if (Physics.Raycast(start, Vector3.down, out RaycastHit fl, 4f)) start = fl.point + Vector3.up * 0.08f; else start = lo - dir * 1.6f;
            AthleticCourse.Teleport(p.transform, start, Quaternion.LookRotation(dir));
            yield return new WaitForSeconds(0.4f);
            float maxY = p.transform.position.y, t0 = Time.time; float bestAlong = -99f;
            float len = (new Vector3(hi.x - lo.x, 0f, hi.z - lo.z)).magnitude;
            while (Time.time - t0 < len / 3.5f + 2.5f)
            {
                InputSystem_Queue(kb, true);
                yield return null;
                maxY = Mathf.Max(maxY, p.transform.position.y);
                bestAlong = Mathf.Max(bestAlong, Vector3.Dot(p.transform.position - lo, dir));
            }
            InputSystem_Queue(kb, false);
            bool ok = maxY > hy - 0.6f;
            var mod = mc.GetComponentInParent<DungeonGen.DungeonModule>();
            sb.Append((mod != null ? mod.name.Replace("(Clone)", "") : "-") + "/" + mc.name + " 段差 " + (ly - start.y).ToString("F2") + "m（下の端の高さ）"
                + " 上の端 " + hy.ToString("F1") + " 到達 " + maxY.ToString("F1") + " 進んだ " + bestAlong.ToString("F1") + "/" + len.ToString("F1") + (ok ? " OK" : " ★登れない") + "\n");
            yield return new WaitForSeconds(0.2f);
        }
        Result = sb.ToString();
        Debug.Log("[ClaudeStairWalk]\n" + Result);
        Busy = false;
        Destroy(gameObject);
    }

    static void InputSystem_Queue(UnityEngine.InputSystem.Keyboard kb, bool w)
    {
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, w ? new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.W) : new UnityEngine.InputSystem.LowLevel.KeyboardState());
    }
}
#endif
