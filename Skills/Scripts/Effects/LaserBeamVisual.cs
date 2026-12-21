using UnityEngine;

/// <summary>
/// 光線（レーザー）の見た目。<see cref="FireLaserBeamSkillEffect"/> が撃つたびに 1 つ作り、寿命で消える。
///
/// 重ねているもの（内側から）:
/// 1. 芯     ―― 白く細い線。毎フレームわずかに太さが揺れる（エネルギーが脈打つ感じ）
/// 2. 内光   ―― 芯と光のあいだの橙がかった線。白→赤の段差をなめらかにする
/// 3. 光     ―― 色の付いた太めの線。銃口側が太く、先へ行くほど少し細い
/// 4. 霞     ―― さらに太く薄い線。遠目でも太さが分かるように。芯より長く残る（残光）
/// 5. 奔流   ―― 光線の中を銃口から先へ流れていく明るい筋（タイル状のテクスチャを流す）
/// 6. 螺旋   ―― 光線に巻き付いて回る細い 2 本。先へ行くほど薄くなる
/// 7. 銃口   ―― 閃光と、光線に垂直に広がる輪（衝撃波）
/// 8. 着弾   ―― 閃光・火花・点光源、壁に焼け跡の光（少し長く残る）と、面に沿って広がる輪
///
/// 撃った瞬間は太く（閃光）、そこから細くなって消える。最初の数フレームで銃口から先端まで伸びる。
/// </summary>
public sealed class LaserBeamVisual : MonoBehaviour
{
    [System.Serializable]
    public class Settings
    {
        [Tooltip("線用のマテリアル（加算・横方向にぼける帯のテクスチャ）。")]
        public Material beamMaterial;
        [Tooltip("閃光・火花用のマテリアル（加算・丸くぼけるテクスチャ）。")]
        public Material flareMaterial;
        [Tooltip("奔流用のマテリアル（加算・長さ方向に明るい筋が並ぶテクスチャ）。空なら奔流は出さない。")]
        public Material pulseMaterial;
        [Tooltip("縁（Glow）用の通常合成マテリアル。加算だと明るい背景で色が沈むので、縁だけはこれで色を保つ。空なら加算。")]
        public Material rimMaterial;
        [Tooltip("着弾点に出すプレハブ（Cartoon FX など）。空なら出さない。")]
        public GameObject impactPrefab;
        [Min(0.01f)] public float impactPrefabScale = 0.6f;
        [Tooltip("銃口に出すプレハブ。空なら出さない。")]
        public GameObject muzzlePrefab;
        [Min(0.01f)] public float muzzlePrefabScale = 0.4f;
        [Header("画面上の最低の太さ（画面の高さに対する割合）")]
        [Tooltip("上向きなど、光線がカメラの視線に近い向きでも、画面では必ずこの太さ以上に見せる。")]
        [Range(0f, 0.05f)] public float minScreenGlow = 0.014f;
        [Range(0f, 0.02f)] public float minScreenCore = 0.0035f;

        [Header("色")]
        public Color coreColor = new(1f, 0.96f, 0.92f, 1f);
        public Color innerColor = new(1f, 0.55f, 0.3f, 1f);
        public Color glowColor = new(1f, 0.16f, 0.1f, 1f);
        [Range(0f, 1f)] public float hazeAlpha = 0.35f;

        [Header("太さ（m）")]
        [Min(0.005f)] public float coreWidth = 0.13f;
        [Min(0.005f)] public float innerWidth = 0.26f;
        [Min(0.01f)] public float glowWidth = 0.6f;
        [Min(0.01f)] public float hazeWidth = 1.7f;
        [Tooltip("先端の太さの倍率（銃口=1）。少し細くすると遠近が付いて伸びて見える。")]
        [Range(0.2f, 1f)] public float tipWidthScale = 0.7f;
        [Tooltip("芯の太さの揺れ（割合）。")]
        [Range(0f, 0.6f)] public float coreFlicker = 0.22f;

        [Header("奔流")]
        [Min(0.01f)] public float pulseWidth = 0.34f;
        [Tooltip("筋が流れる速さ（m/秒）。")]
        public float pulseSpeed = 60f;
        [Tooltip("筋 1 本ぶんの長さ（m）。")]
        [Min(0.1f)] public float pulseTileLength = 2.4f;

