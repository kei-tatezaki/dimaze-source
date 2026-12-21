using UnityEngine;

/// <summary>パリィ窓中の敵攻撃コライダーとプレイヤー前方ボックスの交差判定。</summary>
public static class PlayerParryGeometry
{
    public static bool EnemyMeleeThreatOverlapsParryZone(
        PlayerParryZone zone,
        MeleeDamageHitbox hitbox)
    {
        if (zone == null || !zone.IsConfigured || hitbox == null)
            return false;
        if (hitbox.CurrentRole != MeleeDamageHitbox.Role.EnemyAttacksPlayer)
            return false;
        if (!hitbox.IsHitWindowActive)
            return false;

        Collider threat = hitbox.HitCollider;
        if (threat == null || !threat.enabled)
            return false;

        if (!zone.TryGetParryBoxBounds(out Bounds zoneBounds))
            return false;

        return PlayerAbsorbGeometry.BoxIntersectsColliderBounds(zoneBounds, threat);
    }

    public static bool ColliderThreatOverlapsParryZone(PlayerParryZone zone, Collider threat)
    {
        if (zone == null || !zone.IsConfigured || threat == null || !threat.enabled)
            return false;

        if (!zone.TryGetParryBoxBounds(out Bounds zoneBounds))
            return false;

        return PlayerAbsorbGeometry.BoxIntersectsColliderBounds(zoneBounds, threat);
    }
}
