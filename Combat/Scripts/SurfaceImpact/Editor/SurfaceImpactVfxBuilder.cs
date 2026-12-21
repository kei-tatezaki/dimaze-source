using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 材質別ヒットエフェクト（火花・粉塵・破片）のパーティクルを自動生成して
/// プレハブ化し、<see cref="SurfaceImpactLibrary"/> に割り当てるエディタツール。
///
/// メニュー: Tools → RogueAI → 材質ヒットエフェクトを生成
/// 何度実行しても同じ場所を上書きするので、作り直したいときはそのまま再実行してよい。
/// （手で差し替えたプレハブを残したい場合は、生成先フォルダから移動しておくこと）
/// </summary>
public static class SurfaceImpactVfxBuilder
{
    const string VfxRoot = "Assets/_Project/RogueAI/Combat/VFX/SurfaceImpact";
    const string TextureFolder = VfxRoot + "/Textures";
    const string MaterialFolder = VfxRoot + "/Materials";
    const string PrefabFolder = VfxRoot + "/Prefabs";
    const string ResourcesFolder = "Assets/_Project/RogueAI/Combat/Resources";
    const string LibraryPath = ResourcesFolder + "/SurfaceImpactLibrary.asset";

    const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";
    const string FallbackShaderName = "Particles/Standard Unlit";