        [Header("螺旋")]
        [Min(0.005f)] public float helixWidth = 0.05f;
        [Min(0f)] public float helixRadius = 0.26f;
        [Tooltip("螺旋が 1 m あたり何回巻くか。")]
        [Min(0f)] public float helixTurnsPerMeter = 0.7f;
        [Tooltip("螺旋が回る速さ（回/秒）。")]
        public float helixSpinPerSecond = 3.5f;

        [Header("輪（スキルアイコンの、光線に巻き付く輪）")]
        [Tooltip("銃口から先へ流れていく輪の数。0 で出さない。")]
        [Min(0)] public int ringCount = 5;
        [Min(0.01f)] public float ringRadius = 0.6f;
        [Min(0.005f)] public float ringWidth = 0.09f;
        [Tooltip("輪と輪の間隔（m）。輪は間隔×数の距離で消える ―― 銃口の近くに輪が集まって見える。")]
        [Min(0.3f)] public float ringSpacing = 2.2f;
        [Tooltip("輪が銃口から先へ流れる速さ（m/秒）。")]
        public float ringSpeed = 14f;
        [Tooltip("輪の傾き（度）。少し傾けると立体に見える。")]
        [Range(0f, 60f)] public float ringTilt = 24f;

        [Header("時間（秒）")]
        [Min(0.05f)] public float lifetime = 0.38f;
        [Tooltip("銃口から先端まで伸びきるまで。")]
        [Min(0f)] public float extendSeconds = 0.045f;
        [Tooltip("撃った瞬間の太い閃光の長さ。")]
        [Min(0f)] public float flashSeconds = 0.06f;
        [Min(1f)] public float flashWidthScale = 1.9f;
        [Tooltip("霞と焼け跡が光線より長く残る時間。")]
        [Min(0f)] public float afterglowSeconds = 0.35f;

        [Header("銃口と着弾")]
        [Min(0f)] public float muzzleFlareSize = 1.2f;
        [Min(0f)] public float muzzleRingMaxRadius = 0.9f;
        [Min(0f)] public float impactFlareSize = 2.4f;
        [Min(0f)] public float impactRingMaxRadius = 1.4f;
        [Min(0f)] public float scorchSize = 0.9f;
        [Min(0)] public int impactSparkCount = 36;
        [Min(0f)] public float impactSparkSpeed = 11f;
        [Min(0f)] public float lightIntensity = 9f;
        [Min(0f)] public float lightRange = 7f;

        [Header("円柱（2026-11-04）")]
        [Tooltip("本人 11/04「円柱の根元に半球をつけた感じ」。ON: 芯・内側・縁を、太さ一定の円柱（撃つ側の端は半球で丸い）で描く。"
            + "外側のにじみ（1.4 倍・暗め）・光・芯（0.42 倍）の 3 層。OFF で前の帯（LineRenderer）。")]
        public bool solidCapsule = true;
        [Min(0.02f)] public float capsuleRadius = 0.24f;
    }

    const float HelixSegmentsPerMeter = 18f;
    const int MaxHelixSegments = 900;
    const int RingSegments = 48;

    static MaterialPropertyBlock s_block;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

    bool _suppressImpactPrefab;
    float _hold;
    Settings _s;
    Vector3 _start;
    Vector3 _dir;
    float _length;
    bool _impact;
    Vector3 _impactPoint;
    Vector3 _impactNormal;
    float _age;
    float _seed;

    LineRenderer _core, _inner, _glow, _haze, _pulse, _helixA, _helixB, _muzzleRing, _impactRing;
    Transform _muzzleFlare, _impactFlare, _scorch;
    Renderer _muzzleFlareRenderer, _impactFlareRenderer, _scorchRenderer;
    Light _muzzleLight, _impactLight;
    Transform _muzzleFx;
    Vector3[] _helixPoints;
    LineRenderer[] _beamRings;
    Transform[] _capCyl, _capDome;
    Renderer[] _capCylR, _capDomeR;
    static Mesh s_cylMesh, s_domeMesh;
    static Material s_capMat;
    static readonly float[] CapLayerScale = { 1.4f, 1f, 0.42f };

