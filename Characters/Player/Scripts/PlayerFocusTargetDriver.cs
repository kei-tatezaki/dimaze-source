using UnityEngine;

/// <summary>
/// 注視先を一本化して <see cref="IFocusTargetProvider"/> として提供する。
///
/// かつてはロックオンの保持ターゲットを最優先していたが、
/// ロックオンは「敵の方へ視点を向け直すだけ」に変わって状態を持たなくなったので、
/// ここが見るのは近接オートターゲットと注視（右クリック）だけになった。
/// </summary>
public class PlayerFocusTargetDriver : MonoBehaviour, IFocusTargetProvider
{
    [SerializeField] PlayerCombatFocus combatFocus;

    public Transform CurrentFocusTarget
    {
        get
        {
            if (PlayerGameplayGates.CombatMeleeAutoTargetActive
                && PlayerGameplayGates.CombatMeleeAutoTarget != null)
            {
                Transform auto = PlayerGameplayGates.CombatMeleeAutoTarget();
                if (auto != null)
                    return auto;
            }

            if (combatFocus != null)
                return combatFocus.CurrentFocusTarget;

            return null;
        }
    }

    void Awake()
    {
        if (combatFocus == null)
            combatFocus = GetComponent<PlayerCombatFocus>();
    }
}
