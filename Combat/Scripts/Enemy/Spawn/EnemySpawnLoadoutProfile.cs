using UnityEngine;

/// <summary>敵スポーン時の兵種。Random は重み抽選。</summary>
public enum EnemySpawnVariantMode
{
    Random,
    Unarmed,
    Bow,
    Sword,
}

/// <summary>手ボーンへの装備向き・スケール（キャラリグごとの差分）。</summary>
[System.Serializable]
public struct EnemyWeaponAttachSettings
{
    [Tooltip("装備親にする手ボーン名。空なら WeaponPosition を検索。")]
    public string handBoneName;

    [Tooltip("ItemData.weaponPointLocalEuler の後に掛ける補正（度）。")]
    public Vector3 weaponPointEulerOffset;

    [Tooltip("非ゼロなら ItemData の weaponPointLocalEuler をこの値で置き換える。")]
    public Vector3 weaponPointEulerOverride;

    [Tooltip("0 なら ItemData の手元スケールを使用。")]
    public float handAttachWorldScale;

    [Tooltip("親ボーンの非一様スケールで武器が潰れないよう均一スケールで付ける。")]
    public bool useUniformHandAttachScale;

    public Vector3? ResolveEulerOverrideOrNull() =>
        weaponPointEulerOverride == Vector3.zero ? null : weaponPointEulerOverride;

    public Vector3? ResolveHandScaleOverride()
    {
        if (handAttachWorldScale <= 0f)
            return null;
        return Vector3.one * handAttachWorldScale;
    }
}

/// <summary>
/// Banja 等の兵種抽選・武器・戦闘・装備向き。Inspector で直接編集可能。
/// テスト時は <see cref="variantMode"/> を Bow にするだけで弓兵100%。
/// </summary>
[System.Serializable]
public class EnemySpawnLoadoutSettings
{
    [Header("兵種")]
    [Tooltip("Random=重み抽選。Bow 等を選ぶと常にその兵種（テスト用）。")]
    public EnemySpawnVariantMode variantMode = EnemySpawnVariantMode.Random;
    [Min(0f)] public float unarmedWeight = 1f;
    [Min(0f)] public float bowWeight = 1f;
    [Min(0f)] public float swordWeight = 1f;

    [Header("武器データ")]
    public ItemData bowWeapon;
    public ItemData swordWeapon;
    public AnimationClip bowAttackClip;
    public AnimationClip meleeAttackClip;

    [Header("弓戦闘")]
    [Min(0.5f)] public float bowAttackRange = 14f;
    [Min(0.1f)] public float bowStopDistance = 12.5f;
    public EnemyWeaponAttachSettings bowAttach;

    [Header("近接戦闘（素手・剣）")]
    [Min(0.5f)] public float meleeAttackRange = 1.75f;
    [Min(0.1f)] public float meleeStopDistance = 1.7f;
    [Min(0.05f)] public float meleeNavStopDistance = 1.25f;
    public EnemyWeaponAttachSettings meleeAttach;

    public static EnemySpawnLoadoutSettings CreateGekikoujaBanjaDefaults()
    {
        return new EnemySpawnLoadoutSettings
        {
            bowAttach = new EnemyWeaponAttachSettings
            {
                handBoneName = "hand.L",
                handAttachWorldScale = 1.6f,
                useUniformHandAttachScale = true,
            },
            meleeAttach = new EnemyWeaponAttachSettings
            {
                handBoneName = "hand.R",
            },
        };
    }

    public EnemyBanjaSpawnLoadout.Variant ResolveVariant()
    {
        switch (variantMode)
        {
            case EnemySpawnVariantMode.Unarmed:
                return EnemyBanjaSpawnLoadout.Variant.Unarmed;
            case EnemySpawnVariantMode.Bow:
                return EnemyBanjaSpawnLoadout.Variant.Bow;
            case EnemySpawnVariantMode.Sword:
                return EnemyBanjaSpawnLoadout.Variant.Sword;
        }

        float total = unarmedWeight + bowWeight + swordWeight;
        if (total <= 0f)
            return EnemyBanjaSpawnLoadout.Variant.Unarmed;

        float roll = Random.value * total;
        if (roll < unarmedWeight)
            return EnemyBanjaSpawnLoadout.Variant.Unarmed;
        roll -= unarmedWeight;
        if (roll < bowWeight)
            return EnemyBanjaSpawnLoadout.Variant.Bow;
        return EnemyBanjaSpawnLoadout.Variant.Sword;
    }
}

/// <summary>
/// 複数敵で共有する <see cref="EnemySpawnLoadoutSettings"/> アセット（任意）。
/// Banja 兵種別 Prefab Variant は <see cref="EnemyBanjaVariantSet"/> で抽選する。
/// 各 Variant の <see cref="EnemyBanjaSpawnLoadout.fixedVariant"/> を固定すること。
/// </summary>
[CreateAssetMenu(fileName = "EnemySpawnLoadout_", menuName = "Combat/Enemy Spawn Loadout Profile")]
public class EnemySpawnLoadoutProfile : ScriptableObject
{
    public EnemySpawnLoadoutSettings settings = new EnemySpawnLoadoutSettings();

    void Reset() => settings = EnemySpawnLoadoutSettings.CreateGekikoujaBanjaDefaults();
}