    /// <param name="impact">壁などで止まった（先端に着弾演出を出す）か。</param>
    /// <param name="impactNormal">着弾面の向き。火花の飛ぶ向き・焼け跡の向きに使う。</param>
    /// <param name="firstEnemyHit">最初に貫いた敵の位置。そこにも閃光を出す。</param>
    public static LaserBeamVisual Spawn(
        Settings settings, Vector3 start, Vector3 end, bool impact, Vector3 impactNormal, Vector3? firstEnemyHit = null, bool suppressImpactPrefab = false, float holdSeconds = 0f)
    {
        if (settings == null)
            return null;

        var go = new GameObject("LaserBeamFx");
        var fx = go.AddComponent<LaserBeamVisual>();
        fx._suppressImpactPrefab = suppressImpactPrefab;
        fx._hold = Mathf.Max(0f, holdSeconds);
        fx.Build(settings, start, end, impact, impactNormal, firstEnemyHit);
        return fx;
    }

    void Build(Settings s, Vector3 start, Vector3 end, bool impact, Vector3 impactNormal, Vector3? firstEnemyHit)
    {
        _s = s;
        _start = start;
        Vector3 delta = end - start;
        _length = Mathf.Max(0.05f, delta.magnitude);
        _dir = delta / _length;
        _impact = impact;
        _impactPoint = end;
        _impactNormal = impactNormal.sqrMagnitude > 1e-6f ? impactNormal.normalized : -_dir;
        _seed = Random.value * 100f;

        transform.position = start;

        Color hazeColor = s.glowColor;
        hazeColor.a = s.hazeAlpha;

        _haze = CreateLine("Haze", s.beamMaterial, hazeColor, hazeColor, 2);
        Color rimColor = s.glowColor;
        if (s.rimMaterial != null) rimColor.a = 0.9f;
        _glow = CreateLine("Glow", s.rimMaterial != null ? s.rimMaterial : s.beamMaterial, rimColor, rimColor, 2);
        _inner = CreateLine("Inner", s.beamMaterial, s.innerColor, s.innerColor, 2);
        _core = CreateLine("Core", s.beamMaterial, s.coreColor, s.coreColor, 2);

        if (s.pulseMaterial != null)
        {
            Color pc = Color.Lerp(s.innerColor, s.coreColor, 0.5f);
            _pulse = CreateLine("Pulse", s.pulseMaterial, pc, pc, 2);
            _pulse.textureMode = LineTextureMode.Stretch;
        }

        int helixSegments = Mathf.Clamp(Mathf.CeilToInt(_length * HelixSegmentsPerMeter), 16, MaxHelixSegments);
        _helixPoints = new Vector3[helixSegments + 1];
        Color helixStart = Color.Lerp(s.glowColor, s.coreColor, 0.45f);
        Color helixEnd = s.glowColor;
        helixEnd.a = 0f;
        _helixA = CreateLine("HelixA", s.beamMaterial, helixStart, helixEnd, helixSegments + 1);
        _helixB = CreateLine("HelixB", s.beamMaterial, helixStart, helixEnd, helixSegments + 1);

        if (s.ringCount > 0)
        {
            _beamRings = new LineRenderer[s.ringCount];
            Color rc = Color.Lerp(s.innerColor, s.coreColor, 0.35f);
            for (int i = 0; i < _beamRings.Length; i++)
                _beamRings[i] = CreateLine("BeamRing" + i, s.beamMaterial, rc, rc, RingSegments + 1);
        }

        _muzzleRing = CreateLine("MuzzleRing", s.beamMaterial, s.glowColor, s.glowColor, RingSegments + 1);

        if (s.solidCapsule && s.beamMaterial != null)
        {
            EnsureCapsuleAssets(s.beamMaterial);
            _capCyl = new Transform[3]; _capDome = new Transform[3];
            _capCylR = new Renderer[3]; _capDomeR = new Renderer[3];
            for (int i = 0; i < 3; i++)
            {
                _capCyl[i] = CreateMeshObj("CapsuleCyl" + i, s_cylMesh, out _capCylR[i]);
                _capDome[i] = CreateMeshObj("CapsuleDome" + i, s_domeMesh, out _capDomeR[i]);
            }
        }

        _muzzleFlare = CreateQuad("MuzzleFlare", s.flareMaterial, start, out _muzzleFlareRenderer);
        _muzzleLight = CreateLight("MuzzleLight", start, s.lightIntensity * 0.6f, s.lightRange * 0.7f);
        if (s.muzzlePrefab != null)
        {
            GameObject mx = Instantiate(s.muzzlePrefab, start, Quaternion.LookRotation(_dir));
            mx.transform.localScale *= s.muzzlePrefabScale;
            _muzzleFx = mx.transform;
            // 照射（holdSeconds）の間は残し、銃口に付いていく（SetEndpoints）。
            Destroy(mx, 2f + _hold);
        }

        bool showImpact = impact || firstEnemyHit.HasValue;
        if (showImpact)
        {
            Vector3 flarePoint = impact ? end : firstEnemyHit.Value;
            _impactPoint = flarePoint;
            Vector3 sparkNormal = impact ? _impactNormal : -_dir;

            _impactFlare = CreateQuad("ImpactFlare", s.flareMaterial, flarePoint, out _impactFlareRenderer);
            _impactLight = CreateLight("ImpactLight", flarePoint, s.lightIntensity, s.lightRange);
            EmitSparks(flarePoint, sparkNormal);
            if (s.impactPrefab != null && !_suppressImpactPrefab)
            {
                // 床・壁はその面の向きに合わせる（ファイアボールの着弾と同じ出し方）。敵の体なら上向き。
                PrefabImpactVfx.SpawnOnSurface(s.impactPrefab, flarePoint, impact ? _impactNormal : Vector3.up, s.impactPrefabScale, 3f);
            }

            if (impact)
            {
                // 壁の焼け跡: 面に貼り付く光。カメラに向けない（向けると壁から浮いて見える）。
                _scorch = CreateQuad("Scorch", s.flareMaterial, end + _impactNormal * 0.03f, out _scorchRenderer);
                _scorch.rotation = Quaternion.LookRotation(-_impactNormal);
                _impactRing = CreateLine("ImpactRing", s.beamMaterial, s.glowColor, s.glowColor, RingSegments + 1);
            }
        }

        Tick(0f);
        Destroy(gameObject, Mathf.Max(s.lifetime + s.afterglowSeconds, 0.7f) + _hold);
    }

