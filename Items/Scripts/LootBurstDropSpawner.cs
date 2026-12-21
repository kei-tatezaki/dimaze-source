using System;
using UnityEngine;

/// <summary>
/// 敵死亡・宝箱などで共通する、はじけて飛ぶドロップ生成。
/// </summary>
public static class LootBurstDropSpawner
{
    [Serializable]
    public class DropEntry
    {
        [Tooltip("DropItem_* プレハブ（WorldDroppedItem 付き）")]
        public GameObject dropPrefab;
        [Tooltip("dropPrefab 未設定時のみ。コードから追加する用途向け")]
        public string itemId;
        [Tooltip("敵ドロップ: 1 回ごとの出現率。宝箱連鎖: 何が出るかの重み（相対確率）。")]
        [Min(1)] public int count = 1;
        [Range(0f, 1f)] public float spawnChance = 1f;

        [Tooltip("ON: 下の rarity で固定する。OFF: 層の深さに応じて抽選する（武器のみ）")]
        public bool useFixedRarity;
        [Tooltip("useFixedRarity が ON のときに使うレア度")]
        public ItemRarity rarity = ItemRarity.Common;
        [Tooltip("個体値 0〜100。-1 なら毎回ランダムに引く")]
        [Range(-1, 100)] public int rarityRoll = -1;
    }

    public const int MaxChainedDrops = 64;

    // --- 壁抜け防止 ---
    // 壁際で敵を倒すと、初速が強すぎて薄い壁コライダーを貫通したり隙間から外へ出る。
    // 生成位置と初速の段階で壁を避けておき、抜けた場合は WorldDroppedItem 側が引き戻す。
    // プレハブごとの設定値より強い初速は、ここで一律に頭打ちにする。
    const float MaxBurstHorizontalSpeed = 3.2f;
    const float MaxBurstUpwardSpeed = 4.6f;
    const float WallProbeRadius = 0.16f;
    const float WallClearance = 0.28f;

    [Serializable]
    public struct Settings
    {
        public Vector3 spawnLocalOffset;
        public float multiDropScatterRadius;
        public float burstHorizontalMin;
        public float burstHorizontalMax;
        public float burstUpwardMin;
        public float burstUpwardMax;

        public static Settings Default => new()
        {
            spawnLocalOffset = new Vector3(0f, 0.85f, 0f),
            multiDropScatterRadius = 0.35f,
            burstHorizontalMin = 1.4f,
            burstHorizontalMax = 3.0f,
            burstUpwardMin = 2.8f,
            burstUpwardMax = 4.4f,
        };
    }

    public static void SpawnBurst(
        Transform source,
        DropEntry[] drops,
        Settings settings,
        Transform parent = null,
        int rarityDepthBonus = 0)
    {
        if (source == null || drops == null || drops.Length == 0)
            return;

        Transform lootParent = parent != null ? parent : DungeonRunLootRoot.Resolve(source);
        Vector3 origin = source.TransformPoint(settings.spawnLocalOffset);
        int sourceEnemyLevel = ResolveSourceEnemyLevel(source);
        int depth = WeaponRarityRules.ResolveCurrentDepth(source);

        for (int i = 0; i < drops.Length; i++)
        {
            DropEntry entry = drops[i];
            if (entry == null)
                continue;

            // ここで無言 continue すると「何も落ちないがログも出ない」状態になり原因が追えない。
            if (ResolveEntryPrefab(entry) == null)
            {
                Debug.LogWarning(
                    "[LootBurstDropSpawner] ドロップ用プレハブを解決できませんでした: " +
                    $"itemId='{entry.itemId}' / dropPrefab={(entry.dropPrefab != null ? entry.dropPrefab.name : "null")}",
                    source);
                continue;
            }

            if (entry.spawnChance < 1f && UnityEngine.Random.value > entry.spawnChance)
                continue;

            int count = Mathf.Max(1, entry.count);
            for (int n = 0; n < count; n++)
                SpawnOne(entry, origin, settings, n, count, lootParent, sourceEnemyLevel, depth, rarityDepthBonus);
        }
    }

