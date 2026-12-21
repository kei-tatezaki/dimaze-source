using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 「下から湧き上がる」回復 VFX を生成する。メニュー <c>DIMAZE > VFX > Build Heal VFX</c>。
///
/// 出来るもの（Combat/VFX/Heal/ 配下）
///   Textures/  T_Heal*.png（手続き生成。白＋アルファ。色は粒側で付ける）
///   Materials/ M_Heal*_Add.mat（URP Particles/Unlit 加算。M_LaserFlare_Add の設定を複製）
///   Prefabs/   vfx_Heal_Rise_S.prefab（小: 木の実など）/ vfx_Heal_Rise_L.prefab（大: 回復薬・スキル）
///
/// 流れ（L の場合、0 秒 = 使った瞬間。ルートは足元に置く）
///   0.00  足元に光の輪が広がる＋床のにじみ＋点光源
///   0.00  光の筋が足元から一気に駆け上がる（勢い）
///   0.00〜0.35  きらめく粒が螺旋を描いて体の周りを昇る（本体）
///   0.00  体を包む縦の光柱がふわっと出て細りながら消える
///   0.12  小さな「＋」が胸のあたりから数個浮かぶ（回復だと一目で分かる記号は小さく残す）
///   0.35  頭の上で粒が弾ける（締め）
///
/// 値を変えたら同じメニューで作り直せばプレハブが上書きされる（参照は GUID で保たれる）。
/// </summary>
public static class HealVfxBuilder
{
    const string Root = "Assets/_Project/RogueAI/Combat/VFX/Heal";
    const string TexDir = Root + "/Textures";
    const string MatDir = Root + "/Materials";
    const string PrefabDir = Root + "/Prefabs";
    const string AdditiveTemplate = "Assets/_Project/RogueAI/Skills/Art/Laser/M_LaserFlare_Add.mat";

    static readonly Color HealMint = new Color(1f, 0.32f, 0.30f, 1f); // 2026-10-17 回復は赤（本人の指定）
    static readonly Color HealDeep = new Color(0.78f, 0.08f, 0.12f, 1f);
    static readonly Color HealPale = new Color(1f, 0.72f, 0.70f, 1f);

    // 2026-10-18 魔力（ManaHud.ManaColor と同じ青）
    static readonly Color ManaMint = new Color(0.35f, 0.80f, 1f, 1f);
    static readonly Color ManaDeep = new Color(0.10f, 0.45f, 0.85f, 1f);
    static readonly Color ManaPale = new Color(0.75f, 0.93f, 1f, 1f);

    // 2026-10-18 スピードポーション（琥珀）
    static readonly Color SpeedMint = new Color(1f, 0.76f, 0.24f, 1f);
    static readonly Color SpeedDeep = new Color(0.88f, 0.42f, 0.08f, 1f);
    static readonly Color SpeedPale = new Color(1f, 0.95f, 0.70f, 1f);

    // BuildPrefab の中で使う色。プロファイルごとに差し替える（名前は元のまま）。
    static Color Mint = HealMint, Deep = HealDeep, Pale = HealPale;

    struct Profile
    {
        public string name;
        public float size;       // 全体の大きさ
        public float count;      // 粒の数の倍率
        public float beamAlpha;  // 光柱の濃さ（0 で無し）
        public float beamWidth;
        public int crosses;      // 「＋」の数
        public float crownDelay; // 頭上で弾けるまで
        public float lightPeak;
        public bool secondRing;
        public int palette;      // 0 回復（赤）/ 1 魔力（青）
    }

    static readonly Profile Small = new Profile
    {
        name = "vfx_Heal_Rise_S", size = 0.85f, count = 0.55f, beamAlpha = 0.3f, beamWidth = 0.75f,
        crosses = 2, crownDelay = 0.26f, lightPeak = 1f, secondRing = false,
    };

    static readonly Profile Large = new Profile
    {
        name = "vfx_Heal_Rise_L", size = 1f, count = 1f, beamAlpha = 0.55f, beamWidth = 1f,
        crosses = 5, crownDelay = 0.36f, lightPeak = 2f, secondRing = true,
    };

