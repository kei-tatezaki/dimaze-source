using UnityEngine;

/// <summary>
/// 動いている間だけ、手と頭のあたりに妖気の尾を引かせる。
///
/// 「残像」をスキンメッシュの焼き付けで作ると、Banja は約19,000頂点あるため
/// スナップショット1枚ごとに毎回それだけの頂点を CPU で回すことになる。
/// 雑魚として複数体が同時に出る前提だと重すぎるので、
/// ここでは主要ボーンに付けた <see cref="TrailRenderer"/> のリボンで代用している。
/// 見え方の役割（動くと格上に見える）は同じで、コストは桁で違う。
///
/// 速度はルートの位置差分から測る。NavMeshAgent が切られる場面（ダウン中・ノックバック中）でも
/// 素直に追随させたいので、agent.velocity ではなく実移動量を見ている。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(131)]
public sealed class EnemySpiritTrail : MonoBehaviour
{
    [Header("尾")]
    [Tooltip("手や頭のボーンに付けた TrailRenderer。ビルダーが自動で割り当てる。")]
    [SerializeField] TrailRenderer[] trails;

    [SerializeField, ColorUsage(false, true)] Color trailColor = new(0.906f, 0f, 0.659f, 1f);

    [Header("出る条件（水平速度・m/s）")]
    [Tooltip("これ以下では消える。歩き出しでチラつかない程度に。")]
    [SerializeField, Min(0f)] float minSpeed = 1.0f;

    [Tooltip("ここで最大の濃さになる。突進の速度に合わせる。")]
    [SerializeField, Min(0.1f)] float fullSpeed = 3.4f;

    [Header("見た目")]
    [SerializeField, Min(0f)] float widthAtFull = 0.055f;
    [SerializeField, Range(0f, 1f)] float alphaAtFull = 0.75f;
    [Tooltip("濃さが追いつく速さ。大きいほどキビキビ切り替わる。")]
    [SerializeField, Min(0.5f)] float blendSpeed = 6f;

    [Tooltip("進化段階の強さ。EnemySpiritAura と揃える。")]
    [SerializeField, Range(0f, 3f)] float tierScale = 1f;

    Health _health;
    Vector3 _lastPosition;
    float _weight;
    bool _shutDown;

    void Awake()
    {
        _health = GetComponent<Health>();
        if (_health == null)
            _health = GetComponentInParent<Health>();

        _lastPosition = transform.position;
    }

    void OnEnable()
    {
        _shutDown = false;
        _weight = 0f;
        _lastPosition = transform.position;
        ApplyWeight(0f);
    }

    void OnDisable()
    {
        ApplyWeight(0f);
    }

    void LateUpdate()
    {
        if (_shutDown || trails == null || trails.Length == 0)
            return;

        if (_health != null && _health.IsDead)
        {
            ApplyWeight(0f);
            _shutDown = true;
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        Vector3 current = transform.position;
        Vector3 delta = current - _lastPosition;
        delta.y = 0f;
        _lastPosition = current;

        float speed = delta.magnitude / dt;
        float target = Mathf.InverseLerp(minSpeed, fullSpeed, speed);

        _weight = Mathf.MoveTowards(_weight, target, dt * blendSpeed);
        ApplyWeight(_weight);
    }

    void ApplyWeight(float weight01)
    {
        if (trails == null)
            return;

        float scaled = Mathf.Clamp01(weight01) * Mathf.Clamp01(tierScale);
        bool emitting = scaled > 0.02f;

        Color head = trailColor;
        head.a = alphaAtFull * scaled;
        Color tail = trailColor;
        tail.a = 0f;

        for (int i = 0; i < trails.Length; i++)
        {
            TrailRenderer trail = trails[i];
            if (trail == null)
                continue;

            trail.emitting = emitting;
            trail.widthMultiplier = widthAtFull * scaled;
            trail.startColor = head;
            trail.endColor = tail;
        }
    }
}
