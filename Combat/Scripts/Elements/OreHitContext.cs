using System;

/// <summary>
/// 鉱石など（<see cref="IOreHittable"/>）に当てている攻撃の属性（2026-11-04）。
/// 当てる側が <see cref="Push"/> で立ててから <c>ApplyOreHit</c> を呼ぶ。受ける側（宝物庫の封印など）が
/// <see cref="Current"/> を読んで「どの属性で叩かれたか」を知る。鉱石の削り方そのものは変えない。
/// </summary>
public static class OreHitContext
{
    static ElementMask s_current;
    static VaultSpell s_spell;

    public static ElementMask Current => s_current;

    /// <summary>当てている魔法の種類（宝物庫の松明が見る）。剣・突進は None。</summary>
    public static VaultSpell CurrentSpell => s_spell;

    public static Scope Push(ElementMask mask, VaultSpell spell = VaultSpell.None)
    {
        var s = new Scope(s_current, s_spell);
        s_current = mask;
        s_spell = spell;
        return s;
    }

    public readonly struct Scope : IDisposable
    {
        readonly ElementMask _prev;
        readonly VaultSpell _prevSpell;
        public Scope(ElementMask prev, VaultSpell prevSpell) { _prev = prev; _prevSpell = prevSpell; }
        public void Dispose() { s_current = _prev; s_spell = _prevSpell; }
    }
}