    [MenuItem("Tools/RogueAI/材質ヒットエフェクトを生成", false, 200)]
    public static void BuildAll()
    {
        try
        {
            EnsureFolder(TextureFolder);
            EnsureFolder(MaterialFolder);
            EnsureFolder(PrefabFolder);
            EnsureFolder(ResourcesFolder);

            EditorUtility.DisplayProgressBar("材質ヒットエフェクト", "テクスチャを生成中...", 0.1f);
            Texture2D softDot = CreateOrLoadTexture("SurfaceImpact_SoftDot", 64, PaintSoftDot);
            Texture2D sparkDot = CreateOrLoadTexture("SurfaceImpact_Spark", 32, PaintHardDot);
            Texture2D smokePuff = CreateOrLoadTexture("SurfaceImpact_Smoke", 128, PaintSmokePuff);

            EditorUtility.DisplayProgressBar("材質ヒットエフェクト", "マテリアルを生成中...", 0.25f);
            Material additive = CreateOrLoadMaterial("M_SurfaceImpact_SparkAdd", sparkDot, BlendKind.Additive);
            Material additiveSoft = CreateOrLoadMaterial("M_SurfaceImpact_GlowAdd", softDot, BlendKind.Additive);
            Material dust = CreateOrLoadMaterial("M_SurfaceImpact_Dust", smokePuff, BlendKind.Alpha);
            Material debris = CreateOrLoadMaterial("M_SurfaceImpact_Debris", null, BlendKind.Opaque);

            EditorUtility.DisplayProgressBar("材質ヒットエフェクト", "設定表を用意中...", 0.35f);
            SurfaceImpactLibrary library = LoadOrCreateLibrary();

            var recipes = BuildRecipes();
            float step = 0.6f / Mathf.Max(1, recipes.Count);
            float progress = 0.4f;

            foreach (Recipe recipe in recipes)
            {
                EditorUtility.DisplayProgressBar(
                    "材質ヒットエフェクト",
                    $"{recipe.Kind} のパーティクルを組み立て中...",
                    progress);
                progress += step;

                GameObject prefab = BuildPrefab(recipe, additive, additiveSoft, dust, debris);
                SurfaceImpactLibrary.Entry entry = library.GetOrCreateEntry(recipe.Kind);
                entry.effectPrefab = prefab;
                entry.effectScale = recipe.BaseScale;
                entry.heavyScaleMultiplier = 1.45f;
                entry.lifetimeSeconds = recipe.LifetimeSeconds;
                entry.surfaceOffset = 0.03f;
            }

            library.EnsureAllKindEntries();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"[SurfaceImpactVfxBuilder] {recipes.Count} 種類のヒットエフェクトを生成し、"
                + $"{LibraryPath} に割り当てました。",
                library);
            Selection.activeObject = library;
            EditorGUIUtility.PingObject(library);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    // ───────────────────────────── レシピ定義 ─────────────────────────────

    class Recipe
    {
        public SurfaceKind Kind;
        public float BaseScale = 1f;
        public float LifetimeSeconds = 3f;

        // 火花
        public int SparkCount;
        public Color SparkColor = Color.white;
        public Vector2 SparkSpeed = new(4f, 9f);
        public Vector2 SparkLife = new(0.2f, 0.45f);
        public float SparkGravity = 1.1f;
        public float SparkSize = 0.022f;
        public float SparkStretch = 4.5f;

        // 光の芯（当たった瞬間のフラッシュ）
        public bool Flash;
        public Color FlashColor = Color.white;
        public float FlashSize = 0.5f;

        // 粉塵・煙
        public int DustCount;
        public Color DustColor = Color.gray;
        public Vector2 DustSpeed = new(0.6f, 2.2f);
        public Vector2 DustLife = new(0.4f, 0.9f);
        public Vector2 DustSize = new(0.25f, 0.6f);
        public float DustGravity = -0.05f;
        public float DustConeAngle = 35f;

        // 破片
        public int DebrisCount;
        public Color DebrisColor = Color.gray;
        public Vector2 DebrisSpeed = new(2.5f, 6f);
        public Vector2 DebrisLife = new(0.5f, 1.1f);
        public Vector2 DebrisSize = new(0.03f, 0.08f);
        public Vector3 DebrisShape = Vector3.one;
        public float DebrisGravity = 1.4f;
    }

    static List<Recipe> BuildRecipes()
    {
        var stone = new Color(0.72f, 0.70f, 0.66f);
        var wood = new Color(0.55f, 0.37f, 0.20f);
        var dirt = new Color(0.45f, 0.34f, 0.24f);

        return new List<Recipe>
        {
            // 汎用。控えめな白い塵と少量の火花。
            new()
            {
                Kind = SurfaceKind.Default,
                BaseScale = 1f,
                SparkCount = 5,
                SparkColor = new Color(1f, 0.92f, 0.7f),
                Flash = true,
                FlashColor = new Color(1f, 0.95f, 0.8f),
                FlashSize = 0.35f,
                DustCount = 6,
                DustColor = new Color(0.78f, 0.78f, 0.78f, 0.55f),
            },

            // 石: 硬い火花＋白い粉塵＋小さな砕けた欠片。
            new()
            {
                Kind = SurfaceKind.Stone,
                BaseScale = 1f,
                SparkCount = 12,
                SparkColor = new Color(1f, 0.85f, 0.5f),
                SparkSpeed = new Vector2(5f, 11f),
                SparkLife = new Vector2(0.18f, 0.4f),
                Flash = true,
                FlashColor = new Color(1f, 0.9f, 0.65f),
                FlashSize = 0.45f,
                DustCount = 9,
                DustColor = new Color(0.80f, 0.78f, 0.73f, 0.6f),
                DustSize = new Vector2(0.3f, 0.75f),
                DebrisCount = 7,
                DebrisColor = stone,
                DebrisSize = new Vector2(0.03f, 0.07f),
            },

            // 木: 火花なし。木片が飛び、細かい木くずが舞う。
            new()
            {
                Kind = SurfaceKind.Wood,
                BaseScale = 1f,
                SparkCount = 0,
                Flash = true,
                FlashColor = new Color(0.95f, 0.8f, 0.55f, 0.7f),
                FlashSize = 0.3f,
                DustCount = 8,
                DustColor = new Color(0.72f, 0.58f, 0.40f, 0.55f),
                DustSize = new Vector2(0.2f, 0.5f),
                DustSpeed = new Vector2(0.5f, 1.8f),
                DebrisCount = 11,
                DebrisColor = wood,
                DebrisSize = new Vector2(0.02f, 0.06f),
                DebrisShape = new Vector3(0.25f, 0.25f, 1.6f), // 細長い木片
                DebrisSpeed = new Vector2(3f, 7f),
            },

            // 金属: 火花が主役。粉塵はごく薄く。
            new()
            {
                Kind = SurfaceKind.Metal,
                BaseScale = 1f,
                SparkCount = 22,
                SparkColor = new Color(1f, 0.95f, 0.72f),
                SparkSpeed = new Vector2(7f, 15f),
                SparkLife = new Vector2(0.25f, 0.6f),
                SparkSize = 0.02f,
                SparkStretch = 5.5f,
                SparkGravity = 1.4f,
                Flash = true,
                FlashColor = new Color(1f, 0.97f, 0.85f),
                FlashSize = 0.55f,
                DustCount = 4,
                DustColor = new Color(0.7f, 0.7f, 0.72f, 0.35f),
                DustSize = new Vector2(0.15f, 0.35f),
            },

            // 土: もったりした土煙と土塊。
            new()
            {
                Kind = SurfaceKind.Dirt,
                BaseScale = 1.1f,
                SparkCount = 0,
                DustCount = 14,
                DustColor = new Color(0.52f, 0.41f, 0.30f, 0.7f),
                DustSize = new Vector2(0.4f, 1.0f),
                DustSpeed = new Vector2(0.8f, 2.6f),
                DustLife = new Vector2(0.6f, 1.2f),
                DustConeAngle = 55f,
                DebrisCount = 8,
                DebrisColor = dirt,
                DebrisSize = new Vector2(0.03f, 0.08f),
                DebrisSpeed = new Vector2(2f, 5f),
            },

            // 草: 葉片が舞い、緑がかった細かい塵。
            new()
            {
                Kind = SurfaceKind.Grass,
                BaseScale = 1f,
                SparkCount = 0,
                DustCount = 6,
                DustColor = new Color(0.45f, 0.55f, 0.32f, 0.45f),
                DustSize = new Vector2(0.2f, 0.5f),
                DebrisCount = 14,
                DebrisColor = new Color(0.36f, 0.60f, 0.24f),
                DebrisSize = new Vector2(0.025f, 0.07f),
                DebrisShape = new Vector3(0.15f, 1.0f, 0.6f), // 細い葉
                DebrisSpeed = new Vector2(2f, 5.5f),
                DebrisGravity = 0.7f,
            },

            // 砂: 細かい砂煙が広がって漂う。
            new()
            {
                Kind = SurfaceKind.Sand,
                BaseScale = 1.05f,
                SparkCount = 0,
                DustCount = 18,
                DustColor = new Color(0.82f, 0.72f, 0.50f, 0.6f),
                DustSize = new Vector2(0.3f, 0.85f),
                DustSpeed = new Vector2(1f, 3f),
                DustLife = new Vector2(0.5f, 1.1f),
                DustConeAngle = 60f,
                DebrisCount = 10,
                DebrisColor = new Color(0.86f, 0.76f, 0.55f),
                DebrisSize = new Vector2(0.015f, 0.035f),
                DebrisSpeed = new Vector2(2f, 5f),
            },

            // 水: 白い飛沫と薄い水煙。
            new()
            {
                Kind = SurfaceKind.Water,
                BaseScale = 1f,
                SparkCount = 16,
                SparkColor = new Color(0.75f, 0.9f, 1f),
                SparkSpeed = new Vector2(3.5f, 8f),
                SparkLife = new Vector2(0.3f, 0.7f),
                SparkSize = 0.032f,
                SparkStretch = 2.2f,
                SparkGravity = 2.2f,
                Flash = true,
                FlashColor = new Color(0.85f, 0.95f, 1f, 0.8f),
                FlashSize = 0.5f,
                DustCount = 8,
                DustColor = new Color(0.85f, 0.93f, 1f, 0.4f),
                DustSize = new Vector2(0.25f, 0.6f),
            },

            // 布: ほこりと繊維。ほとんど音も光もない当たり。
            new()
            {
                Kind = SurfaceKind.Cloth,
                BaseScale = 0.9f,
                SparkCount = 0,
                DustCount = 10,
                DustColor = new Color(0.80f, 0.76f, 0.70f, 0.45f),
                DustSize = new Vector2(0.2f, 0.55f),
                DustSpeed = new Vector2(0.4f, 1.4f),
                DebrisCount = 6,
                DebrisColor = new Color(0.85f, 0.82f, 0.75f),
                DebrisSize = new Vector2(0.015f, 0.04f),
                DebrisShape = new Vector3(0.1f, 0.8f, 0.5f),
                DebrisSpeed = new Vector2(1.5f, 3.5f),
                DebrisGravity = 0.5f,
            },

            // ガラス: 鋭い破片＋きらめき。
            new()
            {
                Kind = SurfaceKind.Glass,
                BaseScale = 1f,
                SparkCount = 14,
                SparkColor = new Color(0.85f, 0.97f, 1f),
                SparkSpeed = new Vector2(5f, 11f),
                SparkLife = new Vector2(0.2f, 0.5f),
                SparkSize = 0.02f,
                SparkStretch = 2.5f,
                Flash = true,
                FlashColor = new Color(0.9f, 0.98f, 1f),
                FlashSize = 0.5f,
                DustCount = 4,
                DustColor = new Color(0.9f, 0.95f, 1f, 0.3f),
                DebrisCount = 12,
                DebrisColor = new Color(0.78f, 0.92f, 0.98f),
                DebrisSize = new Vector2(0.02f, 0.055f),
                DebrisShape = new Vector3(0.2f, 1f, 1f),
                DebrisSpeed = new Vector2(3.5f, 8f),
            },
        };
    }

    // ───────────────────────────── プレハブ組み立て ─────────────────────────────

    static GameObject BuildPrefab(
        Recipe recipe,
        Material sparkMat,
        Material glowMat,
        Material dustMat,
        Material debrisMat)
    {
        var root = new GameObject($"VFX_SurfaceImpact_{recipe.Kind}");

        try
        {
            if (recipe.Flash)
                BuildFlash(root.transform, recipe, glowMat);
            if (recipe.SparkCount > 0)
                BuildSparks(root.transform, recipe, sparkMat);
            if (recipe.DustCount > 0)
                BuildDust(root.transform, recipe, dustMat);
            if (recipe.DebrisCount > 0)
                BuildDebris(root.transform, recipe, debrisMat);

            string path = $"{PrefabFolder}/VFX_SurfaceImpact_{recipe.Kind}.prefab";
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static ParticleSystem CreateChild(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.playOnAwake = true;
        main.duration = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = 200;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;

        return ps;
    }

    static void BuildFlash(Transform parent, Recipe recipe, Material glowMat)
    {
        ParticleSystem ps = CreateChild(parent, "Flash");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = 0.12f;
        main.startSpeed = 0f;
        main.startSize = recipe.FlashSize;
        main.startColor = recipe.FlashColor;
        main.gravityModifier = 0f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        ApplyFadeOut(ps, 0.0f);
        ApplySizeCurve(ps, 0.35f, 1f, 1.15f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = glowMat;
        renderer.sortingFudge = -10f;
    }

    static void BuildSparks(Transform parent, Recipe recipe, Material sparkMat)
    {
        ParticleSystem ps = CreateChild(parent, "Sparks");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(recipe.SparkLife.x, recipe.SparkLife.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.SparkSpeed.x, recipe.SparkSpeed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(recipe.SparkSize * 0.7f, recipe.SparkSize * 1.3f);
        main.startColor = recipe.SparkColor;
        main.gravityModifier = recipe.SparkGravity;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.SparkCount) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 42f;
        shape.radius = 0.05f;

        ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.dampen = 0.12f;
        drag.limit = new ParticleSystem.MinMaxCurve(3f);

        ApplyFadeOut(ps, 0.45f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.06f;
        renderer.lengthScale = recipe.SparkStretch;
        renderer.sharedMaterial = sparkMat;
        renderer.sortingFudge = -8f;
    }

    static void BuildDust(Transform parent, Recipe recipe, Material dustMat)
    {
        ParticleSystem ps = CreateChild(parent, "Dust");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(recipe.DustLife.x, recipe.DustLife.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.DustSpeed.x, recipe.DustSpeed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(recipe.DustSize.x, recipe.DustSize.y);
        main.startColor = recipe.DustColor;
        main.gravityModifier = recipe.DustGravity;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.DustCount) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = recipe.DustConeAngle;
        shape.radius = 0.08f;

        ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.z = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f);

        ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.dampen = 0.5f;
        drag.limit = new ParticleSystem.MinMaxCurve(1.2f);

        ApplyFadeOut(ps, 0.15f);
        ApplySizeCurve(ps, 0.55f, 1f, 1.35f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = dustMat;
        renderer.sortingFudge = 2f;
    }

    static void BuildDebris(Transform parent, Recipe recipe, Material debrisMat)
    {
        ParticleSystem ps = CreateChild(parent, "Debris");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(recipe.DebrisLife.x, recipe.DebrisLife.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.DebrisSpeed.x, recipe.DebrisSpeed.y);
        main.startColor = recipe.DebrisColor;
        main.gravityModifier = recipe.DebrisGravity;
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(
            recipe.DebrisSize.x * recipe.DebrisShape.x,
            recipe.DebrisSize.y * recipe.DebrisShape.x);
        main.startSizeY = new ParticleSystem.MinMaxCurve(
            recipe.DebrisSize.x * recipe.DebrisShape.y,
            recipe.DebrisSize.y * recipe.DebrisShape.y);
        main.startSizeZ = new ParticleSystem.MinMaxCurve(
            recipe.DebrisSize.x * recipe.DebrisShape.z,
            recipe.DebrisSize.y * recipe.DebrisShape.z);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.DebrisCount) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 50f;
        shape.radius = 0.06f;

        ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.separateAxes = true;
        spin.x = new ParticleSystem.MinMaxCurve(-8f, 8f);
        spin.y = new ParticleSystem.MinMaxCurve(-8f, 8f);
        spin.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

        ParticleSystem.CollisionModule collision = ps.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.dampen = 0.55f;
        collision.bounce = 0.25f;
        collision.lifetimeLoss = 0.25f;
        collision.quality = ParticleSystemCollisionQuality.Medium;

        ApplyFadeOut(ps, 0.7f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        renderer.sharedMaterial = debrisMat;
        renderer.enableGPUInstancing = true;
    }

    /// <summary>寿命の <paramref name="fadeStart"/> 以降でアルファを 0 に落とす。</summary>
    static void ApplyFadeOut(ParticleSystem ps, float fadeStart)
    {
        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;

        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, Mathf.Clamp01(fadeStart)),
                new GradientAlphaKey(0f, 1f),
            });

        col.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    /// <summary>生成→膨らむ→少し縮む、のサイズ推移。</summary>
    static void ApplySizeCurve(ParticleSystem ps, float start, float peak, float end)
    {
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;

        var curve = new AnimationCurve(
            new Keyframe(0f, start),
            new Keyframe(0.25f, peak),
            new Keyframe(1f, end));
        size.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    // ───────────────────────────── テクスチャ生成 ─────────────────────────────

    delegate Color PixelPainter(float nx, float ny);

    static Texture2D CreateOrLoadTexture(string name, int size, PixelPainter painter)
    {
        string path = $"{TextureFolder}/{name}.png";

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size * 2f - 1f;
                float ny = (y + 0.5f) / size * 2f - 1f;
                pixels[y * size + x] = painter(nx, ny);
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();

        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);

        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>中心が明るく、外へ滑らかに消える丸。粉塵・グロー用。</summary>
    static Color PaintSoftDot(float nx, float ny)
    {
        float r = Mathf.Sqrt(nx * nx + ny * ny);
        float a = Mathf.Clamp01(1f - r);
        a = a * a * (3f - 2f * a); // smoothstep
        return new Color(1f, 1f, 1f, a);
    }

    /// <summary>芯が固く、縁だけぼける丸。火花用。</summary>
    static Color PaintHardDot(float nx, float ny)
    {
        float r = Mathf.Sqrt(nx * nx + ny * ny);
        float a = Mathf.Clamp01((1f - r) / 0.45f);
        a = Mathf.Clamp01(a);
        return new Color(1f, 1f, 1f, a);
    }

    /// <summary>ノイズで縁を崩した煙玉。土煙・砂煙用。</summary>
    static Color PaintSmokePuff(float nx, float ny)
    {
        float r = Mathf.Sqrt(nx * nx + ny * ny);
        float angle = Mathf.Atan2(ny, nx);

        // 縁を波打たせて自然な塊に見せる
        float wobble =
            0.10f * Mathf.Sin(angle * 3f + 1.3f)
            + 0.06f * Mathf.Sin(angle * 5f - 0.7f)
            + 0.04f * Mathf.Sin(angle * 9f + 2.1f);

        float edge = 1f + wobble;
        float a = Mathf.Clamp01((edge - r) / 0.55f);
        a = a * a * (3f - 2f * a);

        // 内側にゆるいムラを入れて平坦さを消す（格子模様に見えないよう低周波＋非整数比）
        float grain =
            0.94f
            + 0.035f * Mathf.Sin(nx * 3.7f + ny * 2.3f)
            + 0.025f * Mathf.Sin(nx * 1.9f - ny * 4.1f + 1.7f);
        return new Color(1f, 1f, 1f, Mathf.Clamp01(a * grain));
    }

    // ───────────────────────────── マテリアル生成 ─────────────────────────────

    enum BlendKind
    {
        Additive,
        Alpha,
        Opaque,
    }

    static Material CreateOrLoadMaterial(string name, Texture2D texture, BlendKind blend)
    {
        string path = $"{MaterialFolder}/{name}.mat";

        Shader shader = Shader.Find(ParticleShaderName) ?? Shader.Find(FallbackShaderName);
        if (shader == null)
        {
            Debug.LogError($"[SurfaceImpactVfxBuilder] パーティクル用シェーダが見つかりません: {ParticleShaderName}");
            return null;
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        else
        {
            material.shader = shader;
        }

        if (texture != null)
        {
            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex"))
                material.SetTexture("_MainTex", texture);
        }

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Color.white);

        ApplyBlend(material, blend);

        EditorUtility.SetDirty(material);
        return material;
    }

    static void ApplyBlend(Material material, BlendKind blend)
    {
        switch (blend)
        {
            case BlendKind.Additive:
                SetTransparent(material, BlendMode.SrcAlpha, BlendMode.One, renderQueue: 3100);
                material.EnableKeyword("_EMISSION");
                break;

            case BlendKind.Alpha:
                SetTransparent(material, BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, renderQueue: 3000);
                break;

            case BlendKind.Opaque:
                material.SetOverrideTag("RenderType", "Opaque");
                SetFloatIfPresent(material, "_Surface", 0f);
                SetFloatIfPresent(material, "_SrcBlend", (float)BlendMode.One);
                SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.Zero);
                SetFloatIfPresent(material, "_ZWrite", 1f);
                material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                material.renderQueue = (int)RenderQueue.Geometry;
                break;
        }
    }

    static void SetTransparent(Material material, BlendMode src, BlendMode dst, int renderQueue)
    {
        material.SetOverrideTag("RenderType", "Transparent");
        SetFloatIfPresent(material, "_Surface", 1f);
        SetFloatIfPresent(material, "_Blend", 0f);
        SetFloatIfPresent(material, "_SrcBlend", (float)src);
        SetFloatIfPresent(material, "_DstBlend", (float)dst);
        SetFloatIfPresent(material, "_ZWrite", 0f);
        SetFloatIfPresent(material, "_AlphaClip", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.renderQueue = renderQueue;
    }

    static void SetFloatIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property))
            material.SetFloat(property, value);
    }

    // ───────────────────────────── アセット土台 ─────────────────────────────

    static SurfaceImpactLibrary LoadOrCreateLibrary()
    {
        var library = AssetDatabase.LoadAssetAtPath<SurfaceImpactLibrary>(LibraryPath);
        if (library != null)
            return library;

        library = ScriptableObject.CreateInstance<SurfaceImpactLibrary>();
        library.EnsureAllKindEntries();
        AssetDatabase.CreateAsset(library, LibraryPath);
        return library;
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder))
            return;

        string[] parts = folder.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = $"{current}/{parts[i]}";
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
