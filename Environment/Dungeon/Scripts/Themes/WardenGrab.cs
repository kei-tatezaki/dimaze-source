using System.Collections;
using Cinemachine;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 静寂の番人の掴み（2026-10-19 午後）。
///
/// <para>
/// プレイヤーが何もしていない（立ち止まって、斬らず・避けず・吸わず）ときにだけ出す。
/// 番人自身も構えている（何もしていない）ときだけ。攻撃の途中で動きを変えて掴みに来ることはしない。
/// </para>
/// <para>
/// 流れ: 左腕が赤く光る（予兆 0.6 秒）→ 一歩踏み込んで手を伸ばす → 届けば首元を掴んで持ち上げる
/// （下から見上げるカメラ）→ 床へ叩きつける（砂煙・揺れ・止め）→ プレイヤーは倒れる。
/// 外したら手を伸ばしたまま硬直＝斬りどき（体幹 3 倍）。
/// </para>
/// <para>
/// 手は Humanoid の IK（OnAnimatorIK）で動かす。BanjaHumanoid.controller の Base Layer の IK Pass を ON にしてある。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(10000)]
public sealed class WardenGrab : MonoBehaviour
{
    [Header("出す条件")]
    [SerializeField] bool useGrab = true;
    [Tooltip("プレイヤーとの距離（m）。この間にいるときだけ。")]
    [SerializeField] Vector2 range = new(1.0f, 3.0f);
    [SerializeField, Range(10f, 90f)] float frontHalfAngle = 45f;
    [Tooltip("プレイヤーがこの秒数、何もしていなかったら。")]
    [SerializeField, Min(0f)] float playerIdleSeconds = 0.5f;
    [Tooltip("これより遅ければ立ち止まっている扱い（m/s）。")]
    [SerializeField, Min(0f)] float playerIdleSpeed = 0.6f;
    [SerializeField, Min(0f)] float cooldownSeconds = 16f;
    [Tooltip("渦を張っている相手への掴みの間隔（秒）。近くで渦を張るのは掴みどき。")]
    [SerializeField, Min(0f)] float drainCooldownSeconds = 7f;
    [Tooltip("戦い始めてから最初に掴めるまでの秒数。")]
    [SerializeField, Min(0f)] float firstGrabDelay = 6f;

    [Header("予兆と踏み込み")]
    [SerializeField, Min(0.1f)] float telegraphSeconds = 0.6f;
    [Tooltip("予兆の間にプレイヤーへ向き直る速さの上限（度/秒）。小さいほど、横へ避けると外れやすい。")]
    [SerializeField, Min(0f)] float telegraphTurnDegPerSec = 110f;
    [SerializeField, ColorUsage(false, true)] Color armGlowColor = new(3.5f, 0.12f, 0.06f, 1f);
    [SerializeField, Min(0f)] float armGlowIntensity = 5f;
    [SerializeField, Min(0f)] float armGlowRange = 2.6f;
    [Tooltip("左手の気の軌跡（SpiritTrailVfx_hand.L）を、予兆〜手を伸ばす間だけ太く赤くする。手の動きが赤い筋で見える。")]
    [SerializeField, Min(0f)] float armTrailWidth = 0.16f;
    [SerializeField] Color armTrailColor = new Color(1f, 0.12f, 0.06f, 1f);
    [Tooltip("床に掴みの届く範囲（細い長方形）を出す。ほかの攻撃と同じく「床の形が満ちたら来る」の約束を守る。")]
    [SerializeField] bool floorTelegraph = true;
    [SerializeField, Min(0.3f)] float floorTelegraphWidth = 1.3f;
    [SerializeField] Color floorOutlineColor = new Color(1f, 0.25f, 0.2f, 0.9f);
    [SerializeField] Color floorFillColor = new Color(1f, 0.2f, 0.15f, 0.35f);
    [SerializeField, Min(0.05f)] float reachSeconds = 0.24f;
    [Tooltip("手を伸ばしながら踏み込む距離（m）。")]
    [SerializeField, Min(0f)] float reachStep = 2.2f;
    [Tooltip("掴むときの番人とプレイヤーの間合い（m）。ここまで踏み込む。")]
    [SerializeField, Min(0.3f)] float reachHold = 1.05f;
    [Tooltip("伸ばした手の先からこの距離にプレイヤーの首元があれば掴む（m）。")]
    [SerializeField, Min(0.2f)] float catchRadius = 1.0f;