    /// <summary>
    /// 宝箱向け。最低 1 個は必ず出し、重み抽選 → 連続抽選を外れるまで繰り返す。
    /// </summary>
    public static void SpawnChainedBurst(
        Transform source,
        DropEntry[] drops,
        float continueChance,
        Settings settings,
        Transform parent = null,
        int rarityDepthBonus = 0,
        ItemRarity minWeaponRarity = ItemRarity.Common)
    {
        if (source == null || drops == null || drops.Length == 0)
            return;

        if (!TryBuildWeightedPool(drops, out DropEntry[] pool, out float[] weights))
            return;

        Transform lootParent = parent != null ? parent : DungeonRunLootRoot.Resolve(source);
        Vector3 origin = source.TransformPoint(settings.spawnLocalOffset);
        int depth = WeaponRarityRules.ResolveCurrentDepth(source);
        int scatterIndex = 0;
        int chainStep = 0;

        do
        {
            DropEntry picked = PickWeighted(pool, weights);
            if (picked == null)
                break;

            int count = Mathf.Max(1, picked.count);
            for (int n = 0; n < count; n++)
            {
                SpawnOne(picked, origin, settings, scatterIndex, scatterIndex + 1, lootParent, 1, depth, rarityDepthBonus, minWeaponRarity);
                scatterIndex++;
            }

            chainStep++;
        }
        while (chainStep < MaxChainedDrops && UnityEngine.Random.value <= Mathf.Clamp01(continueChance));
    }

    /// <summary>
    /// 宝箱向け・<b>レア度を先に引く</b>版。
    ///
    /// ■ 今までとの違い
    /// 旧: アイテムを重みで引く → それが武器ならレア度を引く。
    ///     レア度が武器の付属品なので、「金の宝箱」と中身のレア度が別々に転がっていた。
    /// 新: まずレア度を 1 つ引く → <b>そのレア度に登録された品</b>から引く。
    ///     金を引いたらレジェンダリーの枠から出るので、箱の見た目と中身が最初から噛み合う。
    ///     消耗品を上位の枠に入れなければ、上位ほど武器が出るのも表だけで決まる。
    ///
    /// ■ 引き方
    /// レア度の重みは <see cref="WeaponRarityRules.GetWeight"/>。
    /// 下限は宝箱のレア度（銀の箱からコモンは出ない）、深い層ほど上位が出る。
    /// 引いたレア度はそのまま武器に載せる（枠と持ち物のレア度がずれない）。
    /// </summary>
    /// <param name="tiers">レア度ごとの登録表。<c>null</c> の段はひとつ下の段で代用する。</param>
    /// <summary>
    /// 何が出るかを<b>先に決めておく</b>ための、1 個ぶんの抽選結果。
    /// 宝箱は中身を出す前に口をレア度の色で光らせるので、
    /// 光る時点で『実際に出る品』が決まっていないと、色と中身が食い違う
    /// （白い宝箱が白く光ったのに緑の武器が出る）。自分の指摘・2026-09-24。
    /// </summary>
    public sealed class PlannedDrop
    {
        public DropEntry Entry;
        public ItemRarity Rarity;
    }

    /// <summary>
    /// 出すものを先に引いておく。まだ何も生成しない。
    /// 引き方は <see cref="SpawnPlannedBurst"/> の説明を参照。
    /// </summary>
    public static System.Collections.Generic.List<PlannedDrop> PlanChainedBurstByRarity(
        Transform source,
        System.Func<ItemRarity, DropEntry[]> tiers,
        float continueChance,
        ItemRarity chestRarity,
        int rarityDepthBonus)
    {
        var plan = new System.Collections.Generic.List<PlannedDrop>();
        if (source == null || tiers == null)
            return plan;

        int depth = WeaponRarityRules.ResolveCurrentDepth(source);

        // 層の修飾（ディムグリフ）はここでも効かせる。旧経路と条件を揃えるため。
        ItemRarity floor = LayerRunState.Raise(
            WeaponRarityRules.Clamp(chestRarity), LayerRunState.DropWeaponMinRarity);
        int effectiveDepth = Mathf.Max(0, depth)
            + Mathf.Max(0, rarityDepthBonus + LayerRunState.DropRarityDepthBonus);

        int chainStep = 0;
        do
        {
            ItemRarity rolled = RollRarity(floor, effectiveDepth);

            if (!TryResolveTier(tiers, rolled, out DropEntry[] pool, out float[] weights))
                break;

            DropEntry picked = PickWeighted(pool, weights);
            if (picked == null)
                break;

            // 引いたレア度を武器に載せる。枠と中身をずらさないため、ここで固定扱いにする。
            plan.Add(new PlannedDrop { Entry = WithRarity(picked, rolled), Rarity = rolled });
            chainStep++;
        }
        while (chainStep < MaxChainedDrops && UnityEngine.Random.value <= Mathf.Clamp01(continueChance));

        return plan;
    }

