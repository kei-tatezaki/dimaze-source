using UnityEngine;

/// <summary>
/// PlayerGameplayGates に、インベントリ・会話中などの攻撃入力ブロックを登録する。
/// </summary>
static class PlayerInputGameplayLinks
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearLinks()
    {
        PlayerGameplayGates.BlockPrimaryAttackInput = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void RegisterLinks()
    {
        // 戦闘・パリィ検証を優先するため、会話（NPCInterview）による攻撃ブロックは登録しない。
        // インベントリ表示中のみブロック。
        PlayerGameplayGates.BlockPrimaryAttackInput = () => !PlayerInputModeState.AllowsCombatInput;
    }
}