    [Header("持ち上げて叩きつける")]
    [SerializeField, Min(0.05f)] float liftSeconds = 0.5f;
    [Tooltip("持ち上げた手の高さ（肩から上へ・m）。")]
    [SerializeField] float liftAboveShoulder = 0.55f;
    [SerializeField, Min(0f)] float holdSeconds = 0.5f;
    [SerializeField, Min(0f)] float slamWindupSeconds = 0.14f;
    [SerializeField, Min(0.05f)] float slamSeconds = 0.13f;
    [Tooltip("首元から足までの長さ（m）。持ち上げたときの体の吊り下がり。")]
    [SerializeField, Min(0.5f)] float neckToFeet = 1.42f;
    [Tooltip("掴んだ手より、プレイヤーの体をどれだけ前（番人から離れる側）に吊るすか（m）。")]
    [SerializeField] float holdInFront = 0.32f;
    [Tooltip("ふつうの斬りに対する叩きつけのダメージ倍率。")]
    [SerializeField, Min(0f)] float slamDamageMultiplier = 1.8f;
    [SerializeField, Min(0f)] float slamRecoverSeconds = 1.0f;
    [SerializeField, Min(0f)] float missRecoverSeconds = 1.1f;
    [SerializeField, Min(0f)] float slamHitStopSeconds = 0.1f;
    [SerializeField, Min(0f)] float slamShake = 0.55f;
    [SerializeField, Range(0f, 1f)] float struggleVolume = 0.45f;

    [Header("カメラ")]
    [SerializeField] bool useGrabCamera = true;
    [SerializeField, Range(20f, 80f)] float grabCameraFov = 46f;
    [Tooltip("叩きつけたあと、掴みのカメラのまま見せる秒数。そのあとゲームプレイのカメラへ繋ぐ。")]
    [SerializeField, Min(0f)] float cameraHoldAfterSlam = 0.85f;
    [SerializeField, Min(0f)] float cameraReturnSeconds = 0.8f;

    BanjaCombatAI _ai;
    Animator _anim;
    Transform _player;
    CharacterController _playerCc;
    PlayerKnockbackController _kb;
    SimpleSwordAttack _sword;
    PlayerDrainHoleSkill _drain;
    Transform _shoulderL, _handL, _head;
    Light _glow;
    MeleeDamageHitbox _hitbox;
    CinemachineVirtualCamera _vcam;

    float _idleClock;
    float _nextGrab;
    float _nextDrainGrab;
    bool _drainingNow;
    float _engagedSince = -1f;
    Coroutine _routine;
    EnemyExpandingRangeTelegraph _floor;

    // IK
    float _ikWeight;
    Vector3 _ikTarget;
    float _lookWeight;
    Vector3 _lookTarget;

    // 掴んでいる間
    bool _holding;
    Vector3 _holdFacing;

    /// <summary>掴み（予兆〜叩きつけ〜硬直）の最中か。</summary>
    public bool IsBusy => _routine != null;

    public void SetEnabled(bool on) => useGrab = on;

    TrailRenderer _trail;
    float _trailBaseWidth;
    Color _trailBaseStart, _trailBaseEnd;
    float _trailK;

    /// <summary>第 2 段階: 予兆を短く・間隔を詰める。</summary>
    public void ConfigurePhaseTwo(float telegraph, float cooldown)
    {
        telegraphSeconds = Mathf.Max(0.3f, telegraph);
        cooldownSeconds = Mathf.Max(4f, cooldown);
    }

    void Awake()
    {
        _ai = GetComponentInChildren<BanjaCombatAI>();
        _anim = GetComponent<Animator>();
        if (_anim != null && _anim.isHuman)
        {
            _shoulderL = _anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _handL = _anim.GetBoneTransform(HumanBodyBones.LeftHand);
            _head = _anim.GetBoneTransform(HumanBodyBones.Head);
        }
        foreach (var tr in GetComponentsInChildren<TrailRenderer>(true))
            if (tr.name == "SpiritTrailVfx_hand.L") { _trail = tr; break; }
        if (_trail != null) { _trailBaseWidth = _trail.widthMultiplier; _trailBaseStart = _trail.startColor; _trailBaseEnd = _trail.endColor; }
    }

    void OnDisable()
    {
        var barrier = GetComponent<WardenFrontBarrier>();
        if (barrier != null) { barrier.ExternallyOpen = false; barrier.ExternallyHidden = false; }
        ReleasePlayer(false);
        EndCamera();
        if (_floor != null) { _floor.Dispose(); _floor = null; }
        if (_glow != null) _glow.intensity = 0f;
        _routine = null;
        _ikWeight = 0f;
        _lookWeight = 0f;
    }

    /// <summary>SilentWarden から、戦っている間だけ毎フレーム呼ぶ。</summary>
    public void Tick(Transform player, bool engaged)
    {
        if (!engaged) { _engagedSince = -1f; _idleClock = 0f; return; }
        if (_engagedSince < 0f) _engagedSince = Time.time;
        if (!useGrab || _ai == null || _handL == null || player == null || _routine != null) return;
        if (_player != player) BindPlayer(player);

        // 渦を張っている（溜め・吸っている）間は、その場から動けない＝掴みどき。待たずに掴みに来る
        bool draining = _drain != null && (_drain.IsCharging || _drain.IsNetActive);
        _idleClock = draining ? Mathf.Max(_idleClock, playerIdleSeconds) + Time.deltaTime
                   : PlayerIsIdle() ? _idleClock + Time.deltaTime : 0f;
        _drainingNow = draining;
        if (_ai.StepInOverride == null) _ai.StepInOverride = TryStartInsteadOfStepIn;
        // 構えている・斬りに近づいている（まだ振りかぶっていない）間だけ。振りの途中で掴みに変えない
        if (!_ai.IsNeutral && !(_ai.CurrentModeName == "StepIn" && !_ai.IsAttackBusy)) return;
        TryStart();
    }

