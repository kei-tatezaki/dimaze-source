using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス層で抽選するボス候補の一覧。
    /// <see cref="DungeonLayerProfileSet"/> と同じ流儀で、masterSeed + depth から決定論的に選ぶ。
    /// Continue でダンジョンを再生成しても同じボスが出る。
    /// </summary>
    [CreateAssetMenu(fileName = "BossEncounterCatalog", menuName = "Dungeon/Boss Encounter Catalog")]
    public class BossEncounterCatalog : ScriptableObject
    {
        [Tooltip("共通のボス床。Definition 側で roomPrefabOverride が指定されていればそちらが優先される。")]
        public GameObject sharedRoomPrefab;

        public List<BossEncounterDefinition> encounters = new List<BossEncounterDefinition>();

        public BossEncounterDefinition PickForDepth(int depth, int masterSeed) =>
            PickForDepth(depth, masterSeed, null);

        /// <summary>このランで既に倒したボスは抽選重みを下げる。</summary>
        public BossEncounterDefinition PickForDepth(
            int depth,
            int masterSeed,
            IReadOnlyList<string> defeatedBossIds)
        {
            if (encounters == null || encounters.Count == 0)
                return null;

            List<BossEncounterDefinition> pool = BuildEligiblePool(depth, out bool usedFallback);
            if (pool.Count == 0)
                return null;

            if (usedFallback)
            {
                Debug.LogWarning(
                    $"[BossEncounterCatalog] depth {depth}: 出現条件を満たすボスがいません。"
                    + " 全候補からフォールバック抽選します。",
                    this);
            }

            if (pool.Count == 1)
                return pool[0];

            return PickWeighted(pool, depth, masterSeed, defeatedBossIds);
        }

        /// <summary>この Definition で使う部屋プレハブを解決する。</summary>
        public GameObject ResolveRoomPrefab(BossEncounterDefinition definition)
        {
            if (definition != null && definition.roomPrefabOverride != null)
                return definition.roomPrefabOverride;

            return sharedRoomPrefab;
        }

        static BossEncounterDefinition PickWeighted(
            List<BossEncounterDefinition> pool,
            int depth,
            int masterSeed,
            IReadOnlyList<string> defeatedBossIds)
        {
            float total = 0f;
            var weights = new float[pool.Count];
            for (int i = 0; i < pool.Count; i++)
            {
                BossEncounterDefinition definition = pool[i];
                float weight = definition != null ? Mathf.Max(0f, definition.pickWeight) : 0f;

                if (definition != null
                    && defeatedBossIds != null
                    && WasDefeated(definition.bossId, defeatedBossIds))
                {
                    weight *= Mathf.Clamp01(definition.defeatedWeightScale);
                }

                weights[i] = weight;
                total += weight;
            }

            if (total <= 0f)
                return pool[0];

            // DungeonLayerProfileSet と同じ素数をずらして使い、層プロファイルの抽選と相関しないようにする。
            int pickSeed = unchecked(masterSeed + Mathf.Max(0, depth) * 96179);
            var rng = new System.Random(pickSeed);
            float roll = (float)rng.NextDouble() * total;
            float acc = 0f;
            for (int i = 0; i < pool.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                    return pool[i];
            }

            return pool[pool.Count - 1];
        }

        static bool WasDefeated(string bossId, IReadOnlyList<string> defeatedBossIds)
        {
            if (string.IsNullOrEmpty(bossId) || defeatedBossIds == null)
                return false;

            for (int i = 0; i < defeatedBossIds.Count; i++)
            {
                if (defeatedBossIds[i] == bossId)
                    return true;
            }

            return false;
        }

        List<BossEncounterDefinition> BuildEligiblePool(int depth, out bool usedFallback)
        {
            usedFallback = false;
            var eligible = new List<BossEncounterDefinition>();
            for (int i = 0; i < encounters.Count; i++)
            {
                BossEncounterDefinition definition = encounters[i];
                if (definition != null && definition.bossPrefab != null && definition.IsEligibleAtDepth(depth))
                    eligible.Add(definition);
            }

            if (eligible.Count > 0)
                return eligible;

            usedFallback = true;
            for (int i = 0; i < encounters.Count; i++)
            {
                if (encounters[i] != null && encounters[i].bossPrefab != null)
                    eligible.Add(encounters[i]);
            }

            return eligible;
        }
    }
}