    /// <summary>
    /// <see cref="PlanChainedBurstByRarity"/> で決めた中身を実際に出す。
    ///
    /// ■ 引き方（宝箱向け・レア度を先に引く）
    /// 旧: アイテムを重みで引く → それが武器ならレア度を引く。
    ///     レア度が武器の付属品なので、「金の宝箱」と中身のレア度が別々に転がっていた。
    /// 新: まずレア度を 1 つ引く → <b>そのレア度に登録された品</b>から引く。
    ///     金を引いたらレジェンダリーの枠から出るので、箱の見た目と中身が最初から噛み合う。
    ///
    /// レア度の重みは <see cref="WeaponRarityRules.GetWeight"/>。
    /// 下限は宝箱のレア度（銀の箱からコモンは出ない）、深い層ほど上位が出る。
    /// </summary>
    public static void SpawnPlannedBurst(
        Transform source,
        System.Collections.Generic.List<PlannedDrop> plan,
        Settings settings,
        Transform parent,
        int rarityDepthBonus)
    {
        if (source == null || plan == null || plan.Count == 0)
            return;

        Transform lootParent = parent != null ? parent : DungeonRunLootRoot.Resolve(source);
        Vector3 origin = source.TransformPoint(settings.spawnLocalOffset);
        int depth = WeaponRarityRules.ResolveCurrentDepth(source);
        int scatterIndex = 0;

        for (int i = 0; i < plan.Count; i++)
        {
            PlannedDrop step = plan[i];
            if (step == null || step.Entry == null)
                continue;

            int count = Mathf.Max(1, step.Entry.count);
            for (int n = 0; n < count; n++)
            {
                SpawnOne(step.Entry, origin, settings, scatterIndex, scatterIndex + 1, lootParent,
                         1, depth, rarityDepthBonus, step.Rarity);
                scatterIndex++;
            }
        }
    }

    /// <summary>
    /// 引いた中で<b>いちばん高い</b>レア度。宝箱の口をこの色で光らせる。
    /// 複数出るときは、いちばん良い品に合わせて光らせたほうが嬉しい。
    /// </summary>
    public static ItemRarity ResolveBestRarity(
        System.Collections.Generic.List<PlannedDrop> plan, ItemRarity fallback)
    {
        if (plan == null || plan.Count == 0)
            return fallback;

        ItemRarity best = ResolveShownRarity(plan[0]);
        for (int i = 1; i < plan.Count; i++)
        {
            ItemRarity shown = ResolveShownRarity(plan[i]);
            if (shown > best)
                best = shown;
        }

        return best;
    }

    /// <summary>
    /// その品が<b>実際に見せる</b>レア度。宝箱の口の色はこれで決める。
    ///
    /// 引いたレア度（<see cref="PlannedDrop.Rarity"/>）が品に載るのは武器だけ。
    /// 回復ポーションや細胞は、アンコモンの枠から出ても品そのものはコモンなので、
    /// 引いたレア度で光らせると「緑に光ったのにただのポーション」になる（2026-09-24）。
    /// 品が分からないときは従来どおり引いたレア度を使う。
    /// </summary>
    static ItemRarity ResolveShownRarity(PlannedDrop step)
    {
        if (step == null)
            return ItemRarity.Common;

        ItemData data = ResolveEntryItemData(step.Entry);
        if (data == null || WeaponRarityRules.SupportsRarity(data) || MagicStoneRules.UsesRarityTiers(data))
            return step.Rarity;

        return data.rarity;
    }

