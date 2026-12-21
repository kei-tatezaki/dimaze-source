using UnityEngine;

/// <summary>
/// 縁のぼり（2026-11-10 本人決定「胸くらいの高さの縁は自動でよじ登る」）。
/// 空中で壁に向かっていて、胸〜頭の少し上の高さに縁（上に立てる面）があれば、手をかけて自動で上がる。
/// ジャンプが少し足りなくても登れるので、失敗のストレスが減り、続けて動きやすくなる。
/// 登っている間は回避・突進と同じ扱いでふつうの移動を止める（<see cref="PlayerGameplayGates.DodgeLockActive"/>）。
/// ついでに、空中のジャンプ（杭・回復の結晶で戻る）を使った瞬間の音と光もここで出す。
/// 設計: design/アスレチック作り込み_最初の5分_設計.md
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerLedgeMantle : MonoBehaviour
{
    public static bool IsMantling { get; private set; }

    [Tooltip("足元から縁までの高さの下限（m）。これより低い段は普通に歩くか跳ぶ")]
    [SerializeField] float minLedgeHeight = 0.55f;
    [Tooltip("足元から縁までの高さの上限（m）。手を伸ばして届く高さ")]
    [SerializeField] float maxLedgeHeight = 2.05f;
    [Tooltip("壁を探す距離（m・体の表面から）")]
    [SerializeField] float reach = 1.0f;
    [Tooltip("上へ上がる時間（秒）")]
    [SerializeField] float climbSeconds = 0.30f;   // アニメ hero_mantle に合わせる（2026-11-10。前 0.2）
    [Tooltip("縁の上へ乗り出す時間（秒）")]
    [SerializeField] float pullOverSeconds = 0.16f;
    [Tooltip("上へ速く動いている間（跳び上がりの途中）は登らない（m/秒）")]
    [SerializeField] float maxRisingSpeed = 3.5f;

    [Header("ぶら下がり（2026-11-11 本人「縁を掴んでよじ登るとこも大事」）")]
    [Tooltip("ON: 高い縁（autoMantleMaxHeight より上）は、手をかけてぶら下がる。ジャンプか壁の方へ入力で登る／離れる方へ入力で落ちる／左右で伝い歩き")]
    public bool enableLedgeHang = true;
    [Tooltip("このジャンプの頂上での足元から縁までがこれ以下なら、今までどおり自動でよじ登る（m）。これより高いとぶら下がる"
           + "（地面からだと「ジャンプの高さ＋この値」までの壁が自動よじ登り、それより高い壁はぶら下がり）")]
    public float autoMantleMaxHeight = 1.0f;
    [Tooltip("縁を探す高さの上限（足元から・m）")]
    public float hangMaxHeight = 2.7f;
    [Tooltip("ぶら下がったとき、足元から手（縁）までの高さ（m）")]
    public float hangHandHeight = 2.0f;
    [Tooltip("伝い歩きの速さ（m/秒）")]
    public float shimmySpeed = 1.8f;
    [Tooltip("ぶら下がりから登りきるまでの秒数")]
    public float climbFromHangSeconds = 0.42f;
    [Tooltip("掴んだ瞬間、手の位置へ体を寄せる秒数")]
    public float hangGrabSeconds = 0.16f;

    /// <summary>縁にぶら下がっている間（2026-11-11）。</summary>
    public static bool IsHanging { get; private set; }

    bool _hanging;
    float _hangT, _climbDur;
    Vector3 _hangPos, _hangFrom, _hangTop;
    float _animSpeedBefore = 1f;

    CharacterController _cc;
    SimplePlayerController _move;
    Animator _animator;
    float _cooldownUntil;
    Vector3 _from, _mid, _to;
    float _t;
    bool _active;

    void Awake()
    {
        _cc = GetComponent<CharacterController>();
        _move = GetComponent<SimplePlayerController>();
        _animator = GetComponentInChildren<Animator>();
    }

    void OnEnable() => SimplePlayerController.AirJumpUsed += OnAirJump;

    void OnDisable()
    {
        SimplePlayerController.AirJumpUsed -= OnAirJump;
        if (_hanging) DropFromHang();
        if (_active) Finish();
    }

    void Update()
    {
        if (_hanging)
        {
            TickHang(Time.deltaTime);
            return;
        }
        if (_active)
        {
            Tick(Time.deltaTime);
            return;
        }
        if (_cc == null || _move == null || Time.time < _cooldownUntil)
            return;
        if (!_move.IsAirborne || MagicStakeGrapple.IsPulling || PlayerGameplayGates.KnockbackLockActive || PlayerGameplayGates.DodgeLockActive)
            return;
        // 上へ速く動いている間は、ぶら下がり（手が届いた瞬間に掴む）だけ見る
        if (_move.CurrentVerticalVelocity > maxRisingSpeed && !enableLedgeHang)
            return;
        if (!PlayerInputModeState.AllowsCharacterMove)
            return;
        TryStart();
    }

    void TryStart()
    {
        Vector3 feet = transform.position;
        Vector3 fwd = _cc.velocity; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.25f) fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) return;
        fwd.Normalize();
        float r = _cc.radius;

        // 胸の高さで前に壁があるか
        Vector3 chest = feet + Vector3.up * 1.0f;
        if (!Physics.Raycast(chest, fwd, out RaycastHit wall, r + reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            // 胸の高さに無くても、膝の高さに壁があれば低い縁（跳び乗り損ね）を拾う
            if (!Physics.Raycast(feet + Vector3.up * 0.5f, fwd, out wall, r + reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return;
        }
        if (wall.collider.transform.root.CompareTag("Player") || Mathf.Abs(wall.normal.y) > 0.4f)
            return;
        Vector3 into = -wall.normal; into.y = 0f; into.Normalize();

        // 縁の上面を上から探す
        float maxH = enableLedgeHang ? Mathf.Max(maxLedgeHeight, hangMaxHeight) : maxLedgeHeight;
        Vector3 probe = wall.point + into * (r + 0.15f) + Vector3.up * (maxH + 0.6f - (wall.point.y - feet.y));
        if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, maxH + 0.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        if (top.normal.y < 0.8f || top.collider.transform.root.CompareTag("Player"))
            return;
        float h = top.point.y - feet.y;
        if (h < minLedgeHeight || h > maxH)
            return;
        // 高い縁は手をかけてぶら下がる（2026-11-11）。
        // このジャンプの頂上で足がどこまで上がるかを見積もり、そこから縁までが autoMantleMaxHeight より高ければぶら下がりの縁。
        // ぶら下がりの縁は、手が届いた瞬間（上がっている途中でも）に掴む。届かない間は待つ
        float vy = _move.CurrentVerticalVelocity;
        float apexFeet = feet.y + (vy > 0f ? vy * vy / (2f * Mathf.Max(1f, _move.GravityMagnitude)) : 0f);
        float gapAtApex = top.point.y - apexFeet;
        if (enableLedgeHang && gapAtApex > autoMantleMaxHeight)
        {
            float flat = Vector3.ProjectOnPlane(wall.point - feet, Vector3.up).magnitude;
            if (h <= hangHandHeight + 0.1f && flat <= r + 0.6f)
                TryStartHang(wall.point, top.point, into);
            return;
        }
        if (vy > maxRisingSpeed || h > maxLedgeHeight)
            return;

        // 上に立つ場所が空いているか
        Vector3 stand = top.point + into * 0.05f + Vector3.up * 0.04f;
        float height = _cc.height;
        Vector3 a = stand + Vector3.up * (r + 0.06f);
        Vector3 b = stand + Vector3.up * (height - r);
        if (Physics.CheckCapsule(a, b, r * 0.92f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        // 頭の上（今の位置から縁の高さまで）が空いているか
        Vector3 up0 = feet + Vector3.up * (height - r);
        if (Physics.SphereCast(up0, r * 0.9f, Vector3.up, out _, Mathf.Max(0.01f, h + 0.1f), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;

        // 手をかける所（縁の角。左右に 0.22m）
        _ledgeEdge = new Vector3(wall.point.x, top.point.y, wall.point.z);
        _ledgeInto = into;
        _from = feet;
        _mid = new Vector3(feet.x, top.point.y + 0.06f, feet.z) - into * 0.02f;
        _to = stand;
        _t = 0f;
        _climbDur = climbSeconds;
        _active = true;
        IsMantling = true;
        _cc.enabled = false;
        transform.rotation = Quaternion.LookRotation(into, Vector3.up);
        if (_animator != null && HasParam(_animator, "Grounded")) _animator.SetBool("Grounded", false);
        var anim = GetComponent<PlayerJumpActionAnim>();
        if (anim != null) anim.PlayMantle();   // 縁に手をかけて登るアニメ（2026-11-10）
    }

    void Tick(float dt)
    {
        _t += dt;
        float climb = _climbDur > 0f ? _climbDur : climbSeconds;
        float total = climb + pullOverSeconds;
        if (_t < climb)
        {
            float k = _t / Mathf.Max(0.01f, climb);
            k = k * k * (3f - 2f * k);      // ぶら下がり → 引き上げ → 上で緩む（アニメと合わせる）
            transform.position = Vector3.Lerp(_from, _mid, k);
        }
        else if (_t < total)
        {
            float k = (_t - climb) / Mathf.Max(0.01f, pullOverSeconds);
            transform.position = Vector3.Lerp(_mid, _to, k * k * (3f - 2f * k));
        }
        else
        {
            transform.position = _to;
            Finish();
        }
    }

    void Finish()
    {
        _active = false;
        IsMantling = false;
        _cooldownUntil = Time.time + 0.35f;
        if (_cc != null) _cc.enabled = true;
        Physics.SyncTransforms();
        if (_move != null) _move.StopAfterMantle();
    }

    // ── ぶら下がり（2026-11-11）──────────────
    Vector3 HangPosFor(Vector3 wallPoint, float topY, Vector3 into)
    {
        Vector3 p = new Vector3(wallPoint.x, topY - hangHandHeight, wallPoint.z) - into * (_cc.radius + 0.04f);
        return p;
    }

    bool CapsuleFree(Vector3 feetPos)
    {
        float r = _cc.radius;
        Vector3 a = feetPos + Vector3.up * (r + 0.06f);
        Vector3 b = feetPos + Vector3.up * (_cc.height - r - 0.04f);
        return !Physics.CheckCapsule(a, b, r * 0.9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    void TryStartHang(Vector3 wallPoint, Vector3 topPoint, Vector3 into)
    {
        Vector3 hp = HangPosFor(wallPoint, topPoint.y, into);
        if (!CapsuleFree(hp))
            return;
        _hanging = true;
        IsHanging = true;
        IsMantling = true;   // ほかの動き（アニメの切り替えなど）からは縁のぼりの最中と同じに見せる
        _hangT = 0f;
        _hangFrom = transform.position;
        _hangPos = hp;
        _hangTop = topPoint;
        _ledgeEdge = new Vector3(wallPoint.x, topPoint.y, wallPoint.z);
        _ledgeInto = into;
        _cc.enabled = false;
        transform.rotation = Quaternion.LookRotation(into, Vector3.up);
        if (_animator != null)
        {
            if (HasParam(_animator, "Grounded")) _animator.SetBool("Grounded", false);
            // 縁のぼりのアニメの最初（手をかけた姿勢）で止めて、ぶら下がりの形にする
            if (_animator.HasState(0, Animator.StringToHash("Mantle")))
            {
                _animator.Play("Mantle", 0, 0.02f);
                _animSpeedBefore = _animator.speed;
                _animator.speed = 0f;
            }
        }
        var sfx = Resources.Load<PlayerJumpSfx>("MagicStake/PlayerJumpSfx");
        if (sfx != null && sfx.landClip != null)
            CombatOneShotAudio.PlayAtPoint(sfx.landClip, _ledgeEdge, sfx.landVolume * 0.7f, 1.15f, 1.25f, emitWorldSound: false);
    }

    void TickHang(float dt)
    {
        _hangT += dt;
        if (_hangT < hangGrabSeconds)
        {
            float k = _hangT / Mathf.Max(0.01f, hangGrabSeconds);
            k = 1f - (1f - k) * (1f - k);   // 掴んだ瞬間に寄って、ぶら下がりへ落ち着く
            transform.position = Vector3.Lerp(_hangFrom, _hangPos, k);
            return;
        }
        transform.position = _hangPos;
        if (!PlayerInputModeState.AllowsCharacterMove)
            return;

        Vector2 mv = Vector2.zero;
        var moveAction = ProjectInputActions.Move;
        if (moveAction != null) mv = moveAction.ReadValue<Vector2>();
        if (SimplePlayerController.DebugMoveInputActive) mv = SimplePlayerController.DebugMoveInput;
        Transform cam = Camera.main != null ? Camera.main.transform : transform;
        Vector3 cf = cam.forward; cf.y = 0f; cf = cf.sqrMagnitude > 1e-4f ? cf.normalized : transform.forward;
        Vector3 cr = cam.right; cr.y = 0f; cr = cr.sqrMagnitude > 1e-4f ? cr.normalized : transform.right;
        Vector3 wish = cr * mv.x + cf * mv.y;
        Vector3 side = Vector3.Cross(Vector3.up, _ledgeInto).normalized;   // 縁に向かって右
        float toward = Vector3.Dot(wish, _ledgeInto);
        float along = Vector3.Dot(wish, side);

        bool jump = ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Crouch) || _debugClimbRequest;
        _debugClimbRequest = false;
        if (jump || (toward > 0.7f && _hangT > 0.25f))
        {
            if (TryClimbFromHang()) return;
        }
        if (toward < -0.7f && _hangT > 0.2f)
        {
            DropFromHang();
            return;
        }
        if (Mathf.Abs(along) > 0.3f)
            Shimmy(side * Mathf.Sign(along), dt);
    }

    bool _debugClimbRequest;
    /// <summary>確認用: 次のコマで登る（Claude の計測）。</summary>
    public void DebugRequestClimb() => _debugClimbRequest = true;
    /// <summary>確認用: 離す。</summary>
    public void DebugDrop() { if (_hanging) DropFromHang(); }

    void Shimmy(Vector3 dir, float dt)
    {
        Vector3 next = _hangPos + dir * shimmySpeed * dt;
        // 移った先にも壁と縁があるか（手の少し下の高さで壁を探し、上から縁を探す）
        Vector3 handLevel = next + Vector3.up * (hangHandHeight - 0.25f);
        if (!Physics.Raycast(handLevel, _ledgeInto, out RaycastHit wall, _cc.radius + 0.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        if (Mathf.Abs(wall.normal.y) > 0.4f) return;
        Vector3 probe = wall.point + _ledgeInto * (_cc.radius + 0.15f) + Vector3.up * 0.6f;
        if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        if (top.normal.y < 0.8f || Mathf.Abs(top.point.y - _hangTop.y) > 0.35f)
            return;
        Vector3 into = -wall.normal; into.y = 0f; into.Normalize();
        Vector3 hp = HangPosFor(wall.point, top.point.y, into);
        if (!CapsuleFree(hp))
            return;
        _hangPos = hp;
        _hangTop = top.point;
        _ledgeEdge = new Vector3(wall.point.x, top.point.y, wall.point.z);
        _ledgeInto = into;
        transform.SetPositionAndRotation(hp, Quaternion.LookRotation(into, Vector3.up));
    }

    bool TryClimbFromHang()
    {
        Vector3 stand = _hangTop + _ledgeInto * 0.3f + Vector3.up * 0.04f;
        if (!CapsuleFree(stand))
        {
            stand = _hangTop + _ledgeInto * 0.6f + Vector3.up * 0.04f;
            if (!CapsuleFree(stand)) return false;
        }
        EndHangPose();
        _from = transform.position;
        _mid = new Vector3(_from.x, _hangTop.y + 0.06f, _from.z) - _ledgeInto * 0.02f;
        _to = stand;
        _t = 0f;
        _climbDur = climbFromHangSeconds;
        _active = true;
        IsMantling = true;
        var anim = GetComponent<PlayerJumpActionAnim>();
        if (anim != null) anim.PlayMantle();
        return true;
    }

    void EndHangPose()
    {
        _hanging = false;
        IsHanging = false;
        if (_animator != null && _animator.speed == 0f) _animator.speed = _animSpeedBefore > 0f ? _animSpeedBefore : 1f;
    }

    void DropFromHang()
    {
        EndHangPose();
        IsMantling = false;
        _cooldownUntil = Time.time + 0.45f;
        // 壁から少し離して落とす
        transform.position = _hangPos - _ledgeInto * 0.12f;
        if (_cc != null) _cc.enabled = true;
        Physics.SyncTransforms();
        if (_move != null) _move.StopAfterMantle();
        if (_animator != null && _animator.HasState(0, Animator.StringToHash("InAir")))
            _animator.CrossFadeInFixedTime("InAir", 0.1f, 0);
    }

    // ── 手を縁に合わせる（アニメの後で 2 本骨の IK）──
    Vector3 _ledgeEdge, _ledgeInto;
    Transform _uaL, _faL, _hdL, _uaR, _faR, _hdR;

    void LateUpdate()
    {
        if (!_active && !_hanging)
            return;
        // ぶら下がり〜引き上げ〜突っ張りの間だけ（0〜0.24 秒は 1、0.34 秒で 0）。ぶら下がっている間はずっと 1
        float hold = Mathf.Max(0.24f, (_climbDur > 0f ? _climbDur : climbSeconds) - 0.06f);
        float w = _hanging ? 1f : (_t < hold ? 1f : 1f - Mathf.Clamp01((_t - hold) / 0.10f));
        if (w <= 0f)
            return;
        if (_uaL == null)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "upper_arm.L": _uaL = t; break;
                    case "forearm.L": _faL = t; break;
                    case "hand.L": _hdL = t; break;
                    case "upper_arm.R": _uaR = t; break;
                    case "forearm.R": _faR = t; break;
                    case "hand.R": _hdR = t; break;
                }
            }
        }
        Vector3 side = Vector3.Cross(Vector3.up, _ledgeInto).normalized;   // 右
        Vector3 back = -_ledgeInto;
        Vector3 l = _ledgeEdge - side * 0.22f + _ledgeInto * 0.06f + Vector3.up * 0.03f;
        Vector3 r = _ledgeEdge + side * 0.22f + _ledgeInto * 0.06f + Vector3.up * 0.03f;
        ReachArm(_uaL, _faL, _hdL, l, -side + back - Vector3.up * 0.5f, w);
        ReachArm(_uaR, _faR, _hdR, r, side + back - Vector3.up * 0.5f, w);
    }

    static void ReachArm(Transform a0, Transform a1, Transform a2, Vector3 target, Vector3 pole, float w)
    {
        if (a0 == null || a1 == null || a2 == null) return;
        Vector3 s = a0.position;
        float la = Vector3.Distance(s, a1.position), lb = Vector3.Distance(a1.position, a2.position);
        Vector3 to = target - s;
        float c = Mathf.Clamp(to.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
        Vector3 dir = to.normalized;
        float cosA = Mathf.Clamp((la * la + c * c - lb * lb) / (2f * la * c), -1f, 1f);
        Vector3 perp = Vector3.ProjectOnPlane(pole, dir);
        if (perp.sqrMagnitude < 1e-6f) perp = Vector3.ProjectOnPlane(Vector3.up, dir);
        perp.Normalize();
        Vector3 mid = s + (dir * cosA + perp * Mathf.Sqrt(1f - cosA * cosA)) * la;
        Vector3 end = s + dir * c;
        Quaternion handRot = a2.rotation;
        Quaternion q0 = Quaternion.FromToRotation(a1.position - s, mid - s) * a0.rotation;
        a0.rotation = Quaternion.Slerp(a0.rotation, q0, w);
        Quaternion q1 = Quaternion.FromToRotation(a2.position - a1.position, Vector3.Lerp(a2.position, end, w) - a1.position) * a1.rotation;
        a1.rotation = q1;
        a2.rotation = handRot;
    }

    static bool HasParam(Animator a, string name)
    {
        foreach (var p in a.parameters) if (p.name == name) return true;
        return false;
    }

    // ── 空中のジャンプの合図 ──────────────
    void OnAirJump(SimplePlayerController who)
    {
        if (who == null || who.transform != transform) return;
        var sfx = Resources.Load<PlayerJumpSfx>("MagicStake/PlayerJumpSfx");
        if (sfx != null && sfx.jumpClip != null)
            CombatOneShotAudio.PlayAtPoint(sfx.jumpClip, transform.position + Vector3.up * 0.3f, sfx.jumpVolume * 1.1f, 1.12f, 1.22f, emitWorldSound: false);
        AirJumpRing.Spawn(transform.position + Vector3.up * 0.1f);
    }
}

/// <summary>
/// 空中のジャンプを使った瞬間、足元に広がる水色の輪（魔力の色）＋下へ散る光の粒。
/// 2026-11-10 本人「追加ジャンプのエフェクトが変」→ 原因: 出た最初のコマは太さ・大きさ・色を Update で入れる前だったので、
/// 線の太さ 1m・半径 1m の白い円盤が 1 コマ見えていた。Awake で最初の値を入れるようにした。
/// </summary>
public sealed class AirJumpRing : MonoBehaviour
{
    static Material s_mat;
    LineRenderer _lr, _lr2;
    float _t;
    const float Seconds = 0.38f;

    public static void Spawn(Vector3 at)
    {
        var go = new GameObject("AirJumpRing");
        go.transform.position = at;
        go.AddComponent<AirJumpRing>();
        SpawnSparks(at);
    }

    void Awake()
    {
        if (s_mat == null) s_mat = new Material(Shader.Find("Sprites/Default"));
        _lr = MakeRing(gameObject);
        var inner = new GameObject("Inner");
        inner.transform.SetParent(transform, false);
        _lr2 = MakeRing(inner);
        inner.transform.localRotation = Quaternion.identity;   // 親がもう寝かせてある
        Apply();   // 最初のコマから正しい太さ・大きさ・色で出す
    }

    static LineRenderer MakeRing(GameObject go)
    {
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = s_mat;
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.alignment = LineAlignment.TransformZ;   // 地面に平らに寝かせる（カメラに向けると楕円の帯がよれる）
        const int n = 40;
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
        }
        lr.widthMultiplier = 0f;
        lr.startColor = lr.endColor = new Color(1f, 1f, 1f, 0f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        return lr;
    }

    void Update()
    {
        _t += Time.deltaTime / Seconds;
        if (_t >= 1f) { Destroy(gameObject); return; }
        Apply();
    }

    void Apply()
    {
        Color c = MagicStake.GlowColor;
        // 外の輪: 速く広がって消える
        float k = 1f - (1f - _t) * (1f - _t);
        transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1.25f, k);
        _lr.widthMultiplier = 0.11f * (1f - _t);
        _lr.startColor = _lr.endColor = new Color(c.r, c.g, c.b, 0.95f * (1f - _t));
        // 内の輪: 少し遅れて小さく
        float t2 = Mathf.Clamp01((_t - 0.12f) / 0.88f);
        _lr2.transform.localScale = Vector3.one * Mathf.Lerp(0.3f, 0.7f, t2);
        _lr2.widthMultiplier = 0.06f * (1f - t2) * (t2 > 0f ? 1f : 0f);
        Color w = Color.Lerp(c, Color.white, 0.5f);
        _lr2.startColor = _lr2.endColor = new Color(w.r, w.g, w.b, 0.8f * (1f - t2));
    }

    // ── 下へ散る光の粒 ──
    static Material s_sparkMat;

    static void SpawnSparks(Vector3 at)
    {
        var go = new GameObject("AirJumpSparks");
        go.transform.position = at;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.1f);
        main.startColor = MagicStake.GlowColor;
        main.gravityModifier = 1.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 55f;
        sh.radius = 0.15f;
        go.transform.rotation = Quaternion.LookRotation(Vector3.down);   // 下向きの円すい
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        if (s_sparkMat == null)
        {
            Shader sh2 = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh2 == null) sh2 = Shader.Find("Sprites/Default");
            s_sparkMat = new Material(sh2);
            if (s_sparkMat.HasProperty("_Surface")) s_sparkMat.SetFloat("_Surface", 1f);
            if (s_sparkMat.HasProperty("_Blend")) s_sparkMat.SetFloat("_Blend", 2f);   // 加算
            s_sparkMat.SetOverrideTag("RenderType", "Transparent");
            s_sparkMat.renderQueue = 3000;
            s_sparkMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            s_sparkMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            s_sparkMat.SetInt("_ZWrite", 0);
            s_sparkMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
        r.sharedMaterial = s_sparkMat;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.04f;
        r.lengthScale = 1.5f;
        ps.Play();
    }
}
