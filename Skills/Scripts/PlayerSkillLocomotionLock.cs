using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スキルモーション中の移動・回転ロック。SkillPlayablePlayer 等が所有権を登録する。
/// </summary>
public static class PlayerSkillLocomotionLock
{
    static readonly HashSet<int> ActiveOwners = new();

    public static bool IsActive => ActiveOwners.Count > 0;

    public static void SetLocked(Object owner, bool locked)
    {
        if (owner == null)
            return;

        int id = owner.GetInstanceID();
        if (locked)
            ActiveOwners.Add(id);
        else
            ActiveOwners.Remove(id);
    }

    /// <summary>この持ち主がロックを掛けたままか（自己回復の判定用・2026-10-20）。</summary>
    public static bool IsOwnedBy(Object owner) => owner != null && ActiveOwners.Contains(owner.GetInstanceID());

    public static void ClearOwner(Object owner)
    {
        if (owner == null)
            return;

        ActiveOwners.Remove(owner.GetInstanceID());
    }
}
