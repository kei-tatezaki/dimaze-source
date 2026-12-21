using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 刀の見た目と動き。装備プレハブ（Katana.prefab）のルートに付ける。
///
/// ■ レア度で変わるもの（2026-10-06 自分「レア度は機能で分ける。最上級のレジェンダリーから作る」）
///   名前: 打刀 → 業物 → 名刀 → 大業物 → 妖刀（ItemData.rarityDisplayNames）
///   見た目: 柄・鍔・刃・刃文の光（<see cref="looks"/>）。レジェンダリー（妖刀）は黒い刃に紫の刃文、刀身から妖気
///   機能: 飛ぶ斬撃・魔断・納刀の構え。<b>いまはレジェンダリーだけ全部</b>。下のレア度はあとで決める
///
/// ■ 動き（妖刀）
///   1・2 段目: ふつうに斬る
///   3 段目（3 クリック目）: すぐ居合い。斬撃が飛ぶ。居合いと斬撃は敵の魔法の弾を斬り消す（魔断）
///   2 段目のあと何も操作しない: 納刀して構える → 居合いを打つ。構えの間に魔法が来たら、すぐ抜いて斬る
///
/// 構えは 3 段目（居合いのクリップ hero_katana_iai）の構えの姿勢（stanceHoldN）でアニメを止めて作る
/// （<see cref="SimpleSwordAttack.SetAttackAnimHoldScale"/> に 0）。両手が左の腰の柄と鞘に掛かった形。
/// </summary>
[DisallowMultipleComponent]
public class KatanaFx : MonoBehaviour, ISlashArcTint, IWeaponComboTimingOverride, IWeaponDashAttackOverride
{
    public const int SubTsuka = 0, SubTsuba = 1, SubHabaki = 2, SubBlade = 3, SubEdge = 4;

    [System.Serializable]
    public class Look
    {
        public string label;
        [Tooltip("柄（巻き）の色。")] public Color tsuka = new Color(0.1f, 0.09f, 0.09f);
        [Tooltip("鍔の色。")] public Color tsuba = new Color(0.35f, 0.35f, 0.37f);
        [Tooltip("刃の色。")] public Color blade = new Color(0.78f, 0.8f, 0.84f);
        [Tooltip("刃文（刃先の帯）の色。")] public Color edge = new Color(0.92f, 0.94f, 0.97f);
        [Tooltip("刃文の光の強さ。0 で光らない。")] public float edgeGlow;
        [Tooltip("刀身に覇気（黒い炎と黒い稲妻）をまとう。")] public bool miasma;
    }

    [Header("見た目（コモン → レジェンダリーの順に 5 つ）")]
    [SerializeField] MeshRenderer bodyRenderer;
    [SerializeField] Look[] looks = CreateDefaultLooks();
    [Tooltip("刀身の根元と切っ先（妖気の出る範囲）。")]
    [SerializeField] Transform bladeBase;
    [SerializeField] Transform bladeTip;

    [Header("覇気（レジェンダリー）: 刀身にまとう黒い炎と黒い稲妻")]
    [Tooltip("炎の芯（黒に近い紫）。")]
    [SerializeField] Color hakiCoreColor = new Color(0.05f, 0.0f, 0.07f, 0.95f);
    [Tooltip("炎の縁の光（加算）。")]
    [SerializeField] Color hakiGlowColor = new Color(0.85f, 0.08f, 0.45f, 0.9f);
    [SerializeField, Min(0f)] float hakiRate = 110f;
    [Tooltip("黒い稲妻が走る間隔（秒）の範囲。")]
    [SerializeField] Vector2 boltInterval = new Vector2(0.04f, 0.16f);
    [Tooltip("黒い稲妻の長さ（m）の範囲。")]
    [SerializeField] Vector2 boltLength = new Vector2(0.18f, 0.45f);
    [SerializeField, Min(0.005f)] float boltWidth = 0.022f;
    [SerializeField] Color boltGlowColor = new Color(1f, 0.15f, 0.45f, 1f);

    [Header("鞘（左の腰）")]
    [Tooltip("オフ: 鞘を出さない・納刀もしない（刀は手に持ったまま構える）。\n"
        + "2026-10-08 自分「鞘は無くして、構えは左手で添えるだけ」。手と鞘の位置合わせが合わなかったため")]
    [SerializeField] bool useSaya = false;
    [Tooltip("ON: 新しい鞘（KatanaSaya）を左腰に差す。2026-10-09 自分「左腰＋自動でよける」。左手は使わない。")]
    [SerializeField] bool useHipSaya = true;
    KatanaSaya hipSaya;
    /// <summary>左腰の鞘（無ければ null）。構え・抜刀・納刀のアニメが使う。</summary>
    public KatanaSaya HipSaya => hipSaya;
    [SerializeField] Mesh sayaMesh;
    [SerializeField] Material sayaMaterial;
    [Tooltip("体から見た鞘の口の位置（m）。x = 右（マイナスで左）、y = 上、z = 前。")]
    [SerializeField] Vector3 sayaMouthOffset = new Vector3(-0.27f, 0.9f, 0.12f);
    [Tooltip("ON: 鞘を腰の骨（hips）に付ける（腰と一緒に動くので、攻撃や走りで体にめり込まない）。\n"
        + "位置と向きは DIMAZE > Animation > Build Katana Iai Clip が書き込む（居合いのクリップの手の位置と必ず合う）。")]
    [SerializeField] bool sayaOnHip;
    [SerializeField] Vector3 sayaHipLocalPosition;
    [SerializeField] Vector3 sayaHipLocalEuler;
    [Tooltip("鞘の傾き（度）。x = 前後の傾き（マイナスで先が後ろ下がり）、y = 外へ開く角度。")]
    [SerializeField] Vector2 sayaAngles = new Vector2(-30f, 22f);

    [Header("機能を持つレア度（この値以上で使える）")]
    [SerializeField] ItemRarity flyingSlashFrom = ItemRarity.Legendary;
    [SerializeField] ItemRarity magicCutFrom = ItemRarity.Legendary;
    [SerializeField] ItemRarity stanceFrom = ItemRarity.Legendary;

    [Header("居合い（3 段目）: タイミング（3 段目ステートの正規化時間）")]
    [Tooltip("3 段目の当たり窓。居合いの横薙ぎが正面を通る所。")]
    [SerializeField] Vector2 finisherHitWindow = new Vector2(0.5f, 0.68f);
    [Tooltip("斬撃が飛び出す時刻。")]
    [SerializeField, Range(0f, 1f)] float slashN = 0.52f;
    [Tooltip("ここから魔法を斬れる（柄に手を掛けたあたり）。")]
    [SerializeField, Range(0f, 1f)] float magicCutFromN = 0.25f;
    [Tooltip("ここまで魔法を斬れる。")]
    [SerializeField, Range(0f, 1f)] float magicCutUntilN = 0.75f;

    [Header("飛ぶ斬撃")]
    [SerializeField] PlayerSwordQiProjectile slashPrefab;
    [Tooltip("斬撃のダメージ（攻撃力 × これ）。")]
    [SerializeField, Min(0f)] float slashDamageMultiplier = 0.8f;
    [SerializeField, Min(1f)] float slashSpeed = 24f;
    [SerializeField, Min(0.05f)] float slashLifetime = 0.55f;
    [SerializeField, Min(0.1f)] float slashScale = 1.25f;
    [Tooltip("斬撃が通った所の魔法の弾を斬る半径（m）。")]
    [SerializeField, Min(0.1f)] float slashCutRadius = 1.3f;
    [SerializeField] Vector3 slashSpawnLocal = new Vector3(0f, 1.05f, 0.8f);
    [SerializeField] Color slashTint = new Color(0.85f, 0.45f, 1f, 1f);

    [Header("魔断（魔法の弾を斬る）")]
    [SerializeField, Min(0.3f)] float cutReach = 3.0f;
    [SerializeField, Range(10f, 180f)] float cutHalfArcDegrees = 80f;
    [SerializeField] float cutCenterHeight = 1.1f;
    [SerializeField, Range(1f, 4f)] float lookaheadFrames = 2f;
    [SerializeField] GameObject cutVfxPrefab;
    [SerializeField, Min(0.1f)] float cutVfxScale = 1.2f;
    [SerializeField] AudioClip[] cutSfxClips = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float cutSfxVolume = 0.9f;

    [Header("納刀の構え（2 段目のあと何もしない）")]
    [Tooltip("2 段目が終わってから、この秒数なにも操作しなければ構える。")]
    [SerializeField, Min(0f)] float stanceDelay = 0f;
    [Tooltip("居合いのクリップのこの時刻で止める（左の腰に手を掛けた姿勢）。")]
    [SerializeField, Range(0f, 1f)] float stanceHoldN = 0.36f;
    [Tooltip("構えている秒数の上限。0 = 動く・攻撃する・攻撃されるまで、ずっと構える。")]
    [SerializeField, Min(0f)] float stanceSeconds = 0f;
    [Tooltip("構えの間、この距離に入ってくる魔法の弾が見えたら、すぐ抜いて斬る（m）。")]
    [SerializeField, Min(0.5f)] float stanceCounterReach = 5.5f;
    [Tooltip("居合いのクリップで、抜き始める時刻（正規化）。3 クリック目から入ったときは、ここまで早回しする。")]
    [SerializeField, Range(0f, 1f)] float drawStartN = 0.4f;
    [Tooltip("3 クリック目から入ったときの、納刀・構えの部分の早回しの倍率。")]
    [SerializeField, Min(1f)] float quickDrawSpeed = 3.5f;
    [Tooltip("止めている間の再生速度。0 = 完全に止める。\n"
        + "0.01 にしていたら、構えている間に少しずつ進み、十数秒で抜刀・残心の動きに入って、手が鞘の柄から離れていった（2026-10-06）。")]
    [SerializeField, Range(0f, 0.2f)] float stanceHoldSpeed = 0f;
    [Tooltip("移動の入力（スティック・WASD）がこれより大きければ構えない＝移動は操作とみなす。")]
    [SerializeField, Range(0f, 1f)] float stanceMoveInputDeadzone = 0.3f;

