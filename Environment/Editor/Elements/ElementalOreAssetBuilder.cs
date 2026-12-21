using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 属性鉱石の素材をまとめて作る。DIMAZE > Elements > Build Element Ores
///
/// 作るもの:
///  ・岩と結晶のメッシュ（属性ごとに形が違う。シード固定なので毎回同じ形）
///  ・結晶・岩・粒・稲妻のマテリアル
///  ・鉱石プレハブ 4 つ（Combat/Elements/Prefabs/Ore_*.prefab）
///  ・Resources/Combat/ElementCatalog.asset（数値・アイコン・音・素材の表）
///
/// 何度実行しても同じものに上書きされる。<b>カタログの数値は上書きしない</b>（手で調整した値を守る）。
/// 素材（マテリアル・アイコン・音）の参照だけ入れ直す。
/// </summary>
public static class ElementalOreAssetBuilder
{
    const string Root = "Assets/_Project/RogueAI/Combat/Elements";
    const string GenDir = Root + "/Generated";
    const string PrefabDir = Root + "/Prefabs";
    const string IconDir = Root + "/Icons";
    const string AudioDir = Root + "/Audio";
    const string CatalogPath = "Assets/_Project/RogueAI/Combat/Resources/Combat/ElementCatalog.asset";

    [MenuItem("DIMAZE/Elements/Build Element Ores")]
    public static void BuildAll()
    {
        EnsureFolder(GenDir);
        EnsureFolder(PrefabDir);
        EnsureFolder(Path.GetDirectoryName(CatalogPath).Replace('\\', '/'));
        ConfigureIcons();

        ElementCatalog catalog = LoadOrCreateCatalog();

        Texture2D stripe = SaveTexture("T_Elem_SoftStripe", MakeStripe(16, 64));
        Texture2D rockNoise = SaveTexture("T_Elem_RockNoise", MakeRockNoise(256, 11, 0f));
        Texture2D lavaVeins = SaveTexture("T_Elem_LavaVeins", MakeRockNoise(256, 23, 1f));

        catalog.particleAdditive = CopyMaterial("Assets/_Project/RogueAI/Combat/VFX/Heal/Materials/M_HealDot_Add.mat", "M_Elem_ParticleAdd", null);
        catalog.particleAlpha = CopyMaterial("Assets/_Project/RogueAI/Combat/VFX/Frost/M_FrostPuff.mat", "M_Elem_ParticleAlpha", null);
        catalog.lineAdditive = CopyMaterial("Assets/_Project/RogueAI/Combat/VFX/Heal/Materials/M_HealDot_Add.mat", "M_Elem_Line", stripe);

        catalog.fireVfxSource = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Skills/Prefabs/FX_CFXR_FireBall.prefab");
        catalog.fireFlipbookSource = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Skills/Prefabs/FX_ZZZ_FireBallBody.prefab");
        catalog.fireExplosionPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Combat/VFX/Impact/ZZZ/Fire/VFX_ZZZ_FireExplosion.prefab");

        catalog.oreHitClips = LoadClips(
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Stone_01.wav",
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Stone_02.wav",
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Stone_03.wav",
            "Assets/_Project/RogueAI/Audio/Sound/Impact/Impact_Stone_Wall_1.wav",
            "Assets/_Project/RogueAI/Audio/Sound/Impact/Impact_Stone_Wall_2.wav",
            "Assets/_Project/RogueAI/Audio/Sound/Impact/Impact_Stone_Wall_3.wav");
        catalog.oreCrystalClips = LoadClips(
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Glass_01.wav",
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Glass_02.wav",
            "Assets/_Project/RogueAI/Audio/Environment/SFX_SurfaceImpact_Glass_03.wav");
        catalog.oreClinkClips = catalog.oreCrystalClips;
        catalog.oreBreakClips = LoadClips(
            "Assets/_Project/RogueAI/Audio/SFX/Frost/SFX_FrostShatter_01.wav",
            "Assets/_Project/RogueAI/Audio/SFX/Frost/SFX_FrostShatter_02.wav",
            "Assets/_Project/RogueAI/Audio/SFX/Frost/SFX_FrostShatter_03.wav");
        catalog.absorbClips = LoadClips(
            "Assets/_Project/RogueAI/Audio/Sound/Items/Parts/SFX_Potion_Shimmer_01.wav",
            "Assets/_Project/RogueAI/Audio/Sound/Items/Parts/SFX_Potion_Shimmer_02.wav");

        foreach (ElementKind kind in ElementKinds.All)
        {
            ElementCatalog.Entry e = catalog.Get(kind);
            e.hudIcon = AssetDatabase.LoadAssetAtPath<Sprite>($"{IconDir}/Icon_Elem_{kind}.png");
            e.gainClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/SFX_Elem_Gain_{kind}.wav");
            e.procClip = kind switch
            {
                ElementKind.Thunder => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/SFX_Elem_CritZap.wav"),
                ElementKind.Fire => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/SFX_Elem_Ignite.wav"),
                ElementKind.Poison => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/SFX_Elem_PoisonSplash.wav"),
                _ => null,
            };

            e.breakClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/SFX_Ore_Break_{kind}.wav");
            e.crystalMaterial = BuildCrystalMaterial(kind, e);
            e.rockMaterial = BuildRockMaterial(kind, rockNoise, lavaVeins);
            e.puddleMaterial = kind == ElementKind.Poison ? BuildPuddleMaterial(e) : null;

            BuildOrePrefab(kind, e);
        }

        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[ElementalOreAssetBuilder] 属性鉱石の素材とプレハブを作りました: " + PrefabDir);
    }

