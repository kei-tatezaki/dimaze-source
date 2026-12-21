using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 起点オブジェクトに触れると入口が封鎖され、敵を全滅させると解放される部屋。
    /// 部屋 Prefab のルート（<see cref="DungeonModule"/> 付き）に載せ、
    /// 起点として <see cref="WorldDimensionalRift"/>（推奨）か <see cref="WorldTreasureChest"/>（旧構成）を割り当てる。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonForcedCombatRoom : MonoBehaviour, IWorldInteractGate
    {
        enum RoomState
        {
            Idle,
            Combat,
            Cleared,
        }

        [Header("参照")]
        [SerializeField] DungeonModule module;
        [Tooltip("戦闘の起点。これに触れると部屋が封鎖される。空なら子から自動検索。")]
        [SerializeField] WorldDimensionalRift rift;
        [Tooltip("旧構成の罠宝箱。裂け目が未設定のときだけ起点として使われる。")]
        [SerializeField] WorldTreasureChest treasureChest;
        [Tooltip("空なら子から自動検索。手置きの封印点があればそちらを優先。")]
        [SerializeField] DungeonCombatRoomSealPoint[] manualSealPoints;

        [Header("封印壁（ソケット自動生成時）")]
        [SerializeField] Vector3 sealWallSize = new Vector3(3.2f, 3f, 0.35f);
        [SerializeField, Min(0.05f)] float sealWallThickness = 0.35f;
        [SerializeField] Material sealWallMaterial;
        [Tooltip("ノックバック時に敵の XZ を部屋 Bounds 内にクランプする余白（NavMeshAgent.radius 分が加算される）。")]
        [SerializeField, Min(0.1f)] float combatContainMargin = 0.85f;

        [Header("全周閉じ込めバリア（戦闘中のみ）")]
        [Tooltip("ON なら床 Bounds を基準に四方＋高い天井の透明物理壁を有効化する。")]
        [SerializeField] bool useBoundaryBarrier = true;
        [SerializeField, Min(0.1f)] float boundaryWallThickness = 1f;
        [SerializeField, Min(1f)] float boundaryWallHeight = 10f;
        [SerializeField, Min(0.1f)] float boundaryCeilingThickness = 0.5f;
        [Tooltip("床 Bounds より外側へ壁をずらす距離。戦闘スペースを削らない。")]
        [SerializeField, Min(0f)] float boundaryOutwardPadding = 0.3f;
        [Tooltip("構築時の範囲を Console に出す（配置確認用）。")]
        [SerializeField] bool logBoundaryBarrier = true;

        [Header("敵")]
        [Tooltip("ここに直接割り当て。空なら module 配下の DungeonEnemySpawnPoint を自動収集。")]
        [SerializeField] DungeonEnemySpawnPoint[] combatSpawnPoints;
        [SerializeField, Min(1)] int minEnemies = 1;
        [SerializeField, Min(1)] int maxEnemies = 1;

        [Header("固定エンカウント（任意）")]
        [Tooltip("ON なら下の Prefab をランダム抽選。OFF なら層プロファイルの危険度スポーン。")]
        [SerializeField] bool useFixedEncounter;
        [SerializeField] GameObject angryMushroomPrefab;
        [SerializeField] GameObject slimeMushroomPrefab;
        [SerializeField, Min(1)] int slimePackCount = 4;
        [SerializeField, Range(0f, 1f)] float angryMushroomEncounterChance = 0.5f;

        /// <summary>解除条件の取りこぼしを拾い直す間隔（秒）。</summary>
        const float ClearWatchdogInterval = 1f;

        /// <summary>部屋の床からこれ以上下へ落ちた敵は「もう戻らない」とみなす（m）。</summary>
        const float LostBelowRoomDepth = 25f;

        readonly List<DungeonCombatRoomBarrier> _barriers = new();
        /// <summary>入口を塞いだ魔法壁（DungeonMagicWallSettings.forcedCombatSeals）。いつでも吸える・割れる。</summary>
        readonly List<MagicWall> _magicSeals = new();
        bool _sealBreached;
        readonly List<Health> _trackedEnemies = new();
        readonly List<GameObject> _spawnedEnemyObjects = new();

        RoomState _state = RoomState.Idle;
        Bounds _combatBounds;
        DungeonLayerProfile _layerProfile;
        Transform _enemyParent;
        int _layerDepth;
        bool _initialized;
        DungeonCombatRoomBoundaryBarrier _boundaryBarrier;
        IForcedCombatRoomTrigger _trigger;
        float _nextClearWatchdogAt;

        void Awake()
        {
            if (module == null)
                module = this.GetComponentOrNull<DungeonModule>() ?? GetComponentInParent<DungeonModule>();
            ResolveCombatSpawnPointsIfNeeded();
            BindTrigger();
        }

        /// <summary>
        /// 封鎖の解除を <see cref="Health.OnDeath"/> の一発勝負にしない。
        ///
        /// 追跡中の敵が「死なずに消える」経路（層の破棄と競合しての Destroy、
        /// 床をすり抜けての落下、プールへの返却）が 1 つでもあると、
        /// 最後の 1 体で死亡イベントが飛ばず、入口の壁と全周ケージが
        /// 封鎖されたまま残ってこの部屋から永久に出られなくなる。
        /// 1 秒ごとに生存数を数え直して、取りこぼしを必ず拾う。
        /// </summary>
        void Update()
        {
            if (_state != RoomState.Combat)
                return;

            if (Time.time < _nextClearWatchdogAt)
                return;

            _nextClearWatchdogAt = Time.time + ClearWatchdogInterval;
            TryCompleteIfAllEnemiesDead();
        }

        void OnDestroy()
        {
            for (int i = 0; i < _magicSeals.Count; i++)
            {
                if (_magicSeals[i] != null)
                    Destroy(_magicSeals[i].gameObject);
            }
            _magicSeals.Clear();
            UnsubscribeEnemyDeaths();
            UnregisterCombatContainment();
            SetBoundaryBarrierSealed(false);
            if (_boundaryBarrier != null)
                _boundaryBarrier.TearDown();
            _trigger?.ClearInteractGate();
        }

        /// <summary>裂け目 → 罠宝箱 の順に起点を解決してゲートを繋ぐ。</summary>
        void BindTrigger()
        {
            if (rift == null)
                rift = GetComponentInChildren<WorldDimensionalRift>(true);
            if (rift == null && treasureChest == null)
                treasureChest = GetComponentInChildren<WorldTreasureChest>(true);

            IForcedCombatRoomTrigger resolved = rift != null
                ? rift
                : (IForcedCombatRoomTrigger)treasureChest;

            if (resolved == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonForcedCombatRoom)}] 戦闘の起点（裂け目 or 宝箱）が見つかりません: {name}",
                    this);
                return;
            }

            if (!ReferenceEquals(_trigger, resolved))
                _trigger?.ClearInteractGate();

            _trigger = resolved;
            _trigger.SetInteractGate(this);
        }

        /// <summary>層生成・通常敵スポーン後に <see cref="DungeonRunController"/> から呼ぶ。</summary>
        public static void InitializeLayer(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonLayerProfile profile,
            Transform enemyParent)
        {
            if (modules == null || modules.Count == 0)
                return;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                DungeonForcedCombatRoom[] rooms = module.GetComponentsInChildren<DungeonForcedCombatRoom>(true);
                for (int r = 0; r < rooms.Length; r++)
                {
                    if (rooms[r] != null)
                        rooms[r].Initialize(depth, profile, enemyParent);
                }
            }
        }

        public void Initialize(int depth, DungeonLayerProfile profile, Transform enemyParent)
        {
            if (_initialized)
                return;

            _initialized = true;
            _layerDepth = depth;
            _layerProfile = profile;
            _enemyParent = enemyParent;

            if (module == null)
                module = this.GetComponentOrNull<DungeonModule>() ?? GetComponentInParent<DungeonModule>();

            ResolveCombatSpawnPointsIfNeeded();
            BindTrigger();

            EnsureBarriersBuilt();
            SetBarriersSealed(false);
            SetBoundaryBarrierSealed(false);
        }

        public bool CanInteract(Transform player) => _state == RoomState.Cleared;

        public void OnInteractBlocked(Transform player)
        {
            if (_state == RoomState.Cleared)
                return;

            if (_state == RoomState.Idle)
                BeginCombatEncounter();
        }

        void BeginCombatEncounter()
        {
            if (_state != RoomState.Idle)
                return;

            _state = RoomState.Combat;
            _trigger?.OnEncounterBegan();
            EnsureBarriersBuilt();
            // 入口は魔法壁で塞ぐ（2026-10-14）。置けなかったときだけ石の封印。
            bool magicSealed = TrySealWithMagicWalls();
            RebuildBoundaryBarrier();
            SetBarriersSealed(!magicSealed);
            SetBoundaryBarrierSealed(true);
            RegisterCombatContainment();
            SpawnEncounterEnemies();
            SubscribeEnemyDeaths();
            TryCompleteIfAllEnemiesDead();
        }

        /// <summary>
        /// 入口を魔法壁で塞ぐ（2026-10-14 自分「強制戦闘の封印を魔法壁に。いつでも吸える」）。
        /// 魔法陣を吸うか、削り切って割れば、そこから逃げられる（全周の閉じ込めも解く）。敵は生きたまま追ってくる。
        /// </summary>
        bool TrySealWithMagicWalls()
        {
            if (SpellEaterMinimalRules.NoMagicWalls) return false;   // 2026-11-14 魔法壁は出さない → 石の封印
            DungeonMagicWallSettings settings = DungeonMagicWallSettings.Instance;
            if (settings == null || !settings.forcedCombatSeals || settings.wallPrefab == null || _barriers.Count == 0)
                return false;

            ReleaseMagicSeals();
            _sealBreached = false;
            for (int i = 0; i < _barriers.Count; i++)
            {
                DungeonCombatRoomBarrier barrier = _barriers[i];
                if (barrier == null)
                    continue;

                Transform t = barrier.transform;
                Vector3 forward = t.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-4f)
                    continue;
                forward.Normalize();
                Vector3 floor = t.position - Vector3.up * (t.lossyScale.y * 0.5f);
                Vector2 size = DungeonMagicWallPlacer.MeasureOpening(settings, floor, forward, out Vector3 center);

                MagicWall wall = Instantiate(settings.wallPrefab, transform);
                wall.name = "MagicWall_ForcedCombatSeal";
                wall.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward, Vector3.up));
                wall.ConfigureAsDungeonWall(size);
                wall.Opened += OnMagicSealBreached;
                wall.Broken += OnMagicSealBreached;
                _magicSeals.Add(wall);
            }

            return _magicSeals.Count > 0;
        }

        /// <summary>封印の魔法壁が吸われた・割れた。戦闘中なら、そこから出られるように閉じ込めを解く。</summary>
        void OnMagicSealBreached()
        {
            if (_state != RoomState.Combat || _sealBreached)
                return;

            _sealBreached = true;
            SetBoundaryBarrierSealed(false);
            UnregisterCombatContainment();
            Debug.Log($"[{nameof(DungeonForcedCombatRoom)}] 封印の魔法壁が破られた。部屋から出られる: {name}", this);
        }

        /// <summary>戦闘が終わった（または作り直す）。残っている封印の魔法壁を崩して消す。</summary>
        void ReleaseMagicSeals()
        {
            for (int i = 0; i < _magicSeals.Count; i++)
            {
                MagicWall wall = _magicSeals[i];
                if (wall == null)
                    continue;
                wall.Opened -= OnMagicSealBreached;
                wall.Broken -= OnMagicSealBreached;
                wall.BeginDissolve();
                Destroy(wall.gameObject, 2.5f);
            }
            _magicSeals.Clear();
        }

        void RegisterCombatContainment()
        {
            if (module != null)
                _combatBounds = module.WorldBoundsForOverlap();
            else
                _combatBounds = new Bounds(transform.position, new Vector3(12f, 4f, 12f));

            DungeonCombatRoomContainment.Register(this, _combatBounds, combatContainMargin);
        }

        void UnregisterCombatContainment()
        {
            DungeonCombatRoomContainment.Unregister(this);
        }

        void CompleteEncounter()
        {
            if (_state == RoomState.Cleared)
                return;

            _state = RoomState.Cleared;
            SetBarriersSealed(false);
            ReleaseMagicSeals();
            SetBoundaryBarrierSealed(false);
            UnsubscribeEnemyDeaths();
            UnregisterCombatContainment();

            if (_trigger != null && !_trigger.IsTriggerConsumed)
                _trigger.OnEncounterCleared();
        }

        void SpawnEncounterEnemies()
        {
            Transform parent = _enemyParent != null ? _enemyParent : transform;
            _spawnedEnemyObjects.Clear();
            List<DungeonEnemySpawnPoint> points = ResolveCombatSpawnPoints();

            if (useFixedEncounter && TrySpawnFixedEncounter(parent, points, out _))
            {
                if (_spawnedEnemyObjects.Count == 0)
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonForcedCombatRoom)}] 固定エンカウントのスポーンに失敗しました（NavMesh 外の可能性）。module={module?.name}",
                        this);
                }

                TrackSpawnedEnemiesOrComplete();
                return;
            }

            if (module == null || _layerProfile == null || !_layerProfile.HasEnemySpawn)
            {
                Debug.LogWarning($"[{nameof(DungeonForcedCombatRoom)}] 敵プール未設定のため戦闘を即クリア扱い: {name}", this);
                CompleteEncounter();
                return;
            }

            DungeonEnemySpawnPlanner.SpawnForForcedCombatModule(
                module,
                _layerProfile,
                parent,
                _layerDepth,
                minEnemies,
                maxEnemies,
                _spawnedEnemyObjects,
                points);

            TrackSpawnedEnemiesOrComplete();
        }

        bool TrySpawnFixedEncounter(
            Transform parent,
            List<DungeonEnemySpawnPoint> points,
            out EnemyDangerCategory encounterCategory)
        {
            encounterCategory = EnemyDangerCategory.A;

            if (angryMushroomPrefab == null || slimeMushroomPrefab == null)
                return false;

            if (points == null || points.Count == 0)
                return false;

            bool spawnAngry = Random.value < angryMushroomEncounterChance;
            GameObject prefab = spawnAngry ? angryMushroomPrefab : slimeMushroomPrefab;
            int count = spawnAngry ? 1 : Mathf.Max(1, slimePackCount);
            encounterCategory = spawnAngry ? EnemyDangerCategory.C : EnemyDangerCategory.A;

            DungeonEnemySpawnPlanner.SpawnFixedPrefabsAtPoints(
                prefab,
                points,
                parent,
                _layerDepth,
                count,
                _spawnedEnemyObjects);
            return true;
        }

        void TrackSpawnedEnemiesOrComplete()
        {
            _trackedEnemies.Clear();
            for (int i = 0; i < _spawnedEnemyObjects.Count; i++)
            {
                GameObject enemy = _spawnedEnemyObjects[i];
                if (enemy == null)
                    continue;

                Health health = enemy.GetComponentOrNull<Health>() ?? enemy.GetComponentInChildren<Health>(true);
                if (health != null && !health.IsDead)
                    _trackedEnemies.Add(health);
            }

            if (_trackedEnemies.Count == 0)
            {
                int namedOnly = CountMisnamedSpawnPointObjects();
                if (namedOnly > 0)
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonForcedCombatRoom)}] 名前だけのスポーン点が {namedOnly} 個あります。"
                        + " 空オブジェクトではなく DungeonEnemySpawnPoint コンポーネントを Add Component してください: "
                        + name,
                        this);
                }
                else
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonForcedCombatRoom)}] 有効な DungeonEnemySpawnPoint が 0 個です（module={module?.name}）: {name}",
                        this);
                }

                CompleteEncounter();
            }
        }

        List<DungeonEnemySpawnPoint> ResolveCombatSpawnPoints()
        {
            ResolveCombatSpawnPointsIfNeeded();
            var list = new List<DungeonEnemySpawnPoint>();
            if (combatSpawnPoints == null)
                return list;

            for (int i = 0; i < combatSpawnPoints.Length; i++)
            {
                DungeonEnemySpawnPoint point = combatSpawnPoints[i];
                if (point != null && point.Weight > 0)
                    list.Add(point);
            }

            return list;
        }

        void ResolveCombatSpawnPointsIfNeeded()
        {
            if (combatSpawnPoints != null && combatSpawnPoints.Length > 0)
                return;

            if (module == null)
                return;

            var raw = new List<DungeonEnemySpawnPoint>();
            module.GetComponentsInChildren(true, raw);
            var picked = new List<DungeonEnemySpawnPoint>();
            for (int i = 0; i < raw.Count; i++)
            {
                if (raw[i] != null && raw[i].Weight > 0)
                    picked.Add(raw[i]);
            }

            if (picked.Count > 0)
                combatSpawnPoints = picked.ToArray();
        }

        int CountMisnamedSpawnPointObjects()
        {
            if (module == null)
                return 0;

            int count = 0;
            Transform[] children = module.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform child = children[i];
                if (child == null || child == module.transform)
                    continue;
                if (!child.name.Contains("DungeonEnemySpawnPoint", System.StringComparison.OrdinalIgnoreCase))
                    continue;
                if (child.GetComponent<DungeonEnemySpawnPoint>() != null)
                    continue;
                count++;
            }

            return count;
        }

        void SubscribeEnemyDeaths()
        {
            for (int i = 0; i < _trackedEnemies.Count; i++)
            {
                Health health = _trackedEnemies[i];
                if (health == null)
                    continue;
                health.OnDeath.RemoveListener(OnTrackedEnemyDeath);
                health.OnDeath.AddListener(OnTrackedEnemyDeath);
            }
        }

        void UnsubscribeEnemyDeaths()
        {
            for (int i = 0; i < _trackedEnemies.Count; i++)
            {
                Health health = _trackedEnemies[i];
                if (health == null)
                    continue;
                health.OnDeath.RemoveListener(OnTrackedEnemyDeath);
            }
        }

        void OnTrackedEnemyDeath() => TryCompleteIfAllEnemiesDead();

        void TryCompleteIfAllEnemiesDead()
        {
            if (_state != RoomState.Combat)
                return;

            _trackedEnemies.RemoveAll(h => h == null || h.IsDead || HasFallenOutOfRoom(h));
            if (_trackedEnemies.Count > 0)
                return;

            CompleteEncounter();
        }

        /// <summary>
        /// 部屋の床の遥か下へ消えた敵を「もう居ない」とみなす。
        /// 生きたまま奈落へ落ちた敵が 1 体でも追跡に残ると、
        /// 倒す手段が無いのに封鎖が解けない。
        /// </summary>
        bool HasFallenOutOfRoom(Health health)
        {
            if (health == null)
                return true;

            if (_combatBounds.size.sqrMagnitude < 0.01f)
                return false;

            return health.transform.position.y < _combatBounds.min.y - LostBelowRoomDepth;
        }

        void EnsureBarriersBuilt()
        {
            if (_barriers.Count > 0)
                return;

            if (manualSealPoints != null && manualSealPoints.Length > 0)
            {
                for (int i = 0; i < manualSealPoints.Length; i++)
                {
                    DungeonCombatRoomSealPoint point = manualSealPoints[i];
                    if (point == null)
                        continue;

                    DungeonCombatRoomBarrier barrier = point.Barrier;
                    if (barrier == null)
                    {
                        barrier = DungeonCombatRoomBarrier.CreateAtPose(
                            transform,
                            point.transform,
                            sealWallSize,
                            sealWallThickness,
                            sealWallMaterial);
                        point.BindBarrier(barrier);
                    }

                    if (barrier != null)
                        _barriers.Add(barrier);
                }

                return;
            }

            if (module == null)
                return;

            List<DungeonSocket> sockets = module.Sockets;
            for (int i = 0; i < sockets.Count; i++)
            {
                DungeonSocket socket = sockets[i];
                if (socket == null || IsNonEntranceSocket(socket))
                    continue;

                DungeonCombatRoomBarrier barrier = DungeonCombatRoomBarrier.CreateAtSocket(
                    transform,
                    socket,
                    sealWallSize,
                    sealWallThickness,
                    sealWallMaterial);
                if (barrier != null)
                    _barriers.Add(barrier);
            }
        }

        static bool IsNonEntranceSocket(DungeonSocket socket)
        {
            if (socket.GetComponent<DungeonStairDescentSocket>() != null)
                return true;
            if (socket.GetComponent<DungeonStairUpSocket>() != null)
                return true;
            return false;
        }

        void SetBarriersSealed(bool isSealed)
        {
            for (int i = 0; i < _barriers.Count; i++)
            {
                if (_barriers[i] != null)
                    _barriers[i].SetSealed(isSealed);
            }
        }

        /// <summary>部屋が動く／Bounds が後から確定するケースに備え、戦闘開始ごとに作り直す。</summary>
        void RebuildBoundaryBarrier()
        {
            if (!useBoundaryBarrier)
                return;

            if (_boundaryBarrier == null)
            {
                _boundaryBarrier = GetComponent<DungeonCombatRoomBoundaryBarrier>();
                if (_boundaryBarrier == null)
                    _boundaryBarrier = gameObject.AddComponent<DungeonCombatRoomBoundaryBarrier>();
            }

            Bounds cage = ResolveBoundaryCageBounds();
            _boundaryBarrier.Build(
                cage,
                boundaryWallThickness,
                boundaryWallHeight,
                boundaryCeilingThickness);

            if (logBoundaryBarrier)
            {
                Debug.Log(
                    $"[{nameof(DungeonForcedCombatRoom)}] 全周バリア構築 {name}"
                    + $" center={cage.center} size={cage.size} height={boundaryWallHeight}",
                    this);
            }
        }

        /// <summary>
        /// 檻の内側範囲。床メッシュだけだと出入口が外に残ることがあるため、
        /// 全ソケット位置も必ず内側へ取り込む。
        /// </summary>
        Bounds ResolveBoundaryCageBounds()
        {
            bool hasBounds = false;
            Bounds cage = new Bounds(transform.position, Vector3.zero);

            if (module != null)
            {
                Bounds floorBounds = module.WorldBoundsForOverlap();
                if (floorBounds.size.x > 0.5f && floorBounds.size.z > 0.5f)
                {
                    cage = floorBounds;
                    hasBounds = true;
                }

                List<DungeonSocket> sockets = module.Sockets;
                for (int i = 0; i < sockets.Count; i++)
                {
                    DungeonSocket socket = sockets[i];
                    if (socket == null)
                        continue;

                    // 出入口そのものと、その少し外側までを内側に含める。
                    Vector3 doorway = socket.transform.position;
                    Vector3 outward = socket.transform.forward;
                    outward.y = 0f;
                    if (outward.sqrMagnitude > 1e-4f)
                        doorway += outward.normalized * boundaryOutwardPadding;

                    if (hasBounds)
                    {
                        cage.Encapsulate(doorway);
                    }
                    else
                    {
                        cage = new Bounds(doorway, Vector3.zero);
                        hasBounds = true;
                    }
                }
            }

            if (!hasBounds || cage.size.x < 2f || cage.size.z < 2f)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonForcedCombatRoom)}] 部屋 Bounds を特定できないため既定サイズで閉じ込めます: {name}",
                    this);
                cage = new Bounds(transform.position, new Vector3(16f, 1f, 16f));
            }

            // XZ だけ外側へ広げる（Y の min は床面として使う）。
            cage.Expand(new Vector3(boundaryOutwardPadding * 2f, 0f, boundaryOutwardPadding * 2f));
            return cage;
        }

        void SetBoundaryBarrierSealed(bool isSealed)
        {
            if (!useBoundaryBarrier || _boundaryBarrier == null)
                return;

            _boundaryBarrier.SetSealed(isSealed);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (module == null)
                module = this.GetComponentOrNull<DungeonModule>() ?? GetComponentInParent<DungeonModule>();
            if (rift == null)
                rift = GetComponentInChildren<WorldDimensionalRift>(true);
            if (rift == null && treasureChest == null)
                treasureChest = GetComponentInChildren<WorldTreasureChest>(true);

            if (combatSpawnPoints == null || combatSpawnPoints.Length == 0)
                ResolveCombatSpawnPointsIfNeeded();

            boundaryWallThickness = Mathf.Max(0.1f, boundaryWallThickness);
            boundaryWallHeight = Mathf.Max(1f, boundaryWallHeight);
            boundaryCeilingThickness = Mathf.Max(0.1f, boundaryCeilingThickness);
            boundaryOutwardPadding = Mathf.Max(0f, boundaryOutwardPadding);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.45f, 0.1f, 0.5f);
            if (module != null)
                Gizmos.DrawWireCube(module.WorldBounds().center, module.WorldBounds().size);
        }
#endif
    }
}
