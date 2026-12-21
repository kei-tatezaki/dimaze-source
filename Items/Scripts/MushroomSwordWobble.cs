using UnityEngine;

/// <summary>
/// キノコソード：ヒット時に茎っぽく揺れる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MushroomSwordWobble : MonoBehaviour
{
    [SerializeField] Transform wobbleRoot;
    [SerializeField, Min(1f)] float hitWobbleAngle = 16f;
    [SerializeField, Min(0.05f)] float hitWobbleDuration = 0.38f;
    [SerializeField, Min(1f)] float wobbleFrequency = 24f;
    [SerializeField, Min(1f)] float settleSpeed = 10f;

    Quaternion _baseLocalRotation;
    float _wobbleTimer;
    bool _subscribed;

    void Awake()
    {
        if (wobbleRoot == null)
            wobbleRoot = transform;
        _baseLocalRotation = wobbleRoot.localRotation;
    }

    void OnEnable()
    {
        if (_subscribed)
            return;

        SimpleSwordAttack.GlobalSwordHit += OnSwordHit;
        _subscribed = true;
    }

    void OnDisable()
    {
        if (!_subscribed)
            return;

        SimpleSwordAttack.GlobalSwordHit -= OnSwordHit;
        _subscribed = false;
        ResetWobbleImmediate();
    }

    void OnSwordHit(Collider _)
    {
        if (!IsUnderPlayer())
            return;

        _wobbleTimer = hitWobbleDuration;
    }

    bool IsUnderPlayer()
    {
        Transform t = transform;
        while (t != null)
        {
            if (t.CompareTag("Player"))
                return true;
            t = t.parent;
        }

        return false;
    }

    void LateUpdate()
    {
        if (wobbleRoot == null)
            return;

        if (_wobbleTimer <= 0f)
        {
            wobbleRoot.localRotation = Quaternion.Slerp(
                wobbleRoot.localRotation,
                _baseLocalRotation,
                Time.deltaTime * settleSpeed);
            return;
        }

        _wobbleTimer -= Time.deltaTime;
        float strength = Mathf.Clamp01(_wobbleTimer / hitWobbleDuration);
        float wave = Mathf.Sin(Time.time * wobbleFrequency) * hitWobbleAngle * strength;
        wobbleRoot.localRotation = _baseLocalRotation * Quaternion.Euler(wave, 0f, wave * 0.4f);
    }

    void ResetWobbleImmediate()
    {
        _wobbleTimer = 0f;
        if (wobbleRoot != null)
            wobbleRoot.localRotation = _baseLocalRotation;
    }
}
