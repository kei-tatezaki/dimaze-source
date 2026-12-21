using UnityEngine;

/// <summary>
/// プレイヤー近接ヒットで <see cref="Health.TakeDamage"/> した直後にだけ呼ぶ入口。
/// スタン・死亡など Animator 操作の呼び出し元を一か所に寄せ、順序バグを防ぐ。
/// </summary>
public static class EnemyPlayerSwordHitReaction
{
    /// <summary>生存中のみヒットスタンを開始する（死亡時は <see cref="EnemyDeathHandler"/> 側で処理）。</summary>
    public static void ApplyAfterPlayerMeleeHit(Health health, float downPoints = 0f)
    {
        if (health == null || health.IsDead)
            return;

        // Health と同じ GameObject に載っている前提（階層検索しない＝別敵を掴まない）
        EnemyDownGauge downGauge = health.GetComponent<EnemyDownGauge>();
        if (downGauge != null && downGauge.TryApplyPlayerMeleeHit(downPoints))
            return;

        if (EnemyDownStateController.IsHierarchyDowned(health.transform))
            return;

        EnemyCombatVitality vitality = health as EnemyCombatVitality
            ?? health.GetComponent<EnemyCombatVitality>();
        if (vitality != null)
            vitality.TryBeginFromPlayerSwordHit();
    }

    /// <summary>
    /// プレイヤーの魔法の弾（構えで斬れる弾）が当たった直後に呼ぶ。
    /// 敵の <see cref="EnemyCombatVitality.StaggerFromPlayerMagic"/> が OFF なら怯ませない（ダメージだけ）。
    /// </summary>
    public static void ApplyAfterPlayerMagicHit(Health health)
    {
        if (health == null || health.IsDead)
            return;
        EnemyCombatVitality vitality = health as EnemyCombatVitality
            ?? health.GetComponent<EnemyCombatVitality>();
        if (vitality != null && !vitality.StaggerFromPlayerMagic)
            return;
        ApplyAfterPlayerMeleeHit(health, 0f);
    }

    [System.Obsolete("Use ApplyAfterPlayerMeleeHit with downPoints instead.")]
    public static void ApplyAfterSwordDamage(Health health, float damageDealt = 0f) =>
        ApplyAfterPlayerMeleeHit(health, 0f);
}
