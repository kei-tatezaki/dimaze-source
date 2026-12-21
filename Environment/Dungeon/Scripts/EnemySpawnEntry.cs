using System;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>カタログ上の敵1体分。Role・出現層・報酬を敵ごとに持つ。</summary>
    [Serializable]
    public sealed class EnemySpawnEntry
    {
        public GameObject prefab;

        [Tooltip("現在 Trash のみ機能する。Wanderer / Gatekeeper は未実装で、\n"
            + "設定してもこのエントリは永久に抽選されない。")]
        public EnemySpawnRole role = EnemySpawnRole.Trash;

        [Tooltip("Trash のとき部屋スロットに使う脅威ティア（A=1 / B=2 / C=3）。")]
        public EnemyDangerCategory trashTier = EnemyDangerCategory.A;

        [Tooltip("出現する最小 depth（0=1層目）。1層目は手置きのため通常 1 以上。")]
        [Min(0)] public int minDepth;

        [Tooltip("出現する最大 depth。-1 で上限なし。")]
        public int maxDepth = -1;

        [Min(0)] public float staminaReward = 5f;

        [Tooltip("同ティア内の抽選重み。")]
        [Min(0.01f)] public float weight = 1f;

        /// <summary>抽選対象になり得るか。role が Trash 以外のものはここで落とす。</summary>
        public bool IsSpawnable => prefab != null && role == EnemySpawnRole.Trash;

        public bool IsEligibleAtDepth(int depth) =>
            prefab != null
            && depth >= minDepth
            && (maxDepth < 0 || depth <= maxDepth);

        public int ResolveDangerCost() =>
            role == EnemySpawnRole.Trash
                ? EnemyDangerMetadata.GetDangerCost(trashTier)
                : 0;

        /// <summary>
        /// 設定ミスの説明。問題なければ null。
        /// カタログ側の OnValidate から警告表示に使う。
        /// </summary>
        public string DescribeConfigurationIssue()
        {
            if (prefab == null)
                return "prefab が未設定です。";

            if (role != EnemySpawnRole.Trash)
            {
                return $"role={role} は未実装のため、この敵は永久に出現しません。"
                    + " 出したい場合は Trash にしてください。";
            }

            if (maxDepth >= 0 && maxDepth < minDepth)
                return $"maxDepth({maxDepth}) が minDepth({minDepth}) より小さく、出現しません。";

            return null;
        }
    }
}