    static ItemData ResolveEntryItemData(DropEntry entry)
    {
        if (entry == null)
            return null;

        GameObject prefab = ResolveEntryPrefab(entry);
        WorldDroppedItem dropped = prefab != null ? prefab.GetComponent<WorldDroppedItem>() : null;
        ItemData data = dropped != null ? dropped.ResolveItemDataRef() : null;
        if (data != null)
            return data;

        string id = dropped != null ? dropped.ItemId : entry.itemId;
        if (string.IsNullOrEmpty(id))
            return null;

        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? box.GetItemData(id) : null;
    }

    /// <summary>抽選と生成をまとめて行う旧来の入口。宝箱以外はこちらで足りる。</summary>
    public static void SpawnChainedBurstByRarity(
        Transform source,
        System.Func<ItemRarity, DropEntry[]> tiers,
        float continueChance,
        Settings settings,
        Transform parent,
        ItemRarity chestRarity,
        int rarityDepthBonus)
    {
        var plan = PlanChainedBurstByRarity(source, tiers, continueChance, chestRarity, rarityDepthBonus);
        SpawnPlannedBurst(source, plan, settings, parent, rarityDepthBonus);
    }

    /// <summary>下限より上のレア度を、深さの重みで 1 つ引く。</summary>
    static ItemRarity RollRarity(ItemRarity floor, int effectiveDepth)
    {
        float total = 0f;
        for (ItemRarity r = floor; r <= WeaponRarityRules.MaxRarity; r++)
            total += WeaponRarityRules.GetWeight(r, effectiveDepth);

        if (total <= 0f)
            return floor;

        float roll = UnityEngine.Random.value * total;
        float acc = 0f;
        for (ItemRarity r = floor; r <= WeaponRarityRules.MaxRarity; r++)
        {
            acc += WeaponRarityRules.GetWeight(r, effectiveDepth);
            if (roll <= acc)
                return r;
        }

        return floor;
    }

    /// <summary>
    /// その段の表を取り出す。空の段は 1 つずつ下って代用し、それも無ければ上へ探す。
    /// 表の作りかけで「何も出ない宝箱」にならないようにするための保険。
    /// </summary>
    static bool TryResolveTier(System.Func<ItemRarity, DropEntry[]> tiers, ItemRarity rarity,
                               out DropEntry[] pool, out float[] weights)
    {
        for (ItemRarity r = rarity; r >= ItemRarity.Common; r--)
            if (TryBuildWeightedPool(tiers(r), out pool, out weights))
                return true;

        for (ItemRarity r = rarity; r <= WeaponRarityRules.MaxRarity; r++)
            if (TryBuildWeightedPool(tiers(r), out pool, out weights))
                return true;

        pool = null;
        weights = null;
        return false;
    }

    /// <summary>引いたレア度を固定で持たせた複製を返す（元の登録表は書き換えない）。</summary>
    static DropEntry WithRarity(DropEntry source, ItemRarity rarity) =>
        new()
        {
            dropPrefab = source.dropPrefab,
            itemId = source.itemId,
            count = source.count,
            spawnChance = source.spawnChance,
            useFixedRarity = true,
            rarity = rarity,
            rarityRoll = source.rarityRoll,
        };

    static bool TryBuildWeightedPool(DropEntry[] drops, out DropEntry[] pool, out float[] weights)
    {
        // その段の表が未設定（null）のことがある → 空として扱う（宝箱で NullReferenceException・2026-11-13 見回り）
        if (drops == null)
        {
            pool = null;
            weights = null;
            return false;
        }
        int validCount = 0;
        for (int i = 0; i < drops.Length; i++)
        {
            DropEntry entry = drops[i];
            if (entry != null && ResolveEntryPrefab(entry) != null)
                validCount++;
        }

        if (validCount == 0)
        {
            pool = null;
            weights = null;
            return false;
        }

        pool = new DropEntry[validCount];
        weights = new float[validCount];
        int write = 0;

        for (int i = 0; i < drops.Length; i++)
        {
            DropEntry entry = drops[i];
            if (entry == null || ResolveEntryPrefab(entry) == null)
                continue;

            pool[write] = entry;
            weights[write] = Mathf.Max(0.0001f, entry.spawnChance);
            write++;
        }

        return true;
    }