    void Update()
    {
        _age += Time.deltaTime;
        Tick(_age);
    }

    /// <summary>
    /// 保持中（holdSeconds）の光線の両端を動かす（2026-10-15 ウォッチャーの照射ビーム）。
    /// 撃ち手が動く・照準がゆっくり追う・魔法壁が割れて先へ伸びる、を毎フレーム反映する。
    /// </summary>
    public void SetEndpoints(Vector3 start, Vector3 end, Vector3 impactNormal)
    {
        _start = start;
        transform.position = start;
        Vector3 d = end - start;
        _length = Mathf.Max(0.05f, d.magnitude);
        _dir = d / _length;
        _impactPoint = end;
        if (impactNormal.sqrMagnitude > 1e-6f)
            _impactNormal = impactNormal.normalized;
        if (_scorch != null)
        {
            _scorch.position = end + _impactNormal * 0.03f;
            _scorch.rotation = Quaternion.LookRotation(-_impactNormal);
        }
        if (_impactLight != null)
            _impactLight.transform.position = end;
        if (_muzzleLight != null)
            _muzzleLight.transform.position = start;
        if (_muzzleFx != null)
            _muzzleFx.SetPositionAndRotation(start, Quaternion.LookRotation(_dir));
    }

    /// <summary>保持をここで打ち切って、細って消え始める（照射の終わり・吸われた）。</summary>
    public void EndHold()
    {
        if (_hold <= _age)
            return;
        _hold = _age;
        Destroy(gameObject, Mathf.Max(_s.lifetime + _s.afterglowSeconds, 0.7f) + 0.1f);
    }

