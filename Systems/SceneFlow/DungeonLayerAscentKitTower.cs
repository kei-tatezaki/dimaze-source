using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 層上昇演出の「石の塔」。<see cref="DungeonLayerAscentStage3D"/> が岩の塔の代わりに組む。
///
/// <para>
/// 塔はダンジョンと同じ石材の壁・柱・松明・床で、1 層 = 石壁の輪 1 段。
/// 中身は次元が狂っているので、窓の奥はうっすら紫に脈打つだけで何も見えない。
/// </para>
/// <para>
/// <b>松明は「もう通った層」と「これから着く層」にだけ灯る。</b>
/// クリアした層は最初から灯っていて、到達層はカメラが着いた瞬間に正面から円周に沿って点いていく。
/// まだ行っていない層は暗いまま。ボス層も火は消えているが、苔むした壁・二重の庇・尖塔と、窓から漏れる赤い光・薄い赤い霞で見分けられる。着くと赤い火が点く。
/// </para>
/// <para>
/// 本物のライトは使わない（URP のライトはカリングマスクを持たず、現場と混ざる）。
/// 松明の明かりは <c>DIMAZE/LayerAscentKitLit</c> が位置から式で計算する。
/// 層ごとの点灯状態はグローバル配列 <c>_AscentKitFloor</c> に毎フレーム流し込む。
/// </para>
/// </summary>
public sealed class DungeonLayerAscentKitTower
{
    public const int MaxFloors = 64;

    static readonly int FloorArrayId = Shader.PropertyToID("_AscentKitFloor");
    static readonly int FloorArrayBId = Shader.PropertyToID("_AscentKitFloorB");
    static readonly int KeyDirId = Shader.PropertyToID("_AscentKitKeyDir");
    static readonly int KeyColorId = Shader.PropertyToID("_AscentKitKeyColor");
    static readonly int SkyAmbId = Shader.PropertyToID("_AscentKitSkyAmb");
    static readonly int GroundAmbId = Shader.PropertyToID("_AscentKitGroundAmb");
    static readonly int RimColorId = Shader.PropertyToID("_AscentKitRimColor");
    static readonly int FogColorId = Shader.PropertyToID("_AscentKitFogColor");
    static readonly int FogParamsId = Shader.PropertyToID("_AscentKitFogParams");
    static readonly int TowerId = Shader.PropertyToID("_AscentKitTower");
    static readonly int TorchId = Shader.PropertyToID("_AscentKitTorch");
    static readonly int TorchColorId = Shader.PropertyToID("_AscentKitTorchColor");
    static readonly int BossColorId = Shader.PropertyToID("_AscentKitBossColor");
    static readonly int BrazierArrayId = Shader.PropertyToID("_AscentKitBrazier");
    static readonly int BrazierParamsId = Shader.PropertyToID("_AscentKitBrazierParams");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int SizeId = Shader.PropertyToID("_Size");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int WindowColorId = Shader.PropertyToID("_WindowColor");

    readonly DungeonLayerAscentStage3D.Settings _s;
    readonly LayerAscentKit _kit;
    readonly Transform _parent;
    readonly List<UnityEngine.Object> _owned;
    readonly Func<float, float> _localYForFloor;
    readonly Func<int, bool> _isBoss;
    readonly int _destinationFloor;

    readonly Vector4[] _floorState = new Vector4[MaxFloors];
    readonly Vector4[] _floorStateB = new Vector4[MaxFloors];
    readonly Vector4[] _braziers = new Vector4[8];
    readonly List<Vector3> _brazierLocal = new();
    readonly float[] _igniteStart = new float[MaxFloors];
    bool _destinationIgnited;
    float _ignitionTime = -1f;

    Material _flameMaterial;
    Material _windowMaterial;
    Material _breachMaterial;
    Material _haloMaterial;

    /// <summary>到達層の松明が点き始めた瞬間に呼ばれる（音を鳴らすなど）。</summary>
    public event Action DestinationIgnited;

    public float Radius => _s.kitRadius;

    /// <summary>
    /// 形を決める乱数に使う階層番号（周期で畳む）。タイトルの無限ループ用。既定は畳まない。
    /// Build の前に設定する。
    /// </summary>
    public Func<int, int> ShapeFloor { get; set; } = f => f;

    /// <summary>0 より大きいと形をこの層数ごとに繰り返す（先細りなし・足元なし・浮遊片も周期）。Build の前に設定する。</summary>
    public int PeriodFloors { get; set; }

    /// <summary>ON で全部の層の松明を最初から灯す（点火の演出はしない）。タイトル用。</summary>
    public bool AllLit { get; set; }

    bool Periodic => PeriodFloors > 0;

    /// <summary>
    /// 炎・窓・霞が読む層の番号（0 始まり）。周期の塔では畳んだ番号にする。
    /// 揺らぎの位相がこの番号で決まるので、畳まないと継ぎ目で窓の明るさが跳ぶ。
    /// </summary>
    int StateIndex(int floor) => (Periodic ? ShapeFloor(floor) : floor) - 1;

