using UnityEngine;

/// <summary>
/// 武器の通常攻撃に属性を乗せる。設計: 属性鉱石_設計.md §4
///
/// <para>
/// <b>効くのは「プレイヤーに付いている属性 ∩ 持っている武器が対応している属性」だけ。</b>
/// 武器の <see cref="ItemData.elementAffinity"/> の既定は None なので、新しい武器を足して設定し忘れても
/// 何も起きないだけで済む。
/// </para>
///
/// <para>
/// 呼ぶのは <see cref="SimpleSwordAttack"/> の近接ヒットだけ。スキル・魔法・継続ダメージは
/// この経路を通らないので、属性は乗らない。
/// </para>
/// </summary>
public static class ElementWeaponEnchant
{
    public static ElementMask ResolveActiveMask(Transform attacker, ItemData weapon)
    {
        if (attacker == null || weapon == null || !weapon.IsWeapon)
            return ElementMask.None;

        PlayerElementBuffController buff = PlayerElementBuffController.FindOn(attacker);
        if (buff == null)
            return ElementMask.None;

        return buff.ActiveMask & weapon.elementAffinity;
    }

    /// <summary>
    /// 当てる前に呼ぶ。雷なら会心の印を付ける。倍率はここでは掛けない ――
    /// 会心はダウン中の一撃と同じもの（2026-10-12 統一）で、倍率は Health が 1 回だけ掛ける（ダウン中に雷でも 2 倍のまま）。
    /// </summary>
    public static float ModifyDamage(ElementMask mask, float damage, ref DamageHitContext context)
    {
        if (mask.Has(ElementKind.Thunder))
            context = context.WithCritical(true);
        return damage;
    }

    /// <summary>
    /// 当てた後に呼ぶ（ダメージが通ったときだけ）。炎・毒・氷は確率で相手に付ける。雷の会心演出もここで出す。
    /// 氷は「当てた後」でないといけない（FrostStatus が同じフレームの被弾を冷えの当たりとして扱うため）。
    /// </summary>
    public static void ApplyAfterHit(Health target, ElementMask mask, Transform attacker, Vector3 hitPoint)
    {
        if (target == null || mask == ElementMask.None)
            return;

        ElementCatalog cat = ElementCatalog.Instance;
        Transform source = attacker != null ? attacker.root : null;

        if (mask.Has(ElementKind.Thunder))
            ElementHitVfx.SpawnCritZap(hitPoint);

        if (target.IsDead)
            return;

        if (mask.Has(ElementKind.Fire))
        {
            // 当たるたびの火の噴き出しは、ヒットエフェクトの側（ElementHitVfx.DressWeaponHit）で出す
            ElementCatalog.Entry e = cat.Get(ElementKind.Fire);
            if (Random.value < e.igniteChance)
            {
                bool fresh = EnemyElementStatus.ApplyBurn(target, source, e.burnTickDamage, e.burnTickInterval, e.burnSeconds);
                if (fresh)
                    ElementHitVfx.SpawnIgnite(hitPoint);
            }
        }

        if (mask.Has(ElementKind.Poison))
        {
            ElementCatalog.Entry e = cat.Get(ElementKind.Poison);
            if (Random.value < e.poisonChance)
            {
                bool fresh = EnemyElementStatus.ApplyPoison(target, source, e.poisonMaxHpRatio, e.poisonTickInterval, e.poisonSeconds, e.poisonBossScale);
                if (fresh)
                    ElementHitVfx.SpawnPoisonSplash(hitPoint);
            }
        }

        if (mask.Has(ElementKind.Ice))
        {
            ElementCatalog.Entry e = cat.Get(ElementKind.Ice);
            FrostStatus frost = target.GetComponentInParent<FrostStatus>() ?? target.GetComponentInChildren<FrostStatus>();
            // 凍っている相手には冷えを足さない ―― 冷えの当たりは氷を割らないので、
            // 足すと「氷の剣で殴っても割れない」になる。割れる手応えのほうを残す。
            if (frost != null && !frost.IsFrozen && e.chillStacksPerHit > 0 && Random.value < e.iceChance)
            {
                if (FrostStatus.ApplyChill(frost.gameObject, e.chillStacksPerHit))
                    ElementHitVfx.SpawnFrostProc(hitPoint);
            }
        }
    }
}
