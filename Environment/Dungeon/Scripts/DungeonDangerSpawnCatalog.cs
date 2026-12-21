using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    [CreateAssetMenu(fileName = "DungeonDangerSpawnCatalog", menuName = "Dungeon/Danger Spawn Catalog")]
    public sealed class DungeonDangerSpawnCatalog : ScriptableObject
    {
        [Header("ティア別スロット（depth 無限対応）")]
        [Tooltip("各ティアを『この層に何体出すか』で直接指定する。\n"
            + "コスト予算制と違い、枠が書いてあれば必ずその数だけ湧く。\n"
            + "depth 0（1層目）は手置きのため対象外。")]
        public List<TierSlotRule> tierSlots = new()
        {
            new TierSlotRule
            {
                tier = EnemyDangerCategory.A,
                startDepth = 1, baseCount = 9, countPerDepth = 1f, maxCount = 20,
            },
            new TierSlotRule
            {
                tier = EnemyDangerCategory.B,
                startDepth = 1, baseCount = 1, countPerDepth = 1f, maxCount = 10,
            },
        };

        [Header("レガシー（旧: 層ごとの危険度レベル）")]
        [Tooltip("旧フィールド。スロット制へ移行したため未使用。")]
        [Min(0)] public int floor1DangerLevel = 3;
        [Min(0)] public int floor2DangerLevel = 5;
        [Min(0)] public int floor3PlusDangerLevel = 8;

        [Header("敵エントリ（Role・層・数値）")]
        [Tooltip("優先。空なら下のレガシー categoryA/B/C を使う。")]
        public List<EnemySpawnEntry> spawnEntries = new();

        [Header("レガシー敵プール（spawnEntries が空のときのみ）")]
        [Tooltip("A=雑魚・数（スライムキノコ） コスト1")]
        public List<GameObject> categoryA = new();
        [Tooltip("B=牽制・中距離（孢キノコ） コスト2")]
        public List<GameObject> categoryB = new();
        [Tooltip("C=近接脅威（Angry Mushroom Wanderer） コスト3")]
        public List<GameObject> categoryC = new();

        [Header("部屋内スポーン点（入口からの相対距離）")]
        [Min(0.5f)] public float safeRadius = 2.5f;
        [Min(1f)] public float maxRadius = 10f;
        [Min(4)] public int positionPickAttempts = 16;

        [Header("接近帯スポーン（プレイヤー↔部屋中心 XZ）")]
        [Tooltip("これより近いと出現させずスキップ（目の前ポップイン防止）")]
        [Min(1f)] public float proximityArmMinMeters = 14f;
        [Tooltip("これより遠い部屋はまだ出現しない")]
        [Min(2f)] public float proximityArmMaxMeters = 26f;

        [Header("予兆（通常経路では未使用。将来／演出用）")]
        [Min(0.1f)] public float telegraphSeconds = 1.5f;
        public Color telegraphColor = new(0.35f, 0.85f, 1f, 0.65f);
        [Min(0.1f)] public float telegraphRadius = 1.1f;

        public bool HasSpawnEntries
        {
            get
            {
                if (spawnEntries == null)
                    return false;
                for (int i = 0; i < spawnEntries.Count; i++)
                {
                    if (spawnEntries[i] != null && spawnEntries[i].prefab != null)
                        return true;
                }
                return false;
            }
        }

        /// <summary>この層でティア <paramref name="tier"/> を何体出すか。</summary>
        public int GetTierSlotCount(EnemyDangerCategory tier, int depth)
        {
            if (tierSlots == null)
                return 0;

            int total = 0;
            for (int i = 0; i < tierSlots.Count; i++)
            {
                TierSlotRule rule = tierSlots[i];
                if (rule == null || rule.tier != tier)
                    continue;

                total += rule.ResolveCount(depth);
            }

            return total;
        }

        /// <summary>この層に出るティアを列挙する（重複なし）。</summary>
        public void CollectActiveTiers(int depth, List<EnemyDangerCategory> outTiers)
        {
            outTiers.Clear();
            if (tierSlots == null)
                return;

            for (int i = 0; i < tierSlots.Count; i++)
            {
                TierSlotRule rule = tierSlots[i];
                if (rule == null || rule.ResolveCount(depth) <= 0)
                    continue;
                if (outTiers.Contains(rule.tier))
                    continue;

                outTiers.Add(rule.tier);
            }
        }

        /// <summary>旧 API。スロット制へ移行したため未使用（呼び出し元の互換用に残す）。</summary>
        public int GetFloorDangerLevel(int depth)
        {
            if (depth <= 0)
                return floor1DangerLevel;
            if (depth == 1)
                return floor2DangerLevel;
            return floor3PlusDangerLevel;
        }

        public GameObject RollPrefab(EnemyDangerCategory category) =>
            RollPrefab(category, depth: 0);

        public GameObject RollPrefab(EnemyDangerCategory category, int depth)
        {
            if (TryRollEntry(category, depth, out EnemySpawnEntry entry))
                return entry.prefab;
            return null;
        }

        public bool TryRollEntry(EnemyDangerCategory category, int depth, out EnemySpawnEntry entry) =>
            TryRollEntry(category, depth, null, out entry);

        /// <summary>
        /// シード固定版。同じ rng・同じ引数なら同じ敵を返す。
        /// rng が null のときは UnityEngine.Random にフォールバックする。
        /// </summary>
        public bool TryRollEntry(
            EnemyDangerCategory category, int depth, System.Random rng, out EnemySpawnEntry entry)
        {
            entry = null;
            if (HasSpawnEntries)
            {
                entry = RollWeightedEntry(EnemySpawnRole.Trash, category, depth, rng);
                return entry != null && entry.prefab != null;
            }

            GameObject prefab = RollFromList(PoolFor(category), rng);
            if (prefab == null)
                return false;

            entry = new EnemySpawnEntry
            {
                prefab = prefab,
                role = EnemySpawnRole.Trash,
                trashTier = category,
                staminaReward = DefaultStaminaFor(category),
                weight = 1f,
                minDepth = 0,
                maxDepth = -1,
            };
            return true;
        }

        public List<EnemySpawnEntry> CollectEligible(EnemySpawnRole role, int depth)
        {
            var list = new List<EnemySpawnEntry>();
            if (spawnEntries == null)
                return list;

            for (int i = 0; i < spawnEntries.Count; i++)
            {
                EnemySpawnEntry e = spawnEntries[i];
                if (e == null || e.role != role || !e.IsEligibleAtDepth(depth))
                    continue;
                list.Add(e);
            }

            return list;
        }

        /// <summary>depth で Trash として出現し得る脅威ティアがあるか。</summary>
        public bool HasTrashTierAtDepth(EnemyDangerCategory category, int depth)
        {
            if (!HasSpawnEntries)
                return PoolFor(category) != null && PoolFor(category).Count > 0;

            for (int i = 0; i < spawnEntries.Count; i++)
            {
                EnemySpawnEntry e = spawnEntries[i];
                if (e == null || e.role != EnemySpawnRole.Trash || e.trashTier != category)
                    continue;
                if (e.IsEligibleAtDepth(depth))
                    return true;
            }

            return false;
        }

        EnemySpawnEntry RollWeightedEntry(
            EnemySpawnRole role, EnemyDangerCategory tier, int depth, System.Random rng)
        {
            float total = 0f;
            for (int i = 0; i < spawnEntries.Count; i++)
            {
                EnemySpawnEntry e = spawnEntries[i];
                if (!IsMatchingTrash(e, role, tier, depth))
                    continue;
                total += Mathf.Max(0.01f, e.weight);
            }

            if (total <= 0f)
                return null;

            float unit = rng != null ? (float)rng.NextDouble() : Random.value;
            float roll = unit * total;
            float acc = 0f;
            for (int i = 0; i < spawnEntries.Count; i++)
            {
                EnemySpawnEntry e = spawnEntries[i];
                if (!IsMatchingTrash(e, role, tier, depth))
                    continue;
                acc += Mathf.Max(0.01f, e.weight);
                if (roll <= acc)
                    return e;
            }

            return null;
        }

        static bool IsMatchingTrash(EnemySpawnEntry e, EnemySpawnRole role, EnemyDangerCategory tier, int depth) =>
            e != null
            && e.role == role
            && e.trashTier == tier
            && e.IsEligibleAtDepth(depth);

#if UNITY_EDITOR
        /// <summary>設定ミス（未実装 role を指定した等）をコンソールに出す。</summary>
        void OnValidate()
        {
            if (spawnEntries == null)
                return;

            for (int i = 0; i < spawnEntries.Count; i++)
            {
                EnemySpawnEntry e = spawnEntries[i];
                if (e == null)
                    continue;

                string issue = e.DescribeConfigurationIssue();
                if (string.IsNullOrEmpty(issue))
                    continue;

                Debug.LogWarning($"[{name}] spawnEntries[{i}]: {issue}", this);
            }
        }
#endif

        static GameObject RollFromList(IReadOnlyList<GameObject> pool, System.Random rng)
        {
            if (pool == null || pool.Count == 0)
                return null;

            for (int attempt = 0; attempt < pool.Count; attempt++)
            {
                int index = rng != null ? rng.Next(0, pool.Count) : Random.Range(0, pool.Count);
                GameObject candidate = pool[index];
                if (candidate != null)
                    return candidate;
            }

            return null;
        }

        List<GameObject> PoolFor(EnemyDangerCategory category) =>
            category switch
            {
                EnemyDangerCategory.B => categoryB,
                EnemyDangerCategory.C => categoryC,
                _ => categoryA,
            };

        static float DefaultStaminaFor(EnemyDangerCategory category) =>
            category switch
            {
                EnemyDangerCategory.B => 10f,
                EnemyDangerCategory.C => 20f,
                _ => 5f,
            };
    }
}
