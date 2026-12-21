using UnityEngine;

/// <summary>
/// 殴られた敵の「体」を、当たった方向へ一瞬よろけさせる（ばねで元に戻る）。
///
/// 既存のノックバックは重さ制限があり、1・2段目は基本動かない。重い敵や、動かさないことにした敵は
/// 当たっても無反応に見える。ここでは当たり判定やナビ位置は動かさず、見た目のモデルだけを
/// 小さく押して傾ける。足元・移動・攻撃判定には影響しない。
///
/// 毒などの継続ダメージ、スキル（ComboStageIndex &lt; 0）では反応しない（ティックのたびに揺れて騒がしくなるため）。
/// 時計は unscaled：ヒットストップ中でも反応が見えるように。
/// Health と同じ GameObject（敵ルート）に付ける。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(130)]
public sealed class EnemyHitRecoil : MonoBehaviour
{
    [Header("対象")]
    [Tooltip("動かす見た目のルート。空なら Animator か最初の Renderer の、ルート直下の子を自動で選ぶ。")]
    [SerializeField] Transform visualRoot;

    [Header("押し（m）")]
    [SerializeField, Min(0f)] float pushStage1 = 0.10f;
    [SerializeField, Min(0f)] float pushStage2 = 0.14f;
    [SerializeField, Min(0f)] float pushFinisher = 0.20f;

    [Header("傾き（度）")]
    [SerializeField, Min(0f)] float leanStage1 = 5f;
    [SerializeField, Min(0f)] float leanStage2 = 7f;
    [SerializeField, Min(0f)] float leanFinisher = 10f;

    [Header("ばね")]
    [SerializeField, Min(1f)] float stiffness = 260f;
    [SerializeField, Min(0f)] float damping = 20f;

    [Header("デバッグ")]
    [SerializeField] bool masterEnable = true;

    Health _health;
    Vector3 _offsetLocal;
    Vector3 _velocity;
    float _lean;
    float _leanVelocity;
    Vector3 _leanAxisLocal = Vector3.right;

    // 直前に自分が適用した値。アニメが上書きしたかどうかの判定に使う。
    Vector3 _lastAppliedPos;
    Quaternion _lastAppliedRot = Quaternion.identity;
    Vector3 _lastOffset;
    Quaternion _lastLeanRot = Quaternion.identity;
    bool _hasApplied;

    void Awake()
    {
        _health = GetComponent<Health>();
        if (_health == null)
            _health = GetComponentInParent<Health>();
        if (visualRoot == null)
            visualRoot = ResolveVisualRoot();
    }

    void OnEnable()
    {
        if (_health != null)
            _health.DamageApplied += OnDamageApplied;
    }

    void OnDisable()
    {
        if (_health != null)
            _health.DamageApplied -= OnDamageApplied;
        RestoreVisual();
    }

    Transform ResolveVisualRoot()
    {
        Transform candidate = null;
        Animator anim = GetComponentInChildren<Animator>(true);
        if (anim != null && anim.transform != transform)
            candidate = anim.transform;
        if (candidate == null)
        {
            Renderer r = GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (r == null)
                r = GetComponentInChildren<MeshRenderer>(true);
            if (r != null)
                candidate = r.transform;
        }
        if (candidate == null)
            return null;

        // ルート直下の子まで遡る（ルート自体は動かさない）
        while (candidate.parent != null && candidate.parent != transform)
            candidate = candidate.parent;
        return candidate == transform ? null : candidate;
    }

    void OnDamageApplied(float actualDamage, DamageHitContext context)
    {
        if (!masterEnable || visualRoot == null || actualDamage <= 0f)
            return;
        if (context.IsDamageOverTime || context.ComboStageIndex < 0)
            return;
        if (_health != null && _health.IsDead)
            return;

        int stage = context.ComboStageIndex;
        float push = stage >= 2 ? pushFinisher : stage == 1 ? pushStage2 : pushStage1;
        float lean = stage >= 2 ? leanFinisher : stage == 1 ? leanStage2 : leanStage1;

        Vector3 away = -transform.forward;
        Transform src = context.DamageSource != null ? context.DamageSource
            : (_health != null ? _health.LastDamageSource : null);
        if (src != null)
        {
            Vector3 d = transform.position - src.position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.0001f)
                away = d.normalized;
        }

        Transform parent = visualRoot.parent;
        Vector3 awayLocal = parent != null ? parent.InverseTransformDirection(away) : away;
        Vector3 axisWorld = Vector3.Cross(Vector3.up, away);
        Vector3 axisLocal = parent != null ? parent.InverseTransformDirection(axisWorld) : axisWorld;
        if (axisLocal.sqrMagnitude > 0.0001f)
            _leanAxisLocal = axisLocal.normalized;

        float w = Mathf.Sqrt(stiffness);
        _velocity += awayLocal * (push * w * 3.2f);
        _leanVelocity += lean * w * 3.2f;
    }

    void LateUpdate()
    {
        if (visualRoot == null)
            return;

        float dt = GameplayWorldPause.DeltaTime;
        if (dt <= 0f)
            return;
        dt = Mathf.Min(dt, 0.033f);

        bool active = _offsetLocal.sqrMagnitude > 1e-8f || _velocity.sqrMagnitude > 1e-8f
            || Mathf.Abs(_lean) > 0.01f || Mathf.Abs(_leanVelocity) > 0.01f;

        // 自分が前フレームに足した分を外した「アニメ上の素の姿勢」を求める。
        Vector3 basePos = visualRoot.localPosition;
        Quaternion baseRot = visualRoot.localRotation;
        if (_hasApplied)
        {
            if ((basePos - _lastAppliedPos).sqrMagnitude < 1e-8f)
                basePos -= _lastOffset;
            if (Quaternion.Angle(baseRot, _lastAppliedRot) < 0.01f)
                baseRot = Quaternion.Inverse(_lastLeanRot) * baseRot;
        }

        if (!active)
        {
            if (_hasApplied)
            {
                visualRoot.localPosition = basePos;
                visualRoot.localRotation = baseRot;
            }
            _hasApplied = false;
            return;
        }

        _velocity += (-stiffness * _offsetLocal - damping * _velocity) * dt;
        _offsetLocal += _velocity * dt;
        _leanVelocity += (-stiffness * _lean - damping * _leanVelocity) * dt;
        _lean += _leanVelocity * dt;

        Quaternion leanRot = Quaternion.AngleAxis(_lean, _leanAxisLocal);
        visualRoot.localPosition = basePos + _offsetLocal;
        visualRoot.localRotation = leanRot * baseRot;

        _lastOffset = _offsetLocal;
        _lastLeanRot = leanRot;
        _lastAppliedPos = visualRoot.localPosition;
        _lastAppliedRot = visualRoot.localRotation;
        _hasApplied = true;
    }

    void RestoreVisual()
    {
        if (visualRoot == null || !_hasApplied)
            return;
        if ((visualRoot.localPosition - _lastAppliedPos).sqrMagnitude < 1e-8f)
            visualRoot.localPosition -= _lastOffset;
        if (Quaternion.Angle(visualRoot.localRotation, _lastAppliedRot) < 0.01f)
            visualRoot.localRotation = Quaternion.Inverse(_lastLeanRot) * visualRoot.localRotation;
        _offsetLocal = Vector3.zero;
        _velocity = Vector3.zero;
        _lean = 0f;
        _leanVelocity = 0f;
        _hasApplied = false;
    }
}
