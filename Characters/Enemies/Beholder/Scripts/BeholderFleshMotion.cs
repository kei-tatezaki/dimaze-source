using UnityEngine;

/// <summary>
/// 見張りの「肉」の動き。体（Tilt ノード）の伸び縮みと小さなずれを、ばねで揺らす。
///
/// - 呼吸でゆっくり膨らんで・しぼむ（警戒すると速くなる）
/// - 漕ぐたびに縦へ伸びて横が締まる（クラゲの推進）
/// - 出来事（気づき・発見・突進・被弾・溜め・発射）で弾んで、ぶるんと揺れ戻る
///
/// 機械は形が変わらない。<b>形が変わって揺れ戻ること</b>が、生き物に見える一番の理由。
/// 当たり判定は Tilt の外にあるので、ここで何をしても判定は変わらない（見た目だけ）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(60)]
public sealed class BeholderFleshMotion : MonoBehaviour
{
    [SerializeField] BeholderWatcherAI watcher;
    [Tooltip("伸び縮みさせるノード（Tilt）。体の中心が原点にあること。")]
    [SerializeField] Transform body;

    [Header("呼吸")]
    [SerializeField, Min(0.1f)] float idleBreathPeriod = 2.8f;
    [SerializeField, Min(0.1f)] float alertBreathPeriod = 1.5f;
    [SerializeField, Range(0f, 0.2f)] float breathAmplitude = 0.035f;

    [Header("漕ぎ")]
    [Tooltip("漕いだ瞬間に横が締まる量。")]
    [SerializeField, Range(0f, 0.4f)] float strokeSqueeze = 0.11f;
    [Tooltip("漕いだ瞬間に縦へ伸びる量。")]
    [SerializeField, Range(0f, 0.4f)] float strokeStretch = 0.09f;

    [Header("ばね")]
    [SerializeField, Min(1f)] float scaleStiffness = 190f;
    [Tooltip("低いほどぶるぶる揺れる。0.3 前後がゼリー。")]
    [SerializeField, Range(0.05f, 1.5f)] float scaleDamping = 0.3f;
    [SerializeField, Min(1f)] float offsetStiffness = 120f;
    [SerializeField, Range(0.05f, 1.5f)] float offsetDamping = 0.45f;

    [Header("出来事")]
    [SerializeField] float noticeSquash = 0.25f;
    [SerializeField] float discoverPop = 0.4f;
    [SerializeField] float windupSquash = 0.14f;
    [SerializeField] float windupPullBack = 0.45f;
    [SerializeField] float dartStretch = 0.32f;
    [SerializeField] float dartLandSquash = 0.18f;
    [SerializeField] float hurtJiggle = 0.22f;
    [SerializeField] float hurtShove = 0.35f;
    [Tooltip("眼光を溜めるあいだ、じわじわ膨らむ量。")]
    [SerializeField] float chargeSwell = 0.08f;
    [SerializeField, Min(0.1f)] float chargeSwellSeconds = 1.4f;
    [Tooltip("溜めの終わりの震え。")]
    [SerializeField] float chargeTremble = 0.014f;
    [SerializeField] float fireRecoil = 0.45f;
    [SerializeField] float fireSquash = 0.2f;

    Vector3 _baseLocalPos;
    bool _hasBase;
    Vector3 _scale = Vector3.one;
    Vector3 _scaleVel;
    Vector3 _offset;
    Vector3 _offsetVel;
    float _breathPhase;
    float _chargeStart = -1f;
    Vector3 _windupDirLocal;

    float ScaleKick => Mathf.Sqrt(scaleStiffness);
    float OffsetKick => Mathf.Sqrt(offsetStiffness);

    void Awake()
    {
        if (watcher == null) watcher = GetComponent<BeholderWatcherAI>();
        if (body != null)
        {
            _baseLocalPos = body.localPosition;
            _hasBase = true;
        }
        _breathPhase = Random.value * Mathf.PI * 2f;
    }

    void OnEnable() => Hook(true);

    void OnDisable()
    {
        Hook(false);
        if (body != null && _hasBase)
        {
            body.localScale = Vector3.one;
            body.localPosition = _baseLocalPos;
        }
    }

    void Hook(bool on)
    {
        if (watcher == null)
            return;

        watcher.NoticeStarted -= OnNotice;
        watcher.Discovered -= OnDiscovered;
        watcher.DartWindup -= OnWindup;
        watcher.DartLaunched -= OnDartLaunched;
        watcher.DartLanded -= OnDartLanded;
        watcher.Hurt -= OnHurt;
        watcher.AttackStarted -= OnAttackStarted;
        watcher.BoltFired -= OnBoltFired;
        if (!on)
            return;
        watcher.NoticeStarted += OnNotice;
        watcher.Discovered += OnDiscovered;
        watcher.DartWindup += OnWindup;
        watcher.DartLaunched += OnDartLaunched;
        watcher.DartLanded += OnDartLanded;
        watcher.Hurt += OnHurt;
        watcher.AttackStarted += OnAttackStarted;
        watcher.BoltFired += OnBoltFired;
    }

