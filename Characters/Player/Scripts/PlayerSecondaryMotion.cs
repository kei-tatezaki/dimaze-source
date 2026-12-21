using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーの全部のアニメに上から足す「遅れ・行き過ぎ・慣性」（2026-11-04）。
///
/// 本人「普通にプレイヤーの全てのアニメーションが固い」
/// 調べて分かったこと（クリップの骨の動く量）:
///   ・髪の骨は全クリップで 0°（復活だけ動く）→ どんなに動いても髪が固まっている
///   ・ジャンプ中（hero_jinAir）と吹っ飛び中（hero_fly）は全部の骨が 0° ＝ 空中で石像
///   ・回避（hero_Dash）は腕だけ、横歩きは腰だけ。背骨・首はほぼ全クリップで 0°
///   ・ステートの切り替えが 0.04〜0.08 秒と短く、ポーズがパチッと切り替わる
/// クリップを作り直さずに、Animator の後（LateUpdate）で骨に足す。
///   1. 髪のばね: 髪の骨の先を、頭の動きに遅れて付いてくる点にする（揺れる・しなる）
///   2. ポーズのばね: 胸・首・頭・肩・左腕は、アニメの姿勢へ「ばね」で追う。急な切り替えで少し遅れて行き過ぎる（追従・重なり）。
///      右腕（武器）は触らない（攻撃の当たる瞬間がずれないように）
///   3. 慣性の傾き: 走り出しで前へ、止まりで後ろへ、曲がると内側へ倒れる。頭は曲がる先を少し先に向く
///   4. 空中: 上がる間は胸を反らし、落ちる間は少し丸める
///
/// 実行順 88: PlayerProceduralBodyMotion（85、腰の上下・踏み込み）の後、DrainHoleUpperBodyAim（90、胸を狙いへ向ける）の前。
/// masterEnable を OFF にすると何もしない（前と同じ）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(88)]
public sealed class PlayerSecondaryMotion : MonoBehaviour
{
    [Header("全体")]
    [SerializeField] bool masterEnable = true;
    [Tooltip("未設定なら子から探す。")]
    [SerializeField] Animator animator;

    [Header("1. 髪のばね")]
    [SerializeField] bool enableHair = true;
    [Tooltip("戻る速さ（Hz）。小さいほどゆったり揺れる。")]
    [SerializeField, Range(1f, 20f)] float hairHz = 6.5f;
    [SerializeField, Range(0.05f, 1.5f)] float hairDamping = 0.5f;
    [Tooltip("頭の動きに対して、どれだけ取り残されるか（1=完全に取り残される）。")]
    [SerializeField, Range(0f, 1f)] float hairInertia = 0.55f;
    [SerializeField, Range(5f, 80f)] float hairMaxDegrees = 22f;

    [Header("2. ポーズのばね（胸・首・頭・肩・左腕）")]
    [SerializeField] bool enablePoseSpring = true;
    [SerializeField, Range(2f, 30f)] float poseHz = 10f;
    [Tooltip("1 で行き過ぎなし。小さいほど行き過ぎて揺り戻す。")]
    [SerializeField, Range(0.2f, 1.2f)] float poseDamping = 0.8f;
    [Tooltip("アニメの姿勢から離れてよい最大角（度）。")]
    [SerializeField, Range(2f, 40f)] float poseMaxDegrees = 8f;
    [SerializeField, Range(0f, 1f)] float chestWeight = 0.55f;
    [SerializeField, Range(0f, 1f)] float neckWeight = 0.8f;
    [SerializeField, Range(0f, 1f)] float headWeight = 0.9f;
    [SerializeField, Range(0f, 1f)] float shoulderWeight = 0.7f;
    [SerializeField, Range(0f, 1f)] float leftArmWeight = 0.45f;

    [Header("3. 慣性の傾き")]
    [SerializeField] bool enableInertiaLean = true;
    [Tooltip("加速 1 m/s² あたりの前後の傾き（度）。")]
    [SerializeField, Range(0f, 4f)] float leanPerAccel = 0.8f;
    [SerializeField, Range(0f, 25f)] float maxLeanDegrees = 7f;
    [Tooltip("旋回（rad/s）× 速さ（m/s）あたりの内側への傾き（度）。")]
    [SerializeField, Range(0f, 4f)] float bankPerTurn = 0.9f;
    [SerializeField, Range(0f, 25f)] float maxBankDegrees = 6f;
    [Tooltip("頭が曲がる先を先に向く秒数（旋回の速さ × この秒数）。")]
    [SerializeField, Range(0f, 0.3f)] float headLeadSeconds = 0.05f;
    [SerializeField, Range(0f, 30f)] float maxHeadLeadDegrees = 6f;
    [SerializeField, Range(1f, 12f)] float leanHz = 3.6f;
    [SerializeField, Range(0.2f, 1.2f)] float leanDamping = 0.75f;

    [Header("4. 空中")]
    [SerializeField] bool enableAirArc = true;
    [Tooltip("上下の速さ 1 m/s あたりの胸の反り（度）。上がる間は反り、落ちる間は丸まる。")]
    [SerializeField, Range(0f, 4f)] float airArcPerSpeed = 1.6f;
    [SerializeField, Range(0f, 25f)] float maxAirArcDegrees = 8f;

