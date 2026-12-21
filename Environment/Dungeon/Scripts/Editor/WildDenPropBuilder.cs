using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonGen
{
    /// <summary>
    /// 「野生の生き物が暮らしている跡」の小物（骨・頭骨・肋骨・巣・燃え尽きた焚き火）をコードで作る。
    /// ローポリ・面ごとの陰影（DungeonAssetPack の小物に合わせる）。メッシュ・素材・プレハブを
    /// Environment/Dungeon/WildDen に書き出し、自然キット（DungeonNatureKit_Layer1）の den* 欄に入れる。
    ///
    /// 形を変えたいときはここの数値を直してメニューから作り直す（同じ場所に上書き。プレハブの参照は切れない）。
    /// </summary>
    public static class WildDenPropBuilder
    {
        const string Root = "Assets/_Project/RogueAI/Environment/Dungeon/WildDen";
        const string KitPath = "Assets/_Project/RogueAI/Environment/Nature/DungeonNatureKit_Layer1.asset";

        [MenuItem("Tools/Dungeon/野生の巣/小物を作り直す")]
        public static void BuildAll()
        {
            EnsureFolder(Root);
            EnsureFolder(Root + "/Meshes");
            EnsureFolder(Root + "/Materials");
            EnsureFolder(Root + "/Prefabs");

            Material bone = Mat("M_WD_Bone", new Color(0.80f, 0.74f, 0.60f), 0.18f);
            Material boneDark = Mat("M_WD_BoneDark", new Color(0.52f, 0.45f, 0.34f), 0.12f);
            Material hole = Mat("M_WD_Hole", new Color(0.035f, 0.025f, 0.02f), 0f);
            Material stick = Mat("M_WD_Stick", new Color(0.33f, 0.23f, 0.13f), 0.05f);
            Material dirt = Mat("M_WD_Dirt", new Color(0.16f, 0.12f, 0.09f), 0f);
            Material ash = Mat("M_WD_Ash", new Color(0.24f, 0.23f, 0.22f), 0f);
            Material stone = Mat("M_WD_Stone", new Color(0.30f, 0.29f, 0.28f), 0.06f);
            Material charcoal = Mat("M_WD_Charcoal", new Color(0.055f, 0.045f, 0.04f), 0.05f);
            Material ember = Mat("M_WD_Ember", new Color(0.25f, 0.06f, 0.01f), 0f, new Color(2.2f, 0.45f, 0.06f));

            GameObject boneLong = SavePrefab("WD_Bone_Long", Bone("WD_Bone_Long", 0.85f, 0.05f, 11, false), new[] { bone });
            GameObject boneShort = SavePrefab("WD_Bone_Short", Bone("WD_Bone_Short", 0.5f, 0.04f, 12, false), new[] { boneDark });
            GameObject boneBroken = SavePrefab("WD_Bone_Broken", Bone("WD_Bone_Broken", 0.6f, 0.05f, 13, true), new[] { bone });
            GameObject skullHorned = SavePrefab("WD_Skull_Horned", Skull("WD_Skull_Horned", true, 21), new[] { bone, hole, boneDark });
            GameObject skullSmall = SavePrefab("WD_Skull_Small", Skull("WD_Skull_Small", false, 22), new[] { boneDark, hole, boneDark });
            GameObject ribcage = SavePrefab("WD_Ribcage", Ribcage("WD_Ribcage", 31), new[] { bone });

            GameObject nest = SavePrefab("WD_Nest", Nest("WD_Nest", 41), new[] { stick, dirt }, go =>
            {
                AddChild(go, boneLong, new Vector3(0.25f, 0.06f, -0.2f), 35f);
                AddChild(go, skullSmall, new Vector3(-0.35f, 0.05f, 0.25f), 150f);
                AddChild(go, boneShort, new Vector3(0.1f, 0.07f, 0.45f), -60f);
            });

            GameObject fire = SavePrefab("WD_BurntFire", BurntFire("WD_BurntFire", 51), new[] { ash, stone, charcoal, ember }, go =>
            {
                var l = new GameObject("Ember_Light");
                l.transform.SetParent(go.transform, false);
                l.transform.localPosition = new Vector3(0f, 0.3f, 0f);
                var light = l.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.35f, 0.1f);
                light.intensity = 0.7f;
                light.range = 2.6f;
                light.shadows = LightShadows.None;
            });

            AssignToKit(new[] { boneLong, boneShort, boneBroken, skullHorned, skullSmall, ribcage }, nest, fire);
            AssetDatabase.SaveAssets();
            Debug.Log("[WildDenPropBuilder] 骨・巣・燃え尽きた焚き火を作り直しました。");
        }

        static void AssignToKit(GameObject[] bones, GameObject nest, GameObject fire)
        {
            var kit = AssetDatabase.LoadAssetAtPath<ScriptableObject>(KitPath);
            if (kit == null)
                return;
            var so = new SerializedObject(kit);
            SerializedProperty arr = so.FindProperty("denBones");
            if (arr == null)
                return;
            arr.arraySize = bones.Length;
            for (int i = 0; i < bones.Length; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = bones[i];
            so.FindProperty("denNest").objectReferenceValue = nest;
            so.FindProperty("denBurntFire").objectReferenceValue = fire;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(kit);
        }

        // ================================================================ 形

        static Mesh Bone(string name, float len, float r, int seed, bool broken)
        {
            var rnd = new System.Random(seed);
            var mb = new MB(1);
            float[] ts = { 0f, 0.05f, 0.12f, 0.25f, 0.5f, 0.75f, 0.88f, 0.95f, 1f };
            float[] rs = { 1.3f, 1.75f, 1.25f, 1f, 0.92f, 1f, 1.25f, 1.75f, 1.3f };
            int count = broken ? 6 : ts.Length;
            var pts = new List<Vector3>();
            var radii = new List<float>();
            for (int i = 0; i < count; i++)
            {
                float t = ts[i];
                pts.Add(new Vector3(-len * 0.5f + len * t, r * 1.2f + Mathf.Sin(t * Mathf.PI) * len * 0.03f, 0f));
                radii.Add(r * rs[i]);
            }
            Tube(mb, pts, radii, 7, 0, 0.07f, rnd, broken ? 0.4f : 0f);

            // 関節のこぶ（両端に 2 つずつ）
            foreach (float s in new[] { -1f, 1f })
                Blob(mb, pts[0] + new Vector3(-r * 0.4f, 0f, s * r * 0.8f), Vector3.one * r * 1.15f, 1, 0, null, Quaternion.identity, 0.1f);
            if (!broken)
                foreach (float s in new[] { -1f, 1f })
                    Blob(mb, pts[pts.Count - 1] + new Vector3(r * 0.4f, 0f, s * r * 0.8f), Vector3.one * r * 1.15f, 1, 0, null, Quaternion.identity, 0.1f);
            return mb.Build(name);
        }

        static Mesh Skull(string name, bool horned, int seed)
        {
            var rnd = new System.Random(seed);
            var mb = new MB(3);
            float k = horned ? 1f : 0.8f;

            // 頭蓋（前に伸びた獣の頭）。+Z が鼻先。
            Func<Vector3, Vector3> cranium = u =>
            {
                Vector3 v = u;
                if (v.z > 0f)
                {
                    float f = v.z;
                    v.x *= 1f - 0.45f * f;
                    v.y = v.y * (1f - 0.35f * f) - 0.22f * f;
                    v.z *= 1.25f;
                }
                if (v.y < -0.55f) v.y = -0.55f;
                return v;
            };
            Blob(mb, new Vector3(0f, 0.13f, 0f) * k, new Vector3(0.16f, 0.13f, 0.2f) * k, 2, 0, cranium, Quaternion.identity, 0.06f);

            // 目・鼻の穴
            foreach (float s in new[] { -1f, 1f })
            {
                // 眼窩は頭の中へ沈める（外に出ると黒い玉に見える）
                Blob(mb, new Vector3(s * 0.07f, 0.16f, 0.095f) * k, new Vector3(0.042f, 0.042f, 0.036f) * k, 1, 1, null, Quaternion.Euler(0f, s * 35f, 0f), 0f);
                Blob(mb, new Vector3(s * 0.028f, 0.085f, 0.225f) * k, Vector3.one * 0.019f * k, 1, 1, null, Quaternion.identity, 0f);
            }

            // 下あご（少し開いて外れかけ）
            Func<Vector3, Vector3> jaw = u =>
            {
                Vector3 v = u;
                if (v.z > 0f) v.x *= 1f - 0.4f * v.z;
                return v;
            };
            Blob(mb, new Vector3(0.01f, 0.035f, 0.07f) * k, new Vector3(0.11f, 0.03f, 0.16f) * k, 1, 0, jaw, Quaternion.Euler(10f, 6f, 4f), 0.08f);

            // 牙
            for (int i = 0; i < 6; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                float z = 0.13f + (i / 2) * 0.03f;
                float x = side * (0.05f - (i / 2) * 0.012f);
                Tube(mb, new List<Vector3> { new Vector3(x, 0.075f, z) * k, new Vector3(x, 0.03f, z + 0.01f) * k },
                    new List<float> { 0.012f * k, 0.002f }, 4, 0, 0f, rnd, 0f);
            }

            if (horned)
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    var pts = new List<Vector3>();
                    var radii = new List<float>();
                    for (int i = 0; i <= 6; i++)
                    {
                        float t = i / 6f;
                        pts.Add(new Vector3(s * (0.1f + 0.22f * t), 0.2f + 0.14f * t - 0.06f * t * t, -0.03f - 0.3f * t + 0.12f * t * t));
                        radii.Add(Mathf.Lerp(0.045f, 0.006f, t));
                    }
                    Tube(mb, pts, radii, 6, 2, 0.04f, rnd, 0f);
                }
            }
            return mb.Build(name);
        }

        static Mesh Ribcage(string name, int seed)
        {
            var rnd = new System.Random(seed);
            var mb = new MB(1);
            // 背骨
            var spine = new List<Vector3>();
            var spineR = new List<float>();
            for (int i = 0; i < 9; i++)
            {
                Vector3 c = new Vector3(Mathf.Sin(i * 0.5f) * 0.02f, 0.055f, i * 0.12f);
                Blob(mb, c, new Vector3(0.055f, 0.045f, 0.045f), 1, 0, null, Quaternion.Euler(0f, i * 7f, 0f), 0.15f);
                spine.Add(c);
                spineR.Add(0.022f);
            }
            Tube(mb, spine, spineR, 5, 0, 0f, rnd, 0f);

            // 肋骨。片側は立ち、もう片側は潰れて床に広がる。
            for (int i = 1; i <= 6; i++)
            {
                float z = i * 0.12f + 0.04f;
                float R = 0.32f - Mathf.Abs(i - 3.5f) * 0.035f;
                foreach (float s in new[] { -1f, 1f })
                {
                    if (s < 0f && i == 5) continue; // 1 本折れて無い
                    float maxA = s > 0f ? 150f : 85f;
                    float lift = s > 0f ? 0.6f : 0.12f;
                    var pts = new List<Vector3>();
                    var radii = new List<float>();
                    for (int kk = 0; kk <= 6; kk++)
                    {
                        float a = Mathf.Deg2Rad * (maxA * kk / 6f);
                        pts.Add(new Vector3(s * Mathf.Sin(a) * R, 0.06f + (1f - Mathf.Cos(a)) * R * lift, z - kk * 0.012f));
                        radii.Add(Mathf.Lerp(0.024f, 0.012f, kk / 6f));
                    }
                    Tube(mb, pts, radii, 5, 0, 0.05f, rnd, 0f);
                }
            }
            return mb.Build(name);
        }

        static Mesh Nest(string name, int seed)
        {
            var rnd = new System.Random(seed);
            var mb = new MB(2);
            Disc(mb, Vector3.up * 0.015f, 1.45f, 16, 1, rnd, 0.3f, 0.02f);

            for (int i = 0; i < 120; i++)
            {
                bool inner = rnd.NextDouble() < 0.18;
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                float rr = inner ? 0.2f + (float)rnd.NextDouble() * 0.6f : 0.9f + (float)rnd.NextDouble() * 0.55f;
                float length = 0.5f + (float)rnd.NextDouble() * 0.6f;
                float y = inner ? 0.04f : 0.05f + (float)rnd.NextDouble() * 0.38f * Mathf.InverseLerp(0.85f, 1.3f, rr) + 0.05f;
                Vector3 c = new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
                Vector3 tangent = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                Vector3 dir = Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 30f, ((float)rnd.NextDouble() - 0.5f) * 70f, 0f) * tangent;
                Vector3 bend = Vector3.up * ((float)rnd.NextDouble() - 0.5f) * 0.06f;
                float radius = 0.022f + (float)rnd.NextDouble() * 0.02f;
                var pts = new List<Vector3> { c - dir * length * 0.5f, c + bend, c + dir * length * 0.5f };
                var radii = new List<float> { radius * 0.8f, radius, radius * 0.7f };
                Tube(mb, pts, radii, 4, rnd.NextDouble() < 0.2 ? 1 : 0, 0.1f, rnd, 0f);
            }
            return mb.Build(name);
        }

        static Mesh BurntFire(string name, int seed)
        {
            var rnd = new System.Random(seed);
            var mb = new MB(4);
            Disc(mb, Vector3.up * 0.012f, 0.85f, 14, 0, rnd, 0.25f, 0.035f);

            for (int i = 0; i < 10; i++)
            {
                float a = i * Mathf.PI * 2f / 10f + ((float)rnd.NextDouble() - 0.5f) * 0.25f;
                float s = 0.8f + (float)rnd.NextDouble() * 0.45f;
                Blob(mb, new Vector3(Mathf.Cos(a) * 0.98f, 0.06f, Mathf.Sin(a) * 0.98f), new Vector3(0.2f, 0.12f, 0.16f) * s, 1, 1, null,
                    Quaternion.Euler(0f, -a * Mathf.Rad2Deg + (float)rnd.NextDouble() * 40f, 0f), 0.25f);
            }

            for (int i = 0; i < 4; i++)
            {
                float a = Mathf.Deg2Rad * (i * 47f + (float)rnd.NextDouble() * 20f);
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 c = new Vector3(((float)rnd.NextDouble() - 0.5f) * 0.2f, 0.07f + i * 0.035f, ((float)rnd.NextDouble() - 0.5f) * 0.2f);
                float length = i == 3 ? 0.5f : 0.85f;
                var pts = new List<Vector3> { c - dir * length * 0.5f + Vector3.down * 0.02f, c, c + dir * length * 0.5f + Vector3.down * 0.03f };
                var radii = new List<float> { 0.055f, 0.07f, 0.045f };
                Tube(mb, pts, radii, 6, 2, 0.22f, rnd, 0.35f);
            }

            for (int i = 0; i < 12; i++)
            {
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                float rr = (float)rnd.NextDouble() * 0.45f;
                Blob(mb, new Vector3(Mathf.Cos(a) * rr, 0.03f + (float)rnd.NextDouble() * 0.05f, Mathf.Sin(a) * rr),
                    Vector3.one * (0.02f + (float)rnd.NextDouble() * 0.025f), 1, 3, null, Quaternion.identity, 0.2f);
            }
            return mb.Build(name);
        }

        // ================================================================ 部品

        class MB
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<List<int>> sub = new List<List<int>>();

            public MB(int submeshes)
            {
                for (int i = 0; i < submeshes; i++)
                    sub.Add(new List<int>());
            }

            /// <summary>外向き <paramref name="outward"/> に表が向くように三角形を足す（頂点は共有しない＝面ごとの陰影）。</summary>
            public void Tri(Vector3 a, Vector3 b, Vector3 c, int s, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
                {
                    Vector3 t = b; b = c; c = t;
                }
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                sub[s].Add(i); sub[s].Add(i + 1); sub[s].Add(i + 2);
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000)
                    m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(v);
                m.subMeshCount = sub.Count;
                for (int i = 0; i < sub.Count; i++)
                    m.SetTriangles(sub[i], i);
                m.RecalculateNormals();
                m.RecalculateBounds();
                return m;
            }
        }

        static float Hash(Vector3 p)
        {
            float d = Vector3.Dot(p, new Vector3(12.9898f, 78.233f, 37.719f));
            float x = Mathf.Sin(d) * 43758.5453f;
            return x - Mathf.Floor(x);
        }

        /// <summary>八面体を細分した低ポリの塊。deform は単位球上の点を変形、noise は表面のでこぼこ。</summary>
        static void Blob(MB mb, Vector3 center, Vector3 scale, int subdiv, int s, Func<Vector3, Vector3> deform, Quaternion rot, float noise)
        {
            var tris = new List<Vector3[]>
            {
                new[] { Vector3.up, Vector3.right, Vector3.forward }, new[] { Vector3.up, Vector3.forward, Vector3.left },
                new[] { Vector3.up, Vector3.left, Vector3.back }, new[] { Vector3.up, Vector3.back, Vector3.right },
                new[] { Vector3.down, Vector3.forward, Vector3.right }, new[] { Vector3.down, Vector3.left, Vector3.forward },
                new[] { Vector3.down, Vector3.back, Vector3.left }, new[] { Vector3.down, Vector3.right, Vector3.back },
            };
            for (int k = 0; k < subdiv; k++)
            {
                var next = new List<Vector3[]>(tris.Count * 4);
                foreach (Vector3[] t in tris)
                {
                    Vector3 ab = (t[0] + t[1]).normalized, bc = (t[1] + t[2]).normalized, ca = (t[2] + t[0]).normalized;
                    next.Add(new[] { t[0], ab, ca });
                    next.Add(new[] { ab, t[1], bc });
                    next.Add(new[] { ca, bc, t[2] });
                    next.Add(new[] { ab, bc, ca });
                }
                tris = next;
            }

            Vector3 P(Vector3 u)
            {
                Vector3 d = deform != null ? deform(u) : u;
                d *= 1f + noise * (Hash(u * 3.1f + center) - 0.5f);
                return center + rot * Vector3.Scale(d, scale);
            }

            foreach (Vector3[] t in tris)
            {
                Vector3 a = P(t[0]), b = P(t[1]), c = P(t[2]);
                Vector3 outward = rot * Vector3.Scale((t[0] + t[1] + t[2]) / 3f, scale);
                mb.Tri(a, b, c, s, outward);
            }
        }

        /// <summary>点列に沿った筒。両端はふさぐ。endJag &gt; 0 で終わりの輪をギザギザにする（折れた骨・燃え残り）。</summary>
        static void Tube(MB mb, List<Vector3> pts, List<float> radii, int sides, int s, float jitter, System.Random rnd, float endJag)
        {
            int n = pts.Count;
            var rings = new Vector3[n][];
            for (int i = 0; i < n; i++)
            {
                Vector3 t = (pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 up = Mathf.Abs(Vector3.Dot(t, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 n1 = Vector3.Cross(t, up).normalized;
                Vector3 n2 = Vector3.Cross(t, n1);
                rings[i] = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides;
                    float r = radii[i] * (1f + jitter * ((float)rnd.NextDouble() - 0.5f) * 2f);
                    Vector3 p = pts[i] + (Mathf.Cos(a) * n1 + Mathf.Sin(a) * n2) * r;
                    if (i == n - 1 && endJag > 0f)
                        p += t * ((float)rnd.NextDouble() - 0.5f) * endJag * radii[i] * 2f;
                    rings[i][k] = p;
                }
            }

            for (int i = 0; i < n - 1; i++)
            {
                Vector3 axis = (pts[i] + pts[i + 1]) * 0.5f;
                for (int k = 0; k < sides; k++)
                {
                    int k2 = (k + 1) % sides;
                    Vector3 a = rings[i][k], b = rings[i][k2], c = rings[i + 1][k2], d = rings[i + 1][k];
                    Vector3 o = (a + b + c + d) * 0.25f - axis;
                    mb.Tri(a, b, c, s, o);
                    mb.Tri(a, c, d, s, o);
                }
            }

            Vector3 t0 = (pts[0] - pts[1]).normalized;
            Vector3 t1 = (pts[n - 1] - pts[n - 2]).normalized;
            for (int k = 0; k < sides; k++)
            {
                int k2 = (k + 1) % sides;
                mb.Tri(pts[0] + t0 * radii[0] * 0.3f, rings[0][k], rings[0][k2], s, t0);
                mb.Tri(pts[n - 1] + t1 * radii[n - 1] * 0.3f, rings[n - 1][k], rings[n - 1][k2], s, t1);
            }
        }

        /// <summary>ふちが不揃いな平たい円盤（灰・巣の底）。中心を少し盛る。</summary>
        static void Disc(MB mb, Vector3 center, float radius, int segs, int s, System.Random rnd, float wobble, float dome)
        {
            var rim = new Vector3[segs];
            for (int i = 0; i < segs; i++)
            {
                float a = i * Mathf.PI * 2f / segs;
                float r = radius * (1f - wobble * 0.5f + wobble * (float)rnd.NextDouble());
                rim[i] = center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            }
            Vector3 top = center + Vector3.up * dome;
            for (int i = 0; i < segs; i++)
                mb.Tri(top, rim[i], rim[(i + 1) % segs], s, Vector3.up);
        }

        // ================================================================ 保存

        static Material Mat(string name, Color color, float smoothness, Color? emission = null)
        {
            string path = $"{Root}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Mesh SaveMesh(Mesh mesh)
        {
            string path = $"{Root}/Meshes/{mesh.name}.asset";
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old != null)
            {
                old.Clear();
                EditorUtility.CopySerialized(mesh, old);
                EditorUtility.SetDirty(old);
                return old;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        static GameObject SavePrefab(string name, Mesh mesh, Material[] mats, Action<GameObject> extra = null)
        {
            Mesh saved = SaveMesh(mesh);
            var go = new GameObject(name);
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = saved;
                go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                extra?.Invoke(go);
                return PrefabUtility.SaveAsPrefabAsset(go, $"{Root}/Prefabs/{name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static void AddChild(GameObject parent, GameObject prefab, Vector3 pos, float yaw)
        {
            var child = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            child.transform.SetParent(parent.transform, false);
            child.transform.localPosition = pos;
            child.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
