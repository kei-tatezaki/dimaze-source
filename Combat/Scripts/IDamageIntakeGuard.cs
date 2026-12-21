/// <summary>
/// <see cref="Health"/> がダメージを適用する直前に問い合わせる被ダメージガード。
/// 同じ GameObject に付けると、条件を満たすダメージを弾ける（HP を減らさない）。
/// 例: 幽霊系の「スキルでしか倒せない」敵。
/// </summary>
public interface IDamageIntakeGuard
{
    /// <summary>true を返すと、このダメージは適用されない（HP 変化なし）。</summary>
    bool ShouldBlockDamage(float amount, in DamageHitContext context);

    /// <summary>ダメージが弾かれた直後に呼ばれる（無効演出などの発火用）。</summary>
    void OnDamageBlocked(float amount, in DamageHitContext context);
}
