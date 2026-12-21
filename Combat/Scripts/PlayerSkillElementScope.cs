using System;

/// <summary>
/// 「いま撃っている技の属性」（2026-10-21 属性の鎧）。
/// 技の効果を実行している間だけ立てる。<see cref="DamageHitContext.AsSkillDamage"/> がこれを読んで属性を付け、
/// 弾は発射の瞬間にこれを覚えて飛ぶ（当たるのは後なので）。
/// </summary>
public static class PlayerSkillElementScope
{
    static ElementMask s_current;

    public static ElementMask Current => s_current;

    public static Scope Push(ElementMask mask)
    {
        var s = new Scope(s_current);
        s_current = mask;
        return s;
    }

    public readonly struct Scope : IDisposable
    {
        readonly ElementMask _prev;
        public Scope(ElementMask prev) { _prev = prev; }
        public void Dispose() => s_current = _prev;
    }
}
