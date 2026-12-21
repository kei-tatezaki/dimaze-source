using System;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 「この層にこのティアを何体出すか」を決める枠（スロット）の定義。
    ///
    /// コスト予算制と違い、枠が書いてあれば必ずその数だけ湧く。
    /// 予算不足で上位ティアが丸ごと消える、という壊れ方をしない。
    ///
    /// count(depth) = clamp(baseCount + (depth - startDepth) * countPerDepth, 0, maxCount)
    /// depth &lt; startDepth のときは 0。
    /// </summary>
    [Serializable]
    public sealed class TierSlotRule
    {
        public EnemyDangerCategory tier = EnemyDangerCategory.A;

        [Tooltip("この枠が出はじめる depth。0=1層目。1層目は手置きのため通常 1 以上。")]
        [Min(0)] public int startDepth = 1;

        [Tooltip("startDepth での体数。")]
        [Min(0)] public int baseCount = 1;

        [Tooltip("1 層深くなるごとに増える体数。")]
        public float countPerDepth = 1f;

        [Tooltip("体数の上限。深度無限でも際限なく増えないようにする。")]
        [Min(0)] public int maxCount = 10;

        public int ResolveCount(int depth)
        {
            if (depth < startDepth)
                return 0;

            float raw = baseCount + (depth - startDepth) * countPerDepth;
            int count = Mathf.FloorToInt(raw);
            return Mathf.Clamp(count, 0, Mathf.Max(0, maxCount));
        }
    }
}
