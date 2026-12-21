#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 環境の小道具（天井からこぼれる砂・水たまり）のプレハブを作るエディタ専用ツール。
/// Tools > Dungeon > Ambient Props > Build Assets
/// 作ったプレハブには音・パーティクル・制御スクリプトがプレハブそのものに付いている。
/// </summary>
public static class AmbientPropsBuilder
{
    const string Root = "Assets/_Project/RogueAI/Environment/Nature/AmbientProps";
    const string PropsAudio = "Assets/_Project/RogueAI/Audio/Ambience/Dungeon/Props";
    const string CaveAudio = "Assets/_Project/RogueAI/Audio/Ambience/Dungeon/Cave";
    const string Dot = "Assets/_Project/RogueAI/Environment/Nature/WallCrack/T_SoftDot.png";
    const string MixerPath = "Assets/_Project/RogueAI/Resources/Audio/GameAudioMixer.mixer";

    [MenuItem("Tools/Dungeon/Ambient Props/Build Assets")]
    public static void BuildAll()
    {
        Directory.CreateDirectory(Root);
        AssetDatabase.Refresh();
        AudioMixerGroup bgm = FindBgm();

        Texture2D dot = AssetDatabase.LoadAssetAtPath<Texture2D>(Dot);
        Texture2D ring = BuildRing(Root + "/T_Ripple.png");
        Texture2D puddleMask = BuildPuddleMask(Root + "/T_PuddleMask.png");

        Material sand = Mat(Root + "/M_DustSand.mat", "Universal Render Pipeline/Particles/Unlit", m =>
        {
            m.SetTexture("_BaseMap", dot);
            m.SetColor("_BaseColor", new Color(0.62f, 0.55f, 0.45f, 0.75f));
            SetupTransparent(m, additive: false);
        });
        Material pebble = Mat(Root + "/M_DustPebble.mat", "Universal Render Pipeline/Particles/Unlit", m =>
        {
            m.SetTexture("_BaseMap", dot);
            m.SetColor("_BaseColor", new Color(0.28f, 0.25f, 0.22f, 1f));
            SetupTransparent(m, additive: false);
        });
        Material water = Mat(Root + "/M_Puddle.mat", "Universal Render Pipeline/Lit", m =>
        {
            // 縁がぼやけた濡れ跡。床を暗く湿らせて、松明の光がつやっと映る
            m.SetTexture("_BaseMap", puddleMask);
            m.SetColor("_BaseColor", new Color(0.03f, 0.04f, 0.05f, 0.62f));
            m.SetFloat("_Smoothness", 0.98f);
            m.SetFloat("_EnvironmentReflections", 1f);
            m.SetFloat("_SpecularHighlights", 1f);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Surface", 1f); // Transparent
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        });
        Material rippleMat = Mat(Root + "/M_Ripple.mat", "Universal Render Pipeline/Particles/Unlit", m =>
        {
            m.SetTexture("_BaseMap", ring);
            m.SetColor("_BaseColor", new Color(0.8f, 0.85f, 0.9f, 0.5f));
            SetupTransparent(m, additive: true);
        });

        BuildDust(Root + "/P_CeilingDust.prefab", sand, pebble, bgm);
        Mesh puddleMesh = SaveMesh(BuildPuddleMesh(31), Root + "/Puddle_Mesh.asset");
        BuildPuddle(Root + "/P_Puddle.prefab", puddleMesh, water, rippleMat, bgm);

        AssetDatabase.SaveAssets();
        Debug.Log("[AmbientPropsBuilder] 砂・水たまりのプレハブを作りました: " + Root);
    }

