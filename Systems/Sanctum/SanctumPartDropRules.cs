using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 素材（木材・布・ネジ・鉄・歯車・上質な布）を、ダンジョンで出す。
///
/// 抽選は 1 つの表（<see cref="Table"/>）の重みで決める。レア素材も同じ表にいて、重みが小さいだけ
/// （2026-11-17 本人「レア素材は確率が低いだけで、他のアイテムと同じ抽選方法にしてほしい」）。
///
/// 出る所:
///   - 素材箱（層に 1 つ置く木の箱）: <see cref="MaterialChestRollsMin"/>〜<see cref="MaterialChestRollsMax"/> 回引く
///   - ふつうの宝箱: レア度が高いほど出やすい。1 回引く。1 つの層で <see cref="MaxPerFloor"/> 回まで
///   - レア壺: <see cref="RarePotChance"/> で 1 回引く
/// 素材は普通のアイテム（バックパックに入る・売れる）。拠点のチェストにしまうまでは、死ぬと失う。
/// 止め方: <c>SanctumPartDropRules.Enabled = false</c>
/// </summary>
public static class SanctumPartDropRules
{
    public static bool Enabled = true;
    /// <summary>ふつうの宝箱から、1 つの層で出る回数の上限。</summary>
    public static int MaxPerFloor = 3;
    /// <summary>レア壺を割った時に素材が出る割合。</summary>
    public static float RarePotChance = 0.5f;
    public static int MaterialChestRollsMin = 3;
    public static int MaterialChestRollsMax = 5;

    /// <summary>抽選の表。重みが大きいほど出やすい。bundle は 1 回で出る数の上限。</summary>
    public static readonly (string id, float weight, int bundle)[] Table =
    {
        ("wood", 30f, 2),
        ("cloth", 30f, 2),
        ("screw", 20f, 2),
        ("iron", 20f, 2),
        ("gear", 8f, 1),
        ("fine_cloth", 5f, 1),
    };

    /// <summary>
    /// 拠点に最初から落ちている素材（数え方用）。<see cref="WantedParts"/> が「まだ拾っていない分」を持っている扱いにする。
    /// </summary>
    static readonly (string materialId, string pickupId, int amount)[] HubPickups =
    {
        ("wood", "start_wood", 2),
        ("cloth", "start_cloth", 1),
    };

    static int WaitingInHub(string materialId)
    {
        int n = 0;
        foreach (var h in HubPickups)
            if (h.materialId == materialId && !SanctumProgressStore.IsCollected(h.pickupId))
                n += h.amount;
        return n;
    }

    static int s_floorKey = int.MinValue;
    static int s_droppedThisFloor;

    /// <summary>ふつうの宝箱から出る割合（レア度ごと）。</summary>
    public static float ChanceFor(ItemRarity rarity)
    {
        switch (rarity)
        {
            case ItemRarity.Legendary: return 1f;
            case ItemRarity.Epic: return 0.85f;
            case ItemRarity.Rare: return 0.7f;
            case ItemRarity.Uncommon: return 0.5f;
            default: return 0.35f;
        }
    }

    /// <summary>表から 1 つ引く。</summary>
    public static bool Roll(out string id, out int count)
    {
        id = null; count = 0;
        float total = 0f;
        foreach (var e in Table) total += e.weight;
        if (total <= 0f) return false;
        float r = Random.value * total;
        var chosen = Table[Table.Length - 1];
        foreach (var e in Table)
        {
            r -= e.weight;
            if (r <= 0f) { chosen = e; break; }
        }
        id = chosen.id;
        count = Random.Range(1, Mathf.Max(1, chosen.bundle) + 1);
        return WorldDropPrefabResolver.ResolveByItemId(id) != null;   // 道具がまだ作られていなければ出さない
    }

    static void SpawnRolls(Transform source, int rolls, LootBurstDropSpawner.Settings settings)
    {
        var entries = new List<LootBurstDropSpawner.DropEntry>();
        for (int i = 0; i < rolls; i++)
            if (Roll(out string id, out int count))
                entries.Add(new LootBurstDropSpawner.DropEntry { itemId = id, count = count, spawnChance = 1f });
        if (entries.Count > 0)
            LootBurstDropSpawner.SpawnBurst(source, entries.ToArray(), settings);
    }

