using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔力暴走（<see cref="PlayerMana.IsOverflowing"/>）の「体」の演出（2026-10-25）。
/// HUD（ManaHud）は数字・画面の縁・音を担当し、こちらは体そのものを担当する。
///
///   ・体の継ぎ目（首・胸・手首・腰・脛）から魔力の光（空色）が立ちのぼる
///   ・心拍ごとに血（この世界の血＝ネオンピンク）が噴き出し、床に落ちて血痕になる
///   ・体の輪郭が魔力色に光り、心拍で脈打つ
///   ・時間が経つほど、超過が大きいほど激しくなる（どんどん溢れる）
///   ・入った瞬間は一度大きく爆ぜる
///
/// 粒は全部こちらで Emit する（EmitParams）。ParticleSystem の Shape を使わないのは、
/// 出どころが骨（動く）で、しかも 10 か所以上あるため。
/// 演出中（鍵のカメラ・会話・初めて魔法を覚える演出）と死亡中は出さない。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerManaOverflowVfx : MonoBehaviour
{
    [Header("素材")]
    [Tooltip("魔力の光の粒（加算）。空なら M_DrainMote 相当を探す")]
    [SerializeField] Material wispMaterial;
    [Tooltip("血の粒（Lit・ネオンピンク）")]
    [SerializeField] Material bloodMaterial;

    [Header("色")]
    [SerializeField] Color manaColor = new Color(0.35f, 0.80f, 1f, 1f);
    [SerializeField] Color manaCoreColor = new Color(0.88f, 0.97f, 1f, 1f);
    [SerializeField] Color bloodColor = new Color(1f, 0f, 0.8486862f, 1f);

    [Header("強さ")]
    [Tooltip("入ってからこの秒数で最大になる（どんどん溢れる）")]
    [SerializeField, Min(0.1f)] float rampSeconds = 7f;
    [Tooltip("入った直後の最低の強さ（0..1）")]
    [SerializeField, Range(0f, 1f)] float baseIntensity = 0.35f;
    [Tooltip("超過量（Overflow/Cap、最大 0.5 を 1 とする）をどれだけ強さに足すか")]
    [SerializeField, Range(0f, 1f)] float overflowWeight = 0.45f;
    [Tooltip("抜けたあと消えるまでの秒数")]
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.6f;

    [Header("心拍")]
    [SerializeField, Min(0.1f)] float beatPeriodCalm = 0.95f;
    [SerializeField, Min(0.1f)] float beatPeriodWild = 0.42f;

    [Header("魔力の光（粒）")]
    [Tooltip("立ちのぼる粒の毎秒数（強さ 0 → 1）")]
    [SerializeField, Min(0f)] float wispRateMin = 30f;
    [SerializeField, Min(0f)] float wispRateMax = 150f;
    [Tooltip("心拍ごとに吹き出す筋（圧が抜ける）の本数（強さ 0 → 1）")]
    [SerializeField, Min(0)] int ventPerBeatMin = 3;
    [SerializeField, Min(0)] int ventPerBeatMax = 10;

    [Header("血")]
    [Tooltip("常に滴る血の毎秒数（強さ 0 → 1）")]
    [SerializeField, Min(0f)] float bloodTrickleMin = 5f;
    [SerializeField, Min(0f)] float bloodTrickleMax = 26f;
    [Tooltip("心拍ごとに噴き出す血の粒数（強さ 0 → 1）")]
    [SerializeField, Min(0)] int bloodPerBeatMin = 8;
    [SerializeField, Min(0)] int bloodPerBeatMax = 26;
    [Tooltip("心拍ごとに足元へ血痕を置く")]
    [SerializeField] bool floorDecals = true;
    [Tooltip("体に血の染みを増やしていく")]
    [SerializeField] bool bodyStains = true;

    [Header("輪郭の光（DIMAZE/Character の _Rim*）")]
    [SerializeField, Min(0f)] float rimIntensityMin = 1.1f;
    [SerializeField, Min(0f)] float rimIntensityMax = 2.3f;
    [SerializeField, Range(0f, 1f)] float rimWidthMin = 0.42f;
    [SerializeField, Range(0f, 1f)] float rimWidthMax = 0.6f;
    [Tooltip("入った瞬間に足すリムの強さ")]
    [SerializeField, Min(0f)] float onsetRimFlash = 2.6f;

    [Header("足元の輪")]
    [Tooltip("入った瞬間と心拍に合わせて足元に魔力の輪を出す")]
    [SerializeField] bool groundPulse = true;

    [Header("光源")]
    [SerializeField] bool useLight = true;
    [SerializeField, Min(0f)] float lightIntensityMax = 3.2f;
    [SerializeField, Min(0f)] float lightRange = 4f;

    [Header("入った瞬間")]
    [SerializeField, Min(0)] int onsetBloodCount = 70;
    [SerializeField, Min(0)] int onsetWispCount = 70;
    [SerializeField, Min(0)] int onsetVentCount = 30;
    [SerializeField, Min(0)] int onsetFloorDecals = 5;

    // ------------------------------------------------------------------ 出どころ

    struct Source
    {
        public Transform bone;
        public Transform toward;     // 補間先（手首＝forearm→hand の 0.75 など）
        public float towardT;
        public float forward;        // キャラ正面方向のずらし（m）
        public float up;             // 上方向のずらし（m）
        public float weight;         // 出る量の比率
        public bool axial;           // 体の軸上（首・胸・腰・頭）: 外向きが決まらないので正面を使う
        public bool top;             // 上半身（心拍の噴き出しはここから）
        public bool back;            // 背中側（外向き＝後ろ）
    }

    readonly List<Source> _sources = new List<Source>();
    float _totalWeight;
    float _topWeight;
    Transform _hips, _head;

    // ------------------------------------------------------------------ 実体

    ParticleSystem _wisps, _vents, _blood;
    Light _light;
    Transform _lightAnchor;
    Health _health;

    readonly List<SkinnedMeshRenderer> _bodyRenderers = new List<SkinnedMeshRenderer>();
    readonly List<RimDefaults> _rimDefaults = new List<RimDefaults>();
    MaterialPropertyBlock _mpb;
    bool _rimApplied;

    struct RimDefaults
    {
        public Color color;
        public float intensity, width, softness, pulseAmount, pulseSpeed;
    }

    static readonly int RimColorId = Shader.PropertyToID("_RimColor");
    static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
    static readonly int RimWidthId = Shader.PropertyToID("_RimWidth");
    static readonly int RimSoftnessId = Shader.PropertyToID("_RimSoftness");
    static readonly int RimPulseAmountId = Shader.PropertyToID("_RimPulseAmount");
    static readonly int RimPulseSpeedId = Shader.PropertyToID("_RimPulseSpeed");

    // ------------------------------------------------------------------ 状態

    bool _wasOver;
    float _onsetAt = -99f;
    float _intensity;        // 0..1（なめらか）
    float _onsetFlash;       // 入った瞬間 1 → 0
    float _beatT;            // 心拍の位相 0..1
    float _beatPulse;        // 心拍の直後 1 → 0
    int _beatCount;
    float _lightPulse;
    float _wispAccum, _bloodAccum;
    float _sinceOnsetScaled;

    /// <summary>今この瞬間の強さ（0..1）。他の演出が合わせるのに使える。</summary>
    public float Intensity => _intensity;

    // ------------------------------------------------------------------ 生成

    void Awake()
    {
        _mpb = new MaterialPropertyBlock();
        _health = GetComponent<Health>();
        ResolveSources();
        CacheBodyRenderers();
        BuildSystems();
    }

    void OnEnable()
    {
        // 途中から有効になったとき（シーン切替など）に「入った瞬間」を誤爆させない
        _wasOver = PlayerMana.IsOverflowing;
        if (_wasOver)
            _onsetAt = Time.time;
    }

    void OnDisable()
    {
        _intensity = 0f;
        _onsetFlash = 0f;
        if (_rimApplied)
            RestoreRim();
        if (_light != null)
            _light.enabled = false;
    }

    void ResolveSources()
    {
        _sources.Clear();
        _hips = FindBone("hips");
        _head = FindBone("head");
        Transform neck = FindBone("neck");
        Transform chest = FindBone("chest");
        Transform handL = FindBone("hand.L"), handR = FindBone("hand.R");
        Transform footL = FindBone("foot.L"), footR = FindBone("foot.R");

        // 口・目（頭の少し前）
        Add(_head, null, 0f, 0.10f, 0.05f, 1.0f, axial: true, top: true);
        // 喉
        Add(neck, null, 0f, 0.07f, 0.04f, 1.3f, axial: true, top: true);
        // 心臓
        Add(chest, null, 0f, 0.11f, 0.04f, 1.2f, axial: true, top: true);
        // 肩
        Add(FindBone("upper_arm.L"), null, 0f, 0f, 0.02f, 0.45f, axial: false, top: true);
        Add(FindBone("upper_arm.R"), null, 0f, 0f, 0.02f, 0.45f, axial: false, top: true);
        // 手首
        Add(FindBone("forearm.L"), handL, 0.75f, 0f, 0f, 0.8f, axial: false, top: false);
        Add(FindBone("forearm.R"), handR, 0.75f, 0f, 0f, 0.8f, axial: false, top: false);
        // 背中（後ろカメラでも噴き出しが見えるように。本編のカメラは背中側にある）
        Add(FindBone("spine"), chest, 0.5f, -0.11f, 0.02f, 0.9f, axial: true, top: true, back: true);
        // 腰
        Add(_hips, null, 0f, 0.09f, 0f, 0.7f, axial: true, top: false);
        // 脛
        Add(FindBone("shin.L"), footL, 0.3f, 0f, 0f, 0.4f, axial: false, top: false);
        Add(FindBone("shin.R"), footR, 0.3f, 0f, 0f, 0.4f, axial: false, top: false);

        if (_sources.Count == 0)
        {
            // 骨が見つからない（別モデル）: 体の中心ひとつで代用
            _sources.Add(new Source { bone = transform, up = 1.2f, weight = 1f, axial = true, top = true });
        }

        _totalWeight = 0f;
        _topWeight = 0f;
        for (int i = 0; i < _sources.Count; i++)
        {
            _totalWeight += _sources[i].weight;
            if (_sources[i].top)
                _topWeight += _sources[i].weight;
        }
    }

    void Add(Transform bone, Transform toward, float towardT, float forward, float up, float weight, bool axial, bool top, bool back = false)
    {
        if (bone == null)
            return;
        _sources.Add(new Source
        {
            bone = bone, toward = toward, towardT = towardT,
            forward = forward, up = up, weight = weight, axial = axial, top = top, back = back,
        });
    }

    Transform FindBone(string exactName)
    {
        Transform[] all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == exactName)
                return all[i];
        }
        return null;
    }

    void CacheBodyRenderers()
    {
        _bodyRenderers.Clear();
        _rimDefaults.Clear();
        SkinnedMeshRenderer[] smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < smrs.Length; i++)
        {
            Material m = smrs[i].sharedMaterial;
            if (m == null || !m.HasProperty(RimIntensityId) || !m.HasProperty(RimColorId))
                continue;
            _bodyRenderers.Add(smrs[i]);
            _rimDefaults.Add(new RimDefaults
            {
                color = m.GetColor(RimColorId),
                intensity = m.GetFloat(RimIntensityId),
                width = m.HasProperty(RimWidthId) ? m.GetFloat(RimWidthId) : 0.38f,
                softness = m.HasProperty(RimSoftnessId) ? m.GetFloat(RimSoftnessId) : 0.05f,
                pulseAmount = m.HasProperty(RimPulseAmountId) ? m.GetFloat(RimPulseAmountId) : 0f,
                pulseSpeed = m.HasProperty(RimPulseSpeedId) ? m.GetFloat(RimPulseSpeedId) : 1.1f,
            });
        }
    }

    void BuildSystems()
    {
        if (wispMaterial == null)
            wispMaterial = FindFallbackMaterial("M_DrainMote");

        _wisps = MakeSystem("ManaOverflow_Wisps", wispMaterial, stretched: false, gravity: -0.12f, maxParticles: 900);
        {
            var col = _wisps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(0f, 1f, 0.12f, 1f, 0.55f, 0.6f, 1f, 0f));
            var size = _wisps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.15f)));
            var noise = _wisps.noise;
            noise.enabled = true;
            noise.strength = 0.42f;
            noise.frequency = 1.3f;
            noise.scrollSpeed = 0.7f;
            noise.damping = true;
            noise.octaveCount = 1;
            var drag = _wisps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 0.9f;
        }

        _vents = MakeSystem("ManaOverflow_Vents", wispMaterial, stretched: true, gravity: 0f, maxParticles: 240);
        {
            var col = _vents.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(0f, 1f, 0.2f, 1f, 1f, 0f, 1f, 0f));
            var drag = _vents.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 2.2f;
            var r = _vents.GetComponent<ParticleSystemRenderer>();
            r.velocityScale = 0.035f;
            r.lengthScale = 1.0f;
        }

        if (bloodMaterial == null)
            bloodMaterial = FindFallbackMaterial("M_BloodParticle_NeonPink");

        _blood = MakeSystem("ManaOverflow_Blood", bloodMaterial, stretched: true, gravity: 1.9f, maxParticles: 700);
        {
            var col = _blood.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(0f, 1f, 0.05f, 1f, 0.85f, 1f, 1f, 0.6f));
            var r = _blood.GetComponent<ParticleSystemRenderer>();
            r.velocityScale = 0.02f;
            r.lengthScale = 1.1f;
            var collision = _blood.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Medium;
            collision.collidesWith = ~0;
            collision.enableDynamicColliders = false;
            collision.sendCollisionMessages = true;
            collision.lifetimeLoss = 1f;
            collision.bounce = 0.05f;
            collision.dampen = 0.6f;
            collision.radiusScale = 0.5f;
            var paint = _blood.gameObject.AddComponent<BloodParticleCollision>();
            paint.Configure(0.85f, 0.22f, 0.5f, 1f, BloodSplatManager.DecalStyle.Hit,
                new BloodVfxProfile(1f, 1f, 1f, 1f, true, bloodColor));
        }

        if (useLight)
        {
            var go = new GameObject("ManaOverflow_Light");
            go.transform.SetParent(transform, false);
            _light = go.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.range = lightRange;
            _light.intensity = 0f;
            _light.color = manaColor;
            _light.shadows = LightShadows.None;
            _light.enabled = false;
            _lightAnchor = FindBone("chest") ?? transform;
        }
    }

    ParticleSystem MakeSystem(string name, Material material, bool stretched, float gravity, int maxParticles)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.duration = 1f;
        main.playOnAwake = false;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.gravityModifier = gravity;
        main.startLifetime = 1f;
        main.startSpeed = 0f;
        main.startSize = 0.05f;
        main.startColor = Color.white;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.ringBufferMode = ParticleSystemRingBufferMode.Disabled;

        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = stretched ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.alignment = ParticleSystemRenderSpace.View;
        r.sortMode = ParticleSystemSortMode.None;
        r.minParticleSize = 0f;
        r.maxParticleSize = 0.5f;

        ps.Play(false);
        return ps;
    }

    static Gradient Fade(float t0, float a0, float t1, float a1, float t2, float a2, float t3, float a3)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(a0, t0), new GradientAlphaKey(a1, t1),
                new GradientAlphaKey(a2, t2), new GradientAlphaKey(a3, t3),
            });
        return g;
    }

    static Material FindFallbackMaterial(string name)
    {
#if UNITY_EDITOR
        string[] guids = UnityEditor.AssetDatabase.FindAssets(name + " t:Material");
        for (int i = 0; i < guids.Length; i++)
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
            var m = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null && m.name == name)
                return m;
        }
