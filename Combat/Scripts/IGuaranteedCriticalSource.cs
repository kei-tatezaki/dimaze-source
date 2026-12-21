/// <summary>
/// 「この一撃は必ず会心になる」条件を敵ごとに決めるための印（2026-11-18）。
/// 会心は普通は確率（<see cref="PlayerCritRules"/>）。敵に付いたこのインターフェースを持つ部品が true を返した一撃は、確率に関係なく会心になる。
/// 例: ダウン中、ゴロツキの殻が割れた後、属性の鎧の弱点属性。
/// この部品を持たない敵は、確率の会心だけ受ける。<see cref="Health"/> が同じ GameObject のものを全部見て、1 つでも true なら会心にする。
/// </summary>
public interface IGuaranteedCriticalSource
{
    /// <summary>この一撃が必ず会心になるか。</summary>
    bool GuaranteesCritical(in DamageHitContext context);
}
