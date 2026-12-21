using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Banja に常時まとわせる妖気（リム発光・足元のオーラ・接地リング・尾）を
/// プレハブへ組み立てる。何度実行しても同じ結果になるよう、
/// 前回作ったものは名前で消してから作り直す。
///
/// 手で置くのではなくビルダーにしている理由:
///   ・リムは「SkinnedMeshRenderer のマテリアルスロットを1つ足す」形で入れる。
///     手で足すとスロット番号と EnemySpiritAura 側の設定がすぐズレる。
///   ・Banja_Sword / _Bow / _Unarmed は Banja.prefab のバリアントなので、
///     ベースだけ直せば3体に伝播する。
///
/// マジャーク（Banja の進化先）を作るときは、同じ構成のまま
/// EnemySpiritAura.tierScale を上げるところから始めればよい。
/// </summary>
static class BanjaSpiritVfxBuilder
{
    const string EnemyFolder = "Assets/_Project/RogueAI/Characters/Enemies/Bnaja";
    const string VfxFolder = EnemyFolder + "/SpiritVfx";
    const string PrefabPath = EnemyFolder + "/Banja.prefab";
    const string BodyMaterialPath = EnemyFolder + "/Materials/Banja.mat";
    const string DotTexturePath = VfxFolder + "/T_SpiritDot.png";
    const string RimMaterialPath = VfxFolder + "/M_BanjaSpiritRim.mat";
    const string RingMaterialPath = VfxFolder + "/M_BanjaSpiritRing.mat";
    const string SparkMaterialPath = VfxFolder + "/M_BanjaSpiritSpark.mat";
    const string TrailMaterialPath = VfxFolder + "/M_BanjaSpiritTrail.mat";

    const string RimShaderName = "RogueAI/Combat/SpiritRim";
    const string SpiritShaderName = "RogueAI/Combat/SpiritAdditive";
    const string HeadBonePath = "gekikoujaArmature/hips.002/torsoControl/spine/chest/neck/head";

    /// <summary>テクスチャの差し色。リムもオーラもここへ揃える。</summary>
    static readonly Color SpiritColor = new(0.906f, 0f, 0.659f, 1f);

    /// <summary>レア度アウトラインの太さ。エントリはレア度ごとの共有なので、
    /// ここを既定（3）から動かすと同じレア度の他の敵の縁取りまで変わる。触らない。</summary>
    const float RarityOutlineWidth = 3f;

    /// <summary>ビルダーが作った物に必ず付ける接頭辞。作り直しのとき、これで消す。</summary>
    const string VfxPrefix = "Spirit";

    [MenuItem("Tools/RogueAI/Banja/妖気エフェクトを構築", false, 100)]
    static void Build()
    {
        EnsureFolders();

        Texture2D dot = BuildSoftDotTexture();

        RevertBodyEmission();

        Material rimMaterial = BuildRimMaterial();
        Material ringMaterial = BuildSpiritMaterial(RingMaterialPath, billboard: false, ring: true);
        Material sparkMaterial = BuildParticleMaterial(SparkMaterialPath, dot);
        Material trailMaterial = BuildParticleMaterial(TrailMaterialPath, dot);

        BuildPrefab(rimMaterial, ringMaterial, sparkMaterial, trailMaterial);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[BanjaSpiritVfxBuilder] Banja の妖気エフェクトを構築しました。");
    }

    static void EnsureFolders()
    {
        if (!AssetDatabase.IsValidFolder(VfxFolder))
            AssetDatabase.CreateFolder(EnemyFolder, "SpiritVfx");
    }

    /// <summary>
    /// 以前の版では体テクスチャの差し色を Emission で光らせていた。
    /// リム発光に一本化したので、残っていたら消しておく（マテリアルは他所と共有していない）。
    /// </summary>
    static void RevertBodyEmission()
    {
        Material body = AssetDatabase.LoadAssetAtPath<Material>(BodyMaterialPath);
        if (body == null)
            return;

        body.DisableKeyword("_EMISSION");
        if (body.HasProperty("_EmissionColor"))
            body.SetColor("_EmissionColor", Color.black);
        if (body.HasProperty("_EmissionMap"))
            body.SetTexture("_EmissionMap", null);
        body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        EditorUtility.SetDirty(body);
    }

