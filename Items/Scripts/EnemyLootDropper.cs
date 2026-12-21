using System;
using UnityEngine;

/// <summary>
/// 敵死亡時にドロップを原神風にはじけて飛ばす。
/// </summary>
[DisallowMultipleComponent]
public class EnemyLootDropper : MonoBehaviour
{
    [Serializable]
    public class DropEntry
    {
        public GameObject dropPrefab;
        public string itemId;
        [Min(1)] public int count = 1;
        [Range(0f, 1f)] public float spawnChance = 1f;

        [Tooltip("ON: 下の rarity で固定する。OFF: 層の深さに応じて抽選する（武器のみ）")]
        public bool useFixedRarity;
        [Tooltip("useFixedRarity が ON のときに使うレア度")]
        public ItemRarity rarity = ItemRarity.Common;
        [Tooltip("個体値 0〜100。-1 なら毎回ランダムに引く")]
        [Range(-1, 100)] public int rarityRoll = -1;

        [Tooltip("ON: 敵のレア度による個数の倍増（MultiplyDropCounts）を受けない。"
                 + "スクロールのように『1 体 1 枚』で決めている物に使う（2026-10-12）")]
        public bool ignoreRarityMultiplier;
    }

    [SerializeField] DropEntry[] drops = Array.Empty<DropEntry>();

    [Header("生成位置")]
    [SerializeField] Vector3 spawnLocalOffset = new Vector3(0f, 0.85f, 0f);
    [Tooltip("複数個を同時に出すときの水平ばらつき（m）")]
    [SerializeField, Min(0f)] float multiDropScatterRadius = 0.35f;

    [Header("はじけて飛び出す初速")]
    [SerializeField, Min(0f)] float burstHorizontalMin = 1.8f;
    [SerializeField, Min(0f)] float burstHorizontalMax = 4.8f;
    [SerializeField, Min(0f)] float burstUpwardMin = 3.2f;
    [SerializeField, Min(0f)] float burstUpwardMax = 6.5f;

    Health health;
    bool dropped;

    void Awake()
    {
        health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>();
        if (health != null)
            health.OnDeath.AddListener(OnEnemyDeath);
        MaterialDropRules.Apply(this);   // 素材（ゴロツキの殻・ウィザードの杖）を足す（2026-11-13）
    }

    void OnDestroy()
    {
        if (health != null)
            health.OnDeath.RemoveListener(OnEnemyDeath);
    }

    void OnEnemyDeath()
    {
        // 持っている武器のレア度は死ぬまでに変わりうる（精鋭の下限・装備の差し替え）。
        // 落とす直前に、いま持っている武器へ合わせ直す。
        if (!dropped)
            EnemyWeaponLootUtility.ApplyEquippedWeaponDrop(gameObject);

        if (dropped || drops == null || drops.Length == 0)
            return;

        dropped = true;
        LootBurstDropSpawner.SpawnBurst(transform, ConvertDrops(drops), BuildSettings());
    }

    /// <summary>装備武器などを死亡ドロップへ追加（同一 itemId は二重登録しない）。</summary>
    public bool EnsureDropItemId(
        string itemId,
        int count = 1,
        float spawnChance = 1f,
        bool useFixedRarity = false,
        ItemRarity rarity = ItemRarity.Common,
        int rarityRoll = -1)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        count = Mathf.Max(1, count);
        spawnChance = Mathf.Clamp01(spawnChance);

        if (drops != null)
        {
            for (int i = 0; i < drops.Length; i++)
            {
                DropEntry entry = drops[i];
                if (entry != null && entry.itemId == itemId)
                {
                    // 既に登録済み（プレハブに最初から入っている等）でも、レア度固定の指定が来たら上書きする。
                    // 上書きしないと、持っている武器と無関係に死亡時の抽選で落ちる
                    // （レジェンダリーの剣を持っていたのにアンコモンが落ちる。2026-09-24 Banja）。
                    if (!useFixedRarity)
                        return false;
                    entry.useFixedRarity = true;
                    entry.rarity = rarity;
                    entry.rarityRoll = rarityRoll;
                    return true;
                }
            }
        }

        var next = new DropEntry[drops == null ? 1 : drops.Length + 1];
        if (drops != null)
            System.Array.Copy(drops, next, drops.Length);

        next[next.Length - 1] = new DropEntry
        {
            itemId = itemId,
            count = count,
            spawnChance = spawnChance,
            useFixedRarity = useFixedRarity,
            rarity = rarity,
            rarityRoll = rarityRoll,
        };
        drops = next;
        return true;
    }

    /// <summary>装備武器などを死亡ドロップへ追加（同一 prefab は二重登録しない）。</summary>
    public bool EnsureDropPrefab(GameObject dropPrefab, int count = 1, float spawnChance = 1f)
    {
        if (dropPrefab == null)
            return false;

        count = Mathf.Max(1, count);
        spawnChance = Mathf.Clamp01(spawnChance);

        if (drops != null)
        {
            for (int i = 0; i < drops.Length; i++)
            {
                DropEntry entry = drops[i];
                if (entry != null && entry.dropPrefab == dropPrefab)
                    return false;
            }
        }

        var next = new DropEntry[drops == null ? 1 : drops.Length + 1];
        if (drops != null)
            System.Array.Copy(drops, next, drops.Length);

        next[next.Length - 1] = new DropEntry
        {
            dropPrefab = dropPrefab,
            count = count,
            spawnChance = spawnChance,
        };
        drops = next;
        return true;
    }

    /// <summary>
    /// ドロップ数をまとめて倍にする（特別個体の報酬増）。
    /// 出現率ではなく個数を増やすので、確率で何も出ないという事故が起きない。
    /// </summary>
    public void MultiplyDropCounts(float multiplier)
    {
        if (drops == null || multiplier <= 1f)
            return;

        for (int i = 0; i < drops.Length; i++)
        {
            DropEntry entry = drops[i];
            if (entry == null || entry.ignoreRarityMultiplier)
                continue;

            entry.count = Mathf.Max(1, Mathf.RoundToInt(entry.count * multiplier));
        }
    }

    static LootBurstDropSpawner.DropEntry[] ConvertDrops(DropEntry[] source)
    {
        if (source == null)
            return Array.Empty<LootBurstDropSpawner.DropEntry>();

        var converted = new LootBurstDropSpawner.DropEntry[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            DropEntry entry = source[i];
            converted[i] = entry == null
                ? null
                : new LootBurstDropSpawner.DropEntry
                {
                    dropPrefab = entry.dropPrefab,
                    itemId = entry.itemId,
                    count = entry.count,
                    spawnChance = entry.spawnChance,
                    useFixedRarity = entry.useFixedRarity,
                    rarity = entry.rarity,
                    rarityRoll = entry.rarityRoll,
                };
        }

        return converted;
    }

    LootBurstDropSpawner.Settings BuildSettings() => new()
    {
        spawnLocalOffset = spawnLocalOffset,
        multiDropScatterRadius = multiDropScatterRadius,
        burstHorizontalMin = burstHorizontalMin,
        burstHorizontalMax = burstHorizontalMax,
        burstUpwardMin = burstUpwardMin,
        burstUpwardMax = burstUpwardMax,
    };

    void OnDrawGizmosSelected() => LootBurstDropSpawner.DrawGizmos(transform, BuildSettings());
}
