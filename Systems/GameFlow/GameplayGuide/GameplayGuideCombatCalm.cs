using UnityEngine;

/// <summary>
/// 案内カードを「戦闘の手が止まった時」に出すための見張り（2026-10-21）。
///
/// 本人「チュートリアルガイドが殴ってる途中とか、吸った後に出るのがちょっとうざい」。
/// カードはゲームを止めるので、殴っている最中・吸った直後に出ると一番気持ちいい瞬間を止めてしまう。
/// ここでは「最後に戦闘の動きがあった時刻」を覚えておき、各ウォッチャーが
/// 「○秒動いていない」かを聞けるようにする。
///
/// 戦闘の動きとして数えるもの:
/// ・剣を振った（SimpleSwordAttack.GlobalAttackStarted）
/// ・奪ったスキルを撃った（PlayerSkillRegistry.SkillCastSucceeded）
/// ・ドレインホールで吸えた（PlayerDrainHoleSkill.AnyAbsorbed）
/// ・プレイヤーの近く（12m）で誰かがダメージを受けた（Health.AnyDamageApplied）
/// ・回避中・ドレインホールを開いている・吹き飛ばされている（<see cref="Poll"/> で見る）
///
/// 時刻はすべて unscaled（カード自体が時間を止めるため）。
/// </summary>
public static class GameplayGuideCombatCalm
{
    const float NearbyDamageRadius = 12f;

    static float s_lastActivity = -999f;
    static float s_lastAttack = -999f;

    /// <summary>最後に剣を振った実時間。</summary>
    public static float LastAttackUnscaled => s_lastAttack;

    /// <summary>最後の戦闘の動きから何秒たったか。</summary>
    public static float SecondsSinceActivity => Time.unscaledTime - s_lastActivity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init()
    {
        s_lastActivity = -999f;
        s_lastAttack = -999f;
        SimpleSwordAttack.GlobalAttackStarted -= OnAttack;
        SimpleSwordAttack.GlobalAttackStarted += OnAttack;
        PlayerSkillRegistry.SkillCastSucceeded -= OnCast;
        PlayerSkillRegistry.SkillCastSucceeded += OnCast;
        PlayerDrainHoleSkill.AnyAbsorbed -= MarkActivity;
        PlayerDrainHoleSkill.AnyAbsorbed += MarkActivity;
        Health.AnyDamageApplied -= OnDamage;
        Health.AnyDamageApplied += OnDamage;
    }

    static void OnAttack()
    {
        s_lastAttack = Time.unscaledTime;
        MarkActivity();
    }

    static void OnCast(PlayerSkillDefinition _) => MarkActivity();

    static void OnDamage(Health victim, float amount, DamageHitContext ctx)
    {
        if (victim == null)
            return;
        Transform player = GameplayGuideSightUtility.ResolvePlayer();
        if (player == null)
            return;
        if (victim.transform.root == player
            || (victim.transform.position - player.position).sqrMagnitude <= NearbyDamageRadius * NearbyDamageRadius)
            MarkActivity();
    }

    public static void MarkActivity() => s_lastActivity = Time.unscaledTime;

    /// <summary>続いている動き（回避・ドレインホールを開いている・吹き飛び）を見る。ウォッチャーの Update から呼ぶ。</summary>
    public static void Poll(Transform player)
    {
        if (PlayerGameplayGates.DodgeLockActive || PlayerGameplayGates.KnockbackLockActive)
        {
            MarkActivity();
            return;
        }
        if (player == null)
            return;
        var drain = player.GetComponentInChildren<PlayerDrainHoleSkill>();
        if (drain != null && drain.IsBusyForMelee)
            MarkActivity();
    }

    /// <summary>このくらい戦闘の手が止まっているか。</summary>
    public static bool IsCalmFor(float seconds) => SecondsSinceActivity >= seconds;
}