    /// <summary>キーライトの向き（光が来る方向）。null なら kitKeyLightEuler。外の景色の太陽に合わせるのに使う。</summary>
    public Vector3? KeyDirectionOverride { get; set; }

    public DungeonLayerAscentKitTower(
        DungeonLayerAscentStage3D.Settings settings,
        LayerAscentKit kit,
        Transform parent,
        List<UnityEngine.Object> owned,
        Func<float, float> localYForFloor,
        Func<int, bool> isBoss,
        int destinationFloor)
    {
        _s = settings;
        _kit = kit;
        _parent = parent;
        _owned = owned;
        _localYForFloor = localYForFloor;
        _isBoss = isBoss;
        _destinationFloor = destinationFloor;
    }

    /// <summary>部品が全部そろっているか。欠けていれば従来の岩の塔で組む。</summary>
    public static bool IsUsable(LayerAscentKit kit) =>
        kit != null && kit.wallMesh != null && kit.pillarMesh != null && kit.ledgeMesh != null
        && kit.wallMaterial != null && kit.pillarMaterial != null && kit.ledgeMaterial != null;

    // ---------------------------------------------------------------- 構築

    public void Build(int fromFloor, int toFloor, Texture2D flameTexture)
    {
        if (_kit.flameMaterial != null)
        {
            _flameMaterial = new Material(_kit.flameMaterial);
            _flameMaterial.SetTexture(BaseMapId, flameTexture);
            _owned.Add(_flameMaterial);
        }

        if (_kit.windowMaterial != null)
        {
            _windowMaterial = new Material(_kit.windowMaterial);
            _windowMaterial.SetTexture(BaseMapId, flameTexture);
            _windowMaterial.SetColor(WindowColorId, _s.kitWindowColor);
            _owned.Add(_windowMaterial);

            _breachMaterial = new Material(_windowMaterial);
            _owned.Add(_breachMaterial);
        }

        if (_kit.flameMaterial != null)
        {
            _haloMaterial = new Material(_kit.flameMaterial);
            _haloMaterial.SetTexture(BaseMapId, BuildHaloTexture(64));
            _haloMaterial.SetVector("_Flip", new Vector4(1f, 1f, 0f, 0f)); // 霞は連番を使わない
            _owned.Add(_haloMaterial);
        }

        var flames = new List<Vector3>();
        var flameUv1 = new List<Vector2>();
        var windows = new List<Vector3>();
        var windowUv1 = new List<Vector2>();
        var breaches = new List<Vector3>();
        var breachUv1 = new List<Vector2>();
        var halos = new List<Vector3>();
        var haloUv1 = new List<Vector2>();

        for (int floor = Mathf.Max(1, fromFloor); floor <= toFloor; floor++)
        {
            BuildFloor(floor, flames, flameUv1, windows, windowUv1, breaches, breachUv1);
            halos.Add(Vector3.up * (_localYForFloor(floor) + _s.floorHeight * 0.5f));
            haloUv1.Add(new Vector2(-200f, StateIndex(floor)));
        }

        BuildFragments(Mathf.Max(1, fromFloor), toFloor);
        // 周期の塔（タイトル）は足元を作らない。1 層の下にだけある物は継ぎ目で消えて見えるため。
        if (!Periodic)
            BuildFoundation();

        if (_flameMaterial != null && flames.Count > 0)
            BuildBillboards("TorchFlames", flames, flameUv1, _flameMaterial);
        if (_windowMaterial != null && windows.Count > 0)
            BuildBillboards("WindowGlow", windows, windowUv1, _windowMaterial);
        if (_breachMaterial != null && breaches.Count > 0)
            BuildBillboards("BreachGlow", breaches, breachUv1, _breachMaterial);
        if (_haloMaterial != null && halos.Count > 0)
            BuildBillboards("FloorHalo", halos, haloUv1, _haloMaterial);

        for (int i = 0; i < MaxFloors; i++)
        {
            int floor = i + 1;
            bool boss = _isBoss(floor);
            // ボス層も同じ決まり（通った層と着く層だけ灯る）。まだ行っていないボス層は火を消したまま、
            // 苔むした壁・二重の庇・尖塔・窓から漏れる赤い光と薄い赤い霞で見分けさせる。
            float lit = AllLit || floor < _destinationFloor ? 1f : 0f;
            _floorState[i] = new Vector4(lit, FloorRotation(floor), 0f, boss ? 1f : 0f);
            _floorStateB[i] = new Vector4(RadiusForFloor(floor) + 1.5f + _s.kitFlameOut, 0f, 0f, 0f);
        }
    }

    float FloorRotation(int floor)
    {
        // 層ごとに窓と柱の並びを少しずつ回す。全部そろうと塔に縦の継ぎ目が入って見える。
        int step = Mathf.Abs(ShapeFloor(floor) * 7 + 3) % 3;
        return step * Mathf.PI * 2f / Mathf.Max(6, _s.kitSegments);
    }