    [Header("音")]
    [SerializeField] AudioClip sheatheSfx;
    [SerializeField, Range(0f, 2f)] float sheatheSfxVolume = 0.7f;
    [SerializeField] AudioClip[] iaiSfx = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float iaiSfxVolume = 0.9f;
    [Tooltip("手に取ったとき（装備したとき）の抜刀音。")]
    [SerializeField] AudioClip equipSfx;
    [SerializeField, Range(0f, 2f)] float equipSfxVolume = 0.6f;

    [Header("デバッグ")]
    [SerializeField] bool logEvents;

    SimpleSwordAttack owner;
    PlayerProceduralBodyMotion bodyMotion;
    CharacterController cc;
    UnitStats stats;
    ItemRarity rarity = ItemRarity.Common;
    MaterialPropertyBlock mpb;
    ParticleSystem miasmaPs, sparkPs;

    int lastStage = -1;
    float stanceAfterStage2At = -1f;
    bool stanceRequested;
    bool holding;
    float holdStartedAt;
    bool iaiFired;
    bool lastAttackHeld;
    float lastN = -1f;

    readonly List<Transform> liveSlashes = new List<Transform>();
    static readonly List<EnemyRangedProjectile> s_threats = new List<EnemyRangedProjectile>();

    public ItemRarity Rarity => rarity;
    public bool IsInStance => holding;
    public int CutCount { get; private set; }
    public int SlashCount { get; private set; }
    public string LastLog { get; private set; } = "";

    bool HasSlash => rarity >= flyingSlashFrom;
    bool HasMagicCut => rarity >= magicCutFrom;
    bool HasStance => rarity >= stanceFrom;

    public static Look[] CreateDefaultLooks() => new[]
    {
        new Look { label = "打刀", tsuka = new Color(0.13f, 0.11f, 0.1f), tsuba = new Color(0.33f, 0.33f, 0.35f),
            blade = new Color(0.76f, 0.79f, 0.83f), edge = new Color(0.93f, 0.95f, 0.98f), edgeGlow = 0f },
        new Look { label = "業物", tsuka = new Color(0.1f, 0.17f, 0.12f), tsuba = new Color(0.55f, 0.42f, 0.25f),
            blade = new Color(0.78f, 0.81f, 0.84f), edge = new Color(0.7f, 1f, 0.75f), edgeGlow = 0.35f },
        new Look { label = "名刀", tsuka = new Color(0.1f, 0.13f, 0.27f), tsuba = new Color(0.75f, 0.77f, 0.82f),
            blade = new Color(0.8f, 0.83f, 0.88f), edge = new Color(0.55f, 0.8f, 1f), edgeGlow = 0.8f },
        new Look { label = "大業物", tsuka = new Color(0.17f, 0.08f, 0.2f), tsuba = new Color(0.82f, 0.63f, 0.3f),
            blade = new Color(0.74f, 0.74f, 0.8f), edge = new Color(0.78f, 0.5f, 1f), edgeGlow = 1.3f },
        new Look { label = "妖刀", tsuka = new Color(0.05f, 0.03f, 0.06f), tsuba = new Color(0.42f, 0.3f, 0.16f),
            blade = new Color(0.13f, 0.09f, 0.16f), edge = new Color(0.85f, 0.3f, 1f), edgeGlow = 2.8f, miasma = true },
    };

    void OnDisable()
    {
        EndDraw();
        ReleaseHold("無効化");
        stanceAfterStage2At = -1f;
        if (owner != null)
        {
            owner.ClearFinisherHitWindowOverride();
            owner.ClearStageTiming();   // 前は波かっこが無く、持ち主のいない刀（落ちている刀）を拾って消すと NullReferenceException だった（2026-10-11）
        }
    }

    void Awake()
    {
        if (bodyRenderer == null)
            bodyRenderer = GetComponent<MeshRenderer>();
        mpb = new MaterialPropertyBlock();
    }

    void Start()
    {
        ApplyLook();
        owner = GetComponentInParent<SimpleSwordAttack>();
        if (owner == null)
            return; // 地面に落ちている・アイコン撮影

        cc = owner.GetComponent<CharacterController>();
        bodyMotion = owner.GetComponent<PlayerProceduralBodyMotion>();
        stats = owner.GetComponent<UnitStats>();
        if (IsPlayerOwner())
        {
            owner.SetFinisherHitWindowOverride(finisherHitWindow.x, finisherHitWindow.y);
            ApplyNewClipStageTiming();
            SpawnSaya();
            if (useHipSaya && sayaMesh != null && hipSaya == null)
                hipSaya = KatanaSaya.Spawn(owner.transform, sayaMesh, sayaMaterial);
        }

        // ロード直後の装備復元では鳴らさない
        if (equipSfx != null && Time.timeSinceLevelLoad > 1.5f && IsPlayerOwner())
            CombatOneShotAudio.PlayAtPoint(equipSfx, transform.position, equipSfxVolume, 0.97f, 1.03f);
    }

    bool IsPlayerOwner() => owner != null && owner.CompareTag("Player");

    // ================================================================== 見た目

    /// <summary>レア度に合わせて見た目を変える（PlayerEquipmentSync・落ちているとき・アイコン）。</summary>
    public void SetRarity(ItemRarity r)
    {
        rarity = r;
        ApplyLook();
    }

    void ApplyLook()
    {
        if (bodyRenderer == null || looks == null || looks.Length == 0)
            return;
        if (mpb == null)
            mpb = new MaterialPropertyBlock();

        Look look = looks[Mathf.Clamp((int)rarity, 0, looks.Length - 1)];
        int matCount = bodyRenderer.sharedMaterials.Length;
        SetColor(SubTsuka, matCount, look.tsuka, null);
        SetColor(SubTsuba, matCount, look.tsuba, null);
        SetColor(SubHabaki, matCount, Color.Lerp(look.tsuba, Color.white, 0.25f), null);
        SetColor(SubBlade, matCount, look.blade, null);
        Color glow = look.edge * look.edgeGlow;
        SetColor(SubEdge, matCount, Color.Lerp(look.blade, look.edge, 0.6f), glow);

        SetMiasma(look.miasma && Application.isPlaying);
        ApplySayaColor();
    }

    void SetColor(int index, int count, Color baseColor, Color? emission)
    {
        if (index >= count)
            return;
        mpb.Clear();
        mpb.SetColor("_BaseColor", baseColor);
        mpb.SetColor("_Color", baseColor);
        if (emission.HasValue)
            mpb.SetColor("_EmissionColor", emission.Value);
        bodyRenderer.SetPropertyBlock(mpb, index);
    }

    void SetMiasma(bool on)
    {
        hakiOn = on;
        if (!on)
        {
            if (miasmaPs != null) miasmaPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (sparkPs != null) sparkPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            return;
        }
        if (miasmaPs == null)
            miasmaPs = BuildHakiFlame("HakiFlame", false);
        if (sparkPs == null)
            sparkPs = BuildHakiFlame("HakiGlow", true);
        if (miasmaPs != null && !miasmaPs.isPlaying) miasmaPs.Play();
        if (sparkPs != null && !sparkPs.isPlaying) sparkPs.Play();
    }

    /// <summary>
    /// 覇気の炎。刀身の全体から、短く細長い炎が絶えず噴き上がる（黒い芯と、縁の赤紫の光の 2 枚重ね）。
    /// 煙のようにゆっくり漂うと「もや」に見えるので、速く・短く・細長く出して「まとっている」に見せる。
    /// </summary>
    ParticleSystem BuildHakiFlame(string goName, bool glow)
    {
        if (bladeBase == null || bladeTip == null)
            return null;

        var go = new GameObject(goName);
        go.transform.SetParent(transform, false);
        Vector3 a = bladeBase.localPosition, b = bladeTip.localPosition;
        go.transform.localPosition = (a + b) * 0.5f;
        Vector3 axis = b - a;
        go.transform.localRotation = Quaternion.FromToRotation(Vector3.right, axis.normalized);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.playOnAwake = false;
        main.maxParticles = 200;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.32f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.1f);
        main.startSize = glow ? new ParticleSystem.MinMaxCurve(0.05f, 0.11f) : new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
        main.startColor = glow ? hakiGlowColor : hakiCoreColor;

