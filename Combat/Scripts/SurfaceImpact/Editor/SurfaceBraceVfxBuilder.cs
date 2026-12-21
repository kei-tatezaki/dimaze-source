using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 「踏ん張り（ずり足）」専用の材質別 VFX を自動生成してプレハブ化し、
/// <see cref="SurfaceImpactLibrary"/> の braceEffectPrefab に割り当てるエディタツール。
///
/// メニュー: Tools → RogueAI → 踏ん張りエフェクトを生成
/// 何度実行しても同じ場所を上書きするので、作り直したいときはそのまま再実行してよい。
///
/// 通常のヒットエフェクト（<see cref="SurfaceImpactVfxBuilder"/>）は面の法線方向へ
/// 吹き出す一撃だが、こちらは足元で「横へ擦れて広がる」ことを狙っている:
///   Scuff … 地面に貼り付く擦り跡
///   Dust  … 法線に垂直な円形に、低く広がる土煙
///   Grit  … 地面を転がって散る細かい粒
///
/// 出す側（EnemyCombatVitality）が押し出し方向を渡していないので、
/// 方向は持たせず放射状にしてある。方向付きにしたい場合は
/// SurfaceImpactSystem に押し出しベクトルを流す配線が別途必要。
/// </summary>
public static class SurfaceBraceVfxBuilder
{
    const string VfxRoot = "Assets/_Project/RogueAI/Combat/VFX/SurfaceImpact";
    const string TextureFolder = VfxRoot + "/Textures";
    const string MaterialFolder = VfxRoot + "/Materials";
    const string PrefabFolder = VfxRoot + "/Prefabs";
    const string LibraryPath = "Assets/_Project/RogueAI/Combat/Resources/SurfaceImpactLibrary.asset";

    const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";
    const string FallbackShaderName = "Particles/Standard Unlit";

