using UnityEngine;

/// <summary>
/// 1 ユニット内の近接・スキル発動を排他管理する（Player / 仲間共通）。
/// 近接中はスキル不可、スキル中は近接不可。スキル中の再スキルも不可。
/// </summary>
[DisallowMultipleComponent]
public class UnitCombatActionGate : MonoBehaviour
{
    public bool IsMeleeActive { get; private set; }
    public bool IsSkillCasting { get; private set; }
    public bool IsKnockbackLocked { get; private set; }

    public bool BlocksMelee => IsKnockbackLocked || IsSkillCasting;
    public bool BlocksSkill => IsKnockbackLocked || IsMeleeActive || IsSkillCasting;

    public void BeginKnockbackLock()
    {
        IsKnockbackLocked = true;
        IsMeleeActive = false;
        IsSkillCasting = false;
    }

    public void EndKnockbackLock()
    {
        IsKnockbackLocked = false;
    }

    public bool TryBeginMelee()
    {
        if (IsKnockbackLocked || IsSkillCasting)
            return false;

        IsMeleeActive = true;
        return true;
    }

    public void EndMelee()
    {
        IsMeleeActive = false;
    }

    public bool TryBeginSkill()
    {
        if (IsKnockbackLocked || BlocksSkill)
            return false;

        IsSkillCasting = true;
        return true;
    }

    public void EndSkill()
    {
        IsSkillCasting = false;
    }

    public void ReconcileStaleLocks(bool meleeMotionActive, bool skillCastMotionActive)
    {
        if (IsMeleeActive && !meleeMotionActive)
            EndMelee();

        if (IsSkillCasting && !skillCastMotionActive)
            EndSkill();
    }

    public void ForceReset()
    {
        IsMeleeActive = false;
        IsSkillCasting = false;
    }

    public static UnitCombatActionGate FindFor(Transform t)
    {
        if (t == null)
            return null;

        // 敵は部屋の親の下にいるので t.root を使うと、別の敵の門を拾ってしまう（2026-10-16）。
        Transform root = CombatRoot.Of(t);
        UnitCombatActionGate onRoot = root.GetComponent<UnitCombatActionGate>();
        if (onRoot != null)
            return onRoot;

        return root.GetComponentInChildren<UnitCombatActionGate>(true);
    }

    public static UnitCombatActionGate EnsureOn(Transform root)
    {
        if (root == null)
            return null;

        UnitCombatActionGate existing = FindFor(root);
        if (existing != null)
            return existing;

        return root.gameObject.AddComponent<UnitCombatActionGate>();
    }
}