    float RadiusForFloor(int floor)
    {
        float taper = Periodic ? 1f : Mathf.Lerp(1f, _s.kitTaperMinScale, Mathf.Clamp01((floor - 1f) / Mathf.Max(1f, _s.taperOverFloors)));
        // 根元は張り出させる。同じ太さの輪が積まれているだけだと円筒にしか見えない。
        float flare = floor <= 1 ? 1.22f : floor == 2 ? 1.1f : 1f;
        // 層ごとに少しだけ太さを変える（±4%）。ボス層は一回り太い。
        float wobble = 1f + (Hash01(ShapeFloor(floor), 31) - 0.5f) * 0.08f;
        float boss = _isBoss(floor) ? 1.08f : 1f;
        return _s.kitRadius * taper * flare * wobble * boss;
    }

    /// <summary>ボス層以外の壁。半分は基本の石、残りは別の石を層ごとに混ぜる（隣の層と同じにはしない）。</summary>
    Material WallMaterialForFloor(int floor)
    {
        Material[] variants = _kit.wallVariantMaterials;
        if (variants == null || variants.Length == 0 || floor <= 1)
            return _kit.wallMaterial;

        int pick = Mathf.FloorToInt(Hash01(ShapeFloor(floor), 41) * (variants.Length * 2));
        int prev = floor - 1 > 1 && !_isBoss(floor - 1) ? Mathf.FloorToInt(Hash01(ShapeFloor(floor - 1), 41) * (variants.Length * 2)) : -1;
        if (pick == prev && pick < variants.Length)
            pick = variants.Length; // 隣と同じ別の石が続くなら基本の石に戻す
        return pick < variants.Length && variants[pick] != null ? variants[pick] : _kit.wallMaterial;
    }

