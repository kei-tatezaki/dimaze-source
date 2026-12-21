/// <summary>
/// 受けるダメージの量を変える（2026-10-21 属性の鎧）。<see cref="Health"/> がガードの後・防御の前に、同じ GameObject のものを全部通す。
/// </summary>
public interface IDamageAmountModifier
{
    float ModifyIncomingDamage(float amount, in DamageHitContext context);
}