    // ---------------------------------------------------------------- 内部
    Transform _spine, _chest, _neck, _head, _shoulderL, _shoulderR, _upperArmL;
    CharacterController _cc;

    sealed class PoseBone { public Transform t; public float w; public Quaternion q; public Vector3 av; public bool init; }
    readonly List<PoseBone> _pose = new List<PoseBone>();

    sealed class HairBone { public Transform t; public Transform child; public Vector3 tip; public Vector3 vel; public float len; public bool init; }
    readonly List<HairBone> _hair = new List<HairBone>();

    Vector3 _lastPos; Vector3 _vel; Vector3 _velSmoothed; float _lastYaw; float _yawRate; bool _motionInit;
    float _lean, _leanV, _bank, _bankV, _headLead, _headLeadV, _air, _airV;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        _cc = GetComponent<CharacterController>();
        var root = animator != null ? animator.transform : transform;
        _spine = Find(root, "spine"); _chest = Find(root, "chest"); _neck = Find(root, "neck"); _head = Find(root, "head");
        _shoulderL = Find(root, "shoulder.L"); _shoulderR = Find(root, "shoulder.R"); _upperArmL = Find(root, "upper_arm.L");
        AddPose(_chest, chestWeight); AddPose(_neck, neckWeight); AddPose(_head, headWeight);
        AddPose(_shoulderL, shoulderWeight); AddPose(_shoulderR, shoulderWeight); AddPose(_upperArmL, leftArmWeight);
        if (_head != null)
            foreach (Transform c in _head)
                if (c.name.StartsWith("hair")) CollectHair(c);
    }

    void OnEnable() { ResetAll(); }

    void AddPose(Transform t, float w) { if (t != null) _pose.Add(new PoseBone { t = t, w = w }); }

    void CollectHair(Transform t)
    {
        foreach (Transform c in t)
        {
            _hair.Add(new HairBone { t = t, child = c });
            CollectHair(c);
            break;   // 1 本の鎖として、最初の子だけたどる
        }
    }

    static Transform Find(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    public void ResetAll()
    {
        foreach (var p in _pose) p.init = false;
        foreach (var h in _hair) h.init = false;
        _motionInit = false;
        _lean = _leanV = _bank = _bankV = _headLead = _headLeadV = _air = _airV = 0f;
    }

    void LateUpdate()
    {
        if (!masterEnable) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;                 // 一時停止・ヒットストップの完全停止
        if (dt > 0.1f) { ResetAll(); dt = 0.1f; }

        // 体の動き（位置・向き）
        Vector3 pos = transform.position;
        float yaw = transform.eulerAngles.y;
        if (!_motionInit) { _lastPos = pos; _lastYaw = yaw; _vel = _velSmoothed = Vector3.zero; _yawRate = 0f; _motionInit = true; }
        Vector3 v = (pos - _lastPos) / dt;
        if (v.sqrMagnitude > 900f) { ResetAll(); _lastPos = pos; _lastYaw = yaw; return; }   // 瞬間移動
        Vector3 prevSm = _velSmoothed;
        _velSmoothed = Vector3.Lerp(_velSmoothed, v, 1f - Mathf.Exp(-12f * dt));
        Vector3 acc = (_velSmoothed - prevSm) / dt;
        float yr = Mathf.DeltaAngle(_lastYaw, yaw) * Mathf.Deg2Rad / dt;
        _yawRate = Mathf.Lerp(_yawRate, yr, 1f - Mathf.Exp(-14f * dt));
        _lastPos = pos; _lastYaw = yaw;

        if (enablePoseSpring) TickPose(dt);
        if (enableInertiaLean || enableAirArc) TickLean(dt, acc);
        if (enableHair) TickHair(dt);
    }

    void TickPose(float dt)
    {
        float w = 2f * Mathf.PI * poseHz;
        foreach (var p in _pose)
        {
            Quaternion target = p.t.localRotation;   // Animator（とその後の処理）が書いた今の姿勢
            if (!p.init) { p.q = target; p.av = Vector3.zero; p.init = true; continue; }
            // 11/04 修正: 1 コマで大きく進めると、コマの間隔が長いとき（FPS が落ちた・ゆっくり撮った）に計算が行き過ぎて震えた。
            // 1/240 秒ずつに分けて進める
            int n = Mathf.Clamp(Mathf.CeilToInt(dt / SubStep), 1, 64);
            float h = dt / n;
            for (int k = 0; k < n; k++)
            {
                Quaternion e2 = target * Quaternion.Inverse(p.q);
                if (e2.w < 0f) e2 = new Quaternion(-e2.x, -e2.y, -e2.z, -e2.w);
                e2.ToAngleAxis(out float a2, out Vector3 ax2);
                Vector3 e = (float.IsNaN(ax2.x) || a2 < 1e-4f) ? Vector3.zero : ax2 * (a2 * Mathf.Deg2Rad);
                p.av += (w * w * e - 2f * poseDamping * w * p.av) * h;
                float step = p.av.magnitude * h;
                if (step > 1e-6f) p.q = Quaternion.AngleAxis(step * Mathf.Rad2Deg, p.av.normalized) * p.q;
            }
            // 離れすぎない
            float off = Quaternion.Angle(p.q, target);
            if (off > poseMaxDegrees) p.q = Quaternion.Slerp(target, p.q, poseMaxDegrees / off);
            p.t.localRotation = Quaternion.Slerp(target, p.q, p.w);
        }
    }

    const float SubStep = 1f / 240f;

    static float Spring(ref float x, ref float vel, float target, float hz, float zeta, float dt)
    {
        float w = 2f * Mathf.PI * hz;
        int n = Mathf.Clamp(Mathf.CeilToInt(dt / SubStep), 1, 64);
        float h = dt / n;
        for (int k = 0; k < n; k++)
        {
            vel += (w * w * (target - x) - 2f * zeta * w * vel) * h;
            x += vel * h;
        }
        return x;
    }

    void TickLean(float dt, Vector3 accWorld)
    {
        Vector3 fwd = transform.forward; fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        bool grounded = _cc == null || _cc.isGrounded;
        float speed = new Vector2(_velSmoothed.x, _velSmoothed.z).magnitude;

        float leanT = 0f, bankT = 0f, leadT = 0f, airT = 0f;
        if (enableInertiaLean)
        {
            float aF = Vector3.Dot(accWorld, fwd);
            leanT = Mathf.Clamp(aF * leanPerAccel, -maxLeanDegrees, maxLeanDegrees);
            bankT = Mathf.Clamp(_yawRate * speed * bankPerTurn, -maxBankDegrees, maxBankDegrees);   // 右へ曲がる（yaw+）と右へ倒れる（下の -_bank で右へ）
            leadT = Mathf.Clamp(_yawRate * Mathf.Rad2Deg * headLeadSeconds, -maxHeadLeadDegrees, maxHeadLeadDegrees);
        }
        if (enableAirArc && !grounded)
            airT = Mathf.Clamp(_velSmoothed.y * airArcPerSpeed, -maxAirArcDegrees, maxAirArcDegrees);

        Spring(ref _lean, ref _leanV, leanT, leanHz, leanDamping, dt);
        Spring(ref _bank, ref _bankV, bankT, leanHz, leanDamping, dt);
        Spring(ref _headLead, ref _headLeadV, leadT, leanHz * 1.3f, 0.85f, dt);
        Spring(ref _air, ref _airV, airT, leanHz, 0.5f, dt);

        // 前後（+ で前へ）・左右（+ で右へ）。背骨と胸で分け合う。空中の反りは胸に（+ で反る＝後ろへ）
        if (_spine != null) _spine.rotation = Quaternion.AngleAxis(_lean * 0.5f, right) * Quaternion.AngleAxis(-_bank * 0.5f, fwd) * _spine.rotation;
        if (_chest != null) _chest.rotation = Quaternion.AngleAxis(_lean * 0.5f - _air, right) * Quaternion.AngleAxis(-_bank * 0.5f, fwd) * _chest.rotation;
        if (_head != null) _head.rotation = Quaternion.AngleAxis(_headLead, Vector3.up) * Quaternion.AngleAxis(-_lean * 0.4f, right) * _head.rotation;
    }

    void TickHair(float dt)
    {
        float w = 2f * Mathf.PI * hairHz;
        foreach (var h in _hair)
        {
            if (h.t == null || h.child == null) continue;
            Vector3 root = h.t.position;
            Vector3 animTip = h.child.position;   // 親を回した後の、アニメの通りの先
            float len = (animTip - root).magnitude;
            if (len < 1e-5f) continue;
            if (!h.init) { h.tip = animTip; h.vel = Vector3.zero; h.len = len; h.init = true; continue; }
            // 頭が動くと先は取り残される（inertia）。ばねでアニメの位置へ戻る
            Vector3 next = h.tip;
            {
                int n = Mathf.Clamp(Mathf.CeilToInt(dt / SubStep), 1, 64);
                float hs = dt / n;
                Vector3 vv = h.vel;
                for (int k = 0; k < n; k++)
                {
                    vv += (w * w * (animTip - next) - 2f * hairDamping * w * vv) * hs;
                    next += vv * hs;
                }
            }
            next = Vector3.Lerp(animTip, next, hairInertia);
            // 長さを保つ
            Vector3 dir = next - root;
            if (dir.sqrMagnitude < 1e-10f) dir = animTip - root;
            next = root + dir.normalized * len;
            // 曲がりすぎない
            float ang = Vector3.Angle(animTip - root, next - root);
            if (ang > hairMaxDegrees)
            {
                Vector3 dd = Vector3.Slerp(animTip - root, next - root, hairMaxDegrees / ang);
                next = root + dd.normalized * len;
            }
            h.vel = (next - h.tip) / dt * 0.98f;
            h.tip = next;
            h.t.rotation = Quaternion.FromToRotation(animTip - root, next - root) * h.t.rotation;
        }
    }
}