    static DropEntry PickWeighted(DropEntry[] pool, float[] weights)
    {
        if (pool == null || pool.Length == 0)
            return null;

        float total = 0f;
        for (int i = 0; i < weights.Length; i++)
            total += weights[i];

        float roll = UnityEngine.Random.value * total;
        float cumulative = 0f;

        for (int i = 0; i < pool.Length; i++)
        {
            cumulative += weights[i];
            if (roll <= cumulative)
                return pool[i];
        }

        return pool[pool.Length - 1];
    }

    static GameObject ResolveEntryPrefab(DropEntry entry)
    {
        if (entry == null)
            return null;

        if (entry.dropPrefab != null)
        {
            GameObject fromPrefab = WorldDropPrefabResolver.ResolveDropPrefab(entry.dropPrefab);
            if (fromPrefab != null)
                return fromPrefab;
        }

        if (!string.IsNullOrEmpty(entry.itemId))
            return WorldDropPrefabResolver.ResolveByItemId(entry.itemId);

        return null;
    }

    static void SpawnOne(
        DropEntry entry,
        Vector3 origin,
        Settings settings,
        int index,
        int totalCount,
        Transform parent,
        int sourceEnemyLevel = 1,
        int depth = 0,
        int rarityDepthBonus = 0,
        ItemRarity minWeaponRarity = ItemRarity.Common)
    {
        GameObject dropPrefab = ResolveEntryPrefab(entry);
        if (dropPrefab == null)
            return;

        Vector3 scatter = ResolveScatter(settings.multiDropScatterRadius, index, totalCount);
        Vector3 spawnPos = ResolveSafeSpawnPosition(origin, origin + scatter);

        GameObject instance = VfxPrefabUtility.Instantiate(dropPrefab, spawnPos, Quaternion.identity);
        if (instance == null)
            return;

        if (parent != null)
            instance.transform.SetParent(parent, true);

        // WorldDroppedItem はプレハブ「ルート」に必要。子に付いていると拾えないので気付けるようにする。
        WorldDroppedItem droppedItem = instance.GetComponent<WorldDroppedItem>();
        if (droppedItem == null)
        {
            Debug.LogWarning(
                $"[LootBurstDropSpawner] {dropPrefab.name} のルートに WorldDroppedItem がありません。" +
                "拾えないドロップになるため破棄します。",
                dropPrefab);
            UnityEngine.Object.Destroy(instance);
            return;
        }

        ApplyMagicStoneLevelFromEnemy(droppedItem, sourceEnemyLevel);
        ApplyWeaponRarity(droppedItem, entry, depth, rarityDepthBonus, minWeaponRarity);
        ApplyMagicStoneRarity(droppedItem, entry, depth, rarityDepthBonus, minWeaponRarity);
        droppedItem.LaunchDrop(BuildBurstVelocity(spawnPos, origin, settings));
    }

    /// <summary>敵レベル機能は廃止。魔石は常に Lv1。</summary>
    static int ResolveSourceEnemyLevel(Transform source) => 1;

