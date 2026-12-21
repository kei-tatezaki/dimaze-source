using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 風の突進の見た目（2026-10-15 作り直し・v2）。敵（ゴロツキ）とプレイヤー（突風突進）で共通。
///
/// 調査（claude/vfx_quality_research_1015.md）の方針:
///   ・主役の形は「縁のくっきりした三日月の風の刃」。ぼやけた帯・煙は使わない
///   ・消すときは薄れさせずに削る（シェーダーの _Erode／粒は寿命のアルファで削れる）
///   ・色は白い芯＋ミントの縁＋濃い青緑の縁取りの 3 段（中間の明るさ）
///   ・予兆はじわじわ締まり、発進は一瞬（閃光 0.07 秒）、余韻は短く
///
/// 流れ:
///   集風（溜め）… 三日月の刃 3 枚が体のまわりを回りながら締まり、速くなる。細い筋が吸い込まれる
///   発進      … 白い閃光が一瞬。立った輪と足元の輪が細く広がって削れて消える。刃は外へ弾けて削れる
///   突進中    … 体の前後に巻き付く 2 本のらせんの刃が回り続け、細い筋が後ろへ流れる
/// </summary>
[DisallowMultipleComponent]
public sealed class WindRushFx : MonoBehaviour
{
    const string ResourceFolder = "WindRush/";

    static Material s_bladeMat;
    static Material s_ringMat;
    static Material s_flashMat;
    static Material s_streakMat;
    static Mesh s_arcMesh;
    static Mesh s_helixMesh;
    static Mesh s_ringMesh;
    static readonly int ErodeId = Shader.PropertyToID("_Erode");

    [Tooltip("体の半径（m）。刃・輪・筋の大きさはこれに合わせる。")]
    public float bodyRadius = 0.8f;

    [Tooltip("体の中心の高さ（m）。")]
    public float centerHeight = 0.7f;

    [Tooltip("ON: 細い風の線（WindRushStrokes）を重ねる。OFF で前のまま（2026-10-19）。")]
    public static bool UseStrokes = true;
    [Tooltip("ON: 突進中の太い帯（紙の帯に見えた）を出さない。")]
    public static bool HideFlatDashRibbons = true;
    [Tooltip("溜めの三日月の刃の太さの倍率。1 で前のまま。細い風の線と揃えて細くする。")]
    public static float GatherBladeWidthScale = 0.45f;
    WindRushStrokes _strokes;
    // 主役の層（2026-10-28）。風・炎・氷どれも同じ形で、色だけ属性で変える（同日 本人「炎ごろつきと水ごろつきもこの突進みたく」）。前の細い刃は隠す。
    WindRushHeroFx _hero;
    WindRushHeroFx Hero
    {
        get
        {
            if (!WindRushHeroFx.Enabled) return null;
            if (_hero == null) _hero = WindRushHeroFx.For(transform, bodyRadius, centerHeight);
            else { _hero.bodyRadius = Mathf.Max(0.2f, bodyRadius); _hero.centerHeight = centerHeight; }
            if (_hero != null) _hero.Element = _element;
            return _hero;
        }
    }
    bool HeroActive => WindRushHeroFx.Enabled && _hero != null;
    WindRushStrokes Strokes => UseStrokes ? (_strokes != null ? _strokes : (_strokes = WindRushStrokes.For(transform, bodyRadius, centerHeight))) : null;

    sealed class Blade
    {
        public Transform pivot;
        public Transform blade;
        public MeshRenderer renderer;
        public float height;
        public float spinSign;
        public float angle;
        public float radiusScale;
        public float width;
    }

    sealed class Transient
    {
        public Transform transform;
        public MeshRenderer renderer;
        public float age;
        public float life;
        public Vector3 startScale;
        public Vector3 endScale;
    }

    readonly List<Blade> _gatherBlades = new List<Blade>(3);
    readonly List<Blade> _dashBlades = new List<Blade>(2);
    readonly List<Transient> _transients = new List<Transient>(6);
    MaterialPropertyBlock _mpb;

    Transform _gatherRoot;
    ParticleSystem _gatherPs;
    float _gather01;
    float _gatherAppear;
    bool _gathering;
    float _releaseTimer;
    const float ReleaseSeconds = 0.14f;
    float _chargeScale = 1f;
    float _chargePunch;

    Transform _dashRoot;
    ParticleSystem _trailPs;
    float _dashAppear;
    bool _dashing;
    Vector3 _dashDir = Vector3.forward;

    public bool IsGathering => _gathering;
    public bool IsDashing => _dashing;

    /// <summary>持ち主に付いている風の見た目を返す（無ければ作る）。</summary>
    // ------------------------------------------------------------------ 属性（2026-10-22 炎の突進・水のジェット突進）

    RushElement _element = RushElement.Wind;
    ElementRushFx _elem;

    /// <summary>
    /// 突進の属性。風以外でも形・動きは風の突進と同じで、材質の色だけ炎・水に塗り替える（<see cref="RushPalette"/>）。
    /// その上に <see cref="ElementRushFx"/>（炎の粒・燃える床／水の噴流）を重ねる。
    /// </summary>
    public RushElement Element => _element;

