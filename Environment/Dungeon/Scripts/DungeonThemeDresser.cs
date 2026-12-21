using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層の部屋に「ダンジョンの種類」（<see cref="DungeonTheme"/>）をかける（2026-11-09）。
    /// 層ができたあと・NavMesh を焼く前に呼ぶ（置いた小物が NavMesh の穴になる）。
    ///   1. 材質: 部屋の直下の Wall_/Corner_/Jamb_/Header_（壁）・Floor_（床）・Ceil_（天井）の描画を替える
    ///   2. 自然の飾り（苔・草）を止める（種類の設定で）
    ///   3. 小物: 部屋（ModuleKind.Room）ごとに、壁ぎわ・壁の前・床に置く。出入口・段・柱・ほかの小物とは重ねない
    /// 同じ部屋へ 2 回かけない（<see cref="Mark"/>）。
    /// </summary>
    public static class DungeonThemeDresser
    {
        public sealed class Mark : MonoBehaviour { public string theme; }

        public static int PlaceForLayer(IReadOnlyList<DungeonModule> modules, int depth)
        {
            var theme = DungeonTheme.ForDepth(depth);
            if (theme == null || modules == null) return 0;
            int props = 0;
            foreach (var m in modules)
            {
                if (m == null || m.GetComponent<Mark>() != null) continue;
                m.gameObject.AddComponent<Mark>().theme = theme.name;
                ApplyMaterials(m, theme);
                if (theme.disableNatureDresser)
                    foreach (var nd in m.GetComponents<DungeonNatureDresser>()) nd.enabled = false;
                if (theme.hideNamesStartingWith.Count > 0)
                    foreach (var tr in m.GetComponentsInChildren<Transform>(true))
                        foreach (var pre in theme.hideNamesStartingWith)
                            if (!string.IsNullOrEmpty(pre) && tr.name.StartsWith(pre)) { tr.gameObject.SetActive(false); break; }
                if (theme.doorFramePrefab != null)
                    SwapDoorFrames(m, theme.doorFramePrefab);
                if (m.kind == ModuleKind.Room)
                {
                    if (theme.roomFillLight) AddFillLight(m, theme);
                    if (m.transform.Find("Handmade") == null)   // 手作りの部屋は手で飾ってあるので小物を足さない
                        props += PlaceProps(m, theme);
                }
            }
            Debug.Log($"[DungeonThemeDresser] depth {depth}: 種類「{theme.displayName}」 小物 {props} 個");
            return props;
        }

        static void ApplyMaterials(DungeonModule m, DungeonTheme t)
        {
            if (t.wallMaterial == null && t.floorMaterial == null && t.ceilingMaterial == null) return;
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>(true))
            {
                Transform top = r.transform;
                while (top.parent != null && top.parent != m.transform) top = top.parent;
                if (top.parent != m.transform) continue;
                string n = top.name;
                Material mat = null;
                if (n.StartsWith("Floor_") && !n.StartsWith("Floor_PlainRoom") && !n.StartsWith("Floor_Tunnel")) mat = t.floorMaterial;
                else if (n.StartsWith("Ceil_") || n.StartsWith("Beam_")) mat = t.ceilingMaterial;
                else if (n.StartsWith("Wall_") || n.StartsWith("Corner_") || n.StartsWith("Jamb_") || n.StartsWith("Header_")) mat = t.wallMaterial;
                // 上り階段の古い部屋（kaodanUp）は部品が「Floor」「Wall」という名前で、草の床・土壁のまま残っていた（2026-11-14 本人「また前の部屋使ってない？」）
                else if (m.kind == ModuleKind.Stair && (n == "Floor" || n.StartsWith("Floor ("))) mat = t.floorMaterial;
                else if (m.kind == ModuleKind.Stair && (n == "Wall" || n.StartsWith("Wall ("))) mat = t.wallMaterial;
                if (mat == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        /// <summary>出入口の枠（DoorFrame_*）を種類の枠に差し替える。今の枠の箱にぴったり合わせる。</summary>
        static void SwapDoorFrames(DungeonModule m, GameObject prefab)
        {
            var frames = new List<Transform>();
            foreach (Transform t in m.transform) if (t.name.StartsWith("DoorFrame_")) frames.Add(t);
            foreach (var old in frames)
            {
                // 今の枠の大きさ（根の座標）
                var lb = LocalBounds(old.gameObject);
                Vector3 want = Vector3.Scale(lb.size, old.localScale);
                var go = Object.Instantiate(prefab, m.transform);
                go.name = old.name;
                go.transform.localRotation = old.localRotation;
                go.transform.localScale = Vector3.one;
                var nb = LocalBounds(go);
                Vector3 k = new Vector3(want.x / Mathf.Max(0.01f, nb.size.x), want.y / Mathf.Max(0.01f, nb.size.y), want.z / Mathf.Max(0.01f, nb.size.z));
                go.transform.localScale = k;
                // 底の真ん中を合わせる
                Vector3 oldBottom = old.TransformPoint(new Vector3(lb.center.x, lb.min.y, lb.center.z));
                Vector3 newBottom = go.transform.TransformPoint(new Vector3(nb.center.x, nb.min.y, nb.center.z));
                go.transform.position += oldBottom - newBottom;
                foreach (var dw in m.GetComponentsInChildren<DungeonDoorway>(true))
                {
                    int i = dw.openingParts.IndexOf(old.gameObject);
                    if (i >= 0) dw.openingParts[i] = go;
                }
                old.gameObject.SetActive(false);
                Object.Destroy(old.gameObject);
            }
        }

        static Bounds LocalBounds(GameObject go)
        {
            Bounds lb = new Bounds(); bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var lp = go.transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                    lp = Vector3.Scale(lp, go.transform.localScale);   // 根の大きさを外した座標
                    lp = new Vector3(lp.x / Mathf.Max(1e-4f, go.transform.localScale.x), lp.y / Mathf.Max(1e-4f, go.transform.localScale.y), lp.z / Mathf.Max(1e-4f, go.transform.localScale.z));
                    if (!any) { lb = new Bounds(lp, Vector3.zero); any = true; } else lb.Encapsulate(lp);
                }
            }
            return lb;
        }

        /// <summary>部屋の天井の真ん中に弱い明かり（影なし）。強さは部屋の大きさで掛け直す。</summary>
        static void AddFillLight(DungeonModule m, DungeonTheme t)
        {
            var marker = m.transform.Find("Floor_PlainRoom");
            if (marker == null) return;
            var mr = marker.GetComponent<Renderer>();
            if (mr == null) return;
            Bounds fb = mr.bounds;
            float half = Mathf.Max(fb.extents.x, fb.extents.z);
            float ceil = 7f;
            foreach (var r in m.GetComponentsInChildren<Renderer>())
                if (r.name.StartsWith("Ceil_") && !r.name.StartsWith("Ceil_Corr")) { ceil = r.bounds.min.y - fb.max.y; break; }
            var lg = new GameObject("ThemeFillLight");
            lg.transform.SetParent(m.transform, false);
            lg.transform.position = new Vector3(fb.center.x, fb.max.y + ceil - 1.2f, fb.center.z);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.color = t.fillColor; l.shadows = LightShadows.None;
            l.range = half * 1.9f + ceil;
            float s = half / 12f;
            l.intensity = t.fillIntensity * s * s;
        }

        static int PlaceProps(DungeonModule m, DungeonTheme t)
        {
            var marker = m.transform.Find("Floor_PlainRoom");
            if (marker == null) return 0;
            var mr = marker.GetComponent<Renderer>();
            if (mr == null) return 0;
            Bounds fb = mr.bounds;
            float y = fb.max.y;
            var rng = new System.Random(m.GetInstanceID() ^ (int)(m.transform.position.x * 31f) ^ (int)(m.transform.position.z * 17f));
            var doors = new List<Vector3>();
            foreach (var s in m.GetComponentsInChildren<DungeonSocket>(true)) doors.Add(s.DoorPosition);
            var lights = new List<Vector3>();
            foreach (var l in m.GetComponentsInChildren<Light>(false)) lights.Add(l.transform.position);
            var holder = new GameObject("ThemeProps_" + t.name).transform;
            holder.SetParent(m.transform, true);
            int placed = 0;
            Physics.SyncTransforms();
            foreach (var rule in t.props)
            {
                if (rule == null || rule.prefab == null) continue;
                int want = rng.Next(rule.perRoomMin, rule.perRoomMax + 1);
                for (int k = 0; k < want; k++)
                    if (TryPlace(m, holder, rule, fb, y, doors, lights, t.doorClear, rng)) placed++;
            }
            return placed;
        }

        static bool TryPlace(DungeonModule m, Transform holder, DungeonTheme.PropRule rule, Bounds fb, float y, List<Vector3> doors, List<Vector3> lights, float doorClear, System.Random rng)
        {
            var go = Object.Instantiate(rule.prefab, holder);
            go.name = rule.prefab.name;
            // 大きさ
            go.transform.localScale = Vector3.one;
            go.transform.rotation = Quaternion.identity;
            Bounds b = WorldBounds(go);
            float k = rule.height > 0f ? rule.height / Mathf.Max(0.01f, b.size.y) : rule.sizeLongest / Mathf.Max(0.01f, Mathf.Max(b.size.x, b.size.z));
            go.transform.localScale = Vector3.one * k;
            b = WorldBounds(go);
            Vector3 size = b.size;
            Vector3 pivotToBottom = new Vector3(go.transform.position.x - b.center.x, go.transform.position.y - b.min.y, go.transform.position.z - b.center.z);

            for (int attempt = 0; attempt < 16; attempt++)
            {
                int side = rng.Next(4);
                Vector3 outward = side == 0 ? Vector3.forward : side == 1 ? Vector3.right : side == 2 ? Vector3.back : Vector3.left;
                Vector3 along = Vector3.Cross(Vector3.up, outward);
                float half = side % 2 == 0 ? fb.extents.x : fb.extents.z;
                float dist = side % 2 == 0 ? fb.extents.z : fb.extents.x;
                float depthHalf = size.z * 0.5f;   // 回したあとの奥行き（壁ぎわ物は前が部屋の内向き）
                float inset;
                Quaternion rot;
                if (rule.placement == DungeonTheme.Placement.AgainstWall) { inset = 0.55f + depthHalf; rot = Quaternion.LookRotation(outward); }
                else if (rule.placement == DungeonTheme.Placement.NearWall) { inset = 1.2f + Mathf.Max(size.x, size.z) * 0.5f; rot = Quaternion.LookRotation(outward) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 40.0 - 20.0), 0f); }
                else { inset = 3.5f + (float)rng.NextDouble() * Mathf.Max(0f, dist - 7f); rot = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f); }
                float u = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Max(0f, half - 3f);
                Vector3 c = new Vector3(fb.center.x, y, fb.center.z) + outward * (dist - inset) + along * u;

                bool nearDoor = false;
                foreach (var d in doors) { var dd = d - c; dd.y = 0f; if (dd.magnitude < doorClear) { nearDoor = true; break; } }
                if (nearDoor) continue;

                go.transform.rotation = rot;
                Bounds rb = WorldBounds(go);
                Vector3 offs = new Vector3(go.transform.position.x - rb.center.x, go.transform.position.y - rb.min.y, go.transform.position.z - rb.center.z);
                go.transform.position = c + offs + Vector3.up * rule.lift;
                rb = WorldBounds(go);
                // 重なり（床は数えない）
                var hits = Physics.OverlapBox(rb.center + Vector3.up * 0.05f, rb.extents * 0.92f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                bool blocked = false;
                foreach (var h in hits)
                {
                    if (h.transform.IsChildOf(go.transform)) continue;
                    string hn = h.name.ToLowerInvariant();
                    if (hn.Contains("floor") && h.bounds.max.y <= y + 0.15f) continue;
                    if (rule.placement == DungeonTheme.Placement.AgainstWall && (hn.StartsWith("wall_") || hn.StartsWith("corner"))) continue;
                    blocked = true; break;
                }
                // 壁の松明などの明かりを隠さない
                foreach (var lp in lights)
                {
                    Vector3 q = lp - rb.center; q.y = 0f;
                    if (q.magnitude < Mathf.Max(rb.extents.x, rb.extents.z) + 1.2f && lp.y < rb.max.y + 1.5f) { blocked = true; break; }
                }
                if (blocked) continue;

                if (!rule.keepCollider) foreach (var col in go.GetComponentsInChildren<Collider>()) Object.Destroy(col);
                if (rule.addLight)
                {
                    var lg = new GameObject("PropLight");
                    lg.transform.SetParent(go.transform, false);
                    lg.transform.position = new Vector3(rb.center.x, rb.max.y + 0.3f, rb.center.z);
                    var l = lg.AddComponent<Light>();
                    l.type = LightType.Point; l.color = rule.lightColor; l.intensity = rule.lightIntensity; l.range = rule.lightRange; l.shadows = LightShadows.None;
                    lg.AddComponent<HallCrystalGlow>();
                }
                if (rule.addLight) lights.Add(go.transform.position);
                Physics.SyncTransforms();
                return true;
            }
            Object.Destroy(go);
            return false;
        }

        static Bounds WorldBounds(GameObject go)
        {
            Bounds b = new Bounds(go.transform.position, Vector3.zero); bool first = true;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
            }
            return b;
        }
    }
}