    // ── カタログ ───────────────────────────────────────

    static ElementCatalog LoadOrCreateCatalog()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<ElementCatalog>(CatalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<ElementCatalog>();
            catalog.entries = ElementCatalog.CreateDefaultEntries();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }

        // 足りない属性だけ既定値で補う（あるものの数値は触らない）。
        var list = new List<ElementCatalog.Entry>(catalog.entries ?? new ElementCatalog.Entry[0]);
        ElementCatalog.Entry[] defaults = ElementCatalog.CreateDefaultEntries();
        foreach (ElementKind kind in ElementKinds.All)
        {
            if (!list.Exists(x => x != null && x.kind == kind))
                list.Add(defaults[(int)kind]);
        }
        list.RemoveAll(x => x == null);
        list.Sort((a, b) => ((int)a.kind).CompareTo((int)b.kind));
        catalog.entries = list.ToArray();
        return catalog;
    }

    static void ConfigureIcons()
    {
        foreach (ElementKind kind in ElementKinds.All)
        {
            string path = $"{IconDir}/Icon_Elem_{kind}.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                continue;
            if (importer.textureType == TextureImporterType.Sprite && importer.alphaIsTransparency)
                continue;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
    }

    static AudioClip[] LoadClips(params string[] paths)
    {
        var list = new List<AudioClip>();
        foreach (string p in paths)
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
            if (c != null)
                list.Add(c);
            else
                Debug.LogWarning("[ElementalOreAssetBuilder] 音が見つからない: " + p);
        }
        return list.ToArray();
    }

    // ── マテリアル ─────────────────────────────────────

    static Material CopyMaterial(string templatePath, string name, Texture2D texture)
    {
        var template = AssetDatabase.LoadAssetAtPath<Material>(templatePath);
        string path = $"{GenDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (template != null)
        {
            mat.CopyPropertiesFromMaterial(template);
            mat.shader = template.shader;
        }

        if (texture != null && mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", texture);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material LitMaterial(string name)
    {
        string path = $"{GenDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        return mat;
    }

    static void SetTransparent(Material m, bool transparent)
    {
        m.SetFloat("_Surface", transparent ? 1f : 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", transparent ? 5f : 1f);
        m.SetFloat("_DstBlend", transparent ? 10f : 0f);
        m.SetFloat("_SrcBlendAlpha", 1f);
        m.SetFloat("_DstBlendAlpha", transparent ? 10f : 0f);
        m.SetFloat("_ZWrite", transparent ? 0f : 1f);
        if (transparent)
        {
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = 3000;
            m.SetShaderPassEnabled("ShadowCaster", false);
        }
        else
        {
            m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = -1;
            m.SetShaderPassEnabled("ShadowCaster", true);
        }
    }

    static void SetEmission(Material m, Color color, Texture map)
    {
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", color);
        m.SetTexture("_EmissionMap", map);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
    }

    static Material BuildCrystalMaterial(ElementKind kind, ElementCatalog.Entry e)
    {
        Material m = LitMaterial($"M_Elem_Crystal_{kind}");
        bool transparent = kind == ElementKind.Poison || kind == ElementKind.Ice;
        SetTransparent(m, transparent);
        // 色は濃いめに。発光を強くすると白く飛んで、属性の色が読めなくなる。
        Color baseColor = kind == ElementKind.Ice ? Color.Lerp(e.color, Color.white, 0.15f) : e.color * 0.85f;
        baseColor.a = transparent ? 0.65f : 1f;
        m.SetColor("_BaseColor", baseColor);
        m.SetTexture("_BaseMap", null);
        m.SetFloat("_Smoothness", 0.7f);
        m.SetFloat("_EnvironmentReflections", 0f);
        m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        m.SetFloat("_Metallic", 0.05f);
        SetEmission(m, e.color * 0.4f, null);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material BuildRockMaterial(ElementKind kind, Texture2D noise, Texture2D veins)
    {
        Material m = LitMaterial($"M_Elem_Rock_{kind}");
        SetTransparent(m, false);
        m.SetTexture("_BaseMap", noise);
        Color tint;
        float smooth;
        switch (kind)
        {
            case ElementKind.Fire: tint = new Color(0.24f, 0.17f, 0.14f); smooth = 0.15f; break;
            case ElementKind.Poison: tint = new Color(0.2f, 0.17f, 0.24f); smooth = 0.5f; break;
            case ElementKind.Ice: tint = new Color(0.5f, 0.58f, 0.66f); smooth = 0.55f; break;
            default: tint = new Color(0.2f, 0.21f, 0.25f); smooth = 0.2f; break;
        }
        m.SetColor("_BaseColor", tint);
        m.SetFloat("_Smoothness", smooth);
        m.SetFloat("_Metallic", 0f);
        if (kind == ElementKind.Fire)
            SetEmission(m, new Color(1f, 0.38f, 0.08f) * 2.2f, veins);
        else
        {
            m.DisableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.black);
            m.SetTexture("_EmissionMap", null);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material BuildPuddleMaterial(ElementCatalog.Entry e)
    {
        Material m = LitMaterial("M_Elem_Puddle_Poison");
        SetTransparent(m, true);
        Color c = Color.Lerp(e.color * 0.45f, e.accentColor * 0.4f, 0.3f);
        c.a = 0.45f;
        m.SetColor("_BaseColor", c);
        m.SetTexture("_BaseMap", null);
        m.SetFloat("_Smoothness", 0.95f);
        SetEmission(m, e.accentColor * 0.18f, null);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ── テクスチャ ─────────────────────────────────────

    static Texture2D SaveTexture(string name, Texture2D tex)
    {
        string path = $"{GenDir}/{name}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null && name.Contains("Stripe"))
        {
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>LineRenderer 用。幅方向（v）に柔らかく、長さ方向（u）は一様。</summary>
    static Texture2D MakeStripe(int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        for (int y = 0; y < h; y++)
        {
            float v = Mathf.Abs((y + 0.5f) / h * 2f - 1f);
            float core = Mathf.Pow(Mathf.Clamp01(1f - v), 2.2f);
            float hot = Mathf.Pow(Mathf.Clamp01(1f - v * 2.5f), 2f);
            float a = Mathf.Clamp01(core + hot);
            for (int x = 0; x < w; x++)
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        return tex;
    }

    /// <summary>岩の地肌（白黒のまだら）。veins=1 のときは溶岩の筋（黒地に白い割れ目）。</summary>
    static Texture2D MakeRockNoise(int size, int seed, float veins)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        float ox = seed * 13.7f, oy = seed * 7.3f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                float n = Fbm(u * 6f + ox, v * 6f + oy);
                if (veins > 0.5f)
                {
                    // 割れ目: ノイズの等高線のあたりだけ明るく
                    float ridge = 1f - Mathf.Abs(Fbm(u * 4f + ox, v * 4f + oy) * 2f - 1f);
                    float crack = Mathf.Pow(Mathf.Clamp01((ridge - 0.82f) / 0.18f), 1.6f);
                    tex.SetPixel(x, y, new Color(crack, crack * 0.85f, crack * 0.6f, 1f));
                }
                else
                {
                    float g = Mathf.Lerp(0.55f, 1f, n);
                    tex.SetPixel(x, y, new Color(g, g, g, 1f));
                }
            }
        }
        tex.Apply();
        return tex;
    }

    static float Fbm(float x, float y)
    {
        float s = 0f, a = 0.5f, f = 1f;
        for (int i = 0; i < 4; i++)
        {
            s += Mathf.PerlinNoise(x * f, y * f) * a;
            a *= 0.5f;
            f *= 2.1f;
        }
        return Mathf.Clamp01(s / 0.9375f);
    }

    // ── メッシュ ───────────────────────────────────────

    struct CrystalStyle
    {
        public int sides;
        public float baseRadius, shoulderRadius, height, tip, irregular;
        public int count;
        public Vector2 scaleRange;
        public float maxTilt;
        public float spread;
    }

    static CrystalStyle StyleFor(ElementKind kind)
    {
        switch (kind)
        {
            case ElementKind.Thunder:
                // 針のように細く鋭い
                return new CrystalStyle { sides = 4, baseRadius = 0.06f, shoulderRadius = 0.05f, height = 0.72f, tip = 0.3f, irregular = 0.12f, count = 9, scaleRange = new Vector2(0.5f, 1.05f), maxTilt = 42f, spread = 0.34f };
            case ElementKind.Fire:
                // 太くて短い塊
                return new CrystalStyle { sides = 6, baseRadius = 0.19f, shoulderRadius = 0.16f, height = 0.5f, tip = 0.2f, irregular = 0.18f, count = 5, scaleRange = new Vector2(0.6f, 1.25f), maxTilt = 35f, spread = 0.3f };
            case ElementKind.Poison:
                // 膨らんだ、先の丸い結晶
                return new CrystalStyle { sides = 7, baseRadius = 0.13f, shoulderRadius = 0.17f, height = 0.45f, tip = 0.11f, irregular = 0.15f, count = 6, scaleRange = new Vector2(0.55f, 1.2f), maxTilt = 38f, spread = 0.32f };
            default:
                // 透き通った六角柱
                return new CrystalStyle { sides = 6, baseRadius = 0.12f, shoulderRadius = 0.12f, height = 0.75f, tip = 0.2f, irregular = 0.04f, count = 6, scaleRange = new Vector2(0.55f, 1.2f), maxTilt = 30f, spread = 0.3f };
        }
    }

    static Mesh BuildCrystalMesh(string name, CrystalStyle s, System.Random rng)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        int n = Mathf.Max(3, s.sides);
        var ring0 = new Vector3[n];
        var ring1 = new Vector3[n];
        float twist = (float)rng.NextDouble() * 0.4f;
        for (int i = 0; i < n; i++)
        {
            float a = (i / (float)n) * Mathf.PI * 2f;
            float j0 = 1f + ((float)rng.NextDouble() * 2f - 1f) * s.irregular;
            float j1 = 1f + ((float)rng.NextDouble() * 2f - 1f) * s.irregular;
            ring0[i] = new Vector3(Mathf.Cos(a) * s.baseRadius * j0, -0.12f, Mathf.Sin(a) * s.baseRadius * j0);
            ring1[i] = new Vector3(Mathf.Cos(a + twist) * s.shoulderRadius * j1, s.height, Mathf.Sin(a + twist) * s.shoulderRadius * j1);
        }
        Vector3 tipPoint = new Vector3(((float)rng.NextDouble() - 0.5f) * s.shoulderRadius * 0.4f, s.height + s.tip, ((float)rng.NextDouble() - 0.5f) * s.shoulderRadius * 0.4f);

        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n;
            AddQuad(verts, tris, ring0[i], ring0[k], ring1[k], ring1[i]);
            AddTri(verts, tris, ring1[i], ring1[k], tipPoint);
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddQuad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        AddTri(v, t, a, c, b);
        AddTri(v, t, a, d, c);
    }

    static void AddTri(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
    {
        // 外向きにそろえる（原点を通る縦軸から見て外側）
        Vector3 n = Vector3.Cross(b - a, c - a);
        Vector3 centroid = (a + b + c) / 3f;
        Vector3 outward = new Vector3(centroid.x, 0f, centroid.z);
        if (outward.sqrMagnitude < 1e-6f) outward = Vector3.up;
        if (Vector3.Dot(n, outward) < 0f && centroid.y < 10f)
        {
            Vector3 tmp = b; b = c; c = tmp;
        }
        int i0 = v.Count;
        v.Add(a); v.Add(b); v.Add(c);
        t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2);
    }

    /// <summary>でこぼこの岩（細分化した正二十面体を押しつぶして、ノイズでゆがめる）。面はカクカクのまま。</summary>
    static Mesh BuildRockMesh(string name, Vector3 scale, int seed)
    {
        List<Vector3> pos;
        List<int> idx;
        Icosphere(2, out pos, out idx);
        float o = seed * 3.17f;
        for (int i = 0; i < pos.Count; i++)
        {
            Vector3 p = pos[i];
            float n = Mathf.PerlinNoise(p.x * 1.7f + o, p.z * 1.7f + p.y * 0.9f + o) - 0.5f;
            float n2 = Mathf.PerlinNoise(p.x * 4f + o * 2f, p.y * 4f + p.z * 2f) - 0.5f;
            p *= 1f + n * 0.45f + n2 * 0.12f;
            p = Vector3.Scale(p, scale);
            if (p.y < 0f) p.y *= 0.25f; // 底は平たく
            pos[i] = p;
        }

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int i = 0; i < idx.Count; i += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = pos[idx[i + k]];
                verts.Add(p);
                uvs.Add(new Vector2(Mathf.Atan2(p.z, p.x) / (Mathf.PI * 2f) + 0.5f, p.y * 1.5f + 0.5f));
                tris.Add(verts.Count - 1);
            }
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void Icosphere(int subdivisions, out List<Vector3> verts, out List<int> tris)
    {
        float t = (1f + Mathf.Sqrt(5f)) / 2f;
        verts = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
        tris = new List<int>
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        var cache = new Dictionary<long, int>();
        for (int s = 0; s < subdivisions; s++)
        {
            var next = new List<int>();
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                int ab = Mid(verts, cache, a, b), bc = Mid(verts, cache, b, c), ca = Mid(verts, cache, c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            tris = next;
        }
    }

    static int Mid(List<Vector3> verts, Dictionary<long, int> cache, int a, int b)
    {
        long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        if (cache.TryGetValue(key, out int i)) return i;
        verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
        cache[key] = verts.Count - 1;
        return verts.Count - 1;
    }

    static Mesh BuildDiscMesh(string name, float radius, int segments)
    {
        var verts = new List<Vector3> { Vector3.zero };
        var tris = new List<int>();
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            float r = radius * (1f + Mathf.PerlinNoise(i * 0.37f, 3.1f) * 0.35f - 0.17f);
            verts.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r * 0.85f));
        }
        for (int i = 0; i < segments; i++)
        {
            tris.Add(0);
            tris.Add(1 + (i + 1) % segments);
            tris.Add(1 + i);
        }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ── プレハブ ───────────────────────────────────────

    static void BuildOrePrefab(ElementKind kind, ElementCatalog.Entry e)
    {
        int seed = 1000 + (int)kind * 97;
        var rng = new System.Random(seed);
        CrystalStyle style = StyleFor(kind);

        // メッシュを 1 つのアセットにまとめる
        string meshPath = $"{GenDir}/Mesh_Ore_{kind}.asset";
        AssetDatabase.DeleteAsset(meshPath);
        Vector3 rockScale = new Vector3(0.62f, 0.4f, 0.55f);
        Mesh rock = BuildRockMesh($"Ore_{kind}_Rock", rockScale, seed);
        AssetDatabase.CreateAsset(rock, meshPath);
        var crystalMeshes = new List<Mesh>();
        for (int v = 0; v < 3; v++)
        {
            Mesh m = BuildCrystalMesh($"Ore_{kind}_Crystal_{v}", style, rng);
            AssetDatabase.AddObjectToAsset(m, meshPath);
            crystalMeshes.Add(m);
        }
        var rubble = new List<Mesh>();
        for (int v = 0; v < 2; v++)
        {
            Mesh m = BuildRockMesh($"Ore_{kind}_Rubble_{v}", new Vector3(0.14f, 0.1f, 0.12f), seed + 17 + v);
            AssetDatabase.AddObjectToAsset(m, meshPath);
            rubble.Add(m);
        }
        Mesh puddle = null;
        if (kind == ElementKind.Poison)
        {
            puddle = BuildDiscMesh($"Ore_{kind}_Puddle", 0.85f, 28);
            AssetDatabase.AddObjectToAsset(puddle, meshPath);
        }

        var root = new GameObject($"Ore_{kind}");
        var visual = new GameObject("Visual").transform;
        visual.SetParent(root.transform, false);

        // 岩
        var rockGo = new GameObject("Rock");
        rockGo.transform.SetParent(visual, false);
        rockGo.AddComponent<MeshFilter>().sharedMesh = rock;
        var rockR = rockGo.AddComponent<MeshRenderer>();
        rockR.sharedMaterial = e.rockMaterial;

        for (int i = 0; i < 3; i++)
        {
            var rb = new GameObject("Rubble_" + i);
            rb.transform.SetParent(visual, false);
            float a = (float)rng.NextDouble() * Mathf.PI * 2f;
            rb.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.62f, 0f, Mathf.Sin(a) * 0.55f);
            rb.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
            rb.transform.localScale = Vector3.one * Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble());
            rb.AddComponent<MeshFilter>().sharedMesh = rubble[i % rubble.Count];
            var r = rb.AddComponent<MeshRenderer>();
            r.sharedMaterial = e.rockMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        if (puddle != null)
        {
            var pg = new GameObject("Puddle");
            pg.transform.SetParent(visual, false);
            pg.transform.localPosition = new Vector3(0f, 0.015f, 0f);
            pg.AddComponent<MeshFilter>().sharedMesh = puddle;
            var pr = pg.AddComponent<MeshRenderer>();
            pr.sharedMaterial = e.puddleMaterial;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // 結晶。岩の上面から外向きに生やす。真ん中ほど大きくまっすぐ。
        var placed = new List<(float scale, Transform t, Renderer r, Transform tip)>();
        for (int i = 0; i < style.count; i++)
        {
            float t01 = i / (float)Mathf.Max(1, style.count - 1);
            float radius = i == 0 ? 0f : Mathf.Lerp(0.08f, style.spread, (float)rng.NextDouble());
            float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
            Vector3 basePos = new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius * 0.9f);
            float topY = rockScale.y * Mathf.Sqrt(Mathf.Max(0f, 1f - (radius / 0.62f) * (radius / 0.62f))) * 0.95f;
            basePos.y = topY - 0.06f;

            float scale = i == 0
                ? style.scaleRange.y
                : Mathf.Lerp(style.scaleRange.x, style.scaleRange.y * 0.85f, (float)rng.NextDouble());
            float tilt = i == 0 ? (float)rng.NextDouble() * 6f : Mathf.Lerp(10f, style.maxTilt, radius / Mathf.Max(0.01f, style.spread));
            Vector3 outward = new Vector3(basePos.x, 0f, basePos.z);
            Quaternion rot = outward.sqrMagnitude > 1e-4f
                ? Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, outward.normalized)) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f)
                : Quaternion.Euler(tilt, (float)rng.NextDouble() * 360f, 0f);

            var cg = new GameObject("Crystal_" + i);
            cg.transform.SetParent(visual, false);
            cg.transform.localPosition = basePos;
            cg.transform.localRotation = rot;
            float thick = Mathf.Lerp(0.85f, 1.15f, (float)rng.NextDouble());
            cg.transform.localScale = new Vector3(scale * thick, scale, scale * thick);
            Mesh cm = crystalMeshes[rng.Next(crystalMeshes.Count)];
            cg.AddComponent<MeshFilter>().sharedMesh = cm;
            var cr = cg.AddComponent<MeshRenderer>();
            cr.sharedMaterial = e.crystalMaterial;
            cr.shadowCastingMode = kind == ElementKind.Poison || kind == ElementKind.Ice
                ? UnityEngine.Rendering.ShadowCastingMode.Off
                : UnityEngine.Rendering.ShadowCastingMode.On;

            var tip = new GameObject("Tip").transform;
            tip.SetParent(cg.transform, false);
            tip.localPosition = new Vector3(0f, style.height + style.tip, 0f);
            placed.Add((scale, cg.transform, cr, tip));
        }

        // 小さい順（削れるたびに小さいほうから欠ける）。
        placed.Sort((a, b) => a.scale.CompareTo(b.scale));
        var crystals = new List<Renderer>();
        var tips = new List<Transform>();
        for (int i = 0; i < placed.Count; i++)
        {
            placed[i].t.SetSiblingIndex(visual.childCount - 1);
            crystals.Add(placed[i].r);
            tips.Add(placed[i].tip);
        }

        // 光
        var lightGo = new GameObject("Glow");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 0.85f, 0f);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = e.glowColor;
        light.range = 3.6f;
        light.intensity = 1.6f;
        light.shadows = LightShadows.None;

        // 当たり（プレイヤーが通れない・剣が当たる）と、敵がよける
        // 当たりは見た目の岩（半径約 0.75m）とほぼ同じ大きさ。
        // NavMesh の穴はさらに一回り大きく ―― 敵は体の中心が穴の縁まで来るので、
        // 見た目ぴったりの穴だと体がめり込んで「すり抜けた」ように見える。
        var col = root.AddComponent<CapsuleCollider>();
        col.center = new Vector3(0f, 0.65f, 0f);
        col.radius = 0.7f;
        col.height = 1.4f;
        var obstacle = root.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Capsule;
        obstacle.center = col.center;
        obstacle.radius = 1.05f;
        obstacle.height = 1.4f;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = false;

        var ore = root.AddComponent<ElementalOre>();
        ore.EditorAssign(kind, visual, crystals, tips, light, col);

        string prefabPath = $"{PrefabDir}/Ore_{kind}.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
    }

    static void EnsureFolder(string path)
    {
        path = path.Replace('\\', '/');
        if (AssetDatabase.IsValidFolder(path))
            return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}