    // 魔力: 「＋」は回復の記号なので出さない。
    static readonly Profile ManaSmall = new Profile
    {
        name = "vfx_Mana_Rise_S", size = 0.85f, count = 0.55f, beamAlpha = 0.3f, beamWidth = 0.75f,
        crosses = 0, crownDelay = 0.26f, lightPeak = 1f, secondRing = false, palette = 1,
    };

    static readonly Profile ManaLarge = new Profile
    {
        name = "vfx_Mana_Rise_L", size = 1f, count = 1f, beamAlpha = 0.5f, beamWidth = 1f,
        crosses = 0, crownDelay = 0.36f, lightPeak = 2f, secondRing = true, palette = 1,
    };

    struct Mats
    {
        public Material dot, sparkle, ring, streak, beam, plus;
    }

    [MenuItem("DIMAZE/VFX/Build Heal VFX")]
    public static void Build()
    {
        EnsureFolder(Root);
        EnsureFolder(TexDir);
        EnsureFolder(MatDir);
        EnsureFolder(PrefabDir);

        Mats mats;
        mats.dot = MakeMaterial("M_HealDot_Add", MakeTexture("T_HealDot", 128, 128, SoftDot), 1f);
        mats.sparkle = MakeMaterial("M_HealSparkle_Add", MakeTexture("T_HealSparkle", 128, 128, Sparkle), 1.2f);
        mats.ring = MakeMaterial("M_HealRing_Add", MakeTexture("T_HealRing", 256, 256, Ring), 1.4f);
        mats.streak = MakeMaterial("M_HealStreak_Add", MakeTexture("T_HealStreak", 64, 64, StreakDot), 1.2f);
        mats.beam = MakeMaterial("M_HealBeam_Add", MakeTexture("T_HealBeam", 128, 256, Beam), 1f);
        mats.plus = MakeMaterial("M_HealPlus_Add", MakeTexture("T_HealPlus", 128, 128, Plus), 1f);

        BuildPrefab(Small, mats);
        BuildPrefab(Large, mats);

        AssetDatabase.SaveAssets();
        Debug.Log("[HealVfxBuilder] vfx_Heal_Rise_S / vfx_Heal_Rise_L を作りました: " + PrefabDir);
    }

    static Mats LoadOrMakeMats()
    {
        EnsureFolder(Root); EnsureFolder(TexDir); EnsureFolder(MatDir); EnsureFolder(PrefabDir);
        Mats m;
        m.dot = MakeMaterial("M_HealDot_Add", MakeTexture("T_HealDot", 128, 128, SoftDot), 1f);
        m.sparkle = MakeMaterial("M_HealSparkle_Add", MakeTexture("T_HealSparkle", 128, 128, Sparkle), 1.2f);
        m.ring = MakeMaterial("M_HealRing_Add", MakeTexture("T_HealRing", 256, 256, Ring), 1.4f);
        m.streak = MakeMaterial("M_HealStreak_Add", MakeTexture("T_HealStreak", 64, 64, StreakDot), 1.2f);
        m.beam = MakeMaterial("M_HealBeam_Add", MakeTexture("T_HealBeam", 128, 256, Beam), 1f);
        m.plus = MakeMaterial("M_HealPlus_Add", MakeTexture("T_HealPlus", 128, 128, Plus), 1f);
        return m;
    }

    /// <summary>2026-10-18 魔力ポーション・青い妖精用。vfx_Mana_Rise_S / L（GUID は保たれる）。</summary>
    [MenuItem("DIMAZE/VFX/Build Mana VFX")]
    public static void BuildMana()
    {
        Mats mats = LoadOrMakeMats();
        BuildPrefab(ManaSmall, mats);
        BuildPrefab(ManaLarge, mats);
        AssetDatabase.SaveAssets();
        Debug.Log("[HealVfxBuilder] vfx_Mana_Rise_S / L を作りました");
    }

