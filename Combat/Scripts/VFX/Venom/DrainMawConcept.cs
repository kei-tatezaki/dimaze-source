using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインホール「触手で編んだ口」の構図用の形（2026-11-04 試作・止まった絵を撮るためだけ）。
/// 設計: design/ドレインホール_触手で編む口_見た目設計.md
/// 手の位置と向きから、4 つの状態の形を組み立てる。ゲームでは使わない（形が決まったら Blender でモデルにする）。
///   0 閉じ: 前腕に触手が巻きつき、手の甲に閉じたつぼみ
///   1 構え: 手首から触手 14 本が編まれてラッパになり、口の縁に 5 枚の花びら（内側に歯）、奥に紫の渦
///   2 噛みつく: 花びら 5 本がほどけて魔法へ飛びつき掴む。細い触手が巻きつく
///   3 閉じて噛む: 花びらが魔法を包んで閉じたつぼみ。隙間から魔法の色が漏れる
/// </summary>
public static class DrainMawConcept
{
    public struct Frame { public Vector3 o, f, u, r; }   // 手の位置・前・上・右

    static Material s_body, s_dark, s_inner, s_teeth, s_glow;
    public static Material throatMat;
    public static Material templateCharacterMat;
    public static uint renderingLayerMask = 1;
    public static Color fireGlow = new Color(4f, 1.4f, 0.3f, 1f);

    /// <summary>吸う瞬間のコマ（A〜D）用の指定。Build(state>=4) で使う。</summary>
    public struct Absorb
    {
        public float length;        // 胴の長さ（m）
        public float bulgeAt;       // 飲んだふくらみの位置（0=手首・1=口、-1 で無し）
        public float bulgeAmp;
        public float glowFrom, glowTo;   // 編んだ触手が魔法の色に光る範囲（0〜1）
        public int petals;          // 0 開く・2 閉じたつぼみ・3 ぱっと開く
        public float armGlow;       // 前腕の巻きつきの光（0〜1）
        public float leak;          // 合わせ目から漏れる光の強さ
        public float ringRadius;    // 衝撃の輪（0 で無し）
        public bool ringAtMouth;
        public float puff;          // 紫の息（0 で無し）
    }
    public static Absorb AbsorbOpt;

    static Material Toon(Color baseC, Color shade, Color rim, float rimI)
    {
        var m = templateCharacterMat != null ? new Material(templateCharacterMat) : new Material(Shader.Find("DIMAZE/Character"));
        m.name = "DrainMaw (concept)";
        m.hideFlags = HideFlags.DontSave;
        m.SetTexture("_BaseMap", Texture2D.whiteTexture);
        m.SetFloat("_UseMaskTint", 0f);
        m.SetFloat("_UseNormalMap", 0f);
        m.SetFloat("_UseEmission", 0f);
        m.SetColor("_BaseColor", baseC);
        m.SetColor("_ShadeColor", shade);
        m.SetColor("_RimColor", rim);
        m.SetFloat("_RimIntensity", rimI);
        m.SetFloat("_Cull", 0f);
        return m;
    }

    // 11/04 本人「吸った魔法に応じて色を変えるようにしよう」: 飲んだ魔法の色に染まる。k=0 で元の紫、1 で一番染まった状態
    static readonly Color BodyBase = new Color(0.46f, 0.20f, 0.66f), BodyShade = new Color(0.42f, 0.36f, 0.72f), BodyRim = new Color(0.95f, 0.55f, 1.0f);
    static readonly Color DarkBase = new Color(0.20f, 0.08f, 0.32f), DarkRim = new Color(0.70f, 0.35f, 1.0f);
    static readonly Color InnerBase = new Color(0.92f, 0.36f, 0.70f), InnerRim = new Color(1.0f, 0.75f, 0.9f);
    static Material s_throatTint;
    static readonly Color ThroatStreak = new Color(0.62f, 0.26f, 1.0f);
    /// <summary>縁の光る輪の色（染まり具合込み）。</summary>
    public static Color RimGlowColor = new Color(2.2f, 0.8f, 4.2f, 1f);
    public static void SetTint(Color magic, float k)
    {
        if (s_body == null) return;
        k = Mathf.Clamp01(k);
        Color m = magic; float mx = Mathf.Max(m.r, Mathf.Max(m.g, m.b)); if (mx > 1e-4f) m /= mx;   // 明るさをそろえた色
        m.a = 1f;
        s_body.SetColor("_BaseColor", Color.Lerp(BodyBase, Color.Lerp(BodyBase, m * 0.62f, 0.75f), 0.3f * k));
        s_body.SetColor("_ShadeColor", Color.Lerp(BodyShade, Color.Lerp(BodyShade, m * 0.6f, 0.6f), 0.25f * k));
        s_body.SetColor("_RimColor", Color.Lerp(BodyRim, m * 1.1f, 0.9f * k));
        s_dark.SetColor("_BaseColor", Color.Lerp(DarkBase, Color.Lerp(DarkBase, m * 0.3f, 0.7f), 0.4f * k));
        s_dark.SetColor("_RimColor", Color.Lerp(DarkRim, m, 0.9f * k));
        s_inner.SetColor("_BaseColor", Color.Lerp(InnerBase, Color.Lerp(m, Color.white, 0.15f), 0.8f * k));
        s_inner.SetColor("_RimColor", Color.Lerp(InnerRim, Color.Lerp(m, Color.white, 0.4f), 0.8f * k));
        if (PetalModelMaterial != null)
        {
            PetalModelMaterial.SetColor("_BaseColor", Color.Lerp(PetalModelBaseColor, Color.Lerp(Color.white, m, 0.6f), 0.45f * k));
            PetalModelMaterial.SetColor("_RimColor", Color.Lerp(BodyRim, m * 1.1f, 0.9f * k));
        }
        var rg = Color.Lerp(new Color(2.2f, 0.8f, 4.2f, 1f), m * 3.2f, k); rg.a = 1f;
        RimGlowColor = rg;
        if (throatMat != null)
        {
            if (s_throatTint == null || s_throatTint.shader != throatMat.shader) s_throatTint = new Material(throatMat) { hideFlags = HideFlags.DontSave };
            s_throatTint.SetColor("_StreakColor", Color.Lerp(ThroatStreak, m, 0.85f * k));
        }
    }
    /// <summary>喉の渦の材質（染まり具合込み）。</summary>
    public static Material ThroatTinted => s_throatTint != null ? s_throatTint : throatMat;

