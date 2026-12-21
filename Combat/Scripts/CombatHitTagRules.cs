using UnityEngine;

/// <summary>
/// プレイヤー攻撃の当たり可否（タグ）。親階層は見ず、当たったコライダーの GameObject のみ判定する。
/// </summary>
public static class CombatHitTagRules
{
    public const string EnemyTagName = "Enemy";

    /// <summary>
    /// 剣／プレイヤー近接のヒット対象にするのは、<b>このコライダーが付いている GameObject</b> に
    /// <see cref="EnemyTagName"/> がある場合のみ。親に Enemy が付いていても子はヒットしない。
    /// </summary>
    public static bool PlayerAttackHitValidOnCollider(Collider other)
    {
        if (other == null)
            return false;
        // 索敵・攻撃補助の大きなトリガー（alert range / attack range）、敵の武器の判定、移動用の体は的にしない。
        // 剣は前から除外していたが、弾・光線・渦はここを通っていて、バンジャの 10.8m 四方の索敵箱に
        // 弾が入っただけで本体に当たっていた（5m 離れた魔法が当たる）。
        if (EnemySwordDamageExclusionVolume.ShouldIgnoreColliderForPlayerWeaponDamage(other))
            return false;
        if (other.gameObject.CompareTag(EnemyTagName))
            return true;
        // 子コライダー（ヒットボックス）が Untagged でも、親階層のどこかが Enemy なら有効（Banja 等）。
        Transform t = other.transform;
        while (t != null)
        {
            if (t.CompareTag(EnemyTagName))
                return true;
            t = t.parent;
        }

        return false;
    }
}
