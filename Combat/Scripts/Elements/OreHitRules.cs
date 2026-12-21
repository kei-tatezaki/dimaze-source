/// <summary>
/// 鉱石をどれだけ削れるか（耐久 6）。ダメージ量ではなく<b>攻撃手段</b>で決める ――
/// 攻撃力が伸びても叩く回数は変わらない。設計: 属性鉱石_設計.md §2
///
/// | 攻撃手段 | 削り量 |
/// | 剣・斧 | 2 |
/// | 素手・ナックル | 1 |
/// | 杖・弓・その他 | 0（壊れない） |
/// | アイススピア | 1（弾側の oreDamage） |
///
/// 武器ごとに変えたいときは <see cref="ItemData.oreDamage"/> に 0 以上を入れる（-1 で既定表）。
/// </summary>
public static class OreHitRules
{
    public const int SwordDamage = 2;
    public const int FistDamage = 1;

    public static int ResolveMelee(ItemData weapon, bool bareHanded)
    {
        if (bareHanded || weapon == null || !weapon.IsWeapon)
            return FistDamage;

        if (weapon.oreDamage >= 0)
            return weapon.oreDamage;

        return ResolveByKind(weapon.weaponKind);
    }

    public static int ResolveByKind(WeaponKind kind)
    {
        switch (kind)
        {
            case WeaponKind.Sword:
            case WeaponKind.Axe:
                return SwordDamage;
            case WeaponKind.Knuckle:
                return FistDamage;
            default:
                // 杖・弓・未設定。新しい武器種を足したとき、ここに来て「壊れない」で済む。
                return 0;
        }
    }
}