    void Tick(float age)
    {
        Settings s = _s;
        float life = Mathf.Max(0.05f, s.lifetime);
        // 保持時間のあいだは、太さも霞も閃光も減らさない（敵のビームは当たった所まで届いて、しばらく残る）。
        float fadeAge = Mathf.Max(0f, age - _hold);

        // 太さ: 閃光で太く → 寿命の終わりへ向けて細くなる。
        float scale;
        if (age < s.flashSeconds)
            scale = Mathf.Lerp(s.flashWidthScale, 1f, age / Mathf.Max(0.001f, s.flashSeconds));
        else
        {
            float u = Mathf.Clamp01((fadeAge - s.flashSeconds) / Mathf.Max(0.001f, life - s.flashSeconds));
            scale = 1f - u * u * (3f - 2f * u);
        }

        // 芯は光より先に細る（最後に色の残光だけが残る）。
        float coreScale = Mathf.Clamp01(scale * 1.25f - 0.25f);
        float flicker = 1f + s.coreFlicker * (Mathf.PerlinNoise(_seed, age * 38f) * 2f - 1f);

        // 霞は寿命のあとも残光として少し残る。
        float hazeLife = life + s.afterglowSeconds;
        float hazeFade = Mathf.Clamp01(1f - fadeAge / hazeLife);
        hazeFade *= hazeFade;

        float extend = s.extendSeconds > 0.001f ? Mathf.Clamp01(age / s.extendSeconds) : 1f;
        Vector3 tip = _start + _dir * (_length * extend);

        if (_capCyl != null)
        {
            // 円柱: 帯の芯・内側・縁は消して、3 層の円柱と根元の半球で描く
            SetLine(_core, tip, 0f); SetLine(_inner, tip, 0f); SetLine(_glow, tip, 0f);
            UpdateCapsule(tip, scale, coreScale, flicker);
        }
        else
        {
            SetLine(_core, tip, s.coreWidth * coreScale * flicker, s.minScreenCore * coreScale);
            SetLine(_inner, tip, s.innerWidth * Mathf.Lerp(coreScale, scale, 0.5f), s.minScreenGlow * 0.55f * Mathf.Lerp(coreScale, scale, 0.5f));
            SetLine(_glow, tip, s.glowWidth * scale, s.minScreenGlow * scale);
        }
        SetLine(_haze, tip, s.hazeWidth * Mathf.Lerp(0.55f, 1f, Mathf.Max(scale, hazeFade)) * Mathf.Max(hazeFade, scale * 0.5f));

        if (_pulse != null)
        {
            SetLine(_pulse, tip, s.pulseWidth * scale);
            float tiles = Mathf.Max(0.1f, (_length * extend) / Mathf.Max(0.1f, s.pulseTileLength));
            float offset = -(age * s.pulseSpeed) / Mathf.Max(0.1f, s.pulseTileLength);
            s_block ??= new MaterialPropertyBlock();
            _pulse.GetPropertyBlock(s_block);
            s_block.SetVector(BaseMapStId, new Vector4(tiles, 1f, offset, 0f));
            _pulse.SetPropertyBlock(s_block);
        }

        UpdateHelix(_helixA, 0f, age, extend, scale);
        UpdateHelix(_helixB, Mathf.PI, age, extend, scale);
        UpdateBeamRings(age, extend, scale);

        UpdateRing(_muzzleRing, _start + _dir * 0.15f, _dir, age, life * 0.7f, 0.1f, s.muzzleRingMaxRadius, 0.09f);

        float flareFade = Mathf.Clamp01(1f - fadeAge / (life * 0.8f));
        UpdateBillboard(_muzzleFlare, _muzzleFlareRenderer, _start,
            s.muzzleFlareSize * Mathf.Lerp(0.4f, 1.2f, flareFade) * (1f + 0.9f * AxialAmount()), flareFade);

        bool arrived = extend >= 1f;
        if (_impactFlare != null)
        {
            // 着弾の閃光は光線が届いてから出す。
            float impactFade = arrived ? flareFade : 0f;
            UpdateBillboard(_impactFlare, _impactFlareRenderer, _impactPoint,
                s.impactFlareSize * Mathf.Lerp(0.5f, 1.15f, impactFade), impactFade);
        }

        if (_scorch != null)
        {
            float scorchFade = arrived ? hazeFade : 0f;
            _scorch.localScale = Vector3.one * Mathf.Max(0.0001f, s.scorchSize * Mathf.Lerp(0.7f, 1f, scorchFade));
            SetQuadColor(_scorchRenderer, Color.Lerp(s.glowColor, s.innerColor, 0.3f), scorchFade);
        }

        if (_impactRing != null)
        {
            if (arrived)
                UpdateRing(_impactRing, _impactPoint + _impactNormal * 0.05f, _impactNormal,
                    age - s.extendSeconds, life, 0.15f, s.impactRingMaxRadius, 0.12f);
            else
                _impactRing.startWidth = _impactRing.endWidth = 0f;
        }

        if (_muzzleLight != null)
            _muzzleLight.intensity = s.lightIntensity * 0.6f * flareFade * flareFade;
        if (_impactLight != null)
            _impactLight.intensity = arrived ? s.lightIntensity * Mathf.Max(flareFade * flareFade, hazeFade * 0.25f) : 0f;
    }