    public void SetElement(RushElement e, bool ownerIsPlayer)
    {
        if (e != _element)
        {
            StopAll();
            // 作り置きの刃・粒は前の属性の材質なので、作り直させる
            if (_gatherRoot != null) { Destroy(_gatherRoot.gameObject); _gatherRoot = null; }
            if (_dashRoot != null) { Destroy(_dashRoot.gameObject); _dashRoot = null; }
            if (_gatherPs != null) { Destroy(_gatherPs.gameObject); _gatherPs = null; }
            if (_trailPs != null) { Destroy(_trailPs.gameObject); _trailPs = null; }
            _gatherBlades.Clear();
            _dashBlades.Clear();
        }
        _element = e;
        if (_hero != null) _hero.Element = e;
        if (UseStrokes && Strokes != null)
            Strokes.element = e;
        if (e == RushElement.Wind || e == RushElement.White)   // 白は風と同じ形（色だけ白）
        {
            if (_elem != null) _elem.StopAll();
            return;
        }
        _elem = ElementRushFx.For(transform, e, ownerIsPlayer);
        if (_elem != null)
        {
            _elem.bodyRadius = bodyRadius;
            _elem.centerHeight = centerHeight;
        }
    }

    bool Elem => _element != RushElement.Wind && _element != RushElement.White && _elem != null;

    public static WindRushFx For(Transform host, float bodyRadius, float centerHeight)
    {
        if (host == null)
            return null;
        WindRushFx fx = host.GetComponent<WindRushFx>();
        if (fx == null)
            fx = host.gameObject.AddComponent<WindRushFx>();
        fx.bodyRadius = Mathf.Max(0.2f, bodyRadius);
        fx.centerHeight = centerHeight;
        return fx;
    }

    static bool EnsureShared()
    {
        if (s_bladeMat == null) s_bladeMat = Resources.Load<Material>(ResourceFolder + "M_WindBlade");
        if (s_ringMat == null) s_ringMat = Resources.Load<Material>(ResourceFolder + "M_WindBladeRing");
        if (s_flashMat == null) s_flashMat = Resources.Load<Material>(ResourceFolder + "M_WindFlash");
        if (s_streakMat == null) s_streakMat = Resources.Load<Material>(ResourceFolder + "M_WindStreakP");
        if (s_arcMesh == null) s_arcMesh = BuildArcMesh(40, 150f);
        if (s_helixMesh == null) s_helixMesh = BuildHelixMesh(56);
        if (s_ringMesh == null) s_ringMesh = BuildRingMesh(72, 0.14f);
        return s_bladeMat != null && s_ringMat != null && s_flashMat != null && s_streakMat != null;
    }

    // ------------------------------------------------------------------ 集風（溜め）

    public void BeginGather(Vector3 dir)
    {
        if (Elem) _elem.BeginGather(dir);
        if (!EnsureShared())
            return;
        EnsureGatherParts();
        _gathering = true;
        _releaseTimer = 0f;
        _gather01 = 0f;
        _gatherAppear = 0f;
        _chargeScale = 1f;
        _chargePunch = 0f;
        _gatherRoot.gameObject.SetActive(true);
        Hero?.BeginGather(dir);
        Strokes?.BeginGather(dir);
        for (int i = 0; i < _gatherBlades.Count; i++)
            _gatherBlades[i].angle = i * 120f + Random.Range(-20f, 20f);
        if (_gatherPs != null)
        {
            _gatherPs.Clear(true);
            _gatherPs.Play(true);
        }
    }

    public void TickGather(float t01, Vector3 dir)
    {
        if (Elem) _elem.TickGather(t01, dir);
        if (!_gathering)
            return;
        _gather01 = Mathf.Clamp01(t01);
        if (HeroActive) _hero.TickGather(t01, dir);
        Strokes?.TickGather(t01, dir);
        if (_gatherPs != null)
        {
            var emission = _gatherPs.emission;
            emission.rateOverTime = Mathf.Lerp(8f, 30f, _gather01);
        }
    }

    /// <summary>
    /// 長押しでストックを注いで段階が上がった（2026-10-15・火球の溜めと同じ）。
    /// 渦がぽんっと膨らんで一回り大きくなり、胸の高さに細い輪が広がる。
    /// </summary>
    /// <summary>
    /// 魔法陣に溜める（2026-10-28 本人「魔方陣を先に出して、魔方陣に力が溜まってるように」）。
    /// 溜めの間、毎フレーム魔法陣の中心・向き（面の法線）・半径を渡すと、巻き・吸い込まれる線・属性の粒が体ではなく陣へ集まる。
    /// BeginGather のあとに呼ぶ（BeginGather で解除される）。
    /// </summary>
    public void SetGatherAnchor(Vector3 center, Vector3 normal, float radius)
    {
        if (HeroActive) _hero.SetGatherAnchor(center, normal, radius);
        if (_strokes != null) _strokes.SetGatherAnchor(center, normal, radius);
        if (_elem != null) _elem.SetGatherAnchor(center, normal, radius);
    }

    public void ChargeStep(float sizeScale)
    {
        if (Elem) _elem.ChargeStep(sizeScale);
        if (!EnsureShared())
            return;
        _chargeScale = Mathf.Max(1f, sizeScale);
        _chargePunch = 1f;
        if (HeroActive) _hero.ChargeStep(sizeScale);
        Vector3 center = transform.position + Vector3.up * centerHeight;
        float r = bodyRadius * _chargeScale;
        SpawnRing(center, Quaternion.identity, r * 0.9f, r * 2.4f, 0.24f);
        SpawnFlash(center, r * 1.6f, 0.06f);
    }

