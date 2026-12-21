using UnityEngine;

/// <summary>
/// 属性鉱石まわり（鉱石を削る・武器に属性を乗せる）。設計: Docs/Design/属性鉱石_設計.md
/// </summary>
public partial class SimpleSwordAttack
{
    /// <summary>この攻撃に乗る属性。仲間のコピーには乗せない（プレイヤーのバフなので）。</summary>
    ElementMask ResolveWeaponElements() =>
        npcCompanionMode ? ElementMask.None : ElementWeaponEnchant.ResolveActiveMask(transform, _equippedWeaponData);

    /// <summary>
    /// 鉱石に当たった。1 振りで 1 回だけ。削り量は武器種で決まる（<see cref="OreHitRules"/>）。
    /// 仲間は鉱石を割らない ―― 割るとプレイヤーにバフが付くので、勝手に割られると困る。
    /// </summary>
    bool ApplyOreHitIfNeeded(IOreHittable ore, Collider other)
    {
        if (npcCompanionMode || ore == null || ore.IsBroken)
            return false;

        if (!hitTargetIdsThisSwing.Add(ore.GetInstanceID()))
            return false;

        int amount = OreHitRules.ResolveMelee(_equippedWeaponData, _usingBasePunchAttacks);
        // 武器のオプション「鉱石を一撃で壊す」（2026-10-12）。素手のときは効かない。
        if (!_usingBasePunchAttacks && PlayerWeaponAffixState.Current.BreaksOreInOneHit)
            amount = Mathf.Max(amount, ore.MaxDurability);
        Vector3 hitPoint = ResolveMeleeHitPoint(other);
        using (OreHitContext.Push(ResolveWeaponElements()))
            ore.ApplyOreHit(amount, hitPoint, transform.root);

        if (amount > 0)
        {
            GamepadHaptics.PulseMeleeHit(ore.IsBroken);
            GameplayHitStop.Play(ore.IsBroken ? 0.05f : 0.025f);
        }

        return true;
    }
}
