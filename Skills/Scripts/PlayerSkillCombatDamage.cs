using UnityEngine;

/// <summary>プレイヤースキルから敵へダメージを与える共通処理。</summary>
public static class PlayerSkillCombatDamage
{
    /// <summary>
    /// プレイヤーが撃つ技の与ダメージに、剣と同じ「その場の倍率」を乗せる。
    ///
    /// 技の威力そのものは撃ち手の Attack を見ない（奪った技はプレイヤーの物ではない）が、
    /// 流れ（コンボ）の伸びは「今の場面に掛かっている倍率」なので、技にも同じだけ乗る。
    /// 乗せないと「流れを繋いでから技を撃つ」が損になる。
    ///
    /// 層の修飾（ディムグリフ「攻撃 2倍」）はここには無い。出口が多すぎて取りこぼすので、
    /// <see cref="Health.TakeDamage"/> が「プレイヤーが与えた一撃」に一括で掛けている。
    ///
    /// 仲間（NpcCompanionSkillDriver）はここを通さない ―― プレイヤーの流れは仲間の技には乗らない。
    /// </summary>
    public static float ApplyPlayerOutgoingMultipliers(float damage)
    {
        // 0 の技（盾・バフ）は 0 のまま。ここで持ち上げない。
        if (damage <= 0f)
            return damage;

        // 層の修飾（「攻撃 2倍」）はここでは掛けない。Health.TakeDamage が一括で掛ける。
        return damage * ComboFlowState.DamageMultiplier;
    }

    public static bool TryApplyToCollider(
        Collider other,
        float damage,
        Transform damageSource,
        int comboStageIndex = -1,
        bool asSkillDamage = true)
    {
        if (other == null || damage <= 0f || damageSource == null)
            return false;

        Collider target = ResolvePlayerWeaponDamageCollider(other);
        if (target == null)
            return false;

        if (target.transform.root == damageSource.root)
            return false;

        PotCrusherCore.PotBreakable pot = target.GetComponentInParent<PotCrusherCore.PotBreakable>();
        if (pot != null)
        {
            Vector3 hitPoint = DamageHitContext.ResolveHitPoint(target, damageSource);
            Vector3 impactDirection = hitPoint - damageSource.position;
            if (impactDirection.sqrMagnitude < 0.0001f)
                impactDirection = damageSource.forward;
            pot.ApplyDamage(damage, hitPoint, impactDirection.normalized, 1f);
            return true;
        }

        var hitContext = DamageHitContext.AtPoint(
            DamageHitContext.ResolveHitPoint(target, damageSource),
            comboStageIndex,
            damageSource);
        // 落下攻撃など「技ではない」当たりは asSkillDamage=false（ゴロツキの殻を割らない・2026-11-09）
        if (asSkillDamage)
            hitContext = hitContext.AsSkillDamage();

        BodyPart bodyPart = target.GetComponentInParent<BodyPart>();
        if (bodyPart != null)
        {
            // 部位は自分で HP を減らす（弱点倍率など）。反応だけ共通の入口で出す。
            bodyPart.OnHit(damage, in hitContext);
            Health linkedHealth = bodyPart.GetComponentInParent<Health>();
            if (linkedHealth != null)
                CombatHit.ApplyFeedback(linkedHealth, in hitContext, HitFeedback.SkillFull);
            else
                PlayerCombatEngagementTracker.NotifyPlayerHitEnemy();
            return true;
        }

        Health health = target.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return false;

        // 実際に効いたときだけ、のけぞり・ノックバック・血・交戦の記録を出す（CombatHit）。
        CombatHit.Apply(health, damage, in hitContext, HitFeedback.SkillFull);
        return true;
    }

    static Collider ResolvePlayerWeaponDamageCollider(Collider other)
    {
        if (other == null)
            return null;

        if (other.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
            return other;

        if (EnemyHurtVolume.TryGetFromCollider(other, out _, out Collider hurtCol))
            return hurtCol;

        if (EnemySolidBody.IsBlockingCollider(other))
        {
            EnemyHurtVolume hurtOnBody = other.GetComponentInParent<EnemyHurtVolume>();
            if (hurtOnBody != null
                && hurtOnBody.HurtCollider != null
                && EnemyHurtVolume.TryGetFromCollider(hurtOnBody.HurtCollider, out _, out Collider resolved))
                return resolved;

            return null;
        }

        if (EnemySwordDamageExclusionVolume.ShouldIgnoreColliderForPlayerWeaponDamage(other))
            return null;

        if (other.GetComponent<BodyPart>() != null || other.GetComponentInParent<BodyPart>() != null)
            return other;

        return null;
    }
}
