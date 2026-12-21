using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 今の層に掛かっている修飾。ディムグリフの効果はすべてここへ書き込み、
/// 既存のシステムはここを 1 行読むだけにする。
///
/// 層に入るときに <see cref="Clear"/> → 選んだ効果を <see cref="Apply"/>。
/// 層を抜けたら消える（累積しない）。
/// </summary>
public static class LayerRunState
{
    // ── 生成 ──────────────────────────────
    /// <summary>壺の数の倍率。</summary>
    public static float PotCountMultiplier { get; set; } = 1f;

    /// <summary>宝箱が湧く確率の倍率。</summary>
    public static float ChestChanceMultiplier { get; set; } = 1f;

    /// <summary>層に入った時点でマップを全部探索済みにする。</summary>
    public static bool RevealWholeMap { get; set; }

    // ── レア度 ────────────────────────────
    /// <summary>敵の個体レア度の下限。</summary>
    public static ItemRarity EnemyMinRarity { get; set; } = ItemRarity.Common;

    /// <summary>宝箱のレア度の下限。</summary>
    public static ItemRarity ChestMinRarity { get; set; } = ItemRarity.Common;

    /// <summary>
    /// 落ちる武器のレア度の下限。
    /// **既定がアンコモン**（自分: コモンは出さない）。ディムグリフはここをさらに上げる。
    /// </summary>
    public static ItemRarity DropWeaponMinRarity { get; set; } = BaselineWeaponRarity;

    /// <summary>落ちる武器のレア度抽選に足す「実際より深い層」の下駄。</summary>
    public static int DropRarityDepthBonus { get; set; }

    /// <summary>コモンを出さない、という全体の下限。</summary>
    public const ItemRarity BaselineWeaponRarity = ItemRarity.Uncommon;

    // ── プレイヤー ────────────────────────
    /// <summary>与ダメージの倍率。</summary>
    public static float OutgoingDamageMultiplier { get; set; } = 1f;

    /// <summary>被ダメージの倍率。</summary>
    public static float IncomingDamageMultiplier { get; set; } = 1f;

    // ── 状態 ──────────────────────────────
    static readonly List<DimglyphEffectId> active = new List<DimglyphEffectId>();

    /// <summary>
    /// 今の修飾がどの層のために選ばれたか。層に入った時点で駆動側が記録する。
    /// 同じ層に入り直した（死亡してやり直した）ときは残し、別の層へ移ったときだけ消す、
    /// という判定に使う。まだ層に入っていないうちは <see cref="int.MinValue"/>。
    /// </summary>
    public static int OwnerDepth { get; set; } = int.MinValue;

    public static IReadOnlyList<DimglyphEffectId> Active { get { return active; } }
    public static bool HasAny { get { return active.Count > 0; } }

    /// <summary>層を抜けたとき・入る直前に呼ぶ。全部を既定へ戻す。</summary>
    public static void Clear()
    {
        PotCountMultiplier = 1f;
        ChestChanceMultiplier = 1f;
        RevealWholeMap = false;
        EnemyMinRarity = ItemRarity.Common;
        ChestMinRarity = ItemRarity.Common;
        DropWeaponMinRarity = BaselineWeaponRarity;
        DropRarityDepthBonus = 0;
        OutgoingDamageMultiplier = 1f;
        IncomingDamageMultiplier = 1f;
        active.Clear();
        OwnerDepth = int.MinValue;
    }

    /// <summary>効果を 1 つ乗せる。</summary>
    public static void Apply(DimglyphEffectId id)
    {
        DimglyphEffect effect = DimglyphEffects.Get(id);
        if (effect == null)
            return;

        if (active.Contains(id))
            return;

        effect.Apply();
        active.Add(id);
        Debug.Log("[Dimglyph] 効果を適用: " + effect.DisplayName + " — " + effect.Upside
                  + (string.IsNullOrEmpty(effect.Downside) ? "" : " / " + effect.Downside));
    }

    // ── 読む側のための小物 ────────────────
    public static ItemRarity Raise(ItemRarity value, ItemRarity floor)
    {
        return (int)floor > (int)value ? floor : value;
    }

    public static string DebugSummary()
    {
        if (active.Count == 0)
            return "（修飾なし）";

        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < active.Count; i++)
        {
            if (i > 0) sb.Append(" / ");
            DimglyphEffect e = DimglyphEffects.Get(active[i]);
            sb.Append(e != null ? e.DisplayName : active[i].ToString());
        }
        return sb.ToString();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() => Clear();
}
