using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// フェーズB：プレイヤーが接近帯に入った視界外部屋へ、予兆なしで敵をスポーンする。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonRoomDangerSpawnController : MonoBehaviour
    {
        const float ProximityPollInterval = 0.2f;

        readonly HashSet<int> resolvedModules = new();
        readonly List<Coroutine> runningSpawns = new();
        readonly List<int> pendingArmIndices = new();

        int depth;
        int layerSeed;
        IReadOnlyList<DungeonModule> modules;
        DungeonLayerProfile layerProfile;
        DungeonDangerSpawnCatalog catalog;
        Transform enemyRoot;
        Dictionary<int, DungeonRoomDangerPlan> plans;
        float nextProximityCheckTime;

        public void Initialize(
            int layerDepth,
            IReadOnlyList<DungeonModule> layerModules,
            DungeonLayerProfile profile,
            DungeonDangerSpawnCatalog spawnCatalog,
            Transform parent,
            DungeonModule entryStair,
            int seed)
        {
            depth = layerDepth;
            layerSeed = seed;
            modules = layerModules;
            layerProfile = profile;
            catalog = spawnCatalog;
            enemyRoot = parent != null ? parent : transform;
            plans = DungeonRoomDangerAllocator.BuildPlans(
                depth, modules, catalog, profile, entryStair, fixedSeed: seed);

            DungeonStartRoomSanctuary.RegisterFromModules(modules, entryStair);
            CachePendingArmIndices();
            nextProximityCheckTime = 0f;
        }

        void OnDestroy()
        {
            for (int i = 0; i < runningSpawns.Count; i++)
            {
                if (runningSpawns[i] != null)
                    StopCoroutine(runningSpawns[i]);
            }

            runningSpawns.Clear();
            DungeonStartRoomSanctuary.Clear();
        }

        void Update()
        {
            if (!isActiveAndEnabled || catalog == null || pendingArmIndices.Count == 0)
                return;

            if (Time.unscaledTime < nextProximityCheckTime)
                return;

            nextProximityCheckTime = Time.unscaledTime + ProximityPollInterval;
            EvaluateProximitySpawns();
        }

        void CachePendingArmIndices()
        {
            pendingArmIndices.Clear();
            if (plans == null)
                return;

            foreach (KeyValuePair<int, DungeonRoomDangerPlan> kv in plans)
            {
                DungeonRoomDangerPlan plan = kv.Value;
                if (plan == null || plan.RoomDangerBudget <= 0 || plan.EnemyComposition.Count == 0)
                    continue;
                pendingArmIndices.Add(kv.Key);
            }
        }

        void EvaluateProximitySpawns()
        {
            float armMin = Mathf.Max(0.5f, catalog.proximityArmMinMeters);
            float armMax = Mathf.Max(armMin + 0.5f, catalog.proximityArmMaxMeters);
            Vector3 playerPos = ResolvePlayerPosition();

            for (int i = pendingArmIndices.Count - 1; i >= 0; i--)
            {
                int moduleIndex = pendingArmIndices[i];
                if (resolvedModules.Contains(moduleIndex))
                {
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                if (modules == null || moduleIndex < 0 || moduleIndex >= modules.Count)
                {
                    MarkResolved(moduleIndex);
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                DungeonModule module = modules[moduleIndex];
                if (module == null)
                {
                    MarkResolved(moduleIndex);
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                // 既に部屋内＝目の前ポップイン防止。スキップ確定。
                if (module.ContainsWorldPositionXZ(playerPos))
                {
                    MarkResolved(moduleIndex);
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                float dist = DistanceXZ(playerPos, module.WorldBoundsForOverlap().center);
                if (dist < armMin)
                {
                    // 帯を通り過ぎて近すぎた → 空のまま確定。
                    MarkResolved(moduleIndex);
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                if (dist > armMax)
                    continue;

                if (!plans.TryGetValue(moduleIndex, out DungeonRoomDangerPlan plan))
                {
                    MarkResolved(moduleIndex);
                    pendingArmIndices.RemoveAt(i);
                    continue;
                }

                MarkResolved(moduleIndex);
                pendingArmIndices.RemoveAt(i);
                runningSpawns.Add(StartCoroutine(CoSpawnModule(plan)));
            }
        }

        void MarkResolved(int moduleIndex) => resolvedModules.Add(moduleIndex);

        IEnumerator CoSpawnModule(DungeonRoomDangerPlan plan)
        {
            DungeonModule module = modules[plan.ModuleIndex];
            if (module == null || catalog == null)
                yield break;

            Vector3 playerPos = ResolvePlayerPosition();
            Vector3 entryPoint = DungeonDangerSpawnPositionResolver.ResolveEntryPoint(module, playerPos);

            // 部屋内のスポーン点はプレイヤーから離れた側を優先（safeRadius は部屋内相対）。
            float roomSafe = Mathf.Min(catalog.safeRadius, 2.5f);
            float roomMax = Mathf.Max(roomSafe + 0.5f, catalog.maxRadius);

            // 部屋ごとに独立した乱数を作る。
            // このコルーチンはプレイヤーが接近した順に走るため、層で単一の rng を共有すると
            // 「歩いた順」で結果が変わってしまい再現性が壊れる。
            var roomRng = new System.Random((layerSeed ^ (plan.ModuleIndex * 397)) & 0x7FFFFFFF);

            for (int i = 0; i < plan.EnemyComposition.Count; i++)
            {
                EnemyDangerCategory category = plan.EnemyComposition[i];
                if (!DungeonDangerSpawnPositionResolver.TryPickSpawnPosition(
                        entryPoint,
                        module,
                        depth,
                        plan.ModuleIndex,
                        roomSafe,
                        roomMax,
                        catalog.positionPickAttempts,
                        roomRng,
                        out Vector3 spawnPos))
                {
                    // フォールバックも床の上に限る。
                    // 以前は「部屋の AABB の中心へ半径3mで吸着」だったが、
                    // リング状・L 字の部屋では中心に床が無く、壁の中や隣室に出ていた。
                    DungeonFloorGrid grid = DungeonFloorGridService.Get(depth);
                    if (grid == null
                        || !grid.TrySampleSpawnPosition(plan.ModuleIndex, 0.9f, null, 0f, out spawnPos))
                    {
                        continue;
                    }
                }

                SpawnOneImmediate(category, spawnPos, roomRng);
                yield return null;
            }
        }

        void SpawnOneImmediate(EnemyDangerCategory category, Vector3 spawnPos, System.Random rng)
        {
            if (!catalog.TryRollEntry(category, depth, rng, out EnemySpawnEntry entry)
                || entry.prefab == null)
            {
                return;
            }

            Vector3 toPlayer = ResolvePlayerPosition() - spawnPos;
            toPlayer.y = 0f;
            float fallbackYaw = rng != null
                ? (float)(rng.NextDouble() * 360d)
                : Random.Range(0f, 360f);
            Quaternion rotation = toPlayer.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(toPlayer, Vector3.up)
                : Quaternion.Euler(0f, fallbackYaw, 0f);

            GameObject instance = EnemyPrefabInstantiate.Instantiate(entry.prefab, spawnPos, rotation);
            if (instance == null)
                return;

            if (enemyRoot != null)
                instance.transform.SetParent(enemyRoot, true);

            ConfigureSpawnedEnemy(instance, entry);
            SnapAgent(instance);

        }

        static void ConfigureSpawnedEnemy(GameObject instance, EnemySpawnEntry entry)
        {
            EnemyDangerMetadata metadata = instance.GetComponentOrNull<EnemyDangerMetadata>()
                ?? instance.AddComponent<EnemyDangerMetadata>();
            metadata.Configure(entry);
        }

        static void SnapAgent(GameObject instance)
        {
            NavMeshAgent agent = instance.GetComponentOrNull<NavMeshAgent>()
                ?? instance.GetComponentInChildren<NavMeshAgent>(true);
            if (agent != null)
            {
                // spawnPos は床占有グリッド由来で既に NavMesh 上。
                // 真下 32m まで探すと下の階の NavMesh を掴んで落ちるので、救済範囲は狭くする。
                NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, 1.5f, 4f);
            }
        }

        static float DistanceXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        Vector3 ResolvePlayerPosition()
        {
            GameObject tagged = GameObject.FindGameObjectWithTag("Player");
            if (tagged != null)
                return tagged.transform.position;

            DungeonRunController controller = DungeonRunController.FindActive();
            if (controller != null)
                return controller.transform.position;

            return transform.position;
        }
    }

    static class DungeonDangerSpawnPositionResolver
    {
        /// <summary>rng が null なら UnityEngine.Random にフォールバックする。</summary>
        static float NextFloat(System.Random rng, float min, float max) =>
            rng == null
                ? Random.Range(min, max)
                : (float)(min + rng.NextDouble() * (max - min));

        /// <summary>
        /// 入口から safeRadius〜maxRadius のリング上に敵の湧き位置を取る。
        ///
        /// 入口はモジュールの境界（ソケット）なので、リングの半分は必ず部屋の外を向く。
        /// 以前はそれを AABB でクランプし、<see cref="DungeonModule.ContainsWorldPositionXZ"/> で
        /// 確認していたが、あの判定は床が無くても「壁・天井まで含んだ AABB の中」なら通る。
        /// そのため壁の中や隣の通路に敵が出ていた。
        /// 今は床占有グリッドのセルであることを必須にして、部屋の中に閉じ込める。
        /// </summary>
        public static bool TryPickSpawnPosition(
            Vector3 entryPoint,
            DungeonModule module,
            int depth,
            int moduleIndex,
            float safeRadius,
            float maxRadius,
            int maxAttempts,
            System.Random rng,
            out Vector3 spawnPosition)
        {
            spawnPosition = default;
            if (module == null || maxRadius <= safeRadius)
                return false;

            DungeonFloorGrid grid = DungeonFloorGridService.Get(depth);
            Bounds bounds = module.WorldBoundsForOverlap();
            Vector3 entryFlat = new Vector3(entryPoint.x, bounds.center.y, entryPoint.z);

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                float radius = NextFloat(rng, safeRadius, maxRadius);
                float angle = NextFloat(rng, 0f, Mathf.PI * 2f);
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

                Vector3 candidate = entryFlat + new Vector3(dir.x, 0f, dir.y) * radius;
                candidate.x = Mathf.Clamp(candidate.x, bounds.min.x, bounds.max.x);
                candidate.z = Mathf.Clamp(candidate.z, bounds.min.z, bounds.max.z);

                Vector3 resolved;
                if (grid != null && moduleIndex >= 0)
                {
                    // このモジュールの床セルの中でしか答えが返らない＝どう転んでも部屋の外へ出ない。
                    if (!grid.TryGetNearestWalkable(candidate, 2.5f, moduleIndex, out resolved))
                        continue;
                }
                else
                {
                    if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                        continue;

                    if (!module.ContainsWorldPositionXZ(hit.position))
                        continue;

                    resolved = hit.position;
                }

                Vector3 hitFlat = new Vector3(resolved.x, 0f, resolved.z);
                float dist = Vector3.Distance(new Vector3(entryFlat.x, 0f, entryFlat.z), hitFlat);
                if (dist < safeRadius || dist > maxRadius)
                    continue;

                spawnPosition = resolved;
                return true;
            }

            return false;
        }

        public static Vector3 ResolveEntryPoint(DungeonModule module, Vector3 referencePosition)
        {
            if (module == null)
                return referencePosition;

            if (module.ContainsWorldPositionXZ(referencePosition))
                return referencePosition;

            IReadOnlyList<DungeonSocket> sockets = module.Sockets;
            if (sockets != null && sockets.Count > 0)
            {
                float best = float.MaxValue;
                Vector3 bestPos = sockets[0].DoorPosition;
                for (int i = 0; i < sockets.Count; i++)
                {
                    DungeonSocket socket = sockets[i];
                    if (socket == null)
                        continue;

                    Vector3 pos = socket.DoorPosition;
                    float dist = (pos - referencePosition).sqrMagnitude;
                    if (dist >= best)
                        continue;

                    best = dist;
                    bestPos = pos;
                }

                return bestPos;
            }

            Bounds bounds = module.WorldBoundsForOverlap();
            return bounds.center;
        }
    }
}
