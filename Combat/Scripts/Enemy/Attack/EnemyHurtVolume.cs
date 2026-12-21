using UnityEngine;

/// <summary>
/// プレイヤー武器トリガーが触れたときだけダメージを受ける受け身。
/// </summary>
[DisallowMultipleComponent]
public class EnemyHurtVolume : MonoBehaviour
{
    [SerializeField] Collider hurtCollider;

    public Collider HurtCollider => hurtCollider;

    void Awake() => EnsureConfigured();

    void OnValidate()
    {
        if (Application.isPlaying)
            return;
        EnsureConfigured();
    }

    public void EnsureConfigured()
    {
        if (hurtCollider == null)
            hurtCollider = GetComponent<Collider>();

        if (hurtCollider == null)
            return;

        hurtCollider.isTrigger = true;
    }

    public static bool IsWeaponDamageTarget(Collider col) =>
        TryGetFromCollider(col, out _, out _);

    public static bool TryGetFromCollider(Collider col, out EnemyHurtVolume volume, out Collider resolvedCollider)
    {
        volume = null;
        resolvedCollider = null;
        if (col == null || !col.enabled || !col.isTrigger)
            return false;

        volume = col.GetComponent<EnemyHurtVolume>();
        if (volume == null)
            volume = col.GetComponentInParent<EnemyHurtVolume>();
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
