using UnityEngine;

/// <summary>パリィ成功時の敵ひるみ・攻撃中断。</summary>
public static class PlayerParryResolver
{
    public static bool TryResolveFromDamageContext(in PlayerDamageHitContext ctx)
    {
        if (!PlayerParryState.IsParryWindowActive())
            return false;

        // 地面円などの範囲攻撃はパリィ対象外（予兆で避ける）。
        if (ctx.Channel == PlayerDamageChannel.AreaEffect)
            return false;

        if (!PlayerParryZone.TryResolveFromHealth(ctx.Target, out PlayerParryZone zone))
            return false;

        if (!IsThreatOverlappingParryZone(zone, in ctx))
            return false;

        CompleteParry(ctx.DealerRoot, ctx.Source as MeleeDamageHitbox);
        return true;
    }

    public static void ScanActiveMeleeThreats(PlayerParryZone zone)
    {
        if (zone == null || !zone.IsConfigured || !PlayerParryState.IsParryWindowActive())
            return;

        var threats = new System.Collections.Generic.List<MeleeDamageHitbox>(8);
        MeleeDamageHitbox.CopyActiveEnemyPlayerThreats(threats);
        for (int i = 0; i < threats.Count; i++)
        {
            MeleeDamageHitbox hitbox = threats[i];
            if (!PlayerParryGeometry.EnemyMeleeThreatOverlapsParryZone(zone, hitbox))
                continue;

            Transform dealer = hitbox != null
                ? (hitbox.transform.root != null ? hitbox.transform.root : hitbox.transform)
                : null;
            CompleteParry(dealer, hitbox);
            return;
        }
    }

    static bool IsThreatOverlappingParryZone(PlayerParryZone zone, in PlayerDamageHitContext ctx)
    {
        if (ctx.Channel == PlayerDamageChannel.MeleeHitbox
            && ctx.Source is MeleeDamageHitbox melee)
            return PlayerParryGeometry.EnemyMeleeThreatOverlapsParryZone(zone, melee);

        Collider threat = ctx.ThreatCollider;
        if (threat == null && ctx.Source is Component sourceComponent)
            threat = sourceComponent.GetComponent<Collider>();

        return threat != null && PlayerParryGeometry.ColliderThreatOverlapsParryZone(zone, threat);
    }

    public static void CompleteParry(Transform dealerRoot, MeleeDamageHitbox sourceHitbox)
    {
        if (!PlayerParryState.TryBeginParryResolve())
            return;

        if (sourceHitbox != null)
            sourceHitbox.EndMeleeHitWindow();

        if (dealerRoot != null)
        {
            EnemyDownStateController down = dealerRoot.GetComponentOrNull<EnemyDownStateController>()
                ?? dealerRoot.GetComponentInChildren<EnemyDownStateController>(true);
            if (down != null && down.CanPlayDownAnimation)
            {
                down.BeginDown();
            }
            else
            {
                EnemyCombatVitality vitality = dealerRoot.GetComponentOrNull<EnemyCombatVitality>()
                    ?? dealerRoot.GetComponentInChildren<EnemyCombatVitality>(true);
                if (vitality != null)
                    vitality.TryBeginFromParryStagger();
            }
        }

        PlayerParryState.NotifyParrySuccess();
    }
}
