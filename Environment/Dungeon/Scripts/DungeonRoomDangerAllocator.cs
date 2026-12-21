using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    public sealed class DungeonRoomDangerPlan
    {
        public int ModuleIndex;
        public int RoomDangerBudget;
        public readonly List<EnemyDangerCategory> EnemyComposition = new();
    }

    /// <summary>
    /// フェーズA：層生成時に敵の配置を決める。
    ///
    /// 設計（Docs/EnemySpawnDesign.md）:
    ///   1. フロア総予算を depth から引く
    ///   2. ティア比率で A / B へ分割
    ///   3. 各ティアを部屋へ距離重み付きで分配
    ///
    /// 部屋ごとに独立抽選すると部屋数で総量がぶれるため、
    /// 「フロア1枚あたりの敵総量」を先に決めてから配る。
    /// </summary>
    public static class DungeonRoomDangerAllocator
    {
        const float NearBandMaxMeters = 18f;
        const float MidBandMaxMeters = 36f;

        /// <summary>1部屋あたりの最大体数。溢れた分は次に重みの大きい部屋へ回す。</summary>
        const int MaxEnemiesPerRoom = 6;

        sealed class RoomSlot
        {
            public int ModuleIndex;
            public ModuleKind Kind;
            public float DistanceFromOrigin;
            public int AssignedCount;
        }

        public static Dictionary<int, DungeonRoomDangerPlan> BuildPlans(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonDangerSpawnCatalog catalog,
            DungeonLayerProfile profile,
            DungeonModule entryStair,
            int? fixedSeed = null)
        {
            var plans = new Dictionary<int, DungeonRoomDangerPlan>();
            if (modules == null || modules.Count == 0 || catalog == null)
                return plans;

            // 1層目（depth 0）はチュートリアル層。敵は手置きするので自動生成しない。
            if (depth <= 0)
                return plans;

            System.Random rng = fixedSeed.HasValue ? new System.Random(fixedSeed.Value) : null;
            Vector3 origin = ResolveOrigin(modules, entryStair, depth);

            // ── 対象部屋を集める。同時に空プランを作っておく ──
            var slots = new List<RoomSlot>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null || ShouldSkipModule(module, depth, entryStair))
                    continue;

                plans[i] = new DungeonRoomDangerPlan { ModuleIndex = i, RoomDangerBudget = 0 };

                if (!IsSpawnableKind(module.kind))
                    continue;

                slots.Add(new RoomSlot
                {
                    ModuleIndex = i,
                    Kind = module.kind,
                    DistanceFromOrigin = DistanceXZ(origin, module.WorldBoundsForOverlap().center),
                });
            }

            if (slots.Count == 0)
                return plans;

            // ── ティア別スロット数を引いて部屋へ配る ──
            // 上位ティアから先に配る。遠い部屋を優先的に取らせるため。
            DistributeTier(slots, plans, EnemyDangerCategory.C, catalog, depth, rng);
            DistributeTier(slots, plans, EnemyDangerCategory.B, catalog, depth, rng);
            DistributeTier(slots, plans, EnemyDangerCategory.A, catalog, depth, rng);

            return plans;
        }

        // ───────────────────────────────────────────────
        //  分配
        // ───────────────────────────────────────────────

        /// <summary>
        /// ティアのスロット数を重み付き最大剰余法で部屋へ配る。
        /// 合計が必ずスロット数と一致するようにする（端数落ちで総量がぶれないため）。
        /// </summary>
        static void DistributeTier(
            List<RoomSlot> slots,
            Dictionary<int, DungeonRoomDangerPlan> plans,
            EnemyDangerCategory tier,
            DungeonDangerSpawnCatalog catalog,
            int depth,
            System.Random rng)
        {
            int count = catalog.GetTierSlotCount(tier, depth);
            if (count <= 0)
                return;

            // 出せる敵がカタログに無いティアは丸ごと飛ばす（C が空でも安全）
            if (!CatalogAllowsTier(catalog, tier, depth))
                return;

            int cost = Mathf.Max(1, (int)tier);

            int slotCount = slots.Count;
            var weights = new float[slotCount];
            float totalWeight = 0f;
            for (int i = 0; i < slotCount; i++)
            {
                weights[i] = WeightFor(tier, slots[i]);
                totalWeight += weights[i];
            }

            var assigned = new int[slotCount];
            int placed = 0;

            if (totalWeight > 0f)
            {
                // 整数部を先に配る
                var remainders = new float[slotCount];
                for (int i = 0; i < slotCount; i++)
                {
                    float exact = count * (weights[i] / totalWeight);
                    int whole = Mathf.FloorToInt(exact);

                    // 端数は「上限で削る前」の値から取る。
                    // 先に clamp すると remainder が 1 を超え、順位付けが壊れる。
                    remainders[i] = exact - whole;

                    whole = Mathf.Min(whole, RemainingCapacity(slots[i]));
                    assigned[i] = whole;
                    placed += whole;
                }

                // 端数の大きい部屋から1体ずつ配る
                while (placed < count)
                {
                    int best = -1;
                    float bestRemainder = -1f;
                    for (int i = 0; i < slotCount; i++)
                    {
                        if (assigned[i] >= RemainingCapacity(slots[i]))
                            continue;
                        if (remainders[i] <= bestRemainder)
                            continue;

                        bestRemainder = remainders[i];
                        best = i;
                    }

                    if (best < 0)
                        break; // 全部屋が上限。これ以上置けない

                    assigned[best]++;
                    remainders[best] = -1f;
                    placed++;
                }
            }

            // 重みが全て 0、または上限で余った分は空きのある部屋へ順に流す。
            // 空きのある部屋だけを詰めたリストを回すので、埋まった部屋の空振りが起きない。
            if (placed < count)
            {
                var open = new List<int>(slotCount);
                for (int i = 0; i < slotCount; i++)
                {
                    if (assigned[i] < RemainingCapacity(slots[i]))
                        open.Add(i);
                }

                int cursor = open.Count > 0
                    ? (rng != null ? rng.Next(0, open.Count) : Random.Range(0, open.Count))
                    : 0;

                while (placed < count && open.Count > 0)
                {
                    cursor %= open.Count;
                    int i = open[cursor];

                    assigned[i]++;
                    placed++;

                    if (assigned[i] >= RemainingCapacity(slots[i]))
                        open.RemoveAt(cursor);
                    else
                        cursor++;
                }
            }

            // 部屋の総収容量が足りずに配り切れなかった場合は黙って捨てずに知らせる。
            if (placed < count)
            {
                Debug.LogWarning(
                    $"[DungeonRoomDangerAllocator] depth {depth} tier {tier}: "
                    + $"{count} 体の枠に対して {placed} 体しか配置できませんでした。"
                    + $" 対象部屋 {slotCount} / 1部屋上限 {MaxEnemiesPerRoom}。"
                    + " スロット数を減らすか MaxEnemiesPerRoom を上げてください。");
            }

            // プランへ反映
            for (int i = 0; i < slotCount; i++)
            {
                if (assigned[i] <= 0)
                    continue;

                RoomSlot slot = slots[i];
                if (!plans.TryGetValue(slot.ModuleIndex, out DungeonRoomDangerPlan plan))
                    continue;

                for (int n = 0; n < assigned[i]; n++)
                    plan.EnemyComposition.Add(tier);

                plan.RoomDangerBudget += assigned[i] * cost;
                slot.AssignedCount += assigned[i];
            }
        }

        static int RemainingCapacity(RoomSlot slot) =>
            Mathf.Max(0, MaxEnemiesPerRoom - slot.AssignedCount);

        /// <summary>
        /// A はほぼ均等、B は奥へ寄せる。
        /// B の実体が 1 種しかないため、重み付き抽選任せだと奥が全部同じ敵になる。
        /// </summary>
        static float WeightFor(EnemyDangerCategory tier, RoomSlot slot)
        {
            float distanceFactor = tier == EnemyDangerCategory.A
                ? NearFarFactor(slot.DistanceFromOrigin, near: 1.2f, mid: 1.0f, far: 0.8f)
                : NearFarFactor(slot.DistanceFromOrigin, near: 0.4f, mid: 1.0f, far: 1.6f);

            return distanceFactor * KindFactor(slot.Kind);
        }

        static float NearFarFactor(float distance, float near, float mid, float far)
        {
            if (distance <= NearBandMaxMeters)
                return near;
            if (distance <= MidBandMaxMeters)
                return mid;
            return far;
        }

        static float KindFactor(ModuleKind kind) =>
            kind switch
            {
                ModuleKind.Room => 1.0f,
                ModuleKind.Junction => 0.7f,
                ModuleKind.Corridor => 0.5f,
                _ => 0f,
            };

        // 階段部屋（降り口）は Start / Boss と同じく対象外。
        // 降りる直前を安全地帯にして「降りるか漁るか」の判断だけを残す。
        static bool IsSpawnableKind(ModuleKind kind) =>
            kind == ModuleKind.Room
            || kind == ModuleKind.Corridor
            || kind == ModuleKind.Junction;

        // ───────────────────────────────────────────────
        //  対象部屋の判定
        // ───────────────────────────────────────────────

        static Vector3 ResolveOrigin(
            IReadOnlyList<DungeonModule> modules, DungeonModule entryStair, int depth)
        {
            if (entryStair != null)
                return entryStair.WorldBoundsForOverlap().center;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module != null && module.kind == ModuleKind.Start)
                    return module.WorldBoundsForOverlap().center;
            }

            for (int i = 0; i < modules.Count; i++)
            {
                if (modules[i] != null)
                    return modules[i].WorldBoundsForOverlap().center;
            }

            return Vector3.zero;
        }

        static bool ShouldSkipModule(DungeonModule module, int depth, DungeonModule entryStair)
        {
            if (module == entryStair)
                return true;
            // Start 部屋は深度を問わず除外する。
            // 2 層目以降もショップを挟む都合で「Start 起点のスタンドアロン層」として生成され、
            // entryStair が null になる。そのため depth == 0 の条件だけでは、
            // プレイヤーが降り立つ Start 部屋が対象に入ってしまう。
            // 詳細は DungeonEnemySpawnPlanner.ShouldSkipModule のコメント参照。
            if (module.kind == ModuleKind.Start)
                return true;
            // 強制戦闘（宝箱封鎖）部屋は通常距離スポーン対象外。
            if (module.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
                return true;
            // アスレの部屋・静かな部屋には敵を出さない（2026-11-12）
            if (DungeonAthleticRooms.IsQuiet(module))
                return true;
            return false;
        }

        static bool CatalogAllowsTier(
            DungeonDangerSpawnCatalog catalog, EnemyDangerCategory tier, int depth)
        {
            if (catalog == null)
                return false;
            return catalog.HasTrashTierAtDepth(tier, depth);
        }

        static float DistanceXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
