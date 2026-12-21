using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>ラン中に層ごとへ抽選する Profile 候補一覧。</summary>
    [CreateAssetMenu(fileName = "DungeonLayerProfileSet", menuName = "Dungeon/Layer Profile Set")]
    public class DungeonLayerProfileSet : ScriptableObject
    {
        const float DefaultPickWeight = 100f;
        const float RevisitedPickWeight = 18f;

        public List<DungeonLayerProfile> profiles = new List<DungeonLayerProfile>();

        /// <summary>masterSeed + depth から決定論的に 1 件選ぶ（Continue 再生成と整合）。</summary>
        public DungeonLayerProfile PickForDepth(int depth, int masterSeed) =>
            PickForDepth(depth, masterSeed, null);

        /// <summary>このランで既に踏んだ Profile は抽選重みを下げる。</summary>
        public DungeonLayerProfile PickForDepth(
            int depth,
            int masterSeed,
            IReadOnlyList<string> visitedProfileIds)
        {
            if (profiles == null || profiles.Count == 0)
                return null;

            List<DungeonLayerProfile> pool = BuildEligiblePool(depth, out bool usedFallback);
            if (pool.Count == 0)
                return null;

            if (usedFallback)
            {
                Debug.LogWarning(
                    $"[DungeonLayerProfileSet] depth {depth}: 出現条件を満たす Profile がありません。"
                    + " 全候補からフォールバック抽選します。",
                    this);
            }

            if (pool.Count == 1)
                return pool[0];

            return PickWeighted(pool, depth, masterSeed, visitedProfileIds);
        }

        static DungeonLayerProfile PickWeighted(
            List<DungeonLayerProfile> pool,
            int depth,
            int masterSeed,
            IReadOnlyList<string> visitedProfileIds)
        {
            float total = 0f;
            var weights = new float[pool.Count];
            for (int i = 0; i < pool.Count; i++)
            {
                float weight = DefaultPickWeight;
                DungeonLayerProfile profile = pool[i];
                if (profile != null
                    && visitedProfileIds != null
                    && WasVisited(profile.profileId, visitedProfileIds))
                    weight = RevisitedPickWeight;

                weights[i] = weight;
                total += weight;
            }

            if (total <= 0f)
                return pool[0];

            int pickSeed = unchecked(masterSeed + Mathf.Max(0, depth) * 104729);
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

        static bool WasVisited(string profileId, IReadOnlyList<string> visitedProfileIds)
        {
            if (string.IsNullOrEmpty(profileId) || visitedProfileIds == null)
                return false;

            for (int i = 0; i < visitedProfileIds.Count; i++)
            {
                if (visitedProfileIds[i] == profileId)
                    return true;
            }

            return false;
        }

        List<DungeonLayerProfile> BuildEligiblePool(int depth, out bool usedFallback)
        {
            usedFallback = false;
            var eligible = new List<DungeonLayerProfile>();
            for (int i = 0; i < profiles.Count; i++)
            {
                DungeonLayerProfile profile = profiles[i];
                if (profile != null && profile.IsEligibleAtDepth(depth))
                    eligible.Add(profile);
            }

            if (eligible.Count > 0)
                return eligible;

            usedFallback = true;
            for (int i = 0; i < profiles.Count; i++)
            {
                if (profiles[i] != null)
                    eligible.Add(profiles[i]);
            }

            return eligible;
        }
    }
}