    /// <summary>粒子と尾に使う、中心が明るいだけの丸。外部素材に依存しないよう自前で焼く。</summary>
    static Texture2D BuildSoftDotTexture()
    {
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(DotTexturePath);
        if (existing != null)
            return existing;

        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size - 0.5f;
                float dy = (y + 0.5f) / size - 0.5f;
                float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) * 2f);
                float a = Mathf.Pow(1f - d, 2.2f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();

        System.IO.File.WriteAllBytes(
            System.IO.Path.Combine(Application.dataPath, "..", DotTexturePath),
            tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(DotTexturePath, ImportAssetOptions.ForceUpdate);

        var importer = (TextureImporter)AssetImporter.GetAtPath(DotTexturePath);
        importer.textureType = TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();

        return AssetDatabase.LoadAssetAtPath<Texture2D>(DotTexturePath);
    }

    static Material BuildRimMaterial()
    {
        Shader shader = Shader.Find(RimShaderName);
        if (shader == null)
        {
            Debug.LogError("[BanjaSpiritVfxBuilder] シェーダーが見つかりません: " + RimShaderName);
            return null;
        }

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(RimMaterialPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, RimMaterialPath);
        }

        mat.shader = shader;
        mat.SetColor("_GlowColor", SpiritColor);
        mat.SetFloat("_Intensity", 1.0f);
        // 3 前後だと体の面全体が染まってしまう。6 まで上げるとシルエットの縁だけが光る。
        mat.SetFloat("_RimPower", 6f);
        mat.SetFloat("_RimBias", 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material BuildSpiritMaterial(string path, bool billboard, bool ring)
    {
        Shader shader = Shader.Find(SpiritShaderName);
        if (shader == null)
        {
            Debug.LogError("[BanjaSpiritVfxBuilder] シェーダーが見つかりません: " + SpiritShaderName);
            return null;
        }

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }

        mat.shader = shader;
        mat.SetColor("_GlowColor", SpiritColor);
        mat.SetFloat("_Intensity", 1f);
        mat.SetFloat("_Mode", ring ? 1f : 0f);
        mat.SetFloat("_Billboard", billboard ? 1f : 0f);

        if (billboard)
            mat.EnableKeyword("_BILLBOARD_ON");
        else
            mat.DisableKeyword("_BILLBOARD_ON");

        if (ring)
        {
            mat.SetFloat("_RingRadius", 0.74f);
            mat.SetFloat("_RingWidth", 0.14f);
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material BuildParticleMaterial(string path, Texture2D dot)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }

        mat.shader = shader;
        mat.SetTexture("_BaseMap", dot);
        mat.SetColor("_BaseColor", SpiritColor);

        // 加算合成。暗い地下でも沈まず、Bloom に素直に乗る。
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 2f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        mat.SetFloat("_ZWrite", 0f);
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.EnableKeyword("_ALPHAMODULATE_ON");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");

        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ------------------------------------------------------------------
    // プレハブ
    // ------------------------------------------------------------------

    static void BuildPrefab(Material rimMaterial, Material ringMaterial, Material sparkMaterial, Material trailMaterial)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null)
        {
            Debug.LogError("[BanjaSpiritVfxBuilder] プレハブを開けません: " + PrefabPath);
            return;
        }

        try
        {
            RemovePreviousVfx(root);

            SkinnedMeshRenderer body = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            int rimIndex = AttachRimSlot(body, rimMaterial);

            Renderer ring = CreateQuadRenderer(root.transform, VfxPrefix + "GroundRingVfx", ringMaterial);
            ring.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ring.transform.localScale = Vector3.one * 1.7f;

            ParticleSystem aura = CreateAuraParticles(root.transform, VfxPrefix + "AuraVfx", sparkMaterial);

            var trails = new List<TrailRenderer>(3);
            foreach (string bonePath in new[]
                     {
                         "gekikoujaArmature/hips.002/torsoControl/spine/chest/shoulder.L/upper_arm.L/forearm.L/hand.L",
                         "gekikoujaArmature/hips.002/torsoControl/spine/chest/shoulder.R/upper_arm.R/forearm.R/hand.R",
                         HeadBonePath,
                     })
            {
                Transform bone = root.transform.Find(bonePath);
                if (bone == null)
                    continue;

                trails.Add(CreateTrail(bone, VfxPrefix + "TrailVfx_" + bone.name, trailMaterial));
            }

            StrengthenRarityOutline(root);
            WireComponents(root, body, rimIndex, ring, aura, trails);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// 体の SkinnedMeshRenderer にリム用マテリアルのスロットを足す。
    ///
    /// サブメッシュ数よりマテリアルが多いとき、Unity は最後のサブメッシュを
    /// 余ったマテリアルの数だけ描き直す。スキニングは Renderer につき1回なので、
    /// 増えるのはドローコールだけで済む。
    /// 何度実行しても増え続けないよう、リムのスロットは毎回1つに整える。
    /// </summary>
    static int AttachRimSlot(SkinnedMeshRenderer body, Material rimMaterial)
    {
        if (body == null || rimMaterial == null)
            return 1;

        var kept = new List<Material>();
        foreach (Material mat in body.sharedMaterials)
        {
            if (mat == null)
                continue;

            if (mat.shader != null && mat.shader.name.StartsWith("RogueAI/Combat/Spirit", System.StringComparison.Ordinal))
                continue;

            kept.Add(mat);
        }

        int rimIndex = kept.Count;
        kept.Add(rimMaterial);
        body.sharedMaterials = kept.ToArray();
        return rimIndex;
    }

    /// <summary>
    /// レア度アウトラインを Banja だけ太くする。
    /// 色は ItemRarityPalette から来るので触らない（共有エントリなので変えると他個体にも出る）。
    /// </summary>
    static void StrengthenRarityOutline(GameObject root)
    {
        EnemyRarityOutline outline = root.GetComponent<EnemyRarityOutline>();
        if (outline == null)
            return;

        var so = new SerializedObject(outline);
        SerializedProperty rarityWidth = so.FindProperty("rarityOutlineWidth");
        if (rarityWidth != null)
            rarityWidth.floatValue = RarityOutlineWidth;

        SerializedProperty width = so.FindProperty("outlineWidth");
        if (width != null)
            width.floatValue = RarityOutlineWidth;

        SerializedProperty enabled = so.FindProperty("outlineEnabled");
        if (enabled != null)
            enabled.boolValue = true;

        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void RemovePreviousVfx(GameObject root)
    {
        var doomed = new List<GameObject>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == null || t == root.transform)
                continue;

            if (t.name.StartsWith(VfxPrefix, System.StringComparison.Ordinal)
                && t.name.IndexOf("Vfx", System.StringComparison.Ordinal) >= 0)
            {
                doomed.Add(t.gameObject);
            }
        }

        for (int i = 0; i < doomed.Count; i++)
            Object.DestroyImmediate(doomed[i]);
    }

    static Renderer CreateQuadRenderer(Transform parent, string name, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        MeshFilter filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        renderer.allowOcclusionWhenDynamic = false;

        return renderer;
    }

    static ParticleSystem CreateAuraParticles(Transform parent, string name, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 0.05f, 0f);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.duration = 4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.095f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.35f, 0.85f, 0.9f),
            new Color(0.85f, 0f, 0.62f, 0.7f));
        // ワールド空間にすると、歩いたぶんだけ妖気が後ろへ置き去りになって尾を引く。
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 70;
        main.gravityModifier = -0.05f;
        main.playOnAwake = true;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 6f; // 実行時に EnemySpiritAura が上書きする

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Donut;
        shape.radius = 0.3f;
        shape.donutRadius = 0.08f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        shape.randomDirectionAmount = 0.25f;

        ParticleSystem.VelocityOverLifetimeModule velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.y = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.45f, 0.9f), 0f),
                new GradientColorKey(new Color(0.85f, 0f, 0.62f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.25f),
                new GradientAlphaKey(0f, 1f),
            });
        colorOverLifetime.color = gradient;

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.12f;
        noise.frequency = 1.1f;
        noise.scrollSpeed = 0.3f;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingFudge = -1f;

        return ps;
    }

    static TrailRenderer CreateTrail(Transform bone, string name, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(bone, false);
        go.transform.localPosition = Vector3.zero;

        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.time = 0.22f;
        trail.minVertexDistance = 0.02f;
        trail.autodestruct = false;
        trail.emitting = false;
        trail.widthMultiplier = 0.05f;
        trail.widthCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);
        trail.numCapVertices = 2;
        trail.alignment = LineAlignment.View;
        trail.textureMode = LineTextureMode.Stretch;
        trail.generateLightingData = false;
        trail.sharedMaterial = material;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.startColor = SpiritColor;
        trail.endColor = new Color(SpiritColor.r, SpiritColor.g, SpiritColor.b, 0f);

        return trail;
    }

    static void WireComponents(
        GameObject root,
        SkinnedMeshRenderer body,
        int rimIndex,
        Renderer ring,
        ParticleSystem aura,
        List<TrailRenderer> trails)
    {
        EnemySpiritAura auraComponent = root.GetComponent<EnemySpiritAura>();
        if (auraComponent == null)
            auraComponent = root.AddComponent<EnemySpiritAura>();

        var auraObject = new SerializedObject(auraComponent);
        auraObject.FindProperty("spiritColor").colorValue = SpiritColor;
        auraObject.FindProperty("tierScale").floatValue = 1f;
        auraObject.FindProperty("rimRenderer").objectReferenceValue = body;
        auraObject.FindProperty("rimMaterialIndex").intValue = rimIndex;
        SetObjectArray(auraObject.FindProperty("auraSystems"), new Object[] { aura });
        auraObject.FindProperty("groundRingRenderer").objectReferenceValue = ring;
        auraObject.ApplyModifiedPropertiesWithoutUndo();

        EnemySpiritTrail trailComponent = root.GetComponent<EnemySpiritTrail>();
        if (trailComponent == null)
            trailComponent = root.AddComponent<EnemySpiritTrail>();

        var trailObject = new SerializedObject(trailComponent);
        trailObject.FindProperty("trailColor").colorValue = SpiritColor;
        trailObject.FindProperty("tierScale").floatValue = 1f;
        SetObjectArray(trailObject.FindProperty("trails"), trails.ToArray());
        trailObject.ApplyModifiedPropertiesWithoutUndo();
    }

    static void SetObjectArray(SerializedProperty property, Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }
}