    /// <summary>BanjaCombatAI が構えから斬りに行く瞬間に聞いてくる。掴めるなら掴みに差し替える。</summary>
    bool TryStartInsteadOfStepIn() => TryStart();

    bool TryStart()
    {
        if (!useGrab || _ai == null || _handL == null || _player == null || _routine != null) return false;
        if (_engagedSince < 0f) return false;
        if (Time.time < (_drainingNow ? _nextDrainGrab : _nextGrab)) return false;
        if (!_drainingNow && Time.time - _engagedSince < firstGrabDelay) return false;
        if (_idleClock < playerIdleSeconds) return false;
        if (_ai.IsCombatPaused) return false;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform)) return false;

        Vector3 to = _player.position - transform.position; to.y = 0f;
        float d = to.magnitude;
        if (d < range.x || d > range.y) return false;
        if (Vector3.Angle(Flat(transform.forward), to) > frontHalfAngle) return false;
        if (Mathf.Abs(_player.position.y - transform.position.y) > 0.8f) return false;

        _routine = StartCoroutine(CoGrab());
        return true;
    }

    void BindPlayer(Transform player)
    {
        _player = player;
        _playerCc = player.GetComponent<CharacterController>();
        _kb = player.GetComponentOrNull<PlayerKnockbackController>() ?? player.GetComponentInParent<PlayerKnockbackController>();
        _sword = player.GetComponentInChildren<SimpleSwordAttack>();
        _drain = player.GetComponentInChildren<PlayerDrainHoleSkill>();
    }

    bool PlayerIsIdle()
    {
        if (_player == null) return false;
        if (_playerCc != null && new Vector2(_playerCc.velocity.x, _playerCc.velocity.z).magnitude > playerIdleSpeed) return false;
        if (PlayerDodgeController.IsDodging) return false;
        if (_sword != null && (_sword.IsPlayerAttackMotionActive || _sword.IsAttackButtonHeld)) return false;
        if (_drain != null && (_drain.IsCharging || _drain.IsNetActive)) return false;
        if (_kb != null && _kb.BlockStandardMovement) return false;
        return true;
    }

    IEnumerator CoGrab()
    {
        float total = telegraphSeconds + reachSeconds + liftSeconds + holdSeconds + slamWindupSeconds + slamSeconds + slamRecoverSeconds + 0.3f;
        // 向きは自分で回す（予兆の間はゆっくりしか追わない＝満ちる直前に横へ避ければ外れる）
        _ai.PauseCombat(total, true, true);
        GetComponent<EnemyStance>()?.KeepAggroFor(total + 0.5f);
        var barrier = GetComponent<WardenFrontBarrier>();
        if (barrier != null) barrier.ExternallyOpen = true;
        Debug.Log($"[WardenGrab] {name}: 掴みの予兆", this);

        // 1) 予兆: 左腕が赤く光り、手を引いて構える。床に届く範囲（細い長方形）が満ちていく
        EnsureGlow();
        Vector3 lane = FlatToPlayer();
        float laneLen = Mathf.Clamp(Vector3.Distance(Flat0(_player.position), Flat0(transform.position)) - reachHold, 0f, reachStep) + reachHold + 0.4f;
        if (floorTelegraph)
            _floor = EnemyExpandingRangeTelegraph.SpawnRectangle(transform.position + lane * 0.3f, lane, laneLen, floorTelegraphWidth, floorOutlineColor, floorFillColor);
        float t = 0f;
        while (t < telegraphSeconds)
        {
            t += Time.deltaTime;
            float k = t / telegraphSeconds;
            // 予兆の間はプレイヤーへ向き直るが、速さに上限がある
            lane = Vector3.RotateTowards(lane, FlatToPlayer(), telegraphTurnDegPerSec * Mathf.Deg2Rad * Time.deltaTime, 0f);
            transform.rotation = Quaternion.LookRotation(lane);
            _glow.intensity = armGlowIntensity * Mathf.SmoothStep(0f, 1f, k) * (0.85f + 0.15f * Mathf.Sin(t * 40f));
            Vector3 side = Vector3.Cross(Vector3.up, lane);
            // 手を体の横・少し後ろへ引く（溜め）
            _ikTarget = _shoulderL.position - side * 0.45f - lane * 0.25f - Vector3.up * 0.15f;
            _ikWeight = Mathf.MoveTowards(_ikWeight, 0.85f, Time.deltaTime * 4f);
            _lookTarget = _player.position + Vector3.up * 1.4f; _lookWeight = Mathf.MoveTowards(_lookWeight, 1f, Time.deltaTime * 4f);
            if (_floor != null) { _floor.SetWorldPose(transform.position + lane * 0.3f, lane); _floor.SetFill01(k); }
            yield return null;
        }
        if (_floor != null) { _floor.Dispose(); _floor = null; }

        // 2) 踏み込んで手を伸ばす。向きは満ちた瞬間の長方形のまま（追わない）
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        Vector3 dir = lane;
        Vector3 rel = _player.position - transform.position; rel.y = 0f;
        float along = Vector3.Dot(rel, dir);
        // 手が首元に届く所まで踏み込む。長方形より先へは行かない
        float stepLen = Mathf.Clamp(along - reachHold, 0f, Mathf.Max(0f, laneLen - 0.4f - reachHold));
        float moved = 0f;
        t = 0f;
        bool caught = false;
        while (t < reachSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / reachSeconds);
            float want = stepLen * (1f - (1f - k) * (1f - k));
            float step = want - moved; moved = want;
            Vector3 toP = _player.position - transform.position; toP.y = 0f;
            if (toP.magnitude > 0.9f) MoveBody(dir * step, agent);
            Vector3 neck = _player.position + Vector3.up * neckToFeet;
            // 手は長方形の中だけを伸びる（横へ逃げた首は追わない）
            Vector3 relN = neck - transform.position;
            float a2 = Mathf.Clamp(Vector3.Dot(new Vector3(relN.x, 0f, relN.z), dir), 0.3f, reachHold + 0.5f);
            Vector3 side2 = Vector3.Cross(Vector3.up, dir);
            float lat = Mathf.Clamp(Vector3.Dot(relN, side2), -floorTelegraphWidth * 0.5f, floorTelegraphWidth * 0.5f);
            Vector3 handGoal = transform.position + dir * a2 + side2 * lat + Vector3.up * neck.y - Vector3.up * transform.position.y;
            _ikTarget = Vector3.Lerp(_ikTarget, handGoal, 1f - Mathf.Exp(-Time.deltaTime * 22f));
            _ikWeight = 1f;
            _glow.intensity = armGlowIntensity;
            if (k > 0.55f && Vector3.Distance(_handL.position, neck) <= catchRadius && PlayerCanBeCaught()) { caught = true; break; }
            yield return null;
        }

        if (!caught)
        {
            // 3') 外した: 手を伸ばしたまま固まる（斬りどき）
            Debug.Log($"[WardenGrab] {name}: 掴みを外した", this);
            _ai.ResumeCombat();
            _ai.SetRecover(missRecoverSeconds, 0f);
            float m = 0f;
            while (m < missRecoverSeconds)
            {
                m += Time.deltaTime;
                _glow.intensity = Mathf.MoveTowards(_glow.intensity, 0f, Time.deltaTime * armGlowIntensity * 2f);
                _ikWeight = Mathf.MoveTowards(_ikWeight, 0f, Time.deltaTime / Mathf.Max(0.1f, missRecoverSeconds));
                _lookWeight = _ikWeight;
                yield return null;
            }
            Finish();
            yield break;
        }

        // 3) 掴んだ: 持ち上げる
        Debug.Log($"[WardenGrab] {name}: 掴んだ", this);
        float holdTotal = liftSeconds + holdSeconds + slamWindupSeconds + slamSeconds + 0.2f;
        if (_kb != null) _kb.TryBeginParalysis(holdTotal);
        _holding = true;
        if (barrier != null) barrier.ExternallyHidden = true;
        // 壁に押しつけて吊ると画が死ぬので、正面 ±90° のうち一番開けている向きへ、持ち上げながら向き直る
        _holdFacing = PickOpenFacing(Flat(transform.forward));
        Quaternion turnFrom = transform.rotation;
        Quaternion turnTo = Quaternion.LookRotation(_holdFacing);
        _ai.PauseCombat(total, true, true);
        if (_playerCc != null) _playerCc.enabled = false;
        PlayCatchSfx();
        PlayStruggleSfx();
        CombatHitStop.Request(0.06f, 0.05f, 0.08f);
        BeginCamera(_holdFacing);

        Vector3 start = _handL.position;
        t = 0f;
        while (t < liftSeconds + holdSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / liftSeconds);
            k = 1f - (1f - k) * (1f - k) * (1f - k);
            transform.rotation = Quaternion.Slerp(turnFrom, turnTo, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / (liftSeconds * 1.2f))));
            Vector3 fwd = _holdFacing;
            Vector3 top = _shoulderL.position + Vector3.up * liftAboveShoulder + fwd * 0.8f;
            _ikTarget = Vector3.Lerp(start, top, k);
            if (t > liftSeconds) _ikTarget += new Vector3(Mathf.Sin(t * 31f), Mathf.Sin(t * 23f), 0f) * 0.015f; // 暴れる手応え
            _glow.intensity = armGlowIntensity * (0.7f + 0.3f * Mathf.Sin(t * 30f));
            yield return null;
        }

        // 4) 叩きつける
        Vector3 from = _ikTarget;
        Vector3 slamPoint = transform.position + _holdFacing * 1.35f;
        if (NavMesh.SamplePosition(slamPoint, out NavMeshHit nh, 1.5f, NavMesh.AllAreas)) slamPoint = nh.position;
        Vector3 floorHand = slamPoint + Vector3.up * 0.55f;
        if (_vcam != null) { var mv0 = _vcam.GetComponent<WardenGrabCameraMove>(); if (mv0 != null) mv0.SlamPoint = slamPoint; }
        // 振りかぶり: 一瞬さらに高く・後ろへ引いてから叩きつける（溜めが無いと叩きつけが見えない）
        Vector3 wind = from + Vector3.up * 0.25f - _holdFacing * 0.2f;
        t = 0f;
        while (t < slamWindupSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / slamWindupSeconds);
            _ikTarget = Vector3.Lerp(from, wind, 1f - (1f - k) * (1f - k));
            yield return null;
        }
        from = _ikTarget;
        t = 0f;
        while (t < slamSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / slamSeconds);
            _ikTarget = Vector3.Lerp(from, floorHand, k * k);
            yield return null;
        }

        _holding = false;
        Vector3 land = slamPoint;
        _player.position = land;
        if (_playerCc != null) _playerCc.enabled = true;
        Physics.SyncTransforms();
        ApplySlamDamage(land);
        SpawnSlamFx(land);
        if (slamHitStopSeconds > 0f) CombatHitStop.Request(slamHitStopSeconds, 0.04f, 0.15f);
        GameplayCameraShake.Impulse(slamShake, 0.4f, 28f, 1.4f);
        if (_vcam != null) { var mv = _vcam.GetComponent<WardenGrabCameraMove>(); if (mv != null) mv.Slammed = true; }
        // 叩きつけで倒れた（死んだ）ら、死の演出の邪魔をしないようすぐカメラを返す
        var ph = _player.GetComponentOrNull<Health>() ?? _player.GetComponentInParent<Health>();
        if (ph != null && ph.IsDead) EndCamera(0.25f);

        // 5) 叩きつけたまま硬直（斬りどき）
        _ai.ResumeCombat();
        _ai.SetRecover(slamRecoverSeconds, 0f);
        float r = 0f;
        while (r < slamRecoverSeconds)
        {
            r += Time.deltaTime;
            if (r > cameraHoldAfterSlam) EndCamera();
            _glow.intensity = Mathf.MoveTowards(_glow.intensity, 0f, Time.deltaTime * armGlowIntensity * 2f);
            _ikWeight = Mathf.MoveTowards(_ikWeight, 0f, Time.deltaTime / Mathf.Max(0.1f, slamRecoverSeconds * 0.8f));
            _lookWeight = _ikWeight;
            yield return null;
        }
        EndCamera();
        Finish();
    }

    Vector3 PickOpenFacing(Vector3 fwd)
    {
        Vector3 from = transform.position + Vector3.up * 1.3f;
        Vector3 best = fwd; float bestScore = -1f;
        for (int a = -90; a <= 90; a += 15)
        {
            Vector3 d = Quaternion.AngleAxis(a, Vector3.up) * fwd;
            float dist = Physics.SphereCast(from, 0.35f, d, out RaycastHit h, 4f, ~0, QueryTriggerInteraction.Ignore)
                && !h.collider.transform.IsChildOf(transform) && !h.collider.transform.IsChildOf(_player) ? h.distance : 4f;
            float score = Mathf.Min(dist, 3.2f) - Mathf.Abs(a) * 0.004f; // 同じくらい開けていれば、向きを変えない方
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return Flat(best);
    }

    void Finish()
    {
        var barrier = GetComponent<WardenFrontBarrier>();
        if (barrier != null) { barrier.ExternallyOpen = false; barrier.ExternallyHidden = false; }
        _nextGrab = Time.time + cooldownSeconds;
        _nextDrainGrab = Time.time + drainCooldownSeconds;
        _idleClock = 0f;
        _ikWeight = 0f;
        _lookWeight = 0f;
        if (_glow != null) _glow.intensity = 0f;
        _routine = null;
    }

    bool PlayerCanBeCaught()
    {
        if (PlayerDodgeController.IsDodging) return false;
        if (PlayerKnockbackController.IsDownInvulnerable) return false;
        var h = _player.GetComponent<Health>();
        return h == null || !h.IsDead;
    }

    void Update()
    {
        if (_trail == null) return;
        // 予兆〜手を伸ばす間（IK が効いていて、まだ掴んでいない）だけ赤く太く
        bool on = _routine != null && !_holding && _ikWeight > 0.05f && _glow != null && _glow.intensity > 0.2f;
        _trailK = Mathf.MoveTowards(_trailK, on ? 1f : 0f, Time.deltaTime * (on ? 6f : 3f));
        _trail.widthMultiplier = Mathf.Lerp(_trailBaseWidth, armTrailWidth, _trailK);
        _trail.startColor = Color.Lerp(_trailBaseStart, armTrailColor, _trailK);
        _trail.endColor = Color.Lerp(_trailBaseEnd, new Color(armTrailColor.r, armTrailColor.g, armTrailColor.b, 0f), _trailK);
    }

    void LateUpdate()
    {
        if (!_holding || _player == null || _handL == null) return;
        // 首元を手に合わせて吊り下げる（体は番人の方を向く）
        Vector3 fwd = _holdFacing.sqrMagnitude > 0.01f ? _holdFacing : Flat(transform.forward);
        Vector3 p = _handL.position - Vector3.up * neckToFeet + fwd * holdInFront;
        _player.position = p;
        _player.rotation = Quaternion.LookRotation(-fwd);
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (_anim == null || layerIndex != 0) return;
        if (_ikWeight > 0.001f)
        {
            _anim.SetIKPositionWeight(AvatarIKGoal.LeftHand, _ikWeight);
            _anim.SetIKPosition(AvatarIKGoal.LeftHand, _ikTarget);
            // 掌を下へ向ける（首を掴む手）
            Vector3 fwd = Flat(transform.forward);
            _anim.SetIKRotationWeight(AvatarIKGoal.LeftHand, _ikWeight * 0.6f);
            _anim.SetIKRotation(AvatarIKGoal.LeftHand, Quaternion.LookRotation(fwd, Vector3.down));
        }
        else
        {
            _anim.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            _anim.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
        }
        if (_lookWeight > 0.001f)
        {
            _anim.SetLookAtWeight(_lookWeight, 0.25f, 0.8f, 0f, 0.6f);
            _anim.SetLookAtPosition(_lookTarget);
        }
        if (_holding && _player != null) _lookTarget = _player.position + Vector3.up * 1.5f;
    }

    void MoveBody(Vector3 delta, NavMeshAgent agent)
    {
        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh) agent.Move(delta);
        else transform.position += delta;
    }

    void EnsureGlow()
    {
        if (_glow != null) return;
        var go = new GameObject("WardenGrabGlow");
        go.transform.SetParent(_handL, false);
        _glow = go.AddComponent<Light>();
        _glow.type = LightType.Point;
        float lum = Mathf.Max(armGlowColor.r, Mathf.Max(armGlowColor.g, armGlowColor.b));
        _glow.color = lum > 0f ? armGlowColor / lum : Color.red;
        _glow.range = armGlowRange;
        _glow.intensity = 0f;
        _glow.shadows = LightShadows.None;
    }

    void ApplySlamDamage(Vector3 land)
    {
        if (_hitbox == null)
        {
            var go = new GameObject("WardenGrabSlamHitbox");
            go.transform.SetParent(transform, false);
            go.layer = gameObject.layer;
            var sc = go.AddComponent<SphereCollider>();
            sc.isTrigger = true;
            sc.radius = 0.4f / Mathf.Max(1e-3f, Mathf.Abs(transform.lossyScale.x));
            _hitbox = go.AddComponent<MeleeDamageHitbox>();
            _hitbox.ConfigureDealerRoot(transform);
            var baseHb = GetComponentInChildren<MeleeDamageHitbox>(true);
            float baseMul = baseHb != null && baseHb != _hitbox ? baseHb.AttackPowerMultiplier : 1f;
            _hitbox.SetAttackPowerMultiplier(baseMul * slamDamageMultiplier);
            _hitbox.EndMeleeHitWindow();
        }
        // 番人の側に少し寄せて置く（倒れる向きが番人から離れる向きになる）
        _hitbox.transform.position = land + Vector3.up * 0.6f - Flat(transform.forward) * 0.35f;
        var h = _player.GetComponentOrNull<Health>() ?? _player.GetComponentInParent<Health>();
        float before = h != null ? h.CurrentHealth : 0f;
        // 掴みのカメラ（演出扱い）の間はプレイヤーへのダメージが止められているので、この一撃だけ通す
        bool cine = PlayerInputModeState.IsCinematicBlockActive;
        if (cine) PlayerInputModeState.SetCinematicBlock(false);
        _hitbox.BeginMeleeHitWindow();
        bool hit = _hitbox.TryApplyToPlayerExternally(h, _player);
        _hitbox.EndMeleeHitWindow();
        if (cine) PlayerInputModeState.SetCinematicBlock(true);
        // 当たりで吹っ飛びが始まらなかった（軽い扱い・免疫など）ときも、叩きつけなので必ず倒す
        if (hit && _kb != null)
            _kb.TryBeginKnockback(_holdFacing, 2.5f, 3.0f);
        Debug.Log($"[WardenGrab] {name}: 叩きつけ hit={hit} dmg={(h != null ? before - h.CurrentHealth : 0f):0} knock={(_kb != null && _kb.IsDrivingKnockbackAnimator)}", this);
    }

    void SpawnSlamFx(Vector3 land)
    {
        var set = Resources.Load<DungeonFloorThemeSettings>("Dungeon/DungeonFloorThemeSettings");
        if (set != null && set.wardenPhaseTwoSlamVfx != null && set.wardenPhaseTwoSlamVfx.Length > 0 && set.wardenPhaseTwoSlamVfx[0] != null)
        {
            GameObject v = VfxPrefabUtility.Instantiate(set.wardenPhaseTwoSlamVfx[0], land + Vector3.up * 0.05f, Quaternion.identity);
            if (v != null) Destroy(v, 3f);
        }
        AudioClip[] land2 = _ai != null ? _ai.LandSfx : null;
        if (land2 != null && land2.Length > 0 && land2[0] != null)
            CombatOneShotAudio.PlayAtPoint(land2[Random.Range(0, land2.Length)], land, 1f, 0.85f, 0.92f);
    }

    void PlayCatchSfx()
    {
        var set = Resources.Load<DungeonFloorThemeSettings>("Dungeon/DungeonFloorThemeSettings");
        AudioClip[] c = set != null ? set.wardenGrabCatchSfx : null;
        if (c != null && c.Length > 0)
        {
            AudioClip clip = c[Random.Range(0, c.Length)];
            if (clip != null) CombatOneShotAudio.PlayAtPoint(clip, _handL.position, 0.9f, 0.85f, 0.95f);
        }
    }

    void PlayStruggleSfx()
    {
        var set = Resources.Load<DungeonFloorThemeSettings>("Dungeon/DungeonFloorThemeSettings");
        AudioClip[] c = set != null ? set.wardenGrabStruggleSfx : null;
        if (c == null || c.Length == 0) return;
        AudioClip clip = c[Random.Range(0, c.Length)];
        if (clip != null) CombatOneShotAudio.PlayAtPoint(clip, _player.position + Vector3.up * 1.2f, struggleVolume, 0.95f, 1.05f);
    }

    // ---------------------------------------------------------------- カメラ

    void BeginCamera(Vector3 dirToPlayer)
    {
        if (!useGrabCamera) return;
        var director = CinematicCameraDirector.TryResolve();
        if (director == null || CinematicCameraDirector.IsBusy) return;
        if (_vcam == null)
        {
            var go = new GameObject("WardenGrabCamera");
            go.transform.SetParent(transform.parent, true);
            _vcam = go.AddComponent<CinemachineVirtualCamera>();
            _vcam.Follow = null; _vcam.LookAt = null; _vcam.Priority = 0;
            go.AddComponent<WardenGrabCameraMove>();
        }
        _vcam.m_Lens.FieldOfView = grabCameraFov;
        var mv = _vcam.GetComponent<WardenGrabCameraMove>();
        mv.Begin(transform, _player, dirToPlayer);
        if (!director.BeginProceduralShot(_vcam, 0f)) return;
        _cameraReturning = false;
    }

    void EndCamera() => EndCamera(cameraReturnSeconds);

    bool _cameraReturning;

    void EndCamera(float seconds)
    {
        if (_vcam == null || _vcam.Priority <= 0 || _cameraReturning) return;
        _cameraReturning = true;
        var director = CinematicCameraDirector.TryResolve();
        if (director != null) director.BlendToGameplay(false, seconds);
        else _vcam.Priority = 0;
    }

    void ReleasePlayer(bool keep)
    {
        if (!_holding) return;
        _holding = false;
        if (_playerCc != null) _playerCc.enabled = true;
    }

    Vector3 FlatToPlayer()
    {
        Vector3 v = _player.position - transform.position; v.y = 0f;
        return v.sqrMagnitude > 1e-4f ? v.normalized : Flat(transform.forward);
    }

    static Vector3 Flat0(Vector3 v) { v.y = 0f; return v; }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }
}

