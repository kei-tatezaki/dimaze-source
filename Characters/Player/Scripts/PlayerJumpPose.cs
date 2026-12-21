using UnityEngine;

/// <summary>
/// 空中の姿勢をアニメの上から付け直す（2026-11-09 朝 本人「ジャンプモーションがダサすぎるから直したい」）。
///
/// 元のジャンプ・空中のアニメは体がまっすぐのまま足がぶら下がる 1 ポーズで、吊られているように見えた。
/// ここではアニメの後（LateUpdate）に骨の向きを決め直して、縦の速さで姿勢を変える:
///   上昇: 右膝を前へ引き上げ、左足は後ろへ流す。腕は左を前、右を後ろへ振る。少し前傾
///   頂点: 両膝をたたむ
///   落下: 脚を下へ伸ばして着地に備え、腕を横へ広げて釣り合いを取る
///   着地: 腰を沈めて膝で受ける（足は床に付けたまま。脚は 2 本の骨の IK で曲げる）
///   杭に引っ張られている間: 体を杭へ倒し、左手（スペルイーターの手）を杭へ伸ばし、脚は後ろへ流す
/// 被弾・攻撃中・死亡中は触らない（その時のアニメに任せる）。
///
/// 落下攻撃（2026-11-09 本人「なんで剣を下に向けないの？何も持ってない左手を下に向けてる」）:
///   元のアニメは素手の「左拳で下を突く」ポーズで、右手の剣が上を向いていた。
///   → 剣の 3 段目（hero_sword_jumpSlash_v2）から切り出したアニメに替え、ここでは剣先を真下へ向け直すだけにした。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]   // 落下攻撃（71）の着地処理（アニメの即時切り替え）より後に骨を付け直す
public sealed class PlayerJumpPose : MonoBehaviour
{
    [Header("強さ")]
    [SerializeField, Range(0f, 1f)] float airWeight = 1f;
    [SerializeField, Min(0.1f)] float blendInSpeed = 14f;
    [SerializeField, Min(0.1f)] float blendOutSpeed = 10f;
    [Tooltip("この縦の速さ（m/秒）で「上昇」「落下」の姿勢になりきる")]
    [SerializeField, Min(0.5f)] float riseSpeedFull = 5f;
    [SerializeField, Min(0.5f)] float fallSpeedFull = 7f;
    [SerializeField, Range(0f, 30f)] float riseLeanDegrees = 10f;
    [SerializeField, Range(0f, 50f)] float pullLeanDegrees = 28f;

    [Header("落下攻撃（剣を真下へ）")]
    [SerializeField] bool plungeSwordDown = true;
    [Tooltip("落下攻撃を始めてから、剣先を下へ向け始めるまで（秒）。振りかぶりの間は元のアニメのまま")]
    [SerializeField, Min(0f)] float plungeTurnDownStart = 0.06f;
    [SerializeField, Min(0.01f)] float plungeTurnDownSeconds = 0.06f;
    [Tooltip("着地してから剣先を下に向けたままにする秒数（着地のアニメのしゃがみの長さ）")]
    [SerializeField, Min(0f)] float plungeLandHoldDown = 0.2f;
    [Tooltip("起き上がりに合わせて剣の向きを戻す秒数（着地のアニメの起き上がりの長さ）")]
    [SerializeField, Min(0.01f)] float plungeLandReleaseSeconds = 0.45f;
    [SerializeField, Range(-0.5f, 0.5f)] float plungeBladeForward = 0.12f;
    [SerializeField, Range(-0.5f, 0.5f)] float plungeBladeOut = 0.08f;
    [Tooltip("剣を下へ向けるうち、前腕で回す割合（残りは手首）")]
    [SerializeField, Range(0f, 1f)] float plungeForearmShare = 0.5f;

    [Tooltip("剣先を下へ向けるときに逆手へ持ち替える（親指が上）")]
    [SerializeField] bool plungeReverseGrip = true;

