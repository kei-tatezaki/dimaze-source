using UnityEngine;

/// <summary>
/// スクロールが魔法を撃つときに渡す情報（2026-10-07）。
/// 魔法によって使うものが違う ―― 弾は <see cref="origin"/> と <see cref="direction"/>、範囲魔法は <see cref="groundPoint"/>。
/// </summary>
public readonly struct ScrollSpellCast
{
    /// <summary>撃ち手（プレイヤーの根）。味方判定・自分に当たらないために使う。</summary>
    public readonly Transform owner;
    /// <summary>魔法陣の中心（弾の出どころ）。</summary>
    public readonly Vector3 origin;
    /// <summary>撃つ向き（正規化済み）。</summary>
    public readonly Vector3 direction;
    /// <summary>狙っている敵（いなければ null）。</summary>
    public readonly Transform target;
    /// <summary>地面の点。地面に降りた魔法陣の中心、または紙の真下。</summary>
    public readonly Vector3 groundPoint;
    /// <summary>威力（流れ・層の倍率込み）。</summary>
    public readonly float damage;

    public ScrollSpellCast(Transform owner, Vector3 origin, Vector3 direction, Transform target, Vector3 groundPoint, float damage)
    {
        this.owner = owner;
        this.origin = origin;
        this.direction = direction;
        this.target = target;
        this.groundPoint = groundPoint;
        this.damage = damage;
    }
}

/// <summary>
/// スクロールから撃てる魔法（スキル効果に実装する）。スクロールはスキル定義の効果からこれを探して呼ぶ。
/// いま実装しているもの: 氷槍（<see cref="SpawnIceSpearSkillEffect"/>）・絶対零度（<see cref="AbsoluteZeroSkillEffect"/>）。
/// </summary>
public interface IScrollSpell
{
    bool CastFromScroll(in ScrollSpellCast cast);

    /// <summary>範囲魔法の半径（m）。魔法陣を地面で広げるときの大きさの目安。範囲を持たない魔法は 0。</summary>
    float ScrollAreaRadius { get; }
}