    /// <summary>
    /// 武器ドロップにレア度を載せる。
    /// entry.useFixedRarity なら固定、そうでなければ層の深さに応じて抽選する。
    /// </summary>
    static void ApplyWeaponRarity(WorldDroppedItem droppedItem, DropEntry entry, int depth, int rarityDepthBonus,
                                  ItemRarity minWeaponRarity = ItemRarity.Common)
    {
        if (droppedItem == null || entry == null)
            return;

        // プレハブ側の ItemData を優先する。
        // ItemBox.itemDataList への登録漏れ（例: mushroom_sword）があると、
        // ItemBox 経由の解決だけでは null になりレア度が付かなくなる。
        ItemData data = droppedItem.ResolveItemDataRef();
        if (data == null)
        {
            ItemBox box = ItemBox.ResolveInstance();
            data = box != null ? box.GetItemData(droppedItem.ItemId) : null;
        }

        if (!WeaponRarityRules.SupportsRarity(data))
            return;

        // 層の修飾（ディムグリフ「淘汰」「鉱脈」）と、コモンを出さない全体の下限をここで足す
        ItemRarity floor = LayerRunState.Raise(minWeaponRarity, LayerRunState.DropWeaponMinRarity);
        int layerBonus = rarityDepthBonus + LayerRunState.DropRarityDepthBonus;

        ItemRarity rarity = entry.useFixedRarity
            ? WeaponRarityRules.Clamp(entry.rarity)
            : WeaponRarityRules.Roll(data, depth, layerBonus, floor);

        // 個体値は同じレア度の中でのばらつき。-1 指定なら毎回引き直す。
        int roll = entry.rarityRoll >= 0
            ? WeaponRarityRules.ClampRoll(entry.rarityRoll)
            : WeaponRarityRules.RollVariance();

        droppedItem.ConfigureWeaponRarity(rarity, roll);
    }

    /// <summary>
    /// レア度付きの魔石（Banja鉱石）にレア度を載せる。抽選の考え方は武器と同じ
    /// （固定指定があればそれ、無ければ層の深さで引く。宝箱などの下限も効く）。
    /// </summary>
    static void ApplyMagicStoneRarity(WorldDroppedItem droppedItem, DropEntry entry, int depth, int rarityDepthBonus,
                                      ItemRarity minRarity)
    {
        if (droppedItem == null || entry == null)
            return;

        ItemData data = droppedItem.ResolveItemDataRef();
        if (data == null)
        {
            ItemBox box = ItemBox.ResolveInstance();
            data = box != null ? box.GetItemData(droppedItem.ItemId) : null;
        }

        if (!MagicStoneRules.UsesRarityTiers(data))
            return;

        ItemRarity floor = LayerRunState.Raise(minRarity, LayerRunState.DropWeaponMinRarity);
        int layerBonus = rarityDepthBonus + LayerRunState.DropRarityDepthBonus;

        ItemRarity rarity = entry.useFixedRarity
            ? WeaponRarityRules.Clamp(entry.rarity)
            : MagicStoneRules.RollRarity(depth, layerBonus, floor);

        droppedItem.ConfigureMagicStoneRarity(rarity);
    }

    static void ApplyMagicStoneLevelFromEnemy(WorldDroppedItem droppedItem, int enemyLevel)
    {
        if (droppedItem == null)
            return;

        if (!MagicStoneRules.IsMagicStoneId(droppedItem.ItemId))
            return;

        droppedItem.ConfigureMagicStonePickupLevel(MagicStoneRules.LevelFromEnemyLevel(enemyLevel));
    }

    static Vector3 ResolveScatter(float multiDropScatterRadius, int index, int totalCount)
    {
        if (multiDropScatterRadius <= 0f)
            return Vector3.zero;

        if (totalCount > 1)
        {
            float t = index / (float)totalCount;
            float angle = t * Mathf.PI * 2f + UnityEngine.Random.Range(-0.4f, 0.4f);
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * multiDropScatterRadius;
        }

        Vector2 disk = UnityEngine.Random.insideUnitCircle * multiDropScatterRadius;
        return new Vector3(disk.x, 0f, disk.y);
    }

    static Vector3 BuildBurstVelocity(Vector3 spawnPos, Vector3 origin, Settings settings)
    {
        float horizontal = UnityEngine.Random.Range(
            Mathf.Min(settings.burstHorizontalMin, settings.burstHorizontalMax),
            Mathf.Max(settings.burstHorizontalMin, settings.burstHorizontalMax));
        float upward = UnityEngine.Random.Range(
            Mathf.Min(settings.burstUpwardMin, settings.burstUpwardMax),
            Mathf.Max(settings.burstUpwardMin, settings.burstUpwardMax));

        Vector3 outward = spawnPos - origin;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.0001f)
        {
            float azimuth = UnityEngine.Random.Range(0f, 360f) * Mathf.Deg2Rad;
            outward = new Vector3(Mathf.Sin(azimuth), 0f, Mathf.Cos(azimuth));
        }