    [Header("落下攻撃の着地（力の入った姿勢）")]
    [SerializeField] bool plungePowerLand = true;
    [Tooltip("アニメの上からさらに腰を沈める深さ（m）")]
    [SerializeField, Min(0f)] float plungePowerDepth = 0.2f;
    [Tooltip("着地の瞬間に一瞬だけ足す沈み（m）")]
    [SerializeField, Min(0f)] float plungePowerImpactDip = 0.07f;
    [SerializeField, Range(0f, 50f)] float plungePowerLean = 24f;
    [SerializeField, Range(-30f, 30f)] float plungePowerTwist = 8f;
    [Tooltip("剣を突き立てる位置（体の右へ・前へ、m）")]
    [SerializeField] float plungePlantSide = 0.32f;
    [SerializeField] float plungePlantForward = 0.5f;

    [Header("着地の沈み込み")]
    [SerializeField, Min(0f)] float landMaxDepth = 0.22f;
    [SerializeField, Min(0.05f)] float landSeconds = 0.2f;
    [Tooltip("この秒数より長く飛んでいたら沈み込む")]
    [SerializeField, Min(0f)] float landMinAirSeconds = 0.3f;

    SimplePlayerController _move;
    PlayerDrainHoleSkill _drain;
    PlayerStakeThrowMotion _throw;

    Transform _pelvisRoot, _spine;
    Transform _thighL, _shinL, _footL, _thighR, _shinR, _footR;
    Transform _upperL, _foreL, _handL, _upperR, _foreR, _handR;

    float _w;            // 空中の姿勢の重み
    float _pullW;        // 引っ張られ姿勢の重み
    bool _wasAir;
    float _airSince;
    float _landAt = -99f;
    float _landDepth;
    float _lastVy;
    float _plW;          // 落下攻撃の姿勢の重み
    Transform _weaponPos;

