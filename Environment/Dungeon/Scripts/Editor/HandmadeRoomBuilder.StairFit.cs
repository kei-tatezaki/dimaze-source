using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 石の階段のモデルを「段の面の高さ」で当たりに合わせる（2026-11-10。太郎「階段の当たり判定と見た目がそろってない」）。
    /// 前は外枠の箱で合わせていたので、モデルの段の面が当たりの坂と最大 3m ずれていた。
    ///   1. モデルの中心線の頂点で段の面の高さを測り、当たりの坂（{tag}_RampCollider）の下端→上端に合うよう縦だけ伸縮
    ///   2. 宙に浮いた分は石の土台 Tower_Stairs_{tag}_Plinth で隠す（当たりなし・NavMesh から外す）
    ///   3. 歩く面は段の縁をなぞる折れ線の板 {tag}_RampSurface（MeshCollider）。箱の坂は無効にする
    ///   4. 見えない段の箱（NavMesh 用の Floor）の上面を折れ線のすぐ下へ
    /// メッシュは prefab/Handmade/StairSurfaces/{部屋}_{tag}_RampSurface.asset に保存する。
    /// </summary>
    public static partial class HandmadeRoomBuilder
    {
        const string StairSurfaceFolder = OutputFolder + "/StairSurfaces";

        static void FitStairArtToSurface(Transform roomRoot, Transform inner, Transform dress, Material wallMat)
        {
            foreach (Transform vis in dress)
            {
                if (!vis.name.StartsWith("Tower_Stairs_") || vis.name.EndsWith("_Plinth")) continue;
                string tag = vis.name.Substring("Tower_Stairs_".Length);
                var grp = inner.Find(tag);
                if (grp == null) continue;
                FitOne(roomRoot.name, tag, vis, grp, dress, wallMat);
            }
        }

        static void FitOne(string roomName, string tag, Transform vis, Transform grp, Transform dress, Material wallMat)
        {
            var steps = new List<Transform>();
            BoxCollider ramp = null;
            foreach (Transform c in grp)
            {
                if (c.name.Contains("Ramp")) { var bc = c.GetComponent<BoxCollider>(); if (bc != null) ramp = bc; }
                else if (c.GetComponent<Renderer>() != null) steps.Add(c);
            }
            var mf = vis.GetComponentInChildren<MeshFilter>();
            if (ramp == null || steps.Count == 0 || mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) return;

            Transform lo = steps[0], hi = steps[0];
            float boxBottom = float.MaxValue;
            foreach (var s in steps)
            {
                var b = s.GetComponent<Renderer>().bounds;
                if (b.max.y < lo.GetComponent<Renderer>().bounds.max.y) lo = s;
                if (b.max.y > hi.GetComponent<Renderer>().bounds.max.y) hi = s;
                boxBottom = Mathf.Min(boxBottom, b.min.y);
            }
            Vector3 up = hi.GetComponent<Renderer>().bounds.center - lo.GetComponent<Renderer>().bounds.center;
            up.y = 0f; up.Normalize();
            Vector3 side = Vector3.Cross(up, Vector3.up);

            Vector3 rp = ramp.transform.TransformPoint(ramp.center + Vector3.up * ramp.size.y * 0.5f);
            Vector3 rn = ramp.transform.up;
            System.Func<Vector3, float> rampY = q => rp.y - ((q.x - rp.x) * rn.x + (q.z - rp.z) * rn.z) / rn.y;

            const int N = 24;
            var verts = mf.sharedMesh.vertices;
            Bounds vb = vis.GetComponentInChildren<Renderer>().bounds;
            Vector3 vc = vb.center; vc.y = 0f;

            float umin, umax, smax;
            float[] bins = MeasureBins(mf, verts, vc, up, side, N, out umin, out umax, out smax);
            float vL = bins[0], vH = float.MinValue;
            foreach (var v in bins) vH = Mathf.Max(vH, v);
            Vector3 qL = vc + up * (umin + (umax - umin) * 0.5f / N);
            Vector3 qH = vc + up * umax;
            float rL = rampY(qL), rH = rampY(qH);
            float a = (rH - rL) / Mathf.Max(0.01f, vH - vL);

            // 1. 縦だけ伸縮
            float py = vis.position.y;
            vis.localScale = new Vector3(vis.localScale.x, vis.localScale.y * a, vis.localScale.z);
            Vector3 wp = vis.position; wp.y = rL + (py - vL) * a; vis.position = wp;
            float newBottom = rL + (vb.min.y - vL) * a;

            // 2. 土台
            var oldPl = dress.Find(vis.name + "_Plinth");
            if (oldPl != null) Object.DestroyImmediate(oldPl.gameObject);
            if (newBottom - boxBottom > 0.3f)
            {
                var pl = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pl.name = vis.name + "_Plinth";
                Object.DestroyImmediate(pl.GetComponent<Collider>());
                pl.transform.SetParent(dress, true);
                float h = newBottom - boxBottom + 0.15f;
                pl.transform.rotation = Quaternion.LookRotation(up);
                pl.transform.position = new Vector3(vc.x, boxBottom + h * 0.5f, vc.z);
                pl.transform.localScale = new Vector3(smax * 2f * 0.94f, h, (umax - umin) * 0.98f);
                if (wallMat != null) pl.GetComponent<MeshRenderer>().sharedMaterial = wallMat;
                var mod = pl.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
                mod.ignoreFromBuild = true;
            }

            // 3. 歩く面（伸縮後に測り直す）
            bins = MeasureBins(mf, verts, vc, up, side, N, out umin, out umax, out smax);
            for (int i = 1; i < N; i++) bins[i] = Mathf.Max(bins[i], bins[i - 1]);
            var us = new List<float>(); var hs = new List<float>();
            us.Add(umin); hs.Add(rampY(vc + up * umin));
            for (int i = 0; i < N; i++) { us.Add(umin + (umax - umin) * (i + 0.5f) / N); hs.Add(bins[i]); }
            us.Add(umax); hs.Add(Mathf.Max(bins[N - 1], rampY(vc + up * umax)));

            var old = grp.Find(tag + "_RampSurface");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(tag + "_RampSurface");
            go.transform.SetParent(grp, false);
            go.transform.position = Vector3.zero; go.transform.rotation = Quaternion.identity;
            go.layer = ramp.gameObject.layer;
            float half = smax * 0.95f;
            var mv = new List<Vector3>(); var tris = new List<int>();
            for (int i = 0; i < us.Count; i++)
            {
                Vector3 c = vc + up * us[i]; c.y = hs[i];
                mv.Add(go.transform.InverseTransformPoint(c - side * half));
                mv.Add(go.transform.InverseTransformPoint(c + side * half));
            }
            for (int i = 0; i < us.Count - 1; i++) { int k = i * 2; tris.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 }); }
            var m = new Mesh { name = roomName + "_" + tag + "_RampSurface" };
            m.SetVertices(mv); m.SetTriangles(tris, 0); m.RecalculateNormals();
            if (m.normals[0].y < 0f) { tris.Reverse(); m.SetTriangles(tris, 0); m.RecalculateNormals(); }
            m.RecalculateBounds();
            m = SolidifyStrip(m, boxBottom);   // 横から段の中へ入り込まないよう、床まで埋めた塊にする（2026-11-10）
            if (!AssetDatabase.IsValidFolder(StairSurfaceFolder)) AssetDatabase.CreateFolder(OutputFolder, "StairSurfaces");
            string mp = StairSurfaceFolder + "/" + m.name + ".asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(mp) != null) AssetDatabase.DeleteAsset(mp);
            AssetDatabase.CreateAsset(m, mp);
            go.AddComponent<MeshCollider>().sharedMesh = m;
            ramp.enabled = false;

            // 4. 見えない段の箱
            System.Func<float, float> H = u =>
            {
                if (u <= us[0]) return hs[0];
                for (int i = 1; i < us.Count; i++)
                    if (u <= us[i]) return Mathf.Lerp(hs[i - 1], hs[i], (u - us[i - 1]) / Mathf.Max(0.0001f, us[i] - us[i - 1]));
                return hs[hs.Count - 1];
            };
            foreach (var s in steps)
            {
                var r = s.GetComponent<Renderer>();
                Bounds b = r.bounds;
                Vector3 cc = b.center; cc.y = 0f;
                float top = H(Vector3.Dot(cc - vc, up)) - 0.03f, bottom = b.min.y;
                if (top <= bottom + 0.05f) continue;
                s.localScale = new Vector3(s.localScale.x, s.localScale.y * (top - bottom) / b.size.y, s.localScale.z);
                s.position += Vector3.up * (bottom - r.bounds.min.y);
            }
        }


        /// <summary>
        /// 歩く面の帯（左右の頂点が 2 個ずつ並ぶ）を、下 bottomY まで埋めた塊のメッシュにする。
        /// 2026-11-10 本人「多くの階段が上の部分しか当たり判定ない」: 帯だけだと、床から階段の横・下の段へ歩いて入り込めた。
        /// 上面（元の帯）＋左右の側面＋下の端と上の端の面。面の向きは外向き。
        /// </summary>
        public static Mesh SolidifyStrip(Mesh strip, float bottomY)
        {
            var v = strip.vertices;
            int n = v.Length / 2;
            if (n < 2) return strip;
            float minTop = float.MaxValue;
            foreach (var q in v) minTop = Mathf.Min(minTop, q.y);
            float by = Mathf.Min(bottomY, minTop - 0.05f);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i < n; i++) { verts.Add(v[i * 2]); verts.Add(v[i * 2 + 1]); }
            int b0 = verts.Count;
            for (int i = 0; i < n; i++) { var l = v[i * 2]; var r = v[i * 2 + 1]; l.y = by; r.y = by; verts.Add(l); verts.Add(r); }
            // 面ごとに「この区間の真ん中から外へ向く」ように三角形の向きを決める
            void Tri(int a, int b, int c, Vector3 inside)
            {
                Vector3 nrm = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                Vector3 cen = (verts[a] + verts[b] + verts[c]) / 3f;
                if (Vector3.Dot(nrm, cen - inside) < 0f) { int t = b; b = c; c = t; }
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            void Quad(int a0, int a1, int a2, int a3, Vector3 inside) { Tri(a0, a1, a2, inside); Tri(a0, a2, a3, inside); }
            Vector3 SegCenter(int i, int j)
            {
                Vector3 s = Vector3.zero;
                foreach (int k in new[] { i * 2, i * 2 + 1, j * 2, j * 2 + 1 }) { s += verts[k] + verts[b0 + k]; }
                return s / 8f;
            }
            for (int i = 0; i < n - 1; i++)
            {
                int L0 = i * 2, R0 = i * 2 + 1, L1 = L0 + 2, R1 = R0 + 2;
                Vector3 c = SegCenter(i, i + 1);
                Quad(L0, L1, R1, R0, c);                      // 上
                Quad(b0 + L0, b0 + L1, L1, L0, c);            // 左の側面
                Quad(R0, R1, b0 + R1, b0 + R0, c);            // 右の側面
                Quad(b0 + R0, b0 + R1, b0 + L1, b0 + L0, c);  // 底
            }
            Quad(0, 1, b0 + 1, b0 + 0, SegCenter(0, 1));                                  // 下の端
            int Le = (n - 1) * 2, Re = Le + 1;
            Quad(Re, Le, b0 + Le, b0 + Re, SegCenter(n - 2, n - 1));                       // 上の端
            var m = new Mesh { name = strip.name };
            m.SetVertices(verts); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>作ってある部屋の歩く面を、組み立て直さずに塊へ作り替える（2026-11-10）。</summary>
        [MenuItem("Tools/Dungeon/Solidify Stair Ramp Surfaces")]
        public static void SolidifyExistingMenu() { Debug.Log(SolidifyExisting()); }

        public static string SolidifyExisting()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { OutputFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var root = PrefabUtility.LoadPrefabContents(path);
                bool changed = false;
                try
                {
                    foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                    {
                        if (!mc.name.EndsWith("_RampSurface") || mc.sharedMesh == null) continue;
                        var strip = mc.sharedMesh;
                        if (strip.vertexCount % 2 != 0 || strip.triangles.Length != (strip.vertexCount / 2 - 1) * 6) { sb.Append("skip(済) " + path + " " + mc.name + "\n"); continue; }
                        // 床の高さ: 同じ段の見えない箱（NavMesh 用）の底、無ければ帯の一番低い所
                        float bottom = float.MaxValue;
                        foreach (Transform sib in mc.transform.parent)
                        {
                            var r = sib.GetComponent<Renderer>();
                            if (r != null && sib != mc.transform) bottom = Mathf.Min(bottom, r.bounds.min.y);
                        }
                        float stripMin = float.MaxValue;
                        foreach (var q in strip.vertices) stripMin = Mathf.Min(stripMin, mc.transform.TransformPoint(q).y);
                        if (bottom == float.MaxValue || bottom > stripMin) bottom = stripMin - 0.05f;
                        float localBottom = mc.transform.InverseTransformPoint(new Vector3(0f, bottom, 0f)).y;
                        var solid = SolidifyStrip(strip, localBottom);
                        string mp = AssetDatabase.GetAssetPath(strip);
                        string sp = mp.Replace(".asset", "_Solid.asset");
                        if (AssetDatabase.LoadAssetAtPath<Mesh>(sp) != null) AssetDatabase.DeleteAsset(sp);
                        AssetDatabase.CreateAsset(solid, sp);
                        mc.sharedMesh = solid;
                        changed = true;
                        sb.Append("solid " + path.Substring(path.LastIndexOf('/') + 1) + " " + mc.name + " bottom=" + bottom.ToString("F2") + " tris=" + solid.triangles.Length / 3 + "\n");
                    }
                    if (changed) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        static Material FindStairWallMat(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.name.StartsWith("HallWall_Pillar") || r.name.StartsWith("Wall_")) return r.sharedMaterial;
            return null;
        }

        static float[] MeasureBins(MeshFilter mf, Vector3[] verts, Vector3 vc, Vector3 up, Vector3 side, int n, out float umin, out float umax, out float smax)
        {
            var w = new Vector3[verts.Length];
            umin = float.MaxValue; umax = float.MinValue; smax = 0f;
            for (int i = 0; i < verts.Length; i++)
            {
                var q = mf.transform.TransformPoint(verts[i]); w[i] = q;
                float u = Vector3.Dot(q - vc, up);
                umin = Mathf.Min(umin, u); umax = Mathf.Max(umax, u);
                smax = Mathf.Max(smax, Mathf.Abs(Vector3.Dot(q - vc, side)));
            }
            var bins = new float[n];
            for (int i = 0; i < n; i++) bins[i] = float.MinValue;
            foreach (var q in w)
            {
                if (Mathf.Abs(Vector3.Dot(q - vc, side)) > smax * 0.3f) continue;
                int k = Mathf.Clamp((int)((Vector3.Dot(q - vc, up) - umin) / (umax - umin) * n), 0, n - 1);
                bins[k] = Mathf.Max(bins[k], q.y);
            }
            for (int i = 0; i < n; i++) if (bins[i] == float.MinValue) bins[i] = i > 0 ? bins[i - 1] : 0f;
            return bins;
        }
    }
}
