using System.Collections.Generic;
using UnityEngine;

public enum DimglyphEffectId
{
    // 報酬（純粋な得。リスクなし）
    MorePots = 0,
    MoreChests = 1,
    RevealMap = 2,

    // 危険（裏表。代償つきで質が上がる）
    Culling = 10,
    Lode = 11,
    Frenzy = 12,
}

/// <summary>
/// 1 つの効果。文言は <see cref="GameStrings"/> のキーで持つので、日英そのまま切り替わる。
/// </summary>
public sealed class DimglyphEffect
{
    public DimglyphEffectId Id;
    public DimglyphType Type;

    public string NameKey;
    public string UpKey;
    public string DownKey;

    public System.Action Apply;

    public string DisplayName => GameStrings.Get(NameKey);
    /// <summary>表（得）。</summary>
    public string Upside => GameStrings.Get(UpKey);
    /// <summary>裏（代償）。報酬枠は空。</summary>
    public string Downside => string.IsNullOrEmpty(DownKey) ? string.Empty : GameStrings.Get(DownKey);
}

/// <summary>
/// 効果の一覧。ScriptableObject にせずコードに置いてあるので、
/// **数値を変えたければこのファイルだけ直せばよい**。文言は GameStrings 側。
///
/// 方針（自分・2026-09-19）:
///   報酬枠 = 量が増える。リスクなし
///   危険枠 = 質が上がる。代償つき。リスクを取るリターンを強く
/// </summary>
public static class DimglyphEffects
{
    public static readonly DimglyphEffect[] All =
    {
        // ── 金・報酬 ───────────────────────────────
        new DimglyphEffect
        {
            Id = DimglyphEffectId.MorePots,
            Type = DimglyphType.Reward,
            NameKey = "dimglyph.fx.morePots.name",
            UpKey = "dimglyph.fx.morePots.up",
            Apply = () => LayerRunState.PotCountMultiplier = 2f,
        },
        new DimglyphEffect
        {
            Id = DimglyphEffectId.MoreChests,
            Type = DimglyphType.Reward,
            NameKey = "dimglyph.fx.moreChests.name",
            UpKey = "dimglyph.fx.moreChests.up",
            Apply = () => LayerRunState.ChestChanceMultiplier = 2f,
        },
        new DimglyphEffect
        {
            Id = DimglyphEffectId.RevealMap,
            Type = DimglyphType.Reward,
            NameKey = "dimglyph.fx.revealMap.name",
            UpKey = "dimglyph.fx.revealMap.up",
            Apply = () => LayerRunState.RevealWholeMap = true,
        },

        // ── 赤・危険 ───────────────────────────────
        new DimglyphEffect
        {
            Id = DimglyphEffectId.Culling,
            Type = DimglyphType.Danger,
            NameKey = "dimglyph.fx.culling.name",
            UpKey = "dimglyph.fx.culling.up",
            DownKey = "dimglyph.fx.culling.down",
            Apply = () =>
            {
                LayerRunState.EnemyMinRarity = LayerRunState.Raise(LayerRunState.EnemyMinRarity, ItemRarity.Rare);
                LayerRunState.DropWeaponMinRarity = LayerRunState.Raise(LayerRunState.DropWeaponMinRarity, ItemRarity.Rare);
                LayerRunState.DropRarityDepthBonus += 6;
            },
        },
        new DimglyphEffect
        {
            Id = DimglyphEffectId.Lode,
            Type = DimglyphType.Danger,
            NameKey = "dimglyph.fx.lode.name",
            UpKey = "dimglyph.fx.lode.up",
            DownKey = "dimglyph.fx.lode.down",
            Apply = () =>
            {
                LayerRunState.ChestMinRarity = LayerRunState.Raise(LayerRunState.ChestMinRarity, ItemRarity.Rare);
                LayerRunState.EnemyMinRarity = LayerRunState.Raise(LayerRunState.EnemyMinRarity, ItemRarity.Epic);
                LayerRunState.DropRarityDepthBonus += 4;
            },
        },
        new DimglyphEffect
        {
            Id = DimglyphEffectId.Frenzy,
            Type = DimglyphType.Danger,
            NameKey = "dimglyph.fx.frenzy.name",
            UpKey = "dimglyph.fx.frenzy.up",
            DownKey = "dimglyph.fx.frenzy.down",
            Apply = () =>
            {
                LayerRunState.OutgoingDamageMultiplier *= 2f;
                LayerRunState.IncomingDamageMultiplier *= 1.5f;
            },
        },
    };

    public static DimglyphEffect Get(DimglyphEffectId id)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Id == id) return All[i];
        return null;
    }

    public static List<DimglyphEffect> OfType(DimglyphType type)
    {
        var list = new List<DimglyphEffect>();
        for (int i = 0; i < All.Length; i++)
            if (All[i].Type == type) list.Add(All[i]);
        return list;
    }

    /// <summary>開封画面に出す 3 つ。増えたら重複なしで 3 つ引く。</summary>
    /// <summary>
    /// 開封画面に出す選択肢。重複なしで count 個引く。
    /// exclude に入っている効果（同じ拠点訪問で選び済みのもの）は候補から外す。
    /// 残りが count 未満なら、残っているぶんだけ返す。
    /// </summary>
    public static List<DimglyphEffect> Pick(DimglyphType type, int count, ICollection<DimglyphEffectId> exclude = null)
    {
        List<DimglyphEffect> pool = OfType(type);
        if (exclude != null && exclude.Count > 0)
            pool.RemoveAll(e => exclude.Contains(e.Id));

        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        if (pool.Count > count)
            pool.RemoveRange(count, pool.Count - count);
        return pool;
    }

    /// <summary>拠点を通らない経路用。その色から 1 つ無作為に選ぶ。</summary>
    /// <summary>拠点を通らない経路用。その色から 1 つ無作為に選ぶ（exclude は除く）。</summary>
    public static DimglyphEffect PickOne(DimglyphType type, ICollection<DimglyphEffectId> exclude = null)
    {
        List<DimglyphEffect> pool = OfType(type);
        if (exclude != null && exclude.Count > 0)
            pool.RemoveAll(e => exclude.Contains(e.Id));
        return pool.Count == 0 ? null : pool[Random.Range(0, pool.Count)];
    }
}
