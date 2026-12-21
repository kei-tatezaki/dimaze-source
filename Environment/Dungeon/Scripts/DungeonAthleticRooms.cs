using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// アスレの部屋と戦闘の部屋を分ける（2026-11-12 本人「一旦はアスレと戦闘は完全に分けよう。アスレの部屋では敵が沸かない様にしたい」）。
    ///
    /// ・層ができたら（敵を出す前に）、普通の部屋（Room）から <see cref="MinPerLayer"/>〜<see cref="MaxPerLayer"/> 個を「アスレの部屋」に選ぶ
    /// ・アスレの部屋には <see cref="DungeonAthleticRoom"/> と <see cref="DungeonQuietRoom"/> を付ける
    ///   → 敵の配置（DungeonEnemySpawnPlanner・危険度の配置・番人・徘徊）はこの部屋を飛ばす
    ///   → 杭・空中のアスレ・高台（DungeonMagicStakePlacer）はアスレの部屋にだけ置く
    /// ・戦闘の部屋は平らなまま（杭・アスレを置かない）
    /// ・もともと静かな部屋（登攀者の礼拝堂など DungeonQuietRoom 付き）もアスレの部屋として数える
    /// 選ばない部屋: Start・階段・入口の階段・宝箱封鎖の強制戦闘部屋・宝物庫・短い辺が <see cref="MinRoomSize"/> 未満
    /// </summary>
    public static class DungeonAthleticRooms
    {
        public static bool Enabled = true;
        public static int MinPerLayer = 1;
        public static int MaxPerLayer = 2;
        public static float MinRoomSize = 20f;

        /// <summary>この層の部屋からアスレの部屋を選ぶ。選んだ数（もともと静かな部屋を含む）を返す。</summary>
        public static int ChooseForLayer(IReadOnlyList<DungeonModule> modules, int seed)
        {
            if (!Enabled || modules == null || SpellEaterMinimalRules.NoStakes)   // 最小版はアスレの部屋も消す（2026-11-12）
                return 0;
            var candidates = new List<DungeonModule>();
            int count = 0;
            foreach (var m in modules)
            {
                if (m == null || m.kind != ModuleKind.Room)
                    continue;
                if (m.GetComponentInChildren<DungeonAthleticRoom>(true) != null)
                {
                    count++;
                    continue;
                }
                if (m.GetComponentInChildren<DungeonQuietRoom>(true) != null)
                {
                    // もともと静かな部屋（手作り）はアスレの部屋として扱う
                    m.gameObject.AddComponent<DungeonAthleticRoom>();
                    count++;
                    continue;
                }
                if (m.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
                    continue;
                Bounds b = m.WorldBounds();
                if (Mathf.Min(b.size.x, b.size.z) < MinRoomSize)
                    continue;
                candidates.Add(m);
            }
            if (candidates.Count == 0)
                return count;

            var rng = new System.Random(seed * 7919 + modules.Count);
            int want = Mathf.Clamp(MinPerLayer + rng.Next(Mathf.Max(1, MaxPerLayer - MinPerLayer + 1)), 0, MaxPerLayer);
            // 戦う部屋を残す（候補の半分まで）
            want = Mathf.Min(want - count, Mathf.Max(0, candidates.Count / 2));
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var t = candidates[i]; candidates[i] = candidates[j]; candidates[j] = t;
            }
            // 空中のアスレか高台が実際に置ける部屋だけを選ぶ（置けない部屋をアスレの部屋にすると、敵も物も無い空き部屋になる）
            Physics.SyncTransforms();
            int marked = 0;
            for (int i = 0; i < candidates.Count && marked < want; i++)
            {
                if (!DungeonMagicStakePlacer.CanHostAthletics(candidates[i], seed + i))
                    continue;
                Mark(candidates[i]);
                marked++;
                count++;
            }
            return count;
        }

        public static void Mark(DungeonModule m)
        {
            if (m == null)
                return;
            if (m.GetComponent<DungeonAthleticRoom>() == null)
                m.gameObject.AddComponent<DungeonAthleticRoom>();
            if (m.GetComponentInChildren<DungeonQuietRoom>(true) == null)
                m.gameObject.AddComponent<DungeonQuietRoom>();
        }

        public static bool IsAthletic(DungeonModule m) =>
            m != null && m.GetComponentInChildren<DungeonAthleticRoom>(true) != null;

        /// <summary>敵を出さない部屋か（アスレの部屋・静かな部屋）。</summary>
        public static bool IsQuiet(DungeonModule m) =>
            m != null && m.GetComponentInChildren<DungeonQuietRoom>(true) != null;
    }

    /// <summary>アスレの部屋の目印（<see cref="DungeonAthleticRooms"/> が付ける）。敵は出ない。杭・空中のアスレ・高台はここにだけ置く。</summary>
    public sealed class DungeonAthleticRoom : MonoBehaviour
    {
    }
}