        var emission = ps.emission;
        emission.rateOverTime = glow ? hakiRate * 0.8f : hakiRate;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.SingleSidedEdge;
        shape.radius = Mathf.Max(0.01f, axis.magnitude * 0.5f);
        shape.radiusMode = ParticleSystemShapeMultiModeValue.Random;
        shape.randomDirectionAmount = 1f;

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(0.8f, 1.6f); // 炎は上へ噴く

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.7f, 0.55f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.25f));

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.6f;
        noise.frequency = 3f;
        noise.scrollSpeed = 2f;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = SoftParticleMaterial(glow);
        r.renderMode = ParticleSystemRenderMode.Stretch;   // 速さの向きに伸ばす＝炎の舌
        r.velocityScale = 0.12f;
        r.lengthScale = 2.2f;
        r.sortingFudge = glow ? -1f : 0f;
        return ps;
    }

    static Material s_smokeMat, s_sparkMat;
    static Texture2D s_softDot;

    /// <summary>粒の材質。additive = 加算（光）、false = アルファ合成（黒い芯）。</summary>
    static Material SoftParticleMaterial(bool additive)
    {
        if (additive && s_sparkMat != null) return s_sparkMat;
        if (!additive && s_smokeMat != null) return s_smokeMat;

        if (s_softDot == null)
        {
            const int n = 64;
            s_softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KatanaSoftDot" };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                s_softDot.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            s_softDot.Apply();
        }

        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var m = new Material(sh) { name = additive ? "KatanaGlow" : "KatanaDark" };
        m.SetTexture("_BaseMap", s_softDot);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        if (additive) s_sparkMat = m; else s_smokeMat = m;
        return m;
    }

    // ---- 黒い稲妻（刀身のまわりを、ときどき短く走る）

    bool hakiOn;
    float nextBoltAt;
    const int BoltPool = 5;
    LineRenderer[] boltCore, boltGlow;
    float[] boltUntil;

    void TickHakiBolts()
    {
        if (!hakiOn || bladeBase == null || bladeTip == null)
            return;
        if (hakiSuppressed)
        {
            if (boltCore != null)
                for (int i = 0; i < BoltPool; i++) { boltCore[i].enabled = false; boltGlow[i].enabled = false; boltUntil[i] = 0f; }
            return;
        }
        if (boltCore == null)
            BuildBoltPool();

        float now = Time.time;
        for (int i = 0; i < BoltPool; i++)
        {
            bool alive = now < boltUntil[i];
            if (boltCore[i].enabled != alive)
            {
                boltCore[i].enabled = alive;
                boltGlow[i].enabled = alive;
            }
            if (alive)
            {
                // 生きている間もちらつかせる
                float k = Random.value < 0.25f ? 0.35f : 1f;
                boltGlow[i].widthMultiplier = boltWidth * 3.2f * k;
            }
        }

        if (now < nextBoltAt)
            return;
        nextBoltAt = now + Random.Range(boltInterval.x, boltInterval.y);
        for (int i = 0; i < BoltPool; i++)
        {
            if (now < boltUntil[i])
                continue;
            FireBolt(i);
            break;
        }
    }

    void BuildBoltPool()
    {
        boltCore = new LineRenderer[BoltPool];
        boltGlow = new LineRenderer[BoltPool];
        boltUntil = new float[BoltPool];
        for (int i = 0; i < BoltPool; i++)
        {
            boltGlow[i] = MakeLine("HakiBoltGlow" + i, BoltMaterial(true), boltGlowColor, boltWidth * 3.2f, 3100);
            boltCore[i] = MakeLine("HakiBoltCore" + i, BoltMaterial(false), new Color(0.02f, 0f, 0.03f, 1f), boltWidth, 3101);
        }
    }

    LineRenderer MakeLine(string goName, Material mat, Color c, float width, int queue)
    {
        var go = new GameObject(goName);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.sharedMaterial = mat;
        lr.startColor = lr.endColor = c;
        lr.widthMultiplier = width;
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.2f));
        lr.numCapVertices = 2;
        lr.textureMode = LineTextureMode.Stretch;
        lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    void FireBolt(int i)
    {
        Vector3 a = bladeBase.position, b = bladeTip.position;
        Vector3 axis = b - a;
        Vector3 start = Vector3.Lerp(a, b, Random.Range(0.05f, 1f));
        // 刀身から外へ向かって走る。ときどき刀身に沿って走る
        Vector3 side = Vector3.Cross(axis.normalized, Random.onUnitSphere).normalized;
        Vector3 dir = Random.value < 0.35f
            ? (axis.normalized * (Random.value < 0.5f ? 1f : -1f) + side * 0.6f).normalized
            : (side + Vector3.up * 0.4f).normalized;
        float len = Random.Range(boltLength.x, boltLength.y);
        Vector3 end = start + dir * len;

        const int Seg = 7;
        var pts = new Vector3[Seg + 1];
        Vector3 perpA = Vector3.Cross(dir, Vector3.up);
        if (perpA.sqrMagnitude < 1e-4f) perpA = Vector3.Cross(dir, Vector3.right);
        perpA.Normalize();
        Vector3 perpB = Vector3.Cross(dir, perpA).normalized;
        for (int s = 0; s <= Seg; s++)
        {
            float t = s / (float)Seg;
            Vector3 p = Vector3.Lerp(start, end, t);
            if (s > 0 && s < Seg)
            {
                float j = len * 0.22f * Mathf.Sin(t * Mathf.PI);
                p += perpA * Random.Range(-j, j) + perpB * Random.Range(-j, j);
            }
            pts[s] = p;
        }
        boltCore[i].positionCount = pts.Length;
        boltCore[i].SetPositions(pts);
        boltGlow[i].positionCount = pts.Length;
        boltGlow[i].SetPositions(pts);
        boltUntil[i] = Time.time + Random.Range(0.06f, 0.12f);
    }

    static Material s_boltCoreMat, s_boltGlowMat;
    static Texture2D s_boltStrip;

    /// <summary>稲妻の線。芯は不透明に近い黒（アルファ合成）、光は加算。</summary>
    static Material BoltMaterial(bool glow)
    {
        if (glow && s_boltGlowMat != null) return s_boltGlowMat;
        if (!glow && s_boltCoreMat != null) return s_boltCoreMat;
        if (s_boltStrip == null)
        {
            const int h = 32;
            s_boltStrip = new Texture2D(4, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KatanaBoltStrip" };
            for (int y = 0; y < h; y++)
            {
                float v = Mathf.Abs((y + 0.5f) / h * 2f - 1f);
                float a = Mathf.Clamp01(1f - Mathf.Pow(v, 1.6f));
                for (int x = 0; x < 4; x++)
                    s_boltStrip.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            s_boltStrip.Apply();
        }
        Material m = new Material(SoftParticleMaterial(glow)) { name = glow ? "KatanaBoltGlow" : "KatanaBoltCore" };
        m.SetTexture("_BaseMap", s_boltStrip);
        if (glow) s_boltGlowMat = m; else s_boltCoreMat = m;
        return m;
    }

    // ---- 鞘

    GameObject sayaGo;

    /// <summary>
    /// 左の腰に鞘を下げる。口は腰の前、こじり（先）は後ろ下へ。刃（反りの外側）は上向き＝刀の差し方。
    /// 体の向きに合わせて付く（腰の揺れには付いていかない）。
    /// </summary>
    void SpawnSaya()
    {
        if (!useSaya || sayaMesh == null || owner == null || sayaGo != null)
            return;
        Transform root = owner.transform;

        sayaGo = new GameObject("Katana_Saya");
        var mf = sayaGo.AddComponent<MeshFilter>();
        mf.sharedMesh = sayaMesh;
        var mr = sayaGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = sayaMaterial;

        Vector3 fwd = root.forward, up = root.up, right = root.right;
        Vector3 pos = root.position + right * sayaMouthOffset.x + up * sayaMouthOffset.y + fwd * sayaMouthOffset.z;
        // 鞘の先の向き: 後ろへ、少し下へ、少し外（左）へ
        Quaternion pitch = Quaternion.AngleAxis(sayaAngles.x, right);
        Quaternion yaw = Quaternion.AngleAxis(-sayaAngles.y, up);
        Vector3 along = (yaw * pitch * (-fwd)).normalized;
        // メッシュの +Y が先、-X が刃の側。刃を上へ向ける
        Vector3 xAxis = Vector3.ProjectOnPlane(-up, along).normalized;
        Vector3 zAxis = Vector3.Cross(xAxis, along).normalized;
        sayaGo.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(zAxis, along));
        sayaGo.transform.localScale = transform.lossyScale;
        Transform hip = sayaOnHip ? FindDeep(root, "hips") : null;
        if (hip != null)
        {
            // 腰の骨の子にして、覚えてある置き方（待機の姿勢で決めたもの）で置く。
            // その場の姿勢から計算すると、装備した瞬間の持ち替えの姿勢で向きが狂う
            sayaGo.transform.SetParent(hip, false);
            sayaGo.transform.localPosition = sayaHipLocalPosition;
            sayaGo.transform.localRotation = Quaternion.Euler(sayaHipLocalEuler);
            float hs = Mathf.Max(1e-5f, hip.lossyScale.x);
            sayaGo.transform.localScale = Vector3.one * (transform.lossyScale.x / hs);
        }
        else
            sayaGo.transform.SetParent(root, true);
        ApplySayaColor();
    }

    GameObject sheathedGo;
    MeshRenderer sheathedRenderer;
    bool sheathed;

    /// <summary>
    /// 納刀: 手の刀を隠し、鞘に納まった刀（柄だけ鞘の口から出ている）を見せる。
    /// 鞘のメッシュは刀が納まった位置で作ってあるので、刀のメッシュを鞘と同じ置き方で出せばぴったり納まる。
    /// </summary>
    void SetSheathed(bool on)
    {
        if (sheathed == on || (on && !useSaya))
            return;
        sheathed = on;
        if (on && sheathedGo == null && sayaGo != null && bodyRenderer != null)
        {
            sheathedGo = new GameObject("Katana_Sheathed");
            sheathedGo.transform.SetParent(sayaGo.transform, false);
            // 刃は鞘の中なので出さない（柄・鍔・鎺の 3 つだけのメッシュを作る）。
            // 刃まで出すと、反りのわずかな差で鞘の外に刃が覗いた
            Mesh full = bodyRenderer.GetComponent<MeshFilter>().sharedMesh;
            Mesh hiltOnly = Instantiate(full);
            hiltOnly.name = "Katana_HiltOnly";
            hiltOnly.subMeshCount = SubBlade;
            sheathedGo.AddComponent<MeshFilter>().sharedMesh = hiltOnly;
            sheathedRenderer = sheathedGo.AddComponent<MeshRenderer>();
            var hiltMats = new Material[SubBlade];
            System.Array.Copy(bodyRenderer.sharedMaterials, hiltMats, SubBlade);
            sheathedRenderer.sharedMaterials = hiltMats;
        }
        if (sheathedGo != null)
        {
            sheathedGo.SetActive(on);
            if (on)
            {
                // 色（レア度）は手の刀と同じものを写す
                var block = new MaterialPropertyBlock();
                for (int i = 0; i < SubBlade; i++)
                {
                    bodyRenderer.GetPropertyBlock(block, i);
                    sheathedRenderer.SetPropertyBlock(block, i);
                }
            }
        }
        if (bodyRenderer != null)
            bodyRenderer.enabled = !on;
        // 覇気は抜いている刀身にだけ
        hakiSuppressed = on;
        if (miasmaPs != null) { if (on) miasmaPs.Stop(true, ParticleSystemStopBehavior.StopEmitting); else if (hakiOn) miasmaPs.Play(); }
        if (sparkPs != null) { if (on) sparkPs.Stop(true, ParticleSystemStopBehavior.StopEmitting); else if (hakiOn) sparkPs.Play(); }
    }

    bool hakiSuppressed;

    void ApplySayaColor()
    {
        if (sayaGo == null)
            return;
        var mr = sayaGo.GetComponent<MeshRenderer>();
        Look look = looks[Mathf.Clamp((int)rarity, 0, looks.Length - 1)];
        if (mpb == null)
            mpb = new MaterialPropertyBlock();
        mpb.Clear();
        Color c = Color.Lerp(look.tsuka, Color.black, 0.35f);
        mpb.SetColor("_BaseColor", c);
        mr.SetPropertyBlock(mpb);
    }

    static Transform FindDeep(Transform root, string n)
    {
        if (root.name == n)
            return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = FindDeep(root.GetChild(i), n);
            if (r != null)
                return r;
        }
        return null;
    }

    void OnDestroy()
    {
        if (bodyRenderer != null)
            bodyRenderer.enabled = true;
        if (hipHiltGo != null)
            Destroy(hipHiltGo);
        if (drawGhostGo != null)
            Destroy(drawGhostGo);
        if (sayaGo != null)
            Destroy(sayaGo);
        if (hipSaya != null)
        {
            hipSaya.gameObject.name = "SayaSocket_old";   // 次の刀の鞘が同じ名前でアニメに結び付けるように、先に名前を外す
            Destroy(hipSaya.gameObject);
        }
    }

    // ================================================================== 納めたあとは鞘に入れたまま（2026-10-11）
    // 2 撃目は納刀で終わるのに、移動のアニメは「刀を手に持った」もの。攻撃が終わると手の刀が抜いた構えに戻り（自分の 2）、
    // 移動へ溶かす 0.2 秒は手と鞘が別々に動いて刀と鞘がずれて見えた（同 3）。
    // → 刀が鞘に納まりきった所から、柄だけのメッシュを腰の鞘（SayaSocket）に付けて手の刀を隠し、次に抜くまでそのまま。

    [Header("納めたあとは鞘に入れたまま（2026-10-11）")]
    [Tooltip("オン: 2 撃目の納刀が終わったら、次に抜くまで刀を腰の鞘に入れたまま歩く")]
    [SerializeField] bool keepSheathedAfterNoto = true;
    [Tooltip("2 撃目がこの再生位置から鞘に納まりきっている（110 コマの 98 コマ目。測った値）")]
    [SerializeField, Range(0f, 1f)] float stage2SheathedFromN = 0.891f;
    [Tooltip("3 撃目の構え（0 コマ目）はこの再生位置までを「納めている」とみなす")]
    [SerializeField, Range(0f, 0.1f)] float stage3StanceSheathedUntilN = 0.01f;

    GameObject hipHiltGo;
    MeshRenderer hipHiltRenderer;
    bool hipSheathed;
    bool insertedPoseKnown;
    Vector3 insertedLocalPos;
    Quaternion insertedLocalRot;
    float insertedScaleRatio = 1f;

    /// <summary>腰の鞘に入れたまま（手の刀は隠して、柄だけ鞘に付けている）。</summary>
    public bool IsKeptSheathed => hipSheathed;

    void TickHipSheath()
    {
        if (!keepSheathedAfterNoto || owner == null || hipSaya == null || bodyRenderer == null || !UsesNewClips)
        {
            if (hipSheathed)
                SetHipSheathed(false);
            return;
        }
        bool want = hipSheathed;   // 振っていない間は今のまま（納めたまま歩く・抜いたまま歩く）
        bool swinging = owner.TryGetSwingPhase(out int st, out float n);
        if (swinging)
            want = (st == 1 && n >= stage2SheathedFromN) || (st == 2 && n <= stage3StanceSheathedUntilN);
        if (drawing && (!swinging || st != 0))
            EndDraw();   // 抜いている途中で 1 撃目が終わった・別の段に移った → すぐ手に持たせる
        if (want != hipSheathed)
        {
            // 鞘に入れたまま 1 撃目を出した → 鞘から抜く動きを見せてから手に持たせる（一瞬で手に戻らないように）
            bool draw = !want && swinging && st == 0 && drawFromSayaOnFirstStrike && BeginDraw();
            SetHipSheathed(want);
            if (draw && drawGhostGo.activeSelf)
                bodyRenderer.enabled = false;   // 腕を伸ばせないときは、抜き終わるまで抜いている刀（drawGhost）だけ見せる
        }
    }

    // ================================================================== 鞘から抜いて 1 撃目（2026-10-11）
    // 鞘に入れたまま歩いたあと 1 撃目を出すと、手の刀が一瞬で現れていた（自分「直してくれ」）。
    // → 1 撃目の振り出し前に、腰の鞘から刀を抜く動き（鞘の向きに引き抜く → 手の位置・向きへ寄せる）を刀だけで見せる。
    //   その間は 1 撃目の再生を少し遅くして、抜き終わってから刃が走るようにする。

    [Header("鞘から抜いて 1 撃目（2026-10-11）")]
    [Tooltip("オン: 鞘に入れたまま 1 撃目を出したら、鞘から抜く動きを見せてから振る")]
    [SerializeField] bool drawFromSayaOnFirstStrike = true;
    [Tooltip("オン: 抜いている間、刀を持つ腕を柄へ伸ばす（腕の 2 本の骨を向け直す）。オフだと刀だけが動く")]
    [SerializeField] bool drawArmReach = true;
    [Tooltip("手を腰の柄へ持っていく時間（秒）。この間、刀は鞘に入ったまま")]
    [SerializeField, Range(0f, 0.3f)] float drawGrabSeconds = 0.04f;
    [Tooltip("鞘の向きに引き抜く時間（秒）")]
    [SerializeField, Range(0.02f, 0.3f)] float drawOutSeconds = 0.07f;
    [Tooltip("引き抜いた刀（と手）を 1 撃目の手の位置・向きへ寄せる時間（秒）")]
    [SerializeField, Range(0.02f, 0.3f)] float drawBlendSeconds = 0.08f;
    [Tooltip("引き抜きの何割まで来たら寄せ始めるか（1 = 抜けきってから寄せる）")]
    [SerializeField, Range(0f, 1f)] float drawBlendFrom = 1f;
    [Tooltip("引き抜く長さ（刀身の何割を鞘から出してから寄せるか）")]
    [SerializeField, Range(0.3f, 1.2f)] float drawOutFraction = 1f;
    [Tooltip("引き抜く長さのうち、鞘を後ろへ引いて稼ぐ割合（鞘引き）。手だけでは刀身の長さを引ききれないため")]
    [SerializeField, Range(0f, 0.8f)] float drawSayaPull = 0.3f;
    [Tooltip("抜いている間の 1 撃目の再生速度（1 = ふつう）。抜き終わる前に刃が走らないように遅くする（振り出しは 0.25）")]
    [SerializeField, Range(0.3f, 1f)] float drawAnimScale = 0.55f;

    GameObject drawGhostGo;
    MeshRenderer drawGhostRenderer;
    bool drawing;
    float drawT;
    bool drawAxisKnown;
    Vector3 drawLocalTipDir;   // 刀のローカルで、柄から切っ先への向き
    float drawBladeLen;        // 刀のローカルで、原点（柄）から切っ先までの長さ
    Transform drawUpperArm, drawLowerArm, drawHand;
    Vector3 drawGripPos;       // 手から見た刀の位置（向きは手の回転だけで直す。大きさは含めない）
    Quaternion drawGripRot;

    bool BeginDraw()
    {
        if (!EnsureInsertedPose() || !EnsureDrawGhost())
            return false;
        drawing = true;
        drawT = 0f;
        var block = new MaterialPropertyBlock();
        int count = bodyRenderer.sharedMaterials.Length;
        for (int i = 0; i < count; i++)
        {
            bodyRenderer.GetPropertyBlock(block, i);
            drawGhostRenderer.SetPropertyBlock(block, i);
        }
        FindDrawArm();
        PlaceDrawGhost();
        // 腕を柄へ伸ばせるときは手の刀そのものを使う（刀は手の子なので、腕を動かせば一緒に動く）。伸ばせないときだけ刀の写しを動かす
        drawGhostGo.SetActive(drawHand == null);
        owner.SetAttackAnimHoldScale(drawAnimScale);
        Log("鞘から抜いて 1 撃目");
        return true;
    }

    void EndDraw()
    {
        if (!drawing)
            return;
        drawing = false;
        if (drawGhostGo != null)
            drawGhostGo.SetActive(false);
        if (bodyRenderer != null)
            bodyRenderer.enabled = !sheathed && !hipSheathed;
        if (hipHiltGo != null)
            hipHiltGo.SetActive(hipSheathed);
        if (owner != null && Mathf.Approximately(owner.AttackAnimHoldScale, drawAnimScale))
            owner.SetAttackAnimHoldScale(1f);
    }

    bool EnsureDrawGhost()
    {
        if (drawGhostGo != null)
            return true;
        MeshFilter mf = bodyRenderer.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            return false;
        if (!drawAxisKnown)
        {
            // 刀身の向き = メッシュのいちばん長い軸。原点（柄）から見て中心のある側が切っ先
            Bounds b = mf.sharedMesh.bounds;
            Vector3 size = b.size;
            int ax = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
            float sign = b.center[ax] >= 0f ? 1f : -1f;
            drawLocalTipDir = Vector3.zero;
            drawLocalTipDir[ax] = sign;
            drawBladeLen = sign > 0f ? b.max[ax] : -b.min[ax];
            drawAxisKnown = true;
        }
        drawGhostGo = new GameObject("Katana_DrawFromSaya");
        drawGhostGo.layer = bodyRenderer.gameObject.layer;
        drawGhostGo.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
        drawGhostRenderer = drawGhostGo.AddComponent<MeshRenderer>();
        drawGhostRenderer.sharedMaterials = bodyRenderer.sharedMaterials;
        drawGhostGo.SetActive(false);
        return true;
    }

    /// <summary>刀を持っている手と、その腕の骨（前腕・上腕）。</summary>
    void FindDrawArm()
    {
        drawUpperArm = drawLowerArm = drawHand = null;
        if (!drawArmReach)
            return;
        // 主人公の Animator は人型の設定になっていない（isHuman=false）ので、刀の親をたどって「hand」の骨を探す
        // （Katana_Equipped < WeaponPosition < hand.R < forearm.R < upper_arm.R）
        Transform h = bodyRenderer.transform.parent;
        while (h != null && h.name.IndexOf("hand", System.StringComparison.OrdinalIgnoreCase) < 0)
            h = h.parent;
        if (h == null || h.parent == null || h.parent.parent == null || !h.IsChildOf(owner.transform))
            return;
        drawHand = h;
        drawLowerArm = h.parent;
        drawUpperArm = h.parent.parent;
        Transform k = bodyRenderer.transform;
        Quaternion inv = Quaternion.Inverse(drawHand.rotation);
        drawGripPos = inv * (k.position - drawHand.position);
        drawGripRot = inv * k.rotation;
    }

    void PlaceDrawGhost()
    {
        Transform s = hipSaya.transform;
        Transform k = bodyRenderer.transform;
        float sayaScale = s.lossyScale.x;
        float katanaScale = k.lossyScale.x;
        // 1 撃目のアニメが置いた手の刀（腕を向け直す前に読む）
        Vector3 animPos = k.position;
        Quaternion animRot = k.rotation;
        // 納まっている所（腰の柄と同じ置き方）
        Vector3 inPos = s.position + s.rotation * (insertedLocalPos * sayaScale);
        Quaternion inRot = s.rotation * insertedLocalRot;
        // 手が柄に届いてから、鞘の向きに（切っ先と反対へ）引き抜く。抜き始めはゆっくり、抜けきる所が速い
        float t = drawT - drawGrabSeconds;
        float u1 = Mathf.Clamp01(t / Mathf.Max(1e-4f, drawOutSeconds));
        float slide = u1 * u1 * (3f - 2f * u1);
        Vector3 tipDir = inRot * drawLocalTipDir;
        Vector3 slideVec = tipDir * (drawBladeLen * katanaScale * drawOutFraction * slide);
        Vector3 outPos = inPos - slideVec * (1f - drawSayaPull);
        // 抜けたら 1 撃目の手の位置・向きへ寄せる
        float u2 = Mathf.Clamp01((t - drawOutSeconds * drawBlendFrom) / Mathf.Max(1e-4f, drawBlendSeconds));
        float w = u2 * u2 * (3f - 2f * u2);
        // 鞘引き: 鞘を後ろへ（切っ先の向きへ）引く。寄せる間に元の位置へ戻す。鞘はアニメが毎フレーム置き直すので、ずれは残らない
        s.position += slideVec * (drawSayaPull * (1f - w));
        Vector3 gPos = Vector3.Lerp(outPos, animPos, w);
        Quaternion gRot = Quaternion.Slerp(inRot, animRot, w);
        Transform g = drawGhostGo.transform;
        g.SetPositionAndRotation(gPos, gRot);
        g.localScale = k.lossyScale;

        // 腕: 柄を握る所へ手を持っていく（握りに行く間に 0→1、寄せる間に 1→0）
        if (drawHand != null)
        {
            // 手が柄に届くまでは、刀は鞘に入ったまま（腰の柄を見せて、手の刀は隠す）。届いたら手の刀に持ち替える
            bool grabbing = drawT < drawGrabSeconds;
            bodyRenderer.enabled = !grabbing && !sheathed;
            if (hipHiltGo != null && hipHiltGo.activeSelf != grabbing)
                hipHiltGo.SetActive(grabbing);
            float reach = drawGrabSeconds > 1e-4f ? Mathf.Clamp01(drawT / drawGrabSeconds) : 1f;
            reach = reach * reach * (3f - 2f * reach);
            reach *= 1f - w;
            if (reach > 1e-3f)
            {
                Quaternion handRot = gRot * Quaternion.Inverse(drawGripRot);
                Vector3 handPos = gPos - handRot * drawGripPos;
                ReachArm(handPos, handRot, reach);
            }
        }
    }

    /// <summary>腕の 2 本の骨（上腕・前腕）を向け直して、手を target へ近づける。肘の曲がる向きは今のアニメのまま。</summary>
    void ReachArm(Vector3 target, Quaternion handRot, float weight)
    {
        Vector3 a = drawUpperArm.position, b = drawLowerArm.position, c = drawHand.position;
        Vector3 tgt = Vector3.Lerp(c, target, weight);
        float la = (b - a).magnitude, lb = (c - b).magnitude;
        if (la < 1e-4f || lb < 1e-4f)
            return;
        float d = Mathf.Clamp((tgt - a).magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
        // 肘の角度を、肩から手までが d になるように
        Vector3 n = Vector3.Cross(a - b, c - b);
        if (n.sqrMagnitude < 1e-8f)
            n = drawUpperArm.rotation * Vector3.forward;
        n.Normalize();
        float cur = Vector3.Angle(a - b, c - b);
        float want = Mathf.Acos(Mathf.Clamp((la * la + lb * lb - d * d) / (2f * la * lb), -1f, 1f)) * Mathf.Rad2Deg;
        drawLowerArm.rotation = Quaternion.AngleAxis(want - cur, n) * drawLowerArm.rotation;
        // 肩から手の向きを target へ
        drawUpperArm.rotation = Quaternion.FromToRotation(drawHand.position - a, tgt - a) * drawUpperArm.rotation;
        drawHand.rotation = Quaternion.Slerp(drawHand.rotation, handRot, weight);
    }

    void LateUpdate()
    {
        if (!drawing)
            return;
        if (owner == null || hipSaya == null || bodyRenderer == null || drawGhostGo == null)
        {
            EndDraw();
            return;
        }
        drawT += Time.deltaTime;
        PlaceDrawGhost();
        if (drawT >= drawGrabSeconds + drawOutSeconds * drawBlendFrom + drawBlendSeconds)
            EndDraw();
    }

    void SetHipSheathed(bool on)
    {
        hipSheathed = on;
        if (on)
        {
            if (!EnsureInsertedPose() || !EnsureHipHilt())
            {
                hipSheathed = false;
                return;
            }
            Transform s = hipSaya.transform;
            hipHiltGo.transform.SetParent(s, false);
            hipHiltGo.transform.localPosition = insertedLocalPos;
            hipHiltGo.transform.localRotation = insertedLocalRot;
            hipHiltGo.transform.localScale = Vector3.one * insertedScaleRatio;
            // 色（レア度）は手の刀と同じもの
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < SubBlade; i++)
            {
                bodyRenderer.GetPropertyBlock(block, i);
                hipHiltRenderer.SetPropertyBlock(block, i);
            }
            hipHiltGo.SetActive(true);
        }
        else if (hipHiltGo != null)
            hipHiltGo.SetActive(false);
        bodyRenderer.enabled = !on && !sheathed;
        // 覇気（刀身の瘴気・火花）は抜いている間だけ
        if (miasmaPs != null) { if (on) miasmaPs.Stop(true, ParticleSystemStopBehavior.StopEmitting); else if (hakiOn && !hakiSuppressed) miasmaPs.Play(); }
        if (sparkPs != null) { if (on) sparkPs.Stop(true, ParticleSystemStopBehavior.StopEmitting); else if (hakiOn && !hakiSuppressed) sparkPs.Play(); }
    }

    /// <summary>
    /// 鞘に納まりきった刀の、鞘から見た置き方。2 撃目のクリップの最後のコマを当てて測る（1 回だけ）。
    /// その場の姿勢から取らないのは、上半身だけ攻撃を続けている間は鞘の位置が LateUpdate で直されるため（Update の時点ではずれている）。
    /// </summary>
    bool EnsureInsertedPose()
    {
        if (insertedPoseKnown)
            return true;
        AnimationClip clip = owner.EquippedWeaponData != null ? owner.EquippedWeaponData.attackClip2 : null;
        Animator an = owner.GetComponentInChildren<Animator>();
        if (clip == null || an == null)
            return false;
        Transform root = an.transform;
        Vector3 rootPos = root.position;
        Quaternion rootRot = root.rotation;
        Transform s = hipSaya.transform;
        Transform k = bodyRenderer.transform;
        // 大きさは今の（ゲーム中の）値で測る。クリップを当てると鞘の大きさの曲線（FBX の 100 倍）まで入り、
        // InverseTransformPoint では置き方が 0・大きさが 0.01 倍になって柄が見えなくなっていた（2026-10-11）
        float sayaScale = Mathf.Max(1e-5f, s.lossyScale.x);
        float katanaScale = k.lossyScale.x;
        clip.SampleAnimation(an.gameObject, clip.length);   // この後の Animator の更新で元の姿勢に戻る（画面には出ない）
        Quaternion inv = Quaternion.Inverse(s.rotation);
        insertedLocalPos = inv * (k.position - s.position) / sayaScale;
        insertedLocalRot = inv * k.rotation;
        insertedScaleRatio = katanaScale / sayaScale;
        root.SetPositionAndRotation(rootPos, rootRot);
        insertedPoseKnown = true;
        return true;
    }

    bool EnsureHipHilt()
    {
        if (hipHiltGo != null)
            return true;
        MeshFilter mf = bodyRenderer.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            return false;
        hipHiltGo = new GameObject("Katana_HipHilt");
        // 刃は鞘の中なので出さない（柄・鍔・鎺だけ）
        Mesh hiltOnly = Instantiate(mf.sharedMesh);
        hiltOnly.name = "Katana_HiltOnly_Hip";
        hiltOnly.subMeshCount = SubBlade;
        hipHiltGo.AddComponent<MeshFilter>().sharedMesh = hiltOnly;
        hipHiltRenderer = hipHiltGo.AddComponent<MeshRenderer>();
        var mats = new Material[SubBlade];
        System.Array.Copy(bodyRenderer.sharedMaterials, mats, SubBlade);
        hipHiltRenderer.sharedMaterials = mats;
        hipHiltGo.SetActive(false);
        return true;
    }

    // ================================================================== 動き

    void Update()
    {
        if (owner == null || !IsPlayerOwner())
            return;
        TickHipSheath();

        int stage = owner.IsMeleeAttackMotionActive ? owner.ActiveComboStageIndex : -1;
        bool held = owner.IsAttackButtonHeld;
        bool pressed = held && !lastAttackHeld;
        lastAttackHeld = held;
        if (stage != lastStage)
            Log("段 " + lastStage + "→" + stage);

        // ---- 新しいクリップ: 2 段目（逆袈裟→納刀）を最後まで見たら、待機に戻さずにそのまま 3 段目の 0 コマ目（構え）で止める
        //      打刀でも構えて待つ（2026-10-09 自分）。自動カウンター（魔断）は HasMagicCut のときだけ
        bool newFlow = UsesNewClips;
        if (Time.time < clearBufferUntil)
            owner.ClearBufferedMeleeAttack();
        if (newFlow)
            TickChainInput(stage, pressed, held);
        if (newFlow)
            TickQuickNoto(stage);
        if (stage != 1 && stage != 2)
            iaiQueued = false;
        if (newFlow && stage >= 0 && bodyMotion != null)
            bodyMotion.SuppressThisFrame();   // 新しいクリップは体の動きを持っている。拳用の前出し（納刀中の謎の前進）を止める
        if (newFlow && stage == 1 && !stanceRequested && stanceAfterStage2At < 0f
            && owner.ActiveAttackNormalizedTime >= newStanceStartN)
        {
            stanceRequested = true;
            if (owner.TryStartComboStage(2))
            {
                // 2 撃目の最後と 3 撃目の 0 コマ目はどちらも「納めて構えた」同じ姿勢なので、溶かさずに切り替える。
                // 溶かすと、その間に 3 撃目が進んで抜き始めてしまう（Animator を 0 速で止めると溶かしの途中で固まる）
                var an = owner.GetComponentInChildren<Animator>();
                if (an != null)
                {
                    an.Play("Attack3", owner.AttackAnimatorLayer, 0f);
                    an.ResetTrigger("Attack3");   // Play で入ったので、立てたトリガーを残さない（残ると後で勝手に 3 撃目へ入る）
                    // 0 コマ目ちょうどで止める。1 コマでも進むと鯉口を切り始めていて、刀が鞘から 5cm 出ていた
                    owner.SetAttackAnimHoldScale(0f);
                    an.speed = 0f;
                }
                if (iaiQueued)
                {
                    // 納刀中に押されていた → 構えた瞬間に抜く
                    iaiQueued = false;
                    queuedRelease = true;
                }
                Log("納刀を見せ終えて構えた");
            }
            else
                stanceRequested = false;
        }

        // ---- 2 段目が終わった → 何も操作しなければ構える（前のクリップ）
        if (!newFlow && lastStage == 1 && stage < 0 && HasStance)
            stanceAfterStage2At = Time.time + stanceDelay;
        if (stanceAfterStage2At > 0f && (stage >= 0 || pressed || IsMoving()))
        {
            Log("構えを取りやめ（" + (stage >= 0 ? "次の段" : pressed ? "クリック" : "移動") + "）");
            stanceAfterStage2At = -1f;
        }
        if (stanceAfterStage2At > 0f && stage < 0 && Time.time >= stanceAfterStage2At)
        {
            stanceAfterStage2At = -1f;
            stanceRequested = true;
            if (owner.TryStartComboStage(2))
                Log("納刀して構えた");
            else
                stanceRequested = false;
        }

        // ---- 3 段目（居合い）
        if (stage == 2 && lastStage != 2)
            BeginIai();
        if (stage != 2 && lastStage == 2)
            EndIai();

        if (stage == 2)
        {
            // 居合いのクリップは胴のひねり・前傾まで入っていて、手を腰の鞘の柄に合わせてある。
            // 呼吸や踏み込みで胴（spine）だけ動かすと、手が柄から外れるので、この間は止める
            if (bodyMotion != null)
                bodyMotion.SuppressThisFrame();
            TickIai(pressed);
        }

        TickLiveSlashes();
        TickHakiBolts();
        lastStage = stage;
    }

    /// <summary>
    /// 移動の入力があるか。体の速さでは見ない ―― 2 段目の踏み込みの勢いが残っていて、
    /// 何も触っていないのに「動いた」と判定されて構えに入れなかった。
    /// </summary>
    bool IsMoving()
    {
        UnityEngine.InputSystem.InputAction move = ProjectInputActions.Move;
        if (move == null)
            return false;
        Vector2 v = move.ReadValue<Vector2>();
        return v.sqrMagnitude > stanceMoveInputDeadzone * stanceMoveInputDeadzone;
    }

    // ---- 2026-10-09 テスト版の居合いクリップ（Blender で作り直したもの）用の時間配分
    // 新しいクリップは 0 コマ目が構え、3〜12 コマ目で抜き付け（8 コマ目が正面）、全 186 コマ。前のクリップ（納刀→構え→抜刀）と並びが違う
    [Header("テスト版の居合いクリップ（名前がこれで始まるとき）")]
    [SerializeField] string newIaiClipPrefix = "hero_katana_iai_TEST";
    [SerializeField, Range(0f, 1f)] float newSlashN = 0.0891f;   // 3 撃目 strike3（101 コマ）の 9 コマ目（2026-10-11 6→7 コマに中割りを 1 枚足して 100→101 コマ）
    [SerializeField, Range(0f, 1f)] float newStanceHoldN = 0f;
    [SerializeField, Range(0f, 1f)] float newMagicCutUntilN = 0.1683f;   // 101 コマの 17 コマ目
    [Tooltip("新しい 3 本のクリップ（名前が hero_katana_ で始まる）の、段ごとの当たり窓（正規化時間）。2026-10-10 クリップの斬りのコマから決めた")]
    [SerializeField] Vector2 newHitWindow1 = new Vector2(0.27f, 0.39f);   // 1 撃目 袈裟 28 コマの 7.6〜11 コマ（8 コマ目が一番速い。10-10 自分の手付け版）
    [SerializeField] Vector2 newHitWindow2 = new Vector2(0.0585f, 0.1085f); // 2 撃目 逆袈裟 110 コマの 6.4〜12 コマ（8 コマ目が一番速い。血振りを抜いて 185→157、納刀を早めて 157→110 コマ）
    [SerializeField] Vector2 newHitWindow3 = new Vector2(0.0495f, 0.1287f);   // 3 撃目 居合い 101 コマの 5〜13 コマ（中割りの前は 100 コマの 5〜12）
    [Tooltip("次の攻撃へ移る時間（正規化）。振り抜いて止まったところ（2026-10-10 自分「1 回ごとにメリハリ」）。"
        + "1 撃目 28 コマの 20 コマ目・2 撃目 110 コマの 24 コマ目・3 撃目 100 コマの 25 コマ目。押したのはその前でも覚えておく")]
    [SerializeField] Vector3 newComboGate = new Vector3(0.71f, 0.218f, 0.2574f); // 2 撃目は 110 コマの 24 コマ目
    [Tooltip("刃が走り出す時間（正規化）。振りの音・軌跡・弧はここで出す（予備動作の間に出ていたのを直した 2026-10-10）")]
    [SerializeField] Vector3 newSwingStart = new Vector3(0.25f, 0.054f, 0.0297f); // 1 撃目 7/28、2 撃目 6/110、3 撃目 3/101
    float curSlashN, curStanceHoldN, curDrawStartN, curMagicFromN, curMagicUntilN;

    [Tooltip("新しいクリップの段ごとの踏み込み距離の倍率（プレイヤーの段別テーブルの値に掛ける）。2026-10-10 自分「もっと前進する感じに」")]
    [SerializeField] Vector3 newLungeScale = new Vector3(1.4f, 1.4f, 1f);
    [Tooltip("新しいクリップの段ごとの踏み込みの時間の倍率（小さいほど速い）。3 撃目は 0.5: 0.27 秒では最高 9m/秒で、斬った後も滑っていた（2026-10-11 自分「直してくれ」）")]
    [SerializeField] Vector3 newLungeDurationScale = new Vector3(1f, 1f, 0.5f);
    [Tooltip("新しいクリップの段ごとの踏み込みの加速の倍率。1 だと加速が遅く、斬る瞬間（0.15 秒）までに 0.3m しか出ず、残りは斬ったあとに滑っていた")]
    [SerializeField] Vector3 newLungeAccelScale = new Vector3(3f, 3f, 6f);   // 3 撃目は 6（2026-10-11: 1 だと斬る瞬間までに 0.27m しか出ず → 3 → 時間を半分にしたので、最高速度まで素早く上がるよう 6）
    [Tooltip("3 段目（居合い）で踏み込みの埃を出す。プレイヤーの 3 段目の設定は鉄剣の跳び斬りの着地用（73% の所で床に出る）なので、刀では切る")]
    [SerializeField] bool newStage3StepDust = false;
    [Tooltip("新しいクリップ: 2 撃目がこの正規化時間まで進んだら（納刀を見せ終えたら）構えに入る")]
    [SerializeField, Range(0.5f, 1f)] float newStanceStartN = 0.94f; // 2 撃目 110 コマの 103 コマ目（納めて止まっている所。157 コマ版の 147.6 コマ目と同じ所）

    [Header("連打で 3 撃目: 2 撃目の納刀を早回しして、納めてから抜く（2026-10-11 自分「1で」）")]
    [Tooltip("オン: 2 撃目の途中のクリックで、すぐ 3 撃目へ飛ばず、受付の時間（newComboGate.y）から納刀を早回しで見せ、納まったら抜く（居合いは鞘から）。\n"
        + "オフ: 前のとおり、受付の時間で 3 撃目へ溶かして移る（刀は鞘に戻らず、振り上げた所から抜き付けへ流れる）。")]
    [SerializeField] bool newChainQuickNoto = true;
    [Tooltip("早回しの倍率: 刀を鯉口へ運ぶ所・納まって止まる所")]
    [SerializeField, Range(1f, 4f)] float quickNotoSpeed = 3f;
    [Tooltip("早回しの倍率: 峰を鯉口に合わせる所・差し込む所（速すぎるとガチャっと見える）")]
    [SerializeField, Range(1f, 4f)] float quickNotoInsertSpeed = 2f;
    [Tooltip("合わせ・差し込みの区間（2 撃目の正規化時間）。110 コマの 72〜98 コマ")]
    [SerializeField] Vector2 quickNotoInsertN = new Vector2(0.655f, 0.891f);
    bool quickNotoActive;

    // 剣筋は武器共通の仕組みへ移した（ItemData.slashArcProfile → WeaponSlashArcDriver。2026-10-11）。刀は色だけ渡す（ISlashArcTint）
    public bool TryGetSlashArcTint(out Color tint)
    {
        Look look = looks != null && looks.Length > 0 ? looks[Mathf.Clamp((int)rarity, 0, looks.Length - 1)] : null;
        tint = look != null ? look.edge : slashTint;
        tint.a = 1f;
        return true;
    }

    SimplePlayerController mover;
    bool chainPending;
    int chainPendingStage = -1;

    /// <summary>
    /// 次の段へ移るのは振り抜いて止まってから（受付を遅くした）。でも押したのはもっと前でも覚えておく:
    /// 振っている途中のクリックを、移れる時刻まで毎フレーム入れ直す（本体の入力の覚え時間 0.28 秒では、2 撃目の 0.4 秒に届かない）
    /// </summary>
    void TickChainInput(int stage, bool pressed, bool held)
    {
        if (stage < 0 || (chainPending && stage != chainPendingStage))
        {
            chainPending = false;
            chainPendingStage = -1;
        }
        if (stage >= 0 && pressed && !holding && Time.time >= clearBufferUntil)
        {
            chainPending = true;
            chainPendingStage = stage;
        }
        // 長押し（2026-10-11 自分「長押しだと 3 連撃目が出ない」）: 2 撃目は本体の受付を閉じている（連打の納刀）ので、
        // 本体の「押し続けで次の段」が効かない。当たりが出たあとも押し続けていれば、クリックと同じに扱う
        if (newChainQuickNoto && stage == 1 && held && !pressed && !chainPending && !holding
            && Time.time >= clearBufferUntil && owner.ActiveAttackNormalizedTime >= TimingHitMin(1))
        {
            chainPending = true;
            chainPendingStage = 1;
        }
        if (chainPending)
            owner.RequestAttack();
        // 2 撃目は全長 3 秒（等倍）。攻撃の長さの上限（2.6 秒）で納刀が切られないようにする
        if (stage == 1)
            owner.KeepAttackMotionAlive();
    }
    /// <summary>
    /// 連打で 3 撃目: 2 撃目の途中で押されていたら、受付の時間（振り抜いて止まった所）から納刀を早回しする。
    /// 納まったら下の「構え」に入り、iaiQueued で構えた瞬間に抜く。形は 2 撃目の納刀のまま（反りに沿った差し込み）なので、刀は鞘からはみ出ない
    /// </summary>
    void TickQuickNoto(int stage)
    {
        bool want = newChainQuickNoto && stage == 1 && chainPending && chainPendingStage == 1 && !stanceRequested;
        if (want)
        {
            iaiQueued = true;
            float n = owner.ActiveAttackNormalizedTime;
            if (n >= TimingComboGate(1))
            {
                float sp = (n >= quickNotoInsertN.x && n < quickNotoInsertN.y) ? quickNotoInsertSpeed : quickNotoSpeed;
                owner.SetAttackAnimHoldScale(sp);
                if (!quickNotoActive)
                    Log("連打: 納刀を早回しして、納めてから抜く");
                quickNotoActive = true;
            }
            return;
        }
        if (quickNotoActive)
        {
            quickNotoActive = false;
            // 構えに入った（構えが速さを 0 にする）とき以外は、速さを戻す（回避で切れたときなど）
            if (!stanceRequested && owner.AttackAnimHoldScale > 1.01f)
                owner.SetAttackAnimHoldScale(1f);
        }
    }

    bool iaiQueued;
    bool queuedRelease;
    float clearBufferUntil = -1f;

    bool UsesNewClips
    {
        get
        {
            var w = owner != null ? owner.EquippedWeaponData : null;
            return w != null && w.attackClip1 != null && w.attackClip1.name.StartsWith("hero_katana_");
        }
    }

    /// <summary>刀のデータ（ItemData.comboTiming = ComboTiming_Katana）があるとき。2026-10-11 からタイミングはデータ側</summary>
    WeaponComboTiming DataTiming => owner != null && owner.EquippedWeaponData != null ? owner.EquippedWeaponData.comboTiming : null;
    float TimingComboGate(int stage) { var s = DataTiming != null ? DataTiming.Get(stage) : null; return s != null ? s.comboGate : newComboGate[stage]; }
    float TimingHitMin(int stage) { var s = DataTiming != null ? DataTiming.Get(stage) : null; return s != null ? s.hitWindow.x : (stage == 0 ? newHitWindow1.x : stage == 1 ? newHitWindow2.x : newHitWindow3.x); }

    [Header("ダッシュ攻撃（2026-10-12）")]
    [Tooltip("オン: 走りながらの初撃（ダッシュ攻撃）を、共通の突きではなく 3 撃目の居合いにする（自分「今地味すぎる」）")]
    [SerializeField] bool dashAttackUsesIai = true;

    public bool TryGetDashAttackComboStage(out int comboStageIndex)
    {
        comboStageIndex = 2;
        return dashAttackUsesIai && UsesNewClips;
    }

    /// <summary>連打の早回し納刀の間は、本体には 2 撃目から次へ進ませない（受付を 1 ＝ 来ない時間にする）。</summary>
    public void ModifyStageTiming(int stage, ref float hitMin, ref float hitMax, ref float comboGate)
    {
        if (stage == 1 && newChainQuickNoto && UsesNewClips)
            comboGate = 1f;
    }

    void ApplyNewClipStageTiming()
    {
        if (!UsesNewClips) { owner.ClearStageTiming(); return; }
        if (DataTiming != null)
        {
            // 段ごとの値は武器のデータから（本体が入れる）。早回し納刀の上書きは ModifyStageTiming
            owner.RefreshWeaponComboTiming();
            owner.SetLockBeforeAttackStateEntered(true);
            Log("攻撃のタイミングを武器のデータ（" + DataTiming.name + "）から入れた");
            return;
        }
        owner.SetStageTiming(0, newHitWindow1.x, newHitWindow1.y, newComboGate.x);
        // 2 撃目（逆袈裟→納刀）: 攻撃を押していれば当たった直後にすぐ 3 撃目（居合い）へ（2026-10-10 自分「3 段目もすぐに発動」）。
        // それ以外（スキルなど）では切れず、回避でだけ切れる（同日「納刀キャンセルは回避だけ」）
        // 連打の納刀（newChainQuickNoto）のときは、本体には 2 撃目から次へ進ませない（受付を 1 ＝ 来ない時間にする）。
        // 3 撃目へは KatanaFx が納刀を早回しして、納まったら構えの流れで抜く。押されたクリックは毎フレーム入れ直すので、移動への切り替え（AttackFollow）も起きない
        owner.SetStageTiming(1, newHitWindow2.x, newHitWindow2.y, newChainQuickNoto ? 1f : newComboGate.y);
        owner.SetStageDodgeOnlyCancel(1, true);
        owner.SetStageTiming(2, newHitWindow3.x, newHitWindow3.y, newComboGate.z);
        owner.SetStageSwingStart(0, newSwingStart.x);
        owner.SetStageSwingStart(1, newSwingStart.y);
        owner.SetStageSwingStart(2, newSwingStart.z);
        owner.SetStageLungeScale(0, newLungeScale.x);
        owner.SetStageLungeScale(1, newLungeScale.y);
        owner.SetStageLungeScale(2, newLungeScale.z);
        owner.SetStageLungeAccelerationScale(0, newLungeAccelScale.x);
        owner.SetStageLungeAccelerationScale(1, newLungeAccelScale.y);
        owner.SetStageLungeAccelerationScale(2, newLungeAccelScale.z);
        owner.SetStageLungeDurationScale(0, newLungeDurationScale.x);
        owner.SetStageLungeDurationScale(1, newLungeDurationScale.y);
        owner.SetStageLungeDurationScale(2, newLungeDurationScale.z);
        owner.SetStageStepDustDisabled(2, !newStage3StepDust);
        owner.SetLockBeforeAttackStateEntered(true);   // 待機から出す 1 撃目の踏み込みが打ち切られないように
        Log("新しいクリップの段ごとの当たり窓と受付を設定した");
    }
    bool usingNewIaiClip;

    void ChooseIaiTiming()
    {
        AnimationClip c3 = owner != null && owner.EquippedWeaponData != null ? owner.EquippedWeaponData.attackClip3 : null;
        usingNewIaiClip = c3 != null && !string.IsNullOrEmpty(newIaiClipPrefix) && c3.name.StartsWith(newIaiClipPrefix);
        if (usingNewIaiClip)
        {
            curSlashN = newSlashN; curStanceHoldN = newStanceHoldN; curDrawStartN = 0f; // 早回しする「納刀の部分」はない
            curMagicFromN = 0f; curMagicUntilN = newMagicCutUntilN;
        }
        else
        {
            curSlashN = slashN; curStanceHoldN = stanceHoldN; curDrawStartN = drawStartN;
            curMagicFromN = magicCutFromN; curMagicUntilN = magicCutUntilN;
        }
        Log("居合いの時間配分: " + (usingNewIaiClip ? "テスト版クリップ " + c3.name : "前のクリップ"));
    }

    void BeginIai()
    {
        ChooseIaiTiming();
        iaiFired = false;
        lastN = -1f;
        holding = false;
        if (stanceRequested && HasStance && !usingNewIaiClip)   // 新しいクリップは納刀が 2 撃目の中にある
            Play(sheatheSfx, sheatheSfxVolume); // 鞘に納める音。止めるのは溜めの姿勢に来てから
    }

    void EndIai()
    {
        ReleaseHold("3 段目が終わった");
        stanceRequested = false;
    }

    void TickIai(bool pressed)
    {
        float n = owner.ActiveAttackNormalizedTime;
        if (n < 0f)
            return;
        if (lastN >= 0f && n + 0.2f < lastN)
            iaiFired = false; // 巻き戻った＝別の 3 段目に切り替わった
        lastN = n;

        // ---- 3 クリック目からの居合い（構えなし）: 納刀・構えの部分は早回しして、すぐ抜く
        if (!stanceRequested && !iaiFired && n < curDrawStartN)
            owner.SetAttackAnimHoldScale(quickDrawSpeed);
        else if (!stanceRequested && !holding && owner.AttackAnimHoldScale > 1.01f)
            owner.SetAttackAnimHoldScale(1f);

        // ---- 構え: 溜めの姿勢で止める
        if (stanceRequested && !holding && !iaiFired && n >= curStanceHoldN)
        {
            holding = true;
            holdStartedAt = Time.time;
            owner.SetAttackAnimHoldScale(stanceHoldSpeed);
            SetSheathed(true);
            Log("鞘に納めて構えた");
        }

        if (holding)
        {
            // 構えている間は攻撃の長さの上限（安全装置）で切られないようにする
            owner.KeepAttackMotionAlive();
            if (queuedRelease)
            {
                // 連打（納刀中のクリック）: 構えた瞬間に抜く。連打の 3 撃目なので踏み込みは止めない（前へ出ながら抜く）
                queuedRelease = false;
                ReleaseHold("納刀中のクリック");
                clearBufferUntil = Time.time + 0.3f;
                return;
            }
            // 構えに入るときの「3 段目の踏み込み」（約 2.5m）で、止まったまま前へ滑っていた（納刀のあとの謎の前進）。構えの間は踏み込まない
            if (mover == null) mover = owner.GetComponent<SimplePlayerController>();
            if (mover != null) mover.CancelAttackLunge();
            if (IsMoving())
            {
                // 動いたら構えを解く（居合いは打たない）。歩きながらの構えはいったんやめた（2026-10-10 自分「一回移動しながらを消そう」）
                ReleaseHold("移動");
                owner.CancelAttackForSkill();
                return;
            }
            EnemyRangedProjectile incoming = HasMagicCut ? FindIncoming(stanceCounterReach) : null;
            if (incoming != null)
            {
                // 見えた瞬間に抜く。届く前に斬らないと間に合わないので、ここで斬り落とす
                CutProjectile(incoming, incoming.BladeCutProbePosition);
                ReleaseHold("魔法が来た");
            }
            else if (pressed)
            {
                // 構えて待ってから抜くとき、構えの間に止めていた 3 撃目の踏み込みをやり直す（敵の方へ向き直って前へ出る）
                // （2026-10-11 自分「納刀した後数秒待って 3 撃目打っても前に進まない」）
                if (mover != null) mover.QueueAttackFacingAssistFromMeleeInput();
                ReleaseHold("クリック");
                clearBufferUntil = Time.time + 0.3f;   // このクリックは居合いに使った。次の 1 撃目に持ち越さない（実行順に関係なく数フレーム捨てる）
            }
            else if (stanceSeconds > 0f && Time.time - holdStartedAt >= stanceSeconds)
                ReleaseHold("構えの時間が過ぎた");
            return;
        }

        // ---- 魔断: 柄に手を掛けてから振り抜くまで、届く魔法は斬る
        if (HasMagicCut && n >= curMagicFromN && n <= curMagicUntilN)
            CutIncomingInReach();

        // ---- 斬撃が飛ぶ
        if (!iaiFired && n >= curSlashN)
        {
            iaiFired = true;
            PlayRandom(iaiSfx, iaiSfxVolume);
            if (HasSlash)
                FireSlash();
        }
    }

    void ReleaseHold(string reason)
    {
        if (!holding)
        {
            if (owner != null && owner.AttackAnimHoldScale < 0.99f)
                owner.SetAttackAnimHoldScale(1f);
            return;
        }
        holding = false;
        stanceRequested = false;
        SetSheathed(false);
        if (owner != null)
            owner.SetAttackAnimHoldScale(1f);
        Log("構えを解いた（" + reason + "）");
    }

    // ================================================================== 飛ぶ斬撃

    void FireSlash()
    {
        if (slashPrefab == null || owner == null)
            return;

        Transform anchor = owner.transform;
        Vector3 dir = anchor.forward;
        dir.y = 0f;
        dir = dir.sqrMagnitude < 1e-6f ? Vector3.forward : dir.normalized;
        Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 pos = anchor.position + rot * slashSpawnLocal;

        PlayerSwordQiProjectile p = Instantiate(slashPrefab, pos, rot);
        if (p == null)
            return;
        p.transform.localScale *= slashScale;
        float damage = (stats != null ? Mathf.Max(0f, stats.Attack) : 10f) * slashDamageMultiplier;
        p.Launch(owner.transform, dir, damage, slashSpeed, slashLifetime);
        TintSlash(p.gameObject);
        liveSlashes.Add(p.transform);
        SlashCount++;
        Log("斬撃を飛ばした dmg=" + damage.ToString("F1"));
    }

    void TintSlash(GameObject go)
    {
        // 剣気のプレハブには、元のシェーダーが失われてピンクに出る部品がある（Flying 系のマテリアル）。
        // 刀の斬撃ではそれを隠す（エアースラッシュ側の直しは別）
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            // 水たまり（剣気の水版の名残）は刀には合わないので出さない
            if (r.name.StartsWith("Puddle") || r.name.StartsWith("Falling Droplets"))
            {
                r.enabled = false;
                continue;
            }
            foreach (var m in r.sharedMaterials)
                if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader")
                {
                    r.enabled = false;
                    break;
                }
        }

        if (rarity < ItemRarity.Legendary)
            return;
        foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            ParticleSystem.MinMaxGradient c = main.startColor;
            c.color = MultiplyKeepAlpha(c.color, slashTint);
            c.colorMin = MultiplyKeepAlpha(c.colorMin, slashTint);
            c.colorMax = MultiplyKeepAlpha(c.colorMax, slashTint);
            main.startColor = c;
        }
        foreach (var tr in go.GetComponentsInChildren<TrailRenderer>(true))
        {
            tr.startColor = MultiplyKeepAlpha(tr.startColor, slashTint);
            tr.endColor = MultiplyKeepAlpha(tr.endColor, slashTint);
        }
    }

    static Color MultiplyKeepAlpha(Color a, Color tint) => new Color(a.r * tint.r, a.g * tint.g, a.b * tint.b, a.a);

    /// <summary>飛んでいる斬撃が、通った所の魔法の弾を斬る。</summary>
    void TickLiveSlashes()
    {
        if (liveSlashes.Count == 0)
            return;
        for (int i = liveSlashes.Count - 1; i >= 0; i--)
        {
            Transform s = liveSlashes[i];
            if (s == null)
            {
                liveSlashes.RemoveAt(i);
                continue;
            }
            if (!HasMagicCut)
                continue;
            EnemyRangedProjectile.CopyActiveThreats(s_threats);
            for (int k = 0; k < s_threats.Count; k++)
            {
                EnemyRangedProjectile t = s_threats[k];
                if (t == null)
                    continue;
                Vector3 p = t.BladeCutProbePosition;
                if ((p - s.position).sqrMagnitude <= slashCutRadius * slashCutRadius)
                    CutProjectile(t, p);
            }
        }
    }

    // ================================================================== 魔断

    Vector3 CutCenter => owner.transform.position + Vector3.up * cutCenterHeight;

    Vector3 FlatForward
    {
        get
        {
            Vector3 f = owner.transform.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Vector3.forward : f.normalized;
        }
    }

    /// <summary>こちらへ向かってきていて reach の内側にいる弾（一番近いもの）。</summary>
    EnemyRangedProjectile FindIncoming(float reach)
    {
        EnemyRangedProjectile.CopyActiveThreats(s_threats);
        Vector3 center = CutCenter;
        EnemyRangedProjectile best = null;
        float bestD = float.MaxValue;
        for (int i = 0; i < s_threats.Count; i++)
        {
            EnemyRangedProjectile t = s_threats[i];
            if (t == null || IsOwnProjectile(t))
                continue;
            Vector3 p = t.BladeCutProbePosition;
            Vector3 to = center - p;
            float d = to.magnitude;
            if (d > reach)
                continue;
            Vector3 v = t.BladeCutVelocity;
            if (v.sqrMagnitude > 1e-4f && Vector3.Dot(to, v) <= 0f && d > cutReach)
                continue; // 離れていく弾（すぐそばなら斬る）
            if (d < bestD)
            {
                best = t;
                bestD = d;
            }
        }
        return best;
    }

    void CutIncomingInReach()
    {
        EnemyRangedProjectile.CopyActiveThreats(s_threats);
        if (s_threats.Count == 0)
            return;

        Vector3 center = CutCenter;
        Vector3 fwd = FlatForward;
        float dt = Mathf.Max(Time.deltaTime, 1f / 60f);
        float cosArc = Mathf.Cos(cutHalfArcDegrees * Mathf.Deg2Rad);
        for (int i = 0; i < s_threats.Count; i++)
        {
            EnemyRangedProjectile t = s_threats[i];
            if (t == null || IsOwnProjectile(t))
                continue;
            Vector3 p0 = t.BladeCutProbePosition;
            Vector3 p1 = p0 + t.BladeCutVelocity * (dt * lookaheadFrames);
            Vector3 closest = ClosestPointOnSegment(p0, p1, center);
            if ((closest - center).sqrMagnitude > cutReach * cutReach)
                continue;
            Vector3 from = p0 - center;
            from.y = 0f;
            if (from.sqrMagnitude > 1e-4f && Vector3.Dot(from.normalized, fwd) < cosArc)
                continue;
            CutProjectile(t, closest);
        }
    }

    bool IsOwnProjectile(EnemyRangedProjectile t) =>
        t.DealerRoot != null && owner != null && t.DealerRoot == owner.transform.root;

    void CutProjectile(EnemyRangedProjectile t, Vector3 point)
    {
        if (t == null)
            return;
        t.CutByBlade(point);
        CutCount++;

        if (cutVfxPrefab != null)
        {
            Vector3 n = point - (owner != null ? CutCenter : transform.position);
            Quaternion rot = n.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(n.normalized, Vector3.up) : Quaternion.identity;
            GameObject vfx = VfxPrefabUtility.Instantiate(cutVfxPrefab, point, rot);
            if (vfx != null)
            {
                vfx.transform.localScale *= cutVfxScale;
                Destroy(vfx, 1.5f);
            }
        }
        if (cutSfxClips != null && cutSfxClips.Length > 0)
        {
            AudioClip c = cutSfxClips[Random.Range(0, cutSfxClips.Length)];
            if (c != null)
                CombatOneShotAudio.PlayAtPoint(c, point, cutSfxVolume, 0.95f, 1.08f);
        }
        GameplayCameraShake.Impulse(0.08f, 0.1f, 30f, 1.2f);
        Log("魔法を斬った（" + CutCount + " 発目）");
    }

    static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-8f)
            return a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return a + ab * t;
    }

    // ================================================================== 音・ログ

    void Play(AudioClip c, float volume)
    {
        if (c != null && volume > 0f && owner != null)
            CombatOneShotAudio.PlayAtPoint(c, owner.transform.position + Vector3.up, volume, 0.97f, 1.03f);
    }

    void PlayRandom(AudioClip[] clips, float volume)
    {
        if (clips == null || clips.Length == 0)
            return;
        Play(clips[Random.Range(0, clips.Length)], volume);
    }

    readonly System.Text.StringBuilder history = new System.Text.StringBuilder();

    /// <summary>確認用: 直近の出来事（時刻つき）。</summary>
    public string History => history.ToString();

    void Log(string msg)
    {
        LastLog = msg;
        history.Append(Time.time.ToString("F2")).Append(' ').Append(msg).Append('\n');
        if (history.Length > 3000)
            history.Remove(0, history.Length - 2000);
        if (logEvents)
            Debug.Log("[KatanaFx] " + msg, this);
    }
}