    public static Material Body => s_body;
    public static Material Dark => s_dark;

    public static void InitMaterials()
    {
        s_body  = Toon(new Color(0.46f, 0.20f, 0.66f), new Color(0.42f, 0.36f, 0.72f), new Color(0.95f, 0.55f, 1.0f), 1.1f);
        s_dark  = Toon(new Color(0.20f, 0.08f, 0.32f), new Color(0.55f, 0.45f, 0.80f), new Color(0.70f, 0.35f, 1.0f), 0.6f);
        s_inner = Toon(new Color(0.92f, 0.36f, 0.70f), new Color(0.62f, 0.45f, 0.78f), new Color(1.0f, 0.75f, 0.9f), 0.5f);
        s_teeth = Toon(new Color(0.96f, 0.93f, 0.86f), new Color(0.70f, 0.70f, 0.82f), new Color(1f, 1f, 1f), 0.3f);
        s_glow = GlowMat(new Color(2.2f, 0.8f, 4.2f, 1f));
    }

    /// <summary>
    /// 1 コマごとに作る使い捨てのメッシュ・マテリアル。撮る側が毎コマ PurgeTemp() で消す。
    /// 11/04 消し忘れで Unity のリソース上限を超えて固まったため。
    /// </summary>
    public static readonly List<Object> Temp = new List<Object>();
    public static T Tmp<T>(T o) where T : Object { Temp.Add(o); return o; }
    public static void PurgeTemp()
    {
        foreach (var o in Temp) if (o != null) Object.DestroyImmediate(o);
        Temp.Clear();
    }

    // ── 再利用（2026-11-05 重さ対策）: ゲーム中は毎コマ作って消していた管のメッシュと光の材質を使い回す ──
    // コマ（Time.frameCount）が変わったら先頭から使い直す。前のコマの物体は同じコマのうちに消されるので、作り直した形で上書きしてよい。
    // 撮影ツール（1 コマの中で何コマ分も作る）では使わない（UseMeshPool = false のまま）。
    public static bool UseMeshPool;
    static readonly List<Mesh> s_meshPool = new List<Mesh>();
    static readonly List<Material> s_glowPool = new List<Material>();
    static int s_poolFrame = -1, s_meshIdx, s_glowIdx, s_haloIdx;
    static readonly List<Material> s_haloPool = new List<Material>();
    static Mesh s_haloQuad;
    static void PoolTick()
    {
        if (Time.frameCount == s_poolFrame) return;
        s_poolFrame = Time.frameCount; s_meshIdx = 0; s_glowIdx = 0; s_haloIdx = 0;
    }
    static Mesh NewMesh(string name)
    {
        if (!UseMeshPool) return Tmp(new Mesh { name = name, hideFlags = HideFlags.DontSave });
        PoolTick();
        Mesh m;
        if (s_meshIdx < s_meshPool.Count && s_meshPool[s_meshIdx] != null) { m = s_meshPool[s_meshIdx]; m.Clear(); }
        else
        {
            m = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            m.MarkDynamic();
            if (s_meshIdx < s_meshPool.Count) s_meshPool[s_meshIdx] = m; else s_meshPool.Add(m);
        }
        s_meshIdx++;
        return m;
    }
    static Material NewGlow()
    {
        if (!UseMeshPool) return Tmp(new Material(s_addBase) { hideFlags = HideFlags.DontSave });
        PoolTick();
        Material m;
        if (s_glowIdx < s_glowPool.Count && s_glowPool[s_glowIdx] != null) m = s_glowPool[s_glowIdx];
        else
        {
            m = new Material(s_addBase) { hideFlags = HideFlags.DontSave };
            if (s_glowIdx < s_glowPool.Count) s_glowPool[s_glowIdx] = m; else s_glowPool.Add(m);
        }
        s_glowIdx++;
        return m;
    }
    static readonly List<Vector3> s_tv = new List<Vector3>(4096), s_tn = new List<Vector3>(4096);
    static readonly List<int> s_tt = new List<int>(16384);
    static float[] s_cos = new float[0], s_sin = new float[0];
    static int s_cosSides = -1;

