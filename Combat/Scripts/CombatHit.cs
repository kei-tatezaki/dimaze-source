using UnityEngine;

/// <summary>当たった敵に出す反応の種類。</summary>
public enum HitReaction
{
    /// <summary>反応なし（ダメージだけ）。</summary>
    None = 0,
    /// <summary>剣と同じのけぞり。</summary>
    Melee,
    /// <summary>魔法の当たり（敵によっては怯まない）。</summary>
    Magic,
}

/// <summary>
/// 命中したときに出すもの（技ごとの手触り）。どれを出すかは技が決め、出し方は <see cref="CombatHit"/> が揃える。
/// </summary>
public struct HitFeedback
{
    public HitReaction Reaction;
    /// <summary>剣と同じノックバック（撃ち手の位置から押す）。</summary>
    public bool Knockback;
    /// <summary>血しぶき。</summary>
    public bool Blood;
    /// <summary>プレイヤーが敵に当てたとして数える（交戦中の判定など）。</summary>
    public bool CountsAsPlayerHit;

    /// <summary>ダメージだけ（プレイヤーの攻撃として数える）。</summary>
    public static HitFeedback DamageOnly => new HitFeedback { CountsAsPlayerHit = true };
    /// <summary>剣のようなのけぞりだけ。</summary>
    public static HitFeedback Melee => new HitFeedback { Reaction = HitReaction.Melee, CountsAsPlayerHit = true };
    /// <summary>魔法の当たりの反応だけ。</summary>
    public static HitFeedback Magic => new HitFeedback { Reaction = HitReaction.Magic, CountsAsPlayerHit = true };
    /// <summary>プレイヤーの技の既定（のけぞり＋ノックバック＋血）。PlayerSkillCombatDamage の今までの出し方。</summary>
    public static HitFeedback SkillFull => new HitFeedback
    {
        Reaction = HitReaction.Melee,
        Knockback = true,
        Blood = true,
        CountsAsPlayerHit = true,
    };
}

/// <summary>
/// プレイヤーの攻撃が敵に当たったときの入口（2026-10-16）。
///
/// 以前は技ごとに「TakeDamage → のけぞり → 血 → 交戦の記録」を自分で書いていて、
/// ・ガードや無敵で弾かれても、のけぞりや血だけ出る
/// ・交戦の記録を呼び忘れる技がある
/// が起きていた。ここを通せば、<b>実際に HP が減ったときだけ</b>反応が出て、記録も漏れない。
/// どの反応を出すかは技が <see cref="HitFeedback"/> で決める（手触りは技ごとのまま）。
/// </summary>
public static class CombatHit
{
    /// <summary>ダメージを与え、効いたら反応を出す。効いたら true。</summary>
    public static bool Apply(Health target, float amount, in DamageHitContext context, in HitFeedback feedback,
        bool ignoreDefense = false)
    {
        if (target == null || target.IsDead || amount <= 0f)
            return false;
        if (!target.TryTakeDamage(amount, in context, ignoreDefense))
            return false;
        ApplyFeedback(target, in context, in feedback);
        return true;
    }

    /// <summary>反応だけを出す（部位 BodyPart 経由で HP を減らしたときなど、ダメージは済んでいる場合）。</summary>
    public static void ApplyFeedback(Health target, in DamageHitContext context, in HitFeedback feedback)
    {
        if (target == null)
            return;

        switch (feedback.Reaction)
        {
            case HitReaction.Melee:
                EnemyPlayerSwordHitReaction.ApplyAfterPlayerMeleeHit(target, 0f);
                break;
            case HitReaction.Magic:
                EnemyPlayerSwordHitReaction.ApplyAfterPlayerMagicHit(target);
                break;
        }

        if (feedback.Knockback && context.DamageSource != null)
        {
            EnemyCombatVitality vitality = target.GetComponentInParent<EnemyCombatVitality>(true);
            if (vitality == null)
                vitality = target.GetComponentInChildren<EnemyCombatVitality>(true);
            if (vitality != null)
            {
                // 突進で当てた生き残りは、突進の向きへ強めに押す（剣の押しは今まで通り）（2026-11-19）
                Vector3 rushDir = PlayerSpinChargeSkill.RushHitDirection;
                if (PlayerSpinChargeSkill.RushHitInProgress && rushDir.sqrMagnitude > 1e-6f)
                    vitality.TryApplyPlayerMagicKnockback(rushDir, RushKillTuning.SurvivorPushMeters, RushKillTuning.SurvivorPushSeconds);
                else
                    vitality.TryApplyPlayerSwordKnockback(context.DamageSource.position);
            }
        }

        if (feedback.Blood && BloodSplatterSystem.EnsureExists() != null)
        {
            Vector3 hitPoint = context.WorldHitPoint ?? target.transform.position;
            Vector3 dir = context.DamageSource != null ? context.DamageSource.forward : Vector3.forward;
            BloodSplatterSystem.Instance.PlayHitBurst(hitPoint, dir, -1, target.transform);
        }

        if (feedback.CountsAsPlayerHit)
            PlayerCombatEngagementTracker.NotifyPlayerHitEnemy();
    }
}
