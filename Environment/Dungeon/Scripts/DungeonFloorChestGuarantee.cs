using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層ごとに宝箱を<b>必ず 1 個以上</b>置く。
    ///
    /// <para>
    /// 宝箱は <see cref="DungeonChestPlacer"/> がモジュールごとに確率（既定 18%）で置くだけなので、
    /// 層全体で 1 個も出ないことがあった。層の生成直後（鍵の配置と同じ所）でここを通し、
    /// 層内に宝箱が無ければ部屋を 1 つ選んで確率なしで 1 個置かせる。
    /// </para>
    ///
    /// <para>
    /// 置くのは <see cref="DungeonChestPlacer.GuaranteeOne"/> を立ててからの <c>Place()</c>。
    /// 置き場所の探し方・レア度の抽選は通常の宝箱と同じ。フラグで持たせているので、
    /// このあとモジュールの Start で Place() が走り直しても保証ぶんは消えない。
    /// </para>
    ///
    /// <para>
    /// 部屋の選び方は入口から遠い順（鍵持ちと同じ考え方で、踏破の後半に報酬が来る）。
    /// Room を優先し、ボス部屋は最後の手段。
    /// </para>
    /// </summary>
    public static class DungeonFloorChestGuarantee
    {
        public static void Apply(int depth, IReadOnlyList<DungeonModule> modules, DungeonModule entryStair)
        {
            if (modules == null || modules.Count == 0)
                return;
            // 宝箱は宝物庫だけ（2026-11-04）。保証もしない。
            if (!DungeonChestPlacer.AutoPlaceInRooms)
                return;

            int existing = CountChests(modules);
            if (existing > 0)
            {
                Debug.Log($"[ChestGuarantee] depth={depth} 宝箱は既に {existing} 個ある");
                return;
            }

            List<DungeonChestPlacer> candidates = CollectCandidates(modules, entryStair, depth);
            if (candidates.Count == 0)
            {
                Debug.LogWarning($"[ChestGuarantee] depth={depth} 宝箱を置ける部屋（DungeonChestPlacer 付き）が無い");
                return;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                DungeonChestPlacer placer = candidates[i];
                placer.GuaranteeOne = true;
                placer.Place();

                if (placer.SpawnedChestCount > 0)
                {
                    Debug.Log($"[ChestGuarantee] depth={depth} 宝箱が無かったので '{placer.name}' に 1 個置いた", placer);
                    return;
                }

                // 置けなかった部屋は元どおりに戻して次へ。
                placer.GuaranteeOne = false;
                placer.Place();
            }

            Debug.LogWarning($"[ChestGuarantee] depth={depth} 候補 {candidates.Count} 部屋すべてで置き場所が見つからなかった");
        }

        static int CountChests(IReadOnlyList<DungeonModule> modules)
        {
            int count = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null) continue;
                count += m.GetComponentsInChildren<WorldTreasureChest>(true).Length;
            }
            return count;
        }

        static List<DungeonChestPlacer> CollectCandidates(IReadOnlyList<DungeonModule> modules, DungeonModule entryStair, int depth)
        {
            Vector3 origin = ResolveEntryCenter(modules, entryStair);

            var rooms = new List<DungeonChestPlacer>();
            var others = new List<DungeonChestPlacer>();

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m == entryStair) continue;
                if (m.kind == ModuleKind.Stair) continue;

                DungeonChestPlacer placer = m.GetComponent<DungeonChestPlacer>();
                if (placer == null || placer.chestPrefab == null || !placer.isActiveAndEnabled) continue;

                if (m.kind == ModuleKind.Room) rooms.Add(placer);
                else others.Add(placer);
            }

            System.Comparison<DungeonChestPlacer> farthestFirst = (a, b) =>
            {
                float da = (a.GetComponent<DungeonModule>().WorldBounds().center - origin).sqrMagnitude;
                float db = (b.GetComponent<DungeonModule>().WorldBounds().center - origin).sqrMagnitude;
                return db.CompareTo(da);
            };
            rooms.Sort(farthestFirst);
            others.Sort(farthestFirst);
            rooms.AddRange(others);
            return rooms;
        }

        static Vector3 ResolveEntryCenter(IReadOnlyList<DungeonModule> modules, DungeonModule entryStair)
        {
            if (entryStair != null)
                return entryStair.WorldBounds().center;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m != null && m.kind == ModuleKind.Start)
                    return m.WorldBounds().center;
            }

            return modules[0] != null ? modules[0].WorldBounds().center : Vector3.zero;
        }
    }

    /// <summary>
    /// 層ごとに<b>素材箱を 1 つ</b>置く（2026-11-17 本人「素材宝箱とかも追加して、そこからは素材がもらえる」）。
    /// 置き場所の探し方は宝箱と同じ（<see cref="DungeonChestPlacer"/>）。部屋は層と場所から決まる順で選ぶ（入り直しても同じ）。
    /// ふつうの宝箱の自動配置（<see cref="DungeonChestPlacer.AutoPlaceInRooms"/>）が切ってあっても置く。
    /// 止め方: <c>DungeonMaterialChestPlacement.Enabled = false</c>
    /// </summary>
    public static class DungeonMaterialChestPlacement
    {
        public static bool Enabled = true;

        public static void Apply(int depth, IReadOnlyList<DungeonModule> modules, DungeonModule entryStair)
        {
            if (!Enabled || modules == null || modules.Count == 0)
                return;

            var rooms = new List<DungeonChestPlacer>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m == entryStair || m.kind != ModuleKind.Room) continue;
                DungeonChestPlacer placer = m.GetComponent<DungeonChestPlacer>();
                if (placer == null || placer.chestPrefab == null || !placer.isActiveAndEnabled) continue;
                if (placer.GuaranteeOne || placer.MaterialChest) continue;
                rooms.Add(placer);
            }
            if (rooms.Count == 0)
            {
                Debug.LogWarning($"[MaterialChest] depth={depth} 素材箱を置ける部屋が無い");
                return;
            }

            // 層の番号から始めて、置けるまで順に試す
            int start = Mathf.Abs(depth * 7919 + rooms.Count * 31) % rooms.Count;
            for (int n = 0; n < rooms.Count; n++)
            {
                DungeonChestPlacer placer = rooms[(start + n) % rooms.Count];
                placer.MaterialChest = true;
                placer.Place();
                if (placer.SpawnedChestCount > 0)
                {
                    Debug.Log($"[MaterialChest] depth={depth} '{placer.name}' に素材箱を置いた", placer);
                    return;
                }
                placer.MaterialChest = false;
                placer.Place();
            }
            Debug.LogWarning($"[MaterialChest] depth={depth} 候補 {rooms.Count} 部屋すべてで置き場所が見つからなかった");
        }
    }
}
