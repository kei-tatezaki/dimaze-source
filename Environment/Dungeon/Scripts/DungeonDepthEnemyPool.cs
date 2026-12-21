using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 深度で決まる敵プール。<b>テーマ（レイヤープロファイル）とは独立</b>させるための資産。
    ///
    /// 層のテーマは自動生成でランダムに選ばれてよいが、
    /// 「何が出てくるか」は設計した順番どおりに増えていってほしい。
    /// この2つを同じ資産に持たせると、テーマをランダムにした瞬間に敵の出現順が壊れる。
    ///
    /// エントリは<b>累積</b>で効く。minDepth 以下のエントリが全部プールに入る。
    /// 例:
    ///   minDepth 0 → スライムキノコ
    ///   minDepth 1 → 幽霊スライムキノコ
    ///   minDepth 2 → ウィザード
    ///   minDepth 3 → 蜘蛛
    /// とすると、
    ///   深度0: スライム / 深度1: スライム+幽霊 / 深度2: +ウィザード / 深度3: +蜘蛛
    /// になる。1 行足すだけで「この層から出る敵」を増やせる。
    /// </summary>
    [CreateAssetMenu(fileName = "DungeonDepthEnemyPool", menuName = "Dungeon/Depth Enemy Pool")]
    public class DungeonDepthEnemyPool : ScriptableObject
    {
        [System.Serializable]
        public class Entry
        {
            [Tooltip("この深度以降で抽選候補に入る。0 = 1 層目。")]
            [Min(0)] public int minDepth;

            [Tooltip("解禁される敵プレハブ。複数入れると同時に解禁される。")]
            public List<GameObject> prefabs = new List<GameObject>();

            [Tooltip("抽選の重み。1 が既定。低くすると珍しくなる。")]
            [Min(0f)] public float weight = 1f;

            [Tooltip("ON: この深度以降の層では、このエントリの敵を種類ごとに最低 guaranteeCount 体ずつ必ず出す。\n" +
                     "抽選の枠を置き換えるので、層の体数は基本変わらない（部屋の枠より多いぶんだけ増える）。部屋はランダムに振り分ける。")]
            public bool guaranteeEach;

            [Tooltip("必ず出す体数（種類ごと）。guaranteeEach が ON のときだけ効く。\n" +
                     "例: 3 にすると、その層に必ず 3 体出る。部屋は散らして振り分ける。")]
            [Min(1)] public int guaranteeCount = 1;

            [Tooltip("1 部屋に置ける上限（このエントリの敵を合わせた数）。0 = 上限なし。\n" +
                     "例: ウィザード（氷結・業火）のエントリに 1 を入れると、1 部屋にウィザードは 1 体まで。\n" +
                     "上限に達した部屋では、このエントリを抽選から外して引き直す（2026-10-12）。")]
            [Min(0)] public int maxPerRoom;
        }

        public List<Entry> entries = new List<Entry>();

        /// <summary>この深度で解禁されている敵から 1 体抽選する。候補が無ければ null。</summary>
        public GameObject Roll(int depth) => Roll(depth, null);

        /// <summary>
        /// <paramref name="allow"/> が false を返すエントリを外して抽選する（部屋ごとの上限用）。
        /// 外した結果候補が無ければ null。
        /// </summary>
        public GameObject Roll(int depth, System.Predicate<Entry> allow)
        {
            float total = 0f;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.minDepth > depth || (allow != null && !allow(e)))
                    continue;

                for (int p = 0; p < e.prefabs.Count; p++)
                {
                    if (e.prefabs[p] != null)
                        total += Mathf.Max(0f, e.weight);
                }
            }

            if (total <= 0f)
                return null;

            float roll = Random.Range(0f, total);
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.minDepth > depth || (allow != null && !allow(e)))
                    continue;

                for (int p = 0; p < e.prefabs.Count; p++)
                {
                    GameObject prefab = e.prefabs[p];
                    if (prefab == null)
                        continue;

                    roll -= Mathf.Max(0f, e.weight);
                    if (roll <= 0f)
                        return prefab;
                }
            }

            return null;
        }

        /// <summary>
        /// プレハブが属する、部屋の上限を持つエントリ（maxPerRoom &gt; 0）。無ければ null。
        /// 同じプレハブが複数のエントリに居るときは最初に見つかったもの。
        /// </summary>
        public Entry FindCappedEntry(GameObject prefab, int depth)
        {
            if (prefab == null)
                return null;

            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.maxPerRoom <= 0 || e.minDepth > depth)
                    continue;
                if (e.prefabs.Contains(prefab))
                    return e;
            }

            return null;
        }

        /// <summary>この深度の層で必ず 1 体ずつ出す敵（guaranteeEach のエントリ）を集める。重複は入れない。</summary>
        public void CollectGuaranteed(int depth, List<GameObject> into)
        {
            if (into == null)
                return;

            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || !e.guaranteeEach || e.minDepth > depth)
                    continue;

                int want = Mathf.Max(1, e.guaranteeCount);
                for (int p = 0; p < e.prefabs.Count; p++)
                {
                    GameObject prefab = e.prefabs[p];
                    if (prefab == null)
                        continue;

                    // 同じ敵が別エントリにも入っている場合に足し算しない（多い方に合わせる）。
                    int already = 0;
                    for (int k = 0; k < into.Count; k++)
                        if (into[k] == prefab)
                            already++;

                    for (int n = already; n < want; n++)
                        into.Add(prefab);
                }
            }
        }

        /// <summary>この深度で 1 体でも抽選できるか。</summary>
        public bool HasAnyAtDepth(int depth)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.minDepth > depth)
                    continue;

                for (int p = 0; p < e.prefabs.Count; p++)
                {
                    if (e.prefabs[p] != null)
                        return true;
                }
            }

            return false;
        }
    }
}