        outward.Normalize();

        horizontal = Mathf.Min(horizontal, MaxBurstHorizontalSpeed);
        upward = Mathf.Min(upward, MaxBurstUpwardSpeed);

        return ClampVelocityToWalls(spawnPos, outward * horizontal + Vector3.up * upward);
    }

    /// <summary>散らばり位置が壁の中／向こう側になっていたら手前へ寄せる。</summary>
    static Vector3 ResolveSafeSpawnPosition(Vector3 origin, Vector3 desired)
    {
        Vector3 delta = desired - origin;
        float distance = delta.magnitude;
        if (distance < 0.001f)
            return desired;

        Vector3 direction = delta / distance;
        if (Physics.SphereCast(
                origin,
                WallProbeRadius,
                direction,
                out RaycastHit hit,
                distance,
                WorldDroppedItem.DropBlockerMask,
                QueryTriggerInteraction.Ignore)
            && hit.normal.y < WorldDroppedItem.FloorNormalThreshold)
        {
            return origin + direction * Mathf.Max(0f, hit.distance - WallClearance);
        }

        return desired;
    }

    /// <summary>
    /// 放物線の着地予測点が壁の向こうになるなら、水平初速を壁の手前で止まる強さまで落とす。
    /// 演出の勢いは残しつつ、壁際でも部屋の中に落ちる。
    /// </summary>
    static Vector3 ClampVelocityToWalls(Vector3 spawnPos, Vector3 velocity)
    {
        Vector3 horizontal = new Vector3(velocity.x, 0f, velocity.z);
        float speed = horizontal.magnitude;
        if (speed < 0.01f)
            return velocity;

        Vector3 direction = horizontal / speed;

        float gravity = Mathf.Abs(Physics.gravity.y);
        if (gravity < 0.01f)
            gravity = 9.81f;

        // 生成高さ（おおよそ 0.85m）ぶん余分に落ちる想定で滞空時間を見積もる。
        const float AssumedDropHeight = 0.85f;
        float flightTime = (velocity.y + Mathf.Sqrt(velocity.y * velocity.y + 2f * gravity * AssumedDropHeight)) / gravity;
        float travel = speed * flightTime;
        if (travel < 0.01f)
            return velocity;

        if (!Physics.SphereCast(
                spawnPos,
                WallProbeRadius,
                direction,
                out RaycastHit hit,
                travel + WallClearance,
                WorldDroppedItem.DropBlockerMask,
                QueryTriggerInteraction.Ignore))
        {
            return velocity;
        }

        // 床や坂は無視。壁だけを対象にする。
        if (hit.normal.y >= WorldDroppedItem.FloorNormalThreshold)
            return velocity;

        float allowed = Mathf.Max(0f, hit.distance - WallClearance);
        if (allowed >= travel)
            return velocity;

        float scaled = allowed / flightTime;
        horizontal = direction * scaled;
        return new Vector3(horizontal.x, velocity.y, horizontal.z);
    }

    public static void DrawGizmos(Transform source, Settings settings)
    {
        if (source == null)
            return;

        Gizmos.color = new Color(1f, 0.82f, 0.15f, 0.85f);
        Vector3 origin = Application.isPlaying
            ? source.TransformPoint(settings.spawnLocalOffset)
            : source.TransformPoint(settings.spawnLocalOffset);
        Gizmos.DrawWireSphere(origin, 0.12f);

        if (settings.multiDropScatterRadius > 0f)
        {
            Gizmos.color = new Color(1f, 0.82f, 0.15f, 0.35f);
            Gizmos.DrawWireSphere(origin, settings.multiDropScatterRadius);
        }
    }
}
