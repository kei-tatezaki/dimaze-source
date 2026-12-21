using System.Collections.Generic;
using UnityEngine;
using SysRandom = System.Random;

namespace DungeonGen
{
    public enum DungeonGenerationMode
    {
        Organic,
        GridMesh
    }
    /// <summary>
    /// モジュール接続型ランダムダンジョン生成器。
    /// 最初の部屋を起点に、ソケット(出入口)へ部屋/廊下プレハブを向かい合わせて接続し成長させる。
    /// 指定した roomCount/corridorCount を満たすまで生成し、満たせなければ別シードでリトライ→最終的に警告。
    /// 生成完了後、最初の部屋から最も遠いソケットへボス部屋を1個だけ配置する。
    /// </summary>
    public class ModularDungeonGenerator : MonoBehaviour
    {
        [Header("レイヤー（プレハブ・生成ルールはここだけ）")]
        [Tooltip("DungeonLayerProfile がプレハブ池と生成数の唯一の設定元。変更するだけでマップが切り替わる。")]
        [SerializeField] DungeonLayerProfile layerProfile;

        // --- 以下は Profile から ApplyProfile で反映するランタイムキャッシュ（シーンに保存しない） ---
        GameObject startRoomPrefab;
        GameObject bossRoomPrefab;
        GameObject stairRoomPrefab;
        GameObject stairEntryRoomPrefab;
        GameObject vaultRoomPrefab;
        int vaultCount;
        int _vaultsBuilt;
        List<GameObject> roomPrefabs = new List<GameObject>();
        /// <summary>N 番目に建てる部屋を固定する列。空なら roomPrefabs からランダム。</summary>
        List<GameObject> roomSequence = new List<GameObject>();
        /// <summary>部屋列の1件を TryAttach に渡すための使い回しバッファ（毎回確保しない）。</summary>
        readonly List<GameObject> _scriptedRoomBuffer = new List<GameObject>(1);
        List<GameObject> corridorPrefabs = new List<GameObject>();
        List<GameObject> junctionPrefabs = new List<GameObject>();
        GameObject sealWallPrefab;
        Material sealWallMaterial;
        float sealWallTileSize;

        DungeonGenerationMode generationMode = DungeonGenerationMode.Organic;
        int gridMeshWidth = 6;
        int gridMeshHeight = 6;
        float gridExtraConnectionChance = 0.35f;
        float gridCellSize = 0f;
        int roomCount = 6;
        int corridorCount = 8;
        int junctionCount = 4;
        int stairCount = 2;
        float corridorChance = 0.7f;
        float junctionChance = 0.55f;
        bool generateLoops = true;
        float loopChance = 0.5f;
        /// <summary>閉路のために追加で置けるモジュール数の上限。0 なら部屋数から自動。</summary>
        int loopFillMax;
        /// <summary>ON: 深さ優先で伸ばして一本道にする。<see cref="PickGrowthSocket"/> を参照。</summary>
        bool linearGrowth;

        [Header("配置・リトライ")]
        [Tooltip("1モジュールあたりの配置試行回数(プレハブ/ソケット/向きの組替え)")]
        [Min(1)] public int maxPlacementAttemptsPerModule = 12;
        [Tooltip("指定数を満たせない時に別シードでやり直す最大回数")]
        [Min(1)] public int maxRetries = 25;
        [Tooltip("部屋をつなぐときに、その通路を曲げる確率（2026-11-11 本人「部屋を接続する時に抽選」「確率をもっと下げよう」）。曲げるのは、すでに置いた側の出入口だけ。")]
        [Range(0f, 1f)] public float bentConnectionChance = 0.12f;
        /// <summary>確認用: 0 以上なら bentConnectionChance の代わりに使う。普段は -1。</summary>
        public static float DebugBentChanceOverride = -1f;
        [Tooltip("重なり判定の許容マージン(接続面の接触を無視)")]
        [Min(0f)] public float overlapMargin = 0.1f;
        [Tooltip("ソケット前方の空きを判定するサイズ(タイルサイズ程度)。前方が塞がったソケットには成長させない")]
        [Min(0.1f)] public float growthProbeSize = 4f;
        [Tooltip("capが置けない行き止まりを塞ぐ薄壁のサイズ(幅,高さ)。素材グリッドに合わせる")]
        public Vector2 sealWallSize = new Vector2(4f, 3f);
        [Min(0.05f)] public float sealWallThickness = 0.3f;
        [Tooltip("ON: 使わない出入口はトンネルごと消し、隣の壁と同じ壁で埋める（行き止まりの通路を見せない）。" +
                 "埋められない形の部屋では、従来どおりトンネルの先を封鎖壁で塞ぐ。")]
        public bool closeUnusedDoorwaysWithWall = true;
        [Tooltip("橋渡しの接合許容距離。タイルサイズと同程度に設定する(小さすぎると閉路が作られない)")]
        [Min(0.01f)] public float loopJointTolerance = 0.2f;
        [Tooltip("廊下なし(部屋のみ)成長時、向かい合う隣接ソケットを直接つなぐ最大距離")]
        [Min(0.5f)] public float roomDirectLinkMaxGap = 3f;
        [Tooltip("接続開口の半幅（ソケット接線方向）。PackRoom 系は隣 Wall が約±4m。")]
        [Min(0.5f)] public float connectedOpeningHalfWidth = 4.5f;
        [Tooltip("接続開口の奥行き（ソケット前後）。壁厚と接合ずれを吸収。")]
        [Min(0.25f)] public float connectedOpeningDepth = 1.75f;
        [Tooltip("壁と床の上面が同じ高さで Z-fight しないよう、壁をわずかに持ち上げる（m）。")]
        [Min(0f)] public float wallFloorVerticalSeparation = 0.02f;
        [Tooltip("ON: Start 部屋の Arch / Wall を接続開口の除去対象から外す（入口が消えるのを防ぐ）。")]
        public bool preserveStartRoomWalls = true;

        [Header("シード")]
        public bool randomizeSeed = true;
        public int seed = 12345;

        /// <summary>
        /// 直近の生成（成功した試行）で実際に使われたシード。
        /// 生成後に部屋の中身をランダムに決める部品（罠のボタンの位置など）が、
        /// 「同じシードなら同じ結果・違うシードなら違う結果」にするために使う。
        /// </summary>
        public static int LastBuildSeed { get; private set; }

        [Header("ライフサイクル")]
        public bool generateOnStart = false;

        const string RootName = "__ModularDungeonRoot";

        Transform _layerParent;
        Transform _root;
        readonly List<DungeonModule> _placed = new List<DungeonModule>();
        readonly List<DungeonModule> _externalOverlapModules = new List<DungeonModule>();
        readonly List<DungeonModule> _overlapIgnoreModules = new List<DungeonModule>();
        readonly List<DungeonSocket> _open = new List<DungeonSocket>();
        readonly List<DungeonSocket> _deadEnds = new List<DungeonSocket>(); // 配置失敗した行き止まり(capで塞ぐ)
        /// <summary>実際に接続したソケット対。開口ブロッカー消しはこの記録だけを使う。</summary>
        readonly List<DungeonSocket> _connectedSocketA = new List<DungeonSocket>();
        readonly List<DungeonSocket> _connectedSocketB = new List<DungeonSocket>();
        int _roomsBuilt, _corridorsBuilt, _junctionsBuilt, _stairsBuilt, _bossBuilt;
        /// <summary>この層で作った閉路の本数（直結＋穴埋め）。</summary>
        int _loopsMade;
        /// <summary>この試行ではループができなければ別 seed でやり直すか。</summary>
        bool _loopRequiredThisAttempt;
        DungeonModule _layerEntryStair;
        SysRandom _rng;

        /// <summary>2 層目以降の入口（下層ゲートから接続した入口モジュール）。GenerateFromStair 成功時のみ非 null。</summary>
        public DungeonModule LayerEntryStair => _layerEntryStair;

        void Start()
        {
            if (Application.isPlaying && generateOnStart)
                GenerateFirstLayer(transform, transform.position);
        }

        // ================================================================
        //  公開API
        // ================================================================
        [ContextMenu("Generate")]
        public void Generate()
        {
            ApplyEditorLayerProfileIfNeeded();
            GenerateFirstLayer(transform, transform.position);
        }

        /// <summary>1 層目: 通常 Start 部屋から生成。</summary>
        public bool GenerateFirstLayer(Transform layerParent, Vector3 worldOrigin, int seedOffset = 0, int retryLimit = 0)
        {
            ApplyEditorLayerProfileIfNeeded();
            if (!Validate()) return false;
            return RunLayerBuild(layerParent, worldOrigin, null, null, seedOffset, "FirstLayer", retryLimit);
        }

        /// <summary>2 層目以降: 下層の上りゲート位置に入口（stairEntryRoomPrefab）を置き、その先を生成。</summary>
        public bool GenerateFromStair(
            Transform layerParent,
            DungeonModule anchorStair,
            IReadOnlyList<DungeonModule> overlapModules,
            int seedOffset = 0,
            int retryLimit = 0)
        {
            if (anchorStair == null)
            {
                Debug.LogWarning("[ModularDungeon] GenerateFromStair: anchorStair が null です。", this);
                return false;
            }

            if (!ValidateGrowthPrefabs())
                return false;

            Vector3 origin = anchorStair.transform.position;
            return RunLayerBuild(layerParent, origin, anchorStair, overlapModules, seedOffset, "FromStair", retryLimit);
        }

        public IReadOnlyList<DungeonModule> PlacedModules => _placed;

        /// <summary>層 Profile のプレハブ池・生成ルールをこの Generator へ反映する。</summary>
        public void ApplyProfile(DungeonLayerProfile profile)
        {
            if (profile == null)
                return;

            generationMode = profile.generationMode;
            gridMeshWidth = profile.gridMeshWidth;
            gridMeshHeight = profile.gridMeshHeight;
            gridExtraConnectionChance = profile.gridExtraConnectionChance;
            gridCellSize = profile.gridCellSize;

            startRoomPrefab = profile.startRoomPrefab;
            bossRoomPrefab = profile.bossRoomPrefab;
            stairRoomPrefab = profile.stairRoomPrefab;
            stairEntryRoomPrefab = profile.stairEntryRoomPrefab;
            vaultRoomPrefab = profile.vaultRoomPrefab;
            vaultCount = profile.vaultCount;
            DungeonChestPlacer.AutoPlaceInRooms = profile.autoChestsInRooms;
            sealWallPrefab = profile.sealWallPrefab;
            sealWallMaterial = profile.sealWallMaterial;
            sealWallTileSize = profile.sealWallTileSize;

            ClearRepeatHistory();   // 前回のランの並び順を引きずらない

            roomPrefabs = profile.roomPrefabs != null
                ? new List<GameObject>(profile.roomPrefabs)
                : new List<GameObject>();
            roomSequence = profile.roomSequence != null
                ? new List<GameObject>(profile.roomSequence)
                : new List<GameObject>();
            linearGrowth = profile.linearGrowth;
            corridorPrefabs = profile.corridorPrefabs != null
                ? new List<GameObject>(profile.corridorPrefabs)
                : new List<GameObject>();
            junctionPrefabs = profile.junctionPrefabs != null
                ? new List<GameObject>(profile.junctionPrefabs)
                : new List<GameObject>();

            roomCount = profile.roomCount;
            corridorCount = profile.corridorCount;
            junctionCount = profile.junctionCount;
            stairCount = profile.stairCount;
            corridorChance = profile.corridorChance;
            junctionChance = profile.junctionChance;
            generateLoops = profile.generateLoops;
            loopChance = profile.loopChance;
            loopFillMax = profile.loopFillMax;

            // プレハブ未設定なら生成数を 0 に落とす（Validate 失敗防止）。
            if (junctionPrefabs.Count == 0)
                junctionCount = 0;
            if (corridorPrefabs.Count == 0)
                corridorCount = 0;
        }

        /// <summary>Editor の非 Play 時: <see cref="layerProfile"/> を反映。Play 中は <see cref="DungeonRunController"/> が ApplyProfile する。</summary>
        void ApplyEditorLayerProfileIfNeeded()
        {
#if UNITY_EDITOR
            if (Application.isPlaying)
                return;

            if (layerProfile == null)
                return;

            ApplyProfile(layerProfile);
#endif
        }

        /// <summary>Play 中に Profile 未適用のまま生成しようとしたときの案内。</summary>
        bool ValidateProfileSource()
        {
            if (startRoomPrefab != null)
                return true;

            Debug.LogWarning(
                "[ModularDungeon] Layer Profile が未設定です。"
                + " Editor では Generator の Layer Profile を割り当ててください。"
                + " Play 中は DungeonRunController の Layer Profile Set から ApplyProfile されます。",
                this);
            return false;
        }

        bool RunLayerBuild(
            Transform layerParent,
            Vector3 worldOrigin,
            DungeonModule anchorStair,
            IReadOnlyList<DungeonModule> overlapModules,
            int seedOffset,
            string buildLabel,
            int retryLimit = 0)
        {
            Debug.Log($"[ModularDungeon] {buildLabel}: mode={generationMode}, origin={worldOrigin}", this);

            int baseSeed = randomizeSeed && seedOffset == 0 ? new SysRandom().Next() : seed + seedOffset;
            if (randomizeSeed && seedOffset == 0) seed = baseSeed;

            int retryCap = retryLimit > 0 ? retryLimit : maxRetries;
            bool ok = false;
            for (int attempt = 0; attempt < Mathf.Max(1, retryCap); attempt++)
            {
                _layerParent = layerParent;
                ClearLayerState();
                _externalOverlapModules.Clear();
                // 多層: 各 depth は別 LayerRoot・非アクティブ切替のため、上層モジュールで成長を塞がない。
                if (anchorStair == null && overlapModules != null)
                {
                    GetLayerOverlapBand(anchorStair, out float bandMinY, out float bandMaxY);

                    for (int i = 0; i < overlapModules.Count; i++)
                    {
                        DungeonModule module = overlapModules[i];
                        if (module == null)
                            continue;

                        Bounds bounds = module.WorldBounds();
                        if (bounds.max.y < bandMinY)
                            continue;

                        _externalOverlapModules.Add(module);
                    }
                }
                _rng = new SysRandom(baseSeed + attempt * 7919);
                LastBuildSeed = baseSeed + attempt * 7919;
                // 前半の試行は「ループができたもの」だけ採用する。
                // 後半は一本道でも許す（ループが作れない層で生成失敗にしない）。
                _loopRequiredThisAttempt = attempt < Mathf.Max(1, retryCap / 2);
                ok = anchorStair != null
                    ? TryBuildFromAnchorStair(anchorStair)
                    : TryBuild(worldOrigin);
                if (ok) break;
            }

            if (!ok)
                Debug.LogWarning(
                    $"[ModularDungeon] {buildLabel} 失敗 (部屋 {_roomsBuilt}/{roomCount}, 廊下 {_corridorsBuilt}/{corridorCount}, " +
                    $"接合 {_junctionsBuilt}/{junctionCount}, 階段 {_stairsBuilt}/{stairCount})", this);
            else
                Debug.Log(
                    $"[ModularDungeon] {buildLabel} 成功 (部屋 {_roomsBuilt}, 廊下 {_corridorsBuilt}, 接合 {_junctionsBuilt}, " +
                    $"階段 {_stairsBuilt}, seed {baseSeed})", this);

            if (ok && _root != null)
                BloodDecalSurfaceSetup.TagReceiversUnderRoot(_root);

            return ok;
        }

        void ClearLayerState()
        {
            // 別 depth の LayerRoot へ切り替えるとき、前層の __ModularDungeonRoot を消さない。
            if (_root != null
                && _layerParent != null
                && _root.parent == _layerParent)
            {
                DestroyAny(_root.gameObject);
            }

            _root = null;
            _placed.Clear();
            _externalOverlapModules.Clear();
            _overlapIgnoreModules.Clear();
            _open.Clear();
            _deadEnds.Clear();
            _connectedSocketA.Clear();
            _connectedSocketB.Clear();
            _roomsBuilt = 0;
            _corridorsBuilt = 0;
            _junctionsBuilt = 0;
            _stairsBuilt = 0;
            _bossBuilt = 0;
            _loopsMade = 0;
            _usedThisLayer.Clear();
            _layerEntryStair = null;
        }

