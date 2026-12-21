using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の角（内側にへこんだ角）を必ず柱で埋める（2026-11-10 本人「部屋の角は必ず柱で埋めるようにしよう。角が見えてると低クオリティに見える」）。
    /// 部屋プレハブを開き、主な床（高さ ±0.3m）の 0.5m おきの点から壁までの距離を 4 方向に測る。
    /// x の向きと z の向きの両方で、すぐそば（0.9m 以内）に高い壁（高さ 4.5m 以上・床から立つ）がある点を「角の手前」とみなす。
    /// 角の点（2 枚の壁の面が交わる所）から 1.2m 以内に柱・円柱が無ければ、そこに柱（Pillar_A・1.6m 角・天井まで）を立てる。
    /// 置いた柱は子の「CornerPillars」にまとめる（BakedPillars とは別にする。柱の焼き直しで消えないように）。
    /// 曲がったトンネルの内側の角も同じように埋める。
    /// </summary>
    public static class RoomCornerPillars
    {
        public const string GroupName = "CornerPillars";
        const string PillarPrefabPath = "Assets/_Project/RogueAI/Dungeonstagemodel/DungeonModularPack/Prefabs/Pillar_A.prefab";
        const float Cell = 0.5f, Reach = 0.9f, Width = 1.6f, NearPillar = 1.2f, MinWallHeight = 4.5f;

        public static List<string> RoomPaths()
        {
            var list = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project/RogueAI/Environment/Dungeon/prefab" }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.Contains("/Kit/")) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                bool room = go.GetComponentsInChildren<DungeonDoorway>(true).Length > 0;
                if (!room) foreach (Transform c in go.transform) if (c.name.StartsWith("Socket")) { room = true; break; }
                if (room) list.Add(p);
            }
            return list;
        }

        [MenuItem("Tools/Dungeon/部屋の柱/角を柱で埋める（全部の部屋）")]
        static void RunAllMenu()
        {
            var sb = new StringBuilder();
            foreach (var p in RoomPaths()) sb.AppendLine(Run(p, true));
            Debug.Log("[RoomCornerPillars]\n" + sb);
        }

        // 出入口の枠（柱・鴨居）とトンネル。枠は柱とみなし、トンネルは壁とみなさない
        static HashSet<Transform> _frame = new HashSet<Transform>(), _tunnel = new HashSet<Transform>();

        static bool Under(Transform t, HashSet<Transform> set)
        {
            for (; t != null; t = t.parent) if (set.Contains(t)) return true;
            return false;
        }

        static bool IsPillarLike(Transform t)
        {
            if (Under(t, _frame)) return true;
            for (; t != null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("pillar") || n.Contains("column") || n.Contains("post") || n.Contains("jamb")) return true;
            }
            return false;
        }

        static bool IsWall(Collider c, Transform room, float floorY)
        {
            if (c == null || c.isTrigger || IsPillarLike(c.transform) || Under(c.transform, _tunnel)) return false;
            Bounds b = c.bounds;
            if (b.size.y < MinWallHeight || b.min.y > floorY + 0.6f) return false;
            if (c.GetComponentInParent<Health>() != null) return false;
            // 部屋の壁（Wall_*・Walls の下・角の石 Corner*）だけ。飾り（骨の棚・像のくぼみ）や部屋の中の大きな塊は角とみなさない
            for (Transform t = c.transform; t != null && t != room; t = t.parent)
                if (t.name.StartsWith("Wall") || t.name.StartsWith("Corner")) return true;
            return false;
        }

        /// <summary>角を探して柱を立てる。apply=false なら数えるだけ。</summary>
        public static string Run(string prefabPath, bool apply)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            var ps = root.scene.GetPhysicsScene();
            var corners = new List<Vector3>();
            int skippedNear = 0;
            try
            {
                Physics.SyncTransforms();
                var old = root.transform.Find(GroupName);
                if (old != null) { Object.DestroyImmediate(old.gameObject); Physics.SyncTransforms(); }

                corners = FindCorners(root, ps, out skippedNear);

                int placed = 0;
                var sb = new StringBuilder();
                if (apply)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PillarPrefabPath);
                    Bounds mb = MeshBounds(prefab);
                    var group = new GameObject(GroupName);
                    group.transform.SetParent(root.transform, false);
                    foreach (var cp in corners)
                    {
                        if (float.IsNaN(cp.y)) continue;
                        // 天井まで（内側へ 1m 寄せた所から上へ）
                        float height = 8f;
                        if (ps.Raycast(cp + Vector3.up * 0.5f, Vector3.up, out RaycastHit up, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                            height = Mathf.Max(3f, up.point.y - cp.y + 0.3f);
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group.transform);
                        go.name = "Pillar_Corner2_" + placed;
                        Vector3 scale = new Vector3(Width / mb.size.x, height / mb.size.y, Width / mb.size.z);
                        go.transform.localRotation = Quaternion.identity;
                        go.transform.localScale = scale;
                        Vector3 local = root.transform.InverseTransformPoint(cp);
                        go.transform.localPosition = local - new Vector3(mb.center.x * scale.x, mb.min.y * scale.y, mb.center.z * scale.z);
                        var box = go.AddComponent<BoxCollider>();
                        box.center = mb.center; box.size = mb.size;
                        placed++;
                        sb.Append(" (" + local.x.ToString("F1") + "," + local.z.ToString("F1") + " h" + height.ToString("F0") + ")");
                    }
                    if (placed > 0) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
                else
                    foreach (var cp in corners) if (!float.IsNaN(cp.y)) { placed++; Vector3 l = root.transform.InverseTransformPoint(cp); sb.Append(" (" + l.x.ToString("F1") + "," + l.z.ToString("F1") + ")"); }
                return System.IO.Path.GetFileNameWithoutExtension(prefabPath) + ": 角 " + placed + " か所に柱" + (apply ? "を立てた" : "が要る") + "（もう柱がある角 " + skippedNear + "）" + sb;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>角（柱の無い、内側にへこんだ角）の点を返す。柱がもうある角は y = NaN で入る。実行中の部屋にも使える（ps = Physics.defaultPhysicsScene）。</summary>
        public static List<Vector3> FindCorners(GameObject root, PhysicsScene ps, out int skippedNear)
        {
            var corners = new List<Vector3>();
            skippedNear = 0;
            _frame.Clear(); _tunnel.Clear();
            foreach (var dw in root.GetComponentsInChildren<DungeonDoorway>(true))
            {
                foreach (var g in dw.openingParts) if (g != null) _frame.Add(g.transform);
                foreach (var g in dw.tunnelParts) if (g != null) _tunnel.Add(g.transform);
            }
                Bounds all = new Bounds(root.transform.position, Vector3.zero); bool first = true;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                    if (first) { all = r.bounds; first = false; } else all.Encapsulate(r.bounds);
                }
                float baseY = root.transform.position.y;
                int nx = Mathf.CeilToInt(all.size.x / Cell), nz = Mathf.CeilToInt(all.size.z / Cell);
                var buf = new Collider[16];
                for (int ix = 0; ix < nx; ix++)
                    for (int iz = 0; iz < nz; iz++)
                    {
                        Vector3 c = new Vector3(all.min.x + (ix + 0.5f) * Cell, baseY + 1.2f, all.min.z + (iz + 0.5f) * Cell);
                        // 主な床の上か
                        if (!ps.Raycast(c, Vector3.down, out RaycastHit fl, 1.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                        if (Mathf.Abs(fl.point.y - baseY) > 0.3f || fl.normal.y < 0.9f) continue;
                        if (ps.OverlapSphere(c, 0.2f, buf, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) > 0) continue;
                        float fy = fl.point.y;
                        RaycastHit hx = new RaycastHit(), hz = new RaycastHit(); bool gx = false, gz = false;
                        foreach (var d in new[] { Vector3.right, Vector3.left })
                            if (ps.Raycast(c, d, out RaycastHit h, Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && IsWall(h.collider, root.transform, fy) && Mathf.Abs(h.normal.x) > 0.9f)
                            { if (!gx || h.distance < hx.distance) { hx = h; gx = true; } }
                        foreach (var d in new[] { Vector3.forward, Vector3.back })
                            if (ps.Raycast(c, d, out RaycastHit h, Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && IsWall(h.collider, root.transform, fy) && Mathf.Abs(h.normal.z) > 0.9f)
                            { if (!gz || h.distance < hz.distance) { hz = h; gz = true; } }
                        if (!gx || !gz) continue;
                        Vector3 cp = new Vector3(hx.point.x, fy, hz.point.z);
                        bool dup = false;
                        foreach (var k in corners) if ((new Vector3(k.x - cp.x, 0f, k.z - cp.z)).sqrMagnitude < 1.5f * 1.5f) { dup = true; break; }
                        if (dup) continue;
                        // そばに柱がもうあるか
                        bool near = false;
                        int n = ps.OverlapSphere(cp + Vector3.up * 1.5f, NearPillar, buf, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        for (int i = 0; i < n; i++) if (IsPillarLike(buf[i].transform)) { near = true; break; }
                        if (!near)
                            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                                if (IsPillarLike(r.transform) && r.bounds.SqrDistance(cp + Vector3.up * 1.5f) < NearPillar * NearPillar) { near = true; break; }
                        if (near) { skippedNear++; corners.Add(new Vector3(cp.x, float.NaN, cp.z)); continue; }
                        corners.Add(cp);
                    }

            return corners;
        }

        static Bounds MeshBounds(GameObject prefab)
        {
            var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
            bool any = false;
            Bounds b = new Bounds(Vector3.zero, Vector3.one);
            foreach (MeshFilter f in filters)
            {
                if (f.sharedMesh == null) continue;
                Bounds m0 = f.sharedMesh.bounds;
                Matrix4x4 m = prefab.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = new Vector3((i & 1) == 0 ? m0.min.x : m0.max.x, (i & 2) == 0 ? m0.min.y : m0.max.y, (i & 4) == 0 ? m0.min.z : m0.max.z);
                    Vector3 w = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return b;
        }
    }
}