    void LateUpdate()
    {
        if (body == null || !_hasBase)
            return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        if (dt <= 0f)
            return;

        bool alert = watcher != null && watcher.Mode != BeholderWatcherAI.WatcherMode.Skim;

        // 呼吸: 吸うと全体が膨らむ（縦は少し控えめ）。
        _breathPhase += dt * Mathf.PI * 2f / (alert ? alertBreathPeriod : idleBreathPeriod);
        float b = Mathf.Sin(_breathPhase) * breathAmplitude;

        // 漕ぎ: 縦に伸びて横が締まる。
        float push = watcher != null ? watcher.StrokePush : 0f;
        Vector3 target = new Vector3(
            1f + b - push * strokeSqueeze,
            1f + b * 0.7f + push * strokeStretch,
            1f + b - push * strokeSqueeze);

        Vector3 targetOffset = Vector3.zero;

        // 突進の溜め: 押し潰れて、行く方向と逆へ引く。
        if (watcher != null && watcher.IsWindingUp)
        {
            target += new Vector3(windupSquash, -windupSquash, windupSquash);
            targetOffset = -_windupDirLocal * windupPullBack;
        }

        // 眼光の溜め: じわじわ膨らんで、最後は震える。
        if (_chargeStart >= 0f)
        {
            if (watcher != null && !watcher.IsCharging && Time.time - _chargeStart > 0.1f)
            {
                _chargeStart = -1f; // 中断された
            }
            else
            {
                float u = Mathf.Clamp01((Time.time - _chargeStart) / chargeSwellSeconds);
                target += Vector3.one * (chargeSwell * u * u);
                target += Random.insideUnitSphere * (chargeTremble * u * u);
            }
        }

        Spring(ref _scale, ref _scaleVel, target, scaleStiffness, scaleDamping, dt);
        Spring(ref _offset, ref _offsetVel, targetOffset, offsetStiffness, offsetDamping, dt);

        _scale.x = Mathf.Clamp(_scale.x, 0.55f, 1.6f);
        _scale.y = Mathf.Clamp(_scale.y, 0.55f, 1.6f);
        _scale.z = Mathf.Clamp(_scale.z, 0.55f, 1.6f);
        _offset = Vector3.ClampMagnitude(_offset, 1.2f);

        body.localScale = _scale;
        body.localPosition = _baseLocalPos + _offset;
    }

    static void Spring(ref Vector3 x, ref Vector3 v, Vector3 target, float k, float zeta, float dt)
    {
        float c = 2f * zeta * Mathf.Sqrt(k);
        v += (k * (target - x) - c * v) * dt;
        x += v * dt;
    }

    Vector3 ToLocal(Vector3 worldDir)
    {
        Vector3 d = transform.InverseTransformDirection(worldDir);
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    // ------------------------------------------------------------------

    void OnNotice()
    {
        // ぎゅっと縮こまる（気づいた）。
        _scaleVel += new Vector3(1f, -1.3f, 1f) * (noticeSquash * ScaleKick);
    }

    void OnDiscovered()
    {
        // 縦に弾ける（叫ぶ）。
        _scaleVel += new Vector3(-1f, 1.6f, -1f) * (discoverPop * ScaleKick);
        _offsetVel += Vector3.up * (0.25f * OffsetKick);
    }

    void OnWindup(Vector3 worldDir) => _windupDirLocal = ToLocal(worldDir);

    void OnDartLaunched(Vector3 worldDir)
    {
        // 行く向きに伸びる。軸は近い方（前後か左右）に寄せる。
        Vector3 d = ToLocal(worldDir);
        Vector3 s = new Vector3(-0.5f, -0.5f, -0.5f);
        if (Mathf.Abs(d.x) > Mathf.Abs(d.z)) s.x = 1f; else s.z = 1f;
        _scaleVel += s * (dartStretch * ScaleKick);
        _offsetVel += d * (0.3f * OffsetKick);
    }

    void OnDartLanded()
    {
        _scaleVel += new Vector3(1f, -1.2f, 1f) * (dartLandSquash * ScaleKick);
    }

    void OnHurt(Vector3 worldDir, float amount)
    {
        Vector3 d = ToLocal(worldDir);
        float r = Random.Range(0.8f, 1.2f);
        _offsetVel += d * (hurtShove * OffsetKick * r);
        _scaleVel += new Vector3(1.2f, -1.4f, 1.2f) * (hurtJiggle * ScaleKick * r);
    }

    void OnAttackStarted() => _chargeStart = Time.time;

    void OnBoltFired(Vector3 worldDir)
    {
        _chargeStart = -1f;
        Vector3 d = ToLocal(worldDir);
        _offsetVel += -d * (fireRecoil * OffsetKick);
        // 撃った軸に潰れて、横へはみ出す。
        _scaleVel += new Vector3(0.8f, 0.8f, -1.2f) * (fireSquash * ScaleKick);
    }
}