    static bool InDungeon(out DungeonRunController run)
    {
        run = DungeonRunController.FindActive();
        return run != null;   // 拠点など、ダンジョンの外では出さない
    }

    /// <summary>ふつうの宝箱が中身を出した直後に呼ぶ（上乗せ）。</summary>
    public static void OnChestOpened(Transform chest, ItemRarity rarity, LootBurstDropSpawner.Settings settings)
    {
        if (!Enabled || chest == null || !InDungeon(out DungeonRunController run))
            return;

        int key = unchecked(run.GetInstanceID() * 397 + run.CurrentDepth);
        if (key != s_floorKey)
        {
            s_floorKey = key;
            s_droppedThisFloor = 0;
        }
        if (s_droppedThisFloor >= MaxPerFloor || Random.value > ChanceFor(rarity))
            return;

        SpawnRolls(chest, 1, settings);
        s_droppedThisFloor++;
    }

    /// <summary>素材箱を開けた時に呼ぶ。中身は素材だけ。</summary>
    public static void OnMaterialChestOpened(Transform chest, LootBurstDropSpawner.Settings settings)
    {
        if (!Enabled || chest == null)
            return;
        SpawnRolls(chest, Random.Range(MaterialChestRollsMin, MaterialChestRollsMax + 1), settings);
    }

    /// <summary>レア壺が割れた時に呼ぶ。</summary>
    public static void OnRarePotBroken(Transform pot)
    {
        if (!Enabled || pot == null || !InDungeon(out _) || Random.value > RarePotChance)
            return;
        LootBurstDropSpawner.Settings settings = LootBurstDropSpawner.Settings.Default;
        settings.spawnLocalOffset = new Vector3(0f, 0.35f, 0f);
        SpawnRolls(pot, 1, settings);
    }

    /// <summary>
    /// いま拠点でほしい素材（足りない数ぶん、同じ ID を重ねて入れる）。抽選には使っていない（調べ物・表示用）。
    /// 設備ごとに、次の段階で足りない物。次の段階がそろっていれば、その先の段階を見る。
    /// <paramref name="alreadyDropped"/> は、この層でもう落とした物（まだ拾われていないかもしれないので、持っている扱いにする）。
    /// </summary>
    public static List<string> WantedParts(List<string> alreadyDropped = null)
    {
        var result = new List<string>();
        var pending = new Dictionary<string, int>();
        if (alreadyDropped != null)
            foreach (string d in alreadyDropped)
            {
                pending.TryGetValue(d, out int n);
                pending[d] = n + 1;
            }

        // 前の段階で使う予定の数を引いていく（同じ部品が別の設備・別の段階でも要る時に、数え間違えない）
        var reserved = new Dictionary<string, int>();
        foreach (SanctumStationDefinition def in SanctumCatalog.All)
        {
            if (def == null || def.stages == null || !SanctumService.IsUnlocked(def))
                continue;
            int level = SanctumProgressStore.GetLevel(def.stationId);
            for (int s = level + 1; s < def.stages.Length; s++)
            {
                var stage = def.stages[s];
                if (stage == null || stage.materials == null || stage.materials.Length == 0)
                    continue;

                bool missingHere = false;
                foreach (var m in stage.materials)
                {
                    if (m == null || string.IsNullOrEmpty(m.id) || m.id == SanctumProgressStore.ShardMaterialId)
                        continue;
                    reserved.TryGetValue(m.id, out int used);
                    pending.TryGetValue(m.id, out int onFloor);
                    int waitingInHub = WaitingInHub(m.id);
                    int have = SanctumInventory.Count(m.id) + onFloor + waitingInHub - used;
                    int lack = m.count - Mathf.Max(0, have);
                    reserved[m.id] = used + m.count;
                    for (int i = 0; i < lack; i++)
                    {
                        result.Add(m.id);
                        missingHere = true;
                    }
                }
                // 足りない段階が見つかったら、その設備はそこまで（先の段階の物を先に出さない）
                if (missingHere)
                    break;
            }
        }
        return result;
    }
}