#endif
        return null;
    }

    // ------------------------------------------------------------------ 毎フレーム

    static bool IsBlocked()
    {
        return PlayerInputModeState.IsCinematicBlockActive
            || KeyRevealShot.IsPlaying
            || FirstSpellLearnCinematic.IsPlaying
            || DungeonWakeUpSequence.IsPlaying;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        bool over = PlayerMana.IsOverflowing;
        bool blocked = IsBlocked() || (_health != null && _health.IsDead);

        if (over && !_wasOver)
        {
            _onsetAt = Time.time;
            _sinceOnsetScaled = 0f;
            _beatT = 0.6f;          // 最初の心拍を早めに
            _beatCount = 0;
            if (!blocked)
                Onset();
        }
        _wasOver = over;

        float target = 0f;
        if (over && !blocked)
        {
            _sinceOnsetScaled += dt;
            float overflow01 = Mathf.Clamp01(PlayerMana.Overflow / Mathf.Max(1f, PlayerMana.Cap) / 0.5f);
            float ramp = Mathf.Clamp01(_sinceOnsetScaled / rampSeconds);
            target = Mathf.Clamp01(baseIntensity + overflowWeight * overflow01 + (1f - baseIntensity) * ramp * ramp);
        }

        if (target > _intensity)
            _intensity = Mathf.MoveTowards(_intensity, target, dt * 2.5f);
        else
            _intensity = Mathf.MoveTowards(_intensity, target, dt / fadeOutSeconds);

        _onsetFlash = Mathf.MoveTowards(_onsetFlash, 0f, dt / 0.7f);
        _lightPulse = Mathf.MoveTowards(_lightPulse, 0f, dt * 3.5f);
        _beatPulse = Mathf.MoveTowards(_beatPulse, 0f, dt * 4.5f);

        if (_intensity <= 0.001f && _onsetFlash <= 0.001f)
        {
            if (_rimApplied)
                RestoreRim();
            if (_light != null && _light.enabled)
                _light.enabled = false;
            return;
        }

        if (_intensity > 0.001f && target > 0f)
        {
            // ---- 心拍 ----
            float period = Mathf.Lerp(beatPeriodCalm, beatPeriodWild, _intensity);
            _beatT += dt / period;
            if (_beatT >= 1f)
            {
                _beatT -= 1f;
                _beatPulse = 1f;
                _lightPulse = Mathf.Max(_lightPulse, 0.8f);
                Beat();
            }

            EmitContinuous(dt);
        }
    }

    void LateUpdate()
    {
        if (_intensity <= 0.001f && _onsetFlash <= 0.001f)
            return;

        ApplyRim();
        ApplyLight();
    }

    // ------------------------------------------------------------------ 粒

    void EmitContinuous(float dt)
    {
        float beatBoost = 1f + 0.7f * _beatPulse;

        _wispAccum += Mathf.Lerp(wispRateMin, wispRateMax, _intensity) * beatBoost * dt;
        int n = Mathf.FloorToInt(_wispAccum);
        _wispAccum -= n;
        for (int i = 0; i < n; i++)
            EmitWisp(PickSource(false), 1f);

        _bloodAccum += Mathf.Lerp(bloodTrickleMin, bloodTrickleMax, _intensity) * beatBoost * dt;
        int b = Mathf.FloorToInt(_bloodAccum);
        _bloodAccum -= b;
        for (int i = 0; i < b; i++)
            EmitBlood(PickSource(false), 0.35f, 0.8f, 0.1f, 0.45f, 1.2f);
    }

    void Beat()
    {
        _beatCount++;

        // 強いときは足元の輪も脈打つ（魔力が床へ抜ける）。2 回に 1 回、控えめに。
        if (groundPulse && _intensity >= 0.5f && (_beatCount % 2 == 0))
        {
            SkillGroundRing.Settings ring = SkillGroundRing.Default;
            ring.Color = manaColor;
            ring.Count = 1;
            ring.MaxRadiusMeters = Mathf.Lerp(1.1f, 1.7f, _intensity);
            ring.SecondsUnscaled = 0.42f;
            ring.Thickness = 0.08f;
            ring.Softness = 0.14f;
            ring.CoreGain = 1.1f;
            ring.HoldRatio = 0.2f;
            SkillGroundRing.Play(this, transform.position, ring);
        }

        int vents = Mathf.RoundToInt(Mathf.Lerp(ventPerBeatMin, ventPerBeatMax, _intensity));
        for (int i = 0; i < vents; i++)
            EmitVent(PickSource(false), 1f);

        int blood = Mathf.RoundToInt(Mathf.Lerp(bloodPerBeatMin, bloodPerBeatMax, _intensity));
        for (int i = 0; i < blood; i++)
            EmitBlood(PickSource(true), 1.3f, 3.0f, 0.5f, 1.5f, 1.4f);

        int burstWisps = Mathf.RoundToInt(Mathf.Lerp(4f, 16f, _intensity));
        for (int i = 0; i < burstWisps; i++)
            EmitWisp(PickSource(false), 1.6f);

        if (floorDecals)
            PlaceFloorDecal(Random.Range(0.15f, 0.45f + 0.3f * _intensity), Mathf.Lerp(0.28f, 0.55f, _intensity) * Random.Range(0.8f, 1.2f));

        if (bodyStains && (_beatCount % 2 == 0 || _intensity > 0.7f))
            PlaceBodyStain(PickSource(true));
    }

    void Onset()
    {
        _onsetFlash = 1f;
        _lightPulse = 1.6f;
        _beatPulse = 1f;

        // 魔力が体から弾けて床へ広がる輪（2 重）
        if (groundPulse)
        {
            SkillGroundRing.Settings ring = SkillGroundRing.Default;
            ring.Color = Color.Lerp(manaColor, manaCoreColor, 0.35f);
            ring.Count = 2;
            ring.MaxRadiusMeters = 2.8f;
            ring.SecondsUnscaled = 0.62f;
            ring.DelaySecondsUnscaled = 0.1f;
            ring.CoreGain = 1.8f;
            SkillGroundRing.Play(this, transform.position, ring);
        }

        for (int i = 0; i < onsetBloodCount; i++)
            EmitBlood(PickSource(false), 2.2f, 4.6f, 0.8f, 2.4f, 1.5f);
        for (int i = 0; i < onsetWispCount; i++)
            EmitWisp(PickSource(false), 2.6f);
        for (int i = 0; i < onsetVentCount; i++)
            EmitVent(PickSource(false), 1.8f);

        if (floorDecals)
        {
            for (int i = 0; i < onsetFloorDecals; i++)
                PlaceFloorDecal(Random.Range(0.2f, 0.8f), Random.Range(0.4f, 0.8f));
        }
        if (bodyStains)
        {
            PlaceBodyStain(PickSource(true));
            PlaceBodyStain(PickSource(false));
        }
    }

    Source PickSource(bool topOnly)
    {
        float total = topOnly ? _topWeight : _totalWeight;
        if (total <= 0f || _sources.Count == 0)
            return _sources.Count > 0 ? _sources[0] : default;

        float r = Random.value * total;
        for (int i = 0; i < _sources.Count; i++)
        {
            if (topOnly && !_sources[i].top)
                continue;
            r -= _sources[i].weight;
            if (r <= 0f)
                return _sources[i];
        }
        return _sources[_sources.Count - 1];
    }

    void SourcePoint(in Source s, out Vector3 pos, out Vector3 outward)
    {
        if (s.bone == null)
        {
            pos = transform.position + Vector3.up * 1.2f;
            outward = transform.forward;
            return;
        }

        pos = s.bone.position;
        if (s.toward != null)
            pos = Vector3.Lerp(pos, s.toward.position, s.towardT);
        pos += transform.forward * s.forward + Vector3.up * s.up;

        if (s.axial || _hips == null || _head == null)
        {
            // 軸上の出どころは正面（背中なら後ろ）。正面一択だと後ろカメラから見えないので、横へも散らす。
            Vector3 face = s.back ? -transform.forward : transform.forward;
            outward = (face + transform.right * Random.Range(-0.9f, 0.9f)).normalized;
            return;
        }

        // 体の軸（腰→頭）から外へ
        Vector3 a = _hips.position;
        Vector3 axis = _head.position - a;
        Vector3 closest = axis.sqrMagnitude > 1e-4f ? a + Vector3.Project(pos - a, axis) : a;
        Vector3 o = pos - closest;
        o.y *= 0.3f;
        outward = o.sqrMagnitude > 1e-4f ? o.normalized : transform.forward;
    }

    void EmitWisp(Source s, float energy)
    {
        if (_wisps == null)
            return;
        SourcePoint(s, out Vector3 pos, out Vector3 outward);

        var ep = new ParticleSystem.EmitParams();
        ep.applyShapeToPosition = false;
        ep.position = pos + Random.insideUnitSphere * 0.06f;
        ep.velocity = outward * Random.Range(0.12f, 0.5f) * energy
            + Vector3.up * Random.Range(0.3f, 0.85f) * Mathf.Lerp(1f, 1.5f, _intensity)
            + Random.insideUnitSphere * (0.2f * energy);
        ep.startSize = Random.Range(0.05f, 0.13f) * (1f + 0.45f * _intensity) * Mathf.Lerp(1f, 1.35f, Mathf.Clamp01(energy - 1f));
        ep.startLifetime = Random.Range(0.7f, 1.5f);
        ep.startColor = ScaleRgb(Color.Lerp(manaColor, manaCoreColor, Random.Range(0f, 0.7f)), 1f);
        ep.rotation = Random.Range(0f, 360f);
        _wisps.Emit(ep, 1);
    }

    void EmitVent(Source s, float energy)
    {
        if (_vents == null)
            return;
        SourcePoint(s, out Vector3 pos, out Vector3 outward);

        Vector3 dir = (outward + Vector3.up * Random.Range(0.1f, 0.6f) + Random.insideUnitSphere * 0.35f).normalized;
        var ep = new ParticleSystem.EmitParams();
        ep.applyShapeToPosition = false;
        ep.position = pos + Random.insideUnitSphere * 0.03f;
        ep.velocity = dir * Random.Range(2.6f, 4.8f) * energy;
        ep.startSize = Random.Range(0.035f, 0.065f);
        ep.startLifetime = Random.Range(0.18f, 0.32f);
        ep.startColor = ScaleRgb(Color.Lerp(manaCoreColor, Color.white, 0.5f), 1f);
        _vents.Emit(ep, 1);
    }

    void EmitBlood(Source s, float speedMin, float speedMax, float upMin, float upMax, float sizeMul)
    {
        if (_blood == null)
            return;
        SourcePoint(s, out Vector3 pos, out Vector3 outward);

        Vector3 dir = (outward + Random.insideUnitSphere * 0.45f).normalized;
        var ep = new ParticleSystem.EmitParams();
        ep.applyShapeToPosition = false;
        ep.position = pos + Random.insideUnitSphere * 0.04f;
        ep.velocity = dir * Random.Range(speedMin, speedMax) + Vector3.up * Random.Range(upMin, upMax);
        ep.startSize = Random.Range(0.02f, 0.055f) * sizeMul;
        ep.startLifetime = Random.Range(0.6f, 1.2f);
        ep.startColor = Color.Lerp(bloodColor, new Color(1f, 0.35f, 0.9f, 1f), Random.Range(0f, 0.35f));
        _blood.Emit(ep, 1);
    }

    static Color ScaleRgb(Color c, float k)
    {
        return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);
    }

    // ------------------------------------------------------------------ 血痕

    void PlaceFloorDecal(float radius, float scale)
    {
        BloodSplatManager manager = BloodSplatManager.Instance;
        if (manager == null || !manager.CanPlaceDecals)
            return;

        Vector2 d = Random.insideUnitCircle.normalized * radius;
        Vector3 origin = transform.position + new Vector3(d.x, 0.6f, d.y);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.root == transform.root)
                return;
            manager.AddBlood(hit.point, hit.normal, scale, BloodSplatManager.DecalStyle.Hit, bloodColor);
        }
    }

    void PlaceBodyStain(Source s)
    {
        BloodSplatManager manager = BloodSplatManager.Instance;
        if (manager == null || !manager.CanPlaceDecals)
            return;
        if (!PlayerBloodStainController.TryGet(out PlayerBloodStainController controller) || controller.StainAnchor == null)
            return;

        SourcePoint(s, out Vector3 pos, out Vector3 outward);
        manager.AddPlayerStain(controller.StainAnchor, pos, outward, Random.Range(0.18f, 0.34f),
            BloodSplatManager.DecalStyle.Hit, bloodColor);
    }

    // ------------------------------------------------------------------ 輪郭・光

    void ApplyRim()
    {
        if (_bodyRenderers.Count == 0)
            return;

        float beat = _beatPulse * _beatPulse;
        float intensity = Mathf.Lerp(rimIntensityMin, rimIntensityMax, _intensity) * (0.75f + 0.65f * beat)
            + onsetRimFlash * _onsetFlash * _onsetFlash;
        float width = Mathf.Lerp(rimWidthMin, rimWidthMax, _intensity) + 0.12f * _onsetFlash;
        // 心拍の瞬間だけ血の色へ寄る。普段は魔力の空色。
        Color rim = Color.Lerp(manaColor, bloodColor, 0.55f * beat);
        rim = Color.Lerp(rim, manaCoreColor, 0.6f * _onsetFlash);
        // 抜けていく最中は元の見た目へ戻す
        float blend = Mathf.Clamp01(Mathf.Max(_intensity * 3f, _onsetFlash));

        for (int i = 0; i < _bodyRenderers.Count; i++)
        {
            SkinnedMeshRenderer r = _bodyRenderers[i];
            if (r == null)
                continue;
            RimDefaults d = _rimDefaults[i];
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(RimColorId, Color.Lerp(d.color, rim, blend));
            _mpb.SetFloat(RimIntensityId, Mathf.Lerp(d.intensity, intensity, blend));
            _mpb.SetFloat(RimWidthId, Mathf.Lerp(d.width, width, blend));
            _mpb.SetFloat(RimSoftnessId, Mathf.Lerp(d.softness, 0.12f, blend));
            _mpb.SetFloat(RimPulseAmountId, Mathf.Lerp(d.pulseAmount, 0f, blend));
            r.SetPropertyBlock(_mpb);
        }
        _rimApplied = true;
    }

    void RestoreRim()
    {
        for (int i = 0; i < _bodyRenderers.Count; i++)
        {
            SkinnedMeshRenderer r = _bodyRenderers[i];
            if (r == null)
                continue;
            RimDefaults d = _rimDefaults[i];
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(RimColorId, d.color);
            _mpb.SetFloat(RimIntensityId, d.intensity);
            _mpb.SetFloat(RimWidthId, d.width);
            _mpb.SetFloat(RimSoftnessId, d.softness);
            _mpb.SetFloat(RimPulseAmountId, d.pulseAmount);
            r.SetPropertyBlock(_mpb);
        }
        _rimApplied = false;
    }

    void ApplyLight()
    {
        if (_light == null)
            return;

        float beat = _beatPulse * _beatPulse;
        float k = _intensity * (0.35f + 0.65f * beat) + _onsetFlash * 1.2f + _lightPulse * 0.4f;
        float intensity = lightIntensityMax * Mathf.Clamp(k, 0f, 1.6f);
        _light.enabled = intensity > 0.01f;
        _light.intensity = intensity;
        _light.range = lightRange * (1f + 0.5f * _onsetFlash);
        _light.color = Color.Lerp(manaColor, bloodColor, 0.5f * beat);
        if (_lightAnchor != null)
            _light.transform.position = _lightAnchor.position + transform.forward * 0.25f;
    }
}
