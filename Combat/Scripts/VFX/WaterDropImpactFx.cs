using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 水の当たりのエフェクト（2026-10-22 本人「水面に水滴が落ちた時みたいなエフェクトをヒットエフェクトにしたい」）。
/// 当たった点に「見えない水面」を置き、そこへ雫が落ちたときの姿を一瞬で見せる:
///   ① 水面が一瞬白く光る（落ちた瞬間）
///   ② 波紋の輪が 3 重に、少しずつ遅れて広がり薄れていく（細く明るい縁）
///   ③ 王冠（クラウン）: 輪の縁から雫が外へ・上へ跳ね、重力で落ちる
///   ④ 跳ね返りの柱: 中心から雫の粒が 1 本の柱のように跳ね上がる
/// 水面は当たった向きとカメラの間の向きに立てる（真横から見ても輪が細くなりすぎない）。
/// 水の突進の当たり（<see cref="WindRushFx.PlayImpact"/> の水）と、水の鉱石の剣の当たりで使う。
/// </summary>
public sealed class WaterDropImpactFx : MonoBehaviour
{
    static Texture2D s_ringTex, s_dotTex;
    static Material s_ringMat, s_flashMat, s_dropMat;
    static Mesh s_quad;

    sealed class Ring { public Transform t; public MeshRenderer r; public float delay, life, from, to, age, alpha = 1f; public Color tint = new Color(0.45f, 0.8f, 1.1f); public MaterialPropertyBlock mpb; }
    readonly List<Ring> _rings = new List<Ring>(4);
    Ring _flash;
    float _age;

    bool _fire;

    /// <summary>
    /// 炎の版（2026-10-22 本人「炎もそんな感じのをつけたい」）: 同じ縦の面に、橙の衝撃の輪が広がり、
    /// 縁から炎の壁（DIMAZE/FireShell の王冠）が噴き上がって先から燃え尽き、火の粉が舞い上がる。
    /// </summary>
    public static void PlayFire(Vector3 point, Vector3 hitDir, float size = 1f)
    {
        if (!Ensure()) return;
        var go = new GameObject("FireBurstImpact");
        go.transform.position = point;
        var fx = go.AddComponent<WaterDropImpactFx>();
        fx._fire = true;
        fx.Build(point, hitDir, Mathf.Max(0.3f, size));
        Destroy(go, 2.2f);
    }

    public static void Play(Vector3 point, Vector3 hitDir, float size = 1f)
    {
        if (!Ensure()) return;
        var go = new GameObject("WaterDropImpact");
        go.transform.position = point;
        var fx = go.AddComponent<WaterDropImpactFx>();
        fx.Build(point, hitDir, Mathf.Max(0.3f, size));
        Destroy(go, 2.2f);
    }

