using UnityEngine;

/// <summary>
/// ウィザード（mage モデル）の杖の置き方。アニメの後（LateUpdate）に毎フレーム置き直す。
/// mage の動きは杖を持たない前提なので、手の骨に付けただけだと杖が手のひらの外を通り、歩くと横倒しになる。
///
/// Hover（既定）: 手を離れて右手の外側に浮く（「中身は空っぽ・手も杖も浮いている」）。上下にゆっくり揺れ、手に少し遅れてついてくる。
///   動くと頭が後ろに残って傾く。詠唱中（Attack）は持ち上がって頭を前へ、ダウン中は下がって外側へ倒れ、ひるみで少しのけぞる。死亡で床に落ちて寝る。
/// Grip: 手で握る。ほぼまっすぐ立てて、手首の向きを少し混ぜる。
///
/// 杖（Weapon）のローカル -Y が杖の頭（結晶）側。
/// 2026-10-02: SSD 破損で失われたため、設計メモ（wizard_model_and_enemy_tips_1001.md）から作り直した版。
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class WizardStaffGrip : MonoBehaviour
{
    /// <summary>
    /// HandCircle（2026-10-12 自分の指示「杖けして、手から魔法陣出すようにして」）:
    /// 杖は出さない。弾の出口（castOrigin）を右手の少し前に置く。
    /// 魔法陣は WizardFireBoltAttack の MagicCircleController（溜め・発動の光り方つき）が castOrigin に出すので、
    /// ここでは出さない（circleMaterial は空のまま）。WizardCombatAI の useMagicCastAnchor は OFF にすること
    /// （ON だと弾と魔法陣が「体から決まった場所」＝左肩の上に出る）。
    /// circleMaterial を入れると、ここでも簡易の魔法陣を出す（MagicCircleController を使わない敵用）。
    /// </summary>
    public enum Mode { Hover, Grip, HandCircle }

    [SerializeField] Mode mode = Mode.Hover;
    [SerializeField] Transform staff;
    [SerializeField] Transform hand;
    [SerializeField] Animator animator;
    [Tooltip("弾の出口。Hover のときは杖の結晶へ動かす")]
    [SerializeField] Transform castOrigin;
    [SerializeField] bool moveCastOriginInHover = true;
    [Tooltip("杖のローカルでの結晶の位置（握りが原点）")]
    [SerializeField] Vector3 crystalLocal = new Vector3(0f, -115f, 0f);

    [Header("Hover")]
    [Tooltip("手からのずれ（体の向き基準: 右・上・前）")]
    [SerializeField] Vector3 hoverOffset = new Vector3(0.22f, -0.05f, 0.12f);
    [SerializeField, Min(0.1f)] float followSharpness = 7f;
    [SerializeField] float bobAmplitude = 0.05f;
    [SerializeField] float bobSpeed = 1.3f;
    [SerializeField, Range(0f, 40f)] float maxLagTilt = 18f;
    [SerializeField] float lagTiltPerSpeed = 6f;
    [Header("状態ごと")]
    [SerializeField] float castLift = 0.25f;
    [SerializeField, Range(0f, 80f)] float castTilt = 35f;
    [SerializeField] float downDrop = 0.4f;
    [SerializeField, Range(0f, 90f)] float downTilt = 50f;
    [SerializeField, Range(0f, 40f)] float hitLean = 12f;
    [SerializeField, Min(0.05f)] float stateBlend = 6f;
    [Header("Grip")]
    [SerializeField, Range(0f, 1f)] float wristBlend = 0.2f;

    [Header("HandCircle（杖なし・手から魔法陣）")]
    [Tooltip("魔法陣の材質（スクロールの光る魔法陣と同じもの）")]
    [SerializeField] Material circleMaterial;
    [Tooltip("魔法陣の直径（m）")]
    [SerializeField, Min(0.05f)] float circleDiameter = 0.6f;
    [Tooltip("手から前へ出す距離（m）。魔法陣と弾の出口はここ")]
    [SerializeField] float handForward = 0.32f;
    [Tooltip("手から上へずらす（m）")]
    [SerializeField] float handUp = 0.04f;
    [Tooltip("魔法陣が開く／閉じる速さ（1/秒）")]
    [SerializeField, Min(0.1f)] float circleOpenSpeed = 7f;
    [Tooltip("魔法陣が回る速さ（度/秒）")]
    [SerializeField] float circleSpinDegreesPerSecond = 120f;

    Transform _circle;
    float _circleOpen;
    float _circleSpin;

    Vector3 _pos, _vel, _lastPos;
    Quaternion _rot;
    Vector3 _castOriginLocal;
    Transform _castOriginParent;
    bool _init;
    float _lift, _tiltFwd, _tiltOut, _lean;
    bool _dead;
    float _deadTime;
    Vector3 _deadFloor;

    static readonly int s_attack = Animator.StringToHash("Attack");
    static readonly int s_hit = Animator.StringToHash("HitStun");
    static readonly int s_death = Animator.StringToHash("Death");
    static readonly int s_downStart = Animator.StringToHash("Down_Start");
    static readonly int s_downLoop = Animator.StringToHash("Down_Loop");
    static readonly int s_downEnd = Animator.StringToHash("Down_End");

    void Awake()
    {
        if (castOrigin != null)
        {
            _castOriginParent = castOrigin.parent;
            _castOriginLocal = castOrigin.localPosition;
        }
    }

    void OnDisable()
    {
        if (castOrigin != null && _castOriginParent != null)
            castOrigin.localPosition = _castOriginLocal;
    }

    void LateUpdate()
    {
        if (staff == null || hand == null)
            return;

        Transform body = transform;
        Vector3 fwd = body.forward; fwd.y = 0f; fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);

        int state = 0;
        if (animator != null && animator.isActiveAndEnabled)
            state = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;

        if (mode == Mode.HandCircle && state == s_death)
        {
            if (_circle != null)
                _circle.gameObject.SetActive(false);
            return;
        }

        if (state == s_death && !_dead)
        {
            _dead = true;
            _deadTime = Time.time;
            Vector3 p = staff.position + Vector3.up * 0.5f;
            _deadFloor = Physics.Raycast(p, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : body.position;
        }

        if (_dead)
        {
            float t = Mathf.Clamp01((Time.time - _deadTime) / 0.6f);
            Vector3 lyingPos = _deadFloor + Vector3.up * 0.06f + right * 0.3f;
            Quaternion lying = Quaternion.LookRotation(Vector3.up, right) * Quaternion.Euler(90f, 0f, 0f);
            staff.position = Vector3.Lerp(staff.position, lyingPos, t * t);
            staff.rotation = Quaternion.Slerp(staff.rotation, lying, t);
            return;
        }

        if (mode == Mode.HandCircle)
        {
            TickHandCircle(state, fwd);
            return;
        }

        if (mode == Mode.Grip)
        {
            Vector3 up = Vector3.Slerp(Vector3.up, -hand.forward, wristBlend);
            staff.SetPositionAndRotation(hand.position, Quaternion.LookRotation(fwd, -up));
            if (castOrigin != null && _castOriginParent != null)
                castOrigin.localPosition = _castOriginLocal;
            return;
        }

        bool cast = state == s_attack;
        bool down = state == s_downStart || state == s_downLoop || state == s_downEnd;
        bool hitStun = state == s_hit;
        float k = 1f - Mathf.Exp(-stateBlend * Time.deltaTime);
        _lift = Mathf.Lerp(_lift, cast ? castLift : (down ? -downDrop : 0f), k);
        _tiltFwd = Mathf.Lerp(_tiltFwd, cast ? castTilt : 0f, k);
        _tiltOut = Mathf.Lerp(_tiltOut, down ? downTilt : 0f, k);
        _lean = Mathf.Lerp(_lean, hitStun ? hitLean : 0f, k);

        Vector3 target = hand.position + right * hoverOffset.x + Vector3.up * hoverOffset.y + fwd * hoverOffset.z;
        target.y += _lift + Mathf.Sin(Time.time * bobSpeed * Mathf.PI * 2f * 0.5f) * bobAmplitude;

        if (!_init)
        {
            _pos = _lastPos = target;
            _init = true;
        }
        _pos = Vector3.Lerp(_pos, target, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        Vector3 v = (_pos - _lastPos) / Mathf.Max(Time.deltaTime, 1e-4f);
        _lastPos = _pos;
        v.y = 0f;
        _vel = Vector3.Lerp(_vel, v, 0.2f);

        // 杖の頭（上）の向き: 動くと頭が後ろに残る、詠唱で前へ、ダウンで外へ、ひるみで後ろへ
        Vector3 staffUp = Vector3.up;
        float lag = Mathf.Min(maxLagTilt, _vel.magnitude * lagTiltPerSpeed);
        if (_vel.sqrMagnitude > 0.0001f)
            staffUp = Quaternion.AngleAxis(lag, Vector3.Cross(Vector3.up, -_vel.normalized)) * staffUp;
        staffUp = Quaternion.AngleAxis(_tiltFwd - _lean, right) * staffUp;
        staffUp = Quaternion.AngleAxis(-_tiltOut, fwd) * staffUp;

        staff.SetPositionAndRotation(_pos, Quaternion.LookRotation(fwd, -staffUp));

        if (castOrigin != null && moveCastOriginInHover)
            castOrigin.position = staff.TransformPoint(crystalLocal);
    }
    /// <summary>杖なし: 杖を隠し、弾の出口を手の前へ。詠唱中は魔法陣を開いて回す。</summary>
    void TickHandCircle(int state, Vector3 fwd)
    {
        if (staff != null && staff.gameObject.activeSelf)
            staff.gameObject.SetActive(false);

        Vector3 origin = hand.position + fwd * handForward + Vector3.up * handUp;
        if (castOrigin != null)
            castOrigin.position = origin;

        bool cast = state == s_attack;
        float target = cast ? 1f : 0f;
        _circleOpen = Mathf.MoveTowards(_circleOpen, target, circleOpenSpeed * Time.deltaTime);

        if (circleMaterial == null)
            return;

        if (_circle == null)
        {
            if (_circleOpen <= 0f)
                return;
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "WizardHandCircle";
            Collider c = q.GetComponent<Collider>();
            if (c != null)
                Destroy(c);
            MeshRenderer mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = circleMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            q.transform.SetParent(transform, true);
            _circle = q.transform;
        }

        bool visible = _circleOpen > 0.001f;
        if (_circle.gameObject.activeSelf != visible)
            _circle.gameObject.SetActive(visible);
        if (!visible)
            return;

        _circleSpin += circleSpinDegreesPerSecond * Time.deltaTime;
        // 開くときは少し行き過ぎてから落ち着く
        float e = 1f - Mathf.Pow(1f - _circleOpen, 3f);
        float scale = circleDiameter * (e + Mathf.Sin(_circleOpen * Mathf.PI) * 0.12f);
        // Quad の表は -Z 側。表をウィザードの前（狙う側）へ向ける
        _circle.SetPositionAndRotation(origin, Quaternion.LookRotation(-fwd) * Quaternion.Euler(0f, 0f, _circleSpin));
        Vector3 parentScale = transform.lossyScale;
        _circle.localScale = new Vector3(
            scale / Mathf.Max(1e-4f, parentScale.x),
            scale / Mathf.Max(1e-4f, parentScale.y),
            scale / Mathf.Max(1e-4f, parentScale.z));
    }
}
