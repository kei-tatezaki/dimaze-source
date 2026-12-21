using UnityEngine;

/// <summary>
/// プレイヤー中心の球形範囲に複数回ダメージ判定を出すスキル効果。
/// VFX 既定は Free Slash VFX の Multiple Impact。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_RadialSlash", menuName = "Combat/Skill Effects/Radial Slash (Multi-Hit)")]
public class PlayerSkillRadialSlashEffect : PlayerSkillEffect
{
#if UNITY_EDITOR
    const string DefaultImpactVfxPath = "Assets/Free Slash VFX/Prefabs/Multiple Impact.prefab";
#endif

    [Header("範囲")]
    [SerializeField, Min(0.5f)] float radiusMeters = 3f;
    [Tooltip("プレイヤー原点（足元）から判定中心までの高さ（m）。")]
    [SerializeField] float centerHeightOffset = 1f;

    [Header("多段ヒット")]
    [SerializeField, Min(1)] int hitCount = 4;
    [SerializeField, Min(0.02f)] float hitIntervalSeconds = 0.14f;
    [Tooltip("1 ヒットあたりのダメージ = スキル resolvedDamage × この倍率。")]
    [SerializeField, Range(0.05f, 2f)] float damagePerHitScale = 0.35f;

    [Header("VFX（Multiple Impact）")]
    [SerializeField] GameObject impactVfxPrefab;
    [SerializeField] Vector3 impactVfxLocalOffset = Vector3.zero;
    [SerializeField] Vector3 impactVfxLocalScale = new Vector3(1.4f, 1.4f, 1.4f);
    [SerializeField, Min(0.2f)] float impactVfxLifetimeSeconds = 1.6f;

    public float RadiusMeters => radiusMeters;
    public float CenterHeightOffset => centerHeightOffset;
    public int HitCount => hitCount;
    public float HitIntervalSeconds => hitIntervalSeconds;
    public float DamagePerHitScale => damagePerHitScale;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        if (context.casterTransform == null)
            return;

        PlayerSkillRadialSlashRunner runner =
            context.casterTransform.GetComponentOrNull<PlayerSkillRadialSlashRunner>()
            ?? context.casterTransform.gameObject.AddComponent<PlayerSkillRadialSlashRunner>();

        runner.Begin(this, in context);
    }

    public void SpawnImpactVfx(Transform caster, float height)
    {
        GameObject prefab = ResolveImpactVfxPrefab();
        if (prefab == null || caster == null)
            return;

        Vector3 pos = caster.position + Vector3.up * height + caster.rotation * impactVfxLocalOffset;
        FreeSlashVfxUtility.SpawnSlashEffect(
            prefab,
            pos,
            caster.rotation,
            impactVfxLocalScale,
            impactVfxLifetimeSeconds);
    }

    GameObject ResolveImpactVfxPrefab()
    {
        if (impactVfxPrefab != null)
            return impactVfxPrefab;

#if UNITY_EDITOR
        return UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultImpactVfxPath);
#else
        return null;
#endif
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (impactVfxPrefab == null)
            impactVfxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultImpactVfxPath);
    }
#endif
}

/// <summary>
/// 自分中心の範囲斬撃を複数回判定する実行コンポーネント。
/// <see cref="PlayerSkillRadialSlashEffect"/> から起動される。
/// </summary>
[DisallowMultipleComponent]
public class PlayerSkillRadialSlashRunner : MonoBehaviour
{
    Coroutine _activeRoutine;
    readonly Collider[] _overlapBuffer = new Collider[32];

    public void Begin(PlayerSkillRadialSlashEffect effect, in PlayerSkillEffectContext context)
    {
        if (effect == null || context.casterTransform == null)
            return;

        if (_activeRoutine != null)
        {
            StopCoroutine(_activeRoutine);
            _activeRoutine = null;
        }

        _activeRoutine = StartCoroutine(CoRadialSlash(effect, context));
    }

    System.Collections.IEnumerator CoRadialSlash(PlayerSkillRadialSlashEffect effect, PlayerSkillEffectContext context)
    {
        Transform caster = context.casterTransform;
        int hitCount = Mathf.Max(1, effect.HitCount);
        float interval = Mathf.Max(0.02f, effect.HitIntervalSeconds);
        float radius = Mathf.Max(0.25f, effect.RadiusMeters);
        float height = effect.CenterHeightOffset;
        float damagePerHit = Mathf.Max(0.05f, context.resolvedDamage * effect.DamagePerHitScale);

        effect.SpawnImpactVfx(caster, height);

        for (int wave = 0; wave < hitCount; wave++)
        {
            if (caster == null)
                yield break;

            ApplyWaveDamage(caster, radius, height, damagePerHit, context);

            if (wave < hitCount - 1)
                yield return new WaitForSeconds(interval);
        }

        _activeRoutine = null;
    }

    void ApplyWaveDamage(
        Transform caster,
        float radius,
        float height,
        float damagePerHit,
        in PlayerSkillEffectContext context)
    {
        Vector3 center = caster.position + Vector3.up * height;
        int count = Physics.OverlapSphereNonAlloc(
            center,
            radius,
            _overlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        var damagedHealthIds = new System.Collections.Generic.HashSet<int>();

        for (int i = 0; i < count; i++)
        {
            Collider col = _overlapBuffer[i];
            if (col == null || col.transform.root == caster.root)
                continue;

            Collider target = ResolveTargetForDedupe(col);
            if (target == null)
                continue;

            PotCrusherCore.PotBreakable pot = target.GetComponentInParent<PotCrusherCore.PotBreakable>();
            Health health = target.GetComponentInParent<Health>();
            int dedupeId = pot != null
                ? pot.GetInstanceID()
                : health != null
                    ? health.GetInstanceID()
                    : target.GetInstanceID();

            if (!damagedHealthIds.Add(dedupeId))
                continue;

            PlayerSkillCombatDamage.TryApplyToCollider(col, damagePerHit, caster);
        }
    }

    static Collider ResolveTargetForDedupe(Collider col)
    {
        if (col.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
            return col;

        if (EnemyHurtVolume.TryGetFromCollider(col, out _, out Collider hurtCol))
            return hurtCol;

        Health health = col.GetComponentInParent<Health>();
        if (health != null)
            return col;

        if (col.GetComponent<BodyPart>() != null || col.GetComponentInParent<BodyPart>() != null)
            return col;

        return null;
    }
}