    static float Hash01(int a, int salt)
    {
        unchecked
        {
            uint h = (uint)(a * 374761393 + salt * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    void BuildFloor(int floor, List<Vector3> flames, List<Vector2> flameUv1, List<Vector3> windows, List<Vector2> windowUv1,
        List<Vector3> breaches, List<Vector2> breachUv1)
    {
        bool boss = _isBoss(floor);
        int seg = Mathf.Max(6, _s.kitSegments);
        float R = RadiusForFloor(floor);
        float baseY = _localYForFloor(floor);
        float h = _s.floorHeight;
        float yScale = h / 4f;
        float rot = FloorRotation(floor);
        float wallWidthScale = 2f * Mathf.PI * R / seg / 2.04f;
        int torchEvery = Mathf.Max(1, _s.kitTorchEvery);
        int windowEvery = Mathf.Max(2, _s.kitWindowEvery);

        var walls = new List<CombineInstance>();
        var pillars = new List<CombineInstance>();
        var torches = new List<CombineInstance>();
        var ledges = new List<CombineInstance>();
        var loose = new List<CombineInstance>();

        // 崩れた所。壁が数枚抜けて、奥から狂った中身の紫が漏れる。抜けた壁はそばに浮いている。
        int sf = ShapeFloor(floor);
        bool hasBreach = !boss && floor > 1 && Hash01(sf, 7) < _s.kitBreachChance;
        int breachStart = Mathf.FloorToInt(Hash01(sf, 11) * seg);
        int breachLength = 2 + Mathf.FloorToInt(Hash01(sf, 13) * 3f);

        for (int i = 0; i < seg; i++)
        {
            float a = rot + i * Mathf.PI * 2f / seg;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Quaternion q = Quaternion.LookRotation(d);

            bool isTorch = i % torchEvery == 0;
            bool isWindow = !isTorch && i % windowEvery == windowEvery / 2 + 1;
            bool isBreach = hasBreach && ((i - breachStart + seg) % seg) < breachLength;

            if (isBreach)
            {
                walls.Add(Ci(_kit.wallMesh, d * (R - 2.8f) + Vector3.up * baseY, q, new Vector3(wallWidthScale * 0.95f, yScale, 1f)));
                breaches.Add(d * (R - 0.8f) + Vector3.up * (baseY + h * 0.5f));
                breachUv1.Add(new Vector2(-100f, StateIndex(floor)));

                // 剥がれた壁が外へ漂い出している。
                float drift = 2.5f + Hash01(sf * 37 + i, 17) * 4f;
                Vector3 p = d * (R + drift) + Vector3.up * (baseY + h * (0.2f + 0.6f * Hash01(sf * 37 + i, 19)));
                Quaternion tilt = q * Quaternion.Euler(
                    (Hash01(sf * 37 + i, 23) - 0.5f) * 70f, (Hash01(sf * 37 + i, 29) - 0.5f) * 60f, (Hash01(sf * 37 + i, 31) - 0.5f) * 90f);
                loose.Add(Ci(_kit.wallMesh, p, tilt, new Vector3(wallWidthScale, yScale * 0.45f, 1f)));
            }
            else if (isWindow)
            {
                // 窓。壁を一枚抜いて、奥に引っ込めた壁を立てる（抜いたままだと塔の向こうの空が透ける）。
                walls.Add(Ci(_kit.wallMesh, d * (R - 1.3f) + Vector3.up * baseY, q, new Vector3(wallWidthScale * 1.05f, yScale, 1f)));
                windows.Add(d * (R - 0.4f) + Vector3.up * (baseY + h * 0.42f));
                windowUv1.Add(new Vector2(-100f, StateIndex(floor)));
            }
            else
            {
                walls.Add(Ci(_kit.wallMesh, d * R + Vector3.up * baseY, q, new Vector3(wallWidthScale * 1.04f, yScale, 1f)));
            }

            if (isTorch)
            {
                float pillarH = boss ? yScale * 1.45f : yScale;
                pillars.Add(Ci(_kit.pillarMesh, d * (R + 0.6f) + Vector3.up * baseY, q, new Vector3(2.2f, pillarH, 2.2f)));

                if (_kit.torchMesh != null)
                {
                    float torchY = baseY + _s.kitTorchHeight;
                    torches.Add(Ci(_kit.torchMesh, d * (R + 1.5f) + Vector3.up * torchY, q, Vector3.one * 2f));
                    flames.Add(d * (R + 1.5f + _s.kitFlameOut) + Vector3.up * (torchY + _s.kitFlameUp));
                    flameUv1.Add(new Vector2(a, StateIndex(floor)));
                }
            }
        }

        // 各層の天井の庇。これが層の境目になる。ボス層は二重に張り出させて輪郭を変える。
        int ledgeCount = Mathf.Max(8, Mathf.RoundToInt(seg * 0.56f));
        for (int i = 0; i < ledgeCount; i++)
        {
            float a = rot + i * Mathf.PI * 2f / ledgeCount;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Quaternion q = Quaternion.LookRotation(d);
            float w = 2f * Mathf.PI * (R + 0.8f) / ledgeCount / 4f;
            ledges.Add(Ci(_kit.ledgeMesh, d * (R + 0.8f) + Vector3.up * (baseY + h - 0.1f), q, new Vector3(w * 1.08f, 1.5f, 0.9f)));
            if (boss)
            {
                if (i % 2 == 0)
                {
                    // 王冠のような尖塔。ボス層の輪郭だけ天辺が尖る。
                    pillars.Add(Ci(_kit.pillarMesh, d * (R + 1.6f) + Vector3.up * (baseY + h), q, new Vector3(1.1f, yScale * 0.75f, 1.1f)));
                }

                float w2 = 2f * Mathf.PI * (R + 2.2f) / ledgeCount / 4f;
                ledges.Add(Ci(_kit.ledgeMesh, d * (R + 2.2f) + Vector3.up * (baseY + 0.25f), q, new Vector3(w2 * 1.08f, 2.4f, 0.9f)));
            }
        }

        var go = new GameObject($"KitFloor_{floor}");
        go.transform.SetParent(_parent, false);

        Material wallMat = boss && _kit.bossWallMaterial != null ? _kit.bossWallMaterial : WallMaterialForFloor(floor);
        AddCombined(go.transform, "Walls", walls, wallMat);
        AddCombined(go.transform, "Pillars", pillars, _kit.pillarMaterial);
        if (_kit.torchMaterial != null)
            AddCombined(go.transform, "Torches", torches, _kit.torchMaterial);
        AddCombined(go.transform, "Ledges", ledges, _kit.ledgeMaterial);
        AddCombined(go.transform, "Loose", loose, wallMat);
    }

    /// <summary>浮島の上面（広場）の高さ（舞台ローカル）。カメラがこれより下へ潜らないようにするのに使う。</summary>
    public float GroundLocalY => _localYForFloor(1f) - _s.kitPlinthHeight;

    /// <summary>
    /// 塔の足元。1 層の下に二段の基壇を置き、その下は石畳の広場、広場の縁から下は岩の浮島になって雲海へ垂れ下がる。
    /// 外の景色（裂け目から見える世界）には浮島が浮かんでいるので、塔もその一つに立っている。
    /// </summary>
    void BuildFoundation()
    {
        if (_kit.rockMaterial == null && _kit.groundMaterial == null)
            return;

        var go = new GameObject("KitFoundation");
        go.transform.SetParent(_parent, false);

        float y1 = _localYForFloor(1f);
        float groundY = GroundLocalY;
        float R = RadiusForFloor(1);

        // --- 二段の基壇（1 層を載せる台）---
        var walls = new List<CombineInstance>();
        var ledges = new List<CombineInstance>();
        float upperH = _s.kitPlinthHeight * 0.6f;
        float lowerH = _s.kitPlinthHeight - upperH;
        AddRing(walls, ledges, R + 3.2f, y1 - upperH, upperH, 44);
        AddRing(walls, ledges, R + 6.6f, groundY, lowerH, 56);
        AddCombined(go.transform, "PlinthWalls", walls, _kit.wallMaterial);
        AddCombined(go.transform, "PlinthLedges", ledges, _kit.ledgeMaterial);

        // --- 広場（石畳）---
        float islandR = _s.kitIslandRadius;
        if (_kit.groundMaterial != null)
            AddMesh(go.transform, "Plaza", BuildPlazaMesh(groundY, islandR), _kit.groundMaterial);

        // --- 浮島の下側（岩肌）---
        if (_kit.rockMaterial != null)
            AddMesh(go.transform, "IslandUnderside", BuildUndersideMesh(groundY, islandR, _s.kitIslandDepth), _kit.rockMaterial);

        // --- 岩塊：縁のギザギザ、広場の瓦礫、島の下に浮く欠片 ---
        if (_kit.rockMaterial != null && _kit.boulderMeshes != null && _kit.boulderMeshes.Length > 0)
        {
            var rocks = new List<CombineInstance>();
            var random = new System.Random(5521);
            Mesh Pick() => _kit.boulderMeshes[random.Next(_kit.boulderMeshes.Length)];
            float Rand(float a, float b2) => Mathf.Lerp(a, b2, (float)random.NextDouble());

            for (int i = 0; i < 46; i++)
            {
                float a = i / 46f * Mathf.PI * 2f + Rand(-0.05f, 0.05f);
                // カメラの通り道（塔から 40m 前後）に掛からない大きさ・位置に収める。
                float r = islandR + Rand(-3f, 0.5f);
                float s = Rand(2.5f, 5.5f);
                rocks.Add(Ci(Pick(), new Vector3(Mathf.Cos(a) * r, groundY - s * 0.25f, Mathf.Sin(a) * r),
                    Quaternion.Euler(Rand(0, 360), Rand(0, 360), Rand(0, 360)), Vector3.one * s));
            }

            for (int i = 0; i < 18; i++)
            {
                float a = Rand(0, Mathf.PI * 2f);
                float r = Rand(R + 10f, islandR - 6f);
                float s = Rand(1.2f, 3f);
                rocks.Add(Ci(Pick(), new Vector3(Mathf.Cos(a) * r, groundY + s * 0.15f, Mathf.Sin(a) * r),
                    Quaternion.Euler(Rand(0, 360), Rand(0, 360), Rand(0, 360)), Vector3.one * s));
            }

            for (int i = 0; i < 16; i++)
            {
                float a = Rand(0, Mathf.PI * 2f);
                float r = Rand(10f, islandR * 1.2f);
                float s = Rand(2f, 6f);
                rocks.Add(Ci(Pick(), new Vector3(Mathf.Cos(a) * r, groundY - Rand(15f, _s.kitIslandDepth * 1.3f), Mathf.Sin(a) * r),
                    Quaternion.Euler(Rand(0, 360), Rand(0, 360), Rand(0, 360)), Vector3.one * s));
            }

            AddCombined(go.transform, "Boulders", rocks, _kit.rockMaterial);
        }

        BuildBraziers(go.transform, groundY, R);
    }

    /// <summary>
    /// 広場の篝火。月明かりだけだと石畳が青く平らに見えるので、台のまわりに暖かい光の溜まりを作る。
    /// 台はスタート部屋の火鉢（SR_Brazier）。炎はビルボード、明かりはシェーダーで式（ライトは置かない）。
    /// </summary>
    void BuildBraziers(Transform parent, float groundY, float towerR)
    {
        int count = Mathf.Clamp(_s.kitBrazierCount, 0, 8);
        if (count == 0)
            return;

        var stands = new List<CombineInstance>();
        var flames = new List<Vector3>();
        var flameUv1 = new List<Vector2>();
        float scale = _s.kitBrazierScale;
        float standTop = 1.52f * scale;

        for (int i = 0; i < count; i++)
        {
            // カメラが回り込むどの方位からも何本か見えるよう、等間隔に置く。
            float a = (i + 0.5f) / count * Mathf.PI * 2f;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 basePos = d * (towerR + _s.kitBrazierDistance) + Vector3.up * groundY;
            if (_kit.brazierMesh != null)
                stands.Add(Ci(_kit.brazierMesh, basePos, Quaternion.LookRotation(d), Vector3.one * scale));

            Vector3 flame = basePos + Vector3.up * (standTop + 0.35f * scale);
            flames.Add(flame);
            flameUv1.Add(new Vector2(-300f, 0f));
            _brazierLocal.Add(flame);
        }

        if (_kit.brazierMaterial != null)
            AddCombined(parent, "BrazierStands", stands, _kit.brazierMaterial);
        if (_flameMaterial != null)
            BuildBillboards("BrazierFlames", flames, flameUv1, _flameMaterial);
    }

    void AddRing(List<CombineInstance> walls, List<CombineInstance> ledges, float radius, float bottomY, float height, int seg)
    {
        float wScale = 2f * Mathf.PI * radius / seg / 2.04f;
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Quaternion q = Quaternion.LookRotation(d);
            walls.Add(Ci(_kit.wallMesh, d * radius + Vector3.up * bottomY, q, new Vector3(wScale * 1.05f, height / 4f, 1f)));
        }

        // 上面を張る（内側まで敷き詰めて、台の上が抜けないように）。
        for (float rr = radius + 0.4f; rr > 4f; rr -= 3.6f)
        {
            int n = Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * rr / 3.6f));
            float w = 2f * Mathf.PI * rr / n / 4f;
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                ledges.Add(Ci(_kit.ledgeMesh, d * (rr - 1.8f) + Vector3.up * (bottomY + height - 0.1f), Quaternion.LookRotation(d), new Vector3(w * 1.12f, 1.5f, 0.95f)));
            }
        }
    }

    void AddMesh(Transform parent, string name, Mesh mesh, Material material)
    {
        _owned.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    static float EdgeNoise(float a, int salt) =>
        Mathf.PerlinNoise(Mathf.Cos(a) * 1.7f + salt, Mathf.Sin(a) * 1.7f + salt * 0.37f);

    /// <summary>広場。縁は少しギザギザ。UV はワールドの m（4m で 1 枚）。</summary>
    static Mesh BuildPlazaMesh(float y, float radius)
    {
        const int seg = 72, rings = 6;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        v.Add(new Vector3(0, y, 0)); uv.Add(Vector2.zero);
        for (int r = 1; r <= rings; r++)
        {
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                float rr = radius * r / rings * (r == rings ? 0.9f + 0.2f * EdgeNoise(a, 3) : 1f);
                var p = new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
                v.Add(p); uv.Add(new Vector2(p.x, p.z) / 4f);
            }
        }

        for (int i = 0; i < seg; i++)
        {
            tri.Add(0); tri.Add(1 + (i + 1) % seg); tri.Add(1 + i);
        }

        for (int r = 1; r < rings; r++)
        {
            int a0 = 1 + (r - 1) * seg, b0 = 1 + r * seg;
            for (int i = 0; i < seg; i++)
            {
                int i1 = (i + 1) % seg;
                tri.Add(a0 + i); tri.Add(a0 + i1); tri.Add(b0 + i);
                tri.Add(a0 + i1); tri.Add(b0 + i1); tri.Add(b0 + i);
            }
        }

        var m = new Mesh { name = "AscentKit_Plaza" };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        return m;
    }

    /// <summary>浮島の下側。広場の縁から下へ、ごつごつ細りながら一点へ垂れ下がる岩の塊。</summary>
    static Mesh BuildUndersideMesh(float topY, float radius, float depth)
    {
        const int seg = 56, rings = 9;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        for (int r = 0; r <= rings; r++)
        {
            float t = r / (float)rings;
            float shrink = Mathf.Pow(1f - t, 1.35f);
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                float n = EdgeNoise(a, 3 + r * 11);
                float rr = radius * (r == 0 ? 0.9f + 0.2f * EdgeNoise(a, 3) : shrink * (0.75f + 0.5f * n));
                float yy = topY - depth * t * (0.85f + 0.3f * EdgeNoise(a, 7 + r));
                var p = new Vector3(Mathf.Cos(a) * rr, yy, Mathf.Sin(a) * rr);
                v.Add(p); uv.Add(new Vector2(i / (float)seg * radius * 0.6f, -yy / 4f));
            }
        }

        int row = seg + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int i = 0; i < seg; i++)
            {
                int a = r * row + i, b2 = a + row;
                tri.Add(a); tri.Add(a + 1); tri.Add(b2);
                tri.Add(a + 1); tri.Add(b2 + 1); tri.Add(b2);
            }
        }

        var m = new Mesh { name = "AscentKit_Underside" };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        return m;
    }

    /// <summary>塔から剥がれて宙に浮いている石壁と柱。中身の次元が狂っている気配。</summary>
    void BuildFragments(int fromFloor, int toFloor)
    {
        if (_s.kitFragmentCount <= 0)
            return;

        var random = new System.Random(9137);
        var walls = new List<CombineInstance>();
        var pillars = new List<CombineInstance>();

        // 周期の塔は 1 周期ぶんだけ散らして、同じ並びを上下に写す（継ぎ目で浮遊片が飛ばないように）。
        int copies = 1;
        float spanFrom = fromFloor, spanTo = toFloor + 1;
        int count = _s.kitFragmentCount;
        if (Periodic)
        {
            spanFrom = 1f;
            spanTo = 1f + PeriodFloors;
            copies = Mathf.CeilToInt((toFloor + 1f) / PeriodFloors) + 1;
            count = Mathf.Max(1, Mathf.RoundToInt(_s.kitFragmentCount * PeriodFloors / Mathf.Max(1f, toFloor + 1f - fromFloor)));
        }

        for (int i = 0; i < count; i++)
        {
            float floorPos = Mathf.Lerp(spanFrom, spanTo, (float)random.NextDouble());
            float a = (float)random.NextDouble() * Mathf.PI * 2f;
            // カメラが寄ったときに鼻先を塞がないよう、カメラの通り道（半径 40m 前後）より内側に収める。
            float r = _s.kitRadius + Mathf.Lerp(8f, Mathf.Min(_s.debrisSpread, 22f), Mathf.Sqrt((float)random.NextDouble()));
            var pos = new Vector3(Mathf.Cos(a) * r, _localYForFloor(floorPos), Mathf.Sin(a) * r);
            Quaternion q = Quaternion.Euler(
                (float)random.NextDouble() * 360f, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 360f);
            float s = Mathf.Lerp(0.5f, 1.2f, (float)random.NextDouble());
            bool isWall = random.NextDouble() < 0.7;

            for (int c = 0; c < copies; c++)
            {
                float fp = floorPos + c * PeriodFloors;
                if (Periodic && (fp < fromFloor || fp > toFloor + 1))
                    continue;
                Vector3 at = new Vector3(pos.x, _localYForFloor(fp), pos.z);
                if (isWall)
                    walls.Add(Ci(_kit.wallMesh, at, q, new Vector3(s, s * 0.6f, s)));
                else
                    pillars.Add(Ci(_kit.pillarMesh, at, q, new Vector3(s * 1.6f, s * 0.5f, s * 1.6f)));
            }
        }

        var go = new GameObject("KitFragments");
        go.transform.SetParent(_parent, false);
        AddCombined(go.transform, "Walls", walls, _kit.wallMaterial);
        AddCombined(go.transform, "Pillars", pillars, _kit.pillarMaterial);
    }

    static CombineInstance Ci(Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale) =>
        new() { mesh = mesh, transform = Matrix4x4.TRS(pos, rot, scale), subMeshIndex = 0 };

    void AddCombined(Transform parent, string name, List<CombineInstance> parts, Material material)
    {
        if (parts.Count == 0 || material == null)
            return;

        var mesh = new Mesh { name = "AscentKit_" + name, indexFormat = IndexFormat.UInt32 };
        mesh.CombineMeshes(parts.ToArray(), true, true);
        mesh.RecalculateBounds();
        _owned.Add(mesh);

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    void BuildBillboards(string name, List<Vector3> centers, List<Vector2> uv1, Material material)
    {
        var verts = new List<Vector3>(centers.Count * 4);
        var uv0 = new List<Vector2>(centers.Count * 4);
        var uvB = new List<Vector2>(centers.Count * 4);
        var tris = new List<int>(centers.Count * 6);

        for (int i = 0; i < centers.Count; i++)
        {
            int b = verts.Count;
            for (int k = 0; k < 4; k++)
            {
                verts.Add(centers[i]);
                uvB.Add(uv1[i]);
            }

            uv0.Add(new Vector2(-1f, -1f));
            uv0.Add(new Vector2(1f, -1f));
            uv0.Add(new Vector2(1f, 1f));
            uv0.Add(new Vector2(-1f, 1f));
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
            tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
        }

        var mesh = new Mesh { name = "AscentKit_" + name, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uvB);
        mesh.SetTriangles(tris, 0);
        // 頂点が全部中心に重なっているので、広げたあとの大きさぶん境界を膨らませておく（でないと視錐台で消える）。
        Bounds bounds = new Bounds(centers[0], Vector3.zero);
        for (int i = 1; i < centers.Count; i++)
            bounds.Encapsulate(centers[i]);
        bounds.Expand(8f);
        mesh.bounds = bounds;
        _owned.Add(mesh);

        var go = new GameObject(name);
        go.transform.SetParent(_parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    // ---------------------------------------------------------------- 毎フレーム

    /// <param name="altitude">今の高度（小数の階層番号）。</param>
    /// <param name="cameraAzimuth">カメラの方位（ラジアン、塔の軸から見た向き）。点火の起点に使う。</param>
    public void Tick(float altitude, float cameraAzimuth)
    {
        float now = Time.unscaledTime;

        if (AllLit)
        {
            PushGlobals();
            return;
        }

        if (!_destinationIgnited && altitude >= _destinationFloor - _s.kitIgniteLeadFloors)
        {
            _destinationIgnited = true;
            _ignitionTime = now;
            int di = _destinationFloor - 1;
            if (di >= 0 && di < MaxFloors)
            {
                Vector4 st = _floorState[di];
                st.z = cameraAzimuth;
                _floorState[di] = st;
            }

            DestinationIgnited?.Invoke();
        }

        if (_destinationIgnited)
        {
            int di = _destinationFloor - 1;
            if (di >= 0 && di < MaxFloors)
            {
                Vector4 st = _floorState[di];
                st.x = Mathf.Clamp01((now - _ignitionTime) / Mathf.Max(0.05f, _s.kitIgniteSeconds));
                _floorState[di] = st;
            }
        }

        PushGlobals();
    }

    void PushGlobals()
    {
        Vector3 axis = _parent.position;
        float baseY = axis.y + _localYForFloor(1f);

        Shader.SetGlobalVectorArray(FloorArrayId, _floorState);
        Shader.SetGlobalFloat("_AscentKitPeriod", Periodic ? PeriodFloors : 0f);
        Shader.SetGlobalVectorArray(FloorArrayBId, _floorStateB);
        for (int i = 0; i < _braziers.Length; i++)
        {
            if (i < _brazierLocal.Count)
            {
                Vector3 w = _parent.TransformPoint(_brazierLocal[i]);
                _braziers[i] = new Vector4(w.x, w.y, w.z, _s.kitBrazierIntensity);
            }
            else
            {
                _braziers[i] = Vector4.zero;
            }
        }

        Shader.SetGlobalVectorArray(BrazierArrayId, _braziers);
        Shader.SetGlobalVector(BrazierParamsId, new Vector4(_s.kitBrazierRange, 0f, 0f, 0f));
        Shader.SetGlobalVector(TowerId, new Vector4(axis.x, baseY, axis.z, _s.floorHeight));
        Shader.SetGlobalVector(TorchId, new Vector4(
            Mathf.Max(1, _s.kitSegments) / (float)Mathf.Max(1, _s.kitTorchEvery),
            _s.kitTorchHeight + _s.kitFlameUp,
            _s.kitTorchRange,
            _s.kitRadius + 1.5f + _s.kitFlameOut));

        Vector3 keyDir = KeyDirectionOverride ?? -(Quaternion.Euler(_s.kitKeyLightEuler) * Vector3.forward);
        Shader.SetGlobalVector(KeyDirId, keyDir.normalized);
        Shader.SetGlobalColor(KeyColorId, Lin(_s.kitKeyColor) * _s.kitKeyIntensity);
        Shader.SetGlobalColor(SkyAmbId, Lin(_s.kitSkyAmbient));
        Shader.SetGlobalColor(GroundAmbId, Lin(_s.kitGroundAmbient));
        Shader.SetGlobalColor(RimColorId, Lin(_s.kitRimColor) * _s.kitRimIntensity);
        Shader.SetGlobalColor(FogColorId, Lin(_s.kitFogColor));
        Shader.SetGlobalVector(FogParamsId, new Vector4(_s.kitFogStart, _s.kitFogEnd, _s.kitFogMax, 0f));
        Shader.SetGlobalColor(TorchColorId, Lin(_s.kitTorchColor) * _s.kitTorchIntensity);
        Shader.SetGlobalColor(BossColorId, Lin(_s.kitBossTorchColor) * _s.kitBossTorchIntensity);

        if (_flameMaterial != null)
        {
            _flameMaterial.SetVector(SizeId, new Vector4(_s.kitFlameSize.x, _s.kitFlameSize.y, 1f, 1f));
            _flameMaterial.SetFloat(IntensityId, _s.kitFlameIntensity);
        }

        if (_windowMaterial != null)
        {
            _windowMaterial.SetVector(SizeId, new Vector4(_s.kitWindowSize.x, _s.kitWindowSize.y, 1f, 1f));
            _windowMaterial.SetFloat(IntensityId, _s.kitWindowIntensity);
        }

        if (_breachMaterial != null)
        {
            _breachMaterial.SetVector(SizeId, new Vector4(_s.kitBreachGlowSize.x, _s.kitBreachGlowSize.y, 1f, 1f));
            _breachMaterial.SetFloat(IntensityId, _s.kitBreachGlowIntensity);
        }

        if (_haloMaterial != null)
        {
            float w = (_s.kitRadius + 5f) * _s.kitHaloWidthScale;
            _haloMaterial.SetVector(SizeId, new Vector4(w, _s.floorHeight * _s.kitHaloHeightScale, 1f, 1f));
            _haloMaterial.SetFloat(IntensityId, _s.kitHaloIntensity);
        }
    }

    static Color Lin(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;

    /// <summary>横長の柔らかい楕円（層の霞）。</summary>
    Texture2D BuildHaloTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "AscentKitHalo",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (size - 1f) * 2f - 1f;
                float v = y / (size - 1f) * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                a = a * a;
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        _owned.Add(tex);
        return tex;
    }

    /// <summary>上がすぼまった炎の形（アルファ）。</summary>
    public static Texture2D BuildFlameTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "AscentKitFlame",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (size - 1f) * 2f - 1f;
                float v = y / (size - 1f) * 2f - 1f;
                // 下は丸く、上へ行くほど細い。中心は熱く、外へ柔らかく溶ける。
                float width = Mathf.Lerp(0.95f, 0.15f, Mathf.Clamp01((v + 0.4f) / 1.4f));
                float dx = u / Mathf.Max(0.05f, width);
                float dy = v < -0.4f ? (v + 0.4f) / 0.6f : 0f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                a *= Mathf.Clamp01((1f - v) * 1.2f);
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }
}