    static void BuildDust(string path, Material sand, Material pebble, AudioMixerGroup bgm)
    {
        var go = new GameObject(Path.GetFileNameWithoutExtension(path));

        ParticleSystem Make(string name, Material mat, int count, float duration, Vector2 size, float gravity, float coneRadius)
        {
            var c = new GameObject(name);
            c.transform.SetParent(go.transform, false);
            c.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // 下向き
            var ps = c.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false; main.loop = false; main.duration = duration;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = count * 2;
            var em = ps.emission; em.rateOverTime = 0f;
            em.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)(count * 0.35f)),
                new ParticleSystem.Burst(duration * 0.35f, (short)(count * 0.4f)),
                new ParticleSystem.Burst(duration * 0.7f, (short)(count * 0.25f)),
            });
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 6f; sh.radius = coneRadius;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var coll = ps.collision; coll.enabled = true; coll.type = ParticleSystemCollisionType.World; coll.bounce = 0.15f; coll.dampen = 0.6f; coll.lifetimeLoss = 0.4f;
            var r = c.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat;
            return ps;
        }

        Make("Sand", sand, 140, 1.4f, new Vector2(0.02f, 0.06f), 0.9f, 0.25f);
        Make("Pebbles", pebble, 9, 1.0f, new Vector2(0.05f, 0.11f), 1.4f, 0.35f);

        var src = go.AddComponent<AudioSource>();
        Setup3D(src, bgm, 2f, 18f);
        var c2 = go.AddComponent<CeilingDustFall>();
        var so = new SerializedObject(c2);
        so.FindProperty("audioSource").objectReferenceValue = src;
        var clips = LoadClips(PropsAudio, "Amb_Ceiling_Dust_");
        var arr = so.FindProperty("clips"); arr.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
    }

    static void BuildPuddle(string path, Mesh mesh, Material water, Material rippleMat, AudioMixerGroup bgm)
    {
        var go = new GameObject(Path.GetFileNameWithoutExtension(path));
        var surf = new GameObject("Water");
        surf.transform.SetParent(go.transform, false);
        surf.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = surf.AddComponent<MeshRenderer>(); mr.sharedMaterial = water;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var rp = new GameObject("Ripple");
        rp.transform.SetParent(go.transform, false);
        var ps = rp.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = true; main.loop = true; main.duration = 1f;
        main.startLifetime = 1.1f; main.startSpeed = 0f; main.startSize = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 12;
        main.startRotation3D = false;
        var em = ps.emission; em.rateOverTime = 0f; // DripPuddle が 1 つずつ出す
        var sh = ps.shape; sh.enabled = false;
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.1f, 1f, 1f));
        main.startSize3D = false; main.startSize = 0.7f;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = rp.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = rippleMat;
        r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;

        var srcGo = new GameObject("DripSound");
        srcGo.transform.SetParent(go.transform, false);
        srcGo.transform.localPosition = Vector3.up * 0.3f;
        var src = srcGo.AddComponent<AudioSource>();
        Setup3D(src, bgm, 1.5f, 14f);

        var d = go.AddComponent<DripPuddle>();
        var so = new SerializedObject(d);
        so.FindProperty("audioSource").objectReferenceValue = src;
        so.FindProperty("ripple").objectReferenceValue = ps;
        var clips = LoadClips(CaveAudio, "Amb_Cave_Drip_");
        var arr = so.FindProperty("clips"); arr.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
    }

    // ------------------------------------------------------------------

    static Mesh BuildPuddleMesh(int seed)
    {
        var rng = new System.Random(seed);
        const int n = 28;
        var v = new List<Vector3> { Vector3.zero };
        var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
        float[] r = new float[n];
        for (int i = 0; i < n; i++) r[i] = 0.75f + (float)rng.NextDouble() * 0.5f;
        for (int k = 0; k < 2; k++) // ならす
            for (int i = 0; i < n; i++) r[i] = (r[i] + r[(i + 1) % n] + r[(i + n - 1) % n]) / 3f;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            var p = new Vector3(Mathf.Cos(a) * r[i] * 1.2f, 0f, Mathf.Sin(a) * r[i] * 0.85f);
            v.Add(p); uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.48f, 0.5f + Mathf.Sin(a) * 0.48f)); // 縁は必ずマスクの外周
        }
        var tri = new List<int>();
        for (int i = 0; i < n; i++) { tri.Add(0); tri.Add(1 + (i + 1) % n); tri.Add(1 + i); }
        var m = new Mesh { name = "Puddle" };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    /// <summary>水たまりの形: 中心は濃く、外周に向かってまだらにぼける。</summary>
    static Texture2D BuildPuddleMask(string path)
    {
        const int n = 128;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector2 p = new Vector2(x + 0.5f, y + 0.5f) / n - new Vector2(0.5f, 0.5f);
            float d = p.magnitude / 0.48f;
            float noise = Mathf.PerlinNoise(x * 0.09f + 3.1f, y * 0.09f + 7.7f) * 0.35f - 0.17f;
            float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 1.0f, d + noise));
            t.SetPixel(x, y, new Color(1, 1, 1, a));
        }
        t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Texture2D BuildRing(string path)
    {
        const int n = 64;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
            float a = Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.12f);
            t.SetPixel(x, y, new Color(1, 1, 1, a * a));
        }
        t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void SetupTransparent(Material m, bool additive)
    {
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.SrcAlpha));
        m.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    static void Setup3D(AudioSource s, AudioMixerGroup bgm, float min, float max)
    {
        s.playOnAwake = false; s.loop = false;
        s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Linear;
        s.minDistance = min; s.maxDistance = max;
        s.dopplerLevel = 0f; s.spread = 40f; s.priority = 170;
        if (bgm != null) s.outputAudioMixerGroup = bgm;
    }

    static AudioClip[] LoadClips(string folder, string prefix) =>
        AssetDatabase.FindAssets("t:AudioClip", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => Path.GetFileName(p).StartsWith(prefix))
            .OrderBy(p => p)
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .ToArray();

    static AudioMixerGroup FindBgm()
    {
        var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        return mixer == null ? null : mixer.FindMatchingGroups("BGM").FirstOrDefault(g => g.name == "BGM");
    }

    static Material Mat(string path, string shader, System.Action<Material> setup)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
        else m.shader = Shader.Find(shader);
        setup(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Mesh SaveMesh(Mesh m, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            existing.Clear();
            EditorUtility.CopySerialized(m, existing);
            Object.DestroyImmediate(m);
            return existing;
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
#endif
