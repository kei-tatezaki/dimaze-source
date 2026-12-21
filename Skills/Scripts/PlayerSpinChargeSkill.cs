using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 奪取スキル「突進」（behaviourKey = SpinCharge）。
/// V 長押しで予兆 → 離して突進。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-35)]
public sealed class PlayerSpinChargeSkill : MonoBehaviour
{
    /// <summary>突進の当たりを処理している最中（2026-11-14・割れる寸前の殻は突進でだけ割れる）。</summary>
    public static bool RushHitInProgress { get; private set; }

    /// <summary>突進の当たり処理中の突進の向き（水平・正規化）。死亡演出が「飛ばす向き」に使う（2026-11-19）。</summary>
    public static Vector3 RushHitDirection { get; private set; }

    /// <summary>突進の当たり処理中に通している威力（2026-11-19）。</summary>
    public static float RushHitDamage { get; private set; }
    /// <summary>今の突進の属性の色（炎 = 橙、氷 = 水色、草 = 緑、無属性 = 白）。</summary>
    public static Color RushHitTint { get; private set; } = new Color(0.92f, 0.94f, 1f);

    void BeginRushHit(Vector3 dashDir, float damage)
    {
        dashDir.y = 0f;
        if (dashDir.sqrMagnitude < 1e-6f)
        {
            dashDir = transform.forward;
            dashDir.y = 0f;
        }
        RushHitDirection = dashDir.sqrMagnitude > 1e-6f ? dashDir.normalized : Vector3.forward;
        RushHitDamage = damage;
        // 当たり・着地の絵の色は突進の属性の色（2026-11-19 本人「色が属性によって変わるようにして」。前は敵の灰の色で、無属性でも青緑だった）
        RushHitTint = _rushElement == RushElement.Fire ? new Color(1f, 0.45f, 0.12f)
            : _rushElement == RushElement.Ice ? new Color(0.45f, 0.85f, 1f)
            : _rushElement == RushElement.White ? new Color(0.92f, 0.94f, 1f)
            : new Color(0.5f, 0.95f, 0.3f);
        RushHitInProgress = true;
    }

    public const string BehaviourKey = "SpinCharge";

    enum Phase
    {
        Idle,
        Aiming,
    }

    public static bool IsDashing { get; private set; }
    public static bool IsAiming { get; private set; }

    /// <summary>敵に当てた突進のあとの硬直中（2026-10-29）。剣・技・持ち替えを止める（PlayerGameplayGates.DodgeLockActive）。</summary>
    public static bool IsHitRecovering { get; private set; }

    /// <summary>構えで移動を止めるか。突風突進は溜めている間も歩けるので false（2026-10-15）。</summary>
    public static bool IsAimingLocked => IsAiming && !s_aimingWindRush;
    static bool s_aimingWindRush;

    /// <summary>
    /// 構えている間・当てた後の硬直の間は足を止める（2026-11-04 本人「スキルは全部発動中は動けなくしよう」）。
    /// 突風突進は前は構えながら歩けた（2026-10-15）。体は狙う向きへ回る（BeginFaceLock）。
    /// </summary>
    static bool IsCastRootedNow() => IsAiming || IsHitRecovering;

    [Header("突進魔法の構え（2026-11-04）")]
    [Tooltip("本人 11/04「突進魔法は左手で魔法陣を出して、左足は前、右足は後ろ、右手は後ろ、発動したら、右手を突き出す。剣は前にだす」。\n"
        + "ON: 構えている間はスキルの holdStanceClip（hero_rushStance）を全身で流し、魔法陣は左手の前に出す。発動は castAnimation（hero_rushThrust）。OFF で前の動き。")]
    [SerializeField] bool useRushStancePose = true;
    [Tooltip("魔法陣を左手のひらからどれだけ前に出すか（m）。")]
    [SerializeField, Min(0f)] float rushCircleHandForward = 0.18f;
    [Tooltip("構えの姿勢のとき、左手の魔法陣の大きさに掛ける（体の前より小さく。大きいと体が隠れて構えが見えない）。")]
    [SerializeField, Min(0.1f)] float rushCircleHandSizeScale = 0.55f;
    float RushCircleSizeScale => _rushStanceActive ? rushCircleHandSizeScale : 1f;
    Transform _handL;
    bool _rushStanceActive;

    void BeginRushStance(PlayerSkillDefinition skill)
    {
        _rushStanceActive = false;
        if (!useRushStancePose || skill == null || skill.holdStanceClip == null || !IsWindRushSkill(skill))
            return;
        EnsureSkillPlayablePlayer();
        if (skillPlayablePlayer == null)
            return;
        skillPlayablePlayer.UpperBodyOnly = false;
        skillPlayablePlayer.UpperBodyPose = null;
        skillPlayablePlayer.ArmOutwardDegrees = 0f;
        _rushStanceActive = skillPlayablePlayer.PlayStance(skill.holdStanceClip, 0.12f);
    }

    // ── 剣先を前へ（2026-11-04）──────────────────────────────
    // 構えと突きのアニメは鉄の剣（刃が手の骨の向き）で作ってある。刀など持ち方が違う武器だと刃が上を向くので、
    // アニメの後で右手を回して、刃をいつも前（突進の向き）へ向ける。
    [Tooltip("構え・突きの間、右手を回して剣先を前へ向ける（武器ごとの持ち方の違いを吸収する）。")]
    [SerializeField] bool alignRushBladeForward = true;
    [Tooltip("構えのときの剣先の下向き（度）。")]
    [SerializeField] float rushStanceBladeDownDegrees = 8f;
    Transform _handR, _bladeObj;
    Vector3 _bladeLocal;
    float _bladeLength = 0.8f;
    float _rushThrustUntil, _bladeWeight;
    bool _rushThrustActive;
    [Tooltip("突進が終わってから、突きの姿勢を元へ戻す時間（秒）。")]
    [SerializeField, Min(0f)] float rushThrustReleaseSeconds = 0.18f;

    // ── 突進魔法の見せ方（2026-11-04 本人「やっぱ足りない気がする。調べてくれない？」）──────────
    [Header("突進魔法の見せ方（2026-11-04）")]
    [Tooltip("構えている間、カメラを寄せる（m）。緊張させる。")]
    [SerializeField, Min(0f)] float rushStanceCameraCloser = 0.35f;
    [Tooltip("突進の間、カメラを引く（m）。速さを見せる。")]
    [SerializeField, Min(0f)] float rushDashCameraExtra = 0.55f;
    [Tooltip("離した瞬間、カメラを後ろへ蹴る距離（m）と戻る秒数。")]
    [SerializeField, Min(0f)] float rushLaunchKickMeters = 0.16f;
    [SerializeField, Min(0.01f)] float rushLaunchKickSeconds = 0.2f;
    [Tooltip("突進の間、体の残像を出す間隔（秒）と残る秒数。0 で出さない。")]
    [SerializeField, Min(0f)] float rushAfterimageInterval = 0.035f;
    [SerializeField, Min(0.02f)] float rushAfterimageLifetime = 0.2f;
    [Tooltip("突進の間、剣先から引く筋の太さ（m）と残る秒数。")]
    [SerializeField, Min(0f)] float rushBladeTrailWidth = 0.13f;
    [SerializeField, Min(0.02f)] float rushBladeTrailSeconds = 0.22f;
    [Tooltip("構えている間、剣先に灯る光の強さ（溜めに合わせて強くなる）と届く距離。離した瞬間にはじける。")]
    [SerializeField, Min(0f)] float rushBladeLightIntensity = 6f;
    [SerializeField, Min(0.1f)] float rushBladeLightRange = 2.2f;
    float _nextRushAfterimage;
    Light _rushBladeLight;
    float _rushLightFlash;
    SkinnedMeshRenderer[] _rushGhostSources;
    ThirdPersonFollowCamera _rushCam;

    Color RushElementColor(float a)
    {
        Color c = _rushElement == RushElement.Fire ? new Color(1f, 0.45f, 0.12f)
            : _rushElement == RushElement.Ice ? new Color(0.45f, 0.85f, 1f)
            : _rushElement == RushElement.White ? new Color(0.92f, 0.94f, 1f)
            : new Color(0.45f, 1f, 0.82f);
        c.a = a;
        return c;
    }

    /// <summary>剣先の位置（測った刃の向き × 長さ）。</summary>
    bool TryGetBladeTip(out Vector3 tip)
    {
        tip = default;
        if (_handR == null || !TryResolveBladeAxis(out Vector3 dir))
            return false;
        tip = _handR.position + dir.normalized * _bladeLength;
        return true;
    }

    void TickRushPresentation()
    {
        bool stance = _rushStanceActive && IsAiming;
        bool dash = _rushThrustActive && IsDashing;
        if (_rushCam == null && Camera.main != null)
            _rushCam = Camera.main.GetComponent<ThirdPersonFollowCamera>();
        if (_rushCam != null)
        {
            if (stance && rushStanceCameraCloser > 0f) _rushCam.RequestCloserDistance(rushStanceCameraCloser);
            if (dash && rushDashCameraExtra > 0f) _rushCam.RequestExtraDistance(rushDashCameraExtra);
        }

        // 剣先の光（構えで溜まり、離した瞬間にはじけて消える）
        float charge = stance ? Mathf.Clamp01(_chargeFrac * 0.7f + 0.3f) : 0f;
        _rushLightFlash = Mathf.MoveTowards(_rushLightFlash, 0f, Time.deltaTime * 6f);
        float intensity = rushBladeLightIntensity * Mathf.Max(charge * (0.85f + 0.15f * Mathf.Sin(Time.time * 30f)), _rushLightFlash * 2.2f);
        if (intensity > 0.01f && TryGetBladeTip(out Vector3 tip))
        {
            if (_rushBladeLight == null)
            {
                var lg = new GameObject("RushBladeLight");
                _rushBladeLight = lg.AddComponent<Light>();
                _rushBladeLight.type = LightType.Point;
                _rushBladeLight.shadows = LightShadows.None;
            }
            _rushBladeLight.enabled = true;
            _rushBladeLight.transform.position = tip;
            _rushBladeLight.color = RushElementColor(1f);
            _rushBladeLight.range = rushBladeLightRange * (1f + _rushLightFlash);
            _rushBladeLight.intensity = intensity;
        }
        else if (_rushBladeLight != null)
            _rushBladeLight.enabled = false;

        if (!dash)
            return;
        // 剣先の筋
        if (rushBladeTrailWidth > 0f)
            PlayerWeaponBladeTrail.RequestExternalEmit(RushElementColor(0.95f), rushBladeTrailWidth, rushBladeTrailSeconds);
        // 体の残像
        if (rushAfterimageInterval > 0f && Time.time >= _nextRushAfterimage)
        {
            _nextRushAfterimage = Time.time + rushAfterimageInterval;
            if (_rushGhostSources == null || _rushGhostSources.Length == 0 || _rushGhostSources[0] == null)
                _rushGhostSources = GetComponentsInChildren<SkinnedMeshRenderer>(false);
            Color gc = RushElementColor(0.42f);
            foreach (var smr in _rushGhostSources)
                if (smr != null && smr.enabled && smr.gameObject.activeInHierarchy && smr.sharedMesh != null)
                    CombatGhostAfterimageSpawner.SpawnFromSkinnedMeshRenderer(smr, gc, rushAfterimageLifetime, this);
        }
    }

    /// <summary>離した瞬間（突進の始まり）: カメラを後ろへ蹴り、剣先の光をはじけさせる。</summary>
    void OnRushLaunch(Vector3 dashDir)
    {
        if (rushLaunchKickMeters > 0f)
            GameplayCameraShake.Kick(-dashDir, rushLaunchKickMeters, rushLaunchKickSeconds);
        GameplayCameraShake.Impulse(0.06f, 0.14f);
        _rushLightFlash = 1f;
        _nextRushAfterimage = 0f;
    }

