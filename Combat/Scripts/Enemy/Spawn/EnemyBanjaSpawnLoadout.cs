using UnityEngine;

/// <summary>
/// Banja Prefab Variant ごとの兵種設定。見た目はプレハブ直置き、ここでは戦闘パラメータと ItemData 同期のみ。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-48)]
public class EnemyBanjaSpawnLoadout : MonoBehaviour
{
    public enum Variant
    {
        Unarmed,
        Bow,
        Sword,
    }

    [SerializeField] Variant fixedVariant = Variant.Unarmed;
    [Tooltip("ON のときだけ従来どおり重み抽選（非推奨・デバッグ用）。")]
    [SerializeField] bool rollVariantOnAwake;
    [SerializeField] EnemySpawnLoadoutSettings loadout = new EnemySpawnLoadoutSettings();
    [Tooltip("ON かつ Profile 設定時はアセット側の設定を使う。")]
    [SerializeField] bool useSharedProfile;
    [SerializeField] EnemySpawnLoadoutProfile sharedProfile;
    [SerializeField] Animator attackAnimator;

    bool _loadoutResolved;
    Variant _resolvedVariant;

    EnemySpawnLoadoutSettings ActiveLoadout =>
        useSharedProfile && sharedProfile != null ? sharedProfile.settings : loadout;

    void Reset() => loadout = EnemySpawnLoadoutSettings.CreateGekikoujaBanjaDefaults();

    void Awake()
    {
        if (attackAnimator == null)
            attackAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        ResolveVariant();
        Apply(_resolvedVariant);
    }

    void ResolveVariant()
    {
        if (_loadoutResolved)
            return;

        _resolvedVariant = rollVariantOnAwake ? ActiveLoadout.ResolveVariant() : fixedVariant;
        _loadoutResolved = true;
    }

    public void Apply(Variant variant)
    {
        EnemySpawnLoadoutSettings config = ActiveLoadout;
        EnemyEquipmentSync equipment = GetComponent<EnemyEquipmentSync>();
        EnemyBowAttack bowAttack = GetComponent<EnemyBowAttack>();
        EnemyController controller = GetComponent<EnemyController>();
        EnemyNavMeshSimpleTwinDriver nav = GetComponent<EnemyNavMeshSimpleTwinDriver>();

        switch (variant)
        {
            case Variant.Bow:
                equipment?.SyncEquippedWeaponData(null);
                equipment?.HidePrefabAuthoredWeaponVisuals();
                if (bowAttack != null)
                    bowAttack.enabled = true;
                controller?.ConfigureBowRangedStrike(config.bowAttackRange, config.bowStopDistance);
                nav?.ConfigureBowEngagement(config.bowAttackRange, config.bowStopDistance);
                ApplyAttackPresentation(ResolveBowAttackClip(config), "bow");
                break;

            case Variant.Sword:
                equipment?.SyncEquippedWeaponData(config.swordWeapon);
                if (bowAttack != null)
                    bowAttack.enabled = false;
                controller?.ConfigureMeleeStrike(config.meleeAttackRange, config.meleeStopDistance);
                nav?.ConfigureMeleeEngagement(config.meleeAttackRange, config.meleeNavStopDistance);
                ApplyAttackPresentation(ResolveMeleeAttackClip(config), "attack");
                break;

            default:
                equipment?.SyncEquippedWeaponData(null);
                if (bowAttack != null)
                    bowAttack.enabled = false;
                controller?.ConfigureMeleeStrike(config.meleeAttackRange, config.meleeStopDistance);
                nav?.ConfigureMeleeEngagement(config.meleeAttackRange, config.meleeNavStopDistance);
                ApplyAttackPresentation(ResolveMeleeAttackClip(config), "attack");
                break;
        }

        equipment?.PreparePrefabAuthoredWeapons();
        EnemyWeaponLootUtility.ApplyEquippedWeaponDrop(gameObject);
    }

    void ApplyAttackPresentation(AnimationClip attackClip, string facingKeyword)
    {
        if (attackAnimator == null)
            attackAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        EnemyController controller = GetComponent<EnemyController>();
        controller?.ConfigureAttackFacingKeyword(facingKeyword);

        if (attackAnimator != null && attackClip != null)
            EnemyAnimatorAttackClipOverride.ApplyAttackClip(attackAnimator, attackClip);
    }

    static AnimationClip ResolveBowAttackClip(EnemySpawnLoadoutSettings config)
    {
        if (config.bowAttackClip != null)
            return config.bowAttackClip;
        if (config.bowWeapon != null && config.bowWeapon.attackClip1 != null)
            return config.bowWeapon.attackClip1;
        return null;
    }

    static AnimationClip ResolveMeleeAttackClip(EnemySpawnLoadoutSettings config)
    {
        if (config.meleeAttackClip != null)
            return config.meleeAttackClip;
        if (config.swordWeapon != null && config.swordWeapon.attackClip1 != null)
            return config.swordWeapon.attackClip1;
        return null;
    }
}