    // ------------------------------------------------------------------ 当たった瞬間（2026-10-15）

    /// <summary>
    /// 風の突進が当たった瞬間の見た目（敵がプレイヤーに当てたとき・プレイヤーが敵に当てたとき・壁）。
    /// 調査の方針どおり「予兆 → 一瞬で弾ける → 短い余韻」の弾ける部分:
    ///   白い閃光（0.08 秒）→ 当たった向きに正対した輪が 2 枚広がる → 三日月の刃が 5 枚、外へ切り裂くように広がって削れる
    ///   → 当たった向きへ細い筋が抜ける。全部 0.3 秒以内に消える。
    /// 音は呼ぶ側（スキル・敵の衝突 SE の枠）が鳴らす。
    /// </summary>
    public static void PlayImpact(Vector3 point, Vector3 direction, float size = 0.8f, RushElement element = RushElement.Wind)
    {
        // 水: 水面に雫が落ちたときの波紋・王冠・跳ね返り（2026-10-22 本人）
        // 氷（2026-10-28 水 → 氷）: 風と同じ弾け方を氷の色で ＋ 氷の粒が飛び散る
        if (element == RushElement.Ice)
            ElementHitVfx.SpawnElementBurst(ElementKind.Ice, point, Mathf.Max(1f, size * 1.6f));
        // 炎: 同じ縦の面に衝撃の輪と、噴き上がって燃え尽きる炎の王冠・火の粉
        if (element == RushElement.Fire)
        {
            WaterDropImpactFx.PlayFire(point, direction, Mathf.Max(1.1f, size * 1.9f));
            return;
        }
        if (!EnsureShared())
            return;
        var go = new GameObject("WindImpact");
        go.transform.position = point;
        var fx = go.AddComponent<WindRushFx>();
        fx.bodyRadius = Mathf.Max(0.2f, size);
        fx.centerHeight = 0f;
        fx._element = element;
        fx.SpawnImpact(point, direction);
        Destroy(go, 1.2f);
    }

    void SpawnImpact(Vector3 point, Vector3 direction)
    {
        Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
        float r = bodyRadius;
        Quaternion face = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);

        // 細い風の線に揃える: 白い閃光は小さく、代わりに細い線を弾けさせる（2026-10-19）
        SpawnFlash(point, r * (UseStrokes ? 2.0f : 3.6f), 0.08f);
        if (UseStrokes)
            WindRushStrokes.Burst(point, dir, r, 16, _element);
        SpawnRing(point, face, r * 0.45f, r * 3.0f, 0.2f);
        SpawnRing(point + dir * (r * 0.25f), face * Quaternion.Euler(0f, 0f, 37f), r * 0.3f, r * 2.1f, 0.26f);

        // 三日月の刃: 当たった点を中心に、向きをばらして 5 枚。外へ広がりながら削れて消える（切り裂いた跡）。
        for (int i = 0; i < 5; i++)
        {
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(Random.Range(-70f, 70f), Random.Range(0f, 360f), Random.Range(-40f, 40f));
            var go = new GameObject("WindImpactBlade");
            go.transform.SetPositionAndRotation(point, rot);
            go.AddComponent<MeshFilter>().sharedMesh = s_arcMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = RushPalette.Variant(s_bladeMat, _element);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            float w = r * Random.Range(0.28f, 0.42f);
            float s0 = r * Random.Range(0.35f, 0.55f);
            float s1 = r * Random.Range(1.5f, 2.2f);
            _transients.Add(new Transient
            {
                transform = go.transform,
                renderer = mr,
                life = Random.Range(0.2f, 0.28f),
                startScale = new Vector3(s0, w, s0),
                endScale = new Vector3(s1, w * 0.45f, s1),
            });
        }