        [ContextMenu("Clear")]
        public void ClearOutput()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var c = transform.GetChild(i);
                if (c != null && c.name == RootName) DestroyAny(c.gameObject);
            }
            ClearLayerState();
        }

        /// <summary>直近 Generate のルート（__ModularDungeonRoot）。未生成なら null。</summary>
        public Transform OutputRoot => _root;

        /// <summary>この Play セッションで生成済みか（シーンを保持したまま再入場すると true のまま）。</summary>
        public bool HasGeneratedOutput => _root != null && _placed.Count > 0;

        /// <summary>Start モジュールの床上面付近をスポーン位置として返す。</summary>
        public bool TryGetStartSpawnPosition(float yOffset, out Vector3 worldPosition)
        {
            worldPosition = default;
            for (int i = 0; i < _placed.Count; i++)
            {
                DungeonModule module = _placed[i];
                if (module == null || module.kind != ModuleKind.Start)
                    continue;

                if (TryGetModuleFloorSpawnPosition(module, yOffset, out worldPosition))
                    return true;
            }

            if (_root != null)
            {
                worldPosition = _root.position + Vector3.up * yOffset;
                return true;
            }

            return false;
        }

        /// <summary>任意モジュール（階段 Start 等）の床上面付近。</summary>
        public bool TryGetModuleSpawnPosition(DungeonModule module, float yOffset, out Vector3 worldPosition) =>
            TryGetModuleFloorSpawnPosition(module, yOffset, out worldPosition);

        public bool TryGetModuleFloorSpawnPosition(DungeonModule module, float yOffset, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (module == null)
                return false;

            if (DungeonStairSpawnMarker.TryGetWorldSpawnPosition(module, yOffset, out worldPosition))
                return true;

            var floors = new List<Bounds>();
            if (module.CollectFloorFootprints(floors) > 0)
            {
                Bounds combined = floors[0];
                for (int i = 1; i < floors.Count; i++)
                    combined.Encapsulate(floors[i]);

                float floorY = combined.max.y;
                if (module.kind == ModuleKind.Start)
                {
                    worldPosition = new Vector3(
                        module.transform.position.x,
                        floorY + yOffset,
                        module.transform.position.z);
                    return true;
                }

                worldPosition = new Vector3(combined.center.x, floorY + yOffset, combined.center.z);
                return true;
            }

            Bounds bounds = module.WorldBounds();
            if (module.kind == ModuleKind.Start)
            {
                worldPosition = new Vector3(
                    module.transform.position.x,
                    bounds.max.y + yOffset,
                    module.transform.position.z);
                return true;
            }

            worldPosition = new Vector3(bounds.center.x, bounds.max.y + yOffset, bounds.center.z);
            return true;
        }

        /// <summary>2 層目以降: 入口の上り階段部屋の床上面。</summary>
        public bool TryGetLayerEntrySpawnPosition(float yOffset, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (_layerEntryStair == null)
                return false;

            return TryGetModuleFloorSpawnPosition(_layerEntryStair, yOffset, out worldPosition);
        }

        /// <summary>指定モジュールの床上面（入口階段など）。</summary>
        public bool TryGetModuleEntrySpawnPosition(DungeonModule entryStair, float yOffset, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (entryStair == null)
                return false;

            return TryGetModuleFloorSpawnPosition(entryStair, yOffset, out worldPosition);
        }

        /// <summary>
        /// 拠点を通らずに次の層へ上がった時、着いた所に上り階段の古い部屋（kaodanUp）を重ねて出すか（2026-11-14 本人「それ消しちゃおう多分使わない」）。
        /// false（既定）なら重ねず、ふつうの Start の部屋に着く。true で前の通り。
        /// </summary>
        public static bool UseStairEntryOverlay = false;

        GameObject ResolveStairEntryPrefab()
        {
            if (stairEntryRoomPrefab != null && CountSockets(stairEntryRoomPrefab) > 0)
                return stairEntryRoomPrefab;
            return stairRoomPrefab;
        }

        bool ValidateGrowthPrefabs()
        {
            if (startRoomPrefab == null || CountSockets(startRoomPrefab) == 0)
                return false;
            GameObject entryPrefab = ResolveStairEntryPrefab();
            if (entryPrefab == null || CountSockets(entryPrefab) == 0)
                return false;
            if (roomCount > 0 && (roomPrefabs.Count == 0 || !AnyHasSocket(roomPrefabs)))
                return false;
            if (corridorCount > 0 && (corridorPrefabs.Count == 0 || !AnyHasSocket(corridorPrefabs)))
                return false;
            if (junctionCount > 0 && (junctionPrefabs.Count == 0 || !AnyHasSocket(junctionPrefabs)))
                return false;
            return true;
        }

        void GetLayerOverlapBand(DungeonModule anchorStair, out float bandMinY, out float bandMaxY)
        {
            if (_layerParent != null)
            {
                bandMinY = _layerParent.position.y - 1f;
                bandMaxY = _layerParent.position.y + 14f;
                return;
            }

            if (anchorStair != null)
            {
                Bounds anchorBounds = anchorStair.WorldBounds();
                bandMinY = anchorBounds.min.y - 1f;
                bandMaxY = anchorBounds.max.y + 14f;
                return;
            }

            bandMinY = float.MinValue;
            bandMaxY = float.MaxValue;
        }

        public static void MarkStairUpSocket(DungeonSocket socketOnStair)
        {
            if (socketOnStair == null || socketOnStair.GetComponent<DungeonStairUpSocket>() != null)
                return;
            socketOnStair.gameObject.AddComponent<DungeonStairUpSocket>();
        }

        static bool IsUpSocket(DungeonSocket s)
        {
            if (s == null)
                return false;
            return s.GetComponent<DungeonStairUpSocket>() != null;
        }

        static DungeonSocket FindUpSocket(DungeonModule stair)
        {
            if (stair == null)
                return null;

            DungeonSocket[] sockets = stair.GetComponentsInChildren<DungeonSocket>(true);
            for (int i = 0; i < sockets.Length; i++)
            {
                if (IsUpSocket(sockets[i]))
                    return sockets[i];
            }

            return null;
        }

        static List<DungeonSocket> EnsureLateralGrowthSockets(DungeonModule stair, DungeonSocket upSocket)
        {
            var created = new List<DungeonSocket>();
            if (stair == null)
                return created;

            Bounds bounds = stair.WorldBounds();
            float floorY = bounds.min.y + 0.05f;
            Vector3 blockDir = Vector3.zero;
            if (upSocket != null)
            {
                blockDir = Vector3.ProjectOnPlane(upSocket.transform.forward, Vector3.up);
                if (blockDir.sqrMagnitude > 1e-6f)
                    blockDir.Normalize();
            }

            (Vector3 dir, Vector3 position)[] faces =
            {
                (Vector3.forward, new Vector3(bounds.center.x, floorY, bounds.max.z)),
                (Vector3.back, new Vector3(bounds.center.x, floorY, bounds.min.z)),
                (Vector3.right, new Vector3(bounds.max.x, floorY, bounds.center.z)),
                (Vector3.left, new Vector3(bounds.min.x, floorY, bounds.center.z)),
            };

            for (int i = 0; i < faces.Length; i++)
            {
                Vector3 dir = faces[i].dir;
                if (blockDir.sqrMagnitude > 1e-6f && Vector3.Dot(dir, blockDir) > 0.65f)
                    continue;

                var go = new GameObject("Socket_Growth_" + i);
                go.transform.SetParent(stair.transform, true);
                go.transform.SetPositionAndRotation(
                    faces[i].position,
                    Quaternion.LookRotation(dir, Vector3.up));
                created.Add(go.AddComponent<DungeonSocket>());
            }

            return created;
        }

        public static void EnsureDescentSocket(DungeonModule stair)
        {
            if (stair == null)
                return;

            if (TryGetDescentSocket(stair, out _))
                return;

            Bounds bounds = stair.WorldBounds();
            var go = new GameObject("Socket_Descent");
            go.transform.SetParent(stair.transform, false);
            go.transform.position = new Vector3(bounds.center.x, bounds.max.y - 0.05f, bounds.center.z);
            go.transform.rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);

            var socket = go.AddComponent<DungeonSocket>();
            var marker = go.AddComponent<DungeonStairDescentSocket>();
            marker.Bind(stair);
        }

        public static bool TryGetDescentSocket(DungeonModule stair, out DungeonSocket socket)
        {
            socket = null;
            if (stair == null)
                return false;

            DungeonStairDescentSocket[] markers = stair.GetComponentsInChildren<DungeonStairDescentSocket>(true);
            for (int i = 0; i < markers.Length; i++)
            {
                if (markers[i] == null)
                    continue;
                socket = markers[i].GetComponent<DungeonSocket>();
                if (socket != null)
                    return true;
            }

            return false;
        }

        static bool IsDescentSocket(DungeonSocket s)
        {
            if (s == null)
                return false;
            return s.GetComponent<DungeonStairDescentSocket>() != null;
        }

        bool Validate()
        {
            if (!ValidateProfileSource())
                return false;

            if (CountSockets(startRoomPrefab) == 0)
            {
                Debug.LogWarning("[ModularDungeon] startRoomPrefab に DungeonSocket がありません。" +
                    "出入口に空オブジェクト+DungeonSocketを付け、青軸(Z+)を外向きにしてください。", this);
                return false;
            }
            if (roomCount > 0)
            {
                if (roomPrefabs.Count == 0)
                { Debug.LogWarning("[ModularDungeon] roomPrefabs 未設定", this); return false; }
                if (!AnyHasSocket(roomPrefabs))
                { Debug.LogWarning("[ModularDungeon] roomPrefabs のどれにも DungeonSocket がありません。", this); return false; }
            }
            if (corridorCount > 0)
            {
                if (corridorPrefabs.Count == 0)
                { Debug.LogWarning("[ModularDungeon] corridorPrefabs 未設定", this); return false; }
                if (!AnyHasSocket(corridorPrefabs))
                { Debug.LogWarning("[ModularDungeon] corridorPrefabs のどれにも DungeonSocket がありません。", this); return false; }
            }
            if (junctionCount > 0)
            {
                if (junctionPrefabs.Count == 0)
                { Debug.LogWarning("[ModularDungeon] junctionPrefabs 未設定(接合L/T)", this); return false; }
                if (!AnyHasSocket(junctionPrefabs))
                { Debug.LogWarning("[ModularDungeon] junctionPrefabs のどれにも DungeonSocket がありません。", this); return false; }
            }
            return true;
        }

        static int CountSockets(GameObject prefab)
            => prefab == null ? 0 : prefab.GetComponentsInChildren<DungeonSocket>(true).Length;

        static bool AnyHasSocket(List<GameObject> list)
        {
            foreach (var p in list) if (CountSockets(p) > 0) return true;
            return false;
        }

        // ================================================================
        //  生成本体
        // ================================================================
        bool TryBuild(Vector3 worldOrigin)
        {
            _root = new GameObject(RootName).transform;
            _root.SetParent(_layerParent != null ? _layerParent : transform, false);

            if (generationMode == DungeonGenerationMode.GridMesh)
                return TryBuildGridMesh();

            // --- 最初の部屋 ---
            var start = SpawnModule(startRoomPrefab, ModuleKind.Start);
            start.transform.SetParent(_root, false);
            start.transform.SetPositionAndRotation(worldOrigin, (_layerParent != null ? _layerParent : transform).rotation);
            Register(start);
            foreach (var s in start.Sockets) _open.Add(s);
            Vector3 startPos = start.transform.position;

            return FinishOrganicBuild(startPos);
        }

        bool TryBuildFromAnchorStair(DungeonModule anchorStair)
        {
            if (generationMode == DungeonGenerationMode.GridMesh)
            {
                Debug.LogWarning("[ModularDungeon] GenerateFromStair は Organic モードのみ対応です。", this);
                return false;
            }

            if (startRoomPrefab == null || CountSockets(startRoomPrefab) == 0)
            {
                Debug.LogWarning(
                    "[ModularDungeon] 2 層目以降の生成に startRoomPrefab（成長起点）が必要です。",
                    this);
                return false;
            }

            GameObject entryVisualPrefab = ResolveStairEntryPrefab();

            _root = new GameObject(RootName).transform;
            _root.SetParent(_layerParent != null ? _layerParent : transform, false);
            _overlapIgnoreModules.Clear();

            Bounds stairBounds = anchorStair.WorldBounds();
            Transform layerOrigin = _layerParent != null ? _layerParent : transform;
            Vector3 seedWorldPos = new Vector3(
                stairBounds.center.x,
                layerOrigin.position.y,
                stairBounds.center.z);

            // 成長は start 部屋から（kaodanUp は階段メッシュで bounds が膨らみ接続失敗しやすい）。
            var growthSeed = SpawnModule(startRoomPrefab, ModuleKind.Start);
            growthSeed.transform.SetParent(_root, false);
            growthSeed.transform.SetPositionAndRotation(seedWorldPos, anchorStair.transform.rotation);
            Register(growthSeed);
            AlignEntryStairToAnchor(growthSeed, anchorStair);

            _layerEntryStair = growthSeed;
            OpenGrowthSeedSockets(growthSeed, null);

            if (TryGetModuleFloorSpawnPosition(growthSeed, 0f, out Vector3 alignedSpawn))
                seedWorldPos = alignedSpawn;

            int savedStairCount = stairCount;
            stairCount = Mathf.Min(1, stairCount);
            bool ok = FinishOrganicBuild(seedWorldPos, growthSeed);
            stairCount = savedStairCount;
            if (!ok)
                return false;

            if (UseStairEntryOverlay
                && entryVisualPrefab != null
                && entryVisualPrefab != startRoomPrefab
                && CountSockets(entryVisualPrefab) > 0)
            {
                var stairOverlay = SpawnModule(entryVisualPrefab, ModuleKind.Stair);
                stairOverlay.transform.SetParent(_root, false);
                stairOverlay.transform.SetPositionAndRotation(
                    growthSeed.transform.position,
                    growthSeed.transform.rotation);
                Vector3 overlayPosBeforeAlign = stairOverlay.transform.position;
                AlignEntryStairToAnchor(stairOverlay, anchorStair);
                Vector3 alignShift = stairOverlay.transform.position - overlayPosBeforeAlign;
                if (alignShift.sqrMagnitude > 1e-6f)
                {
                    _root.position += alignShift;
                    stairOverlay.transform.position -= alignShift;
                }

                MarkEntryStairUpSocket(stairOverlay, anchorStair);
                SetModuleRenderersEnabled(growthSeed, false);
                _placed.Remove(growthSeed);
                Register(stairOverlay);
                _layerEntryStair = stairOverlay;
            }

            return true;
        }

        void OpenGrowthSeedSockets(DungeonModule growthSeed, DungeonSocket upSocket)
        {
            _open.Clear();
            if (growthSeed == null)
                return;

            foreach (DungeonSocket socket in growthSeed.Sockets)
            {
                if (socket == null || IsUpSocket(socket) || IsDescentSocket(socket))
                    continue;
                _open.Add(socket);
            }

            if (_open.Count > 0)
                return;

            foreach (DungeonSocket socket in EnsureLateralGrowthSockets(growthSeed, upSocket))
            {
                if (socket != null)
                    _open.Add(socket);
            }
        }

        static void SetModuleRenderersEnabled(DungeonModule module, bool enabled)
        {
            if (module == null)
                return;

            Renderer[] renderers = module.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].enabled = enabled;
            }
        }

        void AlignEntryStairToAnchor(DungeonModule entryStair, DungeonModule anchorStair)
        {
            if (entryStair == null || anchorStair == null)
                return;

            if (!TryGetStairDownLinkWorldPosition(anchorStair, out Vector3 anchorLink))
                anchorLink = anchorStair.WorldBounds().center;

            if (!TryGetStairUpLinkWorldPosition(entryStair, out Vector3 entryLink))
            {
                if (!TryGetModuleFloorSpawnPosition(entryStair, 0f, out entryLink))
                    return;
            }

            Vector3 delta = new Vector3(anchorLink.x - entryLink.x, 0f, anchorLink.z - entryLink.z);
            if (delta.sqrMagnitude < 1e-6f)
                return;

            entryStair.transform.position += delta;
        }

        static bool TryGetStairDownLinkWorldPosition(DungeonModule stair, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (stair == null)
                return false;

            FloorAscendGateInteractable ascend = stair.GetComponentInChildren<FloorAscendGateInteractable>(true);
            if (ascend != null)
            {
                worldPosition = ascend.transform.position;
                return true;
            }

            return DungeonStairSpawnMarker.TryGetWorldSpawnPosition(stair, 0f, out worldPosition);
        }

        static bool TryGetStairUpLinkWorldPosition(DungeonModule stair, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (stair == null)
                return false;

            StairUpInteractable up = stair.GetComponentInChildren<StairUpInteractable>(true);
            if (up == null)
                return false;

            worldPosition = up.transform.position;
            return true;
        }

        /// <summary>入口モジュール: 下の層へ戻る専用ソケットを追加（壁ソケットは成長用に残す）。再訪フェーズ用。</summary>
        void MarkEntryStairUpSocket(DungeonModule entryStair, DungeonModule anchorStair)
        {
            if (entryStair == null || FindUpSocket(entryStair) != null)
                return;

            if (EnsureDedicatedEntryUpSocket(entryStair, anchorStair))
                return;

            Vector3 toAnchor = anchorStair != null
                ? anchorStair.WorldBounds().center - entryStair.WorldBounds().center
                : Vector3.zero;
            toAnchor.y = 0f;
            if (toAnchor.sqrMagnitude < 0.01f)
                toAnchor = -entryStair.transform.forward;
            toAnchor.Normalize();

            int lateralCount = 0;
            DungeonSocket best = null;
            float bestDot = -1f;
            foreach (DungeonSocket socket in entryStair.Sockets)
            {
                if (socket == null || IsDescentSocket(socket) || IsUpSocket(socket))
                    continue;

                lateralCount++;
                Vector3 forward = socket.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f)
                    continue;
                forward.Normalize();

                float dot = Vector3.Dot(forward, toAnchor);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = socket;
                }
            }

            // 成長用ソケットが1つしか無いときは壁ソケットを Up に使わない。
            if (best != null && lateralCount > 1)
                MarkStairUpSocket(best);
        }

        static bool EnsureDedicatedEntryUpSocket(DungeonModule entryStair, DungeonModule anchorStair)
        {
            if (entryStair == null)
                return false;

            Vector3 position;
            if (TryGetStairUpLinkWorldPosition(entryStair, out Vector3 upLink))
                position = upLink;
            else
            {
                Bounds bounds = entryStair.WorldBounds();
                position = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            }

            Vector3 upForward = Vector3.up;
            if (anchorStair != null)
            {
                Vector3 toAnchor = anchorStair.WorldBounds().center - position;
                if (toAnchor.sqrMagnitude > 0.04f)
                    upForward = toAnchor.normalized;
            }

            Quaternion rotation = Mathf.Abs(Vector3.Dot(upForward, Vector3.up)) > 0.95f
                ? Quaternion.LookRotation(entryStair.transform.forward, Vector3.up)
                : Quaternion.LookRotation(upForward, Vector3.up);

            var go = new GameObject("Socket_StairUp");
            go.transform.SetParent(entryStair.transform, true);
            go.transform.SetPositionAndRotation(position, rotation);
            MarkStairUpSocket(go.AddComponent<DungeonSocket>());
            entryStair.RefreshSockets();
            return true;
        }

        bool FinishOrganicBuild(Vector3 startPos, DungeonModule startKindModule = null)
        {
            // --- 部屋・廊下を成長させる ---
            int guard = 0;
            int guardMax = (roomCount + corridorCount + junctionCount + 4) * Mathf.Max(8, maxPlacementAttemptsPerModule) * 4;

            while ((_roomsBuilt < roomCount || _corridorsBuilt < corridorCount || _junctionsBuilt < junctionCount) && _open.Count > 0)
            {
                if (++guard > guardMax) break;

                int ai = PickGrowthSocket();
                var socketA = _open[ai];
                var aModule = socketA.GetComponentInParent<DungeonModule>();
                ModuleKind aKind = aModule != null ? aModule.kind : ModuleKind.Room;
                if (startKindModule != null && aModule == startKindModule)
                    aKind = ModuleKind.Start;

                // 種別ルール: 部屋のみモード / 廊下・接合の先は部屋。それ以外は DecideKind。
                ModuleKind want;
                if (_roomsBuilt < roomCount
                    && !IsFull(ModuleKind.Room)
                    && HasPrefab(ModuleKind.Room)
                    && (RoomOnlyGrowthMode()
                        || aKind == ModuleKind.Corridor
                        || aKind == ModuleKind.Junction))
                {
                    want = ModuleKind.Room;
                }
                else
                {
                    want = AdjustForCounts(DecideKind(aKind));
                }

                // 部屋系(Start/Room/Boss/Stair)の出口に部屋を直結させない(数珠つなぎ防止)。
                // 廊下/接合プレハブが無いときは部屋同士で成長させる。
                bool aIsRoomLike = aKind != ModuleKind.Corridor && aKind != ModuleKind.Junction;
                if (!RoomOnlyGrowthMode() && aIsRoomLike && want == ModuleKind.Room)
                {
                    _deadEnds.Add(socketA);
                    _open.RemoveAt(ai);
                    continue;
                }

                if (IsFull(want) || !HasPrefab(want))
                {
                    _deadEnds.Add(socketA);
                    _open.RemoveAt(ai);
                    continue;
                }

                var list = ListFor(want);
                if (list.Count == 0) { _deadEnds.Add(socketA); _open.RemoveAt(ai); continue; }

                bool placed = TryAttach(socketA, list, want);
                if (!placed)
                {
                    // 部屋/接合が大きくて置けない場合、廊下で繋いで空間を稼ぐ(諦めない)
                    bool extended = want != ModuleKind.Corridor
                        && corridorPrefabs.Count > 0
                        && TryAttach(socketA, corridorPrefabs, ModuleKind.Corridor);
                    if (extended) placed = true;
                    else
                    {
                        _deadEnds.Add(socketA); // capで塞ぐため保持(これを忘れると奈落になる)
                        _open.RemoveAt(ai);
                    }
                }
                if (guard <= 15)
                    Debug.Log($"[Grow {guard}] from={aKind} want={want} placed={placed} " +
                        $"open={_open.Count} r/c/j={_roomsBuilt}/{_corridorsBuilt}/{_junctionsBuilt}", this);
            }

            Debug.Log($"[ModularDungeon] 成長終了: 部屋 {_roomsBuilt}/{roomCount}, 廊下 {_corridorsBuilt}/{corridorCount}, " +
                $"接合 {_junctionsBuilt}/{junctionCount}, 開口 {_open.Count}, 行き止まり {_deadEnds.Count}", this);
            // --- ループ(閉路)を作る ---
            // ボス・階段より先に作る。先にループがあれば、出口を
            // 「ループ上の部屋の隣」に置ける（= どちら回りでもゴールに辿り着ける）。
            // 逆にすると、出口は必ず一本道のどん詰まりになる。
            ConnectLoops();

            // --- ボス部屋(最初の部屋から最遠のソケット) ---
            bool bossPlaced = bossRoomPrefab == null;
            if (bossRoomPrefab != null)
            {
                var ordered = CollectFarthestSocketCandidates(startPos);
                foreach (var s in ordered)
                    if (TryAttachSpecific(s, bossRoomPrefab, ModuleKind.Boss))
                    { bossPlaced = true; break; }
                if (!bossPlaced)
                    Debug.LogWarning($"[ModularDungeon] ボス配置失敗 (候補 {ordered.Count}個すべて重なりNG)。", this);
            }

            // --- 階段部屋(複数, 最初の部屋から遠い行き止まりへ) ---
            if (stairCount > 0)
            {
                if (stairRoomPrefab == null)
                    Debug.LogWarning("[ModularDungeon] stairRoomPrefab 未設定のため階段を生成できません(Stair Count>0)。", this);
                else if (CountSockets(stairRoomPrefab) == 0)
                    Debug.LogWarning("[ModularDungeon] stairRoomPrefab に DungeonSocket がありません。階段を生成できません。", this);
                else
                {
                    // 開口(_open)だけでなく配置失敗の行き止まり(_deadEnds)も候補にする。
                    var candidates = CollectFarthestSocketCandidates(startPos);

                    foreach (var s in candidates)
                    {
                        if (_stairsBuilt >= stairCount) break;
                        if (TryAttachSpecific(s, stairRoomPrefab, ModuleKind.Stair))
                            _deadEnds.Remove(s);
                    }
                    Debug.Log($"[ModularDungeon] 階段配置: {_stairsBuilt}/{stairCount} (候補ソケット {candidates.Count}個)", this);
                }
            }

            // --- 宝物庫（2026-11-04）: 残った開口・行き止まりのうち、入口から中くらいの距離の所へ ---
            PlaceVaults(startPos);

            // --- ループ(閉路)を作る ---
            // 階段・ボスを置いたあとにもう一度、向かい合って残った開口を素通しにする。
            if (generateLoops)
                ConnectAdjacentRoomSocketsDirect(RoomOnlyGrowthMode() && corridorPrefabs.Count == 0);
            // --- 残りの行き止まりを蓋で封鎖(未接続ソケットを0にする) ---
            SealOpenings();

            // --- 接続開口の重なり解消（Arch/Wall/Floor） ---
            ResolveConnectedOpeningOverlaps();

            // --- 曲がり／まっすぐのうち使わなかったトンネルを消す（2026-11-11）---
            FinalizeDoorwayVariants();

            return EvaluateOrganicBuildSuccess(startKindModule, bossPlaced);
        }

        float _exitFarEnough;

        /// <summary>
        /// 宝物庫を行き止まりに付ける。入口から一番遠い開口の 6 割くらいの距離を優先する
        /// （遠すぎると出口のついでになり、近すぎると寄り道にならない）。置けた宝物庫には、つないだ出入口を教える。
        /// </summary>
        void PlaceVaults(Vector3 startPos)
        {
            _vaultsBuilt = 0;
            if (vaultRoomPrefab == null || vaultCount <= 0)
                return;

            var candidates = new List<DungeonSocket>();
            foreach (var s in _open) if (s != null) candidates.Add(s);
            foreach (var s in _deadEnds) if (s != null && !candidates.Contains(s)) candidates.Add(s);
            if (candidates.Count == 0)
                return;

            float maxDist = 0f;
            foreach (var s in candidates) maxDist = Mathf.Max(maxDist, (s.transform.position - startPos).magnitude);
            float ideal = maxDist * 0.6f;
            candidates.Sort((x, y) =>
            {
                float dx = Mathf.Abs((x.transform.position - startPos).magnitude - ideal);
                float dy = Mathf.Abs((y.transform.position - startPos).magnitude - ideal);
                return dx.CompareTo(dy);
            });

            foreach (var s in candidates)
            {
                if (_vaultsBuilt >= vaultCount) break;
                // 入口・階段・別の宝物庫の開口には付けない。
                var owner = s.GetComponentInParent<DungeonModule>();
                if (owner != null && (owner.kind == ModuleKind.Start || owner.kind == ModuleKind.Stair || owner.kind == ModuleKind.Vault))
                    continue;
                Vector3 at = s.transform.position;
                if (!TryAttachSpecific(s, vaultRoomPrefab, ModuleKind.Vault))
                    continue;
                _deadEnds.Remove(s);
                _vaultsBuilt++;
                var placed = _placed.Count > 0 ? _placed[_placed.Count - 1] : null;
                var vault = placed != null ? placed.GetComponent<DungeonTreasureVault>() : null;
                if (vault != null)
                    vault.MarkEntrance(at);
            }
            Debug.Log($"[ModularDungeon] 宝物庫: {_vaultsBuilt}/{vaultCount} (候補 {candidates.Count})", this);
        }

        List<DungeonSocket> CollectFarthestSocketCandidates(Vector3 startPos)
        {
            var candidates = new List<DungeonSocket>();
            foreach (var s in _open)
                if (s != null)
                    candidates.Add(s);
            foreach (var s in _deadEnds)
                if (s != null && !candidates.Contains(s))
                    candidates.Add(s);

            float maxDist = 0f;
            for (int i = 0; i < candidates.Count; i++)
                maxDist = Mathf.Max(maxDist, (candidates[i].transform.position - startPos).magnitude);
            _exitFarEnough = maxDist * 0.5f;

            // 「十分遠い」候補の中では、すでに 2 つ以上繋がっている部屋（＝ループ上）の
            // 開口を先に見る。出口をループ上の部屋に生やせば、ゴール直前まで
            // どちら回りでも行ける＝「いろんなとこからゴールへ」になる。
            // 近すぎるループに飛びつかないよう、最遠距離の半分を下限にする。
            candidates.Sort((x, y) => ScoreExitSocket(y, startPos).CompareTo(ScoreExitSocket(x, startPos)));
            return candidates;
        }

        float ScoreExitSocket(DungeonSocket s, Vector3 startPos)
        {
            float dist = (s.transform.position - startPos).magnitude;
            bool onLoop = CountModuleConnections(s.GetComponentInParent<DungeonModule>()) >= 2;
            return (onLoop && dist >= _exitFarEnough ? 1000000f : 0f) + dist;
        }

        /// <summary>そのモジュールがいくつの道と繋がっているか。2 以上なら通り抜け（ループ上）。</summary>
        int CountModuleConnections(DungeonModule mod)
        {
            if (mod == null) return 0;

            int n = 0;
            List<DungeonSocket> sockets = mod.Sockets;
            for (int i = 0; i < sockets.Count; i++)
            {
                DungeonSocket s = sockets[i];
                if (s == null) continue;
                if (_connectedSocketA.Contains(s) || _connectedSocketB.Contains(s)) n++;
            }
            return n;
        }

        bool EvaluateOrganicBuildSuccess(DungeonModule startKindModule, bool bossPlaced)
        {
            if (!bossPlaced && startKindModule == null)
                return false;
            // 一本道を避ける。前半の試行でループが1本も作れなかった形は捨て、別 seed を引く。
            if (generateLoops && _loopRequiredThisAttempt && _loopsMade <= 0)
                return false;

            if (stairCount > 0 && _stairsBuilt < 1)
                return false;

            bool roomsOk = _roomsBuilt >= roomCount;
            bool corridorsOk = corridorCount <= 0 || _corridorsBuilt >= corridorCount;
            bool junctionsOk = junctionCount <= 0 || _junctionsBuilt >= junctionCount;
            if (roomsOk && corridorsOk && junctionsOk && (bossPlaced || startKindModule != null))
                return true;

            // 2 層目以降: 入口 Start からの成長は部屋数が足りにくい。ボス＋階段＋最低限の探索面積があれば可。
            if (startKindModule == null)
                return false;

            int minRooms = Mathf.Max(2, roomCount - 2);
            int minCorridors = corridorCount <= 0 ? 0 : Mathf.Max(2, corridorCount - 2);
            int minJunctions = junctionCount <= 0 ? 0 : Mathf.Max(2, junctionCount - 2);
            return _roomsBuilt >= minRooms
                && _corridorsBuilt >= minCorridors
                && _junctionsBuilt >= minJunctions;
        }

        // ---- 同じ部屋の連続配置を避ける ----
        // 同じ部屋が2連続・3連続で並ぶと、自動生成である意味が体感上ゼロになる。
        // 直近に置いたプレハブを覚えておき、他に置ける候補があるならそちらを優先する。
        // 「他に候補が無い」場合は従来通り置く（生成が失敗するより連続する方がマシ）。
        const int NoRepeatWindow = 1;   // 1 = 直前と同じものを避ける
        readonly Dictionary<ModuleKind, List<GameObject>> _recentByKind =
            new Dictionary<ModuleKind, List<GameObject>>();

        /// <summary>
        /// この層で何回置いたか（2026-10-27）。直前と同じものを避けるだけだと、9 部屋の層で同じ部屋が 3 回出ることがあった
        /// （例: 氷柱の洞窟が 3 つ）。置ける候補のうち、この層でまだ使っていない（使った回数が一番少ない）ものから選ぶ。
        /// </summary>
        readonly Dictionary<GameObject, int> _usedThisLayer = new Dictionary<GameObject, int>();

        void RememberPlaced(ModuleKind kind, GameObject prefab)
        {
            if (prefab == null) return;
            _usedThisLayer.TryGetValue(prefab, out int used);
            _usedThisLayer[prefab] = used + 1;
            if (!_recentByKind.TryGetValue(kind, out var list))
            {
                list = new List<GameObject>();
                _recentByKind[kind] = list;
            }
            list.Add(prefab);
            while (list.Count > NoRepeatWindow) list.RemoveAt(0);
        }

        /// <summary>生成のたびに履歴を捨てる。前回のランを引きずらないため。</summary>
        void ClearRepeatHistory() => _recentByKind.Clear();

        bool TryAttach(DungeonSocket socketA, List<GameObject> prefabs, ModuleKind kind)
        {
            if (prefabs.Count == 0)
                return false;

            // 通路を曲げるくじ（部屋をつなぐ時に 1 回）。曲げた先に何も置けなければ、まっすぐに戻してもう一度
            DungeonDoorway dw = DungeonDoorway.FindFor(socketA);
            bool bent = false;
            float chance = DebugBentChanceOverride >= 0f ? DebugBentChanceOverride : bentConnectionChance;
            if (dw != null && dw.HasBentVariant && !dw.IsBent && chance > 0f
                && _rng.NextDouble() < chance && BentTunnelFits(dw))
            {
                dw.SetBent(true);
                bent = true;
            }
            if (TryAttachCore(socketA, prefabs, kind))
                return true;
            if (!bent)
                return false;
            dw.SetBent(false);
            return TryAttachCore(socketA, prefabs, kind);
        }

        /// <summary>曲げたトンネルが、ほかの部屋に食い込まないか。</summary>
        bool BentTunnelFits(DungeonDoorway dw)
        {
            if (!dw.TryGetBentBounds(out Bounds b)) return false;
            b.Expand(new Vector3(-0.6f, -0.2f, -0.6f));
            var own = dw.GetComponentInParent<DungeonModule>();
            foreach (var p in _placed)
            {
                if (p == null || p == own) continue;
                if (p.WorldBoundsForOverlap().Intersects(b)) return false;
            }
            for (int i = 0; i < _externalOverlapModules.Count; i++)
            {
                var p = _externalOverlapModules[i];
                if (p != null && p != own && p.WorldBoundsForOverlap().Intersects(b)) return false;
            }
            return true;
        }

        /// <summary>生成が終わったら、どの出入口も使わなかった方のトンネルを消す。</summary>
        void FinalizeDoorwayVariants()
        {
            foreach (var p in _placed)
            {
                if (p == null) continue;
                foreach (var d in p.GetComponentsInChildren<DungeonDoorway>(true))
                    d.FinalizeVariant();
            }
        }

        bool TryAttachCore(DungeonSocket socketA, List<GameObject> prefabs, ModuleKind kind)
        {

            // 全プレハブを巡回しつつ十分に試行する。
            int tries = Mathf.Max(maxPlacementAttemptsPerModule, prefabs.Count) + prefabs.Count + 4;
            for (int t = 0; t < tries; t++)
            {
                int[] order = ShuffledIndices(prefabs.Count);
                var fitting = new List<int>(prefabs.Count);
                for (int i = 0; i < order.Length; i++)
                {
                    int pi = order[i];
                    if (TryAttachSpecific(socketA, prefabs[pi], kind, dryRun: true))
                        fitting.Add(pi);
                }

                if (fitting.Count == 0)
                    continue;

                // 直近に置いたのと同じプレハブを除外する。
                // ただし全部除外されてしまう場合（候補が1種類しかない等）は諦めて従来通り。
                if (fitting.Count > 1 && _recentByKind.TryGetValue(kind, out var recent) && recent.Count > 0)
                {
                    var filtered = new List<int>(fitting.Count);
                    for (int i = 0; i < fitting.Count; i++)
                        if (!recent.Contains(prefabs[fitting[i]]))
                            filtered.Add(fitting[i]);
                    if (filtered.Count > 0)
                        fitting = filtered;
                }

                // この層で使った回数が一番少ないものに絞る（同じ部屋ばかりにならない）
                if (fitting.Count > 1)
                {
                    int least = int.MaxValue;
                    foreach (int fi in fitting)
                    {
                        _usedThisLayer.TryGetValue(prefabs[fi], out int u);
                        least = Mathf.Min(least, u);
                    }

                    var fresh = new List<int>(fitting.Count);
                    foreach (int fi in fitting)
                    {
                        _usedThisLayer.TryGetValue(prefabs[fi], out int u);
                        if (u == least)
                            fresh.Add(fi);
                    }

                    if (fresh.Count > 0)
                        fitting = fresh;
                }

                // 配置できるプレハブが複数あるときはランダムに選ぶ（先頭固定を防ぐ）。
                int pick = fitting[_rng.Next(fitting.Count)];
                if (TryAttachSpecific(socketA, prefabs[pick], kind))
                {
                    RememberPlaced(kind, prefabs[pick]);
                    return true;
                }
            }

            return false;
        }

        bool TryAttachSpecific(
            DungeonSocket socketA,
            GameObject prefab,
            ModuleKind kind,
            bool isCap = false,
            bool dryRun = false)
        {
            if (!isCap && kind == ModuleKind.Corridor && IsFull(ModuleKind.Corridor))
                return false;
            if (!isCap && kind == ModuleKind.Junction && IsFull(ModuleKind.Junction))
                return false;
            if (!isCap && kind == ModuleKind.Room && IsFull(ModuleKind.Room))
                return false;

            var ignore = socketA.GetComponentInParent<DungeonModule>(); // 接続相手は接して当然
            if (ignore == null && _layerEntryStair != null)
                ignore = _layerEntryStair;

            var mod = SpawnModule(prefab, kind);
            mod.transform.SetParent(_root, false);

            var sockets = mod.Sockets;
            if (sockets.Count == 0) { DestroyAny(mod.gameObject); return false; }

            foreach (int bi in ShuffledIndices(sockets.Count))
            {
                var socketB = sockets[bi];
                AlignModule(mod.transform, socketB.transform, socketA.transform);

                if (!SocketsCoincide(socketB.transform, socketA.transform))
                    continue;

                if (!isCap && Overlaps(mod, ignore))
                    continue;

                if (dryRun)
                {
                    DestroyAny(mod.gameObject);
                    return true;
                }

                // 配置確定
                Register(mod);
                _open.Remove(socketA);                 // 接続済み
                NoteConnectedSockets(socketA, socketB);
                if (!isCap)                            // capは蓋なので残りソケットを開放しない(未接続を増やさない)
                    foreach (var s in sockets)
                        if (s != socketB) _open.Add(s);

                if (!isCap)
                {
                    if (kind == ModuleKind.Corridor) _corridorsBuilt++;
                    else if (kind == ModuleKind.Junction) _junctionsBuilt++;
                    else if (kind == ModuleKind.Room) _roomsBuilt++; // Startは数えない
                    else if (kind == ModuleKind.Stair)
                    {
                        _stairsBuilt++;
                        MarkStairUpSocket(socketB);
                    }
                    else if (kind == ModuleKind.Boss) _bossBuilt++;
                }
                return true;
            }

            DestroyAny(mod.gameObject);
            return false;
        }

        bool SocketsCoincide(Transform socketB, Transform socketA)
        {
            if (socketA == null || socketB == null)
                return false;

            float tol = Mathf.Max(0.05f, loopJointTolerance);
            if ((socketB.position - socketA.position).sqrMagnitude > tol * tol)
                return false;

            return Vector3.Dot(
                       FlattenForward(socketB.forward),
                       FlattenForward(-socketA.forward))
                   > 0.95f;
        }

        static Vector3 FlattenForward(Vector3 forward)
        {
            forward.y = 0f;
            return forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        }

        static float YawFromForward(Vector3 flatForward) =>
            Mathf.Atan2(flatForward.x, flatForward.z) * Mathf.Rad2Deg;

        // socketB を socketA に向かい合わせて module を配置（床面ダンジョンは Y 回転のみ）
        void AlignModule(Transform module, Transform socketB, Transform socketA)
        {
            Vector3 sLocalPos = module.InverseTransformPoint(socketB.position);
            Vector3 targetForward = FlattenForward(-socketA.forward);
            Vector3 socketForwardLocal = FlattenForward(socketB.localRotation * Vector3.forward);

            float moduleYaw = YawFromForward(targetForward) - YawFromForward(socketForwardLocal);
            Quaternion moduleRot = Quaternion.Euler(0f, moduleYaw, 0f);
            Vector3 modulePos = socketA.position - moduleRot * sLocalPos;
            module.SetPositionAndRotation(modulePos, moduleRot);

            if (!SocketsCoincide(socketB, socketA))
            {
                Vector3 residual = socketA.position - socketB.position;
                modulePos += residual;
                module.SetPositionAndRotation(modulePos, moduleRot);
            }
        }

        // 配置済みモジュールとの食い込みを検出(接続相手と接続面の接触は無視)
        bool Overlaps(DungeonModule mod, params DungeonModule[] ignores)
        {
            Bounds nb = mod.WorldBoundsForOverlap();
            // marginがモジュールを縮小しすぎて判定が無効化するのを防ぐ(最小寸法の40%まで)
            float minDim = Mathf.Min(nb.size.x, Mathf.Min(nb.size.y, nb.size.z));
            nb.Expand(-Mathf.Min(overlapMargin * 2f, minDim * 0.4f));
            if (nb.size.x <= 0f || nb.size.y <= 0f || nb.size.z <= 0f) return false;

            foreach (var p in _placed)
            {
                if (ShouldSkipOverlap(p, ignores))
                    continue;
                if (p.WorldBoundsForOverlap().Intersects(nb)) return true;
            }

            for (int i = 0; i < _externalOverlapModules.Count; i++)
            {
                DungeonModule p = _externalOverlapModules[i];
                if (p == null || ShouldSkipOverlap(p, ignores))
                    continue;

                if (p.WorldBoundsForOverlap().Intersects(nb))
                    return true;
            }

            return false;
        }

        bool ShouldSkipOverlap(DungeonModule module, DungeonModule[] ignores)
        {
            if (module == null)
                return true;

            if (ignores != null)
            {
                for (int i = 0; i < ignores.Length; i++)
                {
                    if (module == ignores[i])
                        return true;
                }
            }

            for (int i = 0; i < _overlapIgnoreModules.Count; i++)
            {
                if (module == _overlapIgnoreModules[i])
                    return true;
            }

            return false;
        }

        DungeonModule FindLastPlacedStair()
        {
            for (int i = _placed.Count - 1; i >= 0; i--)
            {
                if (_placed[i] != null && _placed[i].kind == ModuleKind.Stair)
                    return _placed[i];
            }

            return null;
        }

        // ================================================================
        //  ループ(閉路)生成
        // ================================================================
        void ConnectLoops()
        {
            if (!generateLoops) return;

            // (1) 向かい合って既にぴったり接している開口は、壁で塞がず素通しにする。
            //     ここを塞いでいたせいで、隣り合った部屋の間に必ず壁が立ち、閉路が作れなかった。
            ConnectAdjacentRoomSocketsDirect(RoomOnlyGrowthMode() && corridorPrefabs.Count == 0);

            // (2) 別々に伸びた枝の先が同じ空き区画に面しているとき、そこへモジュールを1つ落として合流させる。
            //     木構造のまま終わっていた生成に、ここで「もう一本の道」が生まれる。
            CloseLoopsWithFillModules();

            if (corridorPrefabs.Count == 0 || IsFull(ModuleKind.Corridor)) return;

            var snapshot = new List<DungeonSocket>(_open);
            for (int i = 0; i < snapshot.Count; i++)
            {
                var a = snapshot[i];
                if (!_open.Contains(a)) continue;
                for (int j = i + 1; j < snapshot.Count; j++)
                {
                    if (!_open.Contains(a)) break;
                    var b = snapshot[j];
                    if (!_open.Contains(b)) continue;
                    if (_rng.NextDouble() >= loopChance) continue;
                    TryBridge(a, b);
                }
            }
        }

        // 向かい合う近接ソケット a,b を廊下で橋渡しして閉路を作る
        bool TryBridge(DungeonSocket a, DungeonSocket b)
        {
            if (IsFull(ModuleKind.Corridor))
                return false;
            if (Vector3.Dot(a.transform.forward, -b.transform.forward) < 0.9f) return false;
            Vector3 ab = b.transform.position - a.transform.position;
            if (ab.sqrMagnitude < 0.01f) return false;
            if (Vector3.Dot(ab.normalized, a.transform.forward) < 0.9f) return false; // 一直線にbがある

            var ignoreA = a.GetComponentInParent<DungeonModule>();
            var ignoreB = b.GetComponentInParent<DungeonModule>();

            foreach (int pi in ShuffledIndices(corridorPrefabs.Count))
            {
                var mod = SpawnModule(corridorPrefabs[pi], ModuleKind.Corridor);
                mod.transform.SetParent(_root, false);
                var socks = mod.Sockets;
                if (socks.Count < 2) { DestroyAny(mod.gameObject); continue; }

                foreach (int i1 in ShuffledIndices(socks.Count))
                {
                    var s1 = socks[i1];
                    AlignModule(mod.transform, s1.transform, a.transform); // 片端をaに合わせる

                    foreach (var s2 in socks)
                    {
                        if (s2 == s1) continue;
                        if (!SocketsCoincide(s2.transform, b.transform))
                            continue;
                        if (Overlaps(mod, ignoreA, ignoreB)) continue;

                        _open.Remove(a);
                        _open.Remove(b);
                        Register(mod);
                        NoteConnectedSockets(a, s1);
                        NoteConnectedSockets(b, s2);
                        _corridorsBuilt++;
                        foreach (var s in socks) if (s != s1 && s != s2) _open.Add(s);
                        return true;
                    }
                }
                DestroyAny(mod.gameObject);
            }
            return false;
        }

        // 廊下プレハブが無い部屋のみ成長では、向かい合う隣接開口を cap せず直接接続する(R.E.P.O.型の近接部屋接続)。
        // 向かい合う隣接開口を cap せず直接接続する(R.E.P.O.型の近接部屋接続)。
        // allowMove: ずれを直すために片方の部屋を動かすことを許すか。
        // 開口がぴったり重なっているケースは allowMove に関係なく繋ぐ（何も動かさないため）。
        void ConnectAdjacentRoomSocketsDirect(bool allowMove)
        {
            var candidates = new List<DungeonSocket>(_open);
            for (int i = 0; i < _deadEnds.Count; i++)
            {
                DungeonSocket s = _deadEnds[i];
                if (s != null && !candidates.Contains(s))
                    candidates.Add(s);
            }

            var snapshot = new List<DungeonSocket>(candidates);
            for (int i = 0; i < snapshot.Count; i++)
            {
                var a = snapshot[i];
                if (a == null) continue;
                for (int j = i + 1; j < snapshot.Count; j++)
                    TryDirectRoomSocketLink(a, snapshot[j], allowMove);
            }
        }

        bool TryDirectRoomSocketLink(DungeonSocket a, DungeonSocket b, bool allowMove)
        {
            if (a == null || b == null || a == b)
                return false;

            var modA = a.GetComponentInParent<DungeonModule>();
            var modB = b.GetComponentInParent<DungeonModule>();
            if (modA == null || modB == null || modA == modB)
                return false;
            if (!IsRoomLikeModule(modA) || !IsRoomLikeModule(modB))
                return false;

            // 開口同士が既にぴったり重なっている＝扉が物理的につながっている状態。
            // 何も動かさずに繋ぐ。以前はこの一番素直な形が
            // 「ab の長さが 0 だから不正」として弾かれ、必ず壁で塞がれていた。
            if (SocketsCoincide(a.transform, b.transform))
            {
                _open.Remove(a);
                _open.Remove(b);
                _deadEnds.Remove(a);
                _deadEnds.Remove(b);
                NoteConnectedSockets(a, b);
                _loopsMade++;;
                return true;
            }

            if (!allowMove)
                return false;

            if (!AreModulesHorizontallyAdjacent(modA, modB, roomDirectLinkMaxGap))
                return false;

            if (Vector3.Dot(a.transform.forward, -b.transform.forward) < 0.9f)
                return false;

            Vector3 ab = b.transform.position - a.transform.position;
            if (ab.sqrMagnitude < 0.01f)
                return false;

            float maxGap = Mathf.Max(0.5f, roomDirectLinkMaxGap);
            if (ab.sqrMagnitude > maxGap * maxGap)
                return false;
            if (Vector3.Dot(ab.normalized, FlattenForward(a.transform.forward)) < 0.9f)
                return false;

            bool preserveA = ShouldPreserveModulePlacement(modA);
            bool preserveB = ShouldPreserveModulePlacement(modB);

            if (preserveA && preserveB)
            {
                if (!SocketsCoincide(a.transform, b.transform))
                    return false;
            }
            else if (preserveB)
            {
                if (!TryAlignModuleToSocket(modA, a, b, modB))
                    return false;
            }
            else
            {
                if (!TryAlignModuleToSocket(modB, b, a, modA))
                    return false;
            }

            _open.Remove(a);
            _open.Remove(b);
            _deadEnds.Remove(a);
            _deadEnds.Remove(b);
            NoteConnectedSockets(a, b);
            _loopsMade++;;
            return true;
        }

        // ================================================================
        //  閉路生成: 空き区画にモジュールを1つ落として枝を合流させる
        // ================================================================
        // 成長は「空いている方向へ伸ばす」だけなので、放っておくと必ず木構造になる。
        // （実測: 6部屋の層で 辺7 / 頂点8 / 閉路0。ゴールへのルートは必ず1本）
        // 枝の先同士が同じ空き区画に面しているときだけ、そこを部屋で埋めて道を二本にする。

        /// <summary>この層で閉路のために追加で置けるモジュール数。Profile が 0 なら部屋数から自動。</summary>
        /// <summary>この層で閉路のために追加で置けるモジュール数。Profile が 0 なら部屋数から自動。</summary>
        /// <summary>
        /// この層で閉路のために追加で置けるモジュール数。Profile が 0 なら 2。
        /// 実測では 2 が一番安定している（部屋数 2～7 のどれでも全シードでループができた）。
        /// 3 以上にすると、先に長い連なりを置いてしまい、後から入るはずの
        /// 短い合流が置けなくなるケースがあった（部屋数 4 で閉路 0 になる）。
        /// </summary>
        int ResolveLoopFillMax()
        {
            return loopFillMax > 0 ? loopFillMax : 2;
        }

        /// <summary>
        /// 閉路の穴埋めに使えるプレハブ。        /// 閉路の穴埋めに使えるプレハブ。廊下・接合がある層ではそちらも候補に入れる。
        /// 小さいピースが混ざっているほど、寸法の合わない隙間を埋められる。
        /// </summary>
        List<GameObject> LoopFillPrefabs()
        {
            var list = new List<GameObject>();
            for (int i = 0; i < corridorPrefabs.Count; i++)
                if (corridorPrefabs[i] != null) list.Add(corridorPrefabs[i]);
            for (int i = 0; i < junctionPrefabs.Count; i++)
                if (junctionPrefabs[i] != null) list.Add(junctionPrefabs[i]);
            for (int i = 0; i < roomPrefabs.Count; i++)
                if (roomPrefabs[i] != null) list.Add(roomPrefabs[i]);
            return list;
        }

        ModuleKind LoopFillKindOf(GameObject prefab)
        {
            if (corridorPrefabs.Contains(prefab)) return ModuleKind.Corridor;
            if (junctionPrefabs.Contains(prefab)) return ModuleKind.Junction;
            return ModuleKind.Room;
        }

        void CloseLoopsWithFillModules()
        {
            int budget = ResolveLoopFillMax();
            if (budget <= 0) return;

            List<GameObject> prefabs = LoopFillPrefabs();
            if (prefabs == null || prefabs.Count == 0) return;

            float maxSpan = 0f;
            for (int i = 0; i < prefabs.Count; i++)
            {
                if (prefabs[i] == null) continue;
                maxSpan = Mathf.Max(maxSpan, PrefabHorizontalSpan(prefabs[i]));
            }
            if (maxSpan <= 0f) return;

            int placedTotal = 0;
            int loopsMade = 0;

            // 出口（階段）はこの時点ではまだ置いていない。鍵が 1 つしか無い以上
            // ゲート部屋自体への道は 1 本でよいので、出口を特別扱いしない。
            // ここで作ったループの上にあとから出口を生やす（CollectFarthestSocketCandidates）。
            for (int pass = 0; pass < 3 && budget > 0; pass++)
            {
                int chainLimit = Mathf.Min(2, budget);
                float maxPairDistance = maxSpan * (chainLimit + 0.6f) + 1f;

                var free = new List<DungeonSocket>(_open);
                for (int i = 0; i < _deadEnds.Count; i++)
                    if (_deadEnds[i] != null && !free.Contains(_deadEnds[i]))
                        free.Add(_deadEnds[i]);

                bool placedAny = false;
                for (int i = 0; i < free.Count && budget > 0; i++)
                {
                    DungeonSocket a = free[i];
                    if (!IsLoopFillUsable(a)) continue;

                    for (int j = i + 1; j < free.Count && budget > 0; j++)
                    {
                        if (!IsLoopFillUsable(a)) break;
                        DungeonSocket b = free[j];
                        if (!IsLoopFillUsable(b)) continue;

                        var modA = a.GetComponentInParent<DungeonModule>();
                        var modB = b.GetComponentInParent<DungeonModule>();
                        if (modA == null || modB == null || modA == modB) continue;

                        if (Vector3.Distance(a.transform.position, b.transform.position) > maxPairDistance)
                            continue;

                        int used = TryFillLoopGap(a, b, prefabs, chainLimit);
                        if (used <= 0) continue;

                        budget -= used;
                        placedTotal += used;
                        loopsMade++;
                        _loopsMade++;
                        placedAny = true;
                    }
                }

                if (!placedAny) break;
            }

            if (loopsMade > 0)
                Debug.Log($"[ModularDungeon] 別ルートを {loopsMade} 本作りました（追加モジュール {placedTotal} 個）", this);
        }

        /// <summary>閉路の穴埋めに使える開口か（まだ未接続で、上り/下り口ではない）。</summary>
        bool IsLoopFillUsable(DungeonSocket s)
        {
            if (s == null) return false;
            if (IsUpSocket(s) || IsDescentSocket(s)) return false;
            return _open.Contains(s) || _deadEnds.Contains(s);
        }

        static float PrefabHorizontalSpan(GameObject prefab)
        {
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return 0f;
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return Mathf.Max(b.size.x, b.size.z);
        }

        /// <summary>開口 a と b の間にモジュールを1つ置いて両方に繋ぐ。置けたら true。</summary>
        struct LoopFillStep
        {
            public GameObject prefab;
            public Vector3 pos;
            public Quaternion rot;
            public Vector3 entryPos;
            public Vector3 exitPos;
            public ModuleKind kind;
        }

        class LoopFillPrefabInfo
        {
            public GameObject prefab;
            public Vector3[] localPos;
            public Quaternion[] localRot;
            public ModuleKind kind;
        }

        readonly List<LoopFillPrefabInfo> _loopFillInfos = new List<LoopFillPrefabInfo>();
        List<GameObject> _loopFillSource;
        const int LoopFillMaxSolutions = 16;

        void EnsureLoopFillInfos(List<GameObject> prefabs)
        {
            if (_loopFillSource == prefabs && _loopFillInfos.Count > 0) return;

            _loopFillSource = prefabs;
            _loopFillInfos.Clear();
            for (int i = 0; i < prefabs.Count; i++)
            {
                GameObject pf = prefabs[i];
                if (pf == null) continue;

                var socks = pf.GetComponentsInChildren<DungeonSocket>(true);
                if (socks.Length < 2) continue;

                var info = new LoopFillPrefabInfo();
                info.prefab = pf;
                info.kind = LoopFillKindOf(pf);
                info.localPos = new Vector3[socks.Length];
                info.localRot = new Quaternion[socks.Length];
                for (int k = 0; k < socks.Length; k++)
                {
                    info.localPos[k] = pf.transform.InverseTransformPoint(socks[k].transform.position);
                    info.localRot[k] = Quaternion.Inverse(pf.transform.rotation) * socks[k].transform.rotation;
                }
                _loopFillInfos.Add(info);
            }
        }

        /// <summary>AlignModule と同じ計算を、実体を作らずに数字だけで行う。</summary>
        static void ComputeAlignedPlacement(
            Vector3 targetSocketPos, Vector3 targetSocketForward,
            Vector3 socketLocalPos, Quaternion socketLocalRot,
            out Vector3 modPos, out Quaternion modRot)
        {
            Vector3 want = FlattenForward(-targetSocketForward);
            Vector3 sFwd = FlattenForward(socketLocalRot * Vector3.forward);
            float yaw = YawFromForward(want) - YawFromForward(sFwd);
            modRot = Quaternion.Euler(0f, yaw, 0f);
            modPos = targetSocketPos - modRot * socketLocalPos;
        }

        // 開口 from からモジュールを並べていって、開口 target にピッタリ到達する並べ方を探す。
        // 部屋の寸法が層内で混在していると（PlainRoom 36m / IcicleRoom 44m）
        // 1 個ではほぼ合わない。実測では残差 0.7～7.4m。2 個並べると各シードで
        // 残差 0.00m の組が 2～4 組見つかるので、ここでは連なりを探索する。
        void SearchLoopFill(
            Vector3 fromPos, Vector3 fromForward,
            Vector3 targetPos, Vector3 targetForward,
            int remaining, List<LoopFillStep> work, List<List<LoopFillStep>> solutions)
        {
            if (remaining <= 0 || solutions.Count >= LoopFillMaxSolutions) return;

            float tol = Mathf.Max(0.05f, loopJointTolerance);
            Vector3 wantExitForward = FlattenForward(-targetForward);

            for (int pi = 0; pi < _loopFillInfos.Count; pi++)
            {
                LoopFillPrefabInfo info = _loopFillInfos[pi];
                int n = info.localPos.Length;
                for (int i1 = 0; i1 < n; i1++)
                {
                    Vector3 modPos;
                    Quaternion modRot;
                    ComputeAlignedPlacement(fromPos, fromForward, info.localPos[i1], info.localRot[i1],
                        out modPos, out modRot);

                    for (int i2 = 0; i2 < n; i2++)
                    {
                        if (i2 == i1) continue;

                        Vector3 exitPos = modPos + modRot * info.localPos[i2];
                        Vector3 exitForward = FlattenForward(modRot * (info.localRot[i2] * Vector3.forward));

                        var step = new LoopFillStep();
                        step.prefab = info.prefab;
                        step.kind = info.kind;
                        step.pos = modPos;
                        step.rot = modRot;
                        step.entryPos = fromPos;
                        step.exitPos = exitPos;
                        work.Add(step);

                        bool closes = (exitPos - targetPos).sqrMagnitude <= tol * tol
                                      && Vector3.Dot(exitForward, wantExitForward) > 0.95f;
                        if (closes)
                            solutions.Add(new List<LoopFillStep>(work));
                        else
                            SearchLoopFill(exitPos, exitForward, targetPos, targetForward,
                                remaining - 1, work, solutions);

                        work.RemoveAt(work.Count - 1);
                        if (solutions.Count >= LoopFillMaxSolutions) return;
                    }
                }
            }
        }

        /// <summary>開口 a と b の間にモジュールを並べて両方に繋ぐ。置けた個数を返す（0=失敗）。</summary>
        /// <summary>穴埋めの連なりが、この層ですでに使った部屋をどれだけ重ねるか（小さいほど良い）。</summary>
        int LoopFillRepeatScore(List<LoopFillStep> steps)
        {
            int score = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].prefab == null) continue;
                _usedThisLayer.TryGetValue(steps[i].prefab, out int u);
                score += u;
                for (int j = 0; j < i; j++)
                    if (steps[j].prefab == steps[i].prefab) score++;
            }
            return score;
        }

        int TryFillLoopGap(DungeonSocket a, DungeonSocket b, List<GameObject> prefabs, int maxModules)
        {
            if (maxModules <= 0) return 0;

            EnsureLoopFillInfos(prefabs);
            if (_loopFillInfos.Count == 0) return 0;

            var solutions = new List<List<LoopFillStep>>();
            var work = new List<LoopFillStep>();
            SearchLoopFill(
                a.transform.position, FlattenForward(a.transform.forward),
                b.transform.position, FlattenForward(b.transform.forward),
                maxModules, work, solutions);
            if (solutions.Count == 0) return 0;

            // 短い連なりを優先（余分な部屋を増やさない）。同じ長さなら、この層でまだ使っていない部屋の多い方。その次はランダム。
            var order = new List<int>(ShuffledIndices(solutions.Count));
            order.Sort((x, y) =>
            {
                int c = solutions[x].Count.CompareTo(solutions[y].Count);
                return c != 0 ? c : LoopFillRepeatScore(solutions[x]).CompareTo(LoopFillRepeatScore(solutions[y]));
            });

            DungeonModule ignoreA = a.GetComponentInParent<DungeonModule>();
            DungeonModule ignoreB = b.GetComponentInParent<DungeonModule>();

            for (int oi = 0; oi < order.Count; oi++)
            {
                List<LoopFillStep> steps = solutions[order[oi]];
                var spawned = new List<DungeonModule>(steps.Count);
                for (int i = 0; i < steps.Count; i++)
                {
                    DungeonModule mod = SpawnModule(steps[i].prefab, steps[i].kind);
                    mod.transform.SetParent(_root, false);
                    mod.transform.SetPositionAndRotation(steps[i].pos, steps[i].rot);
                    spawned.Add(mod);
                }
                // 食い込み判定。連なりの仲間同士は接して当然なので無視するが、
                // 繋ぎ先（a 側 / b 側）を無視していいのはそれに接する端の 1 個だけ。
                // 全部に無視させると、連なりの 2 個目が a の部屋に重なっても通ってしまう。
                var ignores = new List<DungeonModule>(spawned);
                bool ok = true;
                for (int i = 0; i < spawned.Count && ok; i++)
                {
                    var ign = new List<DungeonModule>(ignores);
                    if (i == 0) ign.Add(ignoreA);
                    if (i == spawned.Count - 1) ign.Add(ignoreB);
                    if (Overlaps(spawned[i], ign.ToArray())) ok = false;
                }

                if (ok) ok = LinkLoopFillChain(a, b, steps, spawned);

                if (ok)
                {
                    _open.Remove(a);
                    _open.Remove(b);
                    _deadEnds.Remove(a);
                    _deadEnds.Remove(b);
                    foreach (LoopFillStep st in steps)
                    {
                        if (st.prefab == null) continue;
                        _usedThisLayer.TryGetValue(st.prefab, out int u);
                        _usedThisLayer[st.prefab] = u + 1;
                    }
                    return steps.Count;
                }

                for (int i = 0; i < spawned.Count; i++)
                    if (spawned[i] != null) DestroyAny(spawned[i].gameObject);
            }

            return 0;
        }

        bool LinkLoopFillChain(
            DungeonSocket a, DungeonSocket b,
            List<LoopFillStep> steps, List<DungeonModule> spawned)
        {
            var entries = new DungeonSocket[spawned.Count];
            var exits = new DungeonSocket[spawned.Count];
            for (int i = 0; i < spawned.Count; i++)
            {
                entries[i] = FindSocketNear(spawned[i], steps[i].entryPos);
                exits[i] = FindSocketNear(spawned[i], steps[i].exitPos);
                if (entries[i] == null || exits[i] == null || entries[i] == exits[i])
                    return false;
            }

            for (int i = 0; i < spawned.Count; i++)
            {
                Register(spawned[i]);
                if (steps[i].kind == ModuleKind.Corridor) _corridorsBuilt++;
                else if (steps[i].kind == ModuleKind.Junction) _junctionsBuilt++;
                else _roomsBuilt++;
            }

            NoteConnectedSockets(a, entries[0]);
            for (int i = 0; i + 1 < spawned.Count; i++)
                NoteConnectedSockets(exits[i], entries[i + 1]);
            NoteConnectedSockets(b, exits[spawned.Count - 1]);

            for (int i = 0; i < spawned.Count; i++)
                foreach (DungeonSocket s in spawned[i].Sockets)
                    if (s != entries[i] && s != exits[i]) _open.Add(s);

            return true;
        }

        static DungeonSocket FindSocketNear(DungeonModule mod, Vector3 worldPos)
        {
            DungeonSocket best = null;
            float bestSqr = 0.25f * 0.25f;
            foreach (DungeonSocket s in mod.Sockets)
            {
                if (s == null) continue;
                float d2 = (s.transform.position - worldPos).sqrMagnitude;
                if (d2 < bestSqr) { bestSqr = d2; best = s; }
            }
            return best;
        }


        static bool ShouldPreserveModulePlacement(DungeonModule module) =>
            module != null
            && (module.kind == ModuleKind.Start || module.kind == ModuleKind.Boss);

        bool TryAlignModuleToSocket(
            DungeonModule movableModule,
            DungeonSocket movableSocket,
            DungeonSocket fixedSocket,
            DungeonModule fixedModule)
        {
            if (movableModule == null || movableSocket == null || fixedSocket == null || fixedModule == null)
                return false;

            Vector3 savedPos = movableModule.transform.position;
            Quaternion savedRot = movableModule.transform.rotation;
            AlignModule(movableModule.transform, movableSocket.transform, fixedSocket.transform);
            if (!SocketsCoincide(fixedSocket.transform, movableSocket.transform))
            {
                movableModule.transform.SetPositionAndRotation(savedPos, savedRot);
                return false;
            }

            if (Overlaps(movableModule, fixedModule))
            {
                movableModule.transform.SetPositionAndRotation(savedPos, savedRot);
                return false;
            }

            return true;
        }

        static bool IsRoomLikeModule(DungeonModule module) =>
            module.kind == ModuleKind.Room
            || module.kind == ModuleKind.Start
            || module.kind == ModuleKind.Boss
            || module.kind == ModuleKind.Stair;

        static bool AreModulesHorizontallyAdjacent(DungeonModule a, DungeonModule b, float maxGap)
        {
            Bounds ba = a.WorldBounds();
            Bounds bb = b.WorldBounds();
            float overlapY = Mathf.Min(ba.max.y, bb.max.y) - Mathf.Max(ba.min.y, bb.min.y);
            if (overlapY <= 0.1f)
                return false;

            float gapX = Mathf.Max(0f, Mathf.Max(ba.min.x - bb.max.x, bb.min.x - ba.max.x));
            float gapZ = Mathf.Max(0f, Mathf.Max(ba.min.z - bb.max.z, bb.min.z - ba.max.z));
            bool touchX = gapX <= maxGap && ba.min.z < bb.max.z + maxGap && ba.max.z > bb.min.z - maxGap;
            bool touchZ = gapZ <= maxGap && ba.min.x < bb.max.x + maxGap && ba.max.x > bb.min.x - maxGap;
            return touchX || touchZ;
        }

        bool SocketMatches(DungeonSocket s, DungeonSocket target) =>
            SocketsCoincide(s.transform, target.transform);

        // ================================================================
        //  GridMesh (網目状) 生成
        // ================================================================
        enum GridCellRole { Path, Room, Start, Boss }

        struct GridLayoutCell
        {
            public Vector2Int pos;
            public GridCellRole role;
            public int connMask; // N=1,E=2,S=4,W=8
            public ModuleKind pathKind; // Path セルのみ: Corridor / Junction
        }

        int _gridBuildW, _gridBuildH;

        bool TryBuildGridMesh()
        {
            float cell = ResolveGridCellSize();
            if (!PlanGridLayout(out var cells, out Vector2Int startCell, out Vector2Int bossCell))
                return false;

            Vector3 origin = _layerParent != null ? _layerParent.position : transform.position;
            Quaternion baseRot = _layerParent != null ? _layerParent.rotation : transform.rotation;
            int bossMask = 0;
            foreach (var c in cells) if (c.pos == bossCell) { bossMask = c.connMask; break; }

            foreach (var entry in cells)
            {
                if (entry.role == GridCellRole.Boss) continue;

                Vector3 pos = GridToWorld(entry.pos, cell, origin);
                bool placed;
                if (entry.role == GridCellRole.Start)
                    placed = PlaceModuleOnGrid(new List<GameObject> { startRoomPrefab }, ModuleKind.Start, pos, baseRot, entry.connMask, true);
                else if (entry.role == GridCellRole.Room)
                    placed = PlaceModuleOnGrid(roomPrefabs, ModuleKind.Room, pos, baseRot, entry.connMask, true);
                else
                    placed = PlacePathModule(entry.pathKind, pos, baseRot, entry.connMask);

                if (!placed)
                    Debug.LogWarning($"[ModularDungeon] GridMesh 配置失敗 cell=({entry.pos.x},{entry.pos.y}) role={entry.role} mask={entry.connMask}", this);
            }

            bool bossPlaced = bossRoomPrefab == null;
            if (bossRoomPrefab != null)
            {
                Vector3 bossPos = GridToWorld(bossCell, cell, origin);
                var existing = FindModuleNear(bossPos, cell * 0.45f);
                if (existing != null)
                {
                    DestroyAny(existing.gameObject);
                    _placed.Remove(existing);
                    if (existing.kind == ModuleKind.Room) _roomsBuilt--;
                }
                bossPlaced = PlaceModuleOnGrid(
                    new List<GameObject> { bossRoomPrefab }, ModuleKind.Boss, bossPos, baseRot, bossMask, true);
            }

            if (stairRoomPrefab != null && stairCount > 0)
            {
                int stairs = 0;
                var deadCells = new List<GridLayoutCell>();
                foreach (var c in cells)
                {
                    if (c.role == GridCellRole.Start || c.role == GridCellRole.Boss) continue;
                    if (BitCount(c.connMask) <= 1) deadCells.Add(c);
                }
                deadCells.Sort((a, b) =>
                    (b.pos - startCell).sqrMagnitude.CompareTo((a.pos - startCell).sqrMagnitude));
                foreach (var dc in deadCells)
                {
                    if (stairs >= stairCount) break;
                    Vector3 pos = GridToWorld(dc.pos, cell, origin);
                    var existing = FindModuleNear(pos, cell * 0.45f);
                    if (existing != null)
                    {
                        DestroyAny(existing.gameObject);
                        _placed.Remove(existing);
                        if (existing.kind == ModuleKind.Room) _roomsBuilt--;
                        else if (existing.kind == ModuleKind.Corridor) _corridorsBuilt--;
                        else if (existing.kind == ModuleKind.Junction) _junctionsBuilt--;
                    }
                    if (PlaceModuleOnGrid(new List<GameObject> { stairRoomPrefab }, ModuleKind.Stair, pos, baseRot, dc.connMask, true))
                        stairs++;
                }
            }

            SealOpenings();
            ResolveConnectedOpeningOverlaps();

            // 階段が 1 つも建たなかった層は「出口の存在しない層」になる。
            // Organic 側（EvaluateOrganicBuildSuccess）には同じガードが入っているのに
            // GridMesh だけ抜けていて、上りゲートも鍵も無い層が「生成成功」として
            // 通ってしまい、その層から永久に出られなくなっていた。
            // （WireFloorGateInteractables は Stair 以外を全部 skip し、
            //   DungeonFloorKeyPlacer も出口階段が無いと施錠せず即 return する）
            bool stairsOk = stairCount <= 0 || _stairsBuilt >= 1;
            if (!stairsOk)
            {
                Debug.LogWarning(
                    $"[ModularDungeon] GridMesh: 階段を 1 つも配置できませんでした"
                    + $"（袋小路セルが無い / ソケット不一致）。別 seed で作り直します。", this);
            }

            bool ok = _roomsBuilt >= roomCount && _corridorsBuilt >= corridorCount
                && _junctionsBuilt >= junctionCount && bossPlaced && stairsOk;
            return ok;
        }

        bool PlanGridLayout(out List<GridLayoutCell> cells, out Vector2Int startCell, out Vector2Int bossCell)
        {
            cells = new List<GridLayoutCell>();
            int gw = gridMeshWidth;
            int gh = gridMeshHeight;
            startCell = new Vector2Int(gw / 2, gh / 2);
            bossCell = startCell;
            _gridBuildW = gw;
            _gridBuildH = gh;

            int targetCells = Mathf.Max(4, roomCount + corridorCount + junctionCount + 2);
            if (gw * gh < targetCells)
            {
                gw = Mathf.Max(gw, Mathf.CeilToInt(Mathf.Sqrt(targetCells)));
                gh = Mathf.Max(gh, Mathf.CeilToInt((float)targetCells / gw));
                _gridBuildW = gw;
                _gridBuildH = gh;
                startCell = new Vector2Int(gw / 2, gh / 2);
            }

            var active = GrowActiveCells(gw, gh, startCell, targetCells);
            if (active.Count < 4) return false;

            var edges = new List<(Vector2Int a, Vector2Int b)>();
            foreach (var p in active)
            {
                var right = new Vector2Int(p.x + 1, p.y);
                var north = new Vector2Int(p.x, p.y + 1);
                if (active.Contains(right)) edges.Add((p, right));
                if (active.Contains(north)) edges.Add((p, north));
            }

            var parent = new Dictionary<Vector2Int, Vector2Int>();
            foreach (var p in active) parent[p] = p;
            Vector2Int Find(Vector2Int x)
            {
                if (parent[x] != x) parent[x] = Find(parent[x]);
                return parent[x];
            }
            void Union(Vector2Int a, Vector2Int b)
            {
                var ra = Find(a); var rb = Find(b);
                if (ra != rb) parent[rb] = ra;
            }

            var shuffled = new List<(Vector2Int a, Vector2Int b)>(edges);
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }

            var graphEdges = new HashSet<(Vector2Int, Vector2Int)>();
            foreach (var e in shuffled)
            {
                if (Find(e.a) != Find(e.b))
                {
                    Union(e.a, e.b);
                    graphEdges.Add(NormEdge(e.a, e.b));
                }
            }

            var conn = new Dictionary<Vector2Int, int>();
            foreach (var p in active) conn[p] = 0;
            foreach (var e in graphEdges)
            {
                conn[e.Item1] |= DirMask(e.Item1, e.Item2);
                conn[e.Item2] |= DirMask(e.Item2, e.Item1);
            }

            // 追加接続(閉路)。次数4を作らないよう上限3
            var extra = new List<(Vector2Int a, Vector2Int b)>(edges);
            for (int i = extra.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (extra[i], extra[j]) = (extra[j], extra[i]);
            }
            foreach (var e in extra)
            {
                var ne = NormEdge(e.a, e.b);
                if (graphEdges.Contains(ne)) continue;
                if (_rng.NextDouble() >= gridExtraConnectionChance) continue;
                int da = BitCount(conn[e.a]) + 1;
                int db = BitCount(conn[e.b]) + 1;
                if (da > 3 || db > 3) continue;
                graphEdges.Add(ne);
                conn[e.a] |= DirMask(e.a, e.b);
                conn[e.b] |= DirMask(e.b, e.a);
            }

            var roomCells = new HashSet<Vector2Int> { startCell };
            var candidates = new List<Vector2Int>(active);
            candidates.Remove(startCell);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }
            foreach (var c in candidates)
            {
                if (roomCells.Count >= roomCount + 2) break;
                roomCells.Add(c);
            }

            float best = -1f;
            bossCell = startCell;
            foreach (var r in roomCells)
            {
                if (r == startCell) continue;
                float d = (r - startCell).sqrMagnitude;
                if (d > best) { best = d; bossCell = r; }
            }

            foreach (var p in active)
            {
                GridCellRole role;
                if (p == startCell) role = GridCellRole.Start;
                else if (p == bossCell && bossRoomPrefab != null) role = GridCellRole.Boss;
                else if (roomCells.Contains(p)) role = GridCellRole.Room;
                else role = GridCellRole.Path;

                cells.Add(new GridLayoutCell
                {
                    pos = p,
                    role = role,
                    connMask = conn[p],
                    pathKind = ModuleKind.Corridor
                });
            }

            AssignPathModuleKinds(cells);
            return cells.Count > 0;
        }

        HashSet<Vector2Int> GrowActiveCells(int gw, int gh, Vector2Int start, int target)
        {
            var active = new HashSet<Vector2Int> { start };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);

            while (active.Count < target)
            {
                if (queue.Count == 0)
                {
                    bool added = false;
                    foreach (var p in active)
                    {
                        foreach (var n in GridNeighbors(p, gw, gh))
                        {
                            if (active.Contains(n)) continue;
                            active.Add(n);
                            queue.Enqueue(n);
                            added = true;
                            break;
                        }
                        if (added) break;
                    }
                    if (!added) break;
                    continue;
                }

                var cur = queue.Dequeue();
                var neighbors = GridNeighbors(cur, gw, gh);
                for (int i = neighbors.Count - 1; i > 0; i--)
                {
                    int j = _rng.Next(i + 1);
                    (neighbors[i], neighbors[j]) = (neighbors[j], neighbors[i]);
                }
                foreach (var n in neighbors)
                {
                    if (active.Count >= target) break;
                    if (active.Add(n)) queue.Enqueue(n);
                }
            }
            return active;
        }

        static List<Vector2Int> GridNeighbors(Vector2Int p, int gw, int gh)
        {
            var list = new List<Vector2Int>(4);
            if (p.x + 1 < gw) list.Add(new Vector2Int(p.x + 1, p.y));
            if (p.x - 1 >= 0) list.Add(new Vector2Int(p.x - 1, p.y));
            if (p.y + 1 < gh) list.Add(new Vector2Int(p.x, p.y + 1));
            if (p.y - 1 >= 0) list.Add(new Vector2Int(p.x, p.y - 1));
            return list;
        }

        void AssignPathModuleKinds(List<GridLayoutCell> cells)
        {
            var pathIdx = new List<int>();
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].role == GridCellRole.Path) pathIdx.Add(i);

            pathIdx.Sort((a, b) =>
            {
                ClassifyPathCell(cells[a].connMask, out bool ja, out _);
                ClassifyPathCell(cells[b].connMask, out bool jb, out _);
                if (ja != jb) return jb.CompareTo(ja);
                return BitCount(cells[b].connMask).CompareTo(BitCount(cells[a].connMask));
            });

            int jAssigned = 0, cAssigned = 0;
            foreach (int i in pathIdx)
            {
                var c = cells[i];
                ClassifyPathCell(c.connMask, out bool preferJunction, out bool preferCorridor);
                ModuleKind pk;
                if (preferJunction && jAssigned < junctionCount && junctionPrefabs.Count > 0)
                {
                    pk = ModuleKind.Junction;
                    jAssigned++;
                }
                else if (preferCorridor && cAssigned < corridorCount && corridorPrefabs.Count > 0)
                {
                    pk = ModuleKind.Corridor;
                    cAssigned++;
                }
                else if (cAssigned < corridorCount && corridorPrefabs.Count > 0)
                {
                    pk = ModuleKind.Corridor;
                    cAssigned++;
                }
                else if (jAssigned < junctionCount && junctionPrefabs.Count > 0)
                {
                    pk = ModuleKind.Junction;
                    jAssigned++;
                }
                else
                    pk = corridorPrefabs.Count > 0 ? ModuleKind.Corridor : ModuleKind.Junction;

                c.pathKind = pk;
                cells[i] = c;
            }
        }

        bool PlacePathModule(ModuleKind preferKind, Vector3 worldPos, Quaternion baseRot, int requiredMask)
        {
            var all = new List<GameObject>();
            if (preferKind == ModuleKind.Junction)
            {
                all.AddRange(junctionPrefabs);
                all.AddRange(corridorPrefabs);
            }
            else
            {
                all.AddRange(corridorPrefabs);
                all.AddRange(junctionPrefabs);
            }
            if (all.Count == 0) return false;
            if (!TryPickPrefab(all, requiredMask, false, out var prefab, out float yaw))
                return false;

            ModuleKind kind = junctionPrefabs.Contains(prefab) ? ModuleKind.Junction : ModuleKind.Corridor;
            var mod = SpawnModule(prefab, kind);
            mod.transform.SetParent(_root, false);
            mod.transform.SetPositionAndRotation(worldPos, baseRot * Quaternion.Euler(0f, yaw, 0f));
            Register(mod);
            if (kind == ModuleKind.Corridor) _corridorsBuilt++;
            else _junctionsBuilt++;
            return true;
        }

        static (Vector2Int, Vector2Int) NormEdge(Vector2Int a, Vector2Int b)
            => a.x < b.x || (a.x == b.x && a.y < b.y) ? (a, b) : (b, a);

        static int DirMask(Vector2Int from, Vector2Int to)
        {
            int dx = to.x - from.x, dz = to.y - from.y;
            if (dz > 0) return 1;
            if (dx > 0) return 2;
            if (dz < 0) return 4;
            if (dx < 0) return 8;
            return 0;
        }

        static int BitCount(int mask)
        {
            int n = 0;
            while (mask != 0) { n += mask & 1; mask >>= 1; }
            return n;
        }

        static void ClassifyPathCell(int mask, out bool isJunction, out bool isStraight)
        {
            int deg = BitCount(mask);
            isJunction = deg >= 3;
            isStraight = deg == 2 && ((mask & 5) == 5 || (mask & 10) == 10);
            if (deg == 2 && !isStraight) isJunction = true;
        }

        Vector3 GridToWorld(Vector2Int cell, float cellSize, Vector3 origin)
        {
            float ox = (_gridBuildW - 1) * cellSize * 0.5f;
            float oz = (_gridBuildH - 1) * cellSize * 0.5f;
            return origin + new Vector3(cell.x * cellSize - ox, 0f, cell.y * cellSize - oz);
        }

        float ResolveGridCellSize()
        {
            if (gridCellSize > 0.01f) return gridCellSize;
            float maxSize = 0f;
            maxSize = Mathf.Max(maxSize, MeasurePrefabFootprint(startRoomPrefab));
            maxSize = Mathf.Max(maxSize, MeasurePrefabFootprint(bossRoomPrefab));
            foreach (var p in roomPrefabs) maxSize = Mathf.Max(maxSize, MeasurePrefabFootprint(p));
            foreach (var p in corridorPrefabs) maxSize = Mathf.Max(maxSize, MeasurePrefabFootprint(p));
            foreach (var p in junctionPrefabs) maxSize = Mathf.Max(maxSize, MeasurePrefabFootprint(p));
            return maxSize > 0.01f ? maxSize : 4f;
        }

        float MeasurePrefabFootprint(GameObject prefab)
        {
            if (prefab == null) return 0f;
            var mod = SpawnModule(prefab, ModuleKind.Room);
            var b = mod.WorldBounds();
            DestroyAny(mod.gameObject);
            return Mathf.Max(b.size.x, b.size.z);
        }

        bool PlaceModuleOnGrid(List<GameObject> prefabs, ModuleKind kind, Vector3 worldPos, Quaternion baseRot, int requiredMask, bool relaxDoors)
        {
            if (prefabs == null || prefabs.Count == 0) return false;
            if (!TryPickPrefab(prefabs, requiredMask, relaxDoors, out var bestPrefab, out float bestYaw))
                return false;

            var mod = SpawnModule(bestPrefab, kind);
            mod.transform.SetParent(_root, false);
            mod.transform.SetPositionAndRotation(worldPos, baseRot * Quaternion.Euler(0f, bestYaw, 0f));
            Register(mod);

            if (kind == ModuleKind.Corridor) _corridorsBuilt++;
            else if (kind == ModuleKind.Junction) _junctionsBuilt++;
            else if (kind == ModuleKind.Room) _roomsBuilt++;
            else if (kind == ModuleKind.Stair) _stairsBuilt++;
            else if (kind == ModuleKind.Boss) _bossBuilt++;
            return true;
        }

        bool TryPickPrefab(List<GameObject> prefabs, int requiredMask, bool relaxDoors,
            out GameObject bestPrefab, out float bestYaw)
        {
            bestPrefab = null;
            bestYaw = 0f;
            int need = BitCount(requiredMask);
            int bestOverlap = -1;
            int bestExtra = int.MaxValue;

            foreach (int pi in ShuffledIndices(prefabs.Count))
            {
                var prefab = prefabs[pi];
                for (int yaw = 0; yaw < 360; yaw += 90)
                {
                    int mask = GetPrefabDoorMask(prefab, yaw);
                    int overlap = BitCount(mask & requiredMask);
                    int extra = BitCount(mask & ~requiredMask);

                    bool ok;
                    if (relaxDoors)
                        ok = overlap >= 1;
                    else if (need <= 1)
                        ok = overlap >= need;
                    else
                        ok = overlap >= need;

                    if (!ok) continue;
                    if (overlap > bestOverlap || (overlap == bestOverlap && extra < bestExtra))
                    {
                        bestOverlap = overlap;
                        bestExtra = extra;
                        bestPrefab = prefab;
                        bestYaw = yaw;
                    }
                }
            }
            return bestPrefab != null;
        }

        int GetPrefabDoorMask(GameObject prefab, float yawDeg)
        {
            var temp = SpawnModule(prefab, ModuleKind.Room);
            temp.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            int mask = GetModuleDoorMask(temp);
            DestroyAny(temp.gameObject);
            return mask;
        }

        static int GetModuleDoorMask(DungeonModule mod)
        {
            int mask = 0;
            foreach (var s in mod.Sockets)
            {
                Vector3 f = mod.transform.InverseTransformDirection(s.transform.forward);
                if (f.z > 0.7f) mask |= 1;
                else if (f.x > 0.7f) mask |= 2;
                else if (f.z < -0.7f) mask |= 4;
                else if (f.x < -0.7f) mask |= 8;
            }
            return mask;
        }

        DungeonModule FindModuleNear(Vector3 pos, float radius)
        {
            float r2 = radius * radius;
            foreach (var m in _placed)
                if ((m.transform.position - pos).sqrMagnitude <= r2) return m;
            return null;
        }

        // 全ての行き止まり(余った開口 + 配置失敗した開口)を封鎖壁で塞ぐ。
        // 接続ではなく開口に蓋をするだけなので必ず成功し、奈落を無くす。
        //
        // かつては「床付き cap モジュールを被せる」経路もあったが廃止した。
        // cap は部屋を1つ増やして蓋をする方式でスペースを食い、
        // マップ上にも小部屋として残って層の形が読みにくくなる。
        // 封鎖壁は開口を塞ぐだけで場所を取らず、素材も隣の壁から借りるので継ぎ目が出ない。
        void SealOpenings()
        {
            var all = new List<DungeonSocket>(_open);
            all.AddRange(_deadEnds);
            all.RemoveAll(s => s == null);

            // 封鎖壁の大きさをトンネルの実寸から測るので、置いたばかりのモジュールの当たり判定を反映させておく
            Physics.SyncTransforms();

            if (all.Count == 0) { _open.Clear(); _deadEnds.Clear(); return; }

            _open.Clear();
            _deadEnds.Clear();

            foreach (var s in all)
            {
                if (IsDescentSocket(s) || IsUpSocket(s))
                    continue;

                // 使わない出入口の印。施錠扉などはこれを見て飛ばす（壁の中に扉を立てないため）
                s.ClosedByWall = true;
                SealWithWall(s);
            }
        }

        // capが置けない行き止まりを封鎖壁で塞ぐ(スペース不要なので重ならない、通行不可で奈落防止)
        void SealWithWall(DungeonSocket s)
        {
            // 使わない出入口は、トンネルごと消して壁で埋める。
            // 通路の先が行き止まりだと、プレイヤーは「何かあるかも」と入りたくなってしまうため。
            if (closeUnusedDoorwaysWithWall && TryCloseDoorway(s))
                return;

            float lift = Mathf.Max(0f, wallFloorVerticalSeparation);
            // 封鎖壁の原点は「開口の床中央」。+Z = 塞ぐ向き(プレイヤーから見て奥)。
            Vector3 basePos = s.transform.position + Vector3.up * lift;
            Quaternion baseRot = Quaternion.LookRotation(s.transform.forward, Vector3.up);
            Vector2 sealSize = ResolveSealSize(s, basePos.y);

            if (sealWallPrefab != null)
            {
                var go = Instantiate(sealWallPrefab, _root, false);
                go.name = "SealWall";
                go.transform.SetPositionAndRotation(basePos, baseRot);

                var seal = go.GetComponent<DungeonDeadEndSeal>();
                if (seal != null)
                {
                    // 見た目の決定順: プロファイル指定 > 隣接する壁からの自動拝借 > プレハブ既定
                    // (レイヤー内でも部屋キットが混ざるので、自動拝借を既定にしている)
                    Material nbMat; float nbTile;
                    bool picked = TryPickNeighborWallLook(s, out nbMat, out nbTile);

                    if (sealWallMaterial != null) seal.SetMaterial(sealWallMaterial);
                    else if (picked) seal.SetMaterial(nbMat);

                    if (sealWallTileSize > 0f) seal.SetTileSize(sealWallTileSize);
                    else if (picked && nbTile > 0f) seal.SetTileSize(nbTile);

                    seal.Fit(sealSize.x, sealSize.y, sealWallThickness);
                    return;
                }

                // DungeonDeadEndSeal が付いていないプレハブでも一応使えるようにする
                go.transform.localScale = new Vector3(sealSize.x, sealSize.y, sealWallThickness);
                return;
            }

            // フォールバック: 素のCube(プレハブ未設定時の従来動作)
            var w = GameObject.CreatePrimitive(PrimitiveType.Cube);
            w.name = "SealWall";
            w.transform.SetParent(_root, false);
            w.transform.SetPositionAndRotation(
                basePos + Vector3.up * (sealSize.y * 0.5f),
                baseRot);
            w.transform.localScale = new Vector3(sealSize.x, sealSize.y, sealWallThickness);

            // 隣接する壁から素材を借りて、露骨な白いキューブにならないようにする。
            if (TryPickNeighborWallLook(s, out Material fallbackWallMat, out _) && fallbackWallMat != null)
                w.GetComponent<MeshRenderer>().sharedMaterial = fallbackWallMat;
        }

        /// <summary>
        /// 封鎖壁の大きさ（幅, 高さ）を、塞ぐ位置のトンネルの実寸から決める。
        ///
        /// 以前は <see cref="sealWallSize"/>（既定 4×3m）固定だったため、天井が 4m ある
        /// PlainRoom 系のトンネルでは上に約 1m の隙間が空き、外が見えていた。
        /// 部屋キットごとにトンネルの寸法は違うので、固定値ではなく毎回測る。
        ///
        /// トンネルの少し内側から、上・左・右へ光線を飛ばして天井と側壁を探し、
        /// 継ぎ目が見えないよう少しだけ大きめにする（トンネルの端なので、はみ出しても見えない）。
        /// 測れなかった向きは <see cref="sealWallSize"/> を使う。小さくはしない。
        /// </summary>
        Vector2 ResolveSealSize(DungeonSocket s, float floorY)
        {
            const float overlapSide = 0.2f;   // 側壁へのかぶせ（片側）
            const float overlapTop = 0.2f;    // 天井へのかぶせ
            const float maxProbe = 12f;

            Vector3 fwd = s.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) return sealWallSize;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // ソケットの 0.5m 内側・腰の高さから測る（ソケット上だと壁の端をかすめるため）
            Vector3 origin = new Vector3(s.transform.position.x, floorY + 1f, s.transform.position.z) - fwd * 0.5f;

            float width = sealWallSize.x;
            float height = sealWallSize.y;

            if (Physics.Raycast(origin, Vector3.up, out RaycastHit up, maxProbe, ~0, QueryTriggerInteraction.Ignore))
                height = Mathf.Max(height, up.point.y - floorY + overlapTop);

            bool hitL = Physics.Raycast(origin, -right, out RaycastHit left, maxProbe, ~0, QueryTriggerInteraction.Ignore);
            bool hitR = Physics.Raycast(origin, right, out RaycastHit rightHit, maxProbe, ~0, QueryTriggerInteraction.Ignore);
            if (hitL && hitR)
                width = Mathf.Max(width, left.distance + rightHit.distance + overlapSide * 2f);

            return new Vector2(width, height);
        }

        /// <summary>
        /// 使わない出入口を、トンネルごと消して壁で埋める。
        ///
        /// 部屋キットごとに部品の名前も作りも違うので、名前ではなく形で判断する。
        ///   1. 出入口の左右にある「壁の板」（床から立つ、薄くて幅のある物）を探し、壁の線の位置と板の幅を測る
        ///   2. 壁の線より外（トンネル）と、壁の線上の開口部分（柱・鴨居・アーチ・敷居）を消す
        ///   3. 隣の壁の板を複製して、開口の幅ぴったりに並べる
        /// 壁の板が見つからない部屋（洞窟状の IcicleRoom など）は、トンネルだけ消して
        /// 開口を周りの壁の素材の板で塞ぐ（<see cref="TryCloseTunnelWithPatch"/>）。
        ///
        /// ソケットは消さずに壁の中へ移す。強制戦闘のバリアや敵の入口の計算が全ソケットを使うので、
        /// 消すと参照切れになり、トンネルの先に残すと壁の外に物が出てしまう。
        /// 床の範囲の集計は非表示の物も数えるため、部品は非表示ではなく削除する（ミニマップに残さない）。
        /// </summary>
        bool TryCloseDoorway(DungeonSocket s)
        {
            // 折れ曲がりトンネルの出入口（2026-11-09）は、塞ぐ板を部屋が持っている
            var doorway = DungeonDoorway.FindFor(s);
            if (doorway != null)
            {
                if (!doorway.legacyClose) { doorway.Close(); return true; }
                doorway.CloseTunnelOnly();   // つなぎ足し: 新しい分を消して、元のトンネルは下の従来のやり方で塞ぐ
                Physics.SyncTransforms();
            }

            var mod = s.GetComponentInParent<DungeonModule>();
            if (mod == null) return false;

            Vector3 S = s.transform.position;
            Vector3 F = s.transform.forward;
            F.y = 0f;
            if (F.sqrMagnitude < 1e-4f) return false;
            F.Normalize();
            Vector3 R = Vector3.Cross(Vector3.up, F);
            float floorY = S.y;

            // --- 1. 左右の壁の板を探す -------------------------------------------------
            Renderer left = null, right = null;
            float leftInner = float.NegativeInfinity, rightInner = float.PositiveInfinity;
            float leftAlong = 0f, rightAlong = 0f;

            foreach (var r in mod.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || r.transform.IsChildOf(s.transform)) continue;
                Bounds b = r.bounds;
                if (b.size.y < 2.5f || b.min.y > floorY + 0.3f) continue;       // 床から立つ背の高い物

                Vector3 d = b.center - S;
                float along = Vector3.Dot(d, F);
                float lat = Vector3.Dot(d, R);
                float sizeLat = Mathf.Abs(Vector3.Dot(b.size, R));
                float sizeAlong = Mathf.Abs(Vector3.Dot(b.size, F));
                if (sizeAlong > 1.0f || sizeLat < 1.5f) continue;                 // 薄くて幅のある板（柱や側壁は除く）
                if (along > 0.6f || along < -12f) continue;
                if (Mathf.Abs(lat) > 10f) continue;

                if (lat < 0f)
                {
                    float inner = lat + sizeLat * 0.5f;
                    if (inner < -1.5f && inner > leftInner) { leftInner = inner; left = r; leftAlong = along; }
                }
                else
                {
                    float inner = lat - sizeLat * 0.5f;
                    if (inner > 1.5f && inner < rightInner) { rightInner = inner; right = r; rightAlong = along; }
                }
            }

            if (left == null || right == null || Mathf.Abs(leftAlong - rightAlong) > 0.3f)
                return TryCloseTunnelWithPatch(s, mod, S, F, R, floorY);

            float wallAlong = (leftAlong + rightAlong) * 0.5f;
            float gap = rightInner - leftInner;
            float w = Mathf.Abs(Vector3.Dot(right.bounds.size, R));
            int count = Mathf.RoundToInt(gap / w);
            if (count < 1 || count > 8 || Mathf.Abs(count * w - gap) > 0.35f)
                return TryCloseTunnelWithPatch(s, mod, S, F, R, floorY);

            // --- 2. トンネルと開口部分を消す ---------------------------------------------
            var remove = new List<GameObject>();
            foreach (var t in mod.GetComponentsInChildren<Transform>(true))
            {
                if (t == mod.transform || t == s.transform || s.transform.IsChildOf(t)) continue;
                if (t == left.transform || t == right.transform) continue;

                Vector3 p;
                var rend = t.GetComponent<Renderer>();
                var col = t.GetComponent<Collider>();
                bool perch = t.GetComponent<DungeonWatcherPerch>() != null;
                if (rend != null) p = rend.bounds.center;
                else if (col != null) p = col.bounds.center;
                else if (perch || t.GetComponent<Light>() != null) p = t.position;
                else continue;

                Vector3 d = p - S;
                float along = Vector3.Dot(d, F);
                float lat = Vector3.Dot(d, R);

                bool inOpening = lat > leftInner + 0.05f && lat < rightInner - 0.05f;
                bool tunnelOrFrame = along > wallAlong - 0.7f && along <= 0.8f;
                // 出入口の前で見張る敵の止まり木も、出入口と一緒に要らなくなる
                bool doorPerch = perch && Mathf.Abs(lat) < 1.5f && along <= wallAlong && along >= wallAlong - 4f;

                if ((inOpening && tunnelOrFrame) || doorPerch)
                    remove.Add(t.gameObject);
            }

            for (int i = 0; i < remove.Count; i++)
            {
                // 親ごと消えたものはスキップ
                if (remove[i] != null) DestroyImmediate(remove[i]);
            }

            // --- 3. 隣の壁の板を並べて埋める -----------------------------------------------
            // 右の板を基準に、左へ板の幅ずつずらして並べる（形・素材・当たり判定がそのまま揃う）
            GameObject template = right.gameObject;
            for (int i = 1; i <= count; i++)
            {
                GameObject fill = Instantiate(template, template.transform.parent);
                fill.name = template.name + "_DoorFill" + i;
                fill.transform.SetPositionAndRotation(template.transform.position - R * (w * i), template.transform.rotation);
                fill.transform.localScale = template.transform.localScale;
            }

            // ソケットは壁の中へ（参照切れにせず、壁の外にも出さない）
            s.transform.position = S + F * wallAlong;
            return true;
        }

        /// <summary>
        /// 壁の板が並んでいない部屋用。出入口から外へ伸びるトンネル部品だけを消し、
        /// 開口を周りの壁の素材の板で塞ぐ。トンネルが見つからなければ false（従来の封鎖壁に任せる）。
        /// </summary>
        bool TryCloseTunnelWithPatch(DungeonSocket s, DungeonModule mod, Vector3 S, Vector3 F, Vector3 R, float floorY)
        {
            const float maxTunnelDepth = 7f;

            // 素材は消す前に借りておく（消した後だと、借りる相手がトンネルになりかねない）
            TryPickNeighborWallLook(s, out Material patchMat, out _);

            var remove = new List<GameObject>();
            float innermost = 0f;
            float halfWidth = 0f, top = floorY;
            foreach (var t in mod.GetComponentsInChildren<Transform>(true))
            {
                if (t == mod.transform || t == s.transform || s.transform.IsChildOf(t)) continue;
                var rend = t.GetComponent<Renderer>();
                var col = t.GetComponent<Collider>();
                if (rend == null && col == null) continue;
                Bounds b = rend != null ? rend.bounds : col.bounds;

                Vector3 d = b.center - S;
                float lat = Vector3.Dot(d, R);
                float sizeLat = Mathf.Abs(Vector3.Dot(b.size, R));
                float sizeAlong = Mathf.Abs(Vector3.Dot(b.size, F));
                float alongCenter = Vector3.Dot(d, F);
                float alongMin = alongCenter - sizeAlong * 0.5f;
                float alongMax = alongCenter + sizeAlong * 0.5f;

                // トンネルの中に収まっている物だけ（部屋の本体にかかる物は消さない）
                if (alongMin < -maxTunnelDepth || alongMax > 0.8f) continue;
                if (Mathf.Abs(lat) > 2.7f || sizeLat > 5.2f) continue;

                remove.Add(t.gameObject);
                innermost = Mathf.Min(innermost, alongMin);
                halfWidth = Mathf.Max(halfWidth, Mathf.Abs(lat) + sizeLat * 0.5f);
                top = Mathf.Max(top, b.max.y);
            }

            if (remove.Count == 0) return false;

            for (int i = 0; i < remove.Count; i++)
                if (remove[i] != null) DestroyImmediate(remove[i]);

            // 開口より一回り大きい板で塞ぐ（周りの壁にかぶせて継ぎ目を隠す）
            var patch = GameObject.CreatePrimitive(PrimitiveType.Cube);
            patch.name = "DoorPatch";
            patch.transform.SetParent(mod.transform, true);
            float height = top - floorY + 0.4f;
            patch.transform.SetPositionAndRotation(
                S + F * (innermost + 0.25f) + Vector3.up * (height * 0.5f - 0.2f),
                Quaternion.LookRotation(F, Vector3.up));
            patch.transform.localScale = Vector3.one;
            patch.transform.localScale = new Vector3(halfWidth * 2f + 0.6f, height, 0.6f);
            if (patchMat != null) patch.GetComponent<MeshRenderer>().sharedMaterial = patchMat;

            s.transform.position = S + F * innermost;
            return true;
        }



        /// <summary>
        /// 行き止まりを持つモジュールから、封鎖壁に使う壁マテリアルとテクスチャ密度を推定する。
        /// tileSize = 参照した壁のワールド幅 / マテリアルのUVタイル数。
        /// </summary>
        bool TryPickNeighborWallLook(DungeonSocket s, out Material mat, out float tileSize)
        {
            mat = null;
            tileSize = 0f;
            if (s == null) return false;

            var mod = s.GetComponentInParent<DungeonModule>();
            if (mod == null) return false;

            // 1周目は名前に Wall を含む物、見つからなければ2周目で「床/天井/小物ではない背の高い物」。
            // (Tunnel_Entrance のように Wall と名の付かない壁パーツを持つキットがあるため)
            MeshRenderer best = FindWallLikeRenderer(mod, s.transform.position, true)
                             ?? FindWallLikeRenderer(mod, s.transform.position, false);
            if (best == null) return false;

            mat = best.sharedMaterial;

            // テクスチャ1タイルのワールドサイズ = 参照壁のUV密度そのもの。
            // メッシュが読めない場合は 0 を返し、プレハブ既定のタイルサイズを使わせる。
            float measured;
            tileSize = TryMeasureTileSize(best, mat, out measured)
                ? Mathf.Clamp(measured, 0.2f, 8f)   // 特殊なUVでも破綻しないよう丸める
                : 0f;
            return true;
        }

        // 壁の見た目を借りる相手として不適切なもの(床・天井・小物・光源など)
        static readonly string[] NonWallNameHints =
        {
            "floor", "ceil", "torch", "light", "lamp", "door", "chest", "prop",
            "decor", "water", "stair", "rail", "banner", "grass", "rock_", "debris"
        };

        /// <summary>
        /// モジュール内から「壁として使えそうなレンダラ」をソケットに近い順で1つ選ぶ。
        /// requireWallName=true なら名前に Wall を含む物だけを対象にする。
        /// </summary>
        static MeshRenderer FindWallLikeRenderer(DungeonModule mod, Vector3 nearPos, bool requireWallName)
        {
            MeshRenderer best = null;
            float bestDist = float.MaxValue;

            foreach (var r in mod.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.sharedMaterial == null) continue;
                if (r.bounds.size.y < 1.5f) continue;   // 床・幅木・小物のような低い物は壁とみなさない

                string nm = r.gameObject.name;
                bool named = nm.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (requireWallName && !named) continue;

                if (!named)
                {
                    bool excluded = false;
                    string lower = nm.ToLowerInvariant();
                    for (int i = 0; i < NonWallNameHints.Length; i++)
                        if (lower.Contains(NonWallNameHints[i])) { excluded = true; break; }
                    if (excluded) continue;
                }

                float d = (r.bounds.center - nearPos).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = r; }
            }
            return best;
        }

        /// <summary>
        /// 壁メッシュの「ワールド面積 / UV面積」からテクスチャ1タイル分のメートル数を実測する。
        /// マテリアルのタイリング設定も加味するので、封鎖壁を周囲の壁と同じ密度で貼れる。
        /// Read/Write が無効なメッシュでは false(呼び出し側は既定値にフォールバック)。
        /// </summary>
        static bool TryMeasureTileSize(MeshRenderer src, Material mat, out float tileSize)
        {
            tileSize = 0f;
            var mf = src.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return false;

            Vector3[] verts;
            Vector2[] uvs;
            int[] tris;
            try
            {
                verts = mesh.vertices;
                uvs = mesh.uv;
                tris = mesh.triangles;
            }
            catch { return false; }

            if (verts.Length == 0 || uvs.Length != verts.Length || tris.Length < 3) return false;

            Vector2 st = Vector2.one;
            if (mat.HasProperty("_BaseMap")) st = mat.GetTextureScale("_BaseMap");
            else if (mat.HasProperty("_MainTex")) st = mat.GetTextureScale("_MainTex");
            if (Mathf.Abs(st.x) < 0.0001f) st.x = 1f;
            if (Mathf.Abs(st.y) < 0.0001f) st.y = 1f;

            Vector3 scale = src.transform.lossyScale;
            var samples = new List<float>();
            int step = Mathf.Max(3, (tris.Length / 3 / 24) * 3); // 最大24三角形だけ見る

            for (int i = 0; i + 2 < tris.Length; i += step)
            {
                Vector3 p0 = Vector3.Scale(verts[tris[i]], scale);
                Vector3 p1 = Vector3.Scale(verts[tris[i + 1]], scale);
                Vector3 p2 = Vector3.Scale(verts[tris[i + 2]], scale);
                float wArea = Vector3.Cross(p1 - p0, p2 - p0).magnitude * 0.5f;
                if (wArea < 1e-6f) continue;

                Vector2 q0 = Vector2.Scale(uvs[tris[i]], st);
                Vector2 q1 = Vector2.Scale(uvs[tris[i + 1]], st);
                Vector2 q2 = Vector2.Scale(uvs[tris[i + 2]], st);
                float uArea = Mathf.Abs((q1.x - q0.x) * (q2.y - q0.y) - (q2.x - q0.x) * (q1.y - q0.y)) * 0.5f;
                if (uArea < 1e-9f) continue;

                samples.Add(Mathf.Sqrt(wArea / uArea)); // メートル / UV1タイル
            }

            if (samples.Count == 0) return false;
            samples.Sort();
            tileSize = samples[samples.Count / 2]; // 外れ値に強い中央値
            return tileSize > 0.001f;
        }

        enum OpeningBlockerKind
        {
            Arch,
            Wall,
        }

        /// <summary>
        /// 接続済み開口の Arch/Wall 重なりを解消し、壁と床の共面も補正する。
        /// </summary>
        void ResolveConnectedOpeningOverlaps()
        {
            DisableOpeningBlockersAtConnectedOpenings();
            SeparateWallFloorSurfaces();
        }

        /// <summary>
        /// 接続済みソケット付近の Arch/Wall を整理する。
        /// Arch は両モジュール、Wall は modB（接続先）側だけ Destroy して二重描画を防ぐ。
        /// </summary>
        void DisableOpeningBlockersAtConnectedOpenings()
        {
            DiscoverGridConnectedSocketPairs();

            var toDestroy = new HashSet<GameObject>();
            float halfWidth = Mathf.Max(0.5f, connectedOpeningHalfWidth);
            float depth = Mathf.Max(0.25f, connectedOpeningDepth);
            int pairCount = Mathf.Min(_connectedSocketA.Count, _connectedSocketB.Count);

            for (int i = 0; i < pairCount; i++)
            {
                DungeonSocket a = _connectedSocketA[i];
                DungeonSocket b = _connectedSocketB[i];
                if (a == null || b == null || a == b)
                    continue;

                DungeonModule modA = a.GetComponentInParent<DungeonModule>();
                DungeonModule modB = b.GetComponentInParent<DungeonModule>();
                if (modA == null || modB == null || modA == modB)
                    continue;

                // Start 部屋は入口（Arch / Wall）を手置き前提で作ってあるため除去対象から外す。
                bool keepA = IsOpeningGeometryPreserved(modA);
                bool keepB = IsOpeningGeometryPreserved(modB);

                // 開口中央の Arch は両モジュールから除去。
                if (!keepA)
                {
                    CollectOpeningBlockersForSocket(a, modA, halfWidth, depth, toDestroy, OpeningBlockerKind.Arch);
                    CollectOpeningBlockersForSocket(b, modA, halfWidth, depth, toDestroy, OpeningBlockerKind.Arch);
                }

                if (!keepB)
                {
                    CollectOpeningBlockersForSocket(a, modB, halfWidth, depth, toDestroy, OpeningBlockerKind.Arch);
                    CollectOpeningBlockersForSocket(b, modB, halfWidth, depth, toDestroy, OpeningBlockerKind.Arch);

                    // 側壁 Wall は modB 側だけ除去（modA 側を残す）。
                    CollectOpeningBlockersForSocket(a, modB, halfWidth, depth, toDestroy, OpeningBlockerKind.Wall);
                    CollectOpeningBlockersForSocket(b, modB, halfWidth, depth, toDestroy, OpeningBlockerKind.Wall);
                }
            }

            foreach (GameObject go in toDestroy)
            {
                if (go != null)
                    DestroyAny(go); // エディタ実行時は Destroy が効かず開口が塞がったままになる
            }
        }

        /// <summary>接続開口の Arch / Wall 除去から保護するモジュールか（Start 部屋）。</summary>
        bool IsOpeningGeometryPreserved(DungeonModule module) =>
            preserveStartRoomWalls && module != null && module.kind == ModuleKind.Start;

        void SeparateWallFloorSurfaces()
        {
            float lift = wallFloorVerticalSeparation;
            if (lift <= 1e-5f)
                return;

            for (int i = 0; i < _placed.Count; i++)
            {
                DungeonModule module = _placed[i];
                if (module == null)
                    continue;

                Transform[] transforms = module.GetComponentsInChildren<Transform>(true);
                for (int j = 0; j < transforms.Length; j++)
                {
                    Transform t = transforms[j];
                    if (t == null || t == module.transform)
                        continue;
                    if (!string.Equals(t.gameObject.name, "Wall", System.StringComparison.Ordinal))
                        continue;

                    t.position += Vector3.up * lift;
                }
            }
        }

        void CollectOpeningBlockersForSocket(
            DungeonSocket socket,
            DungeonModule module,
            float halfWidth,
            float depth,
            HashSet<GameObject> destination,
            OpeningBlockerKind kind)
        {
            if (socket == null || module == null || destination == null)
                return;

            Vector3 socketPos = socket.transform.position;
            Vector3 forward = FlattenForward(socket.transform.forward);
            Vector3 tangent = Vector3.Cross(Vector3.up, forward);
            if (tangent.sqrMagnitude < 1e-6f)
                return;
            tangent.Normalize();

            Transform[] transforms = module.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (t == null || t == module.transform)
                    continue;
                if (!MatchesOpeningBlockerKind(t.gameObject.name, kind))
                    continue;

                GameObject blocker = ResolveOpeningBlockerRoot(t, module.transform, kind);
                if (blocker == null || destination.Contains(blocker))
                    continue;

                if (!BlockerIntersectsOpeningSlab(blocker, socketPos, tangent, forward, halfWidth, depth))
                    continue;

                // 側壁（ソケット前方軸と平行に走る壁）は開口を塞いでいないので除去しない。
                // 通路は幅が狭く側壁がソケット至近（接線 ±2m 程度）にあるため、この判定が無いと
                // connectedOpeningHalfWidth(±4.5m) × connectedOpeningDepth(±1.75m) のスラブに
                // 側壁が丸ごと入り、通路の口元の壁が消える。
                // NavMesh は RenderMeshes からベイクしているので、壁が消えると NavMesh も Collider も
                // 同時に抜け、敵が通路の壁を貫通して外へ出てしまう。
                if (kind == OpeningBlockerKind.Wall && !BlockerFacesOpening(blocker, tangent, forward))
                    continue;

                destination.Add(blocker);
            }
        }

        static GameObject ResolveOpeningBlockerRoot(Transform source, Transform moduleRoot, OpeningBlockerKind kind)
        {
            if (source == null || moduleRoot == null)
                return null;

            Transform current = source;
            GameObject best = null;
            while (current != null && current != moduleRoot)
            {
                if (MatchesOpeningBlockerKind(current.gameObject.name, kind))
                    best = current.gameObject;
                current = current.parent;
            }

            return best;
        }

        static bool MatchesOpeningBlockerKind(string name, OpeningBlockerKind kind)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            if (string.Equals(name, "SealWall", System.StringComparison.Ordinal))
                return false;

            switch (kind)
            {
                case OpeningBlockerKind.Arch:
                    return name.StartsWith("Arch", System.StringComparison.Ordinal);
                case OpeningBlockerKind.Wall:
                    return string.Equals(name, "Wall", System.StringComparison.Ordinal);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 側壁とみなすアスペクト比のしきい値。
        /// 前方向の広がりが接線方向の広がりのこの倍率を超えたら「ソケットと平行に走る側壁」と判定する。
        /// </summary>
        const float SideWallAspectThreshold = 1.25f;

        /// <summary>
        /// ブロッカーが開口に「正対」しているか（＝開口を塞ぐ向きの壁か）。
        /// ワールド境界の広がりを比較し、ソケット前方に薄く接線方向に広いものを正対とみなす。
        /// 接線方向に薄く前方に長いもの（＝通路の側壁）は false を返し、除去対象から外す。
        /// 境界が取れない場合や、ほぼ正方形で向きが判別できない場合は従来通り true（除去する）。
        /// </summary>
        static bool BlockerFacesOpening(GameObject blocker, Vector3 tangent, Vector3 forward)
        {
            if (blocker == null)
                return true;

            if (!TryGetBlockerWorldBounds(blocker, out Bounds bounds))
                return true;

            float alongForward = ExtentAlongAxis(bounds.extents, forward);
            float alongTangent = ExtentAlongAxis(bounds.extents, tangent);

            if (alongTangent <= 1e-4f)
                return true;

            return alongForward <= alongTangent * SideWallAspectThreshold;
        }

        /// <summary>子を含む全 Renderer を包むワールド境界。Renderer が無ければ false。</summary>
        static bool TryGetBlockerWorldBounds(GameObject blocker, out Bounds bounds)
        {
            bounds = default;
            if (blocker == null)
                return false;

            Renderer[] renderers = blocker.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                if (!any)
                {
                    bounds = renderer.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return any;
        }

        /// <summary>AABB の extents を任意の単位軸へ射影した半幅。</summary>
        static float ExtentAlongAxis(Vector3 extents, Vector3 axis) =>
            Mathf.Abs(extents.x * axis.x)
            + Mathf.Abs(extents.y * axis.y)
            + Mathf.Abs(extents.z * axis.z);

        static bool BlockerIntersectsOpeningSlab(
            GameObject blocker,
            Vector3 socketPos,
            Vector3 tangent,
            Vector3 forward,
            float halfWidth,
            float depth)
        {
            if (blocker == null)
                return false;

            Renderer[] renderers = blocker.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return IsPointInOpeningSlab(
                    blocker.transform.position,
                    socketPos,
                    tangent,
                    forward,
                    halfWidth,
                    depth);
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                Bounds bounds = renderer.bounds;
                if (BoundsIntersectsOpeningSlab(bounds, socketPos, tangent, forward, halfWidth, depth))
                    return true;
            }

            return false;
        }

        static bool BoundsIntersectsOpeningSlab(
            Bounds bounds,
            Vector3 socketPos,
            Vector3 tangent,
            Vector3 forward,
            float halfWidth,
            float depth)
        {
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;

            if (IsPointInOpeningSlab(center, socketPos, tangent, forward, halfWidth, depth))
                return true;

            for (int xi = -1; xi <= 1; xi += 2)
            {
                for (int yi = -1; yi <= 1; yi += 2)
                {
                    for (int zi = -1; zi <= 1; zi += 2)
                    {
                        Vector3 corner = center + Vector3.Scale(extents, new Vector3(xi, yi, zi));
                        if (IsPointInOpeningSlab(corner, socketPos, tangent, forward, halfWidth, depth))
                            return true;
                    }
                }
            }

            return false;
        }

        static bool IsPointInOpeningSlab(
            Vector3 point,
            Vector3 socketPos,
            Vector3 tangent,
            Vector3 forward,
            float halfWidth,
            float depth)
        {
            Vector3 delta = point - socketPos;
            float lateral = Vector3.Dot(delta, tangent);
            float axial = Vector3.Dot(delta, forward);
            if (Mathf.Abs(delta.y) > 4.5f)
                return false;

            return Mathf.Abs(lateral) <= halfWidth && Mathf.Abs(axial) <= depth;
        }

        void NoteConnectedSockets(DungeonSocket a, DungeonSocket b)
        {
            if (a == null || b == null || a == b)
                return;

            _connectedSocketA.Add(a);
            _connectedSocketB.Add(b);
        }

        /// <summary>
        /// GridMesh 配置後、別モジュールで向かい合う近接ソケットを接続済みとして追加する。
        /// </summary>
        void DiscoverGridConnectedSocketPairs()
        {
            if (generationMode != DungeonGenerationMode.GridMesh)
                return;

            var sockets = new List<DungeonSocket>();
            for (int i = 0; i < _placed.Count; i++)
            {
                DungeonModule mod = _placed[i];
                if (mod == null)
                    continue;
                List<DungeonSocket> list = mod.Sockets;
                for (int j = 0; j < list.Count; j++)
                {
                    if (list[j] != null)
                        sockets.Add(list[j]);
                }
            }

            float maxDist = Mathf.Max(0.75f, ResolveGridCellSize() * 0.35f);
            float maxDistSqr = maxDist * maxDist;

            for (int i = 0; i < sockets.Count; i++)
            {
                DungeonSocket a = sockets[i];
                DungeonModule modA = a.GetComponentInParent<DungeonModule>();
                Vector3 fa = FlattenForward(a.transform.forward);

                for (int j = i + 1; j < sockets.Count; j++)
                {
                    DungeonSocket b = sockets[j];
                    DungeonModule modB = b.GetComponentInParent<DungeonModule>();
                    if (modA == null || modB == null || modA == modB)
                        continue;

                    Vector3 fb = FlattenForward(b.transform.forward);
                    if (Vector3.Dot(fa, -fb) < 0.9f)
                        continue;

                    Vector3 ab = b.transform.position - a.transform.position;
                    ab.y = 0f;
                    if (ab.sqrMagnitude > maxDistSqr)
                        continue;
                    if (ab.sqrMagnitude > 1e-4f && Vector3.Dot(ab.normalized, fa) < 0.85f)
                        continue;
                    NoteConnectedSockets(a, b);
                }
            }
        }

        // ================================================================
        //  ヘルパー
        // ================================================================
        void Register(DungeonModule mod) => _placed.Add(mod);

        // 前方に空きがあるソケットを優先(接合の口を最優先)。重なる方向には成長させない。
        int PickGrowthSocket()
        {
            int junctionFree = -1, anyFree = -1;

            // _open は「先頭から取り、末尾へ足す」キュー。素直に先頭から走査すると幅優先になり、
            // 開始部屋の全ソケットが先に消費されて星型（開始部屋から枝が何本も出る形）になる。
            // linearGrowth では末尾＝直前に置いたモジュールのソケットから走査して深さ優先にし、
            // 部屋が一本道で繋がるようにする。
            if (linearGrowth)
            {
                for (int i = _open.Count - 1; i >= 0; i--)
                {
                    if (!SocketHasSpace(_open[i])) continue;
                    var m = _open[i].GetComponentInParent<DungeonModule>();
                    if (m != null && m.kind == ModuleKind.Junction) { junctionFree = i; break; }
                    if (anyFree < 0) anyFree = i;
                }
            }
            else
            {
                for (int i = 0; i < _open.Count; i++)
                {
                    if (!SocketHasSpace(_open[i])) continue; // 前方が塞がっているソケットは選ばない
                    var m = _open[i].GetComponentInParent<DungeonModule>();
                    if (m != null && m.kind == ModuleKind.Junction) { junctionFree = i; break; }
                    if (anyFree < 0) anyFree = i;
                }
            }

            if (junctionFree >= 0) return junctionFree;
            if (anyFree >= 0) return anyFree;
            return _rng.Next(_open.Count); // 全部塞がっている→ランダム(失敗してcapで塞がれる)
        }

        // ソケット前方に次のモジュールが入るスペースがあるか(既存と重ならないか)を事前判定
        bool SocketHasSpace(DungeonSocket s)
        {
            if (IsDescentSocket(s) || IsUpSocket(s))
                return true;

            if (growthProbeSize <= 0.1f) return true;
            Vector3 fwd = s.transform.forward;
            // 前方の少し手前から判定(接続面の接触を避ける)、側方は狭くして隣の壁を誤検出しない
            Vector3 center = s.transform.position + fwd * (growthProbeSize * 0.6f);
            float lat = growthProbeSize * 0.4f;                 // 側方は狭く
            float depth = growthProbeSize * 0.8f;               // 前方の奥行き
            Vector3 size = (Mathf.Abs(fwd.x) >= Mathf.Abs(fwd.z))
                ? new Vector3(depth, lat, lat)
                : new Vector3(lat, lat, depth);
            var probe = new Bounds(center, size);
            var ignore = s.GetComponentInParent<DungeonModule>();
            foreach (var p in _placed)
            {
                if (p == ignore) continue;
                if (p.WorldBounds().Intersects(probe)) return false;
            }

            for (int i = 0; i < _externalOverlapModules.Count; i++)
            {
                DungeonModule p = _externalOverlapModules[i];
                if (p == null || p == ignore)
                    continue;
                if (p.WorldBounds().Intersects(probe))
                    return false;
            }

            return true;
        }

        // 廊下・接合プレハブが無いときは部屋だけで成長する。
        bool RoomOnlyGrowthMode() =>
            corridorPrefabs.Count == 0 && junctionPrefabs.Count == 0;

        // 接続元の種別から次に置く種別を決める
        ModuleKind DecideKind(ModuleKind aKind)
        {
            if (RoomOnlyGrowthMode())
                return ModuleKind.Room;

            if (aKind == ModuleKind.Junction) return ModuleKind.Corridor;        // 接合の先は必ず直線I型
            if (aKind == ModuleKind.Corridor)                                    // 直線の先は接合or部屋
                return (_rng.NextDouble() < junctionChance) ? ModuleKind.Junction : ModuleKind.Room;
            // 部屋の出口は必ず廊下か接合を挟む(部屋同士を直結させない=数珠つなぎ防止)
            return (_rng.NextDouble() < corridorChance) ? ModuleKind.Corridor : ModuleKind.Junction;
        }

        // 満了/プレハブ無しなら未達の種別へフォールバック
        ModuleKind AdjustForCounts(ModuleKind want)
        {
            if (RoomOnlyGrowthMode())
            {
                if (!IsFull(ModuleKind.Room) && HasPrefab(ModuleKind.Room))
                    return ModuleKind.Room;
                return want;
            }

            if (!IsFull(want) && HasPrefab(want))
            {
                // 直線廊下が長く伸びすぎないよう、廊下過多時は接合を優先する。
                if (want == ModuleKind.Corridor
                    && !IsFull(ModuleKind.Junction)
                    && HasPrefab(ModuleKind.Junction)
                    && _corridorsBuilt >= _junctionsBuilt * 2 + 2)
                    return ModuleKind.Junction;

                return want;
            }

            // 部屋直結(数珠つなぎ)を避けるため、廊下→接合を先に試し、Roomは最後の手段にする
            if (!IsFull(ModuleKind.Corridor) && HasPrefab(ModuleKind.Corridor)) return ModuleKind.Corridor;
            if (!IsFull(ModuleKind.Junction) && HasPrefab(ModuleKind.Junction)) return ModuleKind.Junction;
            if (!IsFull(ModuleKind.Room) && HasPrefab(ModuleKind.Room)) return ModuleKind.Room;
            return want;
        }

        bool IsFull(ModuleKind k)
        {
            if (k == ModuleKind.Corridor) return _corridorsBuilt >= corridorCount;
            if (k == ModuleKind.Junction) return _junctionsBuilt >= junctionCount;
            return _roomsBuilt >= roomCount; // Room系
        }

        bool HasPrefab(ModuleKind k)
        {
            if (k == ModuleKind.Corridor) return corridorPrefabs.Count > 0;
            if (k == ModuleKind.Junction) return junctionPrefabs.Count > 0;
            return roomPrefabs.Count > 0;
        }

        List<GameObject> ListFor(ModuleKind k)
        {
            if (k == ModuleKind.Corridor) return corridorPrefabs;
            if (k == ModuleKind.Junction) return junctionPrefabs;

            // 部屋列が指定されていれば、いま建てる番号の部屋だけを候補にする。
            // 「何番目がどの部屋か」だけを固定し、どこに繋がるか＝レイアウトは
            // 従来どおり生成器のランダムに任せる。
            // roomPrefabs は空にしないこと（配置に失敗したときのフォールバック兼、
            // 事前チェック HasPrefab / AnyHasSocket がこちらを見ている）。
            if (_roomsBuilt < roomSequence.Count)
            {
                GameObject scripted = roomSequence[_roomsBuilt];
                if (scripted != null)
                {
                    _scriptedRoomBuffer.Clear();
                    _scriptedRoomBuffer.Add(scripted);
                    return _scriptedRoomBuffer;
                }
            }

            return roomPrefabs;
        }

        DungeonModule SpawnModule(GameObject prefab, ModuleKind kind)
        {
            // アセット/シーンオブジェクトのどちらでも複製できるよう Instantiate に統一
            var go = Instantiate(prefab);
            go.name = prefab.name;
            var m = go.GetComponent<DungeonModule>();
            if (m == null) m = go.AddComponent<DungeonModule>();
            m.kind = kind;
            return m;
        }

        int[] ShuffledIndices(int n)
        {
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (a[i], a[j]) = (a[j], a[i]);
            }
            return a;
        }

        static void DestroyAny(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
