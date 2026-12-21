#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// レーザーの被弾エフェクト（壁・床 / プレイヤーの体）のプレハブと材質を作る（2026-10-08）。
/// メニュー RogueAI/VFX/Build Laser Impact Prefabs。何度実行しても同じ物を作り直す。
/// 面の向き（法線）が +Z になるように置く前提: 粒の板は面に貼り付き、火花は面から外へ飛ぶ。
/// </summary>
public static class LaserImpactVfxSetup
{
    const string Dir = "Assets/_Project/RogueAI/Combat/VFX/Impact/ZZZ/Laser";
    const string Tex = "Assets/_Project/RogueAI/Art/VFX/Brackeys/particles/alpha/";
    const string Zzz = "Assets/_Project/RogueAI/Combat/VFX/Impact/ZZZ/";

    [MenuItem("RogueAI/VFX/Build Laser Impact Prefabs")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(Dir))
        {
            AssetDatabase.CreateFolder(Zzz.TrimEnd('/'), "Laser");
        }

        Material spark = Load<Material>(Zzz + "Fire/M_ZZZ_SparkOrange_Add.mat");
        Material star = Load<Material>(Zzz + "Fire/M_ZZZ_StarOrange_Add.mat");
        Material ring = MakeMat("M_LaserImpact_Ring_Add", star, Tex + "circle_02_a.png", false);
        Material glow = MakeMat("M_LaserImpact_Glow_Add", star, Tex + "scorch_02_a.png", false);
        Material scorch = MakeMat("M_LaserImpact_Scorch", Load<Material>("Assets/_Project/RogueAI/Skills/Art/Laser/M_LaserBeam_Rim.mat"), Tex + "scorch_01_a.png", true);

