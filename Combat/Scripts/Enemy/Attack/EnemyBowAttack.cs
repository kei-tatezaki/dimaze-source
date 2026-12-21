using UnityEngine;

/// <summary>
/// 敵の遠距離攻撃: Attack アニメ中に体前で球をチャージし、放弾タイミングで
/// <see cref="EnemyRangedProjectile"/> を飛ばす（孢キノコ／砲スライム系）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-70)]
public class EnemyBowAttack : MonoBehaviour
{
    [SerializeField] Animator animator;
    [SerializeField] int animatorLayer;
    [SerializeField] string attackStateTag = "Attack";
    [SerializeField] string attackClipKeyword = "bow";
    [SerializeField, Range(0f, 1f)] float releaseNormalizedTime = 0.52f;
    [Tooltip("チャージ球の出す位置（ローカル）。体の前方。")]
    [SerializeField] Vector3 chargeLocalOffset = new Vector3(0f, 0.55f, 0.85f);
    [SerializeField] GameObject projectileVisualPrefab;
    [SerializeField, Min(0.1f)] float projectileSpeed = 5.5f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 4f;
    [SerializeField, Min(0.05f)] float chargeStartScale = 0.12f;
    [SerializeField, Min(0.05f)] float chargeEndScale = 0.42f;
    [SerializeField] Color chargeColor = new Color(0.75f, 0.4f, 1f, 0.9f);
    [SerializeField] EnemyCombatVitality combatVitality;

    bool wasInAttack;
    bool releasedThisCycle;
    int lastAttackStateHash;
    GameObject chargeOrb;

    void Awake()
    {
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (combatVitality == null)
            combatVitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);
    }

    void OnDisable() => ClearChargeOrb();

    void Update()
    {
        if (!isActiveAndEnabled)
            return;

        if (animator == null || !animator.isActiveAndEnabled)
        {
            ClearChargeOrb();
            wasInAttack = false;
            releasedThisCycle = false;
            return;
        }

        if (!TryGetAttackNormalizedTime(out float normalizedTime, out int stateHash))
        {
            ClearChargeOrb();
            wasInAttack = false;
            releasedThisCycle = false;
            return;
        }

        if (!wasInAttack || stateHash != lastAttackStateHash)
        {
            wasInAttack = true;
            releasedThisCycle = false;
            lastAttackStateHash = stateHash;
            SpawnChargeOrb();
        }

        float chargeT = releaseNormalizedTime > 0.01f
            ? Mathf.Clamp01(normalizedTime / releaseNormalizedTime)
            : normalizedTime;
        float eased = chargeT * chargeT * (3f - 2f * chargeT);
        float pulse = 1f + 0.08f * Mathf.Sin(Time.time * 14f);
        UpdateChargeOrb(Mathf.Lerp(chargeStartScale, chargeEndScale, eased) * pulse, chargeT);

        if (releasedThisCycle || normalizedTime < releaseNormalizedTime)
            return;

        FireProjectile();
        releasedThisCycle = true;
        ClearChargeOrb();
    }

    bool TryGetAttackNormalizedTime(out float normalizedTime, out int stateHash)
    {
        normalizedTime = 0f;
        stateHash = 0;

        if (!EnemyAnimatorLocomotionEval.TryGetStableNormalizedForOverlap(
                animator,
                animatorLayer,
                attackStateTag,
                attackClipKeyword,
                playerAttackLikeSemantics: false,
                out normalizedTime))
        {
            return false;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        stateHash = state.fullPathHash;
        return true;
    }

    void SpawnChargeOrb()
    {
        ClearChargeOrb();

        Vector3 origin = ResolveFireOrigin();
        if (projectileVisualPrefab != null)
        {
            chargeOrb = Instantiate(projectileVisualPrefab, origin, Quaternion.identity, transform);
        }
        else
        {
            chargeOrb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            chargeOrb.name = "EnemyOrbCharge";
            chargeOrb.transform.SetParent(transform, true);
            chargeOrb.transform.position = origin;
            Collider col = chargeOrb.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
        }

        foreach (Collider col in chargeOrb.GetComponentsInChildren<Collider>(true))
            col.enabled = false;

        ApplyChargeOrbColor(0f);
        chargeOrb.transform.localScale = Vector3.one * chargeStartScale;
    }

    void UpdateChargeOrb(float scale, float chargeT)
    {
        if (chargeOrb == null)
            return;

        chargeOrb.transform.position = ResolveFireOrigin();
        chargeOrb.transform.localScale = Vector3.one * Mathf.Max(0.05f, scale);
        ApplyChargeOrbColor(chargeT);
    }

    void ApplyChargeOrbColor(float chargeT)
    {
        if (chargeOrb == null)
            return;

        Color c = chargeColor;
        c.a = Mathf.Lerp(0.45f, 0.95f, Mathf.Clamp01(chargeT));
        foreach (Renderer renderer in chargeOrb.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null)
                continue;

            Material mat = renderer.material;
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", c);
            if (mat.HasProperty("_EmissionColor"))
                mat.SetColor("_EmissionColor", c * Mathf.Lerp(0.6f, 2.2f, Mathf.Clamp01(chargeT)));
        }
    }

    void ClearChargeOrb()
    {
        if (chargeOrb == null)
            return;

        Destroy(chargeOrb);
        chargeOrb = null;
    }

    Vector3 ResolveFireOrigin() => transform.TransformPoint(chargeLocalOffset);

    void FireProjectile()
    {
        Transform target = ResolveAimTarget();
        Vector3 origin = ResolveFireOrigin();
        Vector3 aim = target != null
            ? target.position + Vector3.up * 0.35f - origin
            : transform.forward;
        aim.y = 0f;
        if (aim.sqrMagnitude < 1e-6f)
            aim = transform.forward;

        float damage = combatVitality != null ? combatVitality.Attack : 12f;
        var projectileObject = new GameObject("EnemyOrbProjectile");
        projectileObject.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(aim.normalized, Vector3.up));

        Transform lootParent = DungeonRunLootRoot.Resolve(transform);
        if (lootParent != null)
            projectileObject.transform.SetParent(lootParent, true);

        var projectile = projectileObject.AddComponent<EnemyRangedProjectile>();
        if (projectileVisualPrefab != null)
            projectile.ConfigureVisualPrefab(projectileVisualPrefab);
        projectile.Launch(transform, aim, damage, projectileSpeed, projectileLifetimeSeconds);
    }

    Transform ResolveAimTarget()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform : null;
    }
}