    void UpdateHelix(LineRenderer line, float phase, float age, float extend, float scale)
    {
        if (line == null)
            return;

        Settings s = _s;
        BuildBasis(_dir, out Vector3 side, out Vector3 up);

        int n = _helixPoints.Length;
        float spin = age * s.helixSpinPerSecond * Mathf.PI * 2f + phase;
        float visibleLength = _length * extend;
        // 巻き付きがほどけて消えるように、細るにつれて半径を少し広げていく。
        float radius = Mathf.Max(s.helixRadius, s.solidCapsule ? s.capsuleRadius * 1.18f : 0f) * Mathf.Lerp(1.7f, 1f, scale);

        for (int i = 0; i < n; i++)
        {
            float d = visibleLength * i / (n - 1);
            float a = spin + d * s.helixTurnsPerMeter * Mathf.PI * 2f;
            // 銃口の近くは半径を絞る（銃口から巻き付きが始まって見えるように）。
            float taper = Mathf.Clamp01(d / 0.8f);
            taper = taper * taper * (3f - 2f * taper);
            Vector3 offset = (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * (radius * taper);
            _helixPoints[i] = _start + _dir * d + offset;
        }

        line.positionCount = n;
        line.SetPositions(_helixPoints);
        float w = s.helixWidth * Mathf.Clamp01(scale * 1.1f);
        line.startWidth = w;
        line.endWidth = w * 0.4f;
    }

    /// <summary>
    /// 光線に巻き付いて銃口から先へ流れる輪（スキルアイコンの意匠）。
    /// 銃口の近くで生まれて、先へ行くほど広がって薄れる ―― 輪が銃口に集まり、光線が押し出されて見える。
    /// </summary>
    void UpdateBeamRings(float age, float extend, float scale)
    {
        if (_beamRings == null)
            return;

        Settings s = _s;
        float visible = _length * extend;
        float spacing = Mathf.Max(0.3f, s.ringSpacing);
        float span = spacing * _beamRings.Length;
        BuildBasis(_dir, out Vector3 side, out _);
        Vector3 axis = Quaternion.AngleAxis(s.ringTilt, side) * _dir;
        BuildBasis(axis, out Vector3 rs, out Vector3 ru);

        for (int i = 0; i < _beamRings.Length; i++)
        {
            LineRenderer ring = _beamRings[i];
            float d = Mathf.Repeat(age * s.ringSpeed + i * spacing, span);
            if (d > visible)
            {
                ring.startWidth = ring.endWidth = 0f;
                continue;
            }

            float u = d / span;
            float fade = (1f - u) * Mathf.Clamp01(scale * 1.2f) * Mathf.Clamp01(d / 0.35f);
            float r = Mathf.Max(s.ringRadius, s.solidCapsule ? s.capsuleRadius * 1.3f : 0f) * Mathf.Lerp(0.75f, 1.6f, u) * Mathf.Lerp(1.35f, 1f, scale);
            Vector3 c = _start + _dir * d;
            for (int k = 0; k <= RingSegments; k++)
            {
                float a = k / (float)RingSegments * Mathf.PI * 2f;
                ring.SetPosition(k, c + (rs * Mathf.Cos(a) + ru * Mathf.Sin(a)) * r);
            }

            float w = s.ringWidth * fade;
            ring.startWidth = w;
            ring.endWidth = w;
        }
    }

    void UpdateRing(LineRenderer ring, Vector3 center, Vector3 normal, float age, float ringLife,
        float startRadius, float maxRadius, float startWidth)
    {
        if (ring == null)
            return;

        float u = Mathf.Clamp01(Mathf.Max(0f, age) / Mathf.Max(0.05f, ringLife));
        float radius = Mathf.Lerp(startRadius, maxRadius, 1f - (1f - u) * (1f - u));
        float width = Mathf.Lerp(startWidth, 0f, u);

        BuildBasis(normal, out Vector3 side, out Vector3 up);

        ring.positionCount = RingSegments + 1;
        for (int i = 0; i <= RingSegments; i++)
        {
            float a = i / (float)RingSegments * Mathf.PI * 2f;
            ring.SetPosition(i, center + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius);
        }

        ring.startWidth = width;
        ring.endWidth = width;
    }

    static void BuildBasis(Vector3 axis, out Vector3 side, out Vector3 up)
    {
        side = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up).normalized;
        up = Vector3.Cross(side, axis);
    }

    void SetLine(LineRenderer line, Vector3 tip, float width, float minScreen = 0f)
    {
        if (line == null)
            return;

        float w0 = width;
        float w1 = width * _s.tipWidthScale;
        if (minScreen > 0.0001f)
        {
            float boost = 1f + 1.6f * AxialAmount();
            w0 = Mathf.Max(w0, MinWorldWidth(_start, minScreen * boost));
            w1 = Mathf.Max(w1, MinWorldWidth(tip, minScreen * boost));
        }

        line.SetPosition(0, _start);
        line.SetPosition(1, tip);
        line.startWidth = w0;
        line.endWidth = w1;
    }