    void Awake()
    {
        _move = GetComponent<SimplePlayerController>();
        _drain = GetComponent<PlayerDrainHoleSkill>();
        Transform hips = null;
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            switch (t.name)
            {
                case "hips": hips = t; break;
                case "spine": _spine = t; break;
                case "thigh.L": _thighL = t; break;
                case "shin.L": _shinL = t; break;
                case "foot.L": _footL = t; break;
                case "thigh.R": _thighR = t; break;
                case "shin.R": _shinR = t; break;
                case "foot.R": _footR = t; break;
                case "upper_arm.L": _upperL = t; break;
                case "forearm.L": _foreL = t; break;
                case "hand.L": _handL = t; break;
                case "upper_arm.R": _upperR = t; break;
                case "forearm.R": _foreR = t; break;
                case "hand.R": _handR = t; break;
                case "WeaponPosition": _weaponPos = t; break;
            }
        }
        // 腰と背骨の共通の親（ここを下げると上半身ごと沈む）
        if (hips != null && _spine != null)
        {
            for (Transform a = hips; a != null; a = a.parent)
                if (_spine.IsChildOf(a)) { _pelvisRoot = a; break; }
        }
    }

    bool Ready => _thighL != null && _shinL != null && _footL != null && _thighR != null && _shinR != null && _footR != null;

    static bool ShouldYieldToOtherMotion()
    {
        if (PlayerPlungeAttack.IsPlungeActive) return true;
        if (PlayerGameplayGates.KnockbackLockActive) return true;
        if (OptionalPlayerCombatBridge.IsAttackMotionActive) return true;
        if (OptionalPlayerCombatBridge.IsPlungeLocomotionLocked) return true;
        return false;
    }

    void LateUpdate()
    {
        if (!Ready || _move == null)
            return;
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        bool pulling = MagicStakeGrapple.IsPulling;
        bool air = !_move.IsGroundedNow && !pulling;
        float vy = _move.CurrentVerticalVelocity;
        bool yield = ShouldYieldToOtherMotion();

        // 着地を拾う（沈み込みの開始）
        if (_wasAir && !air && !pulling)
        {
            float airTime = Time.time - _airSince;
            if (airTime >= landMinAirSeconds && !yield)
            {
                _landAt = Time.time;
                _landDepth = landMaxDepth * Mathf.Clamp(Mathf.Abs(_lastVy) / 10f, 0.35f, 1f);
            }
        }
        if (!_wasAir && air)
            _airSince = Time.time;
        _wasAir = air;
        if (air) _lastVy = vy;

        bool clip = PlayerJumpActionAnim.ClipActive;   // 縁のぼり・前宙・引っ張りのアニメが流れている（2026-11-10）
        float wantAir = air && !yield && !clip ? airWeight : 0f;
        _w = Mathf.MoveTowards(_w, wantAir, dt * (wantAir > _w ? blendInSpeed : blendOutSpeed));
        float wantPull = pulling && !yield ? 1f : 0f;
        _pullW = Mathf.MoveTowards(_pullW, wantPull, dt * (wantPull > _pullW ? 18f : blendOutSpeed));

        Vector3 F = transform.forward; F.y = 0f; F = F.sqrMagnitude > 1e-4f ? F.normalized : Vector3.forward;
        Vector3 U = Vector3.up;
        Vector3 R = Vector3.Cross(U, F).normalized;

        bool armsFree = !(_drain != null && (_drain.IsCharging || _drain.IsNetActive));
        if (_throw == null) _throw = GetComponent<PlayerStakeThrowMotion>();
        bool rightArmFree = armsFree && !(_throw != null && _throw.IsThrowing) && !PlayerHeldStakeVisual.IsHeld;

        if (_w > 0.001f)
            ApplyAirPose(vy, F, U, R, armsFree, rightArmFree);
        if (_pullW > 0.001f)
            ApplyPullPose(F, U, R, armsFree, rightArmFree, clip);
        ApplyLanding(R, F, yield || PlayerLedgeMantle.IsMantling);

        // 落下攻撃: 動き自体はアニメ（剣の 3 段目 hero_sword_jumpSlash_v2 から切り出した hero_sword_plungeAir / plungeLand）。
        // 元は剣を前へ突き出す動きなので、振り下ろしてからは剣先を真下へ向け直すだけにする
        // （2026-11-09 本人「前使ってた剣を空中から叩きつけるモーションがある。剣を前に突き出してたから下向きに変えればいい」）
        float k = 0f;
        if (plungeSwordDown && !PlayerHeldStakeVisual.IsHeld
            && !PlayerGameplayGates.KnockbackLockActive && !OptionalPlayerCombatBridge.IsAttackMotionActive)
        {
            if (PlayerPlungeAttack.IsPlungeActive)
            {
                // 振りかぶり → 振り下ろしの途中から下へ向ける
                float sinceStart = Time.time - PlayerPlungeAttack.PlungeStartTime;
                k = Smooth((sinceStart - plungeTurnDownStart) / plungeTurnDownSeconds);
            }
            else
            {
                // しゃがんでいる間は下のまま。起き上がりに合わせてゆっくり戻す（剣だけ先に跳ね上がらない）。
                // 動き出して着地のアニメが切れたら、その場から素早く戻す
                float sinceLand = Time.time - PlayerPlungeAttack.LandedAtTime;
                if (sinceLand >= 0f && sinceLand < plungeLandHoldDown + plungeLandReleaseSeconds)
                    k = sinceLand < plungeLandHoldDown ? 1f : 1f - Smooth((sinceLand - plungeLandHoldDown) / plungeLandReleaseSeconds);
                if (sinceLand > 0.05f && !PlayerPlungeAttack.IsLandingAnimActive)
                    k = Mathf.Min(k, Mathf.MoveTowards(_plW, 0f, dt * 7f));
            }
        }
        _plW = k;
        // 逆手に持ち替える（親指が柄頭の側＝上、刃は小指の側から下へ）
        ApplyReverseGrip(plungeReverseGrip ? k : 0f);
        bool landing = k > 0.001f && !PlayerPlungeAttack.IsPlungeActive;
        if (landing && plungePowerLand)
            ApplyPowerLand(F, U, R, k, Time.time - PlayerPlungeAttack.LandedAtTime);
        if (k > 0.001f)
            TurnSwordDown(F, U, R, k, landing && plungePowerLand ? 0f : plungeForearmShare);
    }

    // ── 落下攻撃: 逆手に持ち替える ──────────────
    // （2026-11-09 本人「今親指が下に来てる。持ち替えて親指が上に来るようにしないとダメ」）
    //   順手のまま手首を回して剣先を下へ向けると、親指が下（柄頭の側）になる。
    //   剣を前腕の軸まわりに 180° 回して逆手にし、刃が小指の側から下へ出るようにする（親指は上）。
    //   剣の付け根（WeaponPosition）は アニメで動かないので、元の向きを覚えておいて毎フレーム決め直す

    Transform _gripFlip;
    Quaternion _gripFlipRest = Quaternion.identity;
    Vector3 _gripFlipRestPos;
    bool _gripFlipDirty;

    void ApplyReverseGrip(float f)
    {
        if (_gripFlip == null)
        {
            var sync = PlayerEquipmentSync.Instance;
            GameObject wv = sync != null ? sync.ActiveWeaponVisual : null;
            if (wv == null)
                return;
            // 剣の見た目の親が WeaponPosition ならそれを、違えば剣の見た目そのものを回す
            _gripFlip = _weaponPos != null && wv.transform.IsChildOf(_weaponPos) ? _weaponPos : wv.transform;
            _gripFlipRest = _gripFlip.localRotation;
            _gripFlipRestPos = _gripFlip.localPosition;
        }
        if (f <= 0.001f)
        {
            if (_gripFlipDirty)
            {
                _gripFlip.localRotation = _gripFlipRest;
                _gripFlip.localPosition = _gripFlipRestPos;
                _gripFlipDirty = false;
            }
            return;
        }
        if (_foreR == null || _handR == null)
            return;
        _gripFlip.localRotation = _gripFlipRest;
        _gripFlip.localPosition = _gripFlipRestPos;
        if (!TryResolveBladeAxis(out Vector3 mid, out Vector3 blade))
            return;
        // 握っている点＝剣の軸の上で手首（hand.R の原点）にいちばん近い点。ここを中心に回せば柄は指の中に残る
        Vector3 grip = mid + blade * Vector3.Dot(_handR.position - mid, blade);
        Vector3 axis = Vector3.ProjectOnPlane(_handR.position - _foreR.position, blade);
        if (axis.sqrMagnitude < 1e-8f)
            return;
        Quaternion q = Quaternion.AngleAxis(180f * Mathf.Clamp01(f), axis.normalized);
        _gripFlip.SetPositionAndRotation(grip + q * (_gripFlip.position - grip), q * _gripFlip.rotation);
        _gripFlipDirty = true;
    }

    // ── 落下攻撃の着地: 力の入った姿勢 ──────────────
    // （2026-11-09 本人「体勢が力が入ってなさそう」→ 3 段目の着地は腰が高く、剣を脇にぶら下げた軽い姿勢だった）
    //   腰を深く落とし（着地の瞬間は一瞬さらに沈む）、上半身を剣の上へかぶせ、
    //   右腕を伸ばして剣を右前の床へ突き立て、左腕は後ろへ張って釣り合いを取る

    void ApplyPowerLand(Vector3 F, Vector3 U, Vector3 R, float k, float sinceLand)
    {
        if (_pelvisRoot == null)
            return;
        // 腰: 深く。最初の 0.1 秒は衝撃でさらに沈む
        float bump = sinceLand < 0f ? 0f : Mathf.Sin(Mathf.Clamp01(sinceLand / 0.12f) * Mathf.PI);
        float depth = plungePowerDepth * k + plungePowerImpactDip * bump;
        Vector3 footL = _footL.position, footR = _footR.position;
        Quaternion footLRot = _footL.rotation, footRRot = _footR.rotation;
        _pelvisRoot.position += Vector3.down * depth;
        // 足: 右を前・外へ、左を後ろへ開いて踏ん張る
        SolveLeg(_thighR, _shinR, _footR, footR + (F * 0.10f + R * 0.06f) * k, F + R * 0.3f);
        SolveLeg(_thighL, _shinL, _footL, footL + (-F * 0.14f - R * 0.04f) * k, F - R * 0.3f);
        _footL.rotation = footLRot;
        _footR.rotation = footRRot;
        // 上半身: 前へかぶせ、剣の側（右）へ少しひねる
        if (_spine != null)
        {
            _spine.rotation = Quaternion.AngleAxis(plungePowerLean * k, R) * _spine.rotation;
            _spine.rotation = Quaternion.AngleAxis(plungePowerTwist * k, U) * _spine.rotation;
        }
        // 右腕: 剣を右前の床へ突き立てる位置まで手を下ろす（2 本骨 IK）
        if (_upperR != null && _foreR != null && _handR != null)
        {
            float bladeLen = ResolveBladeLength();
            Vector3 ground = transform.position;
            Vector3 plant = ground + R * plungePlantSide + F * plungePlantForward;
            float handH = Mathf.Clamp(bladeLen * 0.8f, 0.35f, 0.95f);
            Vector3 target = plant + U * handH;
            Vector3 handNow = _handR.position;
            SolveLeg(_upperR, _foreR, _handR, Vector3.Lerp(handNow, target, k), (-F * 0.4f + R * 0.8f + U * 0.2f).normalized);
        }
        // 左腕: 後ろ・外へ張る
        if (_upperL != null && _foreL != null && _handL != null)
        {
            Aim(_upperL, _foreL.position, -F * 0.5f - R * 0.65f - U * 0.35f, k);
            Aim(_foreL, _handL.position, -F * 0.35f - R * 0.7f - U * 0.05f, k);
        }
    }

    float ResolveBladeLength()
    {
        var sync = PlayerEquipmentSync.Instance;
        GameObject wv = sync != null ? sync.ActiveWeaponVisual : null;
        if (wv == null || _handR == null)
            return 0.8f;
        bool any = false;
        Bounds b = default(Bounds);
        foreach (var r in wv.GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any)
            return 0.8f;
        Vector3 grip = _weaponPos != null ? _weaponPos.position : _handR.position;
        return Vector3.Distance(grip, b.center) * 2f;
    }

    // ── 落下攻撃: 剣先を真下へ ──────────────

    void TurnSwordDown(Vector3 F, Vector3 U, Vector3 R, float w, float forearmShare)
    {
        if (_foreR == null || _handR == null)
            return;
        Vector3 want = (-U + F * plungeBladeForward + R * plungeBladeOut).normalized;
        // 前腕で半分、手首で残りを回す（手首だけで 90° 折ると不自然）
        Vector3 blade = ResolveBladeDirection();
        if (blade.sqrMagnitude < 1e-6f)
            return;
        Quaternion d1 = Quaternion.FromToRotation(blade, want);
        _foreR.rotation = Quaternion.Slerp(Quaternion.identity, d1, w * forearmShare) * _foreR.rotation;
        blade = ResolveBladeDirection();
        if (blade.sqrMagnitude < 1e-6f)
            return;
        Quaternion d2 = Quaternion.FromToRotation(blade, want);
        _handR.rotation = Quaternion.Slerp(Quaternion.identity, d2, w) * _handR.rotation;
    }

    Vector3 ResolveBladeDirection()
    {
        return TryResolveBladeAxis(out _, out Vector3 dir) ? dir : Vector3.zero;
    }

    /// <summary>剣の軸（いちばん大きいメッシュの一番長い向き）。向きは手首から剣先の方へ。</summary>
    bool TryResolveBladeAxis(out Vector3 mid, out Vector3 dir)
    {
        mid = Vector3.zero;
        dir = Vector3.zero;
        var sync = PlayerEquipmentSync.Instance;
        GameObject wv = sync != null ? sync.ActiveWeaponVisual : null;
        if (wv == null || !wv.activeInHierarchy || _handR == null)
            return false;
        MeshFilter best = null;
        float bestSize = 0f;
        foreach (var mf in wv.GetComponentsInChildren<MeshFilter>(false))
        {
            if (mf.sharedMesh == null) continue;
            var r = mf.GetComponent<Renderer>();
            if (r == null || !r.enabled) continue;
            Vector3 sz = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
            float m = Mathf.Max(Mathf.Abs(sz.x), Mathf.Max(Mathf.Abs(sz.y), Mathf.Abs(sz.z)));
            if (m > bestSize) { bestSize = m; best = mf; }
        }
        if (best == null)
            return false;
        Bounds lb = best.sharedMesh.bounds;
        Vector3 e = lb.size;
        Vector3 localAxis = e.x >= e.y && e.x >= e.z ? Vector3.right : (e.y >= e.z ? Vector3.up : Vector3.forward);
        mid = best.transform.TransformPoint(lb.center);
        dir = best.transform.TransformDirection(localAxis).normalized;
        if (Vector3.Dot(mid - _handR.position, dir) < 0f)
            dir = -dir;
        return true;
    }

    // ── 空中 ──────────────

    void ApplyAirPose(float vy, Vector3 F, Vector3 U, Vector3 R, bool armsFree, bool rightArmFree)
    {
        float rise = Mathf.Clamp01(vy / riseSpeedFull);
        float fall = Mathf.Clamp01(-vy / fallSpeedFull);
        float apex = Mathf.Clamp01(1f - rise - fall);

        // 脚（右が前に上がる脚、左が後ろへ流す脚）
        Vector3 thighR = Mix(rise, F * 0.85f - U * 0.5f, apex, F * 0.7f - U * 0.7f + R * 0.08f, fall, F * 0.4f - U * 0.9f + R * 0.1f);
        Vector3 shinR = Mix(rise, -U * 0.9f - F * 0.35f, apex, -U * 0.85f - F * 0.5f, fall, -U * 0.92f - F * 0.38f);
        Vector3 thighL = Mix(rise, -U * 0.92f - F * 0.25f - R * 0.05f, apex, F * 0.55f - U * 0.8f - R * 0.08f, fall, -U * 0.97f - F * 0.05f - R * 0.12f);
        Vector3 shinL = Mix(rise, -U * 0.55f - F * 0.85f, apex, -U * 0.8f - F * 0.6f, fall, -U * 0.95f - F * 0.25f);

        Aim(_thighR, _shinR.position, thighR, _w);
        Aim(_shinR, _footR.position, shinR, _w);
        Aim(_thighL, _shinL.position, thighL, _w);
        Aim(_shinL, _footL.position, shinL, _w);

        // 上半身（上昇で少し前傾、落下で起こす）
        if (_spine != null)
            _spine.rotation = Quaternion.AngleAxis(riseLeanDegrees * (rise + apex * 0.6f) * _w, R) * _spine.rotation;

        if (!armsFree)
            return;
        // 腕（上昇は左前・右後ろに振る。頂点〜落下は左を横へ広げ、剣の右腕は前の下へ下ろす＝剣先が上を向かない）
        if (_upperL != null && _foreL != null && _handL != null)
        {
            Vector3 upL = Mix(rise, F * 0.6f + U * 0.05f - R * 0.3f, apex, -R * 0.7f - U * 0.45f + F * 0.2f, fall, -R * 0.8f - U * 0.2f + F * 0.15f);
            Vector3 foL = Mix(rise, F * 0.7f + U * 0.5f, apex, -R * 0.5f + F * 0.5f + U * 0.1f, fall, -R * 0.5f + U * 0.3f + F * 0.4f);
            Aim(_upperL, _foreL.position, upL, _w);
            Aim(_foreL, _handL.position, foL, _w);
        }
        if (rightArmFree && _upperR != null && _foreR != null && _handR != null)
        {
            Vector3 upR = Mix(rise, -F * 0.5f - U * 0.65f + R * 0.4f, apex, R * 0.6f - U * 0.6f + F * 0.1f, fall, R * 0.6f - U * 0.6f + F * 0.15f);
            Vector3 foR = Mix(rise, -F * 0.25f - U * 0.9f + R * 0.1f, apex, F * 0.5f - U * 0.6f + R * 0.2f, fall, F * 0.5f - U * 0.5f + R * 0.3f);
            Aim(_upperR, _foreR.position, upR, _w * 0.85f);
            Aim(_foreR, _handR.position, foR, _w * 0.85f);
        }
    }

    // ── 杭に引っ張られている間 ──────────────

    void ApplyPullPose(Vector3 F, Vector3 U, Vector3 R, bool armsFree, bool rightArmFree, bool clipBody)
    {
        float w = _pullW;
        // 体と脚はアニメ（hero_stakePull）。左手を本物の杭へ向けるところだけここでやる
        if (clipBody)
        {
            if (armsFree && _upperL != null && _foreL != null && _handL != null && MagicStakeGrapple.HasCurrentBitePoint)
            {
                Vector3 to = MagicStakeGrapple.CurrentBitePoint - _upperL.position;
                if (to.sqrMagnitude > 0.01f)
                {
                    Aim(_upperL, _foreL.position, to.normalized, w);
                    Aim(_foreL, _handL.position, to.normalized, w);
                }
            }
            return;
        }
        Aim(_thighR, _shinR.position, -U * 0.75f - F * 0.45f + R * 0.1f, w);
        Aim(_shinR, _footR.position, -U * 0.35f - F * 0.95f, w);
        Aim(_thighL, _shinL.position, -U * 0.85f - F * 0.2f - R * 0.1f, w);
        Aim(_shinL, _footL.position, -U * 0.6f - F * 0.8f, w);
        if (_spine != null)
            _spine.rotation = Quaternion.AngleAxis(pullLeanDegrees * w, R) * _spine.rotation;
        // 左手を杭へ伸ばす（光の綱が出ている手）
        if (armsFree && _upperL != null && _foreL != null && _handL != null && MagicStakeGrapple.HasCurrentBitePoint)
        {
            Vector3 toStake = MagicStakeGrapple.CurrentBitePoint - _upperL.position;
            if (toStake.sqrMagnitude > 0.01f)
            {
                Aim(_upperL, _foreL.position, toStake.normalized, w);
                Aim(_foreL, _handL.position, toStake.normalized, w);
            }
        }
        if (rightArmFree && _upperR != null && _foreR != null && _handR != null)
        {
            Aim(_upperR, _foreR.position, -F * 0.6f - U * 0.55f + R * 0.45f, w * 0.85f);
            Aim(_foreR, _handR.position, -F * 0.5f - U * 0.8f, w * 0.85f);
        }
    }

    // ── 着地の沈み込み ──────────────

    void ApplyLanding(Vector3 R, Vector3 F, bool yield)
    {
        float t = (Time.time - _landAt) / landSeconds;
        if (t < 0f || t >= 1f || _pelvisRoot == null || yield)
            return;
        // 速く沈んで、ゆっくり戻る
        float k = t < 0.3f ? Smooth(t / 0.3f) : 1f - Smooth((t - 0.3f) / 0.7f);
        float depth = _landDepth * k;
        if (depth <= 0.001f)
            return;

        Vector3 footL = _footL.position, footR = _footR.position;
        Quaternion footLRot = _footL.rotation, footRRot = _footR.rotation;
        _pelvisRoot.position += Vector3.down * depth;
        SolveLeg(_thighL, _shinL, _footL, footL, F);
        SolveLeg(_thighR, _shinR, _footR, footR, F);
        _footL.rotation = footLRot;
        _footR.rotation = footRRot;
        if (_spine != null)
            _spine.rotation = Quaternion.AngleAxis(12f * k, R) * _spine.rotation;
    }

    /// <summary>2 本の骨の IK。膝は前（pole）へ曲げる。</summary>
    static void SolveLeg(Transform thigh, Transform shin, Transform foot, Vector3 target, Vector3 pole)
    {
        Vector3 hip = thigh.position;
        float a = Vector3.Distance(hip, shin.position);
        float b = Vector3.Distance(shin.position, foot.position);
        Vector3 toT = target - hip;
        float c = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
        Vector3 dir = toT.normalized;
        float cosA = Mathf.Clamp((a * a + c * c - b * b) / (2f * a * c), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);
        Vector3 perp = Vector3.ProjectOnPlane(pole, dir);
        if (perp.sqrMagnitude < 1e-6f) perp = Vector3.ProjectOnPlane(Vector3.forward, dir);
        perp.Normalize();
        Vector3 knee = hip + (dir * cosA + perp * sinA) * a;
        Aim(thigh, shin.position, (knee - hip).normalized, 1f);
        Aim(shin, foot.position, (target - knee).normalized, 1f);
    }

    // ── 道具 ──────────────

    static Vector3 Mix(float wa, Vector3 a, float wb, Vector3 b, float wc, Vector3 c)
    {
        Vector3 v = a.normalized * wa + b.normalized * wb + c.normalized * wc;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.down;
    }

    static void Aim(Transform bone, Vector3 childPos, Vector3 wantDir, float weight)
    {
        if (bone == null || weight <= 0f) return;
        Vector3 cur = childPos - bone.position;
        if (cur.sqrMagnitude < 1e-8f || wantDir.sqrMagnitude < 1e-8f) return;
        Quaternion delta = Quaternion.FromToRotation(cur.normalized, wantDir.normalized);
        bone.rotation = Quaternion.Slerp(Quaternion.identity, delta, Mathf.Clamp01(weight)) * bone.rotation;
    }

    static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }
}
