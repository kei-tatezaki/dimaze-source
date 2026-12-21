using UnityEngine;

public enum PlayerDamageChannel
{
    MeleeHitbox,
    Projectile,
    AreaEffect,
    Environmental,
}

public struct PlayerDamageHitContext
{
    public PlayerDamageChannel Channel;
    public Health Target;
    public Transform DealerRoot;
    public Object Source;
    /// <summary>ダメージ源の当たり判定。未設定なら Source / DealerRoot から解決を試みる。</summary>
    public Collider ThreatCollider;
    public float DamageAmount;
    public bool ApplyKnockback;
    /// <summary>吸収奪取用。攻撃 ID（未設定なら dealer の BeginAttack 中 ID を使う）。</summary>
    public string StealAttackId;
}

public enum PlayerDamageReceiveResult
{
    Accepted,
    Absorbed,

    /// <summary>
    /// パリィ以外の理由でダメージを無効化した。
    /// シーン移動中の一時停止・ワールド停止・カットシーン中の遮断・吸収 i-frames の
    /// 4 経路すべてがこの値を返す（呼び出し側は「今は当たらない」以上の意味を読まない）。
    /// </summary>
    Negated,
    Parry,
}

/// <summary>
/// プレイヤーへのダメージ適用前ゲート。吸収（必須の危険円 Collider ＋スキル発動後の猶予／i-frames）で無効化する。
/// </summary>
public static class PlayerDamageReceiveGate
{
    public static bool ShouldAcceptDamage(
        in PlayerDamageHitContext ctx,
        out PlayerDamageReceiveResult result)
    {
        result = PlayerDamageReceiveResult.Accepted;

        if (ctx.Target == null || ctx.DamageAmount <= 0f)
            return true;

        if (SceneTravelCombatSuspend.IsActive && ctx.Target.CompareTag("Player"))
        {
            result = PlayerDamageReceiveResult.Negated;
            return false;
        }

        if (WorldSimulationPause.IsPaused && ctx.Target.CompareTag("Player"))
        {
            result = PlayerDamageReceiveResult.Negated;
            return false;
        }

        if (PlayerInputModeState.IsCinematicBlockActive
            && ctx.Target.CompareTag("Player"))
        {
            result = PlayerDamageReceiveResult.Negated;
            return false;
        }

        // ダウン中（起き上がるまで）は無敵（10/16）
        if (PlayerKnockbackController.IsDownInvulnerable && ctx.Target.CompareTag("Player"))
        {
            result = PlayerDamageReceiveResult.Negated;
            return false;
        }

        if (PlayerAbsorbState.PlayerAbsorbIFramesActive)
        {
            result = PlayerDamageReceiveResult.Negated;
            return false;
        }

        if (PlayerParryResolver.TryResolveFromDamageContext(in ctx))
        {
            result = PlayerDamageReceiveResult.Parry;
            return false;
        }

        // 吸収の成立判定は PlayerAbsorbResolver が毎フレーム一元的に行う。
        // 成立していれば上の PlayerAbsorbIFramesActive で弾かれているので、
        // ここまで来たヒットは「吸収しきれなかった攻撃」＝素通しでダメージが入る。
        // （吸収判定の外で攻撃を受けた場合もここを通り、普通に被弾する）
        return true;
    }
}
