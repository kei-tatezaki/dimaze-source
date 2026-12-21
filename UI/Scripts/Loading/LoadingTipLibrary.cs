using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ロード画面の一覧。ここへ足していけば抽選対象が増える。
/// 2枚以上あるときは、直前に出したものを続けて出さない。
/// </summary>
[CreateAssetMenu(fileName = "LoadingTipLibrary", menuName = "UI/Loading Tip Library")]
public sealed class LoadingTipLibrary : ScriptableObject
{
    [SerializeField] List<LoadingTipDefinition> tips = new();

    /// <summary>直前に出した1枚。連続で同じものを出さないために覚えておく。</summary>
    static LoadingTipDefinition s_lastShown;

    public int Count
    {
        get
        {
            int n = 0;
            for (int i = 0; i < tips.Count; i++) if (tips[i] != null) n++;
            return n;
        }
    }

    /// <summary>
    /// 1枚引く。候補が2枚以上あるときは直前と同じものを避ける。
    /// 1枚しか無いときはそれを返す（避けようがないため）。
    /// </summary>
    public LoadingTipDefinition PickNext() => PickNext(null);

    /// <summary>filter を通った物だけから 1 枚引く。直前と同じ物は避ける。</summary>
    public LoadingTipDefinition PickNext(System.Predicate<LoadingTipDefinition> filter)
    {
        var pool = new List<LoadingTipDefinition>();
        for (int i = 0; i < tips.Count; i++)
            if (tips[i] != null && (filter == null || filter(tips[i]))) pool.Add(tips[i]);

        if (pool.Count == 0)
            return null;

        if (pool.Count > 1 && s_lastShown != null)
            pool.Remove(s_lastShown);

        LoadingTipDefinition picked = pool[Random.Range(0, pool.Count)];
        s_lastShown = picked;
        return picked;
    }

    /// <summary>
    /// 次に入る層が nextDepth のとき「必ず出す」物を探す。alreadySeen が true を返す物は飛ばす。
    /// 見つかったら直前の 1 枚として覚える（次の抽選で続けて出さない）。
    /// </summary>
    public LoadingTipDefinition FindForced(int nextDepth, System.Func<LoadingTipDefinition, bool> alreadySeen)
    {
        if (nextDepth < 0)
            return null;

        for (int i = 0; i < tips.Count; i++)
        {
            LoadingTipDefinition tip = tips[i];
            if (tip == null || tip.forceBeforeDepth < 0 || tip.forceBeforeDepth != nextDepth)
                continue;
            if (alreadySeen != null && alreadySeen(tip))
                continue;

            s_lastShown = tip;
            return tip;
        }

        return null;
    }
}
