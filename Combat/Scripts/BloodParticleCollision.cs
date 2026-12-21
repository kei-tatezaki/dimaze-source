using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 血飛沫パーティクルが環境またはプレイヤー（返り血）に当たった位置へ血痕を残す。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public sealed class BloodParticleCollision : MonoBehaviour
{
    static readonly List<ParticleCollisionEvent> CollisionEvents = new List<ParticleCollisionEvent>(16);

    [SerializeField, Min(0.05f)] float scaleMultiplier = 1f;
    [SerializeField, Min(0.05f)] float decalScaleMultiplier = 1f;
    [SerializeField, Min(0.05f)] float minScale = 0.35f;
    [SerializeField, Min(0.05f)] float maxScale = 0.9f;
    [SerializeField] BloodSplatManager.DecalStyle decalStyle = BloodSplatManager.DecalStyle.Hit;
    [SerializeField] bool useCustomBloodColor;
    [SerializeField] Color customBloodColor = BloodVfxProfile.DefaultBloodColor;
    [SerializeField] LayerMask environmentLayers = ~0;
    [Tooltip("ON: Trigger コライダーは無視（床の Trigger だけ当てたい場合は OFF にする）。")]
    [SerializeField] bool ignoreTriggerColliders = true;

    public void Configure(
        float multiplier,
        float min,
        float max,
        float profileDecalScaleMultiplier = 1f,
        BloodSplatManager.DecalStyle style = BloodSplatManager.DecalStyle.Hit,
        BloodVfxProfile profile = default)
    {
        scaleMultiplier = Mathf.Max(0.05f, multiplier);
        decalScaleMultiplier = Mathf.Max(0.05f, profileDecalScaleMultiplier);
        minScale = Mathf.Max(0.05f, min);
        maxScale = Mathf.Max(minScale, max);
        decalStyle = style;
        useCustomBloodColor = profile.OverrideColor;
        customBloodColor = profile.BloodColor;
    }

    ParticleSystem cachedParticleSystem;

    void Awake()
    {
        cachedParticleSystem = GetComponent<ParticleSystem>();
    }

    void OnParticleCollision(GameObject other)
    {
        if (other == null || BloodSplatManager.Instance == null || !BloodSplatManager.Instance.CanPlaceDecals)
            return;

        Collider col = other.GetComponentOrNull<Collider>() ?? other.GetComponentInParent<Collider>();
        if (col == null)
            return;

        if (ignoreTriggerColliders && col.isTrigger)
            return;

        bool isPlayer = IsPlayerBody(col);
        if (!isPlayer && !ShouldPaintEnvironmentDecal(col))
            return;

        if (!isPlayer && ((1 << col.gameObject.layer) & environmentLayers.value) == 0)
            return;

        int count = ParticlePhysicsExtensions.GetCollisionEvents(cachedParticleSystem, other, CollisionEvents);
        for (int i = 0; i < count; i++)
        {
            ParticleCollisionEvent ev = CollisionEvents[i];
            Vector3 normal = ev.normal.sqrMagnitude > 1e-6f ? ev.normal.normalized : Vector3.up;
            float scale = Random.Range(minScale, maxScale) * scaleMultiplier * decalScaleMultiplier;
            Color? colorOverride = useCustomBloodColor ? customBloodColor : null;

            if (isPlayer && TryGetPlayerStainAnchor(col, out Transform anchor))
            {
                BloodSplatManager.Instance.AddPlayerStain(
                    anchor,
                    ev.intersection,
                    normal,
                    scale,
                    decalStyle,
                    colorOverride);
                continue;
            }

            BloodSplatManager.Instance.AddBlood(ev.intersection, normal, scale, decalStyle, colorOverride);
        }
    }

    static bool IsPlayerBody(Collider col)
    {
        if (col == null)
            return false;

        Transform root = col.transform.root;
        if (root.CompareTag("Player"))
            return true;

        Health health = col.GetComponentInParent<Health>();
        return health != null && health.CompareTag("Player");
    }

    static bool TryGetPlayerStainAnchor(Collider col, out Transform anchor)
    {
        anchor = null;
        if (col == null)
            return false;

        if (PlayerBloodStainController.TryGet(out PlayerBloodStainController controller))
        {
            anchor = controller.StainAnchor;
            return anchor != null;
        }

        Transform root = col.transform.root;
        if (root.CompareTag("Player"))
        {
            anchor = root;
            return true;
        }

        return false;
    }

    static bool ShouldPaintEnvironmentDecal(Collider col)
    {
        if (col == null)
            return false;

        Transform root = col.transform.root;
        if (root.CompareTag("Enemy"))
            return false;

        Health health = col.GetComponentInParent<Health>();
        if (health == null)
            return true;

        if (health.CompareTag("Player"))
            return false;

        if (health.GetComponent<EnemyCombatVitality>() != null)
            return false;

        if (health.GetComponentInParent<EnemyDeathHandler>() != null)
            return false;

        return true;
    }
}