    [MenuItem("Tools/RogueAI/踏ん張りエフェクトを生成", false, 201)]
    public static void BuildAll()
    {
        try
        {
            EnsureFolder(TextureFolder);
            EnsureFolder(MaterialFolder);
            EnsureFolder(PrefabFolder);

            var library = AssetDatabase.LoadAssetAtPath<SurfaceImpactLibrary>(LibraryPath);
            if (library == null)
            {
                Debug.LogError(
                    "[SurfaceBraceVfxBuilder] SurfaceImpactLibrary が見つかりません: " + LibraryPath
                    + "。先に「Tools → RogueAI → 材質ヒットエフェクトを生成」を実行してください。");
                return;
            }

            EditorUtility.DisplayProgressBar("踏ん張りエフェクト", "テクスチャを生成中...", 0.1f);
            Texture2D streak = CreateOrLoadTexture("SurfaceBrace_Streak", 128, PaintStreak);
            Texture2D puff = CreateOrLoadTexture("SurfaceBrace_Puff", 128, PaintLowPuff);

            EditorUtility.DisplayProgressBar("踏ん張りエフェクト", "マテリアルを生成中...", 0.25f);
            Material scuffMat = CreateOrLoadMaterial("M_SurfaceBrace_Scuff", streak, BlendKind.Alpha);
            Material dustMat = CreateOrLoadMaterial("M_SurfaceBrace_Dust", puff, BlendKind.Alpha);
            Material gritMat = CreateOrLoadMaterial("M_SurfaceBrace_Grit", null, BlendKind.Opaque);

            if (scuffMat == null || dustMat == null || gritMat == null)
                return;

            var recipes = BuildRecipes();
            float step = 0.65f / Mathf.Max(1, recipes.Count);
            float progress = 0.3f;

            foreach (BraceRecipe recipe in recipes)
            {
                EditorUtility.DisplayProgressBar(
                    "踏ん張りエフェクト",
                    $"{recipe.Kind} の踏ん張りパーティクルを組み立て中...",
                    progress);
                progress += step;

                GameObject prefab = BuildPrefab(recipe, scuffMat, dustMat, gritMat);
                SurfaceImpactLibrary.Entry entry = library.GetOrCreateEntry(recipe.Kind);
                entry.braceEffectPrefab = prefab;
            }

            library.EnsureAllKindEntries();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"[SurfaceBraceVfxBuilder] {recipes.Count} 種類の踏ん張りエフェクトを生成し、"
                + $"{LibraryPath} の braceEffectPrefab に割り当てました。",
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

    class BraceRecipe
    {
        public SurfaceKind Kind;

        // 地面に残る擦り跡
        public bool Scuff = true;
        public Color ScuffColor = new(0.75f, 0.72f, 0.66f, 0.5f);
        public float ScuffSize = 1.1f;
        public float ScuffLife = 0.5f;

        // 低く横へ広がる土煙
        public int DustCount = 8;
        public Color DustColor = new(0.78f, 0.76f, 0.72f, 0.5f);
        public Vector2 DustSpeed = new(1.1f, 2.4f);
        public Vector2 DustLife = new(0.45f, 0.9f);
        public Vector2 DustSize = new(0.3f, 0.7f);
        public float DustRise = 0.35f;
        public float DustRadius = 0.18f;

        // 地面を転がる粒
        public int GritCount = 5;
        public Color GritColor = new(0.6f, 0.58f, 0.54f);
        public Vector2 GritSize = new(0.02f, 0.05f);
        public Vector3 GritShape = Vector3.one;
        public Vector2 GritSpeed = new(1.5f, 4f);
    }

    static List<BraceRecipe> BuildRecipes()
    {
        return new List<BraceRecipe>
        {
            // 汎用。控えめな灰色の擦れ。
            new()
            {
                Kind = SurfaceKind.Default,
                ScuffColor = new Color(0.75f, 0.73f, 0.70f, 0.45f),
                DustCount = 8,
                DustColor = new Color(0.78f, 0.78f, 0.76f, 0.45f),
                GritCount = 4,
            },

            // 石: 白っぽい粉が擦れて散り、細かい欠片が跳ねる。
            new()
            {
                Kind = SurfaceKind.Stone,
                ScuffColor = new Color(0.80f, 0.78f, 0.74f, 0.5f),
                ScuffSize = 1.15f,
                DustCount = 11,
                DustColor = new Color(0.80f, 0.78f, 0.73f, 0.5f),
                DustSize = new Vector2(0.28f, 0.65f),
                GritCount = 7,
                GritColor = new Color(0.72f, 0.70f, 0.66f),
                GritSize = new Vector2(0.022f, 0.05f),
            },

            // 木: 板が軋むイメージ。木くずが低く滑る。
            new()
            {
                Kind = SurfaceKind.Wood,
                ScuffColor = new Color(0.62f, 0.46f, 0.28f, 0.45f),
                DustCount = 7,
                DustColor = new Color(0.72f, 0.58f, 0.40f, 0.45f),
                DustSize = new Vector2(0.22f, 0.5f),
                DustSpeed = new Vector2(0.9f, 2f),
                GritCount = 8,
                GritColor = new Color(0.55f, 0.37f, 0.20f),
                GritShape = new Vector3(0.25f, 0.25f, 1.6f),
                GritSize = new Vector2(0.02f, 0.055f),
            },

            // 金属: 煙はほぼ出ず、削れた粒だけが甲高く散る。
            new()
            {
                Kind = SurfaceKind.Metal,
                ScuffColor = new Color(0.82f, 0.82f, 0.85f, 0.3f),
                ScuffSize = 0.95f,
                ScuffLife = 0.35f,
                DustCount = 4,
                DustColor = new Color(0.72f, 0.72f, 0.75f, 0.28f),
                DustSize = new Vector2(0.15f, 0.35f),
                GritCount = 9,
                GritColor = new Color(0.85f, 0.82f, 0.72f),
                GritSize = new Vector2(0.012f, 0.03f),
                GritSpeed = new Vector2(2.5f, 5.5f),
            },

            // 土: 主役。もったりした土煙が足元から低く噴き出す。
            new()
            {
                Kind = SurfaceKind.Dirt,
                ScuffColor = new Color(0.42f, 0.32f, 0.22f, 0.6f),
                ScuffSize = 1.35f,
                ScuffLife = 0.65f,
                DustCount = 16,
                DustColor = new Color(0.52f, 0.41f, 0.30f, 0.62f),
                DustSize = new Vector2(0.4f, 0.95f),
                DustSpeed = new Vector2(1.3f, 3.0f),
                DustLife = new Vector2(0.6f, 1.2f),
                DustRise = 0.5f,
                DustRadius = 0.22f,
                GritCount = 9,
                GritColor = new Color(0.45f, 0.34f, 0.24f),
                GritSize = new Vector2(0.025f, 0.07f),
            },

            // 草: 葉が低く飛び散る。煙は薄い。
            new()
            {
                Kind = SurfaceKind.Grass,
                ScuffColor = new Color(0.34f, 0.45f, 0.24f, 0.45f),
                ScuffSize = 1.2f,
                DustCount = 7,
                DustColor = new Color(0.45f, 0.55f, 0.32f, 0.4f),
                DustSize = new Vector2(0.22f, 0.55f),
                GritCount = 13,
                GritColor = new Color(0.36f, 0.60f, 0.24f),
                GritShape = new Vector3(0.15f, 1.0f, 0.6f),
                GritSize = new Vector2(0.025f, 0.07f),
                GritSpeed = new Vector2(1.8f, 4.5f),
            },

            // 砂: いちばん派手に散る。細かい砂煙が広く漂う。
            new()
            {
                Kind = SurfaceKind.Sand,
                ScuffColor = new Color(0.80f, 0.70f, 0.48f, 0.55f),
                ScuffSize = 1.4f,
                ScuffLife = 0.6f,
                DustCount = 20,
                DustColor = new Color(0.82f, 0.72f, 0.50f, 0.55f),
                DustSize = new Vector2(0.32f, 0.85f),
                DustSpeed = new Vector2(1.4f, 3.2f),
                DustLife = new Vector2(0.55f, 1.15f),
                DustRise = 0.45f,
                DustRadius = 0.24f,
                GritCount = 12,
                GritColor = new Color(0.86f, 0.76f, 0.55f),
                GritSize = new Vector2(0.012f, 0.03f),
            },

            // 水: 擦り跡ではなく、低い波紋と飛沫。
            new()
            {
                Kind = SurfaceKind.Water,
                ScuffColor = new Color(0.85f, 0.93f, 1f, 0.4f),
                ScuffSize = 1.3f,
                ScuffLife = 0.55f,
                DustCount = 10,
                DustColor = new Color(0.85f, 0.93f, 1f, 0.38f),
                DustSize = new Vector2(0.25f, 0.6f),
                DustRise = 0.5f,
                GritCount = 12,
                GritColor = new Color(0.78f, 0.90f, 1f),
                GritSize = new Vector2(0.015f, 0.04f),
                GritSpeed = new Vector2(2f, 5f),
            },

            // 布: ほとんど音もなくほこりが舞うだけ。
            new()
            {
                Kind = SurfaceKind.Cloth,
                ScuffColor = new Color(0.80f, 0.76f, 0.70f, 0.3f),
                ScuffSize = 1f,
                ScuffLife = 0.45f,
                DustCount = 8,
                DustColor = new Color(0.80f, 0.76f, 0.70f, 0.35f),
                DustSize = new Vector2(0.2f, 0.5f),
                DustSpeed = new Vector2(0.7f, 1.6f),
                GritCount = 3,
                GritColor = new Color(0.85f, 0.82f, 0.75f),
                GritShape = new Vector3(0.1f, 0.8f, 0.5f),
                GritSpeed = new Vector2(1f, 2.5f),
            },

            // ガラス・氷: 擦れた破片が滑っていく。
            new()
            {
                Kind = SurfaceKind.Glass,
                ScuffColor = new Color(0.88f, 0.96f, 1f, 0.35f),
                ScuffSize = 1.1f,
                ScuffLife = 0.4f,
                DustCount = 5,
                DustColor = new Color(0.9f, 0.95f, 1f, 0.28f),
                DustSize = new Vector2(0.18f, 0.45f),
                GritCount = 11,
                GritColor = new Color(0.78f, 0.92f, 0.98f),
                GritShape = new Vector3(0.2f, 1f, 1f),
                GritSize = new Vector2(0.018f, 0.05f),
                GritSpeed = new Vector2(2.5f, 6f),
            },
        };
    }

    // ───────────────────────────── プレハブ組み立て ─────────────────────────────

    static GameObject BuildPrefab(
        BraceRecipe recipe,
        Material scuffMat,
        Material dustMat,
        Material gritMat)
    {
        var root = new GameObject($"VFX_SurfaceBrace_{recipe.Kind}");

        try
        {
            if (recipe.Scuff)
                BuildScuff(root.transform, recipe, scuffMat);
            if (recipe.DustCount > 0)
                BuildGroundDust(root.transform, recipe, dustMat);
            if (recipe.GritCount > 0)
                BuildGrit(root.transform, recipe, gritMat);

            string path = $"{PrefabFolder}/VFX_SurfaceBrace_{recipe.Kind}.prefab";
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

    /// <summary>地面に貼り付く擦り跡。横へ伸びながら消える。</summary>
    static void BuildScuff(Transform parent, BraceRecipe recipe, Material scuffMat)
    {
        ParticleSystem ps = CreateChild(parent, "Scuff");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = recipe.ScuffLife;
        main.startSpeed = 0f;
        main.startSize = recipe.ScuffSize;
        main.startColor = recipe.ScuffColor;
        main.gravityModifier = 0f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        ApplyFadeOut(ps, 0.1f);
        // 出た瞬間から横へ伸び続ける＝擦れて広がった跡に見せる。
        ApplySizeCurve(ps, 0.55f, 1f, 1.7f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        // 踏ん張りは床でしか起きないので、法線ではなくワールド水平面に寝かせる。
        renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        renderer.sharedMaterial = scuffMat;
        renderer.sortingFudge = 4f;
    }

    /// <summary>法線に垂直な円形に噴き出す、低い土煙。</summary>
    static void BuildGroundDust(Transform parent, BraceRecipe recipe, Material dustMat)
    {
        ParticleSystem ps = CreateChild(parent, "GroundDust");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(recipe.DustLife.x, recipe.DustLife.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.DustSpeed.x, recipe.DustSpeed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(recipe.DustSize.x, recipe.DustSize.y);
        main.startColor = recipe.DustColor;
        main.gravityModifier = -0.02f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.DustCount) });

        // Circle はローカル XY 平面へ放射状に出す。
        // SurfaceImpactSystem がローカル +Z＝面の法線になるよう回してくれるので、
        // これで「地面に沿って横へ広がる」向きになる。
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = recipe.DustRadius;
        shape.radiusThickness = 1f;
        shape.arc = 360f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.Random;

        // 横に広がったあと、ふわりとだけ持ち上がる。
        ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        // x/y/z は同じモードで揃えないと Unity が "Particle Velocity curves must all be in the same mode" を出す。
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(recipe.DustRise * 0.4f, recipe.DustRise);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.z = new ParticleSystem.MinMaxCurve(-1f, 1f);

        // すぐ失速させると「その場で踏ん張った」煙になる。流れていくと走った煙に見える。
        ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.dampen = 0.65f;
        drag.limit = new ParticleSystem.MinMaxCurve(0.9f);

        ApplyFadeOut(ps, 0.2f);
        ApplySizeCurve(ps, 0.5f, 1f, 1.45f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = dustMat;
        renderer.sortingFudge = 2f;
    }

    /// <summary>地面を転がって散る細かい粒。</summary>
    static void BuildGrit(Transform parent, BraceRecipe recipe, Material gritMat)
    {
        ParticleSystem ps = CreateChild(parent, "Grit");

        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.GritSpeed.x, recipe.GritSpeed.y);
        main.startColor = recipe.GritColor;
        main.gravityModifier = 1.2f;
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(
            recipe.GritSize.x * recipe.GritShape.x,
            recipe.GritSize.y * recipe.GritShape.x);
        main.startSizeY = new ParticleSystem.MinMaxCurve(
            recipe.GritSize.x * recipe.GritShape.y,
            recipe.GritSize.y * recipe.GritShape.y);
        main.startSizeZ = new ParticleSystem.MinMaxCurve(
            recipe.GritSize.x * recipe.GritShape.z,
            recipe.GritSize.y * recipe.GritShape.z);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.GritCount) });

        // 土煙と同じくローカル XY 平面へ。粒は跳ねるので少し浮かせて出す。
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = recipe.DustRadius * 0.6f;
        shape.radiusThickness = 1f;
        shape.arc = 360f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.Random;

        ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.separateAxes = true;
        spin.x = new ParticleSystem.MinMaxCurve(-9f, 9f);
        spin.y = new ParticleSystem.MinMaxCurve(-9f, 9f);
        spin.z = new ParticleSystem.MinMaxCurve(-9f, 9f);

        ParticleSystem.CollisionModule collision = ps.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.dampen = 0.6f;
        collision.bounce = 0.2f;
        collision.lifetimeLoss = 0.3f;
        collision.quality = ParticleSystemCollisionQuality.Medium;

        ApplyFadeOut(ps, 0.7f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        renderer.sharedMaterial = gritMat;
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

    /// <summary>生成→膨らむ→さらに広がる、のサイズ推移。</summary>
    static void ApplySizeCurve(ParticleSystem ps, float start, float peak, float end)
    {
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;

        var curve = new AnimationCurve(
            new Keyframe(0f, start),
            new Keyframe(0.3f, peak),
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

    /// <summary>横に細長い擦り跡。中心が濃く、両端へ向けて尖って消える。</summary>
    static Color PaintStreak(float nx, float ny)
    {
        // 横（X）は緩やか、縦（Y）は急に落として細長い帯にする。
        float alongFalloff = Mathf.Clamp01(1f - Mathf.Abs(nx));
        alongFalloff = alongFalloff * alongFalloff * (3f - 2f * alongFalloff);

        // 端に行くほど帯を細くして、擦り始め・擦り終わりを尖らせる。
        float halfWidth = Mathf.Max(0.06f, 0.42f * alongFalloff);
        float acrossFalloff = Mathf.Clamp01(1f - Mathf.Abs(ny) / halfWidth);
        acrossFalloff = acrossFalloff * acrossFalloff * (3f - 2f * acrossFalloff);

        // 擦れムラ。均一な帯だとシールを貼ったように見える。
        float grain =
            0.86f
            + 0.09f * Mathf.Sin(nx * 11.3f + ny * 2.1f)
            + 0.05f * Mathf.Sin(nx * 23.7f - 1.2f);

        float a = alongFalloff * acrossFalloff * Mathf.Clamp01(grain);
        return new Color(1f, 1f, 1f, Mathf.Clamp01(a));
    }

    /// <summary>下側が重く潰れた煙玉。地を這う土煙用。</summary>
    static Color PaintLowPuff(float nx, float ny)
    {
        float r = Mathf.Sqrt(nx * nx + ny * ny);
        float angle = Mathf.Atan2(ny, nx);

        float wobble =
            0.11f * Mathf.Sin(angle * 3f + 0.9f)
            + 0.06f * Mathf.Sin(angle * 5f - 1.4f)
            + 0.04f * Mathf.Sin(angle * 8f + 2.4f);

        // 上側をわずかに削って、下に溜まった煙のシルエットにする。
        float squash = ny > 0f ? 0.90f : 1f;

        float edge = (1f + wobble) * squash;
        float a = Mathf.Clamp01((edge - r) / 0.5f);
        a = a * a * (3f - 2f * a);

        float grain =
            0.93f
            + 0.04f * Mathf.Sin(nx * 4.3f + ny * 2.7f)
            + 0.03f * Mathf.Sin(nx * 2.1f - ny * 5.3f + 1.1f);

        return new Color(1f, 1f, 1f, Mathf.Clamp01(a * grain));
    }

    // ───────────────────────────── マテリアル生成 ─────────────────────────────

    enum BlendKind
    {
        Alpha,
        Opaque,
    }

    static Material CreateOrLoadMaterial(string name, Texture2D texture, BlendKind blend)
    {
        string path = $"{MaterialFolder}/{name}.mat";

        Shader shader = Shader.Find(ParticleShaderName) ?? Shader.Find(FallbackShaderName);
        if (shader == null)
        {
            Debug.LogError($"[SurfaceBraceVfxBuilder] パーティクル用シェーダが見つかりません: {ParticleShaderName}");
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

        if (blend == BlendKind.Alpha)
        {
            material.SetOverrideTag("RenderType", "Transparent");
            SetFloatIfPresent(material, "_Surface", 1f);
            SetFloatIfPresent(material, "_Blend", 0f);
            SetFloatIfPresent(material, "_SrcBlend", (float)BlendMode.SrcAlpha);
            SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            SetFloatIfPresent(material, "_ZWrite", 0f);
            SetFloatIfPresent(material, "_AlphaClip", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHATEST_ON");
            material.renderQueue = 3000;
        }
        else
        {
            material.SetOverrideTag("RenderType", "Opaque");
            SetFloatIfPresent(material, "_Surface", 0f);
            SetFloatIfPresent(material, "_SrcBlend", (float)BlendMode.One);
            SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.Zero);
            SetFloatIfPresent(material, "_ZWrite", 1f);
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.renderQueue = (int)RenderQueue.Geometry;
        }

        EditorUtility.SetDirty(material);
        return material;
    }

    static void SetFloatIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property))
            material.SetFloat(property, value);
    }

    // ───────────────────────────── アセット土台 ─────────────────────────────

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