    void AlignRushBlade()
    {
        bool active = alignRushBladeForward && (_rushStanceActive || Time.time < _rushThrustUntil);
        _bladeWeight = Mathf.MoveTowards(_bladeWeight, active ? 1f : 0f, Time.deltaTime * (active ? 14f : 5f));
        // 止まり・跳ね返りの動きは「手の骨の Y = 刃」で作ってある。持っている武器の刃をその向きへ合わせる（2026-11-19）
        if (_rushEndClipActive && (skillPlayablePlayer == null || !skillPlayablePlayer.IsPlaying))
            _rushEndClipActive = false;
        bool clipBlade = _rushEndClipActive && !skillPlayablePlayer.IsBlendingOut;
        _clipBladeWeight = Mathf.MoveTowards(_clipBladeWeight, clipBlade ? 1f : 0f, Time.deltaTime * (clipBlade ? 14f : 6f));
        if (_bladeWeight <= 0.001f && _clipBladeWeight <= 0.001f)
            return;
        if (_handR == null)
            _handR = PlayerHandAttachUtility.FindChildByExactName(transform, "hand.R");
        if (_handR == null || !TryResolveBladeAxis(out Vector3 bladeWorld))
            return;
        if (_clipBladeWeight > 0.001f)
        {
            Quaternion clipFix = Quaternion.FromToRotation(bladeWorld, _handR.up);
            _handR.rotation = Quaternion.Slerp(Quaternion.identity, clipFix, _clipBladeWeight) * _handR.rotation;
            if (_bladeWeight <= 0.001f || !TryResolveBladeAxis(out bladeWorld))
                return;
        }
        Vector3 fwd = transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-6f) return;
        fwd.Normalize();
        float down = _rushStanceActive ? rushStanceBladeDownDegrees : 3f;
        Vector3 want = Quaternion.AngleAxis(down, Vector3.Cross(Vector3.up, fwd)) * fwd;
        Quaternion fix = Quaternion.FromToRotation(bladeWorld, want);
        _handR.rotation = Quaternion.Slerp(Quaternion.identity, fix, _bladeWeight) * _handR.rotation;
    }

    /// <summary>持っている武器の刃の向き（手から一番遠い頂点の方）。武器が替わったら測り直す。</summary>
    bool TryResolveBladeAxis(out Vector3 bladeWorld)
    {
        bladeWorld = default;
        Transform wp = PlayerHandAttachUtility.FindChildByExactName(_handR, PlayerHandAttachUtility.WeaponPositionName);
        if (wp == null) return false;
        Transform obj = null;
        for (int i = 0; i < wp.childCount; i++)
        {
            var ch = wp.GetChild(i);
            if (ch.gameObject.activeInHierarchy && ch.GetComponentInChildren<MeshFilter>() != null) { obj = ch; break; }
        }
        if (obj == null) return false;
        if (obj != _bladeObj)
        {
            _bladeObj = obj;
            float best = -1f; Vector3 far = Vector3.zero;
            foreach (var mf in obj.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var verts = mf.sharedMesh.vertices;
                for (int v = 0; v < verts.Length; v += 3)
                {
                    Vector3 w = mf.transform.TransformPoint(verts[v]);
                    float d = (w - _handR.position).sqrMagnitude;
                    if (d > best) { best = d; far = w; }
                }
            }
            if (best < 0f)
            {
                // 読めないメッシュは境界の中心の方を刃とみなす
                var r = obj.GetComponentInChildren<Renderer>();
                if (r == null) return false;
                far = r.bounds.center;
            }
            _bladeLocal = _handR.InverseTransformDirection((far - _handR.position).normalized);
            _bladeLength = Mathf.Clamp((far - _handR.position).magnitude, 0.2f, 2.5f);
        }
        bladeWorld = _handR.TransformDirection(_bladeLocal);
        return bladeWorld.sqrMagnitude > 1e-6f;
    }

    void StopRushStance()
    {
        if (!_rushStanceActive)
            return;
        _rushStanceActive = false;
        skillPlayablePlayer?.Stop();
    }

    /// <summary>構えの間、魔法陣を出す位置（左手のひらの前）。構えていなければ false。</summary>
    bool TryGetRushCircleAnchor(Vector3 dir, out Vector3 pos)
    {
        pos = default;
        if (!_rushStanceActive)
            return false;
        if (_handL == null)
            _handL = PlayerHandAttachUtility.FindChildByExactName(transform, "hand.L");
        if (_handL == null)
            return false;
        pos = _handL.position + dir * rushCircleHandForward;
        return true;
    }
    static readonly System.Func<bool> s_castRootProvider = IsCastRootedNow;

    [Header("参照")]
    [SerializeField] CharacterController characterController;
    [SerializeField] PlayerSkillRegistry skillRegistry;
    [SerializeField] Health playerHealth;
    [SerializeField] UnitStats unitStats;
    [SerializeField] Camera aimCamera;
    [SerializeField] Animator animator;
    [SerializeField] SkillPlayablePlayer skillPlayablePlayer;
    [SerializeField] SpinChargeTelegraphView telegraphView;

    [Header("突進")]
    [SerializeField, Min(1f)] float dashSpeed = 16f;
    [SerializeField, Min(0.5f)] float dashDistance = 8f;
    [SerializeField, Min(0.05f)] float dashMaxSeconds = 0.85f;
    [SerializeField, Min(0f)] float spinDegreesPerSecond = 1080f;
    [SerializeField, Min(0.05f)] float wallProbeRadius = 0.28f;
    [SerializeField] LayerMask wallCollisionMask = ~0;

    [Header("ダメージ判定")]
    // 2026-11-06 本人「突進スキルの範囲大きくした方がいいかも」: 0.42 → 1.0（風の体の見た目 0.62 より一回り外まで当たる）
    [SerializeField, Min(0.1f)] float hitRadius = 1.0f;
    [SerializeField] float hitCenterHeight = 0.85f;
    [SerializeField] float hitCenterForward = 0.35f;

    [Header("衝突 SE")]
    [SerializeField] AudioClip dashImpactSfxClip;
    [SerializeField] AudioClip[] dashImpactSfxVariants;
    [SerializeField, Range(0f, 1f)] float dashImpactSfxVolume = 0.92f;
    [SerializeField, Range(0.85f, 1.15f)] float dashImpactSfxPitchMin = 0.94f;
    [SerializeField, Range(0.85f, 1.15f)] float dashImpactSfxPitchMax = 1.06f;
    [SerializeField] Vector3 dashImpactSfxWorldOffset = new Vector3(0f, 1f, 0f);

    [Header("壁衝突")]
    [SerializeField, Min(0.05f)] float wallStunSeconds = 0.75f;
    [SerializeField] string wallStunAnimatorTrigger = "Stun";

    [Header("回転 SE")]
    [SerializeField] AudioClip dashSpinSfxClip;
    [SerializeField] AudioClip[] dashSpinSfxVariants;
    [SerializeField, Range(0f, 1f)] float dashSpinSfxVolume = 0.85f;
    [SerializeField, Range(0.85f, 1.15f)] float dashSpinSfxPitchMin = 0.96f;
    [SerializeField, Range(0.85f, 1.15f)] float dashSpinSfxPitchMax = 1.04f;
    [SerializeField] Vector3 dashSpinSfxLocalOffset = new Vector3(0f, 1.2f, 0f);

    [Header("照準")]
    [SerializeField, Min(1f)] float crosshairAimMaxDistance = 120f;
    [SerializeField] LayerMask crosshairAimMask = ~0;
    [SerializeField, Min(0f)] float bodyTurnSpeedDegrees = 900f;

    [Header("上下の照準")]
    [Tooltip("ON: カーソルが指す方向へ<b>上下も含めて</b>突進する。"
        + "上を向いて出せば宙へ飛べる ―― 高い足場へ乗る、頭上の敵へ突っ込む、"
        + "飛び上がってから落下攻撃に繋ぐ、といった使い方ができるようになる。\n\n"
        + "突進中だけ重力を無視して直進し、<b>終わった瞬間から普通に落ちる</b>。"
        + "滞空はしないので、移動手段としては『届く距離を斜めに使える』程度に留まる。")]
    [SerializeField] bool allowVerticalDash = true;

    [Tooltip("上下に向けられる限界（度）。真上（89）まで許すと天井へ張り付ける。"
        + " 60〜70 くらいが『飛び上がれるが登り切れはしない』の境目。")]
    [SerializeField, Range(0f, 89f)] float maxDashPitchDegrees = 65f;

    [Tooltip("カーソルのレイが物に当たっても、狙点は<b>カメラからこれだけ先</b>に置く（m）。\n\n"
        + "水平固定のうちは無くても成立していたが、縦を通すと必須になる。"
        + "レイはカメラ（目の高さ）から出るのに突進は腰の高さから始まるので、"
        + "目の前の敵にレイが当たると、その高さの差が短い水平距離で割られて"
        + "大きな仰角に化ける ―― 近くの敵へ突っ込んだつもりが真上へ打ち上がる。")]
    [SerializeField, Min(0f)] float minAimRayDistanceMeters = 8f;

    [Header("風の突進（突風突進 / skillId = wind_rush）")]
    [Tooltip("ゴロツキから奪う「突風突進」だけ、回転せずに風をまとって突っ込む（2026-10-15）。")]
    [SerializeField] string windRushSkillId = "wind_rush";
    [SerializeField, Min(0.1f)] float windBodyRadius = 0.62f;
    [SerializeField] float windCenterHeight = 0.95f;
    [Tooltip("構えてから風が集まりきるまで（秒）。")]
    [SerializeField, Min(0.05f)] float windGatherSeconds = 0.4f;
    [SerializeField, Range(0f, 1f)] float windGatherVolume = 0.7f;

    [Header("長押しでストックを注ぎ込む（火球と同じ・2026-10-15）")]
    [Tooltip("段階 1 つごとの速さの上乗せ。段階 n の速さ = dashSpeed × (1 + これ × (n − 1))。fullChargeLevel で頭打ち。")]
    [SerializeField, Min(0f)] float chargeSpeedPerLevel = 0.15f;
    [Tooltip("段階 1 つごとの距離の上乗せ。段階 n の距離 = dashDistance × (1 + これ × (n − 1))。fullChargeLevel で頭打ち。")]
    [SerializeField, Min(0f)] float chargeDistancePerLevel = 0.12f;
    [Tooltip("風の見た目・当たり判定の大きさの上限（倍）。")]
    [SerializeField, Min(1f)] float chargeMaxSizeScale = 1.8f;
    [SerializeField, Range(0f, 1f)] float chargeStepVolume = 0.6f;
    [SerializeField, Min(0.05f)] float chargeIconFlightSeconds = 0.26f;
    const string ChargeStepClipResource = "WindRush/SFX_ChargeStack_Fan";
    static AudioClip s_chargeStepClip;
    int _chargeLevel = 1;
    // 魔力制（2026-10-16）: 押している間に注いだ魔力と、次の段階までの端数
    float _pouredMana;
    float _chargeFrac;
    float _releaseChargeFrac;
    float _chargeStartedAt;
    [Tooltip("魔力を注ぐ速さ。1 回ぶん ÷ chargeStepSeconds にこれを掛けた量を毎秒注ぐ。")]
    [SerializeField, Min(0.1f)] float chargePourSpeed = 0.5f;   // 2026-10-17: 火球と同じく、1 回ぶん約 0.9 秒でじわじわ注ぐ
    [Tooltip("押してからこの秒数は注がない（短く押した 1 回で魔力を余計に使わないため）。")]
    [SerializeField, Min(0f)] float chargePourDelaySeconds = 0.18f;
    [Tooltip("次の段階に届かなかった端数の魔力で、威力をどれだけ上げるか（端数 1 で ×(1+これ)）。")]
    [SerializeField, Range(0f, 1f)] float chargeRemainderDamageBonus = 0.2f;
    bool _faceLockActive;
    bool _activeWindRush;
    MagicCircleController _windCircle;
    [Tooltip("溜めている間、体の前に出す風の魔法陣の大きさ（スキルの magicCircle の半径に掛ける）。段階ぶん大きくなる。")]
    [SerializeField, Min(0.1f)] float windCircleBaseSize = 0.7f;
    [Tooltip("魔法陣を体の前へ出す距離（m）。")]
    [SerializeField, Min(0f)] float windCircleForward = 0.85f;
    Vector3 _faceLockDir;
    float _nextChargeAt;
    AudioSource _holdLoop;
    float _hitRadiusScale = 1f;

    const string WindGatherClipResource = "WindRush/SFX_WindRush_Gather";
    static AudioClip s_windGatherClip;
    WindRushFx _wind;
    bool _windAiming;
    float _windAimStartTime;

    Phase _phase = Phase.Idle;
    PlayerSkillDefinition _aimingSkill;
    Vector3 _dashDir = Vector3.forward;
    float _aimStartHealth;
    UnitCombatActionGate _combatGate;
    Coroutine _dashRoutine;
    Coroutine _wallStunRoutine;
    Coroutine _hitRecoverRoutine;
    int _dashEnemyHits;
    int _dashEnemySurvivors;   // 突進で当てて、まだ生きている敵の数（2026-11-19）
    Vector3 _lastEnemyHitPoint;
    Vector3 _activeDashDir;
    AudioSource _dashSpinSfxSource;
    readonly Collider[] _overlapBuffer = new Collider[24];
    readonly RaycastHit[] _probeBuffer = new RaycastHit[16];

    public bool IsWallStunned => _wallStunRoutine != null;
    public bool IsBusy => _dashRoutine != null || _wallStunRoutine != null || _hitRecoverRoutine != null || _phase == Phase.Aiming;

    [Header("敵に当てた手応え（2026-10-29 本人「突進にヒットストップと、ぶつけた後の硬直を」）")]
    [Tooltip("1 回の突進で最初に当てた敵のヒットストップ（止める秒数・実時間）。")]
    [SerializeField, Min(0f)] float enemyHitFreezeSeconds = 0.11f;
    [Tooltip("止めたあとのスローの秒数と速さ。")]
    [SerializeField, Min(0f)] float enemyHitSlowSeconds = 0.1f;
    [SerializeField, Range(0.05f, 1f)] float enemyHitSlowTimeScale = 0.45f;
    [Tooltip("2 体目からのヒットストップ（秒）。")]
    [SerializeField, Min(0f)] float enemyExtraHitFreezeSeconds = 0.05f;
    [Tooltip("敵に当てた突進が終わったあとの硬直（秒）。この間は移動・剣・回避・技が出ない。壁に当てたときは壁スタンのまま。")]
    [SerializeField, Min(0f)] float enemyHitRecoverSeconds = 0.45f;
    [Tooltip("当てた敵が全員倒れたときは、跳ね返りも硬直もなしで突き抜ける（2026-11-19）。")]
    [SerializeField] bool skipRecoverWhenAllKilled = true;
    [Tooltip("硬直の始めに後ろへ跳ね返る距離（m）。")]
    [SerializeField, Min(0f)] float enemyHitBounceMeters = 0.7f;
    [SerializeField, Min(0.02f)] float enemyHitBounceSeconds = 0.16f;

    float _dashRoutineStartedUnscaled;

    /// <summary>
    /// 突進コルーチンが finally を通らずに殺されると _dashRoutine が非 null のまま残り、
    /// IsBusy が永久に true になって二度と撃てなくなる。
    /// （再生中のスクリプト再コンパイル、シーン遷移、強制停止などで起きる）
    /// 実時間で見張って、明らかに長すぎるときは強制的に畳む。
    /// </summary>
    void TickDashRoutineWatchdog()
    {
        if (_dashRoutine == null)
            return;

        const float maxDashSeconds = 5f;
        if (Time.unscaledTime - _dashRoutineStartedUnscaled < maxDashSeconds)
            return;

        Debug.LogWarning(
            "[PlayerSpinChargeSkill] 突進コルーチンが " + maxDashSeconds
            + " 秒以上残っていたため強制解除しました。IsBusy が立ちっぱなしになるのを防ぎます。", this);

        StopCoroutine(_dashRoutine);
        _dashRoutine = null;
        EndDashState(restoreFacing: true);
        PlayerSkillLocomotionLock.ClearOwner(this);
    }

    void Awake()
    {
        PlayerGameplayGates.RegisterSkillCastRoot(s_castRootProvider);
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (skillRegistry == null)
            skillRegistry = GetComponent<PlayerSkillRegistry>();
        if (playerHealth == null)
            playerHealth = GetComponent<Health>();
        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        EnsureSkillPlayablePlayer();
        if (telegraphView == null)
            telegraphView = this.GetComponentOrNull<SpinChargeTelegraphView>()
                ?? gameObject.AddComponent<SpinChargeTelegraphView>();

        _combatGate = UnitCombatActionGate.EnsureOn(transform.root);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AttachToTaggedPlayerIfMissing()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        if (player.GetComponent<PlayerSkillRegistry>() == null)
            player.AddComponent<PlayerSkillRegistry>();

        if (player.GetComponent<PlayerSpinChargeSkill>() == null)
            player.AddComponent<PlayerSpinChargeSkill>();
    }

    void OnDisable()
    {
        CancelAiming();
        if (_wallStunRoutine != null)
        {
            StopCoroutine(_wallStunRoutine);
            _wallStunRoutine = null;
            PlayerSkillLocomotionLock.ClearOwner(this);
        }
        if (_hitRecoverRoutine != null)
        {
            StopCoroutine(_hitRecoverRoutine);
            _hitRecoverRoutine = null;
            IsHitRecovering = false;
            PlayerSkillLocomotionLock.ClearOwner(this);
            _combatGate?.EndSkill();
        }

        if (_dashRoutine != null)
        {
            StopCoroutine(_dashRoutine);
            _dashRoutine = null;
        }

        EndDashState();
        StopDashSpinSfx();
        if (_wind != null)
            _wind.StopAll();
        _windAiming = false;
        EndStackCharge();
    }

    void Update()
    {
        if (!isActiveAndEnabled)
            return;

        // 自己回復（2026-10-20）: 突進も壁ドンも構えもしていないのに、自分の移動ロックだけが残っていたら外す。
        if (_dashRoutine == null && _wallStunRoutine == null && _hitRecoverRoutine == null && !IsDashing && _phase == Phase.Idle
            && PlayerSkillLocomotionLock.IsOwnedBy(this))
        {
            Debug.LogWarning("[PlayerSpinChargeSkill] 突進していないのに移動ロックが残っていたので外しました。", this);
            _faceLockActive = false;
            _activeWindRush = false;
            PlayerSkillLocomotionLock.ClearOwner(this);
        }

        if (GetComponent<PlayerSwordQiSkill>() != null)
            return;

        ProcessSlotInput();
    }

    /// <summary>Slot1 入力の処理。通常は <see cref="PlayerSwordQiSkill"/> から呼ばれる。</summary>
    /// <summary>
    /// 吸った突風突進をそのまま撃ち返す（2026-10-21、PlayerHeldSpell から）。
    /// 構え・溜めを挟まず、今向いている（狙っている）方向へ魔力を使わずに突進する。
    /// </summary>
    public bool TryBeginFreeDash(PlayerSkillDefinition skill)
    {
        if (!isActiveAndEnabled || skill == null || IsBusy)
            return false;
        EnsureSkillRegistry();
        if (!TryResolveDashDirection(out Vector3 dir))
            dir = ResolveFallbackDashDirection();
        bool ok = TryBeginDash(skill, dir, bypassResourceChecks: true, out string reason, 1);
        if (!ok)
            Debug.Log($"[HeldSpell] 突風突進を撃ち返せなかった: {reason}");
        return ok;
    }

    public void ProcessSlotInput()
    {
        if (!isActiveAndEnabled)
            return;

        EnsureSkillRegistry();

        TickDashRoutineWatchdog();

        if (_dashRoutine != null || _wallStunRoutine != null)
            return;

        switch (_phase)
        {
            case Phase.Idle:
                TryBeginAiming();
                break;
            case Phase.Aiming:
                UpdateAiming();
                break;
        }
    }

    void TryBeginAiming()
    {
        // 連鎖で回ってきた場合も「押された」と同じ扱いで構えに入る。
        // この技だけは押しっぱなし＝照準なので、連鎖で入ると
        // そのまま構えたまま止まり、離した瞬間に突進して連鎖が終わる。
        if (!PlayerSkillInputUtility.WasSkill1PressedOrChainedThisFrame())
            return;

        EnsureSkillRegistry();

        if (skillRegistry == null)
        {
            LogSpinChargeInputBlock("PlayerSkillRegistry 未接続");
            return;
        }

        ReconcileCombatGateBeforeCast();

        if (!CanAttemptCast(requireController: false, bypassGameplayGates: false, out string blockReason))
        {
            LogSpinChargeInputBlock(blockReason);
            return;
        }

        PlayerSkillDefinition skill = ResolveWheelCastSkill();
        if (skill == null)
        {
            LogSpinChargeWrongSelection();
            return;
        }

        if (!EnsureSpinChargeReady(skill))
        {
            LogSpinChargeBlock(skill);
            return;
        }

        if (!TryResolveDashDirection(out _dashDir))
            _dashDir = ResolveFallbackDashDirection();

        _aimingSkill = skill;
        _aimStartHealth = playerHealth != null ? playerHealth.CurrentHealth : 0f;
        _phase = Phase.Aiming;
        IsAiming = true;
        s_aimingWindRush = IsWindRushSkill(skill);
        // 突風突進は溜めている間も歩ける（2026-10-15・火球の溜めと同じ。体は狙う向きを向いたまま動く）。
        // 回転突進は従来どおり、構えたら止まる。
        if (!IsWindRushSkill(skill))
            PlayerSkillLocomotionLock.SetLocked(this, true);
        BeginRushStance(skill);
        BeginWindAim(skill);
        BeginStackCharge(skill);
        BeginFaceLock(_dashDir);
        telegraphView.Show(transform.position, _dashDir, ResolveChargedDistance(skill, _chargeLevel), hitRadius * 2f);

        if (!PlayerSkillInputUtility.IsSkill1Held())
            CommitAiming();
    }

    void UpdateAiming()
    {
        if (!ShouldContinueAiming())
        {
            CancelAiming();
            return;
        }

        if (TryResolveDashDirection(out Vector3 dir))
            _dashDir = dir;

        TickStackCharge();
        BeginFaceLock(_dashDir);
        telegraphView.Show(transform.position, _dashDir, ResolveChargedDistance(_aimingSkill, _chargeLevel), hitRadius * 2f * ResolveChargedSizeScale(_aimingSkill, _chargeLevel));
        TickWindAim();

        if (!PlayerSkillInputUtility.IsSkill1Held())
            CommitAiming();
    }

    bool ShouldContinueAiming()
    {
        if (_aimingSkill == null || skillRegistry == null)
            return false;

        if (!CanAttemptCast(requireController: false))
            return false;

        if (!IsSpinChargeSkill(_aimingSkill))
            return false;

        if (_aimingSkill.cancelOnDamageDuringCast
            && playerHealth != null
            && playerHealth.CurrentHealth + 0.001f < _aimStartHealth)
            return false;

        return true;
    }

    void CommitAiming()
    {
        PlayerSkillDefinition skill = _aimingSkill;
        Vector3 dashDir = _dashDir;
        int chargeLevel = _chargeLevel;
        _releaseChargeFrac = _chargeFrac;
        EndStackCharge();

        _phase = Phase.Idle;
        IsAiming = false;
        _aimingSkill = null;
        telegraphView.Hide();

        if (skill == null || skillRegistry == null)
        {
            CancelWindAim();
            StopRushStance();
            PlayerSkillLocomotionLock.ClearOwner(this);
            return;
        }

        if (!EnsureSpinChargeReady(skill))
        {
            CancelWindAim();
            StopRushStance();
            LogSpinChargeInputBlock("突進確定時の準備チェック失敗");
            PlayerSkillLocomotionLock.ClearOwner(this);
            return;
        }

        ReconcileCombatGateBeforeCast();

        if (TryBeginDash(skill, dashDir, bypassResourceChecks: false, out string failReason, chargeLevel))
            return;

        CancelWindAim();
        StopRushStance();
        LogSpinChargeInputBlock(string.IsNullOrEmpty(failReason) ? "突進開始失敗" : failReason);
        PlayerSkillLocomotionLock.ClearOwner(this);
    }

    void EnsureSkillRegistry()
    {
        if (skillRegistry != null)
            return;

        skillRegistry = this.GetComponentOrNull<PlayerSkillRegistry>() ?? PlayerSkillRegistry.FindPlayerInstance();
    }

    void ReconcileCombatGateBeforeCast()
    {
        if (_combatGate == null)
            return;

        bool meleeMotionActive = SimpleSwordAttack.IsAttackMotionActive;
        bool skillCastMotionActive = IsAiming
            || IsDashing
            || (skillPlayablePlayer != null && skillPlayablePlayer.IsPlaying);

        _combatGate.ReconcileStaleLocks(meleeMotionActive, skillCastMotionActive);
    }

    bool EnsureSpinChargeReady(PlayerSkillDefinition skill)
    {
        EnsureSkillRegistry();
        if (!IsSpinChargeSkill(skill) || skillRegistry == null)
            return false;

        if (!skillRegistry.IsLearned(skill))
            return false;

        if (!skillRegistry.CheckSkillActive(skill).CanUse)
            return false;

        PlayerSkillUseCheckResult castCheck = skillRegistry.CheckCanCastSkill(skill);
        if (!castCheck.CanUse)
            return false;

        skillRegistry.ForceEquipWheelSkill(skill);
        return skillRegistry.GetAssignedSkill(PlayerSkillSlotId.Slot1) == skill;
    }

    PlayerSkillDefinition ResolveWheelCastSkill()
    {
        EnsureSkillRegistry();
        if (skillRegistry == null)
            return null;

        PlayerSkillDefinition selected = skillRegistry.GetSelectedWheelSkill();
        if (IsSpinChargeSkill(selected))
            return selected;

        PlayerSkillDefinition slot1 = skillRegistry.GetAssignedSkill(PlayerSkillSlotId.Slot1);
        return IsSpinChargeSkill(slot1) ? slot1 : null;
    }

    void LogSpinChargeWrongSelection()
    {
        if (skillRegistry == null)
        {
            LogSpinChargeInputBlock("PlayerSkillRegistry 未接続");
            return;
        }

        PlayerSkillDefinition selected = skillRegistry.GetSelectedWheelSkill();
        if (selected == null)
        {
            LogSpinChargeInputBlock(
                $"選択スキルなし（習得 {skillRegistry.LearnedSkills.Count} / 有効 {skillRegistry.GetWheelSkillCount()}）");
            return;
        }

        LogSpinChargeInputBlock(
            $"選択中は突進ではありません: '{selected.displayName}' (behaviourKey={selected.behaviourKey})");
    }

    void LogSpinChargeInputBlock(string reason)
    {
#if UNITY_EDITOR
        Debug.LogWarning($"[PlayerSpinChargeSkill] V → 発動不可: {reason}", this);
#endif
    }

    void LogSpinChargeBlock(PlayerSkillDefinition skill)
    {
#if UNITY_EDITOR
        if (skillRegistry == null)
        {
            LogSpinChargeInputBlock("PlayerSkillRegistry 未接続");
            return;
        }

        PlayerSkillDefinition selected = skillRegistry.GetSelectedWheelSkill();
        if (selected == null)
        {
            LogSpinChargeInputBlock(
                $"選択スキルなし wheelCount={skillRegistry.GetWheelSkillCount()}");
            return;
        }

        if (!IsSpinChargeSkill(selected))
        {
            LogSpinChargeWrongSelection();
            return;
        }

        if (!skillRegistry.IsLearned(selected))
        {
            LogSpinChargeInputBlock("突進が未習得");
            return;
        }

        PlayerSkillUseCheckResult active = skillRegistry.CheckSkillActive(selected);
        if (!active.CanUse)
        {
            LogSpinChargeInputBlock($"突進が非アクティブ: {active.Reason}");
            return;
        }

        PlayerSkillUseCheckResult castCheck = skillRegistry.CheckCanCastSkill(selected);
        if (!castCheck.CanUse)
        {
            LogSpinChargeInputBlock(castCheck.Reason);
            return;
        }

        if (skill != selected)
            LogSpinChargeInputBlock("内部状態不一致");
#endif
    }

    Vector3 ResolveFallbackDashDirection()
    {
        if (TryResolveCameraForwardDirection(out Vector3 cameraForward))
            return cameraForward;

        return FlattenForward(transform.forward);
    }

    void CancelAiming()
    {
        if (_phase != Phase.Aiming)
            return;

        _phase = Phase.Idle;
        IsAiming = false;
        _aimingSkill = null;
        telegraphView.Hide();
        CancelWindAim();
        EndStackCharge();
        _faceLockActive = false;
        _rushStanceActive = false;
        PlayerSkillLocomotionLock.ClearOwner(this);
        skillPlayablePlayer?.CancelImmediate();
        StopDashSpinSfx();
    }

    // ------------------------------------------------------------ 突風突進（2026-10-15）

    // 炎の突進・氷の突進（2026-10-22 水のジェット突進 → 10/28 氷。技の ID は water_rush のまま＝セーブを壊さない）も突風突進と同じ動き（構え・魔法陣・長押しで溜める・回らずに突っ込む）。見た目だけ属性で変わる
    const string FireRushSkillId = "fire_rush";
    const string WaterRushSkillId = "water_rush";
    /// <summary>無属性突進（2026-11-16 本人「ちゃんと無属性突進を作って」）。どのゴロツキから吸ってもこれになる。属性は体の属性で変わる。</summary>
    public const string PlainRushSkillId = "plain_rush";
    RushElement _rushElement = RushElement.Wind;

    bool IsWindRushSkill(PlayerSkillDefinition skill) =>
        skill != null && ((!string.IsNullOrEmpty(windRushSkillId) && skill.skillId == windRushSkillId)
            || skill.skillId == FireRushSkillId || skill.skillId == WaterRushSkillId || skill.skillId == PlainRushSkillId);

    /// <summary>氷の突進が当たった相手を冷やす（2026-10-28。溜めの段 2 以上は 2 つ）。ダメージを入れた後に呼ぶ。</summary>
    /// <summary>草の突進（無属性突進＋草の魂）が当たった相手に種を植える。数秒後に草が生えて弾ける（2026-11-16 本人）。</summary>
    void SeedIfGrassRush(Collider col, float damage, PlayerSkillDefinition skill)
    {
        if (!_activeWindRush || _rushElement != RushElement.Wind || !IsUnifiedRush(skill) || col == null)
            return;
        Health h = col.GetComponentInParent<Health>();
        if (h != null)
            GrassSeed.Plant(h, transform, damage);
    }

    void ChillIfIceRush(Collider col)
    {
        if (!_activeWindRush || _rushElement != RushElement.Ice || col == null)
            return;
        Health h = col.GetComponentInParent<Health>();
        if (h != null && !h.IsDead)
            FrostStatus.ApplyChill(h.gameObject, _chargeLevel >= 2 ? 2 : 1);
    }

    RushElement RushElementOf(PlayerSkillDefinition skill)
    {
        if (skill == null) return RushElement.Wind;
        if (skill.skillId == FireRushSkillId) return RushElement.Fire;
        if (skill.skillId == WaterRushSkillId) return RushElement.Ice;
        // 無属性突進（2026-11-16）。属性は体に付いている属性（魂・鉱石）に合わせる。無ければ白
        if (IsUnifiedRush(skill)) return BodyRushElement();
        return RushElement.Wind;
    }

    ElementMask RushOrSkillElement(PlayerSkillDefinition skill) =>
        skill == null ? ElementMask.None : (_activeWindRush ? RushDamageElement(skill) : skill.element);

    bool IsUnifiedRush(PlayerSkillDefinition skill) =>
        skill != null && skill.skillId == PlainRushSkillId;

    /// <summary>
    /// 体に付いている属性 → 突進の属性。魂を優先し、無ければ鉱石の属性（残り時間の長いもの）。
    /// 炎 → 炎、氷 → 氷、草 → 緑（RushElement.Wind の見た目）。雷・水と無しは白。
    /// </summary>
    RushElement BodyRushElement()
    {
        var buff = PlayerElementBuffController.FindOn(transform);
        if (buff == null || !buff.TryGetPrimaryElement(out ElementKind kind)) return RushElement.White;
        switch (kind)
        {
            case ElementKind.Fire: return RushElement.Fire;
            case ElementKind.Ice: return RushElement.Ice;
            case ElementKind.Grass: return RushElement.Wind;   // 草の突進は前の緑の突進の見た目
            default: return RushElement.White;
        }
    }

    /// <summary>突進のダメージに乗せる属性。まとめた突進は体の属性、それ以外は技の属性のまま。</summary>
    ElementMask RushDamageElement(PlayerSkillDefinition skill)
    {
        if (skill == null) return ElementMask.None;
        if (!IsUnifiedRush(skill)) return skill.element;
        return _rushElement == RushElement.Fire ? ElementMask.Fire : _rushElement == RushElement.Ice ? ElementMask.Ice
            : _rushElement == RushElement.Wind ? ElementMask.Grass : ElementMask.None;
    }

    static MagicCircleStyle s_whiteRushCircle;
    static MagicCircleStyle s_whiteRushCircleSrc;

    /// <summary>無属性突進の魔法陣: 炎・氷・草（緑）は前の炎・氷・突風の突進の魔法陣を借り、白は技そのものの白い魔法陣。</summary>
    MagicCircleStyle RushCircleStyle(PlayerSkillDefinition skill)
    {
        if (skill == null || !IsUnifiedRush(skill)) return skill != null ? skill.magicCircle : null;
        if (_rushElement == RushElement.Fire || _rushElement == RushElement.Ice || _rushElement == RushElement.Wind)
        {
            string id = _rushElement == RushElement.Fire ? FireRushSkillId : _rushElement == RushElement.Ice ? WaterRushSkillId : windRushSkillId;
            var src = PlayerSkillDefinitionLookup.FindBySkillId(id);
            if (src != null && src.magicCircle != null) return src.magicCircle;
        }
        MagicCircleStyle baseStyle = skill.magicCircle;
        if (baseStyle == null || _rushElement != RushElement.White) return baseStyle;
        return WhiteRushCircle(baseStyle);
    }

    /// <summary>風の突進の魔法陣を白く塗った複製（プレイヤーの白い突進と、ふつうのゴロツキの突進で共用）。</summary>
    public static MagicCircleStyle WhiteRushCircle(MagicCircleStyle baseStyle)
    {
        if (baseStyle == null) return null;
        if (s_whiteRushCircle == null || s_whiteRushCircleSrc != baseStyle)
        {
            s_whiteRushCircleSrc = baseStyle;
            s_whiteRushCircle = Instantiate(baseStyle);
            s_whiteRushCircle.name = baseStyle.name + "_White";
            s_whiteRushCircle.hideFlags = HideFlags.DontSave;
            s_whiteRushCircle.baseColor = new Color(1.25f, 1.25f, 1.32f, 1f);
            s_whiteRushCircle.flashColor = new Color(2.2f, 2.2f, 2.3f, 1f);
            s_whiteRushCircle.prefabTint = new Color(0.95f, 0.96f, 1f, 1f);
            if (s_whiteRushCircle.layers != null)
                for (int i = 0; i < s_whiteRushCircle.layers.Count; i++)
                {
                    var src = s_whiteRushCircle.layers[i];
                    if (src == null) continue;
                    var l = new MagicCircleLayer { texture = src.texture, scale = src.scale, spinDegreesPerSecond = src.spinDegreesPerSecond, tint = Color.white, alpha = src.alpha };
                    s_whiteRushCircle.layers[i] = l;
                }
        }
        return s_whiteRushCircle;
    }

    /// <summary>構え始め。体のまわりに風を集める（集まりきるまで windGatherSeconds）。</summary>
    void BeginWindAim(PlayerSkillDefinition skill)
    {
        if (!IsWindRushSkill(skill))
            return;
        _wind = WindRushFx.For(transform, windBodyRadius, windCenterHeight);
        if (_wind == null)
            return;
        _rushElement = RushElementOf(skill);
        _wind.SetElement(_rushElement, ownerIsPlayer: true);
        _windAiming = true;
        _windAimStartTime = Time.time;
        _wind.BeginGather(_dashDir);
        // 体の前に風の魔法陣（火球の溜めと同じ。ゴロツキと同じ見た目）。照準の近くでは薄くなる。
        MagicCircleStyle rushCircle = RushCircleStyle(skill);
        if (rushCircle != null)
        {
            _windCircle = MagicCircleController.For(transform);
            _windCircle.FadeNearCrosshair = true;
            _windCircle.Show(rushCircle, null, null, charging: true, minVisibleSeconds: 0.3f);
            _windCircle.SetSizeMultiplier(windCircleBaseSize * RushCircleSizeScale, immediate: true);
            PoseWindCircle(0f);
        }
        if (s_windGatherClip == null)
            s_windGatherClip = Resources.Load<AudioClip>(WindGatherClipResource);
        if (s_windGatherClip != null && windGatherVolume > 0.001f)
            CombatOneShotAudio.PlayAtPoint(s_windGatherClip, transform.position + Vector3.up * windCenterHeight, windGatherVolume, 0.97f, 1.03f);
    }

    void TickWindAim()
    {
        if (!_windAiming || _wind == null)
            return;
        float t01 = Mathf.Clamp01((Time.time - _windAimStartTime) / Mathf.Max(0.05f, windGatherSeconds));
        _wind.TickGather(t01, _dashDir);
        PoseWindCircle(t01);
        // 力は体の前の魔法陣へ集まる（2026-10-28 ゴロツキと同じ）
        if (_windCircle != null)
        {
            Vector3 n = _dashDir.sqrMagnitude > 1e-6f ? _dashDir : FlattenForward(transform.forward);
            _wind.SetGatherAnchor(_windCircle.IsVisible ? _windCircle.CenterWorld : transform.position + Vector3.up * windCenterHeight + n * windCircleForward, n, _windCircle.RadiusWorld);
        }
    }

    void PoseWindCircle(float charge01)
    {
        if (_windCircle == null)
            return;
        Vector3 dir = _dashDir;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : FlattenForward(transform.forward);
        Vector3 circlePos = TryGetRushCircleAnchor(dir, out Vector3 handPos)
            ? handPos
            : transform.position + Vector3.up * windCenterHeight + dir * windCircleForward;
        _windCircle.SetFixedPose(circlePos, _dashDir.sqrMagnitude > 1e-6f ? _dashDir : dir);
        _windCircle.SetCharge(charge01);
    }

    void CancelWindAim()
    {
        if (!_windAiming)
            return;
        _windAiming = false;
        if (_wind != null)
            _wind.CancelGather();
        if (_windCircle != null)
        {
            _windCircle.EndCharge(fadeNow: true);
            _windCircle = null;
        }
    }

    /// <summary>発進。背中側へ風が弾け、風の鞘をまとう。構えずに即撃ちしたときもここで風を出す。</summary>
    void LaunchWind(Vector3 dashDir, float sizeScale = 1f)
    {
        if (_wind == null)
            _wind = WindRushFx.For(transform, windBodyRadius, windCenterHeight);
        if (_wind == null)
            return;
        _wind.SetElement(_rushElement, ownerIsPlayer: true);
        // 溜めた段階ぶん、風の刃も大きく（当たりと同じ倍率）。
        _wind.bodyRadius = windBodyRadius * sizeScale;
        _windAiming = false;
        if (_windCircle != null)
        {
            _windCircle.Pulse(1f);
            _windCircle.EndCharge();
            _windCircle = null;
        }
        _wind.Launch(dashDir);
        _wind.BeginDash(dashDir);
    }

    // ------------------------------------------------------------ 長押しでストックを注ぎ込む（2026-10-15・火球と同じ仕様）
    //
    // 押した瞬間が段階 1（ストックは離して出したときに 1 つ使う）。押している間、chargeStepSeconds ごとに
    // ストックを 1 つずつ注いで段階を上げる。発射ぶんの 1 つは必ず残す。尽きたらその段階で止まる。
    // 離すと、段階ぶん威力・速さ・距離・大きさが上がった突進が出る。

    float ResolveChargedSizeScale(PlayerSkillDefinition skill, int level)
    {
        if (skill == null || !skill.holdToChargeStacks)
            return 1f;
        return Mathf.Min(chargeMaxSizeScale, skill.ResolveChargeSizeScale(level));
    }

    int CapLevelForMotion(PlayerSkillDefinition skill, int level)
    {
        int full = skill != null ? Mathf.Max(2, skill.fullChargeLevel) : 5;
        return Mathf.Clamp(level, 1, full);
    }

    float ResolveChargedSpeed(PlayerSkillDefinition skill, int level)
    {
        if (skill == null || !skill.holdToChargeStacks)
            return dashSpeed;
        return dashSpeed * (1f + chargeSpeedPerLevel * (CapLevelForMotion(skill, level) - 1));
    }

    float ResolveChargedDistance(PlayerSkillDefinition skill, int level)
    {
        if (skill == null || !skill.holdToChargeStacks)
            return dashDistance;
        return dashDistance * (1f + chargeDistancePerLevel * (CapLevelForMotion(skill, level) - 1));
    }

    // ------------------------------------------------------------ 撃つ向きを向く（2026-10-15）

    /// <summary>構えている間・突進中は、体を撃つ向き（水平）へ向けておく。移動や照準の旋回処理に上書きされないよう、LateUpdate でも押さえる。</summary>
    void BeginFaceLock(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            return;
        _faceLockDir = dir.normalized;
        _faceLockActive = true;
        // 構え中は素早く回し（0.1 秒ほどで向き終わる）、突進中はぴったり合わせる。
        if (IsDashing)
            SnapFacing(_faceLockDir);
        else
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(_faceLockDir, Vector3.up), 1800f * Time.deltaTime);
    }

    void SnapFacing(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            return;
        transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
    }

    void LateUpdate()
    {
        AlignRushBlade();
        TickRushPresentation();
        if (!_faceLockActive)
            return;
        if (_phase != Phase.Aiming && !IsDashing)
        {
            _faceLockActive = false;
            return;
        }
        Quaternion target = Quaternion.LookRotation(_faceLockDir, Vector3.up);
        transform.rotation = IsDashing
            ? target
            : Quaternion.RotateTowards(transform.rotation, target, 1800f * Time.deltaTime);
    }

    void BeginStackCharge(PlayerSkillDefinition skill)
    {
        _chargeLevel = 1;
        _pouredMana = 0f;
        _chargeFrac = 0f;
        _chargeStartedAt = Time.unscaledTime;
        if (skill == null || !skill.holdToChargeStacks)
            return;
        _nextChargeAt = Time.unscaledTime + Mathf.Max(0.05f, skill.chargeStepSeconds);
        if (skill.chargeHoldLoopClip != null && _holdLoop == null)
        {
            var go = new GameObject("WindRushHoldLoop");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * windCenterHeight;
            _holdLoop = go.AddComponent<AudioSource>();
            GameAudioRouter.RouteAsSfx(_holdLoop);
            _holdLoop.clip = skill.chargeHoldLoopClip;
            _holdLoop.loop = true;
            _holdLoop.volume = 0f;
            _holdLoop.pitch = 0.85f;
            _holdLoop.spatialBlend = 0.45f;
            _holdLoop.dopplerLevel = 0f;
            _holdLoop.Play();
        }
    }

    void TickStackCharge()
    {
        PlayerSkillDefinition skill = _aimingSkill;
        if (skill == null || !skill.holdToChargeStacks)
            return;

        int cap = skill.ChargeIsUnlimited ? int.MaxValue : Mathf.Max(1, skill.maxChargeLevel);
        float now = Time.unscaledTime;
        float step = Mathf.Max(0.05f, skill.chargeStepSeconds);

        // 溜めている間の風の音: 段階が上がるほど大きく高く、次の段階へ向けて張りつめていく。
        if (_holdLoop != null)
        {
            // 2026-10-17: 前は段階の中で 0.1 上がって次の段階で下がる「のこぎり歯」の高さだった。
            // 段階が 0.3 秒ごとに上がるので、高さが刻まれてカッカッと聞こえた。注いだ量でなめらかに上がるだけにする。
            bool canGrow = _chargeLevel < cap && SpareStockSlot(skill) >= 0;
            float progress = (_chargeLevel - 1) + (canGrow ? Mathf.Clamp01(_chargeFrac) : 0f);
            float targetPitch = 0.85f + 0.05f * Mathf.Min(progress, 10f);
            _holdLoop.pitch = Mathf.MoveTowards(_holdLoop.pitch, targetPitch, GameplayWorldPause.DeltaTime * 0.4f);
            float target = skill.chargeHoldLoopVolume * Mathf.Min(1.6f, 0.55f + 0.09f * Mathf.Min(progress, 10f));
            _holdLoop.volume = Mathf.MoveTowards(_holdLoop.volume, Mathf.Clamp01(target), GameplayWorldPause.DeltaTime * 4f);
        }

        // ---- 魔力制（2026-10-16）: 押している間、魔力をどんどん注ぐ。段階は注いだ量で決まる ----
        if (_chargeLevel >= cap)
        {
            _chargeFrac = 0f;
            return;
        }
        if (now < _chargeStartedAt + chargePourDelaySeconds)
            return;
        int slot = SpareStockSlot(skill);
        if (slot < 0)
            return;
        float unit = skill.ManaUnit;
        float available = PlayerMana.Current - unit;   // 発射の 1 回ぶんは残す
        if (available <= 0.001f)
            return;
        float pour = Mathf.Min(available, unit / step * chargePourSpeed * GameplayWorldPause.DeltaTime);
        if (cap != int.MaxValue)
            pour = Mathf.Min(pour, (cap - 1) * unit - _pouredMana);
        if (pour <= 0f || !PlayerMana.TrySpend(pour, PlayerMana.Reason.Pour))
            return;
        _pouredMana += pour;
        PlayerMana.PourTarget = transform.position + Vector3.up * windCenterHeight;
        PlayerMana.PourTargetTime = Time.unscaledTime;
        int newLevel = 1 + Mathf.FloorToInt((_pouredMana + 0.001f) / unit);
        if (newLevel >= cap) { newLevel = cap; _chargeFrac = 0f; }
        else _chargeFrac = Mathf.Clamp01((_pouredMana - (newLevel - 1) * unit) / unit);
        if (newLevel <= _chargeLevel)
            return;
        _chargeLevel = newLevel;
        int level = _chargeLevel;
        int full = Mathf.Max(2, skill.fullChargeLevel);

        // 枠のアイコンが体へ吸い込まれる。着いた瞬間に風が一段大きくなり、ファンッと鳴る。
        PlayerStolenSkillAcquireFx.PlayStockIntoCharge(
            skill, slot,
            () => transform.position + Vector3.up * windCenterHeight,
            chargeIconFlightSeconds,
            () => OnStackArrived(skill, level, full));
    }

    /// <summary>注ぎ足せるストックがある枠。発射ぶんの 1 つは残すので、2 つ以上あるときだけ（無限の枠は常に）。</summary>
    int SpareStockSlot(PlayerSkillDefinition skill)
    {
        EnsureSkillRegistry();
        if (skillRegistry == null || skill == null || !skill.HasValidId)
            return -1;
        int slot = skillRegistry.FindSlotIndexBySkillId(skill.skillId);
        if (slot < 0)
            return -1;
        if (skillRegistry.IsSlotInfinite(slot))
            return slot;
        return PlayerMana.Current > skill.ManaUnit + 0.01f ? slot : -1;   // 魔力制: 発射の 1 回ぶんより上があれば注げる
    }

    void OnStackArrived(PlayerSkillDefinition skill, int level, int full)
    {
        if (_phase != Phase.Aiming || _aimingSkill != skill)
            return;
        float size = ResolveChargedSizeScale(skill, level);
        if (_wind != null)
            _wind.ChargeStep(size);
        if (_windCircle != null)
        {
            _windCircle.SetSizeMultiplier(windCircleBaseSize * size * RushCircleSizeScale);
            _windCircle.Pulse(0.45f);
        }
        if (s_chargeStepClip == null)
            s_chargeStepClip = Resources.Load<AudioClip>(ChargeStepClipResource);
        if (s_chargeStepClip != null && chargeStepVolume > 0.001f)
        {
            float pitch = 0.95f + 0.06f * Mathf.Min(level - 1, 8);
            CombatOneShotAudio.PlayAtPoint(s_chargeStepClip, transform.position + Vector3.up * windCenterHeight, chargeStepVolume, pitch, pitch);
        }
    }

    void EndStackCharge()
    {
        _chargeLevel = 1;
        _pouredMana = 0f;
        _chargeFrac = 0f;
        if (_holdLoop != null)
        {
            Destroy(_holdLoop.gameObject);
            _holdLoop = null;
        }
    }

    // ------------------------------------------------------------ 魔法壁・鉱石を壊す（2026-10-15）

    [Header("魔法壁・鉱石")]
    [Tooltip("突進 1 回で魔法壁・鉱石を削る量（剣の 1 振りと同じ 2）。溜めた段階ぶん 1 ずつ増える（段階 3 なら 4）。")]
    [SerializeField, Min(0)] int rushOreChip = 2;

    static IOreHittable FindBreakable(Collider col)
    {
        if (col == null)
            return null;
        return col.GetComponentInParent<IOreHittable>();
    }

    void HitBreakable(PlayerSkillDefinition skill, IOreHittable target, RaycastHit hit, Vector3 dashDir, int chargeLevel, float sizeScale, bool windRush, HashSet<int> hitIds)
    {
        if (target == null || target.IsBroken || !hitIds.Add(target.GetInstanceID()))
            return;
        int chip = rushOreChip + Mathf.Max(0, chargeLevel - 1);
        Vector3 point = hit.point.sqrMagnitude > 1e-6f ? hit.point : transform.position + Vector3.up * windCenterHeight + dashDir * 0.5f;
        // 炎・氷の突進は魔法として扱う（宝物庫の石像が、そのタイプの魔法として受ける。2026-11-07 本人「1 層にも氷と炎」）
        VaultSpell asSpell = windRush && _rushElement == RushElement.Fire ? VaultSpell.Fireball
            : windRush && _rushElement == RushElement.Ice ? VaultSpell.IceSpear
            : VaultSpell.None;
        using (OreHitContext.Push(PlayerSkillElementScope.Current, asSpell))
            target.ApplyOreHit(chip, point, transform);
        PlayDashImpactSfx(skill, point);
        if (windRush)
            WindRushFx.PlayImpact(point, dashDir, windBodyRadius * sizeScale, _rushElement);
        else
            PlayerDashVfxRig.PlayImpact(point, dashDir);
        Debug.Log($"[SpinCharge] {(target as Component)?.name} を {chip} 削った（残り {target.Remaining}/{target.MaxDurability}）", this);
    }

    static bool IsSpinChargeSkill(PlayerSkillDefinition skill) =>
        skill != null && skill.behaviourKey == BehaviourKey;

    bool CanAttemptCast(bool requireController, bool bypassGameplayGates = false)
    {
        return CanAttemptCast(requireController, bypassGameplayGates, out _);
    }

    bool CanAttemptCast(bool requireController, bool bypassGameplayGates, out string blockReason)
    {
        blockReason = null;

        if (playerHealth != null && playerHealth.IsDead)
        {
            blockReason = "プレイヤー死亡中";
            return false;
        }

        if (IsWallStunned)
        {
            blockReason = "壁スタン中";
            return false;
        }

        if (bypassGameplayGates)
            return !requireController || (characterController != null && characterController.enabled);

        if (PlayerGameplayGates.KnockbackLockActive)
        {
            blockReason = "ノックバック硬直中";
            return false;
        }

        if (PlayerGameplayGates.DodgeLockActive && !IsAiming && !IsDashing)
        {
            blockReason = "回避/突進硬直中";
            return false;
        }

        if (PlayerDodgeController.IsDodging && !IsAiming && !IsDashing)
        {
            blockReason = "回避中";
            return false;
        }

        if (PlayerGameplayGates.SkillLocomotionLockActive && !IsAiming && !IsDashing)
        {
            blockReason = "スキル移動ロック中";
            return false;
        }

        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput && !IsAiming && !IsDashing)
        {
            blockReason = "攻撃入力ブロック中（UI/ポーズ等）";
            return false;
        }

        if (_combatGate != null && _combatGate.BlocksSkill && !IsAiming && !IsDashing)
        {
            blockReason = "combatGate がスキルをブロック中";
            return false;
        }

        if (requireController && (characterController == null || !characterController.enabled))
        {
            blockReason = characterController == null
                ? "CharacterController なし"
                : "CharacterController 無効";
            return false;
        }

        return true;
    }

    bool TryBeginDash(
        PlayerSkillDefinition skill,
        Vector3 dashDir,
        bool bypassResourceChecks,
        out string failReason,
        int chargeLevel = 1)
    {
        failReason = null;
        chargeLevel = Mathf.Max(1, chargeLevel);

        if (dashDir.sqrMagnitude < 1e-6f)
        {
            failReason = "突進方向が無効です";
            return false;
        }

        dashDir.Normalize();

        if (_combatGate != null)
        {
            if (bypassResourceChecks)
                _combatGate.ForceReset();

            if (!_combatGate.TryBeginSkill())
            {
                failReason = "combatGate がスキルをブロックしています";
                return false;
            }
        }

        if (!bypassResourceChecks)
        {
            PlayerSkillUseCheckResult castCheck = skillRegistry.CheckCanCastSkill(skill);
            if (!castCheck.CanUse)
            {
                _combatGate?.EndSkill();
                failReason = castCheck.Reason;
                return false;
            }


            // cooldownSeconds=0 かつ fallback=0 で CD なし（ストック消費は StartCooldown 内で行う）。
            skillRegistry.StartCooldown(skill, 0f);
        }

        // 奪った技なのでプレイヤーの Attack は乗らない（スキルデータの固定値）。
        // 流れ（コンボ）の伸びと層の修飾だけは、他の技・剣と同じだけ乗せる。
        float damage = PlayerSkillCombatDamage.ApplyPlayerOutgoingMultipliers(skill.ResolveOutgoingDamage());
        // 長押しで注いだ段階ぶん、威力（火球と同じ式）・速さ・距離・当たりの大きさが上がる。
        // 次の段階に届かなかった端数の魔力は、威力だけ少し上げる
        if (skill.holdToChargeStacks)
            damage *= 1f + chargeRemainderDamageBonus * Mathf.Clamp01(_releaseChargeFrac);
        _releaseChargeFrac = 0f;
        if (skill.holdToChargeStacks && chargeLevel > 1)
        {
            damage *= skill.ResolveChargeDamageScale(chargeLevel);
            Debug.Log($"[ChargeStack] {skill.displayName} 段階 {chargeLevel} 威力 ×{skill.ResolveChargeDamageScale(chargeLevel):F2} = {damage:F1}"
                + $" 速さ ×{ResolveChargedSpeed(skill, chargeLevel) / dashSpeed:F2} 距離 {ResolveChargedDistance(skill, chargeLevel):F1}m 大きさ ×{ResolveChargedSizeScale(skill, chargeLevel):F2}", this);
        }
        _dashRoutineStartedUnscaled = Time.unscaledTime;
        _dashRoutine = StartCoroutine(CoDash(skill, dashDir, damage, chargeLevel));
        return true;
    }

    IEnumerator CoDash(PlayerSkillDefinition skill, Vector3 dashDir, float damage, int chargeLevel = 1)
    {
        float speed = ResolveChargedSpeed(skill, chargeLevel);
        float sizeScale = ResolveChargedSizeScale(skill, chargeLevel);
        _hitRadiusScale = sizeScale;
        IsDashing = true;
        _dashEnemyHits = 0;
        _dashEnemySurvivors = 0;
        PlayerSkillLocomotionLock.SetLocked(this, true);
        // 見た目の準備でエラーが出ても突進は続ける（2026-10-20）。ここで例外が出ると下の finally を通らず、
        // 移動のロックが掛かったまま動けなくなっていた（階を移ったあとに突風突進を撃ったとき）。
        bool windRush = IsWindRushSkill(skill);
        try
        {

            // 撃つ向きへ体ごと向き直る（2026-10-15・回さない突風突進は、突進中も体がその向きを向いたまま）。
            // 旋回速度で少しずつ回すと、横や後ろへ撃ったときに向き終わらないまま横滑りして見える。
            SnapFacing(dashDir);
            _activeDashDir = dashDir;
            TryPlayDashAnimation(skill);
            PlayDashSpinSfx(skill);

            // 足元の輪。全スキル共通の「今、技が出た」の記号（SkillGroundRing）。
            SkillGroundRing.Play(this, transform.position);

            // 見た目は PlayerDashVfxRig の Inspector 枠で差し替える。
            // 突風突進は風の見た目（WindRushFx）だけを出す。青い発進・砂ぼこり・爆発（PlayerDashVfxRig）は回転突進用。
            if (!windRush)
            {
                PlayerDashVfxRig.PlayLaunch(dashDir);
                PlayerDashVfxRig.BeginDuring(dashDir);
            }
            _activeWindRush = windRush;
            if (windRush)
            {
                _rushElement = RushElementOf(skill);
                LaunchWind(dashDir, sizeScale);
                BeginFaceLock(dashDir);
            }
            else
                _faceLockActive = false; // 回転突進は体を回すので押さえない

        }
        catch (System.Exception e)
        {
            Debug.LogException(e, this);
        }

        // 空気圧（背景を歪ませるだけ。絵は足さない）

        float maxTravel = Mathf.Max(0.5f, ResolveChargedDistance(skill, chargeLevel));
        float maxDuration = Mathf.Max(Mathf.Max(0.05f, dashMaxSeconds), maxTravel / Mathf.Max(1f, speed) + 0.08f);
        float endTime = Time.time + maxDuration;
        float traveled = 0f;
        var damagedIds = new HashSet<int>();
        var breakableIds = new HashSet<int>();
        bool hitWall = false;
        RaycastHit wallHit = default;

        try
        {
            while (Time.time < endTime && traveled < maxTravel)
            {
                if (playerHealth != null && playerHealth.IsDead)
                    break;

                if (characterController == null
                    || !characterController.enabled
                    || !characterController.gameObject.activeInHierarchy)
                    break;

                float dt = Time.deltaTime;
                if (dt <= 1e-5f)
                {
                    yield return null;
                    continue;
                }

                float stepLen = speed * dt;
                if (traveled + stepLen > maxTravel)
                    stepLen = maxTravel - traveled;

                // 進む前に必ずダメージ判定を回す。
                // 壁／敵で break したあとに回す作りだと、止まったフレームの当たりが丸ごと消えて
                // 「敵に突っ込んだのにノーダメージで終わる」になる。
                ApplyHitDamage(skill, dashDir, damage, damagedIds);

                if (ProbeDashObstacle(dashDir, stepLen, out RaycastHit obstacle, out bool obstacleIsCreature))
                {
                    if (obstacleIsCreature)
                    {
                        // 敵は壁ではない。ダメージを確定させてから、壁スタンなしで突進を終える。
                        ApplyProbedCreatureDamage(skill, dashDir, damage, damagedIds, obstacle);
                        if (!_activeWindRush)
                            PlayerDashVfxRig.PlayImpact(obstacle.point, dashDir);
                        break;
                    }

                    // 魔法壁・鉱石（2026-10-15）: 壁スタンにせず削る。割れたらそのまま突き抜ける。割れなければそこで止まる。
                    IOreHittable breakable = FindBreakable(obstacle.collider);
                    if (breakable != null)
                    {
                        HitBreakable(skill, breakable, obstacle, dashDir, chargeLevel, sizeScale, windRush, breakableIds);
                        if (!breakable.IsBroken)
                        {
                            SnapToWall(obstacle, dashDir);
                            break;
                        }
                    }
                    else
                    {
                        hitWall = true;
                        wallHit = obstacle;
                        SnapToWall(wallHit, dashDir);
                        if (!_activeWindRush)
                            PlayerDashVfxRig.PlayImpact(transform.position, dashDir);
                        if (windRush)
                        {
                            Vector3 wallAt = wallHit.point.sqrMagnitude > 1e-6f ? wallHit.point : transform.position + Vector3.up * windCenterHeight;
                            // 壁にぶつかったら風のバリアが割れる（2026-10-28）
                            if (_wind != null)
                                _wind.ShatterBarrier(wallAt);
                            WindRushFx.PlayImpact(wallAt, dashDir, windBodyRadius * sizeScale, _rushElement);
                        }
                        break;
                    }
                }

                Vector3 step = dashDir * stepLen;
                step.y = -2f * dt;
                characterController.Move(step);
                traveled += stepLen;

                // 突風突進は回らない。風の鞘をまとって、体は前を向いたまま突っ込む。
                if (windRush)
                {
                    if (_wind != null)
                        _wind.TickDash(dashDir);
                }
                else
                    ApplyDashSpin(dt);

                yield return null;
            }
        }
        finally
        {
            // 突進を最後まで走った終わり方だけ、止まり／跳ね返りの動きを流す（中断は今まで通り）
            _dashEndNatural = true;
            _dashEndHitWall = hitWall;
            _dashEndDir = dashDir;
            EndDashState(restoreFacing: true);
            _dashEndNatural = false;
            _dashRoutine = null;
            _hitRadiusScale = 1f;
            _activeWindRush = false;
        }

        if (hitWall)
        {
            _wallStunRoutine = StartCoroutine(CoWallHitStun(skill, wallHit));
            yield return _wallStunRoutine;
        }
        else if ((skipRecoverWhenAllKilled ? _dashEnemySurvivors : _dashEnemyHits) > 0 && enemyHitRecoverSeconds > 0f && (playerHealth == null || !playerHealth.IsDead))
        {
            _hitRecoverRoutine = StartCoroutine(CoEnemyHitRecover(dashDir));
            yield return _hitRecoverRoutine;
        }
    }

    /// <summary>
    /// 敵に当てた突進のあとの硬直（2026-10-29 本人「今歩きながら突進したら、すぐに殴り始められちゃう」）。
    /// 少し後ろへ跳ね返って、その場で踏ん張る。移動ロックと戦闘の門（剣・技）を閉じたままにする。回避も移動ロックで止まる。
    /// </summary>
    IEnumerator CoEnemyHitRecover(Vector3 dashDir)
    {
        PlayerSkillLocomotionLock.SetLocked(this, true);
        IsHitRecovering = true;
        // 突進側の門がまだ閉じている（EndSkill 前）と取れないことがある。剣を止めるのは IsHitRecovering 側。
        bool gateHeld = _combatGate != null && _combatGate.TryBeginSkill();
        try
        {
            Vector3 back = -dashDir;
            back.y = 0f;
            if (back.sqrMagnitude > 1e-4f)
                back.Normalize();
            float bounce = Mathf.Max(0.02f, enemyHitBounceSeconds);
            float t = 0f;
            float end = Mathf.Max(enemyHitRecoverSeconds, bounce);
            while (t < end)
            {
                if (playerHealth != null && playerHealth.IsDead)
                    break;
                float dt = Time.deltaTime;
                // 跳ね返りは最初が速く、だんだん止まる
                if (t < bounce && characterController != null && characterController.enabled && enemyHitBounceMeters > 0f)
                {
                    float a = t / bounce, b = Mathf.Min(1f, (t + dt) / bounce);
                    float ease(float x) => 1f - (1f - x) * (1f - x);
                    Vector3 step = back * (enemyHitBounceMeters * (ease(b) - ease(a)));
                    step.y = -2f * dt;
                    characterController.Move(step);
                }
                t += dt;
                yield return null;
            }
        }
        finally
        {
            PlayerSkillLocomotionLock.ClearOwner(this);
            if (gateHeld)
                _combatGate?.EndSkill();
            _hitRecoverRoutine = null;
            IsHitRecovering = false;
        }
    }

    /// <summary>突進が敵に当たった瞬間の手応え。最初の 1 体は重く、2 体目からは軽く止める。</summary>
    void OnDashHitEnemy(Collider col)
    {
        Health victim = col != null ? col.GetComponentInParent<Health>() : null;
        if (victim == null || victim.CompareTag("Player"))
            return;
        Vector3 point = col.bounds.center;
        _lastEnemyHitPoint = point;
        _dashEnemyHits++;
        if (!victim.IsDead)
            _dashEnemySurvivors++;
        // 倒したら重く、生きていたら軽く震わせる（2026-11-19）
        if (victim.IsDead)
            GamepadHaptics.Pulse(0.7f, 0.5f, 0.14f);
        else
            GamepadHaptics.Pulse(0.45f, 0.3f, 0.1f);
        if (!ActionSpeedTuning.ImpactPresentationEnabled || CombatHitStop.IsActive)
            return;
        if (_dashEnemyHits == 1)
        {
            HitImpactPresentation.Play(HitImpactPresentation.Weight.Finisher, victim.transform, point);
            if (enemyHitFreezeSeconds > 0f)
                CombatHitStop.RequestFreezeThenSlow(enemyHitFreezeSeconds, ActionSpeedTuning.AttackHitStopTimeScale,
                    enemyHitSlowSeconds, enemyHitSlowTimeScale, ActionSpeedTuning.SlowRecoverSeconds);
        }
        else
        {
            HitImpactPresentation.Play(HitImpactPresentation.Weight.Normal, victim.transform, point);
            if (enemyExtraHitFreezeSeconds > 0f)
                CombatHitStop.Request(enemyExtraHitFreezeSeconds, ActionSpeedTuning.AttackHitStopTimeScale);
        }
    }

    IEnumerator CoWallHitStun(PlayerSkillDefinition skill, RaycastHit wallHit)
    {
        PlayDashImpactSfx(skill, wallHit.point);

        skillPlayablePlayer?.CancelImmediate();

        if (animator != null
            && animator.isActiveAndEnabled
            && !string.IsNullOrEmpty(wallStunAnimatorTrigger)
            && HasAnimatorTrigger(animator, wallStunAnimatorTrigger))
        {
            animator.ResetTrigger(wallStunAnimatorTrigger);
            animator.SetTrigger(wallStunAnimatorTrigger);
        }

        float stunSeconds = skill != null
            ? skill.ResolveWallStunSeconds(wallStunSeconds)
            : wallStunSeconds;

        PlayerSkillLocomotionLock.SetLocked(this, true);
        try
        {
            float end = Time.time + stunSeconds;
            while (Time.time < end)
            {
                if (playerHealth != null && playerHealth.IsDead)
                    break;

                yield return null;
            }
        }
        finally
        {
            PlayerSkillLocomotionLock.ClearOwner(this);
            _wallStunRoutine = null;
        }
    }

    void PlayDashImpactSfx(PlayerSkillDefinition skill, Vector3 worldPosition)
    {
        Vector3 pos = worldPosition + dashImpactSfxWorldOffset;
        if (skill != null && skill.TryPlayWallImpactSfx(pos, dashImpactSfxVolume))
            return;

        AudioClip clip = CombatOneShotAudio.PickRandom(dashImpactSfxClip, dashImpactSfxVariants);
        CombatOneShotAudio.PlayAtPoint(
            clip,
            pos,
            dashImpactSfxVolume,
            dashImpactSfxPitchMin,
            dashImpactSfxPitchMax);
    }

    static bool HasAnimatorTrigger(Animator target, string triggerName)
    {
        if (target == null || target.runtimeAnimatorController == null)
            return false;

        foreach (AnimatorControllerParameter parameter in target.parameters)
        {
            if (parameter.type == AnimatorControllerParameterType.Trigger
                && parameter.name == triggerName)
                return true;
        }

        return false;
    }

    void EndDashState(bool restoreFacing = true)
    {
        IsDashing = false;
        _faceLockActive = false;
        PlayerDashVfxRig.EndDuring();
        try
        {
            if (_wind != null)
                _wind.EndDash();
        }
        catch (System.Exception e)
        {
            // 見た目の後片付けで失敗しても、ロックは必ず外す（2026-10-20）
            Debug.LogException(e, this);
        }
        StopDashSpinSfx();
        PlayerSkillLocomotionLock.ClearOwner(this);
        _combatGate?.EndSkill();
        if (_rushThrustActive && skillPlayablePlayer != null)
        {
            // 突きの姿勢は 1 コマで消さず、なめらかに戻す（剣先の向きも同じ時間で戻す）
            _rushThrustActive = false;
            _rushThrustUntil = Time.time + rushThrustReleaseSeconds;
            if (!TryPlayRushEndAnimation())
                skillPlayablePlayer.Stop();
        }
        else
            skillPlayablePlayer?.CancelImmediate();
        if (restoreFacing)
            RestoreDashFacing();
    }

    void PlayDashSpinSfx(PlayerSkillDefinition skill)
    {
        AudioClip clip = ResolveDashSpinClip(skill);
        if (clip == null || dashSpinSfxVolume <= 0.0001f)
            return;

        EnsureDashSpinSfxSource();
        _dashSpinSfxSource.transform.localPosition = dashSpinSfxLocalOffset;
        _dashSpinSfxSource.clip = clip;
        _dashSpinSfxSource.volume = dashSpinSfxVolume;
        _dashSpinSfxSource.loop = false;
        _dashSpinSfxSource.pitch = dashSpinSfxPitchMin >= dashSpinSfxPitchMax
            ? dashSpinSfxPitchMin
            : Random.Range(dashSpinSfxPitchMin, dashSpinSfxPitchMax);

        if (_dashSpinSfxSource.isPlaying)
            _dashSpinSfxSource.Stop();

        _dashSpinSfxSource.Play();
    }

    void StopDashSpinSfx()
    {
        if (_dashSpinSfxSource == null)
            return;

        if (_dashSpinSfxSource.isPlaying)
            _dashSpinSfxSource.Stop();

        _dashSpinSfxSource.clip = null;
    }

    AudioClip ResolveDashSpinClip(PlayerSkillDefinition skill)
    {
        AudioClip fromSkill = skill?.castSfx?.clip;
        if (fromSkill != null)
            return fromSkill;

        return CombatOneShotAudio.PickRandom(dashSpinSfxClip, dashSpinSfxVariants);
    }

    void EnsureDashSpinSfxSource()
    {
        if (_dashSpinSfxSource != null)
            return;

        var sourceGo = new GameObject("SpinChargeSfx");
        sourceGo.transform.SetParent(transform, false);
        _dashSpinSfxSource = sourceGo.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(_dashSpinSfxSource);
        _dashSpinSfxSource.playOnAwake = false;
        _dashSpinSfxSource.loop = false;
        _dashSpinSfxSource.spatialBlend = 1f;
        _dashSpinSfxSource.dopplerLevel = 0.15f;
        _dashSpinSfxSource.minDistance = 1f;
        _dashSpinSfxSource.maxDistance = 28f;
        _dashSpinSfxSource.rolloffMode = AudioRolloffMode.Linear;
    }

    void ApplyDashSpin(float dt) =>
        transform.Rotate(Vector3.up, spinDegreesPerSecond * dt, Space.Self);

    void RestoreDashFacing()
    {
        if (_activeDashDir.sqrMagnitude < 1e-6f)
            return;

        // 水平の向きだけ戻す（照準が上下を向いていると、体ごと前後へ傾いたまま立っていた。2026-11-19）
        SnapFacing(_activeDashDir);
        _activeDashDir = Vector3.zero;
    }

    void ApplyHitDamage(
        PlayerSkillDefinition skill,
        Vector3 dashDir,
        float damage,
        HashSet<int> damagedIds)
    {
        Vector3 center = transform.position
            + Vector3.up * hitCenterHeight
            + dashDir.normalized * hitCenterForward;

        ApplyHitDamageAt(center, hitRadius * _hitRadiusScale, skill, dashDir, damage, damagedIds);
    }

    /// <summary>指定した球の中にいる相手へダメージを通す。1 体でも通れば true。</summary>
    bool ApplyHitDamageAt(
        Vector3 center,
        float radius,
        PlayerSkillDefinition skill,
        Vector3 dashDir,
        float damage,
        HashSet<int> damagedIds)
    {
        if (damage <= 0f)
            return false;

        bool anyDamaged = false;

        int count = Physics.OverlapSphereNonAlloc(
            center,
            Mathf.Max(0.05f, radius),
            _overlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider col = _overlapBuffer[i];
            if (col == null || col.transform.root == transform.root)
                continue;

            int dedupeId = ResolveDamageDedupeId(col);
            if (damagedIds.Contains(dedupeId))
                continue;

            // 1体が複数コライダー（SolidBody/HurtBody）を持つため、ダメージが通ったものだけ記録する。
            // 先に物理ボディ（判定対象外）を拾っても打ち止めにしない＝やられ判定に届かず無敵化するのを防ぐ。
            bool hitThis;
            using (PlayerSkillElementScope.Push(RushOrSkillElement(skill)))
            {
                BeginRushHit(dashDir, damage);   // ゴロツキの割れる寸前の殻は突進でだけ割れる（2026-11-14）／向きと威力も渡す（2026-11-19）
                try { hitThis = PlayerSkillCombatDamage.TryApplyToCollider(col, damage, transform); }
                finally { RushHitInProgress = false; }
            }
            if (hitThis)
            {
                damagedIds.Add(dedupeId);
                anyDamaged = true;
                ChillIfIceRush(col);
                SeedIfGrassRush(col, damage, skill);
                OnDashHitEnemy(col);
                TryPlayHitImpactAnimation(skill);
                PlayDashImpactSfx(skill, col.bounds.center);
                if (!_activeWindRush)
                    PlayerDashVfxRig.PlayImpact(col.bounds.center, dashDir);
                // 風の突進が敵に当たった瞬間（2026-10-15）
                if (_activeWindRush)
                    WindRushFx.PlayImpact(col.bounds.center, dashDir, windBodyRadius * _hitRadiusScale, _rushElement);
            }
        }

        return anyDamaged;
    }

    /// <summary>
    /// 前方プローブが敵を捉えて突進を止めるときのダメージ。
    /// プローブは当たり判定球より前へ伸びるので、球が届かない距離で止まることがある。
    /// その取りこぼしを、当たった点で拾い直す。
    /// </summary>
    void ApplyProbedCreatureDamage(
        PlayerSkillDefinition skill,
        Vector3 dashDir,
        float damage,
        HashSet<int> damagedIds,
        RaycastHit hit)
    {
        if (damage <= 0f)
            return;

        // SphereCast は開始時点で重なっていると point=(0,0,0) を返す。その値は使わない。
        Vector3 center = hit.point.sqrMagnitude > 1e-6f
            ? hit.point
            : transform.position + Vector3.up * hitCenterHeight + dashDir.normalized * hitCenterForward;

        float radius = Mathf.Max(hitRadius, wallProbeRadius + 0.2f);
        if (ApplyHitDamageAt(center, radius, skill, dashDir, damage, damagedIds))
            return;

        // やられ判定が球から外れていた場合の保険。捉えたコライダーから直接引く。
        Collider col = hit.collider;
        if (col == null)
            return;

        int dedupeId = ResolveDamageDedupeId(col);
        if (damagedIds.Contains(dedupeId))
            return;

        bool hitThis;
        using (PlayerSkillElementScope.Push(RushOrSkillElement(skill)))
        {
            BeginRushHit(dashDir, damage);   // 向きと威力も渡す（2026-11-19）
            try { hitThis = PlayerSkillCombatDamage.TryApplyToCollider(col, damage, transform); }
            finally { RushHitInProgress = false; }
        }
        if (hitThis)
        {
            damagedIds.Add(dedupeId);
            ChillIfIceRush(col);
            SeedIfGrassRush(col, damage, skill);
            OnDashHitEnemy(col);
            TryPlayHitImpactAnimation(skill);
            PlayDashImpactSfx(skill, col.bounds.center);
            if (_activeWindRush)
                WindRushFx.PlayImpact(col.bounds.center, dashDir, windBodyRadius * _hitRadiusScale, _rushElement);
        }
    }

    /// <summary>同じ相手を多重ヒットさせないための ID。1体が複数コライダーを持つため本体側で束ねる。</summary>
    static int ResolveDamageDedupeId(Collider col)
    {
        PotCrusherCore.PotBreakable pot = col.GetComponentInParent<PotCrusherCore.PotBreakable>();
        if (pot != null)
            return pot.GetInstanceID();

        Health health = col.GetComponentInParent<Health>();
        return health != null ? health.GetInstanceID() : col.GetInstanceID();
    }

    void TryPlayDashAnimation(PlayerSkillDefinition skill)
    {
        EnsureSkillPlayablePlayer();
        if (skill == null)
            return;

        PlayerStolenSkillCompanionVisual.TrySpawnForSkill(transform, skill);

        if (skillPlayablePlayer == null)
            return;

        PlayerSkillCastAnimation castAnim = skill.castAnimation;
        if (castAnim != null && castAnim.clip != null)
        {
            // 突き（全身）。前の技の「上半身だけ」が残っていると足が走りのままになる
            skillPlayablePlayer.UpperBodyOnly = false;
            skillPlayablePlayer.UpperBodyPose = null;
            skillPlayablePlayer.ArmOutwardDegrees = 0f;
            _rushStanceActive = false;
            // 突進魔法（11/04 本人「突進中はずっと前にも突き出すようにしよう」）: 突きの最後の姿勢（腕を伸ばして押し込む）を
            // 突進が終わるまで保ち、終わったらなめらかに戻す（EndDashState）
            _rushThrustActive = useRushStancePose && skill.holdStanceClip != null && IsWindRushSkill(skill);
            if (_rushThrustActive)
            {
                _rushThrustUntil = float.MaxValue;
                OnRushLaunch(transform.forward);
            }
            skillPlayablePlayer.Play(castAnim, holdUntilStop: _rushThrustActive);
            return;
        }

        if (animator != null && castAnim != null && !string.IsNullOrEmpty(castAnim.triggerName))
            animator.SetTrigger(castAnim.triggerName);
    }

    // ── 突進の動きを増やす（2026-11-19 本人「Player のアニメーションが足りないんじゃない？」）──
    [Header("突進の動き（当たり・止まり・跳ね返り）2026-11-19")]
    [Tooltip("ON: 当たった瞬間に押し込み、走りきったら滑って止まって残心、弾かれたらのけぞる。OFF で前の動き（突きの姿勢のまま戻るだけ）。")]
    [SerializeField] bool useRushMotionClips = true;   // 2026-11-19 Blender の手付け（突きの最後の姿勢から始まる 3 本）に替えたので ON
    [Tooltip("止まるときに滑る距離（m）と時間（秒）。")]
    [SerializeField, Min(0f)] float rushBrakeSlideMeters = 1.1f;
    [SerializeField, Min(0.02f)] float rushBrakeSlideSeconds = 0.3f;
    bool _dashEndNatural, _dashEndHitWall;
    Vector3 _dashEndDir;
    Coroutine _rushBrakeRoutine;
    bool _rushEndClipActive;
    float _clipBladeWeight;
    static readonly Dictionary<string, AnimationClip> RushClips = new Dictionary<string, AnimationClip>();

    static AnimationClip RushClip(string name)
    {
        if (!RushClips.TryGetValue(name, out AnimationClip clip) || clip == null)
        {
            clip = Resources.Load<AnimationClip>("RushAnim/" + name);
            RushClips[name] = clip;
        }
        return clip;
    }

    /// <summary>突進の終わりの動き。跳ね返るなら「のけぞり」、走りきったら「滑って止まる → 残心」。流せたら true。</summary>
    bool TryPlayRushEndAnimation()
    {
        if (!useRushMotionClips || !_dashEndNatural || _dashEndHitWall || skillPlayablePlayer == null)
            return false;
        if (playerHealth != null && playerHealth.IsDead)
            return false;
        bool bounce = (skipRecoverWhenAllKilled ? _dashEnemySurvivors : _dashEnemyHits) > 0 && enemyHitRecoverSeconds > 0f;
        AnimationClip clip = RushClip(bounce ? "hero_rushRecoil" : "hero_rushBrake");
        if (clip == null)
            return false;
        // 混ぜ時間は終わりの戻り（残心 → 立ち）にも使われる。入りは continueFromCurrent で混ぜない
        if (!skillPlayablePlayer.Play(clip, 0.2f, holdUntilStop: false, playbackSpeed: 1f, continueFromCurrent: true))
            return false;
        // 剣先を前へ向け続ける補正は、ここで切る（止まり・のけぞりの剣の向きはクリップが決める。残すと剣が頭の上で前を向いたままになる）
        _rushThrustUntil = 0f;
        _bladeWeight = 0f;
        _clipBladeWeight = 1f;
        _rushEndClipActive = true;
        if (!bounce)
        {
            if (_rushBrakeRoutine != null) StopCoroutine(_rushBrakeRoutine);
            _rushBrakeRoutine = StartCoroutine(CoRushBrakeSlide(_dashEndDir));
        }
        return true;
    }

    /// <summary>止まるときに少し滑る（最初が速く、だんだん止まる）。足元に土煙。</summary>
    IEnumerator CoRushBrakeSlide(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f) { _rushBrakeRoutine = null; yield break; }
        dir.Normalize();
        RushKillFx.PlaySkidDust(transform.position, dir);
        float dur = Mathf.Max(0.02f, rushBrakeSlideSeconds), t = 0f;
        while (t < dur)
        {
            if (playerHealth != null && playerHealth.IsDead) break;
            float dt = Time.deltaTime;
            if (characterController != null && characterController.enabled && rushBrakeSlideMeters > 0f)
            {
                float a = t / dur, b = Mathf.Min(1f, (t + dt) / dur);
                float e0 = 1f - (1f - a) * (1f - a), e1 = 1f - (1f - b) * (1f - b);
                Vector3 step = dir * (rushBrakeSlideMeters * (e1 - e0));
                step.y = -2f * dt;
                characterController.Move(step);
            }
            t += dt;
            yield return null;
        }
        _rushBrakeRoutine = null;
    }

    void TryPlayHitImpactAnimation(PlayerSkillDefinition skill)
    {
        EnsureSkillPlayablePlayer();
        if (skill == null || skillPlayablePlayer == null)
            return;

        // 突きの姿勢で走っている突進は、当たった瞬間に押し込んで、そのまま突きへ戻る（突進が終わるまで保つ）
        if (useRushMotionClips && _rushThrustActive)
        {
            AnimationClip push = RushClip("hero_rushImpact");
            if (push != null && skillPlayablePlayer.Play(push, 0.04f, holdUntilStop: true, playbackSpeed: 1f, continueFromCurrent: true))
                return;
        }

        PlayerSkillCastAnimation castAnim = skill.castAnimation;
        if (castAnim?.impactClip == null)
            return;

        skillPlayablePlayer.Play(
            castAnim.impactClip,
            castAnim.impactBlendDuration > 0f ? castAnim.impactBlendDuration : 0.06f,
            holdUntilStop: false,
            playbackSpeed: castAnim.impactPlaybackSpeed > 0f ? castAnim.impactPlaybackSpeed : 1f);
    }

    void EnsureSkillPlayablePlayer()
    {
        if (skillPlayablePlayer == null)
        {
            skillPlayablePlayer = this.GetComponentOrNull<SkillPlayablePlayer>()
                ?? GetComponentInChildren<SkillPlayablePlayer>(true);
        }

        if (skillPlayablePlayer == null && animator != null)
            skillPlayablePlayer = gameObject.AddComponent<SkillPlayablePlayer>();
    }

    /// <summary>
    /// 進行方向の障害物を拾う。
    ///
    /// wallCollisionMask は既定 ~0 なので、素の SphereCast だと敵の
    /// <see cref="EnemySolidBody"/>（押し返し用の非トリガーカプセル）まで壁として掴んでしまう。
    /// 生き物と地形を必ずここで選り分け、<paramref name="blockedByCreature"/> で呼び出し側へ渡す。
    /// 壁スタンに落ちてよいのは地形を掴んだときだけ。
    /// </summary>
    bool ProbeDashObstacle(
        Vector3 dashDir,
        float stepLen,
        out RaycastHit hit,
        out bool blockedByCreature)
    {
        hit = default;
        blockedByCreature = false;

        Vector3 origin = transform.position + Vector3.up * 0.55f;
        float castDistance = Mathf.Max(0.01f, stepLen + 0.05f);

        int count = Physics.SphereCastNonAlloc(
            origin,
            wallProbeRadius,
            dashDir,
            _probeBuffer,
            castDistance,
            wallCollisionMask,
            QueryTriggerInteraction.Ignore);

        bool found = false;
        float nearest = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            RaycastHit candidate = _probeBuffer[i];
            Collider col = candidate.collider;
            if (col == null || col.isTrigger || !col.enabled)
                continue;

            if (col.transform.root == transform.root)
                continue;

            bool creature = IsCreatureCollider(col);

            if (!creature)
            {
                // 割れた魔法壁・鉱石は壁として扱わない（割れた瞬間に突き抜けるため）。
                IOreHittable broken = FindBreakable(col);
                if (broken != null && broken.IsBroken)
                    continue;

                // 開始時点で既にコライダーへ埋まっていると Unity は distance = 0 と point=(0,0,0) を返す。
                // それを壁激突として扱うと SnapToWall がワールド原点へ飛ばしてしまう。
                if (candidate.distance <= 1e-4f)
                    continue;

                // 床・傾斜は壁ではない。
                if (candidate.normal.y > 0.55f)
                    continue;
            }

            if (candidate.distance >= nearest)
                continue;

            nearest = candidate.distance;
            hit = candidate;
            blockedByCreature = creature;
            found = true;
        }

        return found;
    }

    /// <summary>壁ではなく「当てる対象」側のコライダーか。</summary>
    static bool IsCreatureCollider(Collider col)
    {
        if (col == null)
            return false;

        if (EnemySolidBody.IsBlockingCollider(col))
            return true;

        if (CombatBodyTypeLayers.GameObjectIsOnBodyTypeLayer(col.gameObject))
            return true;

        if (col.GetComponentInParent<EnemySolidBody>() != null)
            return true;

        if (col.GetComponentInParent<Health>() != null)
            return true;

        if (col.GetComponentInParent<BodyPart>() != null)
            return true;

        if (col.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
            return true;

        return col.GetComponentInParent<CharacterController>() != null;
    }

    void SnapToWall(RaycastHit hit, Vector3 dashDir)
    {
        if (characterController == null)
            return;

        Vector3 pos = transform.position;
        float backOff = wallProbeRadius + characterController.radius + 0.02f;
        pos = hit.point - dashDir.normalized * backOff;

        // 縦の突進では高さを固定しない。固定すると、斜め上へ飛んでいる最中に
        // 壁を掠っただけで<b>その場の高さへ引き戻される</b>（上昇が無かったことになる）。
        if (!allowVerticalDash)
            pos.y = transform.position.y;

        characterController.Move(pos - transform.position);
    }

    bool TryResolveDashDirection(out Vector3 direction)
    {
        if (TryGetViewAimDirection(out direction))
            return true;

        direction = FlattenForward(transform.forward);
        return direction.sqrMagnitude > 1e-6f;
    }

    bool TryGetViewAimDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        ResolveAimCamera();
        if (aimCamera == null)
            return false;

        if (TryGetCrosshairAimDirection(out direction))
            return true;

        return TryResolveCameraForwardDirection(out direction);
    }

    bool TryResolveCameraForwardDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        ResolveAimCamera();
        if (aimCamera == null)
            return false;

        direction = aimCamera.transform.forward;
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-6f)
            return false;

        direction.Normalize();
        return true;
    }

    /// <summary>
    /// 突進方向。<see cref="allowVerticalDash"/> なら上下も含めてカーソルへ向かう。
    ///
    /// 自前で ViewportPointToRay を撃っていたのをやめて共通処理へ寄せた。
    /// 独自実装には2つ穴があった ―― <b>自分のコライダーを除外していない</b>ので
    /// 足元や武器にレイが吸い付き、<b>視差の下限が無い</b>ので近くの物に当たると
    /// わずかな高さの差が大きな仰角に化ける。水平固定のうちは前者だけが問題だったが、
    /// 縦を通すと後者が「目の前の敵を狙ったのに真上へ飛ぶ」になる。
    /// </summary>
    bool TryGetCrosshairAimDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        ResolveAimCamera();
        if (aimCamera == null)
            return false;

        Vector3 origin = transform.position + Vector3.up * hitCenterHeight;

        if (allowVerticalDash)
        {
            return PlayerAimUtility.TryResolveCursorAimDirection3D(
                aimCamera,
                origin,
                transform,
                crosshairAimMaxDistance,
                crosshairAimMask,
                out direction,
                maxDashPitchDegrees,
                minAimRayDistanceMeters);
        }

        Vector3 target = PlayerAimUtility.ResolveCursorWorldPoint(
            aimCamera, transform, crosshairAimMaxDistance, crosshairAimMask, minAimRayDistanceMeters);

        direction = target - origin;
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-6f)
            return false;

        direction.Normalize();
        return true;
    }

    void ResolveAimCamera()
    {
        aimCamera = PlayerAimUtility.ResolveAimCamera(aimCamera);
    }

    /// <summary>
    /// 体を突進方向へ向ける。<b>上下は体に乗せない。</b>
    /// 斜め上へ飛ぶときに体まで仰け反らせると、脚が地面から生えたまま
    /// 上半身だけ倒れた変な絵になる。向きは水平成分だけで取る。
    /// </summary>
    void FaceDirection(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            return;

        Quaternion target = Quaternion.LookRotation(dir.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            target,
            bodyTurnSpeedDegrees * Time.deltaTime);
    }

    static Vector3 FlattenForward(Vector3 forward)
    {
        forward.y = 0f;
        return forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
    }
}
