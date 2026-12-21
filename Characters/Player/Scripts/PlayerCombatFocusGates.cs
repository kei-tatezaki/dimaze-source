using System;
using UnityEngine;

/// <summary>
/// 注視（左クリック／LT）用の静的ゲート。TwinTap の <see cref="PlayerGameplayGates"/> に combat focus 項目が無い構成でも動く。
/// </summary>
public static class PlayerCombatFocusGates
{
    public static Func<bool> IsCombatFocusActive;
    public static bool CombatFocusActive => IsCombatFocusActive != null && IsCombatFocusActive();

    public static Func<float> CombatFocusMoveSpeedMultiplier;
    public static float GetCombatFocusMoveSpeedMultiplier()
    {
        if (!CombatFocusActive || CombatFocusMoveSpeedMultiplier == null)
            return 1f;
        return Mathf.Clamp(CombatFocusMoveSpeedMultiplier(), 0.15f, 1f);
    }

    public static Func<bool> BlockSprintWhileCombatFocus;
    public static bool ShouldBlockSprintForCombatFocus =>
        BlockSprintWhileCombatFocus != null && BlockSprintWhileCombatFocus();

    public static Func<Transform> CombatFocusCameraTarget;
    public static Func<Vector3> CombatFocusAimWorldPoint;
    public static Func<Vector2> CombatFocusCameraRelativeMoveInput;
}
