using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の固体当たり（移動ブロック用）。ダメージ受け身は <see cref="EnemyHurtVolume"/> を別途手で置く。
/// </summary>
[DisallowMultipleComponent]
public class EnemySolidBody : MonoBehaviour
{
    static readonly List<EnemySolidBody> _activeBodies = new List<EnemySolidBody>();
    public static IReadOnlyList<EnemySolidBody> ActiveBodies => _activeBodies;

    void OnEnable()  => _activeBodies.Add(this);
    void OnDisable() => _activeBodies.Remove(this);
    [Tooltip("固体 Capsule。空なら同一オブジェクトの非 trigger Capsule を参照する。")]
    [SerializeField] CapsuleCollider bodyCollider;

    [Tooltip("Play 開始時、同一 GameObject のキネマティック Rigidbody を除去する。")]
    [SerializeField] bool removeKinematicRigidbodyOnHost = true;

    [Tooltip("プレイヤー押し返し計算に足す余白（m）。")]
    [SerializeField, Min(0f)] float blockingRadiusPadding = 0.08f;

    public CapsuleCollider BodyCollider => bodyCollider;

    public bool BlockingEnabled =>
        isActiveAndEnabled
        && bodyCollider != null
        && bodyCollider.enabled
        && !bodyCollider.isTrigger;

    public float BlockingRadius
    {
        get
        {
            if (bodyCollider == null)
                return 0.46f + blockingRadiusPadding;
            return ResolveWorldRadius(bodyCollider) + blockingRadiusPadding;
        }
    }

    void Awake() => EnsureConfigured();

    void OnValidate()
    {
        if (Application.isPlaying)
            return;
        ResolveBodyColliderReference();
    }

    public void EnsureConfigured()
    {
        ResolveBodyColliderReference();
        if (bodyCollider == null)
            return;

        bodyCollider.isTrigger = false;

        if (CombatBodyTypeLayers.IsDefined)
            bodyCollider.gameObject.layer = CombatBodyTypeLayers.Index;

        if (!removeKinematicRigidbodyOnHost || !Application.isPlaying)
            return;

        Rigidbody rb = bodyCollider.GetComponent<Rigidbody>();
        if (rb != null && rb.isKinematic)
            Destroy(rb);
    }

    void ResolveBodyColliderReference()
    {
        if (bodyCollider != null && !bodyCollider.isTrigger)
            return;

        CapsuleCollider local = GetComponent<CapsuleCollider>();
        if (local != null && !local.isTrigger)
        {
            bodyCollider = local;
            return;
        }

        CapsuleCollider[] caps = GetComponentsInChildren<CapsuleCollider>(true);
        for (int i = 0; i < caps.Length; i++)
        {
            CapsuleCollider cap = caps[i];
            if (cap == null || cap.isTrigger)
                continue;
            bodyCollider = cap;
            return;
        }
    }

    public static float ResolveWorldRadius(CapsuleCollider capsule)
    {
        if (capsule == null)
            return 0.46f;

        float scaleXZ = Mathf.Max(
            Mathf.Abs(capsule.transform.lossyScale.x),
            Mathf.Abs(capsule.transform.lossyScale.z));
        return Mathf.Max(0.05f, capsule.radius * scaleXZ);
    }

    public static bool IsBlockingCollider(Collider col)
    {
        if (col == null || !col.enabled || col.isTrigger)
            return false;

        EnemySolidBody body = col.GetComponent<EnemySolidBody>();
        return body != null && body.BlockingEnabled && body.BodyCollider == col;
    }
}