        // 当たった向きへ抜ける細い筋
        var burst = new GameObject("WindImpactStreaks");
        burst.transform.SetPositionAndRotation(point, Quaternion.LookRotation(dir, Vector3.up));
        var ps = burst.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float k = r / 0.8f;
        var main = ps.main;
        main.loop = false;
        main.duration = 0.05f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(10f * k, 18f * k);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f * k, 0.09f * k);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 30;
        main.playOnAwake = false;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 65f;
        shape.radius = r * 0.2f;
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = new ParticleSystem.MinMaxCurve(2f * k);
        limit.dampen = 0.18f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(ErodeOut());
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 22) });
        ConfigureStreakRenderer(burst.GetComponent<ParticleSystemRenderer>(), 0.035f, 3f);
        ps.Play(true);
    }

    /// <summary>
    /// 吸われた（2026-10-28）: 今見えている風の形を、その場で細かい粒に変えて口の奥へ吸い込ませる。前の細い刃・線も止める。
    /// 粒にできたら true。風でない・主役の層が無いときは false（呼ぶ側は今まで通り消す）。
    /// </summary>
    /// <param name="holdSeconds">粒になった形のままその場で光っている秒数（実時間）。負なら既定（ShatterHoldSeconds）。
    /// スペルイーターが食いついた瞬間の止め（ヒットストップ）の間は形のまま止め、止めが解けてから口へ流す（2026-11-10 本人「吸ってから止めてない？」）。</param>
    public bool DissolveIntoDrain(PlayerDrainHoleSkill hole, float holdSeconds = -1f)
        => DissolveIntoDrain(hole, holdSeconds, transform.position + Vector3.up * centerHeight, Mathf.Max(1.2f, bodyRadius * ShatterKeepRadiusMul));

    /// <summary>keepCenter から keepRadius より遠い点（溜めの間に周りから吸い寄せられてくる風の筋）は粒にしない。</summary>
    public bool DissolveIntoDrain(PlayerDrainHoleSkill hole, float holdSeconds, Vector3 keepCenter, float keepRadius)
    {
        Vector3[] pts = HeroActive && AbsorbDissolveFx.ShatterOnAbsorb ? _hero.CollectPointsAndHide(AbsorbDissolveFx.ShatterPointCount + 60) : null;
        CancelGather();
        if (_dashing) EndDash();
        if (_strokes != null) _strokes.StopAll();
        if (hole == null || pts == null || pts.Length == 0)
            return false;
        // 魔法陣・体のまわりの点だけを粒にする（2026-11-10 本人「なんで関係ないとこからも魔力飛んできてるの？」）。
        // 溜めの間に周りから吸い寄せられてくる風の筋（画面の遠くから伸びる線）まで形として拾っていたので、遠くから粒が飛んできていた。
        // 遠い筋は粒にせず、そのまま消す（絵は CollectPointsAndHide で消えている）
        // 風は魔法陣の中心へ集まる作り（SetGatherAnchor）なので、絞る中心も魔法陣の中心にする
        pts = FitInto(pts, keepCenter, keepRadius);
        if (pts.Length == 0)
            return false;
        Color c = _element == RushElement.Fire ? new Color(1f, 0.5f, 0.15f, 1f)
            : _element == RushElement.Ice ? new Color(0.6f, 0.88f, 1f, 1f)
            : _element == RushElement.White ? new Color(0.92f, 0.94f, 1f, 1f)
            : RushPalette.GrassGreen ? new Color(0.5f, 1f, 0.35f, 1f) : new Color(0.45f, 1f, 0.8f, 1f);
        hole.PlayAbsorbDissolveFromPoints(pts, c, holdSeconds >= 0f ? holdSeconds : AbsorbDissolveFx.ShatterHoldSeconds, AbsorbDissolveFx.ShatterStaggerSeconds);
        return true;
    }

    /// <summary>吸われて粒にするとき、体の中心から bodyRadius × これ より遠い点は捨てる。</summary>
    public static float ShatterKeepRadiusMul = 2.5f;
    /// <summary>検証用: 最後に粒にしたときの、残した点・捨てた点の数。</summary>
    public static int LastShatterKept, LastShatterDropped;

    /// <summary>
    /// 点の形を、見えている大きさ（center から radius）まで縮める。風の筋の形は、シェーダーで内側へ縮めて描いているので、
    /// 元のメッシュから拾った点は見た目より 3〜5 倍外に広がっていた（実測: 魔法陣の半径 1.15m に対し点は 3〜6m）。
    /// 90% の点が radius に収まるように中心へ寄せ、それでも遠い点は捨てる。
    /// </summary>
    static Vector3[] FitInto(Vector3[] pts, Vector3 center, float radius)
    {
        if (pts.Length == 0) return pts;
        var d = new float[pts.Length];
        for (int i = 0; i < pts.Length; i++) d[i] = (pts[i] - center).magnitude;
        var sorted = (float[])d.Clone();
        System.Array.Sort(sorted);
        float d90 = sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Length * 0.9f), 0, sorted.Length - 1)];
        float k = d90 > radius ? radius / d90 : 1f;
        var scaled = new Vector3[pts.Length];
        for (int i = 0; i < pts.Length; i++) scaled[i] = center + (pts[i] - center) * k;
        return KeepNear(scaled, center, radius * 1.15f);
    }

    static Vector3[] KeepNear(Vector3[] pts, Vector3 center, float radius)
    {
        var keep = new System.Collections.Generic.List<Vector3>(pts.Length);
        float r2 = radius * radius;
        for (int i = 0; i < pts.Length; i++)
            if ((pts[i] - center).sqrMagnitude <= r2) keep.Add(pts[i]);
        LastShatterKept = keep.Count;
        LastShatterDropped = pts.Length - keep.Count;
        return keep.ToArray();
    }

    public void CancelGather()
    {
        if (_elem != null) _elem.CancelGather();
        if (_strokes != null) _strokes.CancelGather();
        if (_hero != null) _hero.CancelGather();
        _gathering = false;
        _releaseTimer = 0f;
        if (_gatherRoot != null)
            _gatherRoot.gameObject.SetActive(false);
        if (_gatherPs != null)
            _gatherPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    // ------------------------------------------------------------------ 発進

    public void Launch(Vector3 dir)
    {
        if (Elem) { _elem.bodyRadius = bodyRadius; _elem.Launch(dir); }
        if (!EnsureShared())
            return;
        dir = FlatOr(dir, transform.forward);

        if (_gathering)
        {
            _gathering = false;
            _releaseTimer = ReleaseSeconds;
        }
        if (_gatherPs != null)
            _gatherPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);

        Vector3 center = transform.position + Vector3.up * centerHeight;
        float r = bodyRadius;

        // 一瞬の白い閃光（2〜4 フレーム）。「待っていた瞬間」をここで渡す。
        SpawnFlash(center - dir * (r * 0.3f), r * 3.2f, 0.07f);

        // 立った衝撃の輪: 背中側で、進む向きに正対して細く広がり、削れて消える。
        Quaternion faceDir = Quaternion.LookRotation(dir) * Quaternion.Euler(90f, 0f, 0f);
        SpawnRing(center - dir * (r * 0.5f), faceDir, r * 0.8f, r * 3.0f, 0.24f);
        // 足元の輪: 地面を払う風。小さめ・速め。
        SpawnRing(transform.position + Vector3.up * 0.05f, Quaternion.identity, r * 0.7f, r * 3.4f, 0.3f);

        SpawnBurst(center, dir);
        Hero?.Launch(dir);
        Strokes?.Launch(dir);
        // 発進の瞬間、空気がゆがむ輪（2026-10-19）
        if (UseStrokes)
            AbsorbDistortionRing.Spawn(center - dir * (r * 0.4f), r * 3.2f, 0.28f, 0.035f);
    }

    // ------------------------------------------------------------------ 突進中

    public void BeginDash(Vector3 dir)
    {
        if (Elem) _elem.BeginDash(dir);
        if (!EnsureShared())
            return;
        EnsureDashParts();
        _dashing = true;
        _dashAppear = 0f;
        _dashDir = dir.sqrMagnitude > 1e-6f ? dir.normalized : transform.forward;
        _dashRoot.gameObject.SetActive(true);
        AimDash(_dashDir);
        Hero?.BeginDash(_dashDir);
        Strokes?.BeginDash(_dashDir);
        if (_trailPs != null)
        {
            _trailPs.Clear(true);
            _trailPs.Play(true);
        }
        if (_element == RushElement.Wind && LeavesOnGreenRush)
            StartLeaves();
    }

    // ── 緑の突進（草）は葉が舞う（2026-11-16 夜の作業。草ゴロツキ・草の魂の無属性突進） ──
    public static bool LeavesOnGreenRush = true;
    ParticleSystem _leafPs;

    void StartLeaves()
    {
        if (_leafPs == null)
        {
            ElementFx.Recipe r = ElementFx.Defaults;
            r.rate = 45f;
            r.life = new Vector2(0.8f, 1.4f);
            r.speed = new Vector2(0.6f, 1.8f);
            r.size = new Vector2(0.05f, 0.1f);
            r.colorA = new Color(0.55f, 0.9f, 0.3f, 0.95f);
            r.colorB = new Color(0.2f, 0.6f, 0.15f, 0.95f);
            r.gravity = 0.25f;
            r.noise = 0.8f;
            r.randomRotation = true;
            r.alphaBlend = true;
            r.shape = ParticleSystemShapeType.Sphere;
            r.radius = Mathf.Max(0.3f, bodyRadius);
            r.local = false;
            _leafPs = ElementFx.Build("GrassRushLeaves", transform, Vector3.up * centerHeight, r);
        }
        _leafPs.Play(true);
    }

    void StopLeaves(bool clear)
    {
        if (_leafPs != null)
            _leafPs.Stop(true, clear ? ParticleSystemStopBehavior.StopEmittingAndClear : ParticleSystemStopBehavior.StopEmitting);
    }

    public void TickDash(Vector3 dir)
    {
        if (Elem) _elem.TickDash(dir);
        if (!_dashing)
            return;
        if (dir.sqrMagnitude > 1e-6f)
            _dashDir = dir.normalized;
        AimDash(_dashDir);
        if (HeroActive) _hero.TickDash(_dashDir);
        Strokes?.TickDash(_dashDir);
    }

    public void EndDash()
    {
        if (_elem != null) _elem.EndDash();
        _dashing = false;
        if (_hero != null) _hero.EndDash();
        if (_strokes != null) _strokes.EndDash();
        if (_trailPs != null)
            _trailPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        StopLeaves(false);
    }

    /// <summary>突進が当たった瞬間、風の鞘（バリア）を割る（2026-10-28）。風の見た目のときだけ。割れたら true。</summary>
    public bool ShatterBarrier(Vector3 hitPoint)
    {
        return HeroActive && _hero.ShatterBarrier(hitPoint);
    }

    public void StopAll()
    {
        if (_elem != null) _elem.StopAll();
        if (_strokes != null) _strokes.StopAll();
        if (_hero != null) _hero.StopAll();
        CancelGather();
        _dashing = false;
        _dashAppear = 0f;
        if (_dashRoot != null)
            _dashRoot.gameObject.SetActive(false);
        if (_trailPs != null)
            _trailPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        StopLeaves(true);
    }

    void OnDisable() => StopAll();

    void OnDestroy()
    {
        for (int i = 0; i < _transients.Count; i++)
            if (_transients[i].transform != null)
                Destroy(_transients[i].transform.gameObject);
        _transients.Clear();
    }

    void AimDash(Vector3 dir)
    {
        if (_dashRoot == null)
            return;
        _dashRoot.position = transform.position + Vector3.up * centerHeight;
        _dashRoot.rotation = Quaternion.LookRotation(dir, Vector3.up);
        if (_trailPs != null)
        {
            var vel = _trailPs.velocityOverLifetime;
            float speed = 8f * Mathf.Max(0.6f, bodyRadius / 0.8f);
            vel.x = new ParticleSystem.MinMaxCurve(-dir.x * speed);
            vel.y = new ParticleSystem.MinMaxCurve(-dir.y * speed);
            vel.z = new ParticleSystem.MinMaxCurve(-dir.z * speed);
        }
    }

    // ------------------------------------------------------------------ 毎フレーム

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (_mpb == null)
            _mpb = new MaterialPropertyBlock();
        TickGatherBlades(dt);
        TickDashBlades(dt);
        TickTransients(dt);
    }

    void SetErode(Renderer r, float erode)
    {
        r.GetPropertyBlock(_mpb);
        _mpb.SetFloat(ErodeId, Mathf.Clamp01(erode));
        r.SetPropertyBlock(_mpb);
    }

    void TickGatherBlades(float dt)
    {
        if (_gatherRoot == null || !_gatherRoot.gameObject.activeSelf)
            return;

        _gatherRoot.position = transform.position;
        _gatherRoot.rotation = Quaternion.identity;

        float release01 = 0f;
        if (_gathering)
        {
            // 出現は「削れた状態から形が育つ」。0.12 秒。
            _gatherAppear = Mathf.MoveTowards(_gatherAppear, 1f, dt / 0.12f);
        }
        else if (_releaseTimer > 0f)
        {
            _releaseTimer -= dt;
            release01 = 1f - Mathf.Clamp01(_releaseTimer / ReleaseSeconds);
            if (_releaseTimer <= 0f)
            {
                _gatherRoot.gameObject.SetActive(false);
                return;
            }
        }
        else
        {
            _gatherRoot.gameObject.SetActive(false);
            return;
        }

        float g = _gather01;
        _chargePunch = Mathf.MoveTowards(_chargePunch, 0f, dt / 0.28f);
        float punch = 1f + 0.3f * _chargePunch * _chargePunch;
        float r = bodyRadius * _chargeScale * punch;
        // 締まる（溜め始めは広く、満ちるほど体に巻き付く）。回転は加速していく。
        float radius = Mathf.Lerp(r * 1.55f, r * 1.05f, g * g) * (1f + release01 * 1.1f);
        float spin = Mathf.Lerp(260f, 1250f, g * g);
        // 削れ: 出現で 1→0.15、満ちるほど 0（くっきり）。発進でまた削れて消える。
        float erode = Mathf.Lerp(1f, Mathf.Lerp(0.3f, 0f, g), _gatherAppear);
        erode = Mathf.Lerp(erode, 1f, release01 * release01);

        for (int i = 0; i < _gatherBlades.Count; i++)
        {
            Blade b = _gatherBlades[i];
            b.angle += spin * b.spinSign * dt;
            b.pivot.localPosition = Vector3.up * b.height;
            b.blade.localRotation = Quaternion.Euler(0f, b.angle, 0f);
            float rr = radius * b.radiusScale;
            // 速く回るほど刃は細く鋭くなる
            b.blade.localScale = new Vector3(rr, b.width * _chargeScale * Mathf.Lerp(1f, 0.7f, g) * (UseStrokes ? GatherBladeWidthScale : 1f), rr);
            SetErode(b.renderer, erode);
            // 主役の竜巻を出しているときは、前の細い刃は出さない（形が混ざって読めなくなる）
            bool show = !HeroActive;
            if (b.renderer.enabled != show) b.renderer.enabled = show;
        }
    }

    void TickDashBlades(float dt)
    {
        if (_dashRoot == null || !_dashRoot.gameObject.activeSelf)
            return;

        _dashAppear = Mathf.MoveTowards(_dashAppear, _dashing ? 1f : 0f, dt / (_dashing ? 0.05f : 0.12f));
        if (!_dashing && _dashAppear <= 0.001f)
        {
            _dashRoot.gameObject.SetActive(false);
            return;
        }

        _dashRoot.position = transform.position + Vector3.up * centerHeight;
        _dashRoot.localScale = Vector3.one * bodyRadius;
        float erode = 1f - _dashAppear;
        for (int i = 0; i < _dashBlades.Count; i++)
        {
            Blade b = _dashBlades[i];
            b.angle += 900f * b.spinSign * dt;
            b.blade.localRotation = Quaternion.Euler(0f, 0f, b.angle);
            b.renderer.enabled = !(UseStrokes && HideFlatDashRibbons);
            SetErode(b.renderer, erode);
        }
    }

    void TickTransients(float dt)
    {
        for (int i = _transients.Count - 1; i >= 0; i--)
        {
            Transient tr = _transients[i];
            if (tr.transform == null)
            {
                _transients.RemoveAt(i);
                continue;
            }
            tr.age += dt;
            float k = Mathf.Clamp01(tr.age / tr.life);
            // 速く広がって止まる（キビキビ）。削れは後半から一気に。
            float ease = 1f - Mathf.Pow(1f - k, 4f);
            tr.transform.localScale = Vector3.LerpUnclamped(tr.startScale, tr.endScale, ease);
            float erode = Mathf.Clamp01((k - 0.25f) / 0.75f);
            SetErode(tr.renderer, erode * erode * 0.6f + erode * 0.4f);
            if (k >= 1f)
            {
                Destroy(tr.transform.gameObject);
                _transients.RemoveAt(i);
            }
        }
    }

    // ------------------------------------------------------------------ 部品づくり

    void EnsureGatherParts()
    {
        if (_gatherRoot != null)
            return;

        var root = new GameObject("WindGather");
        _gatherRoot = root.transform;
        _gatherRoot.SetParent(transform, false);

        float h = centerHeight;
        AddGatherBlade(h * 0.45f, 12f, 1f, 1.0f, bodyRadius * 0.34f);
        AddGatherBlade(h * 1.05f, -9f, 1f, 1.08f, bodyRadius * 0.3f);
        AddGatherBlade(h * 1.6f, 6f, 1f, 0.9f, bodyRadius * 0.24f);

        // 吸い込まれる細い筋（数は少なく、脇役として暗め）
        var psGo = new GameObject("WindGatherStreaks");
        psGo.transform.SetParent(_gatherRoot, false);
        psGo.transform.localPosition = Vector3.up * centerHeight;
        _gatherPs = psGo.AddComponent<ParticleSystem>();
        _gatherPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float k = bodyRadius / 0.8f;
        var main = _gatherPs.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.3f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f * k, 0.08f * k);
        main.startColor = new Color(0.85f, 0.95f, 0.9f, 1f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 60;
        main.playOnAwake = false;
        var shape = _gatherPs.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = bodyRadius * 2.3f;
        shape.radiusThickness = 0f;
        var vel = _gatherPs.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.radial = new ParticleSystem.MinMaxCurve(-7.5f * k);
        vel.orbitalY = new ParticleSystem.MinMaxCurve(4.5f);
        vel.x = new ParticleSystem.MinMaxCurve(0f);
        vel.y = new ParticleSystem.MinMaxCurve(0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f);
        var col = _gatherPs.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(GrowThenErode());
        var emission = _gatherPs.emission;
        emission.rateOverTime = 8f;
        ConfigureStreakRenderer(psGo.GetComponent<ParticleSystemRenderer>(), 0.06f, 3f);

        root.SetActive(false);
    }

    void AddGatherBlade(float height, float tilt, float spinSign, float radiusScale, float width)
    {
        var pivot = new GameObject("WindBladePivot").transform;
        pivot.SetParent(_gatherRoot, false);
        pivot.localPosition = Vector3.up * height;
        pivot.localRotation = Quaternion.Euler(tilt, 0f, tilt * 0.6f);
        var go = new GameObject("WindBlade");
        go.transform.SetParent(pivot, false);
        go.AddComponent<MeshFilter>().sharedMesh = s_arcMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = RushPalette.Variant(s_bladeMat, _element);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        _gatherBlades.Add(new Blade
        {
            pivot = pivot,
            blade = go.transform,
            renderer = mr,
            height = height,
            spinSign = spinSign,
            radiusScale = radiusScale,
            width = width,
        });
    }

    void EnsureDashParts()
    {
        if (_dashRoot != null)
            return;

        var root = new GameObject("WindDash");
        _dashRoot = root.transform;
        _dashRoot.SetParent(transform, false);

        // 2 本のらせんの刃（180 度ずらし）。体の前後に巻き付き、進む向きの軸で回り続ける。
        for (int i = 0; i < 2; i++)
        {
            var go = new GameObject("WindHelix" + i);
            go.transform.SetParent(_dashRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = s_helixMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = RushPalette.Variant(s_bladeMat, _element);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _dashBlades.Add(new Blade { blade = go.transform, renderer = mr, angle = i * 180f, spinSign = 1f });
        }
        root.SetActive(false);

        // 後ろへ流れ去る細い筋（世界に残す）。数は抑える。
        var psGo = new GameObject("WindTrailStreaks");
        psGo.transform.SetParent(_dashRoot, false);
        psGo.transform.localPosition = new Vector3(0f, 0f, 0.6f);
        _trailPs = psGo.AddComponent<ParticleSystem>();
        _trailPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float k = bodyRadius / 0.8f;
        var main = _trailPs.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.22f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f * k, 0.07f * k);
        main.startColor = new Color(0.9f, 1f, 0.95f, 1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;
        main.playOnAwake = false;
        var shape = _trailPs.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 1.3f;
        shape.radiusThickness = 0.3f;
        var vel = _trailPs.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f);
        vel.y = new ParticleSystem.MinMaxCurve(0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f);
        var col = _trailPs.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(GrowThenErode());
        var emission = _trailPs.emission;
        emission.rateOverTime = 70f;
        ConfigureStreakRenderer(psGo.GetComponent<ParticleSystemRenderer>(), 0.06f, 3f);
    }

    void SpawnRing(Vector3 position, Quaternion rotation, float startScale, float endScale, float life)
    {
        var go = new GameObject("WindRing");
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = Vector3.one * startScale;
        go.AddComponent<MeshFilter>().sharedMesh = s_ringMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = RushPalette.Variant(s_ringMat, _element);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        _transients.Add(new Transient
        {
            transform = go.transform,
            renderer = mr,
            life = life,
            startScale = Vector3.one * startScale,
            endScale = Vector3.one * endScale,
        });
    }

    void SpawnFlash(Vector3 position, float size, float life)
    {
        var go = new GameObject("WindFlash");
        go.transform.position = position;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.duration = 0.05f;
        main.startLifetime = life;
        main.startSpeed = 0f;
        main.startSize = size;
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1;
        main.playOnAwake = false;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var shape = ps.shape;
        shape.enabled = false;
        var sizeOver = ps.sizeOverLifetime;
        sizeOver.enabled = true;
        sizeOver.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.15f));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(ErodeOut());
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
        var pr = go.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = RushPalette.Variant(s_flashMat, _element);
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;
        ps.Play(true);
    }

    void SpawnBurst(Vector3 center, Vector3 dir)
    {
        var go = new GameObject("WindBurst");
        go.transform.position = center;
        go.transform.rotation = Quaternion.LookRotation(-dir, Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float k = bodyRadius / 0.8f;
        var main = ps.main;
        main.loop = false;
        main.duration = 0.05f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.26f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(9f * k, 15f * k);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f * k, 0.09f * k);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 30;
        main.playOnAwake = false;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 60f;
        shape.radius = bodyRadius * 0.5f;
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = new ParticleSystem.MinMaxCurve(2f * k);
        limit.dampen = 0.15f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(ErodeOut());
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
        ConfigureStreakRenderer(go.GetComponent<ParticleSystemRenderer>(), 0.04f, 3f);
        ps.Play(true);
    }

    void ConfigureStreakRenderer(ParticleSystemRenderer pr, float velocityScale, float lengthScale)
    {
        pr.sharedMaterial = RushPalette.Variant(s_streakMat, _element);
        pr.renderMode = ParticleSystemRenderMode.Stretch;
        pr.velocityScale = velocityScale;
        pr.lengthScale = lengthScale;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;
        pr.sortingFudge = -2f;
    }

    /// <summary>粒のアルファ＝削れの量（シェーダーが 1−a で削る）。最初は削れた状態から育ち、後半で削れて消える。</summary>
    static Gradient GrowThenErode()
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.2f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static Gradient ErodeOut()
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.45f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static Vector3 FlatOr(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 1e-6f)
            v = fallback;
        return v.normalized;
    }

    // ------------------------------------------------------------------ メッシュ

    static Color[] WhiteColors(int count)
    {
        var c = new Color[count];
        for (int i = 0; i < count; i++)
            c[i] = Color.white;
        return c;
    }

    static int[] StripTriangles(int segments)
    {
        var tris = new int[segments * 6];
        for (int i = 0; i < segments; i++)
        {
            int v = i * 2;
            int t = i * 6;
            tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
            tris[t + 3] = v + 1; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
        }
        return tris;
    }

    /// <summary>
    /// 半径 1・幅 1 の円弧の刃（水平）。UV.x = 尾 0 → 先 1。
    /// 先は +Y 回転（上から見て時計回り）の進む側に置く ―― 回すと先頭が前を切り、尾が後ろへ流れる。
    /// </summary>
    static Mesh BuildArcMesh(int segments, float arcDegrees)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments;
            float a = -u * arcDegrees * Mathf.Deg2Rad;
            float x = Mathf.Cos(a);
            float z = Mathf.Sin(a);
            verts[i * 2] = new Vector3(x, -0.5f, z);
            verts[i * 2 + 1] = new Vector3(x, 0.5f, z);
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
        }
        var mesh = new Mesh { name = "WindArc" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = WhiteColors(verts.Length);
        mesh.triangles = StripTriangles(segments);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);
        return mesh;
    }

    /// <summary>
    /// 進む向き（+Z）の軸に巻き付くらせんの刃（半径の単位 = 体の半径）。
    /// 尾（UV.x=0）は体の後ろで広く、先（UV.x=1）は鼻先の前で細く締まる。幅は軸方向。
    /// </summary>
    static Mesh BuildHelixMesh(int segments)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments;
            float a = u * 300f * Mathf.Deg2Rad;
            float z = Mathf.Lerp(-2.1f, 0.95f, u);
            float r = Mathf.Lerp(1.35f, 0.75f, u * u);
            float w = Mathf.Lerp(0.55f, 0.32f, u);
            var c = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.9f, z);
            verts[i * 2] = c + new Vector3(0f, 0f, -w * 0.5f);
            verts[i * 2 + 1] = c + new Vector3(0f, 0f, w * 0.5f);
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
        }
        var mesh = new Mesh { name = "WindHelix" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = WhiteColors(verts.Length);
        mesh.triangles = StripTriangles(segments);
        mesh.bounds = new Bounds(new Vector3(0f, 0f, -0.5f), new Vector3(3.2f, 3.2f, 3.6f));
        return mesh;
    }

    /// <summary>外径 1 の細い輪（XZ 面）。UV.x = 一周、UV.y = 内 0 / 外 1。</summary>
    static Mesh BuildRingMesh(int segments, float thickness)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var uvs = new Vector2[verts.Length];
        float inner = 1f - thickness;
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments;
            float a = u * Mathf.PI * 2f;
            float x = Mathf.Cos(a);
            float z = Mathf.Sin(a);
            verts[i * 2] = new Vector3(x * inner, 0f, z * inner);
            verts[i * 2 + 1] = new Vector3(x, 0f, z);
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
        }
        var mesh = new Mesh { name = "WindRing" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = WhiteColors(verts.Length);
        mesh.triangles = StripTriangles(segments);
        mesh.RecalculateBounds();
        return mesh;
    }
}
