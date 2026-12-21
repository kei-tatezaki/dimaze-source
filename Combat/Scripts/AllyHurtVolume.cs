using UnityEngine;

/// <summary>
/// 仲間 NPC の武器ダメージ受け身（<see cref="EnemyHurtVolume"/> の味方側）。
/// </summary>
[DisallowMultipleComponent]
public class AllyHurtVolume : MonoBehaviour
{
    [SerializeField] Collider hurtCollider;

    public Collider HurtCollider => hurtCollider;

    void Awake() => EnsureConfigured();

    void OnValidate()
    {
        if (Application.isPlaying)
            return;

        ConfigureCollider();
        ApplyRigidbodySettings(GetComponent<Rigidbody>());
    }

    public void EnsureConfigured()
    {
        ConfigureCollider();
        EnsureTriggerRigidbody();
    }

    void ConfigureCollider()
    {
        if (hurtCollider == null)
            hurtCollider = GetComponent<Collider>();

        if (hurtCollider == null)
            return;

        hurtCollider.isTrigger = true;
    }

    /// <summary>
    /// 親の移動用 Rigidbody が detectCollisions=false でも、敵ヒットボックスの trigger 判定を受けられるようにする。
    /// </summary>
    void EnsureTriggerRigidbody()
    {
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            if (!Application.isPlaying)
                return;

            rb = gameObject.AddComponent<Rigidbody>();
        }

        ApplyRigidbodySettings(rb);
    }

    static void ApplyRigidbodySettings(Rigidbody rb)
    {
        if (rb == null)
            return;

        rb.isKinematic = true;
        rb.useGravity = false;
        rb.detectCollisions = true;
    }

    public static bool IsDamageTarget(Collider col) =>
        TryGetFromCollider(col, out _, out _);

    public static bool TryGetFromCollider(Collider col, out AllyHurtVolume volume, out Collider resolvedCollider)
    {
        volume = null;
        resolvedCollider = null;
        if (col == null || !col.enabled || !col.isTrigger)
            return false;

        volume = col.GetComponent<AllyHurtVolume>();
        if (volume == null)
            volume = col.GetComponentInParent<AllyHurtVolume>();
        if (volume == null || !volume.isActiveAndEnabled)
            return false;

        if (volume.HurtCollider == null)
            volume.EnsureConfigured();

        Collider registered = volume.HurtCollider;
        if (registered != null && registered != col)
            return false;

        resolvedCollider = col;
        return true;
    }
}