/// <summary>
/// 掴みのカメラ: 二人を横から、低い所から見上げる。壁の多いダンジョンなので、
/// 始めに二人の周りを一周調べて、見通せて・壁から離れた位置を選ぶ（選んだら動かさず、ゆっくり寄るだけ）。
/// </summary>
public sealed class WardenGrabCameraMove : MonoBehaviour
{
    Transform _warden, _player;
    Vector3 _pos, _dolly, _mid;
    float _t;
    bool _on;
    static readonly RaycastHit[] Hits = new RaycastHit[16];

    public void Begin(Transform warden, Transform player, Vector3 dirWardenToPlayer)
    {
        _warden = warden; _player = player;
        // プレイヤーは番人の正面（これから向き直る向き）に吊られる。その位置で画を決める
        Vector3 a = warden.position, b = warden.position + new Vector3(dirWardenToPlayer.x, 0f, dirWardenToPlayer.z).normalized * 1.0f;
        _mid = (a + b) * 0.5f;
        Vector3 axis = dirWardenToPlayer; axis.y = 0f; axis.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        float bestScore = -1e9f; Vector3 best = _mid + side * 2.5f + Vector3.up * 0.6f;
        // 1 段目: 見通せて（二人とも映る）壁から離れた所。2 段目: 二人の真ん中から見通せるだけ（近くてもよい）
        for (int tier = 0; tier < 2 && bestScore < -1e8f; tier++)
        {
            float[] radii = tier == 0 ? new[] { 4.2f, 3.5f, 2.8f } : new[] { 2.6f, 2.2f, 1.9f };
            for (int i = 0; i < 36; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(i * 10f, Vector3.up) * side;
                foreach (float radius in radii)
                {
                    Vector3 c = _mid + dir * radius + Vector3.up * 0.6f;
                    if (Blocked(_mid + Vector3.up * 1.2f, c, tier == 0 ? 0.3f : 0.15f)) continue;
                    if (tier == 0 && (Blocked(c, a + Vector3.up * 1.8f, 0.05f) || Blocked(c, b + Vector3.up * 1.6f, 0.05f))) continue;
                    // プレイヤー側の斜め横（軸から 25〜65°）が一番良い: 番人の顔と、吊り上げられたプレイヤーの横顔が両方見える。
                    // 番人の背中側は外套が画面を塞ぐので大きく減点
                    float towardPlayer = Vector3.Dot(dir, axis);
                    float ang = Mathf.Acos(Mathf.Clamp(towardPlayer, -1f, 1f)) * Mathf.Rad2Deg;
                    float angScore = ang >= 25f && ang <= 65f ? 3f : ang < 25f ? 1.5f : ang <= 95f ? 1.2f : -4f;
                    float clear = Clearance(c);
                    float score = angScore + Mathf.Min(clear, 2f) * 0.8f + radius * 0.5f;
                    if (score > bestScore) { bestScore = score; best = c; }
                }
            }
        }
        Debug.Log($"[WardenGrab] カメラ位置 score={bestScore:0.0} 二人の中点から {Vector3.Distance(best, _mid):0.0}m", this);
        Slammed = false;
        SlamPoint = null;
        _pos = best;
        _dolly = (_mid + Vector3.up * 0.6f - best).normalized * 0.6f;
        _t = 0f;
        _on = true;
        transform.position = _pos;
        transform.rotation = Look();
    }