        BuildSurface(spark, star, ring, glow, scorch);
        BuildBody(spark, star, ring);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[LaserImpactVfxSetup] built");
    }

    static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

    static Material MakeMat(string name, Material source, string texturePath, bool dark)
    {
        string path = Dir + "/" + name + ".mat";
        Material m = Load<Material>(path);
        if (m == null)
        {
            m = new Material(source);
            AssetDatabase.CreateAsset(m, path);
        }
        else
        {
            m.shader = source.shader;
            m.CopyPropertiesFromMaterial(source);
        }

        Texture2D tex = Load<Texture2D>(texturePath);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        if (dark && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.05f, 0.03f, 0.03f, 1f));
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject NewRoot(string name) => new GameObject(name);

    static ParticleSystem Layer(string name, Transform parent, Material mat, ParticleSystemRenderMode mode, float duration)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = true;
        main.duration = duration;
        main.startSpeed = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = 64;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        var shape = ps.shape;
        shape.enabled = false;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = mode;
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (mode == ParticleSystemRenderMode.Mesh)
        {
            r.mesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            r.alignment = ParticleSystemRenderSpace.Local;
        }
        return ps;
    }

    static void Burst(ParticleSystem ps, int count)
    {
        var e = ps.emission;
        e.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
    }

    static Gradient Fade(Color c, float holdUntil)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, holdUntil), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static void Alpha(ParticleSystem ps, Color c, float holdUntil)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(Fade(c, holdUntil));
    }

    static void SizeCurve(ParticleSystem ps, AnimationCurve curve)
    {
        var s = ps.sizeOverLifetime;
        s.enabled = true;
        s.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    static ParticleSystem Flash(Transform root, Material star, float size, float life, Color color)
    {
        ParticleSystem ps = Layer("Flash", root, star, ParticleSystemRenderMode.Billboard, life);
        var m = ps.main;
        m.startLifetime = life;
        m.startSize = size;
        m.startColor = color;
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI);
        Burst(ps, 1);
        Alpha(ps, Color.white, 0.4f);
        SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.15f)));
        return ps;
    }

    static ParticleSystem Sparks(Transform root, Material spark, int count, bool cone, Color color, float speedMin, float speedMax, float life, float size)
    {
        ParticleSystem ps = Layer("Sparks", root, spark, ParticleSystemRenderMode.Stretch, 0.3f);
        var m = ps.main;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        m.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        m.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
        m.startColor = color;
        m.gravityModifier = 1.1f;
        Burst(ps, count);

        var sh = ps.shape;
        sh.enabled = true;
        if (cone)
        {
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 55f;
            sh.radius = 0.04f;
        }
        else
        {
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.12f;
        }

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.lengthScale = 2.4f;
        r.velocityScale = 0.035f;
        Alpha(ps, Color.white, 0.5f);
        SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));
        return ps;
    }

    static ParticleSystem Ring(Transform root, Material ring, ParticleSystemRenderMode mode, float endSize, float life, Color color)
    {
        ParticleSystem ps = Layer("Ring", root, ring, mode, life);
        var m = ps.main;
        m.startLifetime = life;
        m.startSize = endSize;
        m.startColor = color;
        Burst(ps, 1);
        Alpha(ps, Color.white, 0.2f);
        SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 0.12f, 0f, 4f), new Keyframe(0.35f, 0.75f), new Keyframe(1f, 1f)));
        return ps;
    }

    static void BuildSurface(Material spark, Material star, Material ring, Material glow, Material scorch)
    {
        GameObject root = NewRoot("VFX_LaserImpact_Surface");
        Color hot = new Color(1f, 0.62f, 0.3f, 1f);

        Flash(root.transform, star, 1.3f, 0.12f, new Color(1f, 0.85f, 0.65f, 1f));
        Sparks(root.transform, spark, 20, true, hot, 3.5f, 9f, 0.45f, 0.11f);
        Ring(root.transform, ring, ParticleSystemRenderMode.Mesh, 1.9f, 0.4f, hot);

        // 面に残る熱: 光る焼け跡（短く）と、黒い焦げ（長く残して消える）。
        ParticleSystem g = Layer("ScorchGlow", root.transform, glow, ParticleSystemRenderMode.Mesh, 1f);
        var gm = g.main;
        gm.startLifetime = 1.1f;
        gm.startSize = 1.0f;
        gm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        gm.startColor = new Color(1f, 0.5f, 0.2f, 1f);
        Burst(g, 1);
        var gc = g.colorOverLifetime;
        gc.enabled = true;
        var gg = new Gradient();
        gg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.05f), new GradientAlphaKey(0.35f, 0.5f), new GradientAlphaKey(0f, 1f) });
        gc.color = new ParticleSystem.MinMaxGradient(gg);

        ParticleSystem s = Layer("Scorch", root.transform, scorch, ParticleSystemRenderMode.Mesh, 4f);
        var sm = s.main;
        sm.startLifetime = 4f;
        sm.startSize = new ParticleSystem.MinMaxCurve(0.85f, 1.1f);
        sm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        sm.startColor = Color.white;
        Burst(s, 1);
        var sc = s.colorOverLifetime;
        sc.enabled = true;
        var sg = new Gradient();
        sg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.03f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f) });
        sc.color = new ParticleSystem.MinMaxGradient(sg);

        // 立ちのぼる火の粉。
        ParticleSystem e = Layer("Embers", root.transform, spark, ParticleSystemRenderMode.Billboard, 0.2f);
        var em = e.main;
        em.simulationSpace = ParticleSystemSimulationSpace.World;
        em.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
        em.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.8f);
        em.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
        em.startColor = hot;
        em.gravityModifier = -0.15f;
        Burst(e, 9);
        var es = e.shape;
        es.enabled = true;
        es.shapeType = ParticleSystemShapeType.Cone;
        es.angle = 70f;
        es.radius = 0.1f;
        Alpha(e, Color.white, 0.3f);
        SizeCurve(e, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));

        Save(root, "VFX_LaserImpact_Surface");
    }

    static void BuildBody(Material spark, Material star, Material ring)
    {
        GameObject root = NewRoot("VFX_LaserImpact_Body");
        Color hot = new Color(1f, 0.5f, 0.28f, 1f);

        Flash(root.transform, star, 2.1f, 0.14f, new Color(1f, 0.9f, 0.75f, 1f));
        ParticleSystem f2 = Flash(root.transform, star, 1.3f, 0.09f, Color.white);
        f2.gameObject.name = "FlashWhite";
        Sparks(root.transform, spark, 26, false, hot, 3f, 8f, 0.45f, 0.1f);
        Ring(root.transform, ring, ParticleSystemRenderMode.Billboard, 1.7f, 0.32f, hot);

        root.AddComponent<VfxCameraPull>();
        Save(root, "VFX_LaserImpact_Body");
    }

    static void Save(GameObject root, string name)
    {
        string path = Dir + "/" + name + ".prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }
}
#endif
