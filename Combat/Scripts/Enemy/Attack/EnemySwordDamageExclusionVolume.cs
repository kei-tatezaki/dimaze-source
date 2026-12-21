using UnityEngine;

/// <summary>
/// プレイヤー剣の <see cref="SimpleSwordAttack"/> や <see cref="MeleeDamageHitbox"/>（Player→Enemy）が、
/// このオブジェクト（または親）に付いたトリガーに触れてもダメージ判定を行わないためのマーカー。
/// 警戒・攻撃補助など体の当たり用 <see cref="BodyPart"/> とは別の大きなトリガーに付ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemySwordDamageExclusionVolume : MonoBehaviour
{
    /// <summary>
    /// <see cref="SimpleSwordAttack"/> / プレイヤー近接ヒットボックス共通の除外判定。
    /// </summary>
    public static bool ShouldIgnoreColliderForPlayerWeaponDamage(Collider other)
    {
        if (other == null)
            return true;
        if (other.GetComponent<EnemyCombatRangeTriggerRelay>() != null)
            return true;
        if (other.GetComponent<MeleeDamageHitbox>() != null)
            return true;
        if (EnemySolidBody.IsBlockingCollider(other))
            return true;
        if (other.GetComponentInParent<EnemySwordDamageExclusionVolume>(true) != null)
            return true;

        EnemyAlertOrbitMovement alert = other.GetComponentInParent<EnemyAlertOrbitMovement>(true);
        return alert != null && alert.IsAlertZoneVolumeCollider(other);
    }
}