    /// <summary>光線がカメラの視線とほぼ同じ向き（奥へ撃つ・上向きで撃つ）のとき 1。画面では点に縮むので、太さと銃口の閃光を盛る。</summary>
    float AxialAmount()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return 0f;
        float d = Mathf.Abs(Vector3.Dot(_dir, cam.transform.forward));
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.65f, 0.97f, d));
    }

    /// <summary>その位置で、画面の高さの fraction に当たるワールドの太さ。</summary>
    static float MinWorldWidth(Vector3 point, float fraction)
    {
        Camera cam = Camera.main;
        if (cam == null)
            return 0f;
        float d = Mathf.Max(0.3f, Vector3.Dot(point - cam.transform.position, cam.transform.forward));
        return 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * fraction;
    }

    void UpdateBillboard(Transform quad, Renderer r, Vector3 position, float size, float alpha)
    {
        if (quad == null)
            return;

        quad.position = position;
        Camera cam = Camera.main;
        if (cam != null)
            quad.rotation = Quaternion.LookRotation(quad.position - cam.transform.position, cam.transform.up);
        quad.localScale = Vector3.one * Mathf.Max(0.0001f, size);
        SetQuadColor(r, Color.Lerp(_s.glowColor, _s.coreColor, 0.45f), alpha);
    }

    static void SetQuadColor(Renderer r, Color color, float alpha)
    {
        if (r == null)
            return;

        s_block ??= new MaterialPropertyBlock();
        // MPB の _BaseColor はマテリアルの HDR 倍率を上書きするので、ここで明るさを戻す。
        color *= 2.5f;
        color.a = alpha;
        r.GetPropertyBlock(s_block);
        s_block.SetColor(BaseColorId, color);
        r.SetPropertyBlock(s_block);
    }

    // ── 円柱（2026-11-04）────────────────────────────────
    void UpdateCapsule(Vector3 tip, float scale, float coreScale, float flicker)
    {
        Settings s = _s;
        float R = s.capsuleRadius;
        // 根元の半球の後ろの端が撃つ位置に来るように、半球の中心は少し先
        Vector3 root = _start + _dir * R;
        float len = Mathf.Max(0.001f, Vector3.Dot(tip - root, _dir));
        Quaternion rot = Quaternion.LookRotation(_dir, Mathf.Abs(_dir.y) < 0.95f ? Vector3.up : Vector3.right);
        Color outer = s.glowColor * 0.55f, glow = s.glowColor * 1.2f, core = Color.Lerp(s.innerColor, s.coreColor, 0.6f) * 1.6f;
        for (int i = 0; i < 3; i++)
        {
            float layerScale = i == 2 ? coreScale * flicker : scale;
            float r = Mathf.Max(0.0001f, R * CapLayerScale[i] * layerScale);
            Color c = i == 0 ? outer : i == 1 ? glow : core;
            c.a = 1f;
            _capCyl[i].SetPositionAndRotation(root, rot);
            _capCyl[i].localScale = new Vector3(r, r, len);
            _capDome[i].SetPositionAndRotation(root, rot);
            _capDome[i].localScale = new Vector3(r, r, r);
            SetMeshColor(_capCylR[i], c);
            SetMeshColor(_capDomeR[i], c);
        }
    }

    static void SetMeshColor(Renderer r, Color c)
    {
        if (r == null) return;
        s_block ??= new MaterialPropertyBlock();
        r.GetPropertyBlock(s_block);
        s_block.SetColor(BaseColorId, c);
        r.SetPropertyBlock(s_block);
    }

    Transform CreateMeshObj(string name, Mesh mesh, out Renderer renderer)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = s_capMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        renderer = mr;
        return go.transform;
    }

    /// <summary>円柱（半径 1・長さ 1・+Z へ伸びる・両端は開いている）と、-Z 側の半球（半径 1）。材質は帯と同じシェーダー（加算）で、模様の無い白。</summary>
    static void EnsureCapsuleAssets(Material beamMaterial)
    {
        if (s_capMat == null)
        {
            s_capMat = new Material(beamMaterial) { name = "LaserCapsule (runtime)" };
            if (s_capMat.HasProperty("_BaseMap")) s_capMat.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (s_capMat.HasProperty("_MainTex")) s_capMat.SetTexture("_MainTex", Texture2D.whiteTexture);
            if (s_capMat.HasProperty("_Cull")) s_capMat.SetFloat("_Cull", 0f);   // 両面（試作と同じ。真ん中ほど明るく見える）
        }
        const int Sides = 20;
        if (s_cylMesh == null)
        {
            var v = new System.Collections.Generic.List<Vector3>(); var tri = new System.Collections.Generic.List<int>();
            for (int z = 0; z <= 1; z++)
                for (int k = 0; k <= Sides; k++)
                {
                    float a = k / (float)Sides * Mathf.PI * 2f;
                    v.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), z));
                }
            for (int k = 0; k < Sides; k++)
            {
                int a = k, b = k + 1, c = k + Sides + 1, d = c + 1;
                tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d);
            }
            s_cylMesh = new Mesh { name = "LaserCapsuleCyl" };
            s_cylMesh.SetVertices(v); s_cylMesh.SetTriangles(tri, 0); s_cylMesh.RecalculateNormals();
            s_cylMesh.bounds = new Bounds(new Vector3(0f, 0f, 0.5f), new Vector3(2f, 2f, 1f));
        }
        if (s_domeMesh == null)
        {
            const int Rings = 8;
            var v = new System.Collections.Generic.List<Vector3>(); var tri = new System.Collections.Generic.List<int>();
            for (int i = 0; i <= Rings; i++)
            {
                float ph = i / (float)Rings * Mathf.PI * 0.5f;   // 0 = 縁（円柱とつながる）、π/2 = 後ろの端
                for (int k = 0; k <= Sides; k++)
                {
                    float a = k / (float)Sides * Mathf.PI * 2f;
                    v.Add(new Vector3(Mathf.Cos(a) * Mathf.Cos(ph), Mathf.Sin(a) * Mathf.Cos(ph), -Mathf.Sin(ph)));
                }
            }
            for (int i = 0; i < Rings; i++)
                for (int k = 0; k < Sides; k++)
                {
                    int a = i * (Sides + 1) + k, b = a + 1, c = a + Sides + 1, d = c + 1;
                    tri.Add(a); tri.Add(b); tri.Add(c); tri.Add(b); tri.Add(d); tri.Add(c);
                }
            s_domeMesh = new Mesh { name = "LaserCapsuleDome" };
            s_domeMesh.SetVertices(v); s_domeMesh.SetTriangles(tri, 0); s_domeMesh.RecalculateNormals();
        }
    }

    LineRenderer CreateLine(string name, Material material, Color startColor, Color endColor, int points)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = points;
        line.sharedMaterial = material;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.startColor = startColor;
        line.endColor = endColor;
        return line;
    }

    Transform CreateQuad(string name, Material material, Vector3 position, out Renderer renderer)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        Collider col = quad.GetComponent<Collider>();
        if (col != null)
        {
            // 遅延の Destroy だけだと次の物理ステップまで残り、弾や光線がこの板に当たるので先に無効化する。
            // DestroyImmediate は OnTriggerEnter などの物理コールバック中に呼ばれると Unity が禁止しているため使わない。
            col.enabled = false;
            Destroy(col);
        }
        quad.transform.SetParent(transform, false);
        quad.transform.position = position;
        renderer = quad.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return quad.transform;
    }

    Light CreateLight(string name, Vector3 position, float intensity, float range)
    {
        if (intensity <= 0f || range <= 0f)
            return null;

        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = position;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = _s.glowColor;
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        return light;
    }

    void EmitSparks(Vector3 position, Vector3 normal)
    {
        Settings s = _s;
        if (s.impactSparkCount <= 0 || s.flareMaterial == null)
            return;

        var go = new GameObject("ImpactSparks");
        go.transform.SetParent(transform, false);
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(normal.sqrMagnitude > 1e-6f ? normal : -_dir);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(s.impactSparkSpeed * 0.35f, s.impactSparkSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.12f);
        main.startColor = new ParticleSystem.MinMaxGradient(s.coreColor, s.innerColor);
        main.gravityModifier = 1.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, s.impactSparkCount);

        var emission = ps.emission;
        emission.enabled = false;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 60f;
        shape.radius = 0.05f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(s.coreColor, 0f), new GradientColorKey(s.innerColor, 0.25f), new GradientColorKey(s.glowColor, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = s.flareMaterial;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.05f;
        r.lengthScale = 1.6f;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        ps.Play();
        ps.Emit(s.impactSparkCount);
    }
}
