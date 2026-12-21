using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔法を出す位置に魔法陣を出す。<b>持ち主ごとに 1 つ</b>（弾ごとではない）。
///
/// 流れ: 出現 → 溜め（回転と明るさが上がる）→ 発動（強く光る）→ 連射中（撃つ速さに応じて回る）→ 消える。
///
/// <b>位置と向きは、魔法の予兆と同じ式から毎フレーム取る</b>（<see cref="IPlayerSkillAimPreviewSource"/>）。
/// 弾が出る銃口と魔法陣の中心がずれない。ここで独自に銃口を決めると、予兆・弾・魔法陣の三者がいつかずれる。
///
/// <b>「撃った」の合図は <see cref="Pulse"/> 1 つ</b>。弾を実際に出す場所が呼ぶ。
/// 連射の速さは、合図の間隔からここで測る ―― 撃ち手が速さを渡す必要はなく、
/// ガトリングが加速すれば回転も勝手に速くなる。
///
/// 時間は <see cref="Time.deltaTime"/>（スケール時間）で進める。ポーズ中は止まり、ヒットストップ中は一瞬ゆっくりになる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicCircleController : MonoBehaviour
{
    sealed class LayerView
    {
        public Transform transform;
        public MeshRenderer renderer;
        public MagicCircleLayer definition;
        public float angle;
    }

    static Mesh s_quad;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_quad = null;

    MagicCircleStyle _style;
    IPlayerSkillAimPreviewSource _source;
    Func<PlayerAimPreviewContext> _contextProvider;

    GameObject _root;
    Light _light;
    GameObject _wave;

    /// <summary>撃ち出しの光（魔法陣の中心から撃つ向きへ飛ぶ光の筋と、芯の閃光）。</summary>
    ParticleSystem _launchBurst;
    ParticleSystem _launchCore;
    MeshRenderer _waveRenderer;
    readonly List<LayerView> _layers = new List<LayerView>();

    // モデル（演出プレハブ）の魔法陣。設定に circlePrefab があるときだけ使う。
    static readonly int BrightnessId = Shader.PropertyToID("_Brightness");

    // 真ん中から満ちる（2026-10-18）。DIMAZE/MagicCircleFill（Eric の加算シェーダーの複製に「満ちる半径」を足したもの）で描く。
    static readonly int FillCenterId = Shader.PropertyToID("_FillCenterWS");
    static readonly int FillRadiusId = Shader.PropertyToID("_FillRadiusWS");
    static readonly int FillSoftId = Shader.PropertyToID("_FillSoftWS");
    static readonly int FillEdgeWidthId = Shader.PropertyToID("_FillEdgeWidthWS");
    static readonly int FillEdgeBoostId = Shader.PropertyToID("_FillEdgeBoost");
    static readonly int UnfilledId = Shader.PropertyToID("_UnfilledAlpha");
    static Shader s_fillShader;
    static bool s_fillShaderLooked;
    static readonly Dictionary<Material, Material> s_fillMaterials = new Dictionary<Material, Material>();
    float _fill;

    // 吸われる（2026-10-20）。外側の層から順に剥がれて、ドレインホールの口へ飛んでいく。実時間で進む（止め・スロー中も見せる）
    bool _drainActive;
    float _drainT;
    float _drainSeconds = 0.55f;
    Func<Vector3> _drainMouth;
    Vector3[] _drainFrom;
    bool _drainCaptured;
    Vector3 _drainRootScale = Vector3.one;
    Quaternion[] _drainBaseRot;
    int[] _drainSortBase;
    /// <summary>吸われている間、魔法陣の描く順番をこれだけ上げる（渦より手前に）。</summary>
    public static int drainSortBoost = 200;

    /// <summary>剥がれる瞬間のふくらみ（1 + この値 倍）。敵の手元の魔法陣は小さいので大きめ。</summary>
    public static float drainSwell = 0.7f;

    /// <summary>今の中心（世界座標）。</summary>
    public Vector3 CenterWorld => _root != null ? _root.transform.position : _center;
    /// <summary>今の半径（m）。</summary>
    public float RadiusWorld => _style != null ? _style.radius * _sizeCurrent : 0.5f;
    /// <summary>設定の色（溜め・粒に使う）。</summary>
    public Color StyleColor => _style != null ? _style.baseColor : Color.white;

    /// <summary>吸われている最中（剥がれて口へ飛んでいる間）。</summary>
    public bool IsDraining => _drainActive;

    /// <summary>魔法陣の面の向き（表）。</summary>
    public Vector3 NormalWorld => _root != null ? _root.transform.forward : Vector3.forward;

    float _shatterHiddenUntil = -1f;
    /// <summary>
    /// 吸われた瞬間に粒にほどけた（2026-10-28）: 絵はその場で消す。持ち主がすぐ出し直しても、少しの間は出さない。
    /// 粒は呼ぶ側（PlayerDrainHoleSkill）が AbsorbShapeSampler.Circle で作る。
    /// </summary>
    public void ShatterHide(float suppressSeconds = 0.6f)
    {
        if (_carryActive)
            EndCarry();
        if (_drainActive)
            EndDrain();
        _presence = 0f;
        _holdUntil = 0f;
        _sustainUntil = 0f;
        _charging = false;
        _chargeTarget = 0f;
        _charge01 = 0f;
        _fill = 0f;
        _shatterHiddenUntil = Time.unscaledTime + Mathf.Max(0f, suppressSeconds);
        if (_root != null)
            _root.SetActive(false);
    }
    // 層の厚み（2026-10-19）。演出プレハブの部品を、大きい順（外枠）から小さい順（中心）へ並べ、満ちるほど見る人の側へ浮かせる。
    struct DepthPart { public Transform t; public Vector3 baseLocal; public Vector3 baseScale; public float size; public float rank01; }
    readonly List<DepthPart> _depthParts = new List<DepthPart>();
    bool _chargeDriven;
    float _shownAt;
    bool _modelUsesFill;
    Transform _modelSpin;
    float _modelSpinAngle;
    float _modelDiameter = 1f;
    readonly List<ParticleSystemRenderer> _modelRenderers = new List<ParticleSystemRenderer>();
    readonly List<float> _modelBaseBrightness = new List<float>();
    MaterialPropertyBlock _block;

    /// <summary>この部品の中の時計。Update が進める。検証で手動送りできるよう、Time.time を直接読まない。</summary>
    float _time;

    // 出入り
    float _presence;
    bool _charging;
    float _holdUntil;

    /// <summary>
    /// 「押している間」の保ち（連射の長押し・杖の一斉射の途中）。撃った瞬間に打ち切られない。
    /// <see cref="_holdUntil"/>（撃つ前の詠唱・撃った後の余韻）は撃った瞬間に短く打ち切る ―― 腕を下ろしても魔法陣が残らないように。
    /// </summary>
    float _sustainUntil;
    float _charge01;
    float _chargeTarget;

    // 姿勢
    Vector3 _position;
    Vector3 _direction = Vector3.forward;
    Vector3 _center;
    bool _hasPose;

    /// <summary>杖先はアニメで揺れるので、魔法陣はこの時定数で追う（弾は本物の杖先から出る）。</summary>
    const float PoseSmoothSeconds = 0.05f;
    float _poseDt;
    bool _smoothedValid;

    /// <summary>持ち主（体の根）から見た位置と向き。なめらかにするのはこちら ―― 体ごとの移動はなめらかにせず、そのまま付いていく。</summary>
    Vector3 _localCenter;
    Quaternion _localRotation = Quaternion.identity;

    // 閃光
    float _flashAge = 99f;
    /// <summary>いまの閃光の消える速さ（秒）。連射が速いほど短くして、1 発ごとにくっきり点滅させる。</summary>
    float _flashDecay = 0.25f;
    float _lastWaveAt = -99f;
    float _flashAmplitude;
    float _lastFlashAt = -99f;
    float _spinKick;

    // 連射
    float _lastPulseAt = -99f;
    float _shotRate;

    // 衝撃の輪
    float _waveAge = 99f;
    float _waveAmplitude;

    /// <summary>いまの撃つ速さ（発/秒）。合図の間隔から測った値。</summary>
    public float ShotRate => _shotRate;

    /// <summary>出ている最中か（消えかけを含む）。</summary>
    public bool IsVisible => _root != null && _root.activeSelf;

    /// <summary>
    /// 照準の近くで薄くするか。プレイヤーの魔法陣は ON（自分の狙いをふさがない）、<b>敵の魔法陣は OFF</b> ――
    /// 敵を狙うほど敵の予兆が薄くなっては、危険が読めなくなる。
    /// </summary>
    public bool FadeNearCrosshair { get; set; } = true;

    /// <summary>
    /// 明るさの倍率（2026-10-18・3 層の設置陣）。1 が普段どおり。置いてあるだけの陣を薄く出す・狙われた陣を点滅させるのに使う。
    /// </summary>
    public float BrightnessScale { get; set; } = 1f;

    /// <summary>光源を出さない（2026-10-18・部屋に何十個も置く陣で、点光源が並ばないように）。</summary>
    public bool SuppressLight { get; set; }

    public static MagicCircleController TryGet(Transform caster)
    {
        Transform owner = ResolveOwner(caster);
        return owner != null ? owner.GetComponent<MagicCircleController>() : null;
    }

    public static MagicCircleController For(Transform caster)
    {
        Transform owner = ResolveOwner(caster);
        if (owner == null)
            return null;

        MagicCircleController existing = owner.GetComponent<MagicCircleController>();
        return existing != null ? existing : owner.gameObject.AddComponent<MagicCircleController>();
    }

    /// <summary>
    /// 魔法陣の持ち主（キャラ 1 体の根）。<b>シーンの一番上（transform.root）ではない。</b>
    /// 2026-10-15: 敵が「Enemies」などの入れ物の子に並んでいると、root は全員同じ入れ物になり、
    /// 魔法陣が 1 つしか作られず、後から構えた敵（見張りとゴロツキ）が先の敵の魔法陣を奪っていた。
    /// 体力・戦闘状態・移動の部品を持つ一番近い親を、その 1 体とみなす。
    /// </summary>
    static Transform ResolveOwner(Transform caster)
    {
        if (caster == null)
            return null;
        Health health = caster.GetComponentInParent<Health>();
        if (health != null)
            return health.transform;
        EnemyCombatVitality vitality = caster.GetComponentInParent<EnemyCombatVitality>();
        if (vitality != null)
            return vitality.transform;
        UnityEngine.AI.NavMeshAgent agent = caster.GetComponentInParent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null)
            return agent.transform;
        CharacterController controller = caster.GetComponentInParent<CharacterController>();
        if (controller != null)
            return controller.transform;
        return caster.root;
    }

    /// <summary>この設定で、いま出ている（または出始めた）か。連射中に毎発呼ばれるので、作り直さず延命だけで済ませる判断に使う。</summary>
    public bool IsShowing(MagicCircleStyle style) => _style == style && _presence > 0f;

    /// <summary>
    /// 魔法陣を出す。何度呼んでもよい（設定が同じなら作り直さない）。
    /// <paramref name="source"/> と <paramref name="contextProvider"/> から、毎フレーム位置と向きを取る。
    /// </summary>
    /// <param name="charging">溜め中か。溜め中は消えない（<see cref="EndCharge"/> で降ろす）。</param>
    /// <param name="minVisibleSeconds">最低でもこの秒数は出しておく。</param>
    public void Show(
        MagicCircleStyle style,
        IPlayerSkillAimPreviewSource source,
        Func<PlayerAimPreviewContext> contextProvider,
        bool charging,
        float minVisibleSeconds)
    {
        if (style == null)
            return;

        if (_style != style)
        {
            _style = style;
            RebuildViews();
        }

        _source = source;
        _contextProvider = contextProvider;
        _charging = charging;
        if (_presence <= 0f && !_root_activeOrNull())
            _shownAt = _time; // 出し直し（満ちるのは 0 から）
        _holdUntil = Mathf.Max(_holdUntil, _time + Mathf.Max(0f, minVisibleSeconds));
    }

    /// <summary>出している時間を延ばす（連射中に毎発呼ぶ）。</summary>
    public void Extend(float seconds) => _holdUntil = Mathf.Max(_holdUntil, _time + Mathf.Max(0f, seconds));

    /// <summary>
    /// 押している間、出しておく（連射の長押し中・一斉射の途中で毎フレーム呼ぶ）。撃った瞬間に打ち切られない。
    /// 呼ばれなくなったら、最後の 1 発の余韻だけで消える。
    /// </summary>
    public void Sustain(float seconds) => _sustainUntil = Mathf.Max(_sustainUntil, _time + Mathf.Max(0f, seconds));

    int _poseOverrideUntilFrame = -1;

    /// <summary>
    /// 照準ソースより優先して、この位置・向きに置く（2026-10-14・溜めの間は手のひらに付ける）。
    /// 毎フレーム呼び続けている間だけ効く。呼ばれなくなれば照準ソースへ戻る。
    /// </summary>
    public void SetPoseOverride(Vector3 position, Vector3 direction)
    {
        if (direction.sqrMagnitude < 1e-6f)
            return;
        _position = position;
        _direction = direction.normalized;
        _hasPose = true;
        // 呼ぶ側（腕の姿勢が決まった後）と、この LateUpdate の順は決まっていないので、次のフレームまで効かせる。
        _poseOverrideUntilFrame = Time.frameCount + 1;
    }

    /// <summary>照準ソースが無いとき・検証用に、位置と向きを直接与える。</summary>
    public void SetFixedPose(Vector3 position, Vector3 direction)
    {
        if (direction.sqrMagnitude < 1e-6f)
            return;

        _position = position;
        _direction = direction.normalized;
        _hasPose = true;
    }

    /// <summary>溜めの量（0〜1）。回転と明るさに効く。</summary>
    public void SetCharge(float charge01)
    {
        _chargeTarget = Mathf.Clamp01(charge01);
        _chargeDriven = true; // 溜めの量を知らせてくる魔法 → 満ちる半径は溜めに合わせる
    }

    /// <summary>今どこまで満ちているか（0〜1。1 で外輪まで）。</summary>
    public float Fill01 => _fill;

    float _sizeTarget = 1f;
    float _sizeCurrent = 1f;

    /// <summary>
    /// 大きさの倍率（2026-10-14・長押しでストックを注ぎ込む溜め）。段階が上がるたびに渡すと、なめらかに育つ。
    /// 1 に戻すのを忘れると次の魔法も大きいまま出るので、溜めない発動では 1 を渡すこと。
    /// </summary>
    public void SetSizeMultiplier(float multiplier, bool immediate = false)
    {
        _sizeTarget = Mathf.Max(0.1f, multiplier);
        if (immediate)
            _sizeCurrent = _sizeTarget;
    }

    /// <summary>溜めを終える。そのまま少し残してから消える（撃った直後の閃光を見せるため）。<paramref name="fadeNow"/> なら残さない（中断）。</summary>
    /// <summary>
    /// 吸われた（2026-10-20）。消さずに、外側の層から順に一度ふくらんで剥がれ、<paramref name="mouth"/> の位置へ吸い込まれて消える。
    /// 中心の層が最後に着く（<paramref name="seconds"/> 後）。そのあいだは持ち主の EndCharge・中断では消えない。
    /// </summary>
    // ---- 口の前まで運ぶ（2026-11-05 本人「魔方陣を敵から外して、スペルイーターの口の前まで持ってきてから分解するのはどう？」）----
    bool _carryActive;
    float _carryT, _carrySeconds, _carryEndScale = 1f;
    Vector3 _carryFrom, _carryRootScale = Vector3.one;
    Quaternion _carryFromRot;
    Func<Vector3> _carryTarget, _carryFaceFrom;
    Action<Vector3, Vector3, float, Color> _carryArrive;
    bool _carryFadePrev = true;
    int[] _carrySortBase;

    /// <summary>口の前へ運ばれている最中か。</summary>
    public bool IsCarried => _carryActive;
    /// <summary>運ぶ時間のうち、最初に敵から引きはがされる（震えてふくらむ）割合。</summary>
    public static float CarryTearShare = 0.25f;

    /// <summary>
    /// 魔法陣を今の形のまま敵から外し、<paramref name="target"/>（口の前）まで運ぶ。
    /// 引きはがす（震えてふくらむ）→ 加速して口の前へ、運びながら <paramref name="faceFrom"/>（カメラ）へ面を向け、半径 <paramref name="endRadius"/> まで縮み、速く回る。
    /// 着いたら <paramref name="onArrive"/>(中心, 法線, 半径, 色)。そこで呼ぶ側が粒にして <see cref="ShatterHide"/> する。運べなければ false。
    /// </summary>
    public bool BeginCarry(Func<Vector3> target, Func<Vector3> faceFrom, float seconds, float endRadius, Action<Vector3, Vector3, float, Color> onArrive)
    {
        if (_style == null || _root == null || !_root.activeSelf || target == null || _carryActive)
            return false;
        if (_drainActive)
            EndDrain();
        _carryActive = true;
        _carryT = 0f;
        _carrySeconds = Mathf.Max(0.1f, seconds);
        _carryTarget = target;
        _carryFaceFrom = faceFrom;
        _carryArrive = onArrive;
        _carryFrom = _root.transform.position;
        _carryFromRot = _root.transform.rotation;
        _carryRootScale = _root.transform.localScale;
        float r0 = RadiusWorld;
        _carryEndScale = r0 > 1e-3f ? Mathf.Clamp(endRadius / r0, 0.25f, 1.2f) : 1f;
        _carryFadePrev = FadeNearCrosshair;
        FadeNearCrosshair = false;   // 照準の近くで薄くなる仕組みを止める（口の前は照準のすぐそば）
        _carrySortBase = new int[_modelRenderers.Count];
        for (int i = 0; i < _modelRenderers.Count; i++)
            if (_modelRenderers[i] != null) { _carrySortBase[i] = _modelRenderers[i].sortingOrder; _modelRenderers[i].sortingOrder = _carrySortBase[i] + drainSortBoost; }
        _flashAmplitude = 1f;
        _flashAge = 0f;
        _flashDecay = 0.35f;
        return true;
    }

    void TickCarry()
    {
        float udt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        _carryT += udt;
        float u = Mathf.Clamp01(_carryT / _carrySeconds);
        _presence = 1f;
        _fill = 1f;
        _charge01 = 1f;
        _chargeTarget = 1f;
        if (!_root.activeSelf)
            _root.SetActive(true);
        _flashAge += udt;
        _spinKick = Mathf.Lerp(120f, 900f, u * u);   // 引きはがされるほど速く回る
        ApplyVisuals(udt);

        Vector3 target = _carryTarget != null ? _carryTarget() : _carryFrom;
        Vector3 toT = target - _carryFrom;
        float dist = toT.magnitude;
        float tear = Mathf.Clamp01(CarryTearShare);
        Vector3 pos;
        float s;
        float e = 0f;
        if (u < tear)
        {
            // 引きはがす: その場で震えながらふくらみ、少しだけ口と反対へ踏ん張る
            float k = u / tear;
            float now = Time.unscaledTime;
            Vector3 shake = new Vector3(Mathf.PerlinNoise(now * 41f, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, now * 37f) - 0.5f, Mathf.PerlinNoise(now * 33f, 1.9f) - 0.5f) * 0.12f;
            pos = _carryFrom + shake - (dist > 1e-4f ? toT / dist : Vector3.zero) * (0.08f * Mathf.Sin(k * Mathf.PI));
            s = 1f + 0.2f * Mathf.Sin(k * Mathf.PI * 0.5f);
        }
        else
        {
            float k = (u - tear) / (1f - tear);
            e = k * k * (3f - 2f * k);
            float arc = Mathf.Sin(k * Mathf.PI) * Mathf.Min(0.35f, dist * 0.12f);
            pos = Vector3.Lerp(_carryFrom, target, e) + Vector3.up * arc;
            s = Mathf.Lerp(1.2f, _carryEndScale, e);
        }
        _root.transform.position = pos;
        _center = pos;
        Vector3 face = _carryFaceFrom != null ? _carryFaceFrom() : pos - _root.transform.forward;
        Vector3 fwd = face - pos;
        if (fwd.sqrMagnitude > 1e-4f)
            _root.transform.rotation = Quaternion.Slerp(_carryFromRot, Quaternion.LookRotation(fwd.normalized, Vector3.up), Mathf.Max(e, u * 0.5f));
        _root.transform.localScale = _carryRootScale * s;

        if (u >= 1f)
        {
            Vector3 c = pos;
            Vector3 n = _root.transform.forward;
            float rad = RadiusWorld * s;
            Color col = StyleColor;
            var cb = _carryArrive;
            EndCarry();
            if (cb != null)
            {
                try { cb(c, n, rad, col); } catch (Exception ex) { Debug.LogException(ex); }
            }
        }
    }

    void EndCarry()
    {
        _carryActive = false;
        _carryArrive = null;
        _carryTarget = null;
        _carryFaceFrom = null;
        FadeNearCrosshair = _carryFadePrev;
        _spinKick = 0f;
        if (_carrySortBase != null)
            for (int i = 0; i < _modelRenderers.Count && i < _carrySortBase.Length; i++)
                if (_modelRenderers[i] != null) _modelRenderers[i].sortingOrder = _carrySortBase[i];
        _carrySortBase = null;
        if (_root != null)
            _root.transform.localScale = _carryRootScale;
    }

    public void BeginDrain(Func<Vector3> mouth, float seconds = 0.55f)
    {
        if (_style == null || _root == null || !_root.activeSelf || mouth == null || _drainActive)
            return;
        _drainActive = true;
        _drainT = 0f;
        _drainSeconds = Mathf.Max(0.15f, seconds);
        _drainMouth = mouth;
        _drainCaptured = false;
        _drainRootScale = _root.transform.localScale;
        // 渦（透明）より手前に描く。後ろに回ると吸い込まれる姿が半分隠れた（2026-10-20）
        _drainSortBase = new int[_modelRenderers.Count];
        for (int i = 0; i < _modelRenderers.Count; i++)
            if (_modelRenderers[i] != null) { _drainSortBase[i] = _modelRenderers[i].sortingOrder; _modelRenderers[i].sortingOrder = _drainSortBase[i] + drainSortBoost; }
        // 掴まれた瞬間に一度強く光る
        _flashAmplitude = 1f;
        _flashAge = 0f;
        _flashDecay = 0.35f;
    }

    void TickDrain()
    {
        float udt = Time.unscaledDeltaTime;
        _drainT += udt;
        float u = Mathf.Clamp01(_drainT / _drainSeconds);
        _presence = 1f;
        _fill = 1f;
        // 溜めきった明るさのまま吸い込ませる。持ち主の中断（EndCharge）で溜めが 0 へ落ち、ふだんの暗さに戻って
        // 吸い込まれる途中で見えなくなっていた（2026-10-20）
        _charge01 = 1f;
        _chargeTarget = 1f;
        if (!_root.activeSelf)
            _root.SetActive(true);
        _flashAge += udt;
        ApplyVisuals(udt); // 回転・明るさ。層の位置はこの中で一度元へ戻るので、下で上書きする

        Vector3 mouth = _drainMouth != null ? _drainMouth() : _root.transform.position;
        if (_depthParts.Count == 0)
        {
            // 層を持たない魔法陣（画像の層）: 全体ごと縮みながら口へ
            float e = u * u;
            _root.transform.position = Vector3.Lerp(_center, mouth, e);
            _root.transform.localScale = _drainRootScale * Mathf.Lerp(1f, 0.05f, e);
        }
        else
        {
            if (!_drainCaptured || _drainFrom == null || _drainFrom.Length != _depthParts.Count)
            {
                _drainFrom = new Vector3[_depthParts.Count];
                _drainBaseRot = new Quaternion[_depthParts.Count];
                for (int i = 0; i < _depthParts.Count; i++)
                {
                    _drainFrom[i] = _depthParts[i].t != null ? _depthParts[i].t.position : _center;
                    _drainBaseRot[i] = _depthParts[i].t != null ? _depthParts[i].t.localRotation : Quaternion.identity;
                }
                _drainCaptured = true;
            }
            DrainPartsIntoVortex(u, mouth);
            if (u >= 1f)
                EndDrain();
            return;
            for (int i = 0; i < _depthParts.Count; i++)
            {
                DepthPart part = _depthParts[i];
                if (part.t == null) continue;
                // 外枠（rank 0）から先に、中心（rank 1）が最後
                float delay = part.rank01 * 0.4f;
                float p = Mathf.Clamp01((u - delay) / 0.6f);
                // 前 25%: その場でふくらむ（剥がれる）／後 75%: 口へ加速しながら縮む
                float swell = p < 0.25f ? Mathf.Sin(p / 0.25f * Mathf.PI * 0.5f) : 1f;
                float fly = p < 0.25f ? 0f : (p - 0.25f) / 0.75f;
                float e = fly * fly;
                part.t.position = Vector3.Lerp(_drainFrom[i], mouth, e);
                part.t.localScale = part.t.localScale * ((1f + drainSwell * swell) * Mathf.Lerp(1f, 0.06f, e));
            }
        }

        if (u >= 1f)
            EndDrain();
    }

    /// <summary>
    /// 層ごとに: 抵抗（震えながらふくらみ、速く回る）→ 渦の奥へ、らせんを描きながら加速して縮み、縁から吸い込まれる（2026-10-20 v2）。
    /// 外枠が先、中心が最後。
    /// </summary>
    void DrainPartsIntoVortex(float u, Vector3 target)
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < _depthParts.Count; i++)
        {
            DepthPart part = _depthParts[i];
            if (part.t == null) continue;
            float delay = part.rank01 * 0.38f;
            float p = Mathf.Clamp01((u - delay) / 0.62f);
            Vector3 from = _drainFrom[i];
            Vector3 toTarget = target - from;
            float dist = toTarget.magnitude;
            Vector3 dir = dist > 1e-4f ? toTarget / dist : _root.transform.forward;

            // 抵抗: 前 30%
            float resist = p < 0.3f ? p / 0.3f : 1f;
            float swell = p < 0.3f ? Mathf.Sin(resist * Mathf.PI * 0.5f) : 1f;
            float shakeAmp = (p < 0.3f ? 0.06f : 0.02f * (1f - p)) * (1f + drainSwell);
            Vector3 shake = new Vector3(
                Mathf.PerlinNoise(now * 31f, i * 7.1f) - 0.5f,
                Mathf.PerlinNoise(i * 3.3f, now * 29f) - 0.5f,
                Mathf.PerlinNoise(now * 27f + i, 0.5f) - 0.5f) * (2f * shakeAmp);

            // 吸い込み: 後 70%
            float fly = p < 0.3f ? 0f : (p - 0.3f) / 0.7f;
            float e = fly * fly * fly;
            Vector3 side = Vector3.Cross(dir, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(dir, Vector3.right);
            side.Normalize();
            Vector3 up = Vector3.Cross(side, dir);
            float ang = (e * 2.2f + i * 0.9f) * Mathf.PI;
            float spiralR = Mathf.Max(0.15f, dist * 0.45f) * Mathf.Sin(Mathf.PI * Mathf.Min(1f, fly * 1.1f)) * (1f - e);
            Vector3 spiral = (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * spiralR;

            part.t.position = Vector3.Lerp(from, target, e) + spiral + shake;

            // 回転: 抵抗で速く回り、吸い込みでさらに加速。終盤は縁を渦へ向けて倒れ込む
            float spin = (resist * 240f + e * 1080f) * (i % 2 == 0 ? 1f : -1f);
            Quaternion baseWorld = (part.t.parent != null ? part.t.parent.rotation : Quaternion.identity) * _drainBaseRot[i];
            Quaternion spun = baseWorld * Quaternion.Euler(0f, 0f, spin);
            Quaternion edgeOn = Quaternion.LookRotation(Vector3.Cross(dir, up).sqrMagnitude > 1e-4f ? up : Vector3.forward, dir);
            part.t.rotation = Quaternion.Slerp(spun, edgeOn * Quaternion.Euler(0f, 0f, spin), e * 0.85f);

            float scale = (1f + drainSwell * swell * (1f - 0.5f * e)) * Mathf.Lerp(1f, 0.04f, e);
            part.t.localScale = part.t.localScale * scale;
        }
    }

    void EndDrain()
    {
        _drainActive = false;
        _drainMouth = null;
        if (_drainBaseRot != null)
            for (int i = 0; i < _depthParts.Count && i < _drainBaseRot.Length; i++)
                if (_depthParts[i].t != null) _depthParts[i].t.localRotation = _drainBaseRot[i];
        _drainBaseRot = null;
        if (_drainSortBase != null)
            for (int i = 0; i < _modelRenderers.Count && i < _drainSortBase.Length; i++)
                if (_modelRenderers[i] != null) _modelRenderers[i].sortingOrder = _drainSortBase[i];
        _drainSortBase = null;
        _drainCaptured = false;
        _presence = 0f;
        _holdUntil = 0f;
        _sustainUntil = 0f;
        _charging = false;
        if (_root != null)
        {
            _root.transform.localScale = _drainRootScale;
            _root.SetActive(false);
        }
        _fill = 0f;
        _charge01 = 0f;
        _chargeTarget = 0f;
        _flashAmplitude = 0f;
        _flashAge = 99f;
        _smoothedValid = false;
    }

    public void EndCharge(bool fadeNow = false)
    {
        _charging = false;
        _chargeTarget = 0f;
        if (fadeNow)
            _holdUntil = 0f;
    }

    /// <summary>
    /// <b>撃った。</b>強く光らせ、ぽこっと膨らませ、衝撃の輪を広げ、回転を一瞬速くする。
    /// 撃つ速さはここで合図の間隔から測り、連射中の回転に使う。
    /// </summary>
    /// <param name="power01">この 1 発の強さ（0〜1）。大きい弾ほど強く光らせる。</param>
    public void Pulse(float power01 = 1f)
    {
        if (_style == null)
            return;

        float since = _time - _lastPulseAt;

        // 1 秒以上空いたら単発扱い。続けて撃っているときだけ「速さ」になる。
        // 0.04 秒未満の合図は同じ一斉射（同じフレームに出る複数の槍など）とみなして、速さの測定に使わない ――
        // 使うと、1 回の一斉射が「毎秒数十発」に見えて、回転が跳ね上がる。
        if (since >= 1f)
            _shotRate = 0f;
        else if (since >= 0.04f)
            _shotRate = Mathf.Lerp(_shotRate, Mathf.Min(25f, 1f / since), 0.4f);
        _lastPulseAt = _time;

        // 連射中も 1 発ごとにはっきり光らせる（撃っているのが魔法陣から読めるように）。
        // その代わり閃光の残りを撃つ間隔に合わせて短くし、次の 1 発までに暗く戻す ―― 光りっぱなしにせず、点滅にする。
        float power = Mathf.Clamp01(power01);
        float rapid01 = Mathf.Clamp01((_shotRate - 3f) / 9f);
        float amplitude = power * Mathf.Lerp(1f, _style.rapidFlashAmplitude, rapid01);

        float baseDecay = Mathf.Max(0.02f, _style.flashDecaySeconds);
        float newDecay = _shotRate > 1f
            ? Mathf.Min(baseDecay, Mathf.Max(0.015f, _style.rapidBlinkDecayFraction / _shotRate))
            : baseDecay;

        // 弱い閃光で、まだ残っている強い閃光を消さない。
        float current = _flashAmplitude * Mathf.Exp(-_flashAge / _flashDecay);
        _flashDecay = newDecay;
        if (amplitude >= current)
        {
            _flashAmplitude = amplitude;
            _flashAge = 0f;
        }

        _lastFlashAt = _time;
        _fill = 1f; // 撃った ＝ 満ちきっている
        _spinKick = Mathf.Max(_spinKick, _style.pulseSpinKickDegrees * amplitude);
        // 撃った後は短い余韻だけ残して消す（長く残すと、腕を下ろしても魔法陣が浮いて見える）。
        // 詠唱中の「最低これだけ出す」も、撃った瞬間に打ち切る。押している間の保ち（Sustain）は別に持つので打ち切られない。
        _holdUntil = _time + _style.lingerAfterPulseSeconds;

        // 衝撃の輪は、前の輪が広がりきるまで出し直さない（連射で毎発やり直すと、輪がぴくぴく震えて見える）。
        // 魔法陣の中心から、撃つ向きへ光の筋を飛ばす ―― 弾が魔法陣から出たことを見せる。
        EmitLaunchBurst(amplitude);

        if (amplitude > 0.5f && _time - _lastWaveAt >= 0.28f)
        {
            _waveAge = 0f;
            _waveAmplitude = amplitude;
            _lastWaveAt = _time;
        }
    }

    // アニメと移動が済んだ後（LateUpdate）で、今フレームの杖先・手の位置を読む。
    // Update で読むと、骨が 1 フレーム前の位置のままで、動いている間に魔法陣が遅れて見える。
    /// <summary>
    /// <b>撃つ直前の合図</b>（敵の予兆）。強く光って、ぽこっと膨らみ、回転が跳ねる。撃ち出しの光は出さない ―― 本物の発射と見分けがつくように。
    /// 光はいつもの閃光より少し長く残す（「今から来る」を読む時間）。
    /// </summary>
    public void Warn(float strength01 = 1f)
    {
        if (_style == null)
            return;

        float amplitude = Mathf.Clamp01(strength01);
        _fill = 1f; // 撃つ直前の合図 ＝ 満ちきった
        float current = _flashAmplitude * Mathf.Exp(-_flashAge / Mathf.Max(0.015f, _flashDecay));
        if (amplitude >= current)
        {
            _flashAmplitude = amplitude;
            _flashAge = 0f;
            _flashDecay = Mathf.Max(0.3f, _style.flashDecaySeconds * 1.4f);
        }

        _spinKick = Mathf.Max(_spinKick, _style.pulseSpinKickDegrees * 2f * amplitude);
        if (_time - _lastWaveAt >= 0.28f)
        {
            _waveAge = 0f;
            _waveAmplitude = amplitude;
            _lastWaveAt = _time;
        }
    }

    bool _root_activeOrNull() => _root != null && _root.activeSelf;

    /// <summary>
    /// 層の厚み（2026-10-19）: 満ちるほど、小さい部品（中心）を見る人の側へ浮かせる。発動前はぺちゃんこ、満ちきると開ききる。
    /// 「見る人の側」＝カメラのいる側（床の陣なら上、こちらを狙う敵の陣ならこちら、自分の手の陣なら自分の側）。
    /// </summary>
    void ApplyLayerDepth(float modelScale)
    {
        if (_depthParts.Count == 0 || _root == null)
            return;
        float open = _style.layerDepthOpen ? Mathf.SmoothStep(0f, 1f, _fill) : 0f;
        Vector3 n = _root.transform.forward;
        Camera cam = Camera.main;
        float side = 1f;
        if (cam != null && Vector3.Dot(cam.transform.position - _root.transform.position, n) < 0f)
            side = -1f;
        float total = _style.radius * _sizeCurrent * _style.layerDepth * open;
        for (int i = 0; i < _depthParts.Count; i++)
        {
            DepthPart p = _depthParts[i];
            if (p.t == null || p.t.parent == null) continue;
            Vector3 basePos = p.t.parent.TransformPoint(p.baseLocal);
            p.t.position = basePos + n * (side * total * p.rank01);
            float grow = 1f + (_style.layerDepthOpen ? _style.layerScaleBoost * open * p.rank01 : 0f);
            p.t.localScale = p.baseScale * grow;
        }
    }

    /// <summary>
    /// 満ちる半径（0〜1）を進める（2026-10-18）。
    ///  ・溜めの量を知らせてくる魔法（SetCharge）→ 溜めそのまま（なめらかにしない ―― 遅れると、満ちる前に撃って見える）。減らない
    ///  ・知らせてこない魔法 → 出てから autoFillSeconds で満ちる（溜め中の魔法は、最初の数フレームだけ知らせを待つ）
    ///  ・撃った（Pulse）・撃つ直前の合図（Warn）→ 満ちきる
    /// </summary>
    void UpdateFill(float dt)
    {
        if (!_style.radialFill)
        {
            _fill = 1f;
            return;
        }
        if (_chargeDriven && _charging)
        {
            _fill = Mathf.Max(_fill, _chargeTarget);
            return;
        }
        if (_charging && !_chargeDriven && _time - _shownAt < 0.06f)
            return;
        if (!_chargeDriven || !_charging)
            _fill = Mathf.MoveTowards(_fill, 1f, dt / Mathf.Max(0.01f, _style.autoFillSeconds));
    }

    /// <summary>演出プレハブの材質を、満ちる半径つきの複製シェーダーへ（元の材質の値はそのまま）。</summary>
    static Material FillMaterialFor(Material original)
    {
        if (original == null) return null;
        if (!s_fillShaderLooked)
        {
            s_fillShaderLooked = true;
            var template = Resources.Load<Material>("MagicCircle/M_MagicCircleFill");
            s_fillShader = template != null ? template.shader : Shader.Find("DIMAZE/MagicCircleFill");
        }
        if (s_fillShader == null || original.shader == null || original.shader.name != "Eric/URP_AdditiveFlow_HDR")
            return original;
        if (s_fillMaterials.TryGetValue(original, out Material m) && m != null)
            return m;
        m = new Material(original) { name = original.name + " (Fill)" };
        m.shader = s_fillShader;
        s_fillMaterials[original] = m;
        return m;
    }

    void LateUpdate() => Tick(Time.deltaTime);

    /// <summary>1 フレーム進める。Update が呼ぶ。検証では手動で呼んで時間を送る。</summary>
    public void Tick(float dt)
    {
        if (_style == null || dt < 0f)
            return;

        if (_root == null)
            RebuildViews();
        if (_root == null)
            return;
        if (Time.unscaledTime < _shatterHiddenUntil)
        {
            if (_root.activeSelf) _root.SetActive(false);
            _presence = 0f;
            return;
        }

        _time += dt;
        _poseDt = dt;
        _sizeCurrent = Mathf.Lerp(_sizeCurrent, _sizeTarget, 1f - Mathf.Exp(-14f * dt));

        if (_carryActive)
        {
            TickCarry();
            return;
        }

        if (_drainActive)
        {
            TickDrain();
            return;
        }

        bool wanted = _charging || _time < _holdUntil || _time < _sustainUntil;
        float step = wanted
            ? dt / Mathf.Max(0.01f, _style.appearSeconds)
            : -dt / Mathf.Max(0.01f, _style.fadeSeconds);
        _presence = Mathf.Clamp01(_presence + step);

        if (_presence <= 0f && !wanted)
        {
            if (_root.activeSelf)
                _root.SetActive(false);

            // 消えているあいだは時間が進まないので、撃つ速さ・閃光・溜めが古いまま残る。
            // 次に出たとき、前の連射の回転や閃光が混ざらないよう、ここで平時へ戻す。
            _shotRate = 0f;
            _spinKick = 0f;
            _charge01 = 0f;
            _sizeTarget = 1f;
            _sizeCurrent = 1f;
            _chargeTarget = 0f;
            _flashAmplitude = 0f;
            _flashAge = 99f;
            _waveAge = 99f;
            _smoothedValid = false;
            _fill = 0f;
            _chargeDriven = false;
            return;
        }

        if (!_hasPose && !UpdatePose())
            return;

        if (!_root.activeSelf)
            _root.SetActive(true);

        UpdatePose();

        _charge01 = Mathf.MoveTowards(_charge01, _chargeTarget, dt * 3f);
        UpdateFill(dt);
        _flashAge += dt;
        _waveAge += dt;
        _spinKick = Mathf.MoveTowards(_spinKick, 0f, dt * Mathf.Max(30f, _style.pulseSpinKickDegrees * 4f));
        if (_time - _lastPulseAt > 0.5f)
            _shotRate = Mathf.MoveTowards(_shotRate, 0f, dt * 8f);

        ApplyVisuals(dt);
    }

    /// <summary>照準ソースから位置と向きを取り、根へ置く。取れなければ前回の姿勢のまま。姿勢が一度も無ければ false。</summary>
    bool UpdatePose()
    {
        if (_source != null && _contextProvider != null && Time.frameCount > _poseOverrideUntilFrame)
        {
            PlayerAimPreviewContext context = _contextProvider();
            if (_source.TryBuildAimPreview(in context, out PlayerSkillAimPreview preview))
            {
                Vector3 direction = preview.launchVelocity.sqrMagnitude > 1e-6f
                    ? preview.launchVelocity
                    : preview.impactPoint - preview.muzzle;
                if (direction.sqrMagnitude > 1e-6f)
                {
                    _position = preview.muzzle;
                    _direction = direction.normalized;
                    _hasPose = true;
                }
            }
        }

        if (!_hasPose)
            return false;

        Vector3 center = _position + Vector3.up * _style.heightOffset;
        Quaternion rotation;

        switch (_style.orientation)
        {
            case MagicCircleOrientation.Horizontal:
            {
                Vector3 flat = _direction;
                flat.y = 0f;
                flat = flat.sqrMagnitude < 1e-4f ? Vector3.forward : flat.normalized;
                // 板の正面（+Z）を真上へ、板の上方向を撃つ向きへ。
                rotation = Quaternion.LookRotation(Vector3.up, flat);
                center += flat * _style.forwardOffset;
                break;
            }

            case MagicCircleOrientation.FaceCamera:
            {
                Camera camera = PlayerAimUtility.ResolveAimCamera(null);
                rotation = camera != null
                    ? camera.transform.rotation
                    : PlayerAimUtility.BuildAimRotation(_direction, Vector3.forward);
                center += _direction * _style.forwardOffset;
                break;
            }

            default:
            {
                Vector3 facing = _direction;
                if (Mathf.Abs(_style.pitchOffsetDegrees) > 0.01f)
                {
                    Vector3 right = Vector3.Cross(Vector3.up, facing);
                    if (right.sqrMagnitude > 1e-4f)
                        facing = Quaternion.AngleAxis(-_style.pitchOffsetDegrees, right.normalized) * facing;
                }

                rotation = PlayerAimUtility.BuildAimRotation(facing, Vector3.forward);
                center += facing * _style.forwardOffset;
                break;
            }
        }

        // 杖先の揺れだけをなめらかにする。<b>体から見た位置</b>でなめらかにするので、
        // 体ごと動いているときは遅れずにぴったり付いていく（世界の位置でなめらかにすると、横移動で後ろへずれる）。
        // 出始め・大きく飛んだとき（2m 超）は追わずに置く。
        Vector3 local = transform.InverseTransformPoint(center);
        Quaternion localRot = Quaternion.Inverse(transform.rotation) * rotation;
        if (_smoothedValid && _poseDt > 0f && (local - _localCenter).sqrMagnitude < 4f)
        {
            float k = 1f - Mathf.Exp(-_poseDt / PoseSmoothSeconds);
            local = Vector3.Lerp(_localCenter, local, k);
            localRot = Quaternion.Slerp(_localRotation, localRot, k);
        }

        _smoothedValid = true;
        _localCenter = local;
        _localRotation = localRot;
        center = transform.TransformPoint(local);
        rotation = transform.rotation * localRot;
        _center = center;
        _root.transform.SetPositionAndRotation(center, rotation);
        return true;
    }

    void ApplyVisuals(float dt)
    {
        float decay = Mathf.Max(0.015f, _flashDecay);
        float flashEnvelope = _flashAmplitude * Mathf.Exp(-_flashAge / decay);
        float flash = flashEnvelope * Mathf.Max(0f, _style.flashPeakMultiplier - 1f);
        float punchEnvelope = _flashAmplitude * Mathf.Exp(-_flashAge / Mathf.Max(0.015f, Mathf.Min(_style.scalePunchSeconds, decay * 0.8f)));
        float punch = 1f + _style.scalePunch * punchEnvelope;

        // 連射中は、発と発のあいだを暗めに落とす。そこへ 1 発ごとの閃光が乗って、はっきりした点滅になる。
        // 溜めは逆に、溜まるほど明るく保つ（溜めと連射は同時に起きない）。
        float sustain = Mathf.Clamp01((_shotRate - 1f) / 6f);
        float chargeBright = Mathf.Lerp(_style.idleBrightness, 1f, _charge01);
        float baseBright = Mathf.Lerp(chargeBright, _style.rapidBaseBrightness, sustain);
        float brightness = (baseBright + flash) * Mathf.Max(0f, BrightnessScale);

        float spinMultiplier = Mathf.Lerp(1f, _style.chargeSpinMultiplier, _charge01);
        float sustainSpin = Mathf.Min(_style.maxSustainSpinDegrees, _shotRate * _style.sustainSpinPerShotRate);

        float clearance = ComputeAimClearance(_center);
        float presenceScale = Mathf.Lerp(0.35f, 1f, EaseOutBack(_presence));
        Color blended = Color.Lerp(_style.baseColor, _style.flashColor, Mathf.Clamp01(flashEnvelope));

        _block ??= new MaterialPropertyBlock();

        for (int i = 0; i < _layers.Count; i++)
        {
            LayerView view = _layers[i];
            MagicCircleLayer layer = view.definition;

            float direction = layer.spinDegreesPerSecond < 0f ? -1f : 1f;
            float angularSpeed = layer.spinDegreesPerSecond * spinMultiplier + direction * (sustainSpin + _spinKick);
            view.angle += angularSpeed * dt;
            view.transform.localRotation = Quaternion.Euler(0f, 0f, view.angle);

            float diameter = _style.radius * 2f * layer.scale * presenceScale * punch * _sizeCurrent;
            view.transform.localScale = new Vector3(diameter, diameter, 1f);

            Color color = blended * layer.tint * brightness;
            color.a = _presence * layer.alpha * clearance;

            view.renderer.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, color);
            _block.SetTexture(BaseMapId, layer.texture);
            view.renderer.SetPropertyBlock(_block);
        }

        // モデル: 全体を回し、大きさを radius に合わせ、明るさ（閃光・点滅・出入り・照準の近く）を _Brightness で掛ける。
        if (_modelSpin != null)
        {
            float modelSpin = _style.prefabSpinDegreesPerSecond * spinMultiplier + sustainSpin + _spinKick;
            _modelSpinAngle += modelSpin * dt;
            _modelSpin.localRotation = Quaternion.Euler(0f, 0f, _modelSpinAngle);
            float s = _style.radius * 2f / _modelDiameter * presenceScale * punch * _sizeCurrent;
            _modelSpin.localScale = new Vector3(s, s, s);
            ApplyLayerDepth(s);

            float k = brightness * _presence * clearance;
            for (int i = 0; i < _modelRenderers.Count; i++)
            {
                ParticleSystemRenderer r = _modelRenderers[i];
                if (r == null)
                    continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(BrightnessId, _modelBaseBrightness[i] * k);
                if (_modelUsesFill)
                {
                    float outer = Mathf.Max(0.01f, _style.radius * presenceScale * punch * _sizeCurrent);
                    bool on = _style.radialFill && !_drainActive; // 吸われている間は層が中心から離れるので、満ちる半径で暗くしない
                    _block.SetVector(FillCenterId, _root.transform.position);
                    _block.SetFloat(FillRadiusId, on ? _fill * outer * 1.15f : 100000f);
                    _block.SetFloat(FillSoftId, outer * 0.08f);
                    _block.SetFloat(FillEdgeWidthId, outer * 0.05f);
                    _block.SetFloat(FillEdgeBoostId, on ? _style.fillEdgeBoost * (1f - Mathf.SmoothStep(0.9f, 1f, _fill)) : 0f);
                    _block.SetFloat(UnfilledId, on ? _style.unfilledBrightness : 1f);
                }
                r.SetPropertyBlock(_block);
            }
        }

        if (_light != null && _light.enabled == SuppressLight)
            _light.enabled = !SuppressLight;
        if (_light != null && !SuppressLight)
        {
            _light.color = _style.lightColor;
            _light.range = _style.lightRange;
            _light.intensity = _style.lightPeakIntensity * (flashEnvelope + 0.15f * brightness * _presence);
        }

        UpdateWave(clearance);
    }

    /// <summary>撃った瞬間に広がる細い衝撃の輪。0.3 秒で広がりきって消える。</summary>
    void UpdateWave(float clearance)
    {
        if (_wave == null)
            return;

        const float Life = 0.3f;
        bool on = _style.shockwaveTexture != null && _waveAge < Life;
        if (_wave.activeSelf != on)
            _wave.SetActive(on);
        if (!on)
            return;

        float u = _waveAge / Life;
        float eased = 1f - Mathf.Pow(1f - u, 3f);
        float diameter = _style.radius * 2f * Mathf.Lerp(0.9f, 1.9f, eased) * _sizeCurrent;
        _wave.transform.localScale = new Vector3(diameter, diameter, 1f);

        Color color = _style.flashColor * 1.4f;
        color.a = (1f - u) * (1f - u) * _waveAmplitude * 0.8f * clearance;

        _waveRenderer.GetPropertyBlock(_block);
        _block.SetColor(BaseColorId, color);
        _block.SetTexture(BaseMapId, _style.shockwaveTexture);
        _waveRenderer.SetPropertyBlock(_block);
    }

    /// <summary>
    /// 円の中心が画面の照準に近いほど薄くする。
    /// 銃口は画面中央の十字の手前にあるので、濃いまま重なると、狙っている先が自分の魔法陣で見えなくなる。
    /// </summary>
    float ComputeAimClearance(Vector3 world)
    {
        if (!FadeNearCrosshair)
            return 1f;

        if (_style.alphaNearCrosshair >= 0.999f)
            return 1f;

        Camera camera = PlayerAimUtility.ResolveAimCamera(null);
        if (camera == null)
            return 1f;

        Vector3 screen = camera.WorldToScreenPoint(world);
        if (screen.z <= 0f)
            return 1f;

        Vector2 aim = PlayerAimUtility.ResolveAimScreenPoint();
        float distance = Vector2.Distance(new Vector2(screen.x, screen.y), aim) / Mathf.Max(1f, Screen.height);
        float t = Smooth(0.05f, 0.22f, distance);
        return Mathf.Lerp(_style.alphaNearCrosshair, 1f, t);
    }

    static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    /// <summary>出現のときだけ少し行き過ぎてから戻る（ぱっと開く）。</summary>
    static float EaseOutBack(float u)
    {
        const float c1 = 1.9f;
        const float c3 = c1 + 1f;
        float x = u - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    /// <summary>設定が変わったら、見た目の部品（層・光・衝撃の輪）を作り直す。</summary>
    void RebuildViews()
    {
        if (_root != null)
            SafeDestroy(_root);

        _layers.Clear();
        _modelRenderers.Clear();
        _modelUsesFill = false;
        _depthParts.Clear();
        _modelBaseBrightness.Clear();
        _modelSpin = null;
        _light = null;
        _wave = null;
        _launchBurst = null;
        _launchCore = null;
        _waveRenderer = null;

        if (_style == null)
            return;

        if (_style.material == null && _style.circlePrefab == null)
        {
            Debug.LogWarning($"[MagicCircle] '{_style.name}' に材質が未設定のため、魔法陣を出せません。", _style);
            return;
        }

        // 持ち主の子にしない。持ち主の拡大縮小や回転を受け継がせず、毎フレーム世界座標で置く。
        _root = new GameObject("MagicCircle");
        _root.SetActive(false);

        if (_style.circlePrefab != null)
            BuildModel();

        // モデルがあるときは、絵の層は作らない。
        for (int i = 0; _style.circlePrefab == null && i < _style.layers.Count; i++)
        {
            MagicCircleLayer layer = _style.layers[i];
            if (layer == null || layer.texture == null)
                continue;

            MeshRenderer renderer = CreateQuad("Layer" + i, _root.transform, _style.material);
            _layers.Add(new LayerView
            {
                transform = renderer.transform,
                renderer = renderer,
                definition = layer,
                // 毎回同じ向きから始めない。
                angle = UnityEngine.Random.Range(0f, 360f),
            });
        }

        if (_style.shockwaveTexture != null && _style.material != null)
        {
            _waveRenderer = CreateQuad("Shockwave", _root.transform, _style.material);
            _wave = _waveRenderer.gameObject;
            _wave.SetActive(false);
        }

        _launchBurst = CreateLaunchBurst(_root.transform);
        _launchCore = CreateLaunchCore(_root.transform);

        var lightObject = new GameObject("Light");
        lightObject.transform.SetParent(_root.transform, false);
        _light = lightObject.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
        _light.intensity = 0f;
    }

    /// <summary>
    /// 演出プレハブの魔法陣を組む。<b>寝かせて作られた円（法線が上）を、撃つ向き（根の +Z）へ立てる。</b>
    ///
    /// 地面と平行に固定される描き方（HorizontalBillboard）は、物をどう回しても地面と平行のままなので、
    /// 同じ大きさの板（Quad・自分の向きに揃える）に置き換えてから立てる。色は設定の色へ塗り替える。
    /// 置き換えは実行時の複製に対して行うので、元のプレハブは変わらない。
    /// </summary>
    void BuildModel()
    {
        var spin = new GameObject("ModelSpin");
        spin.transform.SetParent(_root.transform, false);
        _modelSpin = spin.transform;
        _modelSpinAngle = UnityEngine.Random.Range(0f, 360f);

        GameObject model = Instantiate(_style.circlePrefab, _modelSpin, false);
        model.name = _style.circlePrefab.name;
        model.transform.localPosition = Vector3.zero;
        // 法線 +Y で作られた円を、+X 軸まわりに 90° 起こして法線を +Z（撃つ向き）にする。
        model.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        model.transform.localScale = Vector3.one;

        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        float largest = 0f;

        foreach (ParticleSystem ps in model.GetComponentsInChildren<ParticleSystem>(true))
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            if (r == null || !r.enabled)
            {
                // 描かない親の粒（入れ物）が粒を出し続けているので止める。
                var emission = ps.emission;
                emission.enabled = false;
                continue;
            }

            if (r.renderMode == ParticleSystemRenderMode.HorizontalBillboard && quad != null)
            {
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.mesh = quad;
                r.alignment = ParticleSystemRenderSpace.Local;
                // 板（XY 面）を、モデルの水平面へ寝かせる（モデルの中の eye_lwy と同じ置き方）。
                ps.transform.localRotation = Quaternion.Euler(90f, ps.transform.localEulerAngles.y, 0f);
            }

            RecolorParticles(ps, _style.prefabTint, _style.prefabAlphaBoost);

            var main = ps.main;
            float size = Mathf.Max(main.startSize.constant, main.startSize.constantMax);
            float scaleInModel = ps.transform.lossyScale.x / Mathf.Max(1e-4f, _modelSpin.lossyScale.x);
            largest = Mathf.Max(largest, size * scaleInModel);
            _depthParts.Add(new DepthPart { t = ps.transform, baseLocal = ps.transform.localPosition, baseScale = ps.transform.localScale, size = size * scaleInModel });

            if (_style.radialFill)
            {
                Material fm = FillMaterialFor(r.sharedMaterial);
                if (fm != r.sharedMaterial)
                {
                    r.sharedMaterial = fm;
                    _modelUsesFill = true;
                }
            }
            _modelRenderers.Add(r);
            Material m = r.sharedMaterial;
            _modelBaseBrightness.Add((m != null && m.HasProperty(BrightnessId) ? m.GetFloat(BrightnessId) : 1f) * _style.prefabBrightness);
        }

        // いちばん大きい部品（外輪）の直径。これを radius × 2 に合わせる。
        _modelDiameter = Mathf.Max(0.1f, largest);

        // 層の順番: 大きい部品ほど奥（0）、小さい部品ほど手前（1）。同じ大きさは同じ高さ。
        var sizes = new List<float>();
        for (int i = 0; i < _depthParts.Count; i++)
            if (!sizes.Exists(x => Mathf.Abs(x - _depthParts[i].size) < 0.05f)) sizes.Add(_depthParts[i].size);
        sizes.Sort((a, b) => b.CompareTo(a));
        for (int i = 0; i < _depthParts.Count; i++)
        {
            DepthPart p = _depthParts[i];
            int idx = sizes.FindIndex(x => Mathf.Abs(x - p.size) < 0.05f);
            p.rank01 = sizes.Count > 1 ? idx / (float)(sizes.Count - 1) : 0f;
            _depthParts[i] = p;
        }
    }

    /// <summary>粒の色を設定の色へ。元の色の明るさ（いちばん強い成分）と透け方は保つ。時間で変わる色は白にして、透け方だけ残す。</summary>
    static void RecolorParticles(ParticleSystem ps, Color tint, float alphaBoost = 1f)
    {
        var main = ps.main;
        ParticleSystem.MinMaxGradient start = main.startColor;
        switch (start.mode)
        {
            case ParticleSystemGradientMode.Color:
                start.color = Tint(start.color, tint, alphaBoost);
                break;
            case ParticleSystemGradientMode.TwoColors:
                start.colorMin = Tint(start.colorMin, tint, alphaBoost);
                start.colorMax = Tint(start.colorMax, tint, alphaBoost);
                break;
            case ParticleSystemGradientMode.Gradient:
            case ParticleSystemGradientMode.RandomColor:
                start.gradient = TintGradient(start.gradient, tint, keepBrightness: true);
                break;
            case ParticleSystemGradientMode.TwoGradients:
                start.gradientMin = TintGradient(start.gradientMin, tint, keepBrightness: true);
                start.gradientMax = TintGradient(start.gradientMax, tint, keepBrightness: true);
                break;
        }
        main.startColor = start;

        var over = ps.colorOverLifetime;
        if (over.enabled)
        {
            ParticleSystem.MinMaxGradient g = over.color;
            if (g.mode == ParticleSystemGradientMode.Gradient)
                g.gradient = TintGradient(g.gradient, Color.white, keepBrightness: false);
            else if (g.mode == ParticleSystemGradientMode.TwoGradients)
            {
                g.gradientMin = TintGradient(g.gradientMin, Color.white, keepBrightness: false);
                g.gradientMax = TintGradient(g.gradientMax, Color.white, keepBrightness: false);
            }
            over.color = g;
        }
    }

    static Color Tint(Color source, Color tint, float alphaBoost = 1f)
    {
        float strength = Mathf.Max(source.r, Mathf.Max(source.g, source.b));
        return new Color(tint.r * strength, tint.g * strength, tint.b * strength, Mathf.Clamp01(source.a * alphaBoost));
    }

    static Gradient TintGradient(Gradient source, Color tint, bool keepBrightness)
    {
        if (source == null)
            return null;

        GradientColorKey[] keys = source.colorKeys;
        for (int i = 0; i < keys.Length; i++)
            keys[i].color = keepBrightness ? Tint(keys[i].color, tint) : tint;

        var result = new Gradient { mode = source.mode };
        result.SetKeys(keys, source.alphaKeys);
        return result;
    }

    /// <summary>
    /// 撃ち出しの光の部品。円の中心に置き、円の正面（撃つ向き = 根の +Z）へ細い円錐で吐き出す。
    /// 粒は世界に残す（撃った後に魔法陣が消えても、筋は飛び続けて消える）。
    /// </summary>
    static ParticleSystem CreateLaunchBurst(Transform parent)
    {
        var go = new GameObject("LaunchBurst");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 15f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
        main.maxParticles = 96;

        var emission = ps.emission;
        emission.enabled = false;   // 撃つたびに Emit で出す

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 12f;
        shape.radius = 0.06f;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 3.5f;
        renderer.velocityScale = 0.02f;
        renderer.sharedMaterial = VfxSoftParticle.SharedAdditive;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    /// <summary>撃ち出しの芯の閃光の部品。カメラを向いた丸で、その場で一瞬だけ光って縮む。</summary>
    static ParticleSystem CreateLaunchCore(Transform parent)
    {
        var go = new GameObject("LaunchCore");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSpeed = 0f;
        main.maxParticles = 8;

        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.2f)));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = VfxSoftParticle.SharedAdditive;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    /// <summary>
    /// 撃ち出しの光を出す。光の筋（撃つ向きへ速く飛ぶ）と、中心の芯の閃光（その場で一瞬だけ大きく光る）。
    /// 本数と大きさは閃光の強さに合わせる ―― 連射中は 1 発ごとの閃光が弱いので、筋も少なく小さくなる。
    /// </summary>
    void EmitLaunchBurst(float amplitude)
    {
        if (_launchBurst == null || _style == null || _root == null || !_root.activeInHierarchy)
            return;

        float a = Mathf.Clamp01(amplitude);
        Color streak = _style.lightColor;
        streak.a = 1f;

        // 光の筋
        var main = _launchBurst.main;
        main.startColor = streak;
        _launchBurst.Emit(Mathf.RoundToInt(Mathf.Lerp(4f, 14f, a)));

        // 芯の閃光: 円の中心で、動かずに一瞬だけ大きく光る（カメラを向いた丸）
        if (_launchCore == null)
            return;
        // EmitParams で 1 個ずつ出すと出ないことがあるので、設定を先に変えてから Emit(1) で出す。
        var coreMain = _launchCore.main;
        coreMain.startSize = _style.radius * Mathf.Lerp(0.6f, 1.2f, a);
        coreMain.startLifetime = Mathf.Lerp(0.06f, 0.1f, a);
        coreMain.startColor = Color.Lerp(streak, Color.white, 0.5f);
        _launchCore.Emit(1);
    }

    static MeshRenderer CreateQuad(string name, Transform parent, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = Quad();

        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return renderer;
    }

    /// <summary>1×1 の板。両面描画の材質なので、表裏は気にしない。</summary>
    static Mesh Quad()
    {
        if (s_quad != null)
            return s_quad;

        s_quad = new Mesh { name = "MagicCircleQuad" };
        s_quad.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f),
            new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f),
        };
        s_quad.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f),
        };
        s_quad.normals = new[] { -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward };
        s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        s_quad.RecalculateBounds();
        return s_quad;
    }

    static void SafeDestroy(UnityEngine.Object target)
    {
        if (target == null)
            return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    void OnDestroy()
    {
        if (_root != null)
            SafeDestroy(_root);
    }
}