/// <summary>ダンジョンの部屋プレハブに <see cref="DungeonGen.DungeonOrePlacer"/> を付ける。</summary>
public static class ElementalOreDungeonSetup
{
    const string ModuleRoot = "Assets/_Project/RogueAI/Environment/Dungeon/prefab";
    const string PrefabDir = "Assets/_Project/RogueAI/Combat/Elements/Prefabs";

    [MenuItem("DIMAZE/Elements/Add Ore Placer To Dungeon Rooms")]
    public static void Apply()
    {
        var ores = new List<GameObject>();
        foreach (ElementKind kind in ElementKinds.All)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Ore_{kind}.prefab");
            if (p != null) ores.Add(p);
        }
        if (ores.Count == 0)
        {
            Debug.LogWarning("[ElementalOreDungeonSetup] 先に DIMAZE > Elements > Build Element Ores を実行してください。");
            return;
        }

        var log = new System.Text.StringBuilder();
        int touched = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { ModuleRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var module = asset != null ? asset.GetComponent<DungeonGen.DungeonModule>() : null;
            if (module == null) continue;
            // 通常の部屋だけ（廊下・ボス・開始部屋には置かない）
            if (module.kind != DungeonGen.ModuleKind.Room || asset.name.StartsWith("PackCorridor")) continue;

            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var placer = contents.GetComponent<DungeonGen.DungeonOrePlacer>();
                if (placer == null) placer = contents.AddComponent<DungeonGen.DungeonOrePlacer>();
                placer.orePrefabs = new List<GameObject>(ores);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                touched++;
                log.AppendLine(Path.GetFileName(path));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[ElementalOreDungeonSetup] {touched} 部屋に鉱石の配置を付けました\n{log}");
    }
}
