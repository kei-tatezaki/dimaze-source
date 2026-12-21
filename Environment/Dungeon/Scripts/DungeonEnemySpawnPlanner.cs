using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// 配置済みモジュール内の <see cref="DungeonEnemySpawnPoint"/> から敵をスポーンする。
    /// 部屋は 3〜5 体。Prefab 手置きポイントが足りなければ bounds 内フォールバックで補う。
    /// </summary>
    public static class DungeonEnemySpawnPlanner
    {
        public const int RoomSpawnMin = 3;
        public const int RoomSpawnMax = 5;

        /// <summary>今スポーン中の部屋で、抽選の代わりに先に置く敵（必ず出す敵）。部屋を抜けたら null。</summary>
        static List<GameObject> s_forcedForCurrentRoom;

        /// <summary>
        /// 今スポーン中の部屋で、上限付きエントリ（DungeonDepthEnemyPool.Entry.maxPerRoom）から何体置いたか。
        /// 部屋の外（廊下など）では null ＝ 上限を見ない（2026-10-12）。
        /// </summary>
        static Dictionary<DungeonDepthEnemyPool.Entry, int> s_roomCapCounts;

        // ───────────────────────────────────────────────
        //  敵レベル（深度スケーリング）
        //  ロスターが少ないため、深層の手応えはレベルで作る。
        //  深度は無限に伸びる想定なので上限は設けない。
        //  ステータス倍率は UnitStatsProfile 側（既定: 線形 +0.07/Lv）で伸びる。
        // ───────────────────────────────────────────────

        /// <summary>depth 0（1層目）の最低レベル。</summary>
        public const int BaseLevelAtFirstDepth = 1;

        /// <summary>1 層降りるごとに上がる最低レベル。</summary>
        public const int LevelPerDepth = 2;

        /// <summary>同一層内のレベルばらつき（最低レベル +0〜この値）。</summary>
        public const int LevelJitter = 2;

        public static void GetLevelRangeForDepth(int depth, out int minLevel, out int maxLevel)
        {
            int d = Mathf.Max(0, depth);
            minLevel = Mathf.Max(1, BaseLevelAtFirstDepth + d * LevelPerDepth);
            maxLevel = minLevel + Mathf.Max(0, LevelJitter);
        }

        public static int RollLevelForDepth(int depth)
        {
            GetLevelRangeForDepth(depth, out int minLevel, out int maxLevel);
            return Random.Range(minLevel, maxLevel + 1);
        }

        /// <summary>シード固定版。同じ rng・同じ depth なら同じレベルになる。</summary>
        public static int RollLevelForDepth(int depth, System.Random rng)
        {
            GetLevelRangeForDepth(depth, out int minLevel, out int maxLevel);
            if (rng == null)
                return Random.Range(minLevel, maxLevel + 1);

            return rng.Next(minLevel, maxLevel + 1);
        }

        public static void SpawnForLayer(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonLayerProfile layerProfile,
            Transform parent,
            DungeonModule entryStair = null,
            float moduleSpawnChance = 0.7f,
            int minPerModule = 0,
            int maxPerModule = 0,
            List<GameObject> outInstances = null,
            bool handPlacedSpawnsOnly = false)
        {
            if (layerProfile == null || !layerProfile.HasEnemySpawn)
                return;
            if (modules == null || modules.Count == 0)
                return;

            // 床占有グリッド。これがあるときは「実際に立てる床のセル」からしか座標を作らない。
            DungeonFloorGrid grid = DungeonFloorGridService.Get(depth);

            // 部屋の通し番号。生成順（PlacedModules の順）＝部屋列の番号と一致させる。
            int roomIndex = -1;

            // 固定編成用の「戦闘部屋の通し番号」。1 始まりで、Start 部屋のように
            // スポーン対象外の部屋は数えない。設計側が数える「1部屋目・2部屋目」と一致させる。
            int battleRoomIndex = 0;

            // 必ず出す敵（深度プールの guaranteeEach）を、抽選で埋まる部屋へ前もって振り分ける。
            // 抽選だけに任せると、ウィザードが 1 体も出ない層が普通に起きる。
            Dictionary<int, List<GameObject>> forcedByModule = PlanGuaranteedSpawns(depth, modules, layerProfile, entryStair);

            // 固定編成の「どこかの部屋に 1 回だけ出す敵」（例: 1層の見張り）。置く部屋を先に 1 つ決める。
            // 2026-10-22: 表の行ごとに別々の部屋を抽選する（見張り・炎のゴロツキ・水のゴロツキがそれぞれどこかの部屋に出る）。
            Dictionary<int, List<GameObject>> anyRoomByModule = PickAnyRoomModules(depth, modules, entryStair);

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                // グリッドのセルが持つモジュール index は、この modules 列に対するもの。
                var context = new ModuleContext(module, grid, i);

                // 番号は「飛ばした部屋」も数える。飛ばすと部屋列と番号がズレるため。
                if (module.kind == ModuleKind.Room)
                    roomIndex++;

                if (ShouldSkipModule(module, depth, entryStair))
                    continue;

                if (module.kind == ModuleKind.Room)
                {
                    battleRoomIndex++;

                    // 撮影ラン（2026-10-31）: ローテーションの敵から部屋ごとにランダム
                    if (VideoShootRun.Active)
                    {
                        SpawnFixedRoster(context, VideoShootRun.RollRoster(depth, battleRoomIndex), parent, depth, battleRoomIndex, outInstances);
                        continue;
                    }

                    // TGSデモの固定編成。抽選をやめて表のとおりに置く。
                    // その層に登録が1件でもあるなら、登録の無い部屋は敵ゼロにする
                    // （＝プールから漏れた敵が混ざらないことを保証する）。
                    TgsFixedSpawnTable fixedTable = TgsFixedSpawnTable.Active;
                    if (TgsDemoMode.UseFixedSpawnTable && fixedTable != null && fixedTable.HasDepth(depth))
                    {
                        List<GameObject> fixedRoster = fixedTable.TryGet(depth, battleRoomIndex, out List<GameObject> tableRoster)
                            ? tableRoster
                            : null;

                        if (anyRoomByModule != null && anyRoomByModule.TryGetValue(i, out List<GameObject> anyRoomPrefabs) && anyRoomPrefabs.Count > 0)
                        {
                            fixedRoster = fixedRoster != null ? new List<GameObject>(fixedRoster) : new List<GameObject>();
                            fixedRoster.AddRange(anyRoomPrefabs);
                            Debug.Log($"[TGS固定編成] depth={depth} どこかの部屋に出す敵 → 部屋{battleRoomIndex}('{module.name}') : "
                                + string.Join(", ", anyRoomPrefabs.ConvertAll(p => p != null ? p.name : "null")));
                        }

                        if (fixedRoster != null && fixedRoster.Count > 0)
                            SpawnFixedRoster(context, fixedRoster, parent, depth, battleRoomIndex, outInstances,
                                fixedTable.FirstHasShell(depth, battleRoomIndex));
                        else
                            Debug.LogWarning($"[TGS固定編成] depth={depth} 部屋{battleRoomIndex}('{module.name}') は表に無いので敵ゼロ。表の書き忘れならここを埋めること。");

                        continue;
                    }

                    // 部屋の型の抽選。型を引いて、その型の中身で部屋を埋める。
                    if (UsesRoomTemplates(layerProfile, depth))
                    {
                        SpawnRoomTemplate(context, layerProfile.roomTemplatePool, module, parent, depth, battleRoomIndex, outInstances);
                        continue;
                    }

                    int roomMin, roomMax;
                    List<int> seq = layerProfile.enemiesPerRoomSequence;
                    if (seq != null && roomIndex >= 0 && roomIndex < seq.Count)
                    {
                        // N 番目の部屋に置く数を直接指定。
                        roomMin = roomMax = Mathf.Max(0, seq[roomIndex]);
                    }
                    else if (layerProfile.enemiesPerRoom > 0)
                    {
                        // 層プロファイルで固定した数をそのまま使う。
                        // 乱数を挟まないので、層の総敵数が設計時に確定する。
                        roomMin = roomMax = layerProfile.enemiesPerRoom;
                    }
                    else
                    {
                        roomMin = minPerModule > 0 ? Mathf.Max(RoomSpawnMin, minPerModule) : RoomSpawnMin;
                        roomMax = maxPerModule > 0 ? Mathf.Max(roomMin, maxPerModule) : RoomSpawnMax;
                    }

                    List<GameObject> forced = null;
                    if (forcedByModule != null && forcedByModule.TryGetValue(i, out forced) && forced.Count > 0)
                    {
                        roomMin = Mathf.Max(roomMin, forced.Count);
                        roomMax = Mathf.Max(roomMax, roomMin);
                        Debug.Log($"[必ず出す敵] depth={depth} 部屋{battleRoomIndex}('{module.name}') に {string.Join(", ", forced.ConvertAll(f => f != null ? f.name : "null"))}");
                    }

                    s_forcedForCurrentRoom = forced;
                    s_roomCapCounts = new Dictionary<DungeonDepthEnemyPool.Entry, int>();
                    try
                    {
                        SpawnCountInModule(context, layerProfile, parent, depth, roomMin, roomMax, outInstances);
                    }
                    finally
                    {
                        s_roomCapCounts = null;
                        if (forced != null && forced.Count > 0)
                            Debug.LogWarning($"[必ず出す敵] depth={depth} 部屋{battleRoomIndex}('{module.name}') で {forced.Count} 体置けなかった（置き場所不足）。");
                        s_forcedForCurrentRoom = null;
                    }
                    continue;
                }

                // 部屋の型を使う層では、廊下・接合部には敵を置かない（部屋の中身だけで難しさを決める）。
                // 撮影ランも部屋だけ。
                if (UsesRoomTemplates(layerProfile, depth) || VideoShootRun.Active)
                    continue;

                if (layerProfile.enemiesPerCorridor > 0)
                {
                    // 廊下・接合部も固定。確率で出たり出なかったりすると、
                    // 「通路は安全」という読みが成立しない。
                    SpawnCountInModule(
                        context,
                        layerProfile,
                        parent,
                        depth,
                        layerProfile.enemiesPerCorridor,
                        layerProfile.enemiesPerCorridor,
                        outInstances);
                    continue;
                }

                if (handPlacedSpawnsOnly)
                {
                    List<DungeonEnemySpawnPoint> handPoints = CollectSpawnPoints(module);
                    if (handPoints.Count > 0)
                    {
                        for (int s = 0; s < handPoints.Count; s++)
                        {
                            GameObject instance = SpawnAtPoint(
                                context,
                                handPoints[s],
                                layerProfile,
                                parent,
                                depth);
                            if (instance != null)
                                outInstances?.Add(instance);
                        }

                        continue;
                    }
                }

                if (!ShouldSpawnInModule(module, moduleSpawnChance, out int minCount, out int maxCount))
                    continue;

                SpawnCountInModule(context, layerProfile, parent, depth, minCount, maxCount, outInstances);
            }
        }

        /// <summary>
        /// 必ず出す敵を、どの部屋に置くか決める。キー＝modules の index。
        /// 抽選で埋まる部屋（Room で、Start・階段・強制戦闘部屋でない）をシャッフルして順に 1 体ずつ振る ――
        /// 種類が部屋の数より多ければ同じ部屋に重ねる。固定編成（TGS の表）がある層では何もしない（表が正）。
        /// </summary>
        static Dictionary<int, List<GameObject>> PlanGuaranteedSpawns(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonLayerProfile layerProfile,
            DungeonModule entryStair)
        {
            var guaranteed = new List<GameObject>();
            layerProfile.CollectGuaranteedEnemyPrefabs(depth, guaranteed);
            if (guaranteed.Count == 0)
                return null;

            TgsFixedSpawnTable fixedTable = TgsFixedSpawnTable.Active;
            if (TgsDemoMode.UseFixedSpawnTable && fixedTable != null && fixedTable.HasDepth(depth))
                return null;

            // 部屋の型を使う層では「必ず出す敵」は使わない（型の側で保証する）。
            if (UsesRoomTemplates(layerProfile, depth))
                return null;

            var rooms = new List<int>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m.kind != ModuleKind.Room || ShouldSkipModule(m, depth, entryStair))
                    continue;
                rooms.Add(i);
            }

            if (rooms.Count == 0)
            {
                Debug.LogWarning($"[必ず出す敵] depth={depth} 置ける部屋が無いので {guaranteed.Count} 種を出せない。");
                return null;
            }

            for (int i = rooms.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (rooms[i], rooms[j]) = (rooms[j], rooms[i]);
            }

            var result = new Dictionary<int, List<GameObject>>();
            for (int g = 0; g < guaranteed.Count; g++)
            {
                int moduleIndex = rooms[g % rooms.Count];
                if (!result.TryGetValue(moduleIndex, out List<GameObject> list))
                {
                    list = new List<GameObject>();
                    result[moduleIndex] = list;
                }
                list.Add(guaranteed[g]);
            }
            return result;
        }

        /// <summary>固定編成をそのまま置く。体数はリストの長さ、種類は並び順。</summary>
        static void SpawnFixedRoster(
            ModuleContext context,
            List<GameObject> prefabs,
            Transform parent,
            int depth,
            int roomIndex,
            List<GameObject> outInstances,
            bool firstHasShell = false)
        {
            if (prefabs == null || prefabs.Count == 0)
                return;

            // 子ゴロツキ（群れ）は散らばらせず、あとで親分の周りに固めて置く（2026-11-06）
            List<GameObject> packPrefabs = null;
            List<GameObject> soloPrefabs = prefabs;
            for (int i = 0; i < prefabs.Count; i++)
            {
                if (prefabs[i] != null && prefabs[i].GetComponentInChildren<GorotsukiPackMember>(true) != null)
                {
                    if (packPrefabs == null)
                    {
                        packPrefabs = new List<GameObject>();
                        soloPrefabs = new List<GameObject>();
                        for (int j = 0; j < i; j++)
                            soloPrefabs.Add(prefabs[j]);
                    }
                    packPrefabs.Add(prefabs[i]);
                }
                else if (packPrefabs != null)
                    soloPrefabs.Add(prefabs[i]);
            }
            if (packPrefabs != null)
            {
                // 群れだけの部屋は、先頭の 1 体を「芯」として普通に置く
                if (soloPrefabs.Count == 0)
                {
                    soloPrefabs.Add(packPrefabs[0]);
                    packPrefabs.RemoveAt(0);
                }
                prefabs = soloPrefabs;
            }

            List<DungeonEnemySpawnPoint> points = CollectSpawnPoints(context.Module);
            int needed = Mathf.Max(0, prefabs.Count - points.Count);
            for (int n = 0; n < needed; n++)
            {
                List<DungeonEnemySpawnPoint> extra = CreateFallbackPoints(context, 1);
                if (extra.Count == 0)
                    break;
                points.AddRange(extra);
            }

            if (points.Count == 0)
            {
                Debug.LogWarning($"[TGS固定編成] depth={depth} roomIndex={roomIndex} room='{context.Module.name}' に置き場所が無く配置できません。");
                return;
            }

            List<DungeonEnemySpawnPoint> picked = PickWeightedPoints(points, Mathf.Min(prefabs.Count, points.Count));
            int placed = 0;
            GameObject firstInstance = null;
            for (int i = 0; i < prefabs.Count && i < picked.Count; i++)
            {
                if (prefabs[i] == null)
                    continue;

                GameObject instance = SpawnPrefabAtPoint(context, prefabs[i], picked[i], parent);
                if (instance == null)
                    continue;

                placed++;
                outInstances?.Add(instance);
                if (firstInstance == null)
                    firstInstance = instance;

                // 先頭の敵に殻を持たせる（剣を弾いて固まり、奪った技で崩れる。2026-10-21）
                if (firstHasShell && placed == 1)
                {
                    GorotsukiShellGuard shell = instance.GetComponentInChildren<GorotsukiShellGuard>(true);
                    if (shell != null)
                    {
                        shell.Arm();
                        Debug.Log($"[TGS固定編成] depth={depth} 部屋{roomIndex} の {instance.name} に殻を持たせた");
                    }
                }
            }

            int packPlaced = 0;
            if (packPrefabs != null && packPrefabs.Count > 0)
                packPlaced = SpawnPackAroundLeader(context, packPrefabs, parent, outInstances, firstInstance);

            Debug.Log($"[TGS固定編成] depth={depth} roomIndex={roomIndex} room='{context.Module.name}' → {placed}/{prefabs.Count} 体"
                + (packPrefabs != null ? $" ＋群れ {packPlaced}/{packPrefabs.Count} 体" : ""));
        }

        /// <summary>
        /// 子ゴロツキの群れを、部屋の親分（最初に置いたゴロツキ）の周りに渦巻き状に固めて置く。
        /// 置けない点は飛ばす。親分がいなければ何もしない（散らばるよりは少ない方がまし）。
        /// </summary>
        static int SpawnPackAroundLeader(ModuleContext context, List<GameObject> packPrefabs, Transform parent,
            List<GameObject> outInstances, GameObject leaderInstance)
        {
            if (leaderInstance == null)
                return 0;
            GorotsukiCombatAI leaderAi = leaderInstance.GetComponentInChildren<GorotsukiCombatAI>(true);
            Vector3 center = leaderInstance.transform.position;
            Quaternion rot = leaderInstance.transform.rotation;
            float baseAngle = Random.Range(0f, 360f);
            int placed = 0;
            int slot = 0;
            for (int i = 0; i < packPrefabs.Count; i++)
            {
                GameObject prefab = packPrefabs[i];
                if (prefab == null)
                    continue;
                GorotsukiPackMember marker = prefab.GetComponentInChildren<GorotsukiPackMember>(true);
                float maxR = marker != null ? marker.ClusterRadius : 5f;
                bool done = false;
                for (int attempt = 0; attempt < 6 && !done; attempt++, slot++)
                {
                    // 黄金角の渦巻き: 内側から外へ、重ならないように埋まる
                    float r = Mathf.Min(maxR + 1.5f, 1.6f + 0.95f * Mathf.Sqrt(slot));
                    float a = (baseAngle + slot * 137.5f) * Mathf.Deg2Rad;
                    Vector3 desired = center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    if (!TryResolveSpawnPosition(context, desired, out Vector3 pos))
                        continue;
                    Vector3 dd = pos - desired; dd.y = 0f;
                    if (dd.sqrMagnitude > 1.2f * 1.2f)
                        continue;   // 壁の向こうへ押し出された点は使わない
                    GameObject inst = EnemyPrefabInstantiate.Instantiate(prefab, pos, rot);
                    if (inst == null)
                        continue;
                    if (parent != null)
                        inst.transform.SetParent(parent, true);
                    NavMeshAgent agent = inst.GetComponentOrNull<NavMeshAgent>() ?? inst.GetComponentInChildren<NavMeshAgent>(true);
                    if (agent != null)
                        NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, 1.5f, 4f);
                    GorotsukiPackMember member = inst.GetComponentInChildren<GorotsukiPackMember>(true);
                    if (member != null)
                        member.SetLeader(leaderAi);
                    outInstances?.Add(inst);
                    placed++;
                    done = true;
                }
            }
            return placed;
        }

        /// <summary>この層で部屋の型の抽選を使うか。固定編成表がある層では使わない。</summary>
        static bool UsesRoomTemplates(DungeonLayerProfile layerProfile, int depth)
        {
            if (layerProfile == null || layerProfile.roomTemplatePool == null)
                return false;
            if (!layerProfile.roomTemplatePool.AppliesTo(depth))
                return false;

            TgsFixedSpawnTable fixedTable = TgsFixedSpawnTable.Active;
            if (TgsDemoMode.UseFixedSpawnTable && fixedTable != null && fixedTable.HasDepth(depth))
                return false;

            return true;
        }

        static void SpawnRoomTemplate(
            ModuleContext context,
            DungeonRoomTemplatePool pool,
            DungeonModule module,
            Transform parent,
            int depth,
            int battleRoomIndex,
            List<GameObject> outInstances)
        {
            DungeonRoomTemplatePool.Template template = pool.Pick(depth, battleRoomIndex, out bool guaranteed);
            if (template == null)
            {
                Debug.LogWarning($"[部屋の型] depth={depth} 部屋{battleRoomIndex}('{module.name}') に出せる型が無いので敵ゼロ。");
                return;
            }

            List<GameObject> roster = pool.RollRoster(template);
            FloorSectionPlan.ApplyToRoster(roster, depth);   // 深い区切りほど 1 部屋の敵が増える（2026-11-14）
            Debug.Log($"[部屋の型] depth={depth} 部屋{battleRoomIndex}('{module.name}') = {template.displayName}"
                + (guaranteed ? "（保証）" : "")
                + $" : {string.Join(", ", roster.ConvertAll(r => r != null ? r.name : "null"))}");

            SpawnFixedRoster(context, roster, parent, depth, battleRoomIndex, outInstances);
        }

        static bool ShouldSkipModule(DungeonModule module, int depth, DungeonModule entryStair)
        {
            if (module == entryStair)
                return true;

            // Start 部屋には深度を問わず敵を出さない。
            //
            // ここは以前 depth == 0 のときだけ除外していたが、それでは足りない。
            // 階層はショップを挟んで進むので、2 層目以降も
            // DungeonRunController.BuildLayer は anchorStair == null の
            // 「Start 起点のスタンドアロン層」として生成し、entryStair に null を入れる
            // （DungeonRunController の RegisterLayer 呼び出し参照）。
            // その結果 entryStair による除外が効かず、しかも
            // TryResolveLayerSpawnPosition は entryStair が null だとモジュール順の先頭
            // ＝この Start 部屋をプレイヤーの降り立つ場所に選ぶ。
            // つまり「プレイヤーが到着した瞬間、目の前に敵がいる」状態になっていた。
            //
            // DungeonStartRoomSanctuary は深度に関係なく kind == Start を聖域として
            // 登録しており（未検知の敵は侵入できない）、この除外条件だけが取り残されていた。
            if (module.kind == ModuleKind.Start)
                return true;

            // 階段部屋（降り口）には敵を出さない。
            // 「もう降りるか、まだ漁るか」を落ち着いて選ばせる部屋なので、
            // 到着側（entryStair）と同じく安全地帯として扱う。
            if (module.kind == ModuleKind.Stair)
                return true;

            if (module.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
                return true;

            // 静かな部屋（登攀者の礼拝堂など。2026-11-09）には敵を出さない
            if (module.GetComponentInChildren<DungeonQuietRoom>(true) != null)
                return true;

            return false;
        }

        /// <summary>強制戦闘部屋の宝箱トリガー時スポーン。</summary>
        public static void SpawnForForcedCombatModule(
            DungeonModule module,
            DungeonLayerProfile layerProfile,
            Transform parent,
            int depth,
            int minCount,
            int maxCount,
            List<GameObject> outInstances,
            List<DungeonEnemySpawnPoint> explicitPoints = null)
        {
            if (module == null || layerProfile == null || !layerProfile.HasEnemySpawn)
                return;

            int min = Mathf.Max(1, minCount);
            int max = Mathf.Max(min, maxCount);

            ModuleContext context = ModuleContext.Resolve(module, depth);

            if (explicitPoints != null && explicitPoints.Count > 0)
            {
                SpawnCountAtPoints(context, explicitPoints, layerProfile, parent, depth, min, max, outInstances);
                return;
            }

            SpawnCountInModule(context, layerProfile, parent, depth, min, max, outInstances);
        }

        /// <summary>
        /// スポーン位置を解決するときに要る情報一式。
        /// モジュール本体だけでなく、そのモジュールが床占有グリッド上のどの index かを持つ。
        /// </summary>
        readonly struct ModuleContext
        {
            public readonly DungeonModule Module;
            public readonly DungeonFloorGrid Grid;
            public readonly int ModuleIndex;

            public ModuleContext(DungeonModule module, DungeonFloorGrid grid, int moduleIndex)
            {
                Module = module;
                Grid = grid;
                ModuleIndex = moduleIndex;
            }

            /// <summary>このモジュールに「立てるセル」が実際にあるか。</summary>
            public bool HasGrid =>
                Grid != null && ModuleIndex >= 0 && Grid.WalkableCellCount(ModuleIndex) > 0;

            public static ModuleContext Resolve(DungeonModule module, int depth) =>
                new(
                    module,
                    DungeonFloorGridService.Get(depth),
                    DungeonFloorGridService.GetModuleIndex(depth, module));

            /// <summary>スポーン点しか手元に無い呼び出し口用。親を辿ってモジュールを引く。</summary>
            public static ModuleContext FromPoint(DungeonEnemySpawnPoint point, int depth)
            {
                DungeonModule module = point != null
                    ? point.GetComponentInParent<DungeonModule>(true)
                    : null;
                return Resolve(module, depth);
            }
        }

        static void SpawnCountAtPoints(
            ModuleContext context,
            IReadOnlyList<DungeonEnemySpawnPoint> points,
            DungeonLayerProfile layerProfile,
            Transform parent,
            int depth,
            int minCount,
            int maxCount,
            List<GameObject> outInstances)
        {
            if (points == null || points.Count == 0)
                return;

            int spawnCount = Random.Range(minCount, maxCount + 1);
            spawnCount = Mathf.Min(spawnCount, points.Count);
            List<DungeonEnemySpawnPoint> picked = PickWeightedPoints(points, spawnCount);
            for (int s = 0; s < picked.Count; s++)
            {
                GameObject instance = SpawnAtPoint(context, picked[s], layerProfile, parent, depth);
                if (instance != null)
                    outInstances?.Add(instance);
            }
        }

        static void SpawnCountInModule(
            ModuleContext context,
            DungeonLayerProfile layerProfile,
            Transform parent,
            int depth,
            int minCount,
            int maxCount,
            List<GameObject> outInstances)
        {
            DungeonModule module = context.Module;
            if (module == null)
                return;

            int spawnCount = Random.Range(minCount, maxCount + 1);
            if (spawnCount <= 0)
                return;

            List<DungeonEnemySpawnPoint> points = CollectSpawnPoints(module);

            // 手置き点が足りない分だけ補う。以前はここで常に RoomSpawnMax(5) 個まで作っていたが、
            // 余った点は使われないまま残るだけなので、必要数ちょうどにする。
            int needed = Mathf.Max(0, spawnCount - points.Count);
            for (int n = 0; n < needed; n++)
            {
                List<DungeonEnemySpawnPoint> extra = CreateFallbackPoints(context, 1);
                if (extra.Count == 0)
                    break;
                points.AddRange(extra);
            }

            if (points.Count == 0)
                return;

            spawnCount = Mathf.Min(spawnCount, points.Count);
            List<DungeonEnemySpawnPoint> picked = PickWeightedPoints(points, spawnCount);
            for (int s = 0; s < picked.Count; s++)
            {
                GameObject instance = SpawnAtPoint(
                    context,
                    picked[s],
                    layerProfile,
                    parent,
                    depth);
                if (instance != null)
                    outInstances?.Add(instance);
            }
        }

        static GameObject ResolveSpawnPrefab(DungeonLayerProfile layerProfile, int depth)
        {
            if (layerProfile == null)
                return null;

            // 部屋の中では「1 部屋に何体まで」の上限を見る。上限に達したエントリを外して引き直す。
            DungeonDepthEnemyPool pool = layerProfile.depthEnemyPool;
            if (pool != null && s_roomCapCounts != null)
            {
                GameObject capped = pool.Roll(depth, e => e.maxPerRoom <= 0
                    || !s_roomCapCounts.TryGetValue(e, out int n) || n < e.maxPerRoom);
                if (capped != null)
                    return capped;
            }

            return layerProfile.RollEnemyPrefab(depth);
        }

        /// <summary>置いた敵が上限付きエントリの敵なら、今の部屋の数に足す。</summary>
        static void NoteRoomCap(DungeonLayerProfile layerProfile, GameObject prefab, int depth)
        {
            if (s_roomCapCounts == null || layerProfile == null || layerProfile.depthEnemyPool == null)
                return;

            DungeonDepthEnemyPool.Entry entry = layerProfile.depthEnemyPool.FindCappedEntry(prefab, depth);
            if (entry == null)
                return;

            s_roomCapCounts.TryGetValue(entry, out int n);
            s_roomCapCounts[entry] = n + 1;
        }

        /// <summary>
        /// 固定編成表の「どこかの部屋に出す敵」を置く部屋（modules の index）を 1 つ選ぶ。無ければ -1。
        /// 抽選で埋まる部屋（Room で、Start・階段・強制戦闘部屋でない）から無作為に選ぶ。
        /// </summary>
        static Dictionary<int, List<GameObject>> PickAnyRoomModules(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonModule entryStair)
        {
            TgsFixedSpawnTable fixedTable = TgsFixedSpawnTable.Active;
            if (!TgsDemoMode.UseFixedSpawnTable || fixedTable == null || !fixedTable.HasDepth(depth))
                return null;
            if (!fixedTable.TryGetAnyRoomGroups(depth, out List<List<GameObject>> groups))
                return null;

            var result = new Dictionary<int, List<GameObject>>();
            var used = new HashSet<int>();
            foreach (List<GameObject> g in groups)
            {
                int m = PickAnyRoomModule(depth, modules, entryStair, used);
                if (m < 0) continue;
                used.Add(m);
                if (!result.TryGetValue(m, out List<GameObject> list))
                    result[m] = list = new List<GameObject>();
                list.AddRange(g);
            }
            return result;
        }

        static int PickAnyRoomModule(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonModule entryStair,
            HashSet<int> avoid)
        {

            var rooms = new List<int>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m.kind != ModuleKind.Room || ShouldSkipModule(m, depth, entryStair))
                    continue;
                rooms.Add(i);
            }

            if (rooms.Count == 0)
            {
                Debug.LogWarning($"[TGS固定編成] depth={depth} どこかの部屋に出す敵を置ける部屋が無い。");
                return -1;
            }

            // 1 部屋目（Start の次に入る部屋＝生成順で最初の戦闘部屋）には出さない（2026-10-12 自分の指示）。
            // 2026-10-21: 1・2 部屋目は殻のゴロツキで「奪った技を使う」を覚える部屋なので、見張りはその後（3 部屋目以降）にする。
            // 何も覚えていないうちに見張り（剣が届かない）に当たると、何をすればいいか分からず詰まるため。
            int skipFirst = depth == 0 ? 2 : 1;
            while (skipFirst-- > 0 && rooms.Count > 1)
                rooms.RemoveAt(0);

            // まだ使っていない部屋を優先（無ければ同じ部屋に重ねる）
            var fresh = rooms.FindAll(r => avoid == null || !avoid.Contains(r));
            if (fresh.Count > 0) rooms = fresh;
            return rooms[Random.Range(0, rooms.Count)];
        }

        static bool ShouldSpawnInModule(
            DungeonModule module,
            float moduleSpawnChance,
            out int minCount,
            out int maxCount)
        {
            minCount = 0;
            maxCount = 2;

            switch (module.kind)
            {
                case ModuleKind.Boss:
                    minCount = 1;
                    maxCount = 3;
                    return true;

                case ModuleKind.Start:
                    minCount = 0;
                    maxCount = 1;
                    return Random.value <= moduleSpawnChance * 0.25f;

                case ModuleKind.Corridor:
                    minCount = 0;
                    maxCount = 1;
                    return Random.value <= moduleSpawnChance * 0.4f;

                case ModuleKind.Junction:
                    minCount = 0;
                    maxCount = 1;
                    return Random.value <= moduleSpawnChance * 0.5f;

                case ModuleKind.Stair:
                    minCount = 0;
                    maxCount = 1;
                    return Random.value <= moduleSpawnChance * 0.3f;

                case ModuleKind.Vault:   // 宝物庫には敵を置かない（2026-11-04）
                    minCount = 0;
                    maxCount = 0;
                    return false;

                default:
                    minCount = 1;
                    maxCount = 2;
                    return Random.value <= moduleSpawnChance;
            }
        }

        static List<DungeonEnemySpawnPoint> CollectSpawnPoints(DungeonModule module)
        {
            var raw = new List<DungeonEnemySpawnPoint>();
            module.GetComponentsInChildren(true, raw);

            var list = new List<DungeonEnemySpawnPoint>();
            for (int i = 0; i < raw.Count; i++)
            {
                if (raw[i] != null && raw[i].Weight > 0)
                    list.Add(raw[i]);
            }

            return list;
        }

        // ───────────────────────────────────────────────
        //  フォールバックスポーン点の生成
        //
        //  かつてはモジュール全体の AABB からリング状に座標を取っていたが、
        //  AABB には壁も天井も含まれるうえ、六角部屋・洞窟・リング状ボス部屋・L 字部屋では
        //  AABB の大半が床の外なので、敵が壁の中やマップの外に立った。
        //
        //  今は床占有グリッド（<see cref="DungeonFloorGrid"/>）のセルからしか座標を作らない。
        //  グリッドはベイク済み NavMesh を実際にラスタライズしたものなので、
        //  返ってくる座標は定義上かならず「歩ける床の上」かつ「そのモジュールの中」になる。
        //  グリッドが無い場合（Hub など生成器を通らない場面）だけ、床メッシュ単位の
        //  旧サンプリングにフォールバックする。
        // ───────────────────────────────────────────────

        /// <summary>床の縁（壁際）を避けるための内側マージン。</summary>
        const float FloorSampleInset = 0.6f;

        /// <summary>敵が壁にめり込まないための、壁からの最低距離(m)。</summary>
        const float SpawnWallClearance = 0.9f;

        /// <summary>フォールバック点の NavMesh 吸着半径。広げると部屋の外へ出る。</summary>
        const float FallbackNavSampleRadius = 1.2f;

        /// <summary>1 点あたりの棄却サンプリング試行回数。</summary>
        const int FallbackSampleAttempts = 24;

        /// <summary>既存スポーン点との最低間隔（前半の試行のみ適用）。</summary>
        const float FallbackMinSeparation = 1.2f;

        static List<DungeonEnemySpawnPoint> CreateFallbackPoints(ModuleContext context, int count)
        {
            var created = new List<DungeonEnemySpawnPoint>();
            DungeonModule module = context.Module;
            if (module == null || count <= 0)
                return created;

            List<DungeonEnemySpawnPoint> existing = CollectSpawnPoints(module);
            var taken = new List<Vector3>(existing.Count + count);
            for (int i = 0; i < existing.Count; i++)
            {
                if (existing[i] != null)
                    taken.Add(existing[i].WorldPosition);
            }

            for (int i = 0; i < count; i++)
            {
                if (!TryPickFallbackPosition(context, taken, out Vector3 pos))
                    continue;

                var go = new GameObject("FallbackEnemySpawn");
                go.transform.SetParent(module.transform, false);
                go.transform.position = pos;

                Vector3 lookTarget = module.GetMinimapCenter();
                Vector3 flat = new Vector3(lookTarget.x - pos.x, 0f, lookTarget.z - pos.z);
                go.transform.rotation = flat.sqrMagnitude > 0.0001f
                    ? Quaternion.LookRotation(flat, Vector3.up)
                    : Quaternion.identity;

                created.Add(go.AddComponent<DungeonEnemySpawnPoint>());
                taken.Add(pos);
            }

            // 1 点も置けなかった場合、以前は AABB リング方式に落として
            // 「とにかくどこかに湧かせて」いた。それがマップ外スポーンの主因だったので、
            // 今は素直に諦める。敵が 1 体少ないことより、壁の中に立つ方が壊れている。
            if (created.Count == 0)
            {
                Debug.LogWarning(
                    $"[DungeonEnemySpawnPlanner] モジュール '{module.name}' に敵を置ける床が"
                    + "見つからなかったため、このモジュールのスポーンを見送りました。"
                    + " 床メッシュ名（floor を含むか）と NavMesh のベイク結果を確認してください。",
                    module);
            }

            return created;
        }

        /// <summary>
        /// フォールバック 1 点ぶんの座標を決める。
        /// グリッドがあればそれだけを使い、無いときだけ旧方式（床 AABB からの棄却サンプリング）に落とす。
        /// </summary>
        static bool TryPickFallbackPosition(
            ModuleContext context,
            List<Vector3> taken,
            out Vector3 result)
        {
            if (context.HasGrid
                && context.Grid.TrySampleSpawnPosition(
                    context.ModuleIndex,
                    SpawnWallClearance,
                    taken,
                    FallbackMinSeparation,
                    out result))
            {
                return true;
            }

            result = default;
            DungeonModule module = context.Module;
            if (module == null)
                return false;

            List<Bounds> floors = CollectSpawnableFloors(module);
            if (floors.Count == 0)
                return false;

            float totalArea = 0f;
            for (int i = 0; i < floors.Count; i++)
                totalArea += FootprintArea(floors[i]);

            if (totalArea <= 0f)
                return false;

            return TrySampleFloorPosition(module, floors, totalArea, taken, out result);
        }

        static bool TrySampleFloorPosition(
            DungeonModule module,
            List<Bounds> floors,
            float totalArea,
            List<Vector3> existing,
            out Vector3 result)
        {
            result = default;

            for (int attempt = 0; attempt < FallbackSampleAttempts; attempt++)
            {
                Bounds floor = PickFloorWeighted(floors, totalArea);

                float insetX = Mathf.Min(FloorSampleInset, floor.extents.x * 0.4f);
                float insetZ = Mathf.Min(FloorSampleInset, floor.extents.z * 0.4f);

                float x = Random.Range(floor.min.x + insetX, floor.max.x - insetX);
                float z = Random.Range(floor.min.z + insetZ, floor.max.z - insetZ);

                // 傾斜床（石球部屋の通路など）は AABB が厚いので、
                // 実際の床面を上から撃ち下ろして拾う。
                Vector3 seed;
                Vector3 probe = new Vector3(x, floor.max.y + 1f, z);
                if (Physics.Raycast(
                        probe,
                        Vector3.down,
                        out RaycastHit ground,
                        floor.size.y + 4f,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                {
                    seed = ground.point + Vector3.up * 0.08f;
                }
                else
                {
                    seed = new Vector3(x, floor.center.y, z);
                }

                if (!NavMesh.SamplePosition(seed, out NavMeshHit hit, FallbackNavSampleRadius, NavMesh.AllAreas))
                    continue;

                // 吸着先が床の外（＝部屋の外）に出ていないか必ず確認する。
                if (!IsInsideFloors(floors, hit.position, 0.5f))
                    continue;

                // 前半の試行では敵同士の間隔も確保する。
                // 詰まってきたら間隔条件を捨ててでも部屋の中に置く。
                bool enforceSpacing = attempt < FallbackSampleAttempts / 2;
                if (enforceSpacing && IsTooCloseToExisting(existing, hit.position))
                    continue;

                result = hit.position;
                return true;
            }

            return false;
        }

        /// <summary>
        /// スポーン抽選に使う床メッシュ。接続トンネルの床は「部屋の外」扱いで除外する
        /// （そこに湧くと隣モジュールに立っているように見える）。
        /// </summary>
        static List<Bounds> CollectSpawnableFloors(DungeonModule module)
        {
            var result = new List<Bounds>(8);

            Renderer[] renderers = module.GetComponentsInChildren<Renderer>(true);
            var all = new List<Bounds>(8);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !DungeonModule.IsFloorRenderer(renderer))
                    continue;

                Bounds b = renderer.bounds;
                if (FootprintArea(b) <= 0.01f)
                    continue;

                all.Add(b);
                if (IsConnectorFloor(renderer))
                    continue;

                result.Add(b);
            }

            return result.Count > 0 ? result : all;
        }

        static bool IsConnectorFloor(Renderer renderer)
        {
            for (Transform t = renderer.transform; t != null; t = t.parent)
            {
                string n = t.name;
                if (string.IsNullOrEmpty(n))
                    continue;

                if (n.IndexOf("tunnel", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("connector", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("socket", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        static float FootprintArea(Bounds b) => Mathf.Max(0f, b.size.x) * Mathf.Max(0f, b.size.z);

        static Bounds PickFloorWeighted(List<Bounds> floors, float totalArea)
        {
            float roll = Random.Range(0f, totalArea);
            float acc = 0f;
            for (int i = 0; i < floors.Count; i++)
            {
                acc += FootprintArea(floors[i]);
                if (roll < acc)
                    return floors[i];
            }

            return floors[floors.Count - 1];
        }

        static bool IsInsideFloors(List<Bounds> floors, Vector3 worldPosition, float margin)
        {
            for (int i = 0; i < floors.Count; i++)
            {
                Bounds b = floors[i];
                if (worldPosition.x >= b.min.x - margin
                    && worldPosition.x <= b.max.x + margin
                    && worldPosition.z >= b.min.z - margin
                    && worldPosition.z <= b.max.z + margin)
                {
                    return true;
                }
            }

            return false;
        }

        static bool IsTooCloseToExisting(List<Vector3> existing, Vector3 pos)
        {
            if (existing == null)
                return false;

            float sqr = FallbackMinSeparation * FallbackMinSeparation;
            for (int i = 0; i < existing.Count; i++)
            {
                if ((existing[i] - pos).sqrMagnitude < sqr)
                    return true;
            }

            return false;
        }

        static List<DungeonEnemySpawnPoint> PickWeightedPoints(
            IReadOnlyList<DungeonEnemySpawnPoint> points,
            int count)
        {
            var picked = new List<DungeonEnemySpawnPoint>(count);
            var pool = new List<DungeonEnemySpawnPoint>(points.Count);
            for (int i = 0; i < points.Count; i++)
                pool.Add(points[i]);

            for (int n = 0; n < count && pool.Count > 0; n++)
            {
                int totalWeight = 0;
                for (int i = 0; i < pool.Count; i++)
                    totalWeight += pool[i].Weight;

                if (totalWeight <= 0)
                    break;

                int roll = Random.Range(0, totalWeight);
                int acc = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    acc += pool[i].Weight;
                    if (roll >= acc)
                        continue;

                    picked.Add(pool[i]);
                    pool.RemoveAt(i);
                    break;
                }
            }

            return picked;
        }

        /// <summary>強制戦闘など、カタログではなく指定 Prefab をスポーン点へ配置。</summary>
        public static void SpawnFixedPrefabsAtPoints(
            GameObject enemyPrefab,
            IReadOnlyList<DungeonEnemySpawnPoint> points,
            Transform parent,
            int depth,
            int spawnCount,
            List<GameObject> outInstances)
        {
            if (enemyPrefab == null || points == null || points.Count == 0 || spawnCount <= 0)
                return;

            int count = Mathf.Min(spawnCount, points.Count);
            List<DungeonEnemySpawnPoint> picked = PickWeightedPoints(points, count);
            for (int i = 0; i < picked.Count; i++)
            {
                ModuleContext context = ModuleContext.FromPoint(picked[i], depth);
                GameObject instance = SpawnPrefabAtPoint(context, enemyPrefab, picked[i], parent);
                if (instance != null)
                    outInstances?.Add(instance);
            }
        }

        static GameObject SpawnPrefabAtPoint(
            ModuleContext context,
            GameObject enemyPrefab,
            DungeonEnemySpawnPoint point,
            Transform parent)
        {
            if (enemyPrefab == null || point == null)
                return null;

            // 床の上に置けないなら、置かない。
            // 以前はここで最終的に「NavMesh を半径16mで探す」「見つからなければ生座標のまま置く」と
            // していたため、隣の部屋・通路・屋根の上・マップ外に敵が出現していた。
            if (!TryResolveSpawnPosition(context, point.WorldPosition, out Vector3 spawnPos))
            {
                Debug.LogWarning(
                    "[DungeonEnemySpawnPlanner] 床の上に着地させられないスポーン点を破棄しました: "
                    + $"module={(context.Module != null ? context.Module.name : "(不明)")} pos={point.WorldPosition}",
                    context.Module);
                return null;
            }

            // 部屋の 1 階（出入口の床の高さ）以外には出さない（2026-11-10 本人「子ごろつきだけが下に降りてきた」）。
            // 大広間・崩れた吹き抜けの 2 階の回廊などに群れの親が出て、子だけが降りてきていた
            if (!IsOnMainFloor(context.Module, spawnPos))
            {
                Debug.Log("[DungeonEnemySpawnPlanner] 1 階でないスポーン点は使わない: " + (context.Module != null ? context.Module.name : "-") + " y=" + spawnPos.y.ToString("F1"), context.Module);
                return null;
            }

            GameObject instance = EnemyPrefabInstantiate.Instantiate(enemyPrefab, spawnPos, point.WorldRotation);
            if (instance == null)
                return null;

            if (parent != null)
                instance.transform.SetParent(parent, true);

            NavMeshAgent agent = instance.GetComponentOrNull<NavMeshAgent>()
                ?? instance.GetComponentInChildren<NavMeshAgent>(true);
            if (agent != null)
            {
                // spawnPos は既に NavMesh 上なので通常この呼び出しは即 return する。
                // 保険で残すが、救済範囲は狭くする。真下 48m まで探すと下の階へ落ちる。
                NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, 1.5f, 4f);
            }

            return instance;
        }

        /// <summary>
        /// スポーン座標を「そのモジュールの歩ける床の上」に載せる。載せられなければ false。
        ///
        /// 床占有グリッドがあるときは、そのモジュールに属するセルの中からしか答えを返さない。
        /// つまりどれだけ探しても隣の部屋・通路・屋根の上へは出ない。
        /// グリッドが無いときだけ、床 AABB で制約した NavMesh 吸着に落とす。
        /// </summary>
        /// <summary>部屋の 1 階（使っている出入口の床の高さ）から ±1.2m 以内か。出入口が無い部屋はいつも true。</summary>
        static bool IsOnMainFloor(DungeonModule module, Vector3 pos)
        {
            if (module == null) return true;
            float best = float.MaxValue; bool any = false;
            foreach (var s in module.Sockets)
            {
                if (s == null) continue;
                any = true;
                float d = Mathf.Abs(pos.y - s.transform.position.y);
                if (d < best) best = d;
            }
            return !any || best <= 1.2f;
        }

        static bool TryResolveSpawnPosition(ModuleContext context, Vector3 desired, out Vector3 result)
        {
            if (context.HasGrid)
            {
                // まず同じモジュールの床の上で最寄りを探す。
                if (context.Grid.TryGetNearestWalkable(desired, 3f, context.ModuleIndex, out result))
                    return true;

                // 手置き点が接続トンネル寄りに置かれている場合の救済。
                // モジュール指定を外すが、探索半径は 1.5m に絞るので遠くへは飛ばない。
                if (context.Grid.TryGetNearestWalkable(desired, 1.5f, -1, out result))
                    return true;

                result = default;
                return false;
            }

            List<Bounds> floors = null;
            DungeonModule module = context.Module;
            if (module != null)
            {
                floors = CollectSpawnableFloors(module);
                if (floors.Count == 0)
                    floors = null;
            }

            if (TrySampleConstrained(desired, 1.5f, floors, out result))
                return true;
            if (TrySampleConstrained(desired, 4f, floors, out result))
                return true;

            if (Physics.Raycast(
                    desired + Vector3.up * 4f,
                    Vector3.down,
                    out RaycastHit ground,
                    32f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore)
                && TrySampleConstrained(ground.point + Vector3.up * 0.08f, 4f, floors, out result))
            {
                return true;
            }

            result = default;
            return false;
        }

        static bool TrySampleConstrained(Vector3 position, float radius, List<Bounds> floors, out Vector3 result)
        {
            result = position;
            if (!NavMesh.SamplePosition(position, out NavMeshHit hit, radius, NavMesh.AllAreas))
                return false;

            if (floors != null && !IsInsideFloors(floors, hit.position, 0.5f))
                return false;

            result = hit.position;
            return true;
        }

        static GameObject SpawnAtPoint(
            ModuleContext context,
            DungeonEnemySpawnPoint point,
            DungeonLayerProfile layerProfile,
            Transform parent,
            int depth)
        {
            if (point == null)
                return null;

            // 必ず出す敵が残っていれば、抽選より先にそれを置く。置けなかったら次の点で再挑戦する。
            bool forced = s_forcedForCurrentRoom != null && s_forcedForCurrentRoom.Count > 0;
            GameObject enemyPrefab = forced ? s_forcedForCurrentRoom[0] : ResolveSpawnPrefab(layerProfile, depth);
            if (enemyPrefab == null)
                return null;

            GameObject instance = SpawnPrefabAtPoint(context, enemyPrefab, point, parent);
            if (forced && instance != null)
                s_forcedForCurrentRoom.RemoveAt(0);
            if (instance != null)
                NoteRoomCap(layerProfile, enemyPrefab, depth);
            return instance;
        }

    }
}
