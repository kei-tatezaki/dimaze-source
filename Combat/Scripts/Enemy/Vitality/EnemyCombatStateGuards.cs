using UnityEngine;

/// <summary>
/// 敵の追跡・攻撃・スキル AI が共通で参照する「行動不能」判定。
/// スタン実装は <see cref="EnemyCombatVitality"/> に一本化（旧 <c>EnemyHitStun</c> コンポーネントは廃止）。
/// </summary>
public static class EnemyCombatStateGuards
{
    /// <summary>子階層から親方向にスタン中かどうか。</summary>
    public static bool IsHierarchyStunned(Transform t)
    {
        if (t == null)
            return false;

        EnemyCombatVitality vitality = t.GetComponentInParent<EnemyCombatVitality>(true);
        return vitality != null && vitality.IsStunned;
    }

    /// <summary>スタン中、または階層上のダウン演出中なら true。</summary>
    public static bool IsHierarchyDownedOrStunned(Transform t)
    {
        if (t == null)
            return false;
        if (EnemyDownStateController.IsHierarchyDowned(t))
            return true;
        return IsHierarchyStunned(t);
    }
}
