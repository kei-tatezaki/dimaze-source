using UnityEngine;

/// <summary>
/// 鉱石と同じ削り方で壊せる置物（属性鉱石・魔法壁）。当てる側は <see cref="ApplyOreHit"/> を呼ぶだけ。
/// 削り量は武器種で決まる（<see cref="OreHitRules"/>。剣 2 / 拳 1 / アイススピア 1 / 火球・剣気・杖 0）。
/// 2026-10-14: 魔法壁に耐久を持たせるとき、鉱石の当たり（剣・弾）をそのまま使えるようにまとめた。
/// </summary>
public interface IOreHittable
{
    bool IsBroken { get; }
    int Remaining { get; }
    int MaxDurability { get; }
    Transform transform { get; }
    int GetInstanceID();

    /// <summary>1 発ぶん当てる。0 なら削れずに弾かれる演出だけ。壊れていたら false。</summary>
    bool ApplyOreHit(int amount, Vector3 hitPoint, Transform attacker);
}