    /// <summary>
    /// 2026-10-18 スピードポーション。
    ///   vfx_Speed_Burst … 飲んだ瞬間。足元の風の輪＋体を巻いて駆け上がる風の筋＋足元から外へ走る筋
    ///   vfx_Speed_Aura  … 効果中ずっと。動いたぶんだけ足元に琥珀の筋が尾を引く（止まると出ない）
    /// </summary>
    [MenuItem("DIMAZE/VFX/Build Speed VFX")]
    public static void BuildSpeed()
    {
        Mats m = LoadOrMakeMats();
        Mint = SpeedMint; Deep = SpeedDeep; Pale = SpeedPale;
        try
        {
            BuildSpeedBurst(m);
            BuildSpeedAura(m);
        }
        finally { Mint = HealMint; Deep = HealDeep; Pale = HealPale; }
        AssetDatabase.SaveAssets();
        Debug.Log("[HealVfxBuilder] vfx_Speed_Burst / vfx_Speed_Aura を作りました");
    }

    static void BuildSpeedBurst(Mats m)
    {
        var root = new GameObject("vfx_Speed_Burst");

        // 足元の風の輪（速く広がる）
        {
            ParticleSystem ps = NewSystem(root, "GroundRing", new Vector3(0f, 0.03f, 0f), m.ring, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main; main.duration = 0.1f; main.startLifetime = 0.38f; main.startSize = 2.8f;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.15f, 0.3f, 0.8f, 1f, 1f));
            ColorFade(ps, Pale, Mint, Deep, 0.03f, 1f, 0.4f);
        }
        {
            ParticleSystem ps = NewSystem(root, "GroundRing2", new Vector3(0f, 0.04f, 0f), m.ring, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main; main.duration = 0.1f; main.startDelay = 0.09f; main.startLifetime = 0.34f; main.startSize = 1.9f;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.2f, 0.35f, 0.85f, 1f, 1f));
            ColorFade(ps, Pale, Mint, Deep, 0.04f, 0.75f, 0.4f);
        }
        // 床のにじみ
        {
            ParticleSystem ps = NewSystem(root, "GroundGlow", new Vector3(0f, 0.02f, 0f), m.dot, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main; main.duration = 0.1f; main.startLifetime = 0.6f; main.startSize = 2.2f;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.6f, 0.3f, 1f, 1f, 1.05f));
            ColorFade(ps, Mint, Mint, Deep, 0.05f, 0.45f, 0.3f);
        }
        // 体を巻いて駆け上がる風の筋（引き伸ばした粒を速く公転させる）
        {
            ParticleSystem ps = NewSystem(root, "WindSwirl", new Vector3(0f, 0.45f, 0f), m.streak, ParticleSystemRenderMode.Stretch);
            var main = ps.main; main.duration = 0.25f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.17f);
            BurstSpread(ps, 64, 6, 0.04f);
            FlatCircle(ps, 0.65f, 0.1f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            // 縦に速いと炎に見える（1 回目の確認）。横に回る速さを主にして「風が巻く」弧にする。
            vel.y = new ParticleSystem.MinMaxCurve(1.7f, 2.7f);   // 足元はホットバーに隠れるので、腰から頭へ巻き上げる
            vel.orbitalY = new ParticleSystem.MinMaxCurve(12f, 15f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f); vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);   // 3 軸の型を揃える（揃っていないとエラー）
            vel.radial = new ParticleSystem.MinMaxCurve(-0.25f, 0.05f);
            var r = ps.GetComponent<ParticleSystemRenderer>(); r.velocityScale = 0.09f; r.lengthScale = 1.4f;
            SizeCurve(ps, Curve(0f, 0.6f, 0.2f, 1f, 1f, 0.3f));
            ColorFade(ps, Pale, Mint, Deep, 0.04f, 1f, 0.45f);
        }
        // 足元から外へ走る筋（地面を蹴った勢い）
        {
            ParticleSystem ps = NewSystem(root, "DashLines", new Vector3(0f, 0.08f, 0f), m.streak, ParticleSystemRenderMode.Stretch);
            var main = ps.main; main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 9f);
            Burst(ps, 0f, 18);
            FlatCircle(ps, 0.35f, 0f);
            var shape = ps.shape; shape.radiusThickness = 0f;
            var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.limit = 0f; limit.dampen = 0.12f;
            var r = ps.GetComponent<ParticleSystemRenderer>(); r.velocityScale = 0.07f; r.lengthScale = 1f;
            ColorFade(ps, Pale, Mint, Deep, 0.02f, 0.9f, 0.3f);
        }
        // きらめき（胸〜頭で弾ける）
        {
            ParticleSystem ps = NewSystem(root, "Sparks", new Vector3(0f, 1.2f, 0f), m.sparkle, ParticleSystemRenderMode.Billboard);
            var main = ps.main; main.duration = 0.1f; main.startDelay = 0.16f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.18f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 0.25f);
            Burst(ps, 0f, 12);
            var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.3f;
            var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.limit = 0f; limit.dampen = 0.1f;
            SizeCurve(ps, Curve(0f, 1f, 1f, 0f));
            ColorFade(ps, Color.white, Pale, Mint, 0.01f, 1f, 0.4f);
        }
        AddLight(root, 0.8f, 1.6f, 3.2f, 0.06f, 0.5f);
        PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/vfx_Speed_Burst.prefab");
        Object.DestroyImmediate(root);
    }

    static void BuildSpeedAura(Mats m)
    {
        var root = new GameObject("vfx_Speed_Aura");
        // 動いた距離ぶんだけ出る足元の尾（ワールド空間に残る＝走った跡になる）
        {
            ParticleSystem ps = NewSystem(root, "FootTrail", new Vector3(0f, 0.12f, 0f), m.streak, ParticleSystemRenderMode.Billboard);
            var main = ps.main; main.loop = true; main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.2f, 0.34f);
            main.maxParticles = 160;
            var em = ps.emission; em.rateOverDistance = 10f;
            var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.28f; shape.radiusThickness = 1f; shape.rotation = new Vector3(90f, 0f, 0f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
            SizeCurve(ps, Curve(0f, 1f, 1f, 0.1f));
            ColorFade(ps, Pale, Mint, Deep, 0.05f, 0.8f, 0.35f);
        }
        // 走ったときの細い筋（風を切る）
        {
            ParticleSystem ps = NewSystem(root, "WindStreaks", new Vector3(0f, 0.7f, 0f), m.streak, ParticleSystemRenderMode.Stretch);
            var main = ps.main; main.loop = true; main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.26f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.1f);
            main.maxParticles = 80;
            var em = ps.emission; em.rateOverDistance = 3f;
            var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.45f; shape.radiusThickness = 0.3f;
            var iv = ps.inheritVelocity; iv.enabled = true; iv.mode = ParticleSystemInheritVelocityMode.Initial; iv.curve = new ParticleSystem.MinMaxCurve(-0.6f);
            var r = ps.GetComponent<ParticleSystemRenderer>(); r.velocityScale = 0.08f; r.lengthScale = 1f;
            ColorFade(ps, Pale, Mint, Deep, 0.1f, 0.5f, 0.4f);
        }
        // 止まっていても「効いている」と分かる、足元から昇る小さな粒（控えめ）
        {
            ParticleSystem ps = NewSystem(root, "Motes", new Vector3(0f, 0.1f, 0f), m.sparkle, ParticleSystemRenderMode.Billboard);
            var main = ps.main; main.loop = true; main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.9f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.1f);
            main.maxParticles = 30;
            var em = ps.emission; em.rateOverTime = 3.5f;
            FlatCircle(ps, 0.35f, 1f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
            SizeCurve(ps, Curve(0f, 0.3f, 0.2f, 1f, 1f, 0f));
            ColorFade(ps, Pale, Mint, Deep, 0.1f, 0.8f, 0.5f);
        }
        PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/vfx_Speed_Aura.prefab");
        Object.DestroyImmediate(root);
    }

    static void AddLight(GameObject root, float y, float peak, float range, float attack, float release)
    {
        var go = new GameObject("Light");
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point; light.color = Mint; light.range = range; light.intensity = 0f; light.shadows = LightShadows.None;
        var comp = go.AddComponent<HealVfxLight>();
        var so = new SerializedObject(comp);
        so.FindProperty("peakIntensity").floatValue = peak;
        so.FindProperty("attackSeconds").floatValue = attack;
        so.FindProperty("releaseSeconds").floatValue = release;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // =====================================================================
    // プレハブ
    // =====================================================================

    static void BuildPrefab(Profile p, Mats m)
    {
        if (p.palette == 1) { Mint = ManaMint; Deep = ManaDeep; Pale = ManaPale; }
        else { Mint = HealMint; Deep = HealDeep; Pale = HealPale; }
        var root = new GameObject(p.name);
        float s = p.size;

        // --- 足元の輪 ---
        {
            ParticleSystem ps = NewSystem(root, "GroundRing", new Vector3(0f, 0.03f, 0f), m.ring, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startLifetime = 0.55f;
            main.startSize = 2.2f * s;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.25f, 0.35f, 0.85f, 1f, 1f));
            ColorFade(ps, Pale, Mint, Deep, 0.04f, 1f, 0.55f);
        }

        if (p.secondRing)
        {
            ParticleSystem ps = NewSystem(root, "GroundRing2", new Vector3(0f, 0.04f, 0f), m.ring, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startDelay = 0.12f;
            main.startLifetime = 0.5f;
            main.startSize = 1.5f * s;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.2f, 0.4f, 0.8f, 1f, 1f));
            ColorFade(ps, Pale, Mint, Deep, 0.05f, 0.7f, 0.5f);
        }

        // --- 床のにじみ ---
        {
            ParticleSystem ps = NewSystem(root, "GroundGlow", new Vector3(0f, 0.02f, 0f), m.dot, ParticleSystemRenderMode.HorizontalBillboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startLifetime = 0.8f;
            main.startSize = 2.4f * s;
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.6f, 0.3f, 1f, 1f, 1.05f));
            ColorFade(ps, Mint, Mint, Deep, 0.06f, 0.55f, 0.35f);
        }

        // --- 光柱 ---
        if (p.beamAlpha > 0f)
        {
            ParticleSystem ps = NewSystem(root, "Beam", new Vector3(0f, 1.25f * s, 0f), m.beam, ParticleSystemRenderMode.VerticalBillboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startLifetime = 0.6f;
            main.startSize3D = true;
            main.startSizeX = 1.7f * s * p.beamWidth;
            main.startSizeY = 2.7f * s;
            main.startSizeZ = 1f;
            Burst(ps, 0f, 1);
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.separateAxes = true;
            sol.x = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 0.7f, 0.15f, 1f, 1f, 0.25f));
            sol.y = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 0.75f, 0.3f, 1f, 1f, 1.1f));
            sol.z = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));
            ColorFade(ps, Pale, Mint, Deep, 0.12f, p.beamAlpha, 0.6f);
        }

        // --- 光の筋（駆け上がる）---
        {
            ParticleSystem ps = NewSystem(root, "Streaks", new Vector3(0f, 0.05f, 0f), m.streak, ParticleSystemRenderMode.Stretch);
            var main = ps.main;
            main.duration = 0.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f * s, 0.17f * s);
            BurstSpread(ps, Mathf.RoundToInt(22 * p.count), 4, 0.04f);
            FlatCircle(ps, 0.42f * s, 0.25f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            AnimationCurve decel = Curve(0f, 1f, 0.5f, 0.55f, 1f, 0.25f);
            vel.x = new ParticleSystem.MinMaxCurve(0f, decel, decel);
            vel.z = new ParticleSystem.MinMaxCurve(0f, decel, decel);
            vel.y = new ParticleSystem.MinMaxCurve(6.5f * s, Curve(0f, 0.55f, 0.5f, 0.3f, 1f, 0.14f), decel);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.velocityScale = 0.16f;
            r.lengthScale = 1f;
            ColorFade(ps, Pale, Mint, Deep, 0.02f, 1f, 0.3f);
        }

        // --- きらめく粒（螺旋で昇る）---
        {
            ParticleSystem ps = NewSystem(root, "Motes", new Vector3(0f, 0.1f, 0f), m.sparkle, ParticleSystemRenderMode.Billboard);
            var main = ps.main;
            main.duration = 0.4f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.75f, 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f * s, 0.22f * s);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 0.25f);
            BurstSpread(ps, Mathf.RoundToInt(56 * p.count), 7, 0.05f);
            FlatCircle(ps, 0.6f * s, 0.35f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(1.3f * s, 2.7f * s);
            vel.orbitalY = new ParticleSystem.MinMaxCurve(2.2f, 3.4f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f); vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);   // 3 軸の型を揃える（揃っていないとエラー）
            vel.radial = new ParticleSystem.MinMaxCurve(-0.35f * s, -0.1f * s);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.25f;
            noise.frequency = 1.3f;
            noise.scrollSpeed = 0.6f;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            SizeCurve(ps, Curve(0f, 0.4f, 0.15f, 1f, 0.7f, 0.7f, 1f, 0f));
            ColorFade(ps, Pale, Mint, Deep, 0.05f, 1f, 0.45f);
        }

        // --- 淡い粒（量感）---
        {
            ParticleSystem ps = NewSystem(root, "Dust", new Vector3(0f, 0.1f, 0f), m.dot, ParticleSystemRenderMode.Billboard);
            var main = ps.main;
            main.duration = 0.45f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f * s, 0.28f * s);
            BurstSpread(ps, Mathf.RoundToInt(30 * p.count), 6, 0.07f);
            FlatCircle(ps, 0.7f * s, 0.6f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.6f * s, 1.5f * s);
            vel.orbitalY = new ParticleSystem.MinMaxCurve(1.2f, 2f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f); vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);   // 3 軸の型を揃える（揃っていないとエラー）
            vel.radial = new ParticleSystem.MinMaxCurve(-0.2f * s, 0f);
            SizeCurve(ps, Curve(0f, 0.3f, 0.25f, 1f, 1f, 0.2f));
            ColorFade(ps, Mint, Mint, Deep, 0.1f, 0.22f, 0.4f);
        }

        // --- ＋ ---
        if (p.crosses > 0)
        {
            ParticleSystem ps = NewSystem(root, "Crosses", new Vector3(0f, 0.95f * s, 0f), m.plus, ParticleSystemRenderMode.Billboard);
            var main = ps.main;
            main.duration = 0.3f;
            main.startDelay = 0.12f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.17f * s, 0.24f * s);
            BurstSpread(ps, p.crosses, Mathf.Min(p.crosses, 3), 0.08f);
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.55f * s;
            shape.radiusThickness = 0f;
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.45f * s, 0.85f * s);
            main.startSpeed = 0f;
            SizeCurve(ps, Curve(0f, 0f, 0.12f, 1.2f, 0.25f, 1f, 1f, 0.6f));
            ColorFade(ps, Pale, Mint, Mint, 0.02f, 0.9f, 0.6f);
        }

        // --- 頭上で弾ける ---
        {
            ParticleSystem ps = NewSystem(root, "Crown", new Vector3(0f, 1.95f * s, 0f), m.sparkle, ParticleSystemRenderMode.Billboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startDelay = p.crownDelay;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f * s, 0.2f * s);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f * s, 1.9f * s);
            main.gravityModifier = -0.08f;
            Burst(ps, 0f, Mathf.RoundToInt(12 * p.count));
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.12f * s;
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 0f;
            limit.dampen = 0.08f;
            SizeCurve(ps, Curve(0f, 1f, 1f, 0f));
            ColorFade(ps, Color.white, Pale, Mint, 0.01f, 1f, 0.4f);
        }

        {
            ParticleSystem ps = NewSystem(root, "CrownFlash", new Vector3(0f, 1.9f * s, 0f), m.sparkle, ParticleSystemRenderMode.Billboard);
            var main = ps.main;
            main.duration = 0.1f;
            main.startDelay = p.crownDelay;
            main.startLifetime = 0.24f;
            main.startSize = 1.1f * s;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 0.25f);
            Burst(ps, 0f, 1);
            SizeCurve(ps, Curve(0f, 0.3f, 0.25f, 1f, 1f, 0.5f));
            ColorFade(ps, Color.white, Pale, Mint, 0.05f, 0.85f, 0.5f);
        }

        // --- 点光源 ---
        {
            var go = new GameObject("Light");
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3(0f, 0.9f * s, 0f);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Mint;
            light.range = 3.5f * s;
            light.intensity = 0f;
            light.shadows = LightShadows.None;
            var comp = go.AddComponent<HealVfxLight>();
            var so = new SerializedObject(comp);
            so.FindProperty("peakIntensity").floatValue = p.lightPeak;
            so.FindProperty("attackSeconds").floatValue = 0.08f;
            so.FindProperty("releaseSeconds").floatValue = 0.55f + 0.25f * s;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        string path = PrefabDir + "/" + p.name + ".prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }

    // =====================================================================
    // ParticleSystem ヘルパー
    // =====================================================================

    static ParticleSystem NewSystem(GameObject root, string name, Vector3 localPos, Material mat, ParticleSystemRenderMode mode)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = localPos;

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = true;
        main.startSpeed = 0f;
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = 200;
        main.stopAction = ParticleSystemStopAction.None;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        var shape = ps.shape;
        shape.enabled = false;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = mode;
        r.maxParticleSize = 5f;
        r.minParticleSize = 0f;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.alignment = ParticleSystemRenderSpace.View;
        return ps;
    }

    static void Burst(ParticleSystem ps, float time, int count)
    {
        var emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(time, (short)Mathf.Max(1, count)) });
    }

    /// <summary>count 個を cycles 回に分けて interval 秒おきに出す（一斉に出るより「湧く」感じになる）。</summary>
    static void BurstSpread(ParticleSystem ps, int count, int cycles, float interval)
    {
        cycles = Mathf.Max(1, cycles);
        int per = Mathf.Max(1, Mathf.RoundToInt(count / (float)cycles));
        var emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)per, (short)per, cycles, interval) });
    }

    /// <summary>床に寝かせた円（XZ 面）から出す。</summary>
    static void FlatCircle(ParticleSystem ps, float radius, float thickness)
    {
        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;
        shape.radiusThickness = thickness;
        shape.rotation = new Vector3(90f, 0f, 0f);
    }

    static void SizeCurve(ParticleSystem ps, AnimationCurve curve)
    {
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    /// <summary>色は start → mid → end、アルファは 0 → peak（fadeIn の位置）→ holdUntil から 0 へ。</summary>
    static void ColorFade(ParticleSystem ps, Color start, Color mid, Color end, float fadeIn, float peak, float holdUntil)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(mid, 0.35f), new GradientColorKey(end, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(peak, Mathf.Clamp(fadeIn, 0.001f, 0.9f)),
                new GradientAlphaKey(peak * 0.85f, Mathf.Clamp(holdUntil, fadeIn + 0.01f, 0.98f)),
                new GradientAlphaKey(0f, 1f),
            });
        col.color = new ParticleSystem.MinMaxGradient(g);
    }

    static AnimationCurve Curve(params float[] timeValue)
    {
        var keys = new Keyframe[timeValue.Length / 2];
        for (int i = 0; i < keys.Length; i++)
            keys[i] = new Keyframe(timeValue[i * 2], timeValue[i * 2 + 1]);

        var curve = new AnimationCurve(keys);
        for (int i = 0; i < keys.Length; i++)
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
        for (int i = 0; i < keys.Length; i++)
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
        return curve;
    }

    // =====================================================================
    // マテリアル・テクスチャ
    // =====================================================================

    /// <summary>intensity: _BaseColor の倍率。加算なので 1 超えで明るくなる（ブルームにも乗る）。</summary>
    static Material MakeMaterial(string name, Texture2D tex, float intensity)
    {
        string path = MatDir + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(AdditiveTemplate);
            mat = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }

        mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", new Color(intensity, intensity, intensity, 1f));
        EditorUtility.SetDirty(mat);
        return mat;
    }

    delegate float Shape(float u, float v, float aspect);

    static Texture2D MakeTexture(string name, int w, int h, Shape shape)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var pixels = new Color32[w * h];
        float aspect = (float)h / w;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w * 2f - 1f;
                float v = (y + 0.5f) / h * 2f - 1f;
                float a = Mathf.Clamp01(shape(u, v, aspect));
                pixels[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();

        string path = TexDir + "/" + name + ".png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>HLSL の smoothstep(edge0, edge1, x)。Mathf.SmoothStep は「from→to の補間」で意味が違うので使わない。</summary>
    static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    static float EdgeFade(float r) => 1f - Smooth(0.85f, 1f, r);

    static float SoftDot(float u, float v, float aspect)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        float core = Mathf.Exp(-(r * r) / (2f * 0.12f * 0.12f));
        float halo = Mathf.Exp(-(r * r) / (2f * 0.38f * 0.38f)) * 0.55f;
        return (core * 0.6f + halo) * EdgeFade(r);
    }

    static float StreakDot(float u, float v, float aspect)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        float core = Mathf.Exp(-(r * r) / (2f * 0.16f * 0.16f));
        float halo = Mathf.Exp(-(r * r) / (2f * 0.4f * 0.4f)) * 0.35f;
        return (core + halo) * EdgeFade(r);
    }

    static float Sparkle(float u, float v, float aspect)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        float au = Mathf.Abs(u), av = Mathf.Abs(v);
        float core = Mathf.Exp(-(r * r) / 0.006f);
        float rays = Mathf.Exp(-au / 0.035f) * Mathf.Pow(Mathf.Max(0f, 1f - av), 2.2f)
                   + Mathf.Exp(-av / 0.035f) * Mathf.Pow(Mathf.Max(0f, 1f - au), 2.2f);
        float du = Mathf.Abs(u + v) * 0.7071f, dv = Mathf.Abs(u - v) * 0.7071f;
        float diag = (Mathf.Exp(-du / 0.03f) * Mathf.Pow(Mathf.Max(0f, 1f - dv * 1.8f), 2f)
                    + Mathf.Exp(-dv / 0.03f) * Mathf.Pow(Mathf.Max(0f, 1f - du * 1.8f), 2f)) * 0.35f;
        float halo = Mathf.Exp(-(r * r) / 0.06f) * 0.45f;
        return (core + rays * 0.9f + diag + halo) * EdgeFade(r);
    }

    static float Ring(float u, float v, float aspect)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        float d = r - 0.8f;
        float ring = Mathf.Exp(-(d * d) / (2f * 0.035f * 0.035f));
        float glow = Mathf.Exp(-(d * d) / (2f * 0.09f * 0.09f)) * 0.35f;
        float inner = r < 0.8f ? Mathf.Pow(r / 0.8f, 4f) * 0.18f : 0f;
        return (ring + glow + inner) * EdgeFade(r);
    }

    static float Beam(float u, float v, float aspect)
    {
        float t = (v + 1f) * 0.5f; // 0 = 下, 1 = 上
        // 光の筒を横から見た形。体に隠れる中央は薄く、縁（|u|≈0.6）を明るく。
        float au = Mathf.Abs(u);
        float core = Mathf.Exp(-((au - 0.6f) * (au - 0.6f)) / (2f * 0.13f * 0.13f)) * 0.8f;
        float body = Mathf.Exp(-(u * u) / (2f * 0.45f * 0.45f)) * 0.3f;
        float vertical = Smooth(0f, 0.1f, t) * Mathf.Pow(1f - t, 1.4f);
        return (core + body) * vertical * (1f - Smooth(0.85f, 1f, Mathf.Abs(u)));
    }

    static float Plus(float u, float v, float aspect)
    {
        const float armHalfWidth = 0.17f;
        const float armHalfLength = 0.6f;
        float dH = BoxDistance(u, v, armHalfLength, armHalfWidth);
        float dV = BoxDistance(u, v, armHalfWidth, armHalfLength);
        float d = Mathf.Min(dH, dV) - 0.06f; // 角を丸める
        float fill = 1f - Smooth(-0.02f, 0.02f, d);
        float glow = Mathf.Exp(-Mathf.Max(0f, d) / 0.05f) * 0.35f;
        float r = Mathf.Sqrt(u * u + v * v);
        return Mathf.Max(fill, glow) * EdgeFade(r);
    }

    static float BoxDistance(float u, float v, float hx, float hy)
    {
        float dx = Mathf.Abs(u) - hx;
        float dy = Mathf.Abs(v) - hy;
        float outside = new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude;
        float inside = Mathf.Min(Mathf.Max(dx, dy), 0f);
        return outside + inside;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;

        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
