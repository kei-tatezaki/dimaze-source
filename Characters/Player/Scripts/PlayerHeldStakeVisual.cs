using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 魔力の杭を右手に構えて、攻撃ボタンで投げる（2026-11-09 朝 本人「右手に持つようにしない？攻撃ボタン押したら投げる」）。
///
/// <b>構える／しまう</b>（本人選択「数字キーで持つ/しまう」）:
///   ・杭の枠の数字キーを押すと右手に構える。もう一度押すとしまって剣に戻る
///   ・Q（持ち替え）でもしまう（このときは武器は持ち替えない）
///   ・パッドの「使う」（RB）も同じく構える／しまう
///   ・階に入った直後・別の枠を選んだとき・杭が尽きたときは剣
/// <b>構えている間</b>: 剣は手から消え、攻撃ボタン（剣・落下攻撃・杖など）は全部「杭を投げる」になる。
/// 照準の先には刺さる場所の輪が出る。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerHeldStakeVisual : MonoBehaviour
{
    public const string StakeItemId = "magic_stake";

    const float HeldScale = 0.55f;
    static readonly Vector3 GripTipLocal = new Vector3(0.6619f, -0.0290f, -0.7491f);    // 手の座標での杭の先の向き
    static readonly Vector3 GripPointLocal = new Vector3(-0.00006f, 0.00075f, -0.00015f); // 手の座標での握る点（骨は 100 倍）
    const float GripTipAhead = 0.26f;
    const float ThrowInterval = 0.28f;

    /// <summary>杭を構えているか（枠の選択とは別。数字キーで切り替える）。</summary>
    static bool s_ready;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_ready = false; s_aiming = false; }

    /// <summary>今、右手に杭を持っている（＝攻撃ボタンが杭を構える・投げる）。</summary>
    public static bool IsHeld => s_ready && IsStakeSelected();

    /// <summary>
    /// 攻撃ボタンを押している間＝振りかぶって狙っている（2026-11-10 本人「杭は押して構えて、離したら投げる」）。
    /// 離した瞬間に投げる。照準の印と構えのアニメはこの間だけ出る。
    /// </summary>
    public static bool IsAiming => IsHeld && s_aiming;
    static bool s_aiming;

    Transform _hand;
    GameObject _held;
    float _hiddenUntil;
    float _nextThrowAt;

    void Awake()
    {
        _hand = FindRightHand(transform);
        DungeonRunController.LayoutChanged += OnLayoutChanged;
    }

    void OnDestroy()
    {
        DungeonRunController.LayoutChanged -= OnLayoutChanged;
        if (_marker != null) Destroy(_marker.gameObject);
        RestoreWeapon();
        if (s_ready) s_ready = false;
    }

    static void OnLayoutChanged() => s_ready = false;   // 階に入った直後は剣

    // ── 構える／しまう（ホットバー・持ち替えから呼ばれる）──────────────

    /// <summary>ホットバーで別の枠から杭の枠へ移ったとき。数字キーなら構える。</summary>
    public static void NotifySlotSelected(int hotbarIndex, bool fromNumberKey)
    {
        s_ready = fromNumberKey && IsStakeAt(hotbarIndex);
    }

    /// <summary>
    /// 選んでいる枠をもう一度押した（＝「使う」）とき。杭なら構える／しまうを切り替えて true（使うは行わない）。
    /// </summary>
    public static bool TryToggleFromHotbar(int hotbarIndex)
    {
        if (!IsStakeAt(hotbarIndex))
            return false;
        s_ready = !s_ready;
        return true;
    }

    /// <summary>Q（持ち替え）。構えていたらしまって true（武器は持ち替えない）。</summary>
    public static bool TryPutAwayFromSwap()
    {
        if (!IsHeld)
            return false;
        s_ready = false;
        return true;
    }

    void Update()
    {
        if (!IsHeld)
        {
            s_aiming = false;
            return;
        }
        bool canAct = PlayerInputModeState.AllowsCombatInput && UiCursorPolicy.IsMoveMode && !ItemBoxUI.IsInventoryOpen;
        // 押して構える → 離して投げる（2026-11-10）
        if (!s_aiming)
        {
            if (canAct && WasAttackPressed() && !MagicStakeGrapple.IsPulling)
                s_aiming = true;
            return;
        }
        if (!canAct) { s_aiming = false; return; }
        if (IsAttackHeld())
            return;
        s_aiming = false;
        if (Time.time < _nextThrowAt || MagicStakeGrapple.IsPulling)
            return;
        _nextThrowAt = Time.time + ThrowInterval;
        int idx = PlayerItemHotbarHud.SelectedIndex;
        if (ItemUseService.TryUseFromHotbarSlot(idx, out _))
            PlayerItemHotbarHud.RefreshIfActive();
        else if (PlayerItemHotbarHud.Instance != null)
            PlayerItemHotbarHud.Instance.PlayUseFailFeedback(idx);
    }

    static bool IsAttackHeld()
    {
        if (ProjectInputActions.IsPressed(ProjectInputActions.Attack))
            return true;
        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.isPressed;
    }

    /// <summary>攻撃ボタン。剣側は <see cref="PlayerGameplayGates.ShouldBlockPrimaryAttackInput"/> で止めてあるので、ここでは直接読む。</summary>
    static bool WasAttackPressed()
    {
        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.Attack))
            return true;
        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.wasPressedThisFrame;
    }

    void LateUpdate()
    {
        bool held = IsHeld;
        if (!held && s_ready && !IsStakeSelected())
            s_ready = false;   // 杭が尽きた・枠が変わった
        bool show = held && Time.time >= _hiddenUntil && !MagicStakeGrapple.IsPulling;
        if (show && _held == null)
            _held = BuildHeld();
        if (_held != null && _held.activeSelf != show)
            _held.SetActive(show);
        // 握る（2026-11-10）: 槍投げの構え（hero_stakeHold）で拳を前後に貫く向き。向きと握る点は
        // JumpActionClipBuilder.MeasureGrip で測った手の座標の値。杭の原点は先端なので、握る点から先を前へ出す
        if (_held != null && show)
        {
            if (_hand != null)
            {
                Vector3 dir = _hand.TransformDirection(GripTipLocal).normalized;
                Vector3 grip = _hand.TransformPoint(GripPointLocal);
                _held.transform.rotation = Quaternion.LookRotation(dir, transform.up);
                _held.transform.position = grip + dir * GripTipAhead;
            }
        }
        // 構えている間は剣を手から消す
        if (held) HideWeapon(); else RestoreWeapon();
        UpdateAimMarker(IsAiming && !MagicStakeGrapple.IsPulling && PlayerInputModeState.AllowsCombatInput);
    }

    // ── 剣を隠す ──────────────
    readonly System.Collections.Generic.List<Renderer> _hiddenWeapon = new System.Collections.Generic.List<Renderer>();

    void HideWeapon()
    {
        PlayerEquipmentSync sync = PlayerEquipmentSync.Instance;
        GameObject w = sync != null ? sync.ActiveWeaponVisual : null;
        if (w == null)
            return;
        foreach (var r in w.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            if (_held != null && r.transform.IsChildOf(_held.transform)) continue;
            r.enabled = false;
            _hiddenWeapon.Add(r);
        }
    }

    void RestoreWeapon()
    {
        if (_hiddenWeapon.Count == 0)
            return;
        foreach (var r in _hiddenWeapon)
            if (r != null) r.enabled = true;
        _hiddenWeapon.Clear();
    }

    // ── 照準の先の印（刺さる場所に水色の輪）──────────────
    LineRenderer _marker;
    static Material s_markerMat;

    void UpdateAimMarker(bool want)
    {
        RaycastHit hit = default(RaycastHit);
        bool ok = want && ThrowMagicStakeItemUseEffect.TryResolveAimHit(transform, MagicStakeSettings.Get().aimMaxDistance, out hit);
        if (!ok)
        {
            if (_marker != null && _marker.enabled) _marker.enabled = false;
            return;
        }
        if (_marker == null)
            _marker = BuildMarker();
        _marker.enabled = true;
        Transform t = _marker.transform;
        t.position = hit.point + hit.normal * 0.03f;
        t.rotation = Quaternion.LookRotation(hit.normal);
        // 遠くても見える大きさに（距離に比例、半径 0.25〜0.9m）
        float d = Vector3.Distance(Camera.main != null ? Camera.main.transform.position : transform.position, hit.point);
        float sc = Mathf.Clamp(d * 0.03f, 0.25f, 0.9f);
        t.localScale = Vector3.one * sc;
        _marker.widthMultiplier = sc * 0.25f;   // 線の太さは Transform の大きさに付いてこない
        // 色で間合いを見せる（2026-11-10）: 水色＝ここに刺せばすぐ食いつける／橙＝刺さるが今の位置からは届かない／灰＝遠すぎて刺さらない
        MagicStakeSettings set = MagicStakeSettings.Get();
        float fromPlayer = Vector3.Distance(transform.position + Vector3.up * 1.2f, hit.point);
        Color c;
        float pulse;
        if (fromPlayer <= set.biteRange) { c = MagicStake.GlowColor; pulse = 0.7f + 0.3f * Mathf.Sin(Time.time * 7f); }
        else if (fromPlayer <= set.throwAccurateDistance) { c = new Color(1f, 0.62f, 0.2f); pulse = 0.8f; }
        else { c = new Color(0.55f, 0.55f, 0.58f); pulse = 0.45f; }
        _marker.startColor = _marker.endColor = new Color(c.r, c.g, c.b, pulse);
    }

    LineRenderer BuildMarker()
    {
        var go = new GameObject("MagicStakeAimMarker");
        var lr = go.AddComponent<LineRenderer>();
        if (s_markerMat == null) s_markerMat = new Material(Shader.Find("Sprites/Default"));
        lr.sharedMaterial = s_markerMat;
        lr.useWorldSpace = false;
        lr.loop = true;
        const int n = 28;
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
        }
        lr.widthMultiplier = 0.06f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    /// <summary>左手（プレイヤーの骨は人型ではないので名前で探す: LeftHandPosition → hand.L）。</summary>
    public static Transform FindLeftHand(Transform root)
    {
        Transform hand = null, socket = null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "LeftHandPosition") socket = t;
            else if (t.name == "hand.L") hand = t;
        }
        if (socket != null) return socket;
        if (hand != null) return hand;
        var an = root.GetComponentInChildren<Animator>();
        return an != null && an.isHuman ? an.GetBoneTransform(HumanBodyBones.LeftHand) : null;
    }

    /// <summary>右手（hand.R）。剣の手。</summary>
    public static Transform FindRightHand(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == "hand.R") return t;
        var an = root.GetComponentInChildren<Animator>();
        return an != null && an.isHuman ? an.GetBoneTransform(HumanBodyBones.RightHand) : null;
    }

    public static bool IsStakeSelected() => IsStakeAt(PlayerItemHotbarHud.SelectedIndex);

    static bool IsStakeAt(int idx)
    {
        if (idx < 0) return false;
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null) return false;
        string id = box.GetUiSlotItemId(ItemBoxUiSlots.HotbarToUiIndex(idx));
        if (string.IsNullOrEmpty(id)) return false;
        ItemData d = box.GetItemData(id);
        return d != null && d.itemId == StakeItemId;
    }

    GameObject BuildHeld()
    {
        Transform parent = _hand != null ? _hand : transform;
        // 見た目は投げる杭と同じ物を借りて、飛ぶ・刺さる部品を外す
        MagicStake s = MagicStake.PlaceStuck(parent.position, Vector3.up, null);
        GameObject go = s.gameObject;
        Destroy(s);
        go.name = "HeldMagicStake";
        go.transform.SetParent(parent, false);
        // 手の骨は大きさ 100 倍で入っている（FBX の単位）。ずらす量も大きさも親の大きさで割る
        float ps = parent.lossyScale.x > 1e-3f ? parent.lossyScale.x : 1f;
        go.transform.localPosition = new Vector3(0f, 0.04f, 0.02f) / ps;
        go.transform.localScale = Vector3.one * (HeldScale / ps);
        var light = go.GetComponentInChildren<Light>();
        if (light != null) light.intensity = 0.6f;
        return go;
    }

    /// <summary>
    /// 杭が飛び出す位置。押した瞬間に飛ばすので、腕を振り切った先（右肩の少し上・前）から出す。
    /// 手の位置（腰の横）から出すと、振りかぶる腕より先に腰から杭が出て見える。
    /// </summary>
    public static Vector3 ThrowOrigin(Transform user, Vector3 aimDir = default(Vector3))
    {
        var v = user != null ? user.GetComponent<PlayerHeldStakeVisual>() : null;
        Vector3 fwd = aimDir.sqrMagnitude > 1e-4f ? aimDir.normalized : user.forward;
        if (v != null && v._shoulder == null)
            v._shoulder = FindChild(user, "upper_arm.R");
        if (v != null && v._shoulder != null)
            return v._shoulder.position + Vector3.up * 0.25f + fwd * 0.45f;
        if (v != null && v._hand != null)
            return v._hand.position;
        return user.position + Vector3.up * 1.4f + user.forward * 0.4f;
    }

    Transform _shoulder;

    static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    public static void NotifyThrown(Transform user, Vector3 throwDir = default(Vector3))
    {
        var v = user != null ? user.GetComponent<PlayerHeldStakeVisual>() : null;
        if (v != null) v._hiddenUntil = Time.time + 0.35f;
        var m = user != null ? user.GetComponent<PlayerStakeThrowMotion>() : null;
        if (m == null && user != null) m = user.gameObject.AddComponent<PlayerStakeThrowMotion>();
        if (m != null) m.Play(throwDir);
        var anim = user != null ? user.GetComponent<PlayerJumpActionAnim>() : null;
        if (anim != null) anim.PlayThrow();   // 投げるアニメ（上半身の層。2026-11-10）
    }
}
