using UnityEngine;

/// <summary>
/// 属性鉱石で付く属性（雷・炎・水・氷）。設計: Docs/Design/属性鉱石_設計.md
/// <para>2026-10-22 本人「毒鉱石を水鉱石に」: <see cref="Poison"/> は名前を残したまま水の鉱石として使う
/// （シリアライズ済みの値を壊さないため）。効果は今までの継続ダメージ（溺れる）、見た目・名前は水。
/// 属性の鎧には水として効く（<see cref="EnemyElementArmor.Normalize"/>）。</para>
/// </summary>
public enum ElementKind
{
    Thunder = 0,
    Fire = 1,
    Poison = 2,
    Ice = 3,
    /// <summary>草（2026-11-16 本人）。鉱石は無く、草ゴロツキの魂でだけ付く。当てたときの効果はまだ無い（見た目だけ）。</summary>
    Grass = 4,
}

/// <summary>
/// 属性の組み合わせ。武器がどの属性に反応するか（<see cref="ItemData.elementAffinity"/>）に使う。
/// <b>既定は None</b> ―― 新しい武器を入れたとき、設定し忘れても「属性バフ中に何も起きない」だけで済む。
/// </summary>
[System.Flags]
public enum ElementMask
{
    None = 0,
    Thunder = 1 << 0,
    Fire = 1 << 1,
    Poison = 1 << 2,
    Ice = 1 << 3,
    All = Thunder | Fire | Poison | Ice,

    // 2026-10-21 属性の鎧（水 → 炎 → 風 → 水）。鉱石の属性（ElementKind）には入れない
    // ―― 鉱石側は 4 種類の配列で回しているので、ここではマスクのビットだけ足す。
    Wind = 1 << 4,
    Water = 1 << 5,

    /// <summary>草（2026-11-16）。ビット 4 は風に使っているので 6 番。</summary>
    Grass = 1 << 6,
}

public static class ElementKinds
{
    public const int Count = 5;

    public static readonly ElementKind[] All =
    {
        ElementKind.Thunder,
        ElementKind.Fire,
        ElementKind.Poison,
        ElementKind.Ice,
        ElementKind.Grass,
    };

    /// <summary>鉱石のある属性（草は鉱石が無い）。</summary>
    public static bool HasOre(this ElementKind kind) => kind != ElementKind.Grass;

    public static ElementMask ToMask(this ElementKind kind) =>
        kind == ElementKind.Grass ? ElementMask.Grass : (ElementMask)(1 << (int)kind);

    public static bool Has(this ElementMask mask, ElementKind kind) => (mask & kind.ToMask()) != 0;

    /// <summary>バフ HUD（<see cref="PlayerBuffStatusRegistry"/>）とオーラの key。</summary>
    public static string BuffKey(this ElementKind kind)
    {
        switch (kind)
        {
            case ElementKind.Thunder: return "elem_thunder";
            case ElementKind.Fire: return "elem_fire";
            case ElementKind.Poison: return "elem_poison";
            case ElementKind.Grass: return "elem_grass";
            default: return "elem_ice";
        }
    }
}