    static Material s_addBase;
    /// <summary>光る線の材質（足し算で光る。色を 0 に近づけると消える＝黒くならない）。</summary>
    public static Material GlowMat(Color c)
    {
        if (s_addBase == null)
        {
            var m0 = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { hideFlags = HideFlags.DontSave };
            m0.SetFloat("_Surface", 1f); m0.SetFloat("_Blend", 2f);
            m0.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m0.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m0.SetFloat("_ZWrite", 0f); m0.SetFloat("_Cull", 0f);
            m0.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m0.renderQueue = 3050;
            m0.SetTexture("_BaseMap", Texture2D.whiteTexture);
            s_addBase = m0;
        }
        var gm = NewGlow();
        gm.SetColor("_BaseColor", c);
        return gm;
    }

    static Material s_haloMat;
    static Texture2D s_haloTex;
    /// <summary>光のにじみの板（カメラへ向けるのは撮るとき）。名前は "halo"。</summary>
    public static void Halo(Transform root, Vector3 pos, float size, Color col)
    {
        if (s_haloTex == null)
        {
            s_haloTex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float dx = (x - 31.5f) / 31.5f, dy = (y - 31.5f) / 31.5f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d); a = a * a * (0.6f + 0.4f * a);
                s_haloTex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
            s_haloTex.Apply();
        }
        if (s_haloMat == null)
        {
            var hb = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { hideFlags = HideFlags.DontSave };
            hb.SetFloat("_Surface", 1f); hb.SetFloat("_Blend", 2f);
            hb.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            hb.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            hb.SetFloat("_ZWrite", 0f); hb.SetFloat("_Cull", 0f);
            hb.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            hb.renderQueue = 3100;
            hb.SetTexture("_BaseMap", s_haloTex);
            s_haloMat = hb;
        }
        Material m;
        if (UseMeshPool)
        {
            PoolTick();
            if (s_haloIdx < s_haloPool.Count && s_haloPool[s_haloIdx] != null) m = s_haloPool[s_haloIdx];
            else { m = new Material(s_haloMat) { hideFlags = HideFlags.DontSave }; if (s_haloIdx < s_haloPool.Count) s_haloPool[s_haloIdx] = m; else s_haloPool.Add(m); }
            s_haloIdx++;
        }
        else m = Tmp(new Material(s_haloMat) { hideFlags = HideFlags.DontSave });
        m.SetColor("_BaseColor", col);
        Mesh q;
        if (UseMeshPool && s_haloQuad != null) q = s_haloQuad;
        else
        {
            q = new Mesh { name = "halo", hideFlags = HideFlags.DontSave };
            q.SetVertices(new List<Vector3> { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) });
            q.SetUVs(0, new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
            q.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0); q.RecalculateNormals(); q.RecalculateBounds();
            if (UseMeshPool) s_haloQuad = q; else Tmp(q);
        }
        var go = MeshObj(root, "halo", q, m);
        go.transform.position = pos;
        go.transform.localScale = Vector3.one * size;
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    public static void Ring(Transform root, Vector3 c, Vector3 n, float r, float thick, Color col)
    {
        Vector3 a1 = Vector3.Cross(n, Vector3.up); if (a1.sqrMagnitude < 1e-4f) a1 = Vector3.right; a1.Normalize();
        Vector3 a2 = Vector3.Cross(n, a1);
        var pts = new List<Vector3>();
        for (int k = 0; k <= 72; k++) { float a = k / 72f * Mathf.PI * 2f; pts.Add(c + (a1 * Mathf.Cos(a) + a2 * Mathf.Sin(a)) * r * (1f + 0.04f * Mathf.Sin(a * 7f))); }
        MeshObj(root, "ring", Tube(pts, t => thick, 6, false), GlowMat(col));
    }

    // ------------------------------------------------------------------ 形の部品
    public static GameObject MeshObj(Transform parent, string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.renderingLayerMask = renderingLayerMask;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return go;
    }

    /// <summary>折れ線に沿った管。radius(t) で太さ。</summary>
    public static Mesh Tube(IList<Vector3> pts, System.Func<float, float> radius, int sides = 8, bool capTip = true)
    {
        int n = pts.Count;
        var v = s_tv; var nr = s_tn; var tri = s_tt;
        v.Clear(); nr.Clear(); tri.Clear();
        if (s_cosSides != sides)
        {
            s_cosSides = sides;
            if (s_cos.Length < sides + 1) { s_cos = new float[sides + 1]; s_sin = new float[sides + 1]; }
            for (int k = 0; k <= sides; k++) { float a = k / (float)sides * Mathf.PI * 2f; s_cos[k] = Mathf.Cos(a); s_sin[k] = Mathf.Sin(a); }
        }
        Vector3 t0 = (pts[1] - pts[0]).normalized;
        Vector3 nrm = Vector3.Cross(t0, Mathf.Abs(t0.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        for (int i = 0; i < n; i++)
        {
            Vector3 tg = (pts[Mathf.Min(n - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]).normalized;
            nrm = Vector3.ProjectOnPlane(nrm, tg).normalized;
            if (nrm.sqrMagnitude < 1e-6f) nrm = Vector3.Cross(tg, Vector3.up).normalized;
            Vector3 bn = Vector3.Cross(tg, nrm);
            float rr = radius(i / (float)(n - 1));
            Vector3 pi = pts[i];
            for (int s = 0; s <= sides; s++)
            {
                Vector3 d = nrm * s_cos[s] + bn * s_sin[s];
                v.Add(pi + d * rr); nr.Add(d);
            }
        }
        for (int i = 0; i < n - 1; i++)
            for (int s = 0; s < sides; s++)
            {
                int a = i * (sides + 1) + s, b = a + 1, c = a + sides + 1, d = c + 1;
                tri.Add(a); tri.Add(b); tri.Add(c); tri.Add(b); tri.Add(d); tri.Add(c);
            }
        if (capTip)
        {
            int tip = v.Count;
            Vector3 tg = (pts[n - 1] - pts[n - 2]).normalized;
            v.Add(pts[n - 1] + tg * radius(1f)); nr.Add(tg);
            int last = (n - 1) * (sides + 1);
            for (int s = 0; s < sides; s++) { tri.Add(last + s); tri.Add(last + s + 1); tri.Add(tip); }
        }
        var m = NewMesh("tube");
        if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(v); m.SetNormals(nr); m.SetTriangles(tri, 0); m.RecalculateBounds();
        return m;
    }

    /// <summary>
    /// 花びら 1 枚。base から dir へ長さ L、out の側へ反り返る（curl ラジアン）、cup で内側へくぼむ。
    /// inner 面と outer 面で材質を分けるため、表と裏を別のメッシュで返す。
    /// </summary>
    // ── 花びらのモデル（2026-11-05 Tripo で作った SpellEater_Petal）。入っていれば、手続きの花びらの代わりに使う ──
    /// <summary>花びらのモデルのメッシュ。モデルの座標: 付け根が +Z の端、そこから -Z へ伸びて先が +Y へ反り上がる鉤。内側（歯の側）が +Y。</summary>
    public static Mesh PetalModelMesh;
    public static Material PetalModelMaterial;
    /// <summary>モデルの付け根の点・付け根から先までの長さ・幅（モデルの単位）。</summary>
    public static Vector3 PetalModelBase = new Vector3(0f, 0.15f, 0.47f);
    public static float PetalModelLength = 0.95f, PetalModelWidth = 0.54f;
    /// <summary>反り（curl）→ 付け根の開き角（ラジアン）: a + b × curl。</summary>
    public static float PetalHingeA = 0.35f, PetalHingeB = 0.4f;
    static readonly Color PetalModelBaseColor = Color.white;

    static void PetalFromModel(Transform parent, Vector3 basePos, Vector3 dir, Vector3 outN, float L, float W, float curl)
    {
        float th = PetalHingeA + PetalHingeB * curl;
        Vector3 fwd = dir * Mathf.Cos(th) + outN * Mathf.Sin(th);          // モデルの -Z（伸びる向き）
        Vector3 nrm = -dir * Mathf.Sin(th) + outN * Mathf.Cos(th);         // 外向きの面
        Quaternion rot = Quaternion.LookRotation(-fwd, -nrm);               // モデルの +Y（内側）を喉の側へ
        var scale = new Vector3(W / PetalModelWidth, L / PetalModelLength, L / PetalModelLength);
        var go = MeshObj(parent, "petal_model", PetalModelMesh, PetalModelMaterial);
        go.transform.rotation = rot;
        go.transform.localScale = scale;
        go.transform.position = basePos - rot * Vector3.Scale(PetalModelBase, scale);
    }

    public static void Petal(Transform parent, Vector3 basePos, Vector3 dir, Vector3 outN, float L, float W, float curl, float cup, int teeth, float tipCurl = 0f)
    {
        if (PetalModelMesh != null && PetalModelMaterial != null)
        {
            PetalFromModel(parent, basePos, dir, outN, L, W, curl);
            return;
        }
        int nu = 14, nv = 9;
        Vector3 side = Vector3.Cross(dir, outN).normalized;
        var outer = new List<Vector3>(); var inner = new List<Vector3>(); var tri = new List<int>(); var triR = new List<int>();
        System.Func<float, float, Vector3> P = (u, w) =>
        {
            float ang = curl * u + tipCurl * u * u * u;
            // 中心線: 反り返る弧
            Vector3 c = basePos;
            // 弧を数値で積分（段数が少ないので十分）
            int steps = 12; float du = u / steps;
            for (int k = 0; k < steps; k++) { float a = curl * (k + 0.5f) * du + tipCurl * Mathf.Pow((k + 0.5f) * du, 3f); c += (dir * Mathf.Cos(a) + outN * Mathf.Sin(a)) * L * du; }
            Vector3 nrmHere = -dir * Mathf.Sin(ang) + outN * Mathf.Cos(ang);
            float width = W * Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Clamp01(u), 0.75f)) * (u < 0.02f ? 0.35f : 1f) + W * 0.18f * (1f - u);
            width *= 0.5f;
            // 先は尖らせる
            width *= Mathf.Lerp(1f, 0.15f, Mathf.SmoothStep(0.75f, 1f, u));
            return c + side * w * width - nrmHere * cup * W * 0.5f * (1f - w * w);
        };
        for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= nv; j++)
            {
                float u = i / (float)nu, w = j / (float)nv * 2f - 1f;
                Vector3 p = P(u, w);
                outer.Add(p);
            }
        for (int i = 0; i < nu; i++)
            for (int j = 0; j < nv; j++)
            {
                int a = i * (nv + 1) + j, b = a + 1, c = a + nv + 1, d = c + 1;
                tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d);
            }
        // 厚み: 内側の面を少しずらす
        var mo = Tmp(new Mesh { name = "petal_out", hideFlags = HideFlags.DontSave });
        mo.SetVertices(outer); mo.SetTriangles(tri, 0); mo.RecalculateNormals(); mo.RecalculateBounds();
        var norms = mo.normals;
        for (int k = 0; k < outer.Count; k++) inner.Add(outer[k] - norms[k] * 0.012f);
        for (int k = 0; k < tri.Count; k += 3) { triR.Add(tri[k]); triR.Add(tri[k + 2]); triR.Add(tri[k + 1]); }
        var mi = Tmp(new Mesh { name = "petal_in", hideFlags = HideFlags.DontSave });
        mi.SetVertices(inner); mi.SetTriangles(triR, 0); mi.RecalculateNormals(); mi.RecalculateBounds();
        MeshObj(parent, "petal_outer", mo, s_body);
        MeshObj(parent, "petal_inner", mi, s_inner);
        // 歯: 内側の付け根寄りに並ぶ小さな棘（中心線の内側、両縁に沿って）
        for (int k = 0; k < teeth; k++)
        {
            float u = Mathf.Lerp(0.12f, 0.62f, k / Mathf.Max(1f, teeth - 1f));
            float w = (k % 2 == 0 ? 0.55f : -0.55f);
            Vector3 p = P(u, w);
            Vector3 pn = P(u + 0.01f, w) - p;
            Vector3 nIn = -Vector3.Cross(pn.normalized, side).normalized;
            // 歯は内側（喉の方）へ向けて生える
            Vector3 toward = (-outN * 0.7f + dir * 0.2f).normalized;
            float h = 0.075f * Mathf.Lerp(1.2f, 0.7f, u);
            var tp = new List<Vector3> { p, p + toward * h * 0.5f, p + toward * h };
            MeshObj(parent, "tooth", Tube(tp, t => Mathf.Lerp(0.018f, 0.001f, t), 6), s_teeth);
        }
    }

    // ------------------------------------------------------------------ 状態
    /// <summary>前腕の巻きつき（全部の状態で出す）。elbow→wrist。</summary>
    public static void ArmWrap(Transform root, Vector3 elbow, Vector3 wrist, int count, float turns, float rad)
    {
        Vector3 ax = (wrist - elbow).normalized;
        Vector3 a1 = Vector3.Cross(ax, Vector3.up).normalized; if (a1.sqrMagnitude < 1e-4f) a1 = Vector3.right;
        Vector3 a2 = Vector3.Cross(ax, a1);
        for (int i = 0; i < count; i++)
        {
            var pts = new List<Vector3>();
            float ph = i * Mathf.PI * 2f / count;
            for (int k = 0; k <= 40; k++)
            {
                float t = k / 40f;
                float a = ph + turns * Mathf.PI * 2f * t;
                float rr = rad * (1f + 0.15f * Mathf.Sin(t * 9f + i));
                pts.Add(Vector3.Lerp(elbow, wrist, t) + (a1 * Mathf.Cos(a) + a2 * Mathf.Sin(a)) * rr);
            }
            MeshObj(root, "armwrap", Tube(pts, t => Mathf.Lerp(0.008f, 0.013f, t) * (t < 0.08f ? t / 0.08f + 0.2f : 1f), 6), s_body);
        }
    }

    public static GameObject Build(int state, Frame h, Vector3 elbow, Vector3 wrist, Vector3 magicPos, float magicR)
    {
        if (s_body == null) InitMaterials();
        var root = new GameObject("DrainMaw_State" + state) { hideFlags = HideFlags.DontSave };
        ArmWrap(root.transform, elbow, wrist, 4, 1.6f, 0.042f);

        if (state == 0)
        {
            // 手の甲の閉じたつぼみ（寝ている寄生生物の頭）
            Vector3 back = h.o - h.u * 0.02f + h.f * 0.01f;
            Vector3 budAxis = (h.f * 0.4f - h.u * 0.9f).normalized;   // 手の甲から外へ
            Vector3 c = back + budAxis * 0.06f;
            for (int k = 0; k < 5; k++)
            {
                float a = k * Mathf.PI * 2f / 5f;
                Vector3 outN = Quaternion.AngleAxis(a * Mathf.Rad2Deg, budAxis) * Vector3.Cross(budAxis, h.r).normalized;
                Petal(root.transform, back + outN * 0.02f, budAxis, outN, 0.17f, 0.13f, -0.6f, 0.65f, 0);
            }
            return root;
        }

        // ------------------- ラッパ（構え・噛みつく・閉じて噛む で共通の胴）
        bool lunge = state == 2;
        bool ab = state >= 4;
        var A = AbsorbOpt;
        float L = ab ? A.length : lunge ? Mathf.Max(0.8f, Vector3.Distance(h.o, magicPos) - 0.28f) : 0.78f;
        float R0 = 0.035f, R1 = lunge ? 0.33f : 0.36f;
        int N = 14;
        float prof = lunge || (ab && A.length > 1.1f) ? 3.4f : 1.7f;    // 伸びた首は口の手前まで細い
        System.Func<float, float> R = t => Mathf.Lerp(R0, R1, Mathf.Pow(t, prof)) * (lunge ? 1f + 0.35f * Mathf.Exp(-Mathf.Pow((t - 0.12f) / 0.08f, 2f)) : 1f);
        Vector3 start = wrist;
        Vector3 mouth = h.o + h.f * L;
        float bulgeAt = ab ? A.bulgeAt : state == 3 ? 0.35f : -1f;   // 飲み込んだふくらみ
        float bulgeAmp = ab ? A.bulgeAmp : 0.55f;
        System.Func<float, float> Rb = t => R(t) * (bulgeAt >= 0f ? 1f + bulgeAmp * Mathf.Exp(-Mathf.Pow((t - bulgeAt) / 0.11f, 2f)) : 1f);
        for (int i = 0; i < N; i++)
        {
            float ph = i * Mathf.PI * 2f / N;
            float dirSign = (i % 2 == 0) ? 1f : -1f;      // 半分は右巻き、半分は左巻き → 編んだ格子
            var pts = new List<Vector3>();
            for (int k = 0; k <= 48; k++)
            {
                float t = k / 48f;
                float a = ph + dirSign * (lunge ? 1.1f : 0.55f) * Mathf.PI * 2f * t;
                // 編み目: 交差する所で内外へ少しずらす
                float weave = 0.06f * Mathf.Sin(t * 14f + (dirSign > 0 ? 0f : Mathf.PI) + i * 0.4f);
                Vector3 axisP = Vector3.Lerp(start, h.o, Mathf.Clamp01(t * 6f)) + h.f * (L * t);
                Vector3 radial = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                pts.Add(axisP + radial * Rb(t) * (1f + weave));
            }
            float thick = (i % 3 == 0) ? 1.25f : 1f;
            MeshObj(root.transform, "strand", Tube(pts, t => Mathf.Lerp(0.024f, 0.017f, t) * thick, 7), s_body);
            if (ab && A.glowTo > A.glowFrom)
            {
                // 魔法の色が触手の中を手へ運ばれる（光る区間だけ、少し太い光の管を重ねる）
                int a0 = Mathf.Clamp(Mathf.RoundToInt(A.glowFrom * 48f), 0, 47), a1 = Mathf.Clamp(Mathf.RoundToInt(A.glowTo * 48f), a0 + 1, 48);
                var seg = pts.GetRange(a0, a1 - a0 + 1);
                if (seg.Count >= 2)
                    MeshObj(root.transform, "strandGlow", Tube(seg, t => Mathf.Lerp(0.014f, 0.009f, t) * thick * (0.5f + 0.7f * Mathf.Sin(Mathf.PI * t)), 6), GlowMat(new Color(1f, 0.42f, 0.08f, 1f)));
            }
        }
        // 膜（触手の間に張った水かき。内側に少し沈める）
        {
            int rings = 30, sides = 40;
            var v = new List<Vector3>(); var tri = new List<int>();
            for (int k = 0; k <= rings; k++)
            {
                float t = k / (float)rings;
                Vector3 axisP = Vector3.Lerp(start, h.o, Mathf.Clamp01(t * 6f)) + h.f * (L * t);
                for (int s = 0; s <= sides; s++)
                {
                    float a = s / (float)sides * Mathf.PI * 2f;
                    v.Add(axisP + (h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a)) * Rb(t) * 0.93f);
                }
            }
            for (int k = 0; k < rings; k++) for (int s = 0; s < sides; s++)
            {
                int a = k * (sides + 1) + s, b = a + 1, c = a + sides + 1, d = c + 1;
                tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d);
            }
            var m = Tmp(new Mesh { name = "web", hideFlags = HideFlags.DontSave });
            m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            MeshObj(root.transform, "web", m, s_dark);
        }
        // 喉（今の紫の渦）
        if (throatMat != null && state != 3 && !(ab && A.petals == 2))
        {
            var q = MeshObj(root.transform, "throat", BuildDisc(), throatMat);
            q.transform.position = mouth - h.f * 0.05f;
            q.transform.rotation = Quaternion.LookRotation(-h.f, h.u);
            q.transform.localScale = Vector3.one * R1 * 1.9f;
        }
        // 縁の紫の光る輪（細い）
        {
            var pts = new List<Vector3>();
            for (int k = 0; k <= 64; k++) { float a = k / 64f * Mathf.PI * 2f; pts.Add(mouth + (h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a)) * R1 * 0.98f); }
            MeshObj(root.transform, "rimglow", Tube(pts, t => 0.015f, 6, false), s_glow);
        }

        // ------------------- 花びら 5 枚
        int P = 5;
        for (int k = 0; k < P; k++)
        {
            float a = (k + 0.15f) * Mathf.PI * 2f / P;
            Vector3 radial = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
            Vector3 basePos = mouth + radial * R1 * 0.95f - h.f * 0.03f;
            float big = k == 1 ? 1.22f : 1f;             // 1 枚だけ大きい（非対称）
            if (ab && A.petals == 0) { Petal(root.transform, basePos, h.f, radial, 0.46f * big, 0.40f * big, 1.75f, 0.7f, 8, 0.5f); continue; }
            if (ab && A.petals == 3) { Petal(root.transform, basePos, h.f, radial, 0.52f * big, 0.46f * big, 2.3f, 0.6f, 8, 0.6f); continue; }
            if (ab && A.petals == 2)
            {
                Petal(root.transform, basePos, (h.f * 0.75f + radial * 0.3f).normalized, radial, 0.56f * big, 0.48f * big, -1.95f, 0.75f, 0, -0.6f);
                continue;
            }
            if (state == 1)
            {
                // 開いて外へ反り返る
                Petal(root.transform, basePos, h.f, radial, 0.46f * big, 0.40f * big, 1.75f, 0.7f, 8, 0.5f);
            }
            else if (state == 2)
            {
                // 口ごと噛みつく: 花びらが顎になって、魔法を前から挟み込む途中（半分閉じた形）
                Vector3 jawDir = (h.f * 0.75f + radial * 0.65f).normalized;
                Petal(root.transform, basePos, jawDir, radial, 0.50f * big, 0.42f * big, -1.35f, 0.8f, 9, -0.5f);
            }
            else
            {
                // 閉じたつぼみ: 花びらが前で合わさって、中の魔法を包む
                Vector3 inward = -radial;
                Petal(root.transform, basePos, (h.f * 0.75f + radial * 0.3f).normalized, radial, 0.56f * big, 0.48f * big, -1.95f, 0.75f, 0, -0.6f);
            }
        }
        // 閉じたつぼみの中の、魔法の光る芯（花びらの隙間から漏れて見える）
        float coreK = ab ? (A.petals == 2 ? A.leak : 0f) : (state == 3 ? 1f : 0f);
        if (coreK > 0f)
        {
            var sph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var mesh = sph.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(sph);
            Vector3 cp = mouth + h.f * 0.14f;
            var c2 = new Color(1f, 0.85f, 0.55f, 1f);
            var hot = MeshObj(root.transform, "coreHot", mesh, GlowMat(c2));
            hot.transform.position = cp;
            hot.transform.localScale = Vector3.one * 0.14f;
            Halo(root.transform, cp, 0.75f * coreK, new Color(1f, 0.45f, 0.1f, 0.9f));
            Halo(root.transform, cp, 0.35f * coreK, new Color(1f, 0.75f, 0.4f, 0.9f));
        }
        // 噛みつく: 細い触手が縁から魔法へ巻きつく
        if (state == 2)
        {
            for (int k = 0; k < 6; k++)
            {
                float a = k * Mathf.PI * 2f / 6f + 0.3f;
                Vector3 radial = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                Vector3 b = mouth + radial * R1 * 0.85f;
                Vector3 axis = Vector3.Cross(h.f, radial).normalized;
                var pts = new List<Vector3>();
                // 魔法へ伸びて、表面をらせんに巻く
                Vector3 start2 = magicPos + (radial * 0.8f - h.f * 0.5f).normalized * magicR * 1.08f;
                for (int s = 0; s <= 20; s++) { float t = s / 20f; pts.Add(VenomTendril.Bez(b, b + h.f * 0.3f + radial * 0.15f, start2 - h.f * 0.2f + radial * 0.25f, start2, t)); }
                for (int s = 1; s <= 24; s++)
                {
                    float t = s / 24f;
                    Vector3 d = Quaternion.AngleAxis(150f * t, axis) * (start2 - magicPos).normalized;
                    pts.Add(magicPos + d * magicR * 1.06f);
                }
                MeshObj(root.transform, "wrap", Tube(pts, t => Mathf.Lerp(0.011f, 0.004f, t), 6), s_body);
            }
        }
        if (ab)
        {
            if (A.bulgeAt >= 0f)
            {
                // 飲んだふくらみの中の光
                Vector3 bp = Vector3.Lerp(start, h.o, Mathf.Clamp01(A.bulgeAt * 6f)) + h.f * (L * A.bulgeAt);
                Halo(root.transform, bp, Mathf.Max(0.25f, Rb(A.bulgeAt) * 4f), new Color(1f, 0.45f, 0.1f, 0.85f));
            }
            if (A.armGlow > 0f)
            {
                // 前腕の巻きつきに魔法の色が灯る（持っている印）
                Vector3 ax = (wrist - elbow).normalized;
                Vector3 b1 = Vector3.Cross(ax, Vector3.up).normalized; Vector3 b2 = Vector3.Cross(ax, b1);
                for (int i = 0; i < 4; i++)
                {
                    var pts = new List<Vector3>();
                    float ph = i * Mathf.PI * 2f / 4;
                    for (int k = 0; k <= 40; k++) { float t = k / 40f; float a = ph + 1.6f * Mathf.PI * 2f * t; pts.Add(Vector3.Lerp(elbow, wrist, t) + (b1 * Mathf.Cos(a) + b2 * Mathf.Sin(a)) * 0.045f * (1f + 0.15f * Mathf.Sin(t * 9f + i))); }
                    var c = fireGlow * A.armGlow; c.a = 1f;
                    MeshObj(root.transform, "armGlow", Tube(pts, t => 0.006f, 5, false), GlowMat(c));
                }
            }
            if (A.ringRadius > 0f)
            {
                Vector3 rc = A.ringAtMouth ? mouth + h.f * 0.15f : wrist;
                Ring(root.transform, rc, h.f, A.ringRadius, 0.005f, new Color(1.6f, 0.5f, 3.4f, 1f));
            }
            if (A.puff > 0f)
            {
                // 紫の息: 口の前に、外へ広がる短い筋
                for (int k = 0; k < 16; k++)
                {
                    float a = k / 16f * Mathf.PI * 2f;
                    Vector3 rad = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                    Vector3 p0 = mouth + h.f * 0.12f + rad * R1 * 0.5f;
                    var sp = new List<Vector3> { p0, p0 + (rad * 0.8f + h.f * 0.6f).normalized * 0.18f * A.puff, p0 + (rad + h.f * 0.4f).normalized * 0.34f * A.puff };
                    MeshObj(root.transform, "puff", Tube(sp, t => 0.012f * (1f - t), 5), GlowMat(new Color(1.8f, 0.7f, 3.4f, 1f)));
                }
            }
        }
        return root;
    }

    static Mesh s_disc;
    public static Mesh BuildDisc()
    {
        if (s_disc != null) return s_disc;
        var m = new Mesh { name = "disc", hideFlags = HideFlags.DontSave };
        var v = new List<Vector3> { Vector3.zero }; var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) }; var tri = new List<int>();
        for (int s = 0; s <= 48; s++) { float a = s / 48f * Mathf.PI * 2f; v.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 0.5f); uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f)); }
        for (int s = 1; s <= 48; s++) { tri.Add(0); tri.Add(s + 1); tri.Add(s); }
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
        s_disc = m; return m;
    }
}
