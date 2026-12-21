using UnityEngine;

/// <summary>
/// <see cref="CombatAIController"/> からの追従並進ゲート（TwinTap 本体への差分を MAin 側に集約）。
/// </summary>
public partial class EnemyController
{
    bool _combatAiChaseTranslationAllowed = true;

    /// <summary>
    /// CombatAI の pursue 判定を Nav／Transform 追従の並進許可へ反映する。
    /// false のとき攻撃圏内などで寄らない。
    /// </summary>
    public void SyncCombatAIChaseTranslationAllowFromBrain(bool allowChaseTranslation)
    {
        _combatAiChaseTranslationAllowed = allowChaseTranslation;
    }

    bool IsCombatAIBlockingChaseTranslation() => !_combatAiChaseTranslationAllowed;

    /// <summary>弓装備敵: 近接ヒットボックス判定をやめ、射程を広げる。</summary>
    public void ConfigureBowRangedStrike(float attackRangeMeters = 14f, float stopDistanceMeters = 12.5f)
    {
        useMeleeHitboxForAnimatorAttackDispatch = false;
        attackRange = Mathf.Max(0.5f, attackRangeMeters);
        stopDistance = Mathf.Max(0.1f, stopDistanceMeters);
    }

    /// <summary>剣・素手: 近接射程とヒットボックス判定を有効化。</summary>
    public void ConfigureMeleeStrike(float attackRangeMeters = 1.75f, float stopDistanceMeters = 1.7f)
    {
        useMeleeHitboxForAnimatorAttackDispatch = true;
        attackRange = Mathf.Max(0.5f, attackRangeMeters);
        stopDistance = Mathf.Max(0.1f, stopDistanceMeters);
    }

    /// <summary>Attack 状態のクリップ名マッチ用キーワード（bow / attack 等）。</summary>
    public void ConfigureAttackFacingKeyword(string keyword)
    {
        if (!string.IsNullOrWhiteSpace(keyword))
            attackFacingClipKeyword = keyword;
    }
}