    void Build(Vector3 point, Vector3 hitDir, float s)
    {
        Vector3 d = hitDir.sqrMagnitude > 1e-6f ? hitDir.normalized : Vector3.forward;
        Camera cam = Camera.main;
        Vector3 toCam = cam != null ? (cam.transform.position - point).normalized : -d;
        // 水面の法線: 当たった向きの逆とカメラ向きの間（カメラ寄り）
        // 水面は縦に立てる（2026-10-22 本人「ちゃんと縦になるように」）: 法線は当たった向きの逆を水平にしたもの
        Vector3 n = -d; n.y = 0f;
        if (n.sqrMagnitude < 1e-4f) { n = toCam; n.y = 0f; }
        if (n.sqrMagnitude < 1e-4f) n = Vector3.forward;
        n.Normalize();
        Quaternion face = Quaternion.LookRotation(-n, Vector3.up);   // Quad の表（-Z 向き）を当たってきた側へ

        _flash = MakeRing(face, s_flashMat, 0f, 0.12f, 0.2f * s, 0.9f * s);
        _flash.tint = _fire ? new Color(1.6f, 1.0f, 0.45f) : new Color(0.8f, 0.95f, 1.1f);
        // 波紋の内側の水面（うっすら青い円が広がって消える）
        var surface = MakeRing(face, s_flashMat, 0.0f, 0.5f, 0.3f * s, 1.6f * s);
        surface.tint = _fire ? new Color(1f, 0.3f, 0.04f) : new Color(0.15f, 0.45f, 1f); surface.alpha = _fire ? 0.3f : 0.35f;
        _rings.Add(surface);
        _rings.Add(MakeRing(face, s_ringMat, 0.00f, 0.55f, 0.15f * s, 1.5f * s));
        // 立ち上がる水の壁（王冠）: 1 枚目の波紋の縁から水が当たってきた側へ立ち、ギザギザの先から雫がちぎれる
        BuildCrown(face, s);
        _rings.Add(MakeRing(face, s_ringMat, 0.08f, 0.6f, 0.1f * s, 1.15f * s));
        _rings.Add(MakeRing(face, s_ringMat, 0.17f, 0.6f, 0.08f * s, 0.8f * s));
        if (_fire)
            for (int i = 1; i < _rings.Count; i++) _rings[i].tint = new Color(1.3f, 0.55f, 0.12f);

        // 雫（王冠と柱）
        var pgo = new GameObject("Drops");
        pgo.transform.SetParent(transform, false);
        var ps = pgo.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = false; m.playOnAwake = false;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startSpeed = 0f; m.gravityModifier = _fire ? -0.35f : 2.2f; m.maxParticles = 200;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        if (_fire)
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.95f, 0.7f), 0f), new GradientColorKey(new Color(1f, 0.5f, 0.1f), 0.45f), new GradientColorKey(new Color(0.6f, 0.08f, 0.02f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.5f), new GradientAlphaKey(0f, 1f) });
        else
        g.SetKeys(new[] { new GradientColorKey(new Color(0.95f, 0.99f, 1f), 0f), new GradientColorKey(new Color(0.55f, 0.85f, 1f), 0.5f), new GradientColorKey(new Color(0.35f, 0.65f, 1f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var pr = pgo.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = _fire ? s_flashMat : s_dropMat;   // 炎は丸い火の粉
        pr.renderMode = ParticleSystemRenderMode.Stretch;
        pr.velocityScale = 0.05f; pr.lengthScale = 1.3f;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();

        Vector3 right = Vector3.Cross(n, Vector3.up); if (right.sqrMagnitude < 1e-4f) right = Vector3.right; right.Normalize();
        Vector3 upOnPlane = Vector3.Cross(right, n).normalized;
        // ③ 王冠: 輪の縁から外へ、少し水面の外（カメラ側）と上へ
        int crown = 34;
        for (int i = 0; i < crown; i++)
        {
            float a = i / (float)crown * Mathf.PI * 2f + Random.Range(-0.08f, 0.08f);
            Vector3 radial = right * Mathf.Cos(a) + upOnPlane * Mathf.Sin(a);
            var ep = new ParticleSystem.EmitParams
            {
                // 王冠の壁の先（縁の少し外・当たってきた側）からちぎれて飛ぶ
                position = point + radial * 0.4f * s + n * 0.25f * s,
                velocity = (radial * Random.Range(1.6f, 2.8f) + n * Random.Range(1.8f, 3.0f) + Vector3.up * Random.Range(0.8f, 1.6f)) * s,
                startSize = Random.Range(0.05f, 0.09f) * s,
                startLifetime = Random.Range(0.45f, 0.7f),
                applyShapeToPosition = false,
            };
            ps.Emit(ep, 1);
        }
        // ④ 跳ね返りの柱: 中心から水面の外へ、まとまって跳ね上がる
        for (int i = 0; i < 9; i++)
        {
            var ep = new ParticleSystem.EmitParams
            {
                position = point + n * (0.05f * i * s),
                velocity = (n * Random.Range(3.2f, 4.6f) + Vector3.up * Random.Range(1.5f, 2.6f) + Random.insideUnitSphere * 0.3f) * s,
                startSize = Random.Range(0.07f, 0.12f) * s * (1f - i * 0.05f),
                startLifetime = Random.Range(0.55f, 0.8f),
                applyShapeToPosition = false,
            };
            ps.Emit(ep, 1);
        }
        // 細かいしぶき
        for (int i = 0; i < 24; i++)
        {
            Vector3 v = (Random.onUnitSphere + n * 0.8f).normalized;
            var ep = new ParticleSystem.EmitParams
            {
                position = point,
                velocity = v * Random.Range(1.5f, 4f) * s,
                startSize = Random.Range(0.02f, 0.04f) * s,
                startLifetime = Random.Range(0.25f, 0.45f),
                applyShapeToPosition = false,
            };
            ps.Emit(ep, 1);
        }
    }

    Ring MakeRing(Quaternion face, Material mat, float delay, float life, float from, float to)
    {
        var go = new GameObject("Ring");
        go.transform.SetParent(transform, false);
        go.transform.rotation = face;
        go.AddComponent<MeshFilter>().sharedMesh = s_quad;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.enabled = false;
        go.transform.localScale = Vector3.one * from;
        return new Ring { t = go.transform, r = r, delay = delay, life = life, from = from, to = to, mpb = new MaterialPropertyBlock() };
    }

    // ------------------------------------------------------------------ 王冠（立ち上がる水の壁）

    static Mesh s_crownMesh;
    static Material s_crownMat, s_fireCrownMat;
    Transform _crown;
    MeshRenderer _crownR;
    MaterialPropertyBlock _crownMpb;
    float _crownSize;

    void BuildCrown(Quaternion face, float s)
    {
        if (s_crownMesh == null) s_crownMesh = MakeCrownMesh(56);
        if (_fire)
        {
            if (s_fireCrownMat == null)
            {
                ElementCatalog fc = ElementCatalog.Instance;
                if (fc == null || fc.fireShellMaterial == null) return;
                s_fireCrownMat = new Material(fc.fireShellMaterial) { name = "FireCrown (runtime)", hideFlags = HideFlags.DontSave };
                s_fireCrownMat.SetFloat("_UseUVHeight", 1f);
                s_fireCrownMat.SetVector("_FlowAxis", new Vector4(0f, 0f, -1f, 0f));   // 壁の高さ（-Z）へ炎が噴き上がる
                s_fireCrownMat.SetFloat("_Cull", 0f);
                s_fireCrownMat.SetFloat("_NoiseScale", 3.2f);
                s_fireCrownMat.SetFloat("_FlowSpeed", 3.2f);
            }
        }
        else if (s_crownMat == null)
        {
            ElementCatalog cat = ElementCatalog.Instance;
            if (cat == null || cat.armorWaterShellMaterial == null) return;
            s_crownMat = new Material(cat.armorWaterShellMaterial) { name = "WaterCrown (runtime)", hideFlags = HideFlags.DontSave };
            s_crownMat.SetFloat("_Inflate", 0f);
            s_crownMat.SetFloat("_Cull", 0f);          // 両面（壁の内側も外側も見える）
            s_crownMat.SetFloat("_FlowSpeed", 2.4f);
            s_crownMat.SetFloat("_NoiseScale", 3.5f);
            s_crownMat.SetFloat("_Opacity", 0.55f);
            s_crownMat.SetColor("_ShallowColor", new Color(0.12f, 0.55f, 1f, 1f));
            s_crownMat.SetColor("_RimColor", new Color(0.4f, 0.8f, 1.3f, 1f));
            s_crownMat.SetFloat("_Refraction", 0.05f);
        }
        var go = new GameObject("Crown");
        go.transform.SetParent(transform, false);
        go.transform.rotation = face;
        go.AddComponent<MeshFilter>().sharedMesh = s_crownMesh;
        _crownR = go.AddComponent<MeshRenderer>();
        _crownR.sharedMaterial = _fire ? s_fireCrownMat : s_crownMat;
        _crownR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _crownR.receiveShadows = false;
        _crownMpb = new MaterialPropertyBlock();
        _crown = go.transform;
        _crownSize = s;
        go.transform.localScale = Vector3.zero;
    }

    void TickCrown()
    {
        if (_crown == null) return;
        const float Life = 0.5f;
        float k = Mathf.Clamp01(_age / Life);
        if (k >= 1f) { _crownR.enabled = false; return; }
        // 輪は 1 枚目の波紋と一緒に広がる。高さは一気に立って（0.12 秒）ゆっくり崩れる
        float e = 1f - (1f - k) * (1f - k) * (1f - k);
        float r = Mathf.Lerp(0.15f, 1.25f, e) * _crownSize * 0.5f;
        float up = k < 0.24f ? Mathf.SmoothStep(0f, 1f, k / 0.24f) : Mathf.SmoothStep(1f, 0f, (k - 0.24f) / 0.76f);
        float h = 0.55f * _crownSize * up;
        if (_fire)
        {
            // 炎は噴き上がったまま伸び、先から燃え尽きていく
            up = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k / 0.18f));
            h = 0.75f * _crownSize * up * (1f + k * 0.5f);
            _crownMpb.SetFloat("_Burn", Mathf.Clamp01(k * 1.1f));
        }
        _crown.localScale = new Vector3(r, r, Mathf.Max(0.001f, h));
        _crownMpb.SetFloat("_Intensity", Mathf.Clamp01((1f - k) * 1.4f));
        _crownR.SetPropertyBlock(_crownMpb);
    }

    /// <summary>
    /// 半径 1・高さ 1 の、上がギザギザの筒（王冠）。底は XY 面の円、高さは -Z（Quad の表と同じ、当たってきた側）。
    /// 上へ行くほど少し外へ開き、ギザギザの先は細く尖る。
    /// </summary>
    static Mesh MakeCrownMesh(int seg)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i / (float)seg * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            // ギザギザ: 9 本の尖りと、その間の低い所
            float spike = Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 4.5f)), 6f);
            float h = 0.45f + 0.55f * spike;
            float flare = 1f + 0.35f * h;
            verts.Add(radial);
            verts.Add(new Vector3(radial.x * flare, radial.y * flare, -h));
            norms.Add(radial); norms.Add(radial);
            uvs.Add(new Vector2(i / (float)seg, 0f)); uvs.Add(new Vector2(i / (float)seg, h));   // v = 高さ（炎の燃え尽き用）
        }
        for (int i = 0; i < seg; i++)
        {
            int b = i * 2;
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b + 1); tris.Add(b + 3); tris.Add(b + 2);
        }
        var m = new Mesh { name = "WaterCrown" };
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }

    void Update()
    {
        _age += Time.deltaTime;
        TickCrown();
        Tick(_flash, 2.2f);
        foreach (Ring r in _rings) Tick(r, 1.6f);
    }

    static void Tick(Ring g, float hdr)
    {
        if (g == null || g.t == null) return;
        float u = (Time.deltaTime > 0f ? (g.age += Time.deltaTime) : g.age) - g.delay;
        if (u < 0f) { g.r.enabled = false; return; }
        float k = Mathf.Clamp01(u / g.life);
        if (k >= 1f) { g.r.enabled = false; return; }
        g.r.enabled = true;
        float e = 1f - (1f - k) * (1f - k) * (1f - k);          // 速く広がって、ゆっくり止まる
        g.t.localScale = Vector3.one * Mathf.Lerp(g.from, g.to, e);
        float a = (1f - k) * (1f - k);
        g.mpb.SetColor("_BaseColor", new Color(g.tint.r * hdr, g.tint.g * hdr, g.tint.b * hdr, a * g.alpha));
        g.r.SetPropertyBlock(g.mpb);
    }

    static bool Ensure()
    {
        if (s_ringMat != null && s_dropMat != null && s_quad != null) return true;
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || cat.particleAdditive == null) return false;
        if (s_quad == null) s_quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        if (s_ringTex == null) s_ringTex = MakeRingTex(128);
        if (s_dotTex == null) s_dotTex = MakeDotTex(64);
        s_ringMat = MakeMat(cat.particleAdditive, s_ringTex, "WaterRipple (runtime)");
        s_flashMat = MakeMat(cat.particleAdditive, s_dotTex, "WaterDropFlash (runtime)");
        s_dropMat = cat.waterDropletTexture != null ? MakeMat(cat.particleAdditive, cat.waterDropletTexture, "WaterDrop (runtime)") : s_flashMat;
        return true;
    }

    static Material MakeMat(Material src, Texture tex, string name)
    {
        var m = new Material(src) { name = name, hideFlags = HideFlags.DontSave };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        return m;
    }

    /// <summary>細く明るい縁の輪（外側はくっきり、内側へ少しにじむ＝波紋の盛り上がり）。</summary>
    static Texture2D MakeRingTex(int N)
    {
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WaterRippleRing" };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float outer = Mathf.Clamp01(1f - Mathf.Abs(d - 0.9f) / 0.035f);
                float inner = Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.12f) * 0.25f;
                float a = Mathf.Clamp01(outer + inner) * (d < 0.97f ? 1f : 0f);
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
        t.SetPixels(px); t.Apply();
        return t;
    }

    static Texture2D MakeDotTex(int N)
    {
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WaterDropFlash" };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d); a = a * a;
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
        t.SetPixels(px); t.Apply();
        return t;
    }
}