    bool Blocked(Vector3 from, Vector3 to, float radius)
    {
        Vector3 d = to - from; float len = d.magnitude;
        if (len < 1e-3f) return false;
        int n = Physics.SphereCastNonAlloc(from, radius, d / len, Hits, len, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Transform t = Hits[i].collider.transform;
            if ((_warden != null && t.IsChildOf(_warden)) || (_player != null && t.IsChildOf(_player))) continue;
            if (Hits[i].collider.attachedRigidbody != null && !Hits[i].collider.attachedRigidbody.isKinematic) continue;
            return true;
        }
        return false;
    }

    static float Clearance(Vector3 c)
    {
        float m = 3f;
        for (int k = 0; k < 8; k++)
        {
            Vector3 d = Quaternion.AngleAxis(k * 45f, Vector3.up) * Vector3.forward;
            if (Physics.Raycast(c, d, out var h, 3f, ~0, QueryTriggerInteraction.Ignore)) m = Mathf.Min(m, h.distance);
        }
        return m;
    }

    /// <summary>叩きつけた後か（床に倒れたプレイヤーと番人を見下ろし気味に収める）。</summary>
    public bool Slammed { get; set; }
    /// <summary>叩きつける床の位置。叩きつけた後はここを画に入れる。</summary>
    public Vector3? SlamPoint { get; set; }

    Quaternion Look()
    {
        // 持ち上げている間は、手のあたり（二人の真ん中の上）を見上げる
        Vector3 aim = (_warden.position * 0.55f + _player.position * 0.45f);
        if (Slammed && SlamPoint.HasValue) { aim = (_warden.position * 0.4f + SlamPoint.Value * 0.6f); aim.y = SlamPoint.Value.y + 0.7f; }
        else aim.y = Mathf.Max(_warden.position.y + 1.6f, _player.position.y + 1.1f);
        return Quaternion.LookRotation(aim - transform.position);
    }

    void LateUpdate()
    {
        if (!_on || _warden == null || _player == null) return;
        _t += Time.deltaTime;
        Vector3 want = _pos + _dolly * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_t / 1.4f));
        if (Slammed) want = _pos - _dolly * 0.6f + Vector3.up * 0.5f; // 叩きつけたら少し引いて、上から床を見る
        transform.position = Slammed ? Vector3.Lerp(transform.position, want, 1f - Mathf.Exp(-Time.deltaTime * 6f)) : want;
        transform.rotation = Quaternion.Slerp(transform.rotation, Look(), 1f - Mathf.Exp(-Time.deltaTime * 12f));
    }
}
