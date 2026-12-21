using UnityEngine;

public class BodyPart : MonoBehaviour
{
    public string partName;
    public float damageMultiplier = 1.0f;

    private Health healthSystem;

    void Start()
    {
        healthSystem = GetComponentInParent<Health>();
    }

    public void OnHit(float damage) => OnHit(damage, default);

    public void OnHit(float damage, in DamageHitContext context)
    {
        float finalDamage = damage * damageMultiplier;

        if (healthSystem != null)
        {
            healthSystem.TakeDamage(finalDamage, context);
            Debug.Log($"<color=orange>[部位] {partName} に {damage}×{damageMultiplier} = {finalDamage} ダメージ</color>");
        }
    }
}