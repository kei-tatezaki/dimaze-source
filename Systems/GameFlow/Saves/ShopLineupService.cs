using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 拠点ショップの品ぞろえ（2026-10-08）。
///
/// - 候補カタログ（<see cref="GuildShopCatalog.lineupSize"/> &gt; 0）から、
///   <see cref="GuildShopCatalogEntry.alwaysListed"/> の品 ＋ 重み付きの抽選で lineupSize 個を選ぶ
/// - **拠点（ShopScene）に入るたびに選び直す** ＝ 層を上がるたびに品ぞろえが変わる
/// - 選び直すと、その回の在庫（<see cref="RunSaveData.guildShopStock"/>）も満タンに戻す
/// - 同じ滞在中（シーンを読み直さない限り）はパネルを閉じて開き直しても同じ品
///
/// 【わざと残すバグ】品ぞろえはセーブに書かない。
/// 拠点でやめて「つづきから」で戻る（EASY の「やり直す」も同じ）と、シーンを読み直すので
/// **中身が変わる**。R.E.P.O. のショップと同じ遊び方ができる。直すときは、
/// 選んだ itemId の並びを RunSaveData に保存して、読み込み時にそれを使えばよい。
/// </summary>
public static class ShopLineupService
{
    public const string ShopSceneName = "ShopScene";

    static GuildShopCatalog _lineup;
    static GuildShopCatalog _source;
    static int _rolledVisit = -1;
    static int _visit;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        DisposeLineup();
        _source = null;
        _rolledVisit = -1;
        _visit = 0;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == ShopSceneName)
            _visit++;   // 新しい滞在。次にショップを開いたときに選び直す
    }

    /// <summary>今回の滞在で並べる品。抽選なしのカタログはそのまま返す。</summary>
    public static GuildShopCatalog Resolve(GuildShopCatalog pool)
    {
        if (pool == null || !pool.HasRotation)
            return pool;

        if (_lineup == null || _source != pool || _rolledVisit != _visit)
            Roll(pool);

        return _lineup;
    }

    /// <summary>デバッグ用: 今すぐ選び直す。</summary>
    public static void ForceReroll() => _rolledVisit = -1;

    static void Roll(GuildShopCatalog pool)
    {
        DisposeLineup();

        var picked = new List<int>();
        var candidates = new List<int>();
        for (int i = 0; i < pool.EntryCount; i++)
        {
            GuildShopCatalogEntry e = pool.GetEntry(i);
            if (e == null || !e.IsValidForSale())
                continue;
            if (e.alwaysListed)
                picked.Add(i);
            else if (e.weight > 0f)
                candidates.Add(i);
        }

        // 重み付きで、同じ品を 2 度選ばない
        int target = pool.ResolveLineupCount();
        // 拠点の売り台を直すと並ぶ数が増える（4 ＋ 聖域の効果 shop_lineup。2026-11-17）。くじの数がそれより少なければ、そこまで増やす
        target = Mathf.Max(target, 4 + SanctumEffects.GetInt("shop_lineup"));
        while (picked.Count < target && candidates.Count > 0)
        {
            float total = 0f;
            for (int i = 0; i < candidates.Count; i++)
                total += pool.GetEntry(candidates[i]).weight;

            float r = Random.value * total;
            int chosen = candidates.Count - 1;
            for (int i = 0; i < candidates.Count; i++)
            {
                r -= pool.GetEntry(candidates[i]).weight;
                if (r <= 0f)
                {
                    chosen = i;
                    break;
                }
            }

            picked.Add(candidates[chosen]);
            candidates.RemoveAt(chosen);
        }

        // 並び順は候補カタログの順（毎回並びが変わると探しにくい）
        picked.Sort();

        var lineup = ScriptableObject.CreateInstance<GuildShopCatalog>();
        lineup.name = pool.name + " (Lineup)";
        lineup.hideFlags = HideFlags.DontSave;
        lineup.lineupSize = 0;
        lineup.entries = new GuildShopCatalogEntry[picked.Count];
        for (int i = 0; i < picked.Count; i++)
            lineup.entries[i] = pool.GetEntry(picked[i]).CloneForLineup();   // 武器はここでレア度を決める

        _lineup = lineup;
        _source = pool;
        _rolledVisit = _visit;

        // 新しい品ぞろえなので在庫も満タンから
        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.HasActiveSlot && session.ActiveSave.run != null
            && session.ActiveSave.run.guildShopStock != null)
            session.ActiveSave.run.guildShopStock.Clear();

        var names = new System.Text.StringBuilder();
        for (int i = 0; i < lineup.entries.Length; i++)
            names.Append(i == 0 ? "" : ", ").Append(lineup.entries[i].item.itemId)
                .Append(lineup.entries[i].hasRolledWeaponRarity ? "(" + lineup.entries[i].rolledWeaponRarity + ")" : "");
        Debug.Log($"[GuildShop] 品ぞろえを選び直しました（滞在 {_visit}）: {names}");
    }

    static void DisposeLineup()
    {
        if (_lineup != null)
            Object.Destroy(_lineup);
        _lineup = null;
    }
}
