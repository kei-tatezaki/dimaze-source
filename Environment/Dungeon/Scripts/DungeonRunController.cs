using System.Collections;
using System.Collections.Generic;
using DungeonGen;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// 生成 → NavMesh → 多層（上りゲート＝次層生成）→ 敵スポーン → HUD。
/// depth 0 が開始層。depth 増加で難易度が上がる（ワールド Y は全層共通）。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonRunController : MonoBehaviour
{
    const string SpawnRootName = "__DungeonRunSpawns";
    const string LayersRootName = "__DungeonLayersRoot";
    const string LayerRootPrefix = "LayerRoot_";
    const string LayerEnemiesPrefix = "LayerEnemies_";
    const string LayerLootPrefix = "LayerLoot_";

    sealed class DungeonLayerRecord
    {
        public int depth;
        public Transform layerRoot;
        public Transform dungeonRoot;
        public DungeonLayerProfile layerProfile;
        /// <summary>この層の入口（2 層目以降は上り接続の入口モジュール）。</summary>
        public DungeonModule entryStair;
        /// <summary>この層へ進むときに使った、下層の上りゲートモジュール。</summary>
        public DungeonModule parentDownStair;
        public readonly List<DungeonModule> modules = new();
        public Transform enemyRoot;
        public Transform lootRoot;
        public NavMeshData navMeshData;
        /// <summary>野外の層なら、その島（2026-10-26）。迷宮の層は null。</summary>
        public FieldIslandResult field;
    }

    [Header("生成")]
    [SerializeField] ModularDungeonGenerator generator;
    [SerializeField] DungeonLayerProfileSet layerProfileSet;
    [SerializeField] DungeonSystemSettings systemSettings;
    [SerializeField] bool generateOnRun = true;
    [SerializeField] bool runOnStart = true;

    [Header("ボス層 (bossFloorInterval 層ごと)")]
    [Tooltip("この間隔ごとの層でボス部屋prefabを差し替える。0で無効 (5=5,10,15層…)。")]
    [SerializeField, Min(0)] int bossFloorInterval = 5;
    [Tooltip("ボスを深度から抽選するカタログ。ボスを増やすときはここに Definition を足すだけでよい。"
        + " 未設定のときだけ下の bossFloorPrefab / bossPrefab（単一ボス）にフォールバックする。")]
    [SerializeField] BossEncounterCatalog bossEncounterCatalog;
    [Tooltip("(フォールバック) ボス層で生成器を通さず固定構築する層プレハブ。カタログ未設定時のみ使う。")]
    [SerializeField] GameObject bossFloorPrefab;
    [Tooltip("(フォールバック) ボス層に出現させるボスのプレハブ。カタログ未設定時のみ使う。")]
    [SerializeField] GameObject bossPrefab;
    [Tooltip("(旧・未使用) 生成器のボス部屋差し替え用。")]
    [SerializeField] GameObject bossFloorRoomPrefab;
    [Tooltip("固定ボス層では通常の雑魚スポーンを行わない。ボス戦だけに集中させたい場合は ON。")]
    [SerializeField] bool suppressNormalSpawnOnBossFloor = true;
    [Tooltip("層の生成と同時にボスを出す。OFF ならボス部屋への入室時 (DungeonBossRoomDirector) まで出さない。")]
    [SerializeField] bool spawnBossOnFloorBuild = false;

    [Header("TGSデモ")]
    [Tooltip("ON: 層を 1→3→5 (depth 0→2→4) に飛ばし、層3→層5では拠点を経由しない。"
        + " TGSブース用。製品版では必ず OFF。設計: Docs/TGS2026_DemoBuild_Design.md")]
    [SerializeField] bool tgsDemoMode = false;
    [Tooltip("TGSデモの固定敵編成表。割り当てると、その層は抽選をやめて表のとおりに湧く。")]
    [SerializeField] TgsFixedSpawnTable tgsFixedSpawnTable;
    [Tooltip("体験版の固定編成表。tgsDemoMode が OFF のときに使う。"
        + " 表に書いた層だけ固定編成になり、書いていない層は通常の抽選のまま。")]
    [SerializeField] TgsFixedSpawnTable demoFixedSpawnTable;

    [Header("デバッグ")]
    [Tooltip("開始 depth をいじれる唯一の場所。0以上でこの深度から開始 (実行前に変更可)。"
        + " -1 で通常＝セーブの進行状況に従う。depth4 = 5層目 = ボス層。"
        + " セーブには書き込まないので、-1 に戻せばその場で通常進行へ戻る。")]
    [SerializeField] int debugStartDepthOverride = -1;
    [Tooltip("ON: 上の開始深度を Play 開始後の『初回入場だけ』に適用する。以降はショップ経由で通常進行するので"
        + "「depth3(4層)から始めて depth4(5層=ボス層)へ上がる」テストができる。"
        + "OFF: 毎回の入場で強制（従来挙動。ボス層へ進めなくなるので注意）。")]
    [SerializeField] bool debugStartDepthOverrideFirstEntryOnly = true;
    [Tooltip("野外の層にする層の番号（1 始まり・カンマ区切り。例: \"2\" や \"2,4\"）。空なら全部迷宮。"
        + " ボス層は野外にならない。セーブには書き込まない。再生中は F4 で今の層を野外／迷宮に切り替えて作り直せる。"
        + " 設計: design/野外の層_草原と集落_設計.md")]
    [SerializeField] string debugFieldFloors = "";

    // Play セッション内で初回入場に消費済みか。Domain Reload 無効でも確実に戻すため明示リセットする。
    static bool debugStartDepthOverrideConsumed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetDebugStartDepthOverrideState() => debugStartDepthOverrideConsumed = false;

    [Header("NavMesh")]

    [Tooltip(
        "床メッシュ（名前に floor を含む）以外を NavMesh の NotWalkable にする。\n"
        + "ベイクは RenderMeshes なので、切らないと天井や壁の上面にも NavMesh が張られ、"
        + "敵のスポーン吸着が屋根の上を掴んでダンジョン外に湧く。")]
    [SerializeField] bool maskNonFloorFromNavMesh = true;

    [Tooltip(
        "床名でなくても歩けるままにしたいメッシュ名の部分一致キーワード（大文字小文字は無視）。\n"
        + "空なら「床メッシュだけが歩ける」厳密モード。階段など通行させたいものが"
        + "歩けなくなった場合にここへ名前の一部を追加する（例: Stairs）。")]
    [SerializeField] string[] navMeshWalkableNameKeywords = new string[0];

    [Tooltip(
        "床占有グリッドのセルサイズ(m)。ベイク済み NavMesh をこの粒度でラスタライズして"
        + "「実際に立てる床の形」を作り、敵スポーンの位置決めとミニマップの描画が共通で参照する。\n"
        + "小さいほどミニマップの形が正確になるが、生成時の処理時間とメモリが増える。")]
    [SerializeField, Range(0.2f, 1.5f)] float floorGridCellSize = 0.4f;

    [Header("プレイヤー")]
    [SerializeField] Transform player;
    [SerializeField] float playerSpawnYOffset = 0.08f;
    [SerializeField] bool deferPlayerTeleport = false;
    [Tooltip("プレイヤーがスポーン地点よりこの高さ以上下に落ちたら開始地点へ復帰する（壁貫通・奈落落下対策）。")]
    [SerializeField, Min(2f)] float fallRespawnDropDistance = 12f;

        [Header("多層")]
        [SerializeField] int seedStridePerDepth = 104729;
        [Header("生成（実行時）")]
        [Tooltip("降下時: 別 seed を試す最大回数（1 回あたり generator の retry も走る）。")]
        [SerializeField, Min(1)] int descendSeedMaxAttempts = 8;
        [Tooltip("起動時: 別 seed を試す最大回数。")]
        [SerializeField, Min(1)] int bootstrapSeedMaxAttempts = 12;
        [Tooltip("Play 中の generator 内部 retry 上限。Inspector の maxRetries より優先。")]
        [SerializeField, Min(1)] int runtimeGeneratorMaxRetries = 8;
        [Tooltip("降下生成がこの秒数を超えたら打ち切る。")]
        [SerializeField, Min(5f)] float descendGenerateTimeoutSeconds = 25f;

    [Header("敵スポーン（Layer Profile 未設定時のフォールバック）")]
    [SerializeField] EnemyBanjaVariantSet enemyVariantSet;
    [FormerlySerializedAs("testEnemyPrefab")]
    [SerializeField] GameObject enemyPrefab;
    [Tooltip("ON: 手置き DungeonEnemySpawnPoint があるモジュールはそこだけ使う（無い部屋は通常抽選）。")]
    [SerializeField] bool handPlacedEnemySpawnsOnly = true;
    [SerializeField, Range(0f, 1f)] float moduleSpawnChance = 0.7f;
    [SerializeField, Min(0)] int minEnemiesPerModule = 1;
    [SerializeField, Min(0)] int maxEnemiesPerModule = 1;

    [Header("上りゲート")]
    [Tooltip("TestScene と同じ GatePassageSetup prefab。ここを編集するとダンジョン演出も連動する。")]
    [SerializeField] GameObject gatePassageSetupPrefab;
    [Tooltip("（非推奨・未使用）旧 Plane ゲート prefab。")]
    [SerializeField] GameObject floorAscendGateVisualPrefab;

    [Header("固定 floor0（手置きプレハブ）")]
    [Tooltip("depth0 をこのプレハブで固定する。生成器を通さず LayerRoot_0 へ Instantiate。未割当なら通常生成にフォールバック。")]
    [SerializeField] GameObject fixedFloor0Prefab;
    [Tooltip("ON: depth0 を fixedFloor0Prefab で固定する（レイアウトのみ。案内フラグとは無関係）。")]
    [SerializeField] bool useFixedFloor0 = true;

    Transform layersRoot;
    Transform spawnRoot;
    Coroutine bootstrapRoutine;
    Coroutine descendRoutine;
    readonly Dictionary<int, DungeonLayerRecord> layers = new();
    readonly List<DungeonModule> allRunModules = new();
    readonly List<string> visitedLayerProfileIds = new();
    // このランで倒したボス。カタログの再抽選で重みを下げるのに使う。
    readonly List<string> defeatedBossIds = new();

    Vector3? pendingPlayerSpawnPos;
    float? pendingPlayerSpawnYaw;
    bool playerSpawnApplied;
    /// <summary>保留中のスポーンが手置き点由来か。true のとき NavMesh 吸着を通さない。</summary>
    bool pendingPlayerSpawnIsHandPlaced;
    /// <summary>lastSpawnPosition が手置き点由来か。落下復帰でも吸着させないために持つ。</summary>
    bool lastSpawnWasHandPlaced;
    Vector3? lastSpawnPosition;
    float lastSpawnYaw;
    int currentDepth;
    bool layerZeroReady;
    int layoutRevision;
    NavMeshDataInstance activeNavMeshInstance;
    bool activeNavMeshInstanceValid;
    /// <summary>activeNavMeshInstance が指している層。二重ロードの判定に使う。</summary>
    int activeNavMeshDepth = int.MinValue;

    /// <summary>
    /// NavMesh.AddNavMeshData() で載せた実体の追跡リスト。
    ///
    /// AddNavMeshData の実体は GameObject にもシーンにも属さないので、
    /// シーンをアンロードしてもコントローラを破棄しても勝手には降りない。
    /// 降ろし忘れると、全 depth が同一原点である以上
    /// 前のフロアの床がそのまま今のフロアに重なり、床占有グリッドと NavMesh 吸着が
    /// その床を「歩ける」と判断して敵が部屋の外へ湧く。
    /// 静的に持っておき、次に起動した個体が確実に掃除できるようにする。
    /// </summary>
    static readonly List<NavMeshDataInstance> addedNavMeshInstances = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetTrackedNavMeshInstances() => addedNavMeshInstances.Clear();

    DungeonLayerProfile ephemeralEnemyProfile;

    void Awake()
    {
        // 出撃演出など DungeonScene 外からもボス層を判定できるよう、間隔を共有ルールへ公開する。
        DungeonBossFloorRule.Interval = bossFloorInterval;

        // TGSデモの層プラン（0→2→4）を共有フラグへ公開する。ここが唯一の有効化点。
        TgsDemoMode.Enabled = tgsDemoMode;
        // 固定編成表: TGSモードならブース用の表、そうでなければ体験版用の表（層1だけ固定）。
        TgsFixedSpawnTable activeSpawnTable = tgsDemoMode ? tgsFixedSpawnTable : demoFixedSpawnTable;
        TgsFixedSpawnTable.Active = activeSpawnTable;
        TgsDemoMode.UseFixedSpawnTable = activeSpawnTable != null;
        // 体験版では見張りを鍵持ちに固定する（奪わないと鍵が取れない導線）。
        TgsDemoMode.PreferWatcherKeyholder = !tgsDemoMode && activeSpawnTable != null;
        // 野外の層（デバッグの入口。第 1 段階）
        FieldLayerRule.SetInspectorFloors(debugFieldFloors);
        // 撮影ラン（エディタのメニュー「DIMAZE/撮影」から。2026-10-31）: 5 層ボス・固定編成なし・見張りの鍵持ちなし
        DungeonGen.VideoShootRun.ApplyToRunController();
        if (tgsDemoMode)
            Debug.Log("[DungeonRunController] TGSデモモード ON: 層プラン 0→2→4、拠点は層1の直後だけ。", this);

        if (generator == null)
            generator = GetComponent<ModularDungeonGenerator>();
        if (systemSettings == null)
            systemSettings = this.GetComponentOrNull<DungeonSystemSettings>()
                ?? FindFirstObjectByType<DungeonSystemSettings>();
    }

    void OnDestroy()
    {
        // ダンジョンを離れたら（拠点・タイトル・死亡）層の目標は消す
        MainObjectives.EndFloor();
        DestroyFieldAssets();
        // シーンをアンロードしても AddNavMeshData で載せた NavMesh は降りない。
        // ここで降ろさないと次のフロアに前のフロアの床がそのまま残り、
        // 敵スポーンがその上を掴んで部屋の外に湧く。
        PurgeAllLoadedNavMesh();
        systemSettings?.ReleaseRuntimeClones();
        // 層の床グリッドはシーンを抜けても残っていた（次のランの同じ原点の層と取り違える・2026-11-13 見回り）
        DungeonFloorGridService.ClearAll();
        DungeonStartRoomSanctuary.Clear();
    }

    public bool DefersPlayerSpawn => deferPlayerTeleport;
    public bool HasPendingPlayerSpawn => pendingPlayerSpawnPos.HasValue && !playerSpawnApplied;
    public bool TryGetPendingPlayerSpawn(out Vector3 position, out float? yaw)
    {
        if (!HasPendingPlayerSpawn)
        {
            position = default;
            yaw = null;
            return false;
        }

        position = pendingPlayerSpawnPos.Value;
        yaw = pendingPlayerSpawnYaw;
        return true;
    }
    public int CurrentDepth => currentDepth;

    /// <summary>
    /// 層に入るたびに 1 増える通し番号。周回をまたいで単調増加し、同じ値は二度と出ない。
    ///
    /// depth の変化を見るだけでは、層に入った瞬間を確実には拾えない。
    /// コントローラが作り直されると currentDepth は生成が終わるまで 0 のままだし、
    /// 同じ depth に入り直す（死亡・やり直し）と depth は動かない。
    /// ディムグリフの修飾の掃除はこの番号で判定する。
    /// </summary>
    public static int LayerEntryEpoch => layerEntryEpoch;

    static int layerEntryEpoch;

    /// <summary>直前に入った層の深さ。修飾が「どの層のものか」の照合に使う。</summary>
    public static int LastEnteredDepth => lastEnteredDepth;

    static int lastEnteredDepth = int.MinValue;

    /// <summary>層への着地が確定した所で必ず呼ぶ。</summary>
    static void MarkLayerEntered(int depth)
    {
        lastEnteredDepth = depth;
        layerEntryEpoch++;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLayerEntryEpoch()
    {
        layerEntryEpoch = 0;
        lastEnteredDepth = int.MinValue;
    }
    public bool IsDungeonReady => layerZeroReady;
    public bool IsBootstrapPending => runOnStart && generateOnRun && !layerZeroReady;
    public int LayoutRevision => layoutRevision;

    /// <summary>現在層の脅威度（危険度ベーススポーンと同系）。未生成時は 0。</summary>
    public int CurrentFloorDangerLevel
    {
        get
        {
            if (!layers.TryGetValue(currentDepth, out DungeonLayerRecord layer) || layer.layerProfile == null)
                return 0;
            return layer.layerProfile.ResolveFloorDangerLevel(currentDepth);
        }
    }

    public static event System.Action LayoutChanged;

    /// <summary>ショップからダンジョンへ戻る直前に立て、既読み込みシーンの再生成を促す。</summary>
    public static bool PendingRegenerateOnEnter { get; set; }

    // 12 か所から毎フレーム呼ばれるので、FindObjectsByType を毎回しない（2026-10-17 軽量化）
    static readonly System.Collections.Generic.List<DungeonRunController> s_live = new System.Collections.Generic.List<DungeonRunController>();
    static float s_missUntil = -1f;

    void OnEnable()
    {
        if (!s_live.Contains(this))
            s_live.Add(this);
    }

    void OnDisable() => s_live.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLiveList()
    {
        s_live.Clear();
        s_missUntil = -1f;
    }

    public static DungeonRunController FindActive()
    {
        for (int i = 0; i < s_live.Count; i++)
        {
            if (s_live[i] != null && s_live[i].isActiveAndEnabled)
                return s_live[i];
        }

        // 一覧に無いとき（無効のまま置かれている等）だけ探す。見つからなければ 0.5 秒は探し直さない
        if (Time.unscaledTime < s_missUntil && Time.unscaledTime >= s_missUntil - 1f)
            return null;
        DungeonRunController[] controllers = FindObjectsByType<DungeonRunController>(FindObjectsSortMode.None);
        for (int i = 0; i < controllers.Length; i++)
        {
            if (controllers[i] != null && controllers[i].isActiveAndEnabled)
                return controllers[i];
        }

        if (controllers.Length > 0)
            return controllers[0];
        s_missUntil = Time.unscaledTime + 0.5f;
        return null;
    }

    public Transform GetLootRoot(int depth)
    {
        if (!layers.TryGetValue(depth, out DungeonLayerRecord layer))
            return null;

        EnsureLayerLootRoot(layer);
        return layer.lootRoot;
    }

    void Start()
    {
        if (!runOnStart || !Application.isPlaying)
            return;
        // 出撃で入ってきた（作り直しの印が立っている）: ここで作り直し方で 1 回だけ作り、印を下ろす。
        // 前は Start で 1 回作り始め、シーン移動の最後（TryRegeneratePendingDungeonScene）で止めて作り直していた ――
        // 出撃のたびに生成が 2 回・止めた方の後始末（生成中の幕を消す finally）が走らない（2026-11-13 見回り）
        if (PendingRegenerateOnEnter)
        {
            PendingRegenerateOnEnter = false;
            ResetForShopDepartAndRegenerate();
            return;
        }
        BootstrapDungeon();
    }

    void Update()
    {
        CheckFallRespawn();
        SyncThemeAmbience();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        HandleDebugLayerKeys();
#endif
    }

    // ───────────────────────────────────────────────
    //  デバッグ: 層の移動（エディタと開発ビルドだけ）
    //    F3 = 次の層へ（拠点を通さず、その場で作り直す）。F1 は UI の表示切り替え（GameplayUiHideToggle）
    //    F2 = 今の層を作り直す（部屋の型の抽選を見比べる用）
    // ───────────────────────────────────────────────

    /// <summary>次の生成で使う depth。ResolvePendingDepartDepth が一度だけ読む。-1 = 指定なし。</summary>
    static int debugJumpToDepth = -1;

    /// <summary>F2 を押した回数。マスターシードをずらして、作り直すたびに違う層にする。</summary>
    static int debugSeedSalt;

    /// <summary>F2/F3/F4 で作り直したとき、保留せずにすぐ着地させる（1 回だけ）。</summary>
    bool debugTeleportOnRegenerate;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetDebugJumpState()
    {
        debugJumpToDepth = -1;
        debugSeedSalt = 0;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// エディタの「再生して野外の層へ」用: この深さを野外にして、その場で作り直して降ろす（F4 と同じ流れ）。
    /// 生成中・移動中は false。
    /// </summary>
    public bool DebugEnterFieldLayer(int depth)
    {
        if (!layerZeroReady || bootstrapRoutine != null || descendRoutine != null)
            return false;
        FieldLayerRule.SetForced(depth);
        debugJumpToDepth = depth;
        debugTeleportOnRegenerate = true;
        LoadingTipContext.OverrideNextDepthOnce = depth;
        debugSeedSalt++;
        ResetForShopDepartAndRegenerate();
        return true;
    }

    /// <summary>今いる層が野外の層なら、その生成結果（エディタの道具用）。</summary>
    public FieldIslandResult DebugCurrentField =>
        layers.TryGetValue(currentDepth, out DungeonLayerRecord rec) && rec != null ? rec.field : null;

    void HandleDebugLayerKeys()
    {
        bool next = Input.GetKeyDown(KeyCode.F3);
        bool again = Input.GetKeyDown(KeyCode.F2);
        bool fieldToggle = Input.GetKeyDown(KeyCode.F4);
        if (!next && !again && !fieldToggle)
            return;

        if (!layerZeroReady || bootstrapRoutine != null || descendRoutine != null)
        {
            Debug.Log("[デバッグ層移動] 生成中・移動中なので無視しました。", this);
            return;
        }

        int target = next ? currentDepth + 1 : currentDepth;
        if (fieldToggle)
        {
            // F4: 今の層を野外／迷宮に切り替えて作り直す
            bool nowField = FieldLayerRule.ToggleForced(currentDepth);
            Debug.Log($"[デバッグ層移動] F4: depth {currentDepth} を{(nowField ? "野外の層" : "迷宮の層")}で作り直します。", this);
            again = true;
        }

        Debug.Log($"[デバッグ層移動] depth {currentDepth} → {target}（{(next ? "F3 次の層" : fieldToggle ? "F4 野外切り替え" : "F2 作り直し")}）", this);
        debugJumpToDepth = target;
        // 層を作り直すと足元の床が消えるので、出撃時と違ってシーンの読み込み完了を待たずにその場で着地させる
        debugTeleportOnRegenerate = true;
        LoadingTipContext.OverrideNextDepthOnce = target;
        if (again)
            debugSeedSalt++;
        ResetForShopDepartAndRegenerate();
    }
#endif

    /// <summary>
    /// 壁貫通や奈落落下でプレイヤーがスポーン地点より大きく下へ落ちたら、現在層の開始地点へ戻す。
    /// </summary>
    void CheckFallRespawn()
    {
        if (PlayerInputModeState.IsCinematicBlockActive)
            return;

        if (!layerZeroReady || !lastSpawnPosition.HasValue)
            return;

        Transform target = ResolvePlayer();
        if (target == null)
            return;

        // 野外の層は丘と谷があるので、台からの落差ではなく「島の下」まで落ちたかで見る
        float floorY = lastSpawnPosition.Value.y - fallRespawnDropDistance;
        if (layers.TryGetValue(currentDepth, out DungeonLayerRecord fallLayer) && fallLayer.field != null)
            floorY = fallLayer.field.fallKillY;
        if (target.position.y >= floorY)
            return;

        // lastSpawnPosition は前回の TeleportPlayer が確定させた立てる座標なので再吸着は不要。
        // 手置き点だった場合はここで吸着させると座標がズレて戻るため、当時の扱いを引き継ぐ。
        TeleportPlayer(lastSpawnPosition.Value, lastSpawnYaw, snapToNavMesh: !lastSpawnWasHandPlaced);
    }

    int ambienceSyncedDepth = int.MinValue;

    /// <summary>今いる層の種類（DungeonTheme.ambienceMode）に環境音を合わせる（2026-11-09 古い塔＝自然・亡者の墓＝暗い洞窟）。</summary>
    void SyncThemeAmbience()
    {
        if (!layerZeroReady || currentDepth == ambienceSyncedDepth)
            return;
        ambienceSyncedDepth = currentDepth;
        var theme = DungeonGen.DungeonTheme.ForDepth(currentDepth);
        if (theme != null && theme.ambienceMode >= 0)
            DungeonAmbienceController.SetMode((DungeonAmbienceController.AmbienceMode)theme.ambienceMode);
        // 環境光（フォグは DungeonGrasslandEnvironment が毎フレーム種類の値を使う）
        if (theme != null && theme.overrideLighting)
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = theme.ambientSky;
            RenderSettings.ambientEquatorColor = theme.ambientEquator;
            RenderSettings.ambientGroundColor = theme.ambientGround;
        }
    }

    [ContextMenu("Bootstrap Dungeon")]
    public void BootstrapDungeon()
    {
        // 生成を始める前に、前のフロア（別シーンの個体が残した分も含む）が
        // 載せたままにした NavMesh を必ず全部降ろす。
        PurgeAllLoadedNavMesh();

        if (bootstrapRoutine != null)
            StopCoroutine(bootstrapRoutine);
        bootstrapRoutine = StartCoroutine(CoBootstrapDungeon());
    }

    /// <summary>
    /// ショップ出撃時: 非アンロードのまま残った生成物を破棄し、新 seed で作り直す。
    /// </summary>
    public void ResetForShopDepartAndRegenerate()
    {
        DestroyGeneratedDungeonContent();
        if (generator != null)
        {
            generator.randomizeSeed = false;
            int runSeed = ResolveMasterSeedForProfilePick();
            generator.seed = runSeed != 0 ? runSeed : UnityEngine.Random.Range(1, int.MaxValue);
        }

        BootstrapDungeon();
    }

    public static void TryRegeneratePendingDungeonScene(Scene scene)
    {
        if (!PendingRegenerateOnEnter || !scene.IsValid() || !scene.isLoaded)
            return;

        PendingRegenerateOnEnter = false;
        foreach (DungeonRunController controller in FindControllersInScene(scene))
        {
            if (controller != null)
                controller.ResetForShopDepartAndRegenerate();
        }
    }

    void DestroyGeneratedDungeonContent()
    {
        if (bootstrapRoutine != null)
        {
            StopCoroutine(bootstrapRoutine);
            bootstrapRoutine = null;
        }

        if (descendRoutine != null)
        {
            StopCoroutine(descendRoutine);
            descendRoutine = null;
        }

        // Destroy() は遅延実行なので、破棄待ちの層ルートに付いた NavMeshSurface は
        // このフレームの間まだ自前の NavMesh を載せたままになる。
        // 同じフレームで次の生成が走ると前のフロアの床が重なるので、
        // GameObject を消す前にこちらから降ろし、実体も破棄しておく。
        PurgeAllLoadedNavMesh();
        DestroyLayerNavMeshData();
        DestroyFieldAssets();

        layers.Clear();
        DungeonFloorGridService.ClearAll();
        allRunModules.Clear();
        visitedLayerProfileIds.Clear();
        defeatedBossIds.Clear();
        currentDepth = 0;
        pendingPlayerSpawnPos = null;
        pendingPlayerSpawnYaw = null;
        pendingPlayerSpawnIsHandPlaced = false;
        playerSpawnApplied = false;
        lastSpawnPosition = null;
        lastSpawnWasHandPlaced = false;
        layerZeroReady = false;
        lastCoroutineSucceeded = false;

        if (layersRoot != null)
        {
            Destroy(layersRoot.gameObject);
            layersRoot = null;
        }
        else
        {
            Transform existing = transform.Find(LayersRootName);
            if (existing != null)
                Destroy(existing.gameObject);
        }

        layoutRevision++;
        NotifyLayoutChanged();
    }

    /// <summary>上りゲートからショップへ（次層はショップで選択）。</summary>
    public bool TryAscendFloor(DungeonModule gateModule, int fromDepth)
    {
        if (gateModule == null || descendRoutine != null)
            return false;

        if (!DungeonFloorClearService.CanOpenAscendGate(out string blockReason))
        {
            if (!string.IsNullOrEmpty(blockReason))
                GameLoopObjectiveController.FlashBlockReason(blockReason);
            return false;
        }

        // 拠点を通らずに次の層へ上がる経路（TGS デモ・撮影ラン）は無くした（2026-11-14 本人「拠点を通らずに次の層へ上がる時はなくしてくれ。いらない」）。
        // いつも拠点を通る。CoAscendFloor はもう呼ばれない。

        descendRoutine = StartCoroutine(CoAscendFloorToShop(gateModule, fromDepth));
        QuestSignals.Raise(QuestSignalTypes.FloorAscended, fromDepth);
        return true;
    }

    /// <summary>
    /// 生成済みの下位層へ戻る（再訪フェーズ用）。現状は上りゲートからは呼ばない。
    /// </summary>
    public bool TryAscendStair(DungeonModule stairModule, int targetDepth)
    {
        if (stairModule == null || targetDepth < 0)
            return false;

        if (targetDepth >= currentDepth)
            return false;

        if (!layers.TryGetValue(targetDepth, out DungeonLayerRecord targetLayer))
            return false;

        if (!layers.TryGetValue(currentDepth, out DungeonLayerRecord currentLayer))
            return false;

        if (!TryResolveAscendSpawnPosition(currentLayer, targetLayer, out Vector3 spawnPos))
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {currentDepth} → {targetDepth} の上りスポーン位置を解決できません。",
                stairModule);
            return false;
        }

        AdjustSpawnToTargetLayer(targetLayer, ref spawnPos);
        currentDepth = targetDepth;
        MarkLayerEntered(targetDepth);
        SetActiveLayerDepth(targetDepth);
        TeleportPlayer(spawnPos);
        NotifyLayoutChanged();
        return true;
    }

    void AdjustSpawnToTargetLayer(DungeonLayerRecord targetLayer, ref Vector3 spawnPos)
    {
        if (targetLayer?.layerRoot == null)
            return;

        spawnPos.y = targetLayer.layerRoot.position.y + playerSpawnYOffset;
    }

    static bool ModuleBelongsToLayer(DungeonModule module, DungeonLayerRecord layer)
    {
        return module != null && layer?.modules != null && layer.modules.Contains(module);
    }

    bool TryResolveAscendSpawnPosition(
        DungeonLayerRecord currentLayer,
        DungeonLayerRecord targetLayer,
        out Vector3 spawnPos)
    {
        spawnPos = default;
        if (generator == null || currentLayer == null || targetLayer == null)
            return false;

        DungeonModule parentLink = currentLayer.parentDownStair;
        if (ModuleBelongsToLayer(parentLink, targetLayer))
        {
            if (TryResolveModuleAscendSpawn(parentLink, out spawnPos))
                return true;
        }

        DungeonModule targetDownStair = ResolveDownStairModule(targetLayer);
        if (targetDownStair != null && targetDownStair != parentLink)
        {
            if (TryResolveModuleAscendSpawn(targetDownStair, out spawnPos))
                return true;
        }

        return TryResolveDepthSpawnPosition(targetLayer.depth, out spawnPos);
    }

    bool TryResolveModuleAscendSpawn(DungeonModule module, out Vector3 spawnPos)
    {
        spawnPos = default;
        if (module == null || generator == null)
            return false;

        if (generator.TryGetModuleFloorSpawnPosition(module, playerSpawnYOffset, out spawnPos))
            return true;

        return TryGetStairInteractSpawnPosition(module, out spawnPos);
    }

    static bool TryGetStairInteractSpawnPosition(DungeonModule stair, out Vector3 worldPosition)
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

        StairUpInteractable up = stair.GetComponentInChildren<StairUpInteractable>(true);
        if (up != null)
        {
            worldPosition = up.transform.position;
            return true;
        }

        return DungeonStairSpawnMarker.TryGetWorldSpawnPosition(stair, 0f, out worldPosition);
    }

    IEnumerator CoBootstrapDungeon()
    {
        if (generator == null)
        {
            Debug.LogError("[DungeonRunController] ModularDungeonGenerator が未設定です。", this);
            yield break;
        }

        if (layerZeroReady)
        {
            bootstrapRoutine = null;
            yield break;
        }

        pendingPlayerSpawnPos = null;
        pendingPlayerSpawnYaw = null;
        playerSpawnApplied = false;

        if (generateOnRun)
        {
            yield return CoBuildFirstLayer();
            if (!layerZeroReady)
            {
                bootstrapRoutine = null;
                yield break;
            }
        }
        else
        {
            bootstrapRoutine = null;
        }
    }

    IEnumerator CoBuildFirstLayer()
    {
        bool overlayShown = false;
        SceneLoadOverlay overlay = null;

        try
        {
            bool transitionOwnsOverlay = SceneLoadOverlay.Instance != null
                && SceneLoadOverlay.Instance.IsVisible;

            if (transitionOwnsOverlay)
            {
                overlay = SceneLoadOverlay.Instance;
                overlay.SetStatus(GameStrings.Get("dungeon.loading.generate"));
            }
            else
            {
                overlay = ShowGenerationOverlay("dungeon.loading.generate");
                overlayShown = overlay != null;
            }

            yield return null;

            int startDepth = ResolvePendingDepartDepth();

            if (startDepth == 0 && ShouldUseFixedFloor0())
            {
                // depth0 は生成器を通さず手置きプレハブで固定。
                if (!BuildFixedFloor0Layer())
                {
                    Debug.LogWarning(
                        "[DungeonRunController] 固定 floor0 の構築に失敗しました（fixedFloor0Prefab / DungeonModule を確認）。",
                        this);
                    yield break;
                }
            }
            else
            {
                int runSeed = ResolveMasterSeedForProfilePick();
                generator.randomizeSeed = false;
                generator.seed = runSeed != 0 ? runSeed : UnityEngine.Random.Range(1, int.MaxValue);
                if (systemSettings != null)
                    systemSettings.TryApplyGeneratorSeedOverride(generator);

                yield return CoGenerateStandaloneLayerWithSeedFallback(
                    startDepth,
                    bootstrapSeedMaxAttempts,
                    runtimeGeneratorMaxRetries);
                if (!lastCoroutineSucceeded)
                {
                    Debug.LogWarning($"[DungeonRunController] depth {startDepth} の生成に失敗しました。", this);
                    yield break;
                }
            }

            WireFloorGateInteractables(startDepth);
            PlaceWallCracksForLayer(startDepth);
            yield return null;

            if (!BakeNavMeshForLayer(startDepth))
            {
                Debug.LogWarning("[DungeonRunController] NavMesh Bake に失敗しました。", this);
                yield break;
            }

            if (layers.TryGetValue(startDepth, out DungeonLayerRecord layerStart) && layerStart.field != null)
            {
                PlaceFieldContent(layerStart);
            }
            else if (layerStart != null)
            {
                SpawnEnemiesForLayer(layerStart);
                PlaceFloorKeyForLayer(layerStart);
                PlaceStartWeaponForLayer(layerStart);
                DungeonFloorChestGuarantee.Apply(layerStart.depth, layerStart.modules, layerStart.entryStair);
                DungeonMaterialChestPlacement.Apply(layerStart.depth, layerStart.modules, layerStart.entryStair);
                // 魔法壁（通路にランダム・1 層は最初の通路に必ず）。NavMesh を焼いた後に置く ―― 焼く前に置くと壁が
                // 床の穴として焼き込まれ、割った後も敵が通れなくなる（壁は NavMeshObstacle で穴を開ける）。
                DungeonGen.DungeonMagicWallPlacer.PlaceForLayer(layerStart.depth, layerStart.modules, layerStart.layerRoot);
                // 層の性格の置き物（魔法仕掛けの層の罠）。NavMesh を焼いた後
                DungeonFloorThemePlacer.PlaceForLayer(layerStart.depth, layerStart.modules, layerStart.layerRoot, layerStart.entryStair);
                // 檻の間にする部屋を選ぶ（1 層目は最初のゴロツキの部屋、2 層目からは迂回できる部屋・2026-11-13）
                DungeonGen.FirstRoomLockWatcher.RegisterLayer(layerStart.depth, layerStart.modules, layerStart.entryStair);
            }

            // シーンに手置きした Dungeon_PlayerSpawn（PlayerSpawnPoint）があれば開始 depth に関わらず最優先。
            // LayerRoot_* は全 depth 同一原点なので、どの層でもこの座標がそのまま通用する。
            // 従来は depth0 のときだけ見ていたため、debugStartDepthOverride 等で別 depth から
            // 始めると手置き点が無視され、Start モジュールのピボット（床の中心とはズレている）に出ていた。
            // 野外の層は手置き点を使わない（手置き点は迷宮の 1 層の起床演出の座標）。降り立つ台の上から始める
            bool startIsField = layers.TryGetValue(startDepth, out DungeonLayerRecord startRecord) && startRecord.field != null;
            Vector3 spawnPos = default;
            float? spawnYaw = null;
            bool usedHandPlacedSpawn = !startIsField
                && TryResolveHandPlacedStartSpawn(out spawnPos, out spawnYaw);
            if (startIsField)
            {
                spawnPos = startRecord.field.playerSpawn;
                spawnYaw = startRecord.field.playerYaw;
            }

            if (!startIsField && !usedHandPlacedSpawn && !TryResolveDepthSpawnPosition(startDepth, out spawnPos))
            {
                // depth0 手置きスポーンへフォールバック
                if (startDepth != 0 || !TryResolveLayerZeroSpawn(out spawnPos))
                {
                    Debug.LogWarning("[DungeonRunController] スポーン位置を解決できません。", this);
                    yield break;
                }
            }

            if (usedHandPlacedSpawn)
            {
                Debug.Log(
                    $"[DungeonRunController] 手置きスポーン点を使用します depth={startDepth} pos={spawnPos}",
                    this);
            }

            currentDepth = startDepth;
            MarkLayerEntered(startDepth);

        // TGSデモ: 層1へ入るたびに所持金を揃える。ブースは客が入れ替わるので
        // 前の人の残高が残らないよう、加算ではなく毎回きっちり同額にする。
        if (TgsDemoMode.Enabled && startDepth == 0)
            TgsDemoMode.GrantStartingGold();
            SetActiveLayerDepth(startDepth);
            layerZeroReady = true;
            NotifyLayoutChanged();

            bool teleportNow = debugTeleportOnRegenerate;
            debugTeleportOnRegenerate = false;
            if (deferPlayerTeleport && !teleportNow)
            {
                pendingPlayerSpawnPos = spawnPos;
                pendingPlayerSpawnYaw = spawnYaw;
                pendingPlayerSpawnIsHandPlaced = usedHandPlacedSpawn;
                playerSpawnApplied = false;
                bootstrapRoutine = null;
                yield break;
            }

            // 手置き点は作者が決めた座標をそのまま使う（起床演出のカメラ構図が座標に依存するため）。
            TeleportPlayer(spawnPos, spawnYaw, snapToNavMesh: !usedHandPlacedSpawn);
            playerSpawnApplied = true;
            bootstrapRoutine = null;
        }
        finally
        {
            HideGenerationOverlay(overlay, overlayShown);
        }
    }

    bool lastCoroutineSucceeded;

    int ResolvePendingDepartDepth()
    {
        // デバッグの層移動（F3/F2）。一度だけ使って消す。セーブには書き込まない。
        if (debugJumpToDepth >= 0)
        {
            int jump = debugJumpToDepth;
            debugJumpToDepth = -1;
            return jump;
        }

        GameSessionState session = GameSessionState.Instance;
        bool hasSlot = session != null && session.HasActiveSlot;

        // 開始 depth をいじれる窓口はここ一本だけ。
        // 以前はセーブへ ForceDepartDepth で焼き込んでいたため、この値を -1 に戻しても
        // セーブが覚えていて元の層から始まってしまっていた。読み取り専用の上書きにしてある。
        if (debugStartDepthOverride >= 0
            && (!debugStartDepthOverrideFirstEntryOnly || !debugStartDepthOverrideConsumed))
        {
            debugStartDepthOverrideConsumed = true;

            Debug.Log(
                $"[DungeonRunController] debugStartDepthOverride={debugStartDepthOverride} を適用"
                + (debugStartDepthOverrideFirstEntryOnly ? "（初回入場のみ。以降は通常進行）" : "（毎回強制）")
                + " ※セーブには書き込まない",
                this);
            return debugStartDepthOverride;
        }

        // 通常時はセーブの進行状況がそのまま開始 depth。
        // 進めるのは RecordFloorCleared / ショップの階層選択だけ。
        int depth = 0;
        if (hasSlot)
            depth = DungeonRunSaveBridge.GetPendingDepartDepth(session.ActiveSave.run);

        // TGSデモ: 拠点から出るときの行き先も 0/2/4 に丸める（depth1・depth3 を作らない）。
        if (TgsDemoMode.Enabled)
        {
            int snapped = TgsDemoMode.SnapDepth(depth);
            if (snapped != depth)
                Debug.Log($"[DungeonRunController] TGSデモ: 出撃 depth {depth} -> {snapped} に丸めました。", this);
            depth = snapped;
        }

        return depth;
    }

    IEnumerator CoGenerateStandaloneLayerWithSeedFallback(int depth, int maxSeedAttempts, int generatorRetryLimit)
    {
        lastCoroutineSucceeded = false;
        if (generator == null)
            yield break;

        int originalSeed = generator.seed;
        bool wasRandom = generator.randomizeSeed;
        maxSeedAttempts = Mathf.Max(1, maxSeedAttempts);

        for (int attempt = 0; attempt < maxSeedAttempts; attempt++)
        {
            generator.randomizeSeed = false;
            generator.seed = originalSeed + attempt * 7919 + depth * 104729;
            // ショップ経由の各層はスタンドアロン生成（Start 部屋起点）。
            if (TryGenerateLayer(depth, anchorStair: null, parentDownStair: null, seedOffset: 0, generatorRetryLimit))
            {
                if (attempt > 0)
                {
                    Debug.LogWarning(
                        $"[DungeonRunController] depth {depth} 生成失敗。"
                        + $" seed={generator.seed} にフォールバックしました。",
                        this);
                }

                DungeonRunSaveBridge.UpdateRunMasterSeed(generator.seed);
                lastCoroutineSucceeded = true;
                yield break;
            }

            yield return null;
        }

        generator.randomizeSeed = true;
        if (TryGenerateLayer(depth, anchorStair: null, parentDownStair: null, seedOffset: 0, generatorRetryLimit))
        {
            generator.randomizeSeed = wasRandom;
            DungeonRunSaveBridge.UpdateRunMasterSeed(generator.seed);
            lastCoroutineSucceeded = true;
            yield break;
        }

        generator.randomizeSeed = wasRandom;
        generator.seed = originalSeed;
    }

    IEnumerator CoGenerateFirstLayerWithSeedFallback(int maxSeedAttempts, int generatorRetryLimit) =>
        CoGenerateStandaloneLayerWithSeedFallback(0, maxSeedAttempts, generatorRetryLimit);

    IEnumerator CoTryGenerateFromStairWithSeedFallback(
        int depth,
        DungeonModule anchorStair,
        DungeonModule parentDownStair,
        int maxSeedAttempts,
        int generatorRetryLimit)
    {
        lastCoroutineSucceeded = false;
        if (generator == null || anchorStair == null)
            yield break;

        Transform layerRoot = EnsureLayerRoot(depth);
        bool hideUntilDescend = !layerRoot.gameObject.activeSelf;
        layerRoot.gameObject.SetActive(true);

        int baseOffset = depth * seedStridePerDepth;
        maxSeedAttempts = Mathf.Max(1, maxSeedAttempts);
        float deadline = Time.unscaledTime + descendGenerateTimeoutSeconds;

        for (int attempt = 0; attempt < maxSeedAttempts && Time.unscaledTime < deadline; attempt++)
        {
            if (TryGenerateLayer(depth, anchorStair, parentDownStair, baseOffset + attempt * 7919, generatorRetryLimit))
            {
                if (attempt > 0)
                {
                    Debug.LogWarning(
                        $"[DungeonRunController] depth {depth} の生成 seed をフォールバックしました（attempt={attempt}）。",
                        this);
                }

                if (hideUntilDescend)
                    layerRoot.gameObject.SetActive(false);

                lastCoroutineSucceeded = true;
                yield break;
            }

            yield return null;
        }

        CleanupFailedLayerRoot(depth);
        if (hideUntilDescend)
            layerRoot.gameObject.SetActive(false);

        Debug.LogWarning(
            $"[DungeonRunController] depth {depth} の生成がタイムアウトまたは試行上限に達しました。"
            + $" attempts={maxSeedAttempts}",
            this);
    }

    void CleanupFailedLayerRoot(int depth)
    {
        if (layers.ContainsKey(depth))
            layers.Remove(depth);

        DungeonFloorGridService.Clear(depth);

        Transform root = EnsureLayersRoot();
        Transform layerRoot = root.Find(LayerRootPrefix + depth);
        if (layerRoot != null)
            Destroy(layerRoot.gameObject);
    }

    static SceneLoadOverlay ShowGenerationOverlay(string statusKey)
    {
        SceneLoadOverlay overlay = SceneLoadOverlay.EnsureExists(null);
        overlay?.Show(GameStrings.Get(statusKey));
        return overlay;
    }

    static void HideGenerationOverlay(SceneLoadOverlay overlay, bool wasShown)
    {
        if (wasShown && overlay != null)
            overlay.Hide();
    }

    bool TryApplyLayerProfile(int depth, out DungeonLayerProfile profile)
    {
        profile = null;
        if (generator == null)
            return false;

        if (systemSettings != null && systemSettings.TryGetFixedLayerProfile(out DungeonLayerProfile fixedProfile))
        {
            profile = systemSettings.PrepareProfileForRun(fixedProfile);
            if (profile.layerKind == DungeonLayerKind.Field)
            {
                Debug.LogWarning(
                    $"[DungeonRunController] depth {depth}: Field 層は未実装です（profile={profile.displayName}）。",
                    this);
                return false;
            }

            ApplyProfileForDepth(depth, profile);
            LogAppliedProfile(depth, profile);
            return true;
        }

        DungeonLayerProfileSet profileSet = layerProfileSet;
        if (systemSettings != null && systemSettings.TryGetLayerProfileSetOverride(out DungeonLayerProfileSet setOverride))
            profileSet = setOverride;

        if (profileSet == null)
            return true;

        int masterSeed = ResolveMasterSeedForProfilePick();
        profile = profileSet.PickForDepth(depth, masterSeed, visitedLayerProfileIds);
        if (profile == null)
            return true;

        if (systemSettings != null)
            profile = systemSettings.PrepareProfileForRun(profile);

        if (!string.IsNullOrEmpty(profile.profileId)
            && !visitedLayerProfileIds.Contains(profile.profileId))
            visitedLayerProfileIds.Add(profile.profileId);

        if (profile.layerKind == DungeonLayerKind.Field)
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {depth}: Field 層は未実装です（profile={profile.displayName}）。",
                this);
            return false;
        }

        ApplyProfileForDepth(depth, profile);
        LogAppliedProfile(depth, profile);
        return true;
    }

    public bool IsBossFloor(int depth)
    {
        // 判定本体は DungeonBossFloorRule 側。演出など DungeonScene 外からも同じ基準で参照できるようにする。
        DungeonBossFloorRule.Interval = bossFloorInterval;
        DungeonGen.VideoShootRun.ApplyBossRule();
        return DungeonBossFloorRule.IsBossDepth(depth);
    }

    // ボス層では層プロファイルの bossRoomPrefab を差し替えて生成器に渡す（既存挙動は非ボス層で不変）。
    void ApplyProfileForDepth(int depth, DungeonLayerProfile profile)
    {
        // ダンジョンの種類（2026-11-09）: その種類の層だけに出る見せ場の部屋を、部屋の候補に足す
        var theme = DungeonGen.DungeonTheme.ForDepth(depth);
        if (profile != null && theme != null && theme.extraRoomPrefabs.Count > 0 && !IsBossFloor(depth))
        {
            profile = Instantiate(profile);
            for (int w = 0; w < theme.extraRoomWeight; w++)
                foreach (var extra in theme.extraRoomPrefabs)
                    if (extra != null) profile.roomPrefabs.Add(extra);
        }
        if (profile != null && bossFloorRoomPrefab != null && IsBossFloor(depth))
        {
            var bossProfile = Instantiate(profile);
            bossProfile.bossRoomPrefab = bossFloorRoomPrefab;
            profile = bossProfile;
        }
        generator.ApplyProfile(profile);
    }

    void LogAppliedProfile(int depth, DungeonLayerProfile profile)
    {
        Debug.Log(
            $"[DungeonRunController] depth {depth}: layer profile '{profile.displayName}' ({profile.generationMode})"
            + $" threat={profile.ResolveFloorDangerLevel(depth)}"
            + $" eligible={profile.minAppearanceDepth}..{(profile.maxAppearanceDepth < 0 ? "∞" : profile.maxAppearanceDepth.ToString())}"
            + (systemSettings != null && systemSettings.HasActiveOverrides ? " [SceneOverride]" : string.Empty),
            this);
    }

    int ResolveMasterSeedForProfilePick()
    {
        int runSeed = DungeonRunSaveBridge.TryGetRunMasterSeed();
        // F2（作り直し）のたびに別の形・別の編成になるよう、デバッグ時だけずらす。
        if (runSeed != 0 && debugSeedSalt != 0)
            return unchecked(runSeed + debugSeedSalt * 7919);
        if (runSeed != 0)
            return runSeed;

        if (generator != null && generator.seed != 0)
            return generator.seed;

        return 1;
    }

    bool TryGenerateLayer(
        int depth,
        DungeonModule anchorStair,
        DungeonModule parentDownStair,
        int seedOffset,
        int generatorRetryLimit = 0)
    {
        // ボス層は生成器を通さず固定プレハブで構築（全生成経路をここで捕捉）。
        if (ShouldUseFixedBossFloor(depth))
        {
            Debug.Log($"[DungeonRunController] depth {depth} = ボス層 → 固定ボス床(BossFloor)を構築。", this);
            return BuildFixedBossFloorLayer(depth);
        }

        // 野外の層（2026-10-26）。作れなかったときは迷宮の層で作る（詰ませない）
        if (FieldLayerRule.IsFieldDepth(depth))
        {
            if (BuildFieldLayer(depth, seedOffset))
                return true;
            Debug.LogWarning($"[DungeonRunController] depth {depth}: 野外の層を作れなかったので、迷宮の層で作ります。", this);
        }

        if (!TryApplyLayerProfile(depth, out DungeonLayerProfile profile))
            return false;

        Transform layerRoot = EnsureLayerRoot(depth);
        // depth>0 でもアンカー無しなら Start 起点のスタンドアロン層として生成する。
        bool ok = depth == 0 || anchorStair == null
            ? generator.GenerateFirstLayer(layerRoot, layerRoot.position, seedOffset, generatorRetryLimit)
            : generator.GenerateFromStair(layerRoot, anchorStair, allRunModules, seedOffset, generatorRetryLimit);

        if (!ok)
            return false;

        RegisterLayer(
            depth,
            layerRoot,
            generator.OutputRoot,
            (depth == 0 || anchorStair == null)
                ? null
                : generator.LayerEntryStair != null ? generator.LayerEntryStair : anchorStair,
            parentDownStair,
            profile);

        return true;
    }

    bool TryResolveDepthSpawnPosition(int depth, out Vector3 spawnPos)
    {
        if (layers.TryGetValue(depth, out DungeonLayerRecord fieldLayer) && fieldLayer.field != null)
        {
            spawnPos = fieldLayer.field.playerSpawn;
            return true;
        }

        if (depth <= 0)
            return TryResolveLayerZeroSpawn(out spawnPos);

        if (!layers.TryGetValue(depth, out DungeonLayerRecord layer))
        {
            spawnPos = default;
            return false;
        }

        if (TryResolveLayerSpawnPosition(layer, out spawnPos))
            return true;

        Debug.LogWarning(
            $"[DungeonRunController] depth {depth} のスポーン位置を解決できません。"
            + " entryStair="
            + (layer.entryStair != null ? layer.entryStair.name : "null")
            + " modules=" + layer.modules.Count,
            this);
        spawnPos = default;
        return false;
    }

    bool TryResolveLayerSpawnPosition(DungeonLayerRecord layer, out Vector3 spawnPos)
    {
        spawnPos = default;
        if (layer == null || generator == null)
            return false;

        if (TryResolveModuleSpawnPosition(layer.entryStair, out spawnPos))
            return true;

        for (int i = 0; i < layer.modules.Count; i++)
        {
            DungeonModule module = layer.modules[i];
            if (module == null || module == layer.entryStair)
                continue;

            if (TryResolveModuleSpawnPosition(module, out spawnPos))
                return true;
        }

        if (layer.layerRoot != null)
        {
            spawnPos = layer.layerRoot.position + Vector3.up * playerSpawnYOffset;
            return true;
        }

        return false;
    }

    bool TryResolveModuleSpawnPosition(DungeonModule module, out Vector3 spawnPos)
    {
        spawnPos = default;
        if (module == null || generator == null)
            return false;

        if (generator.TryGetModuleFloorSpawnPosition(module, playerSpawnYOffset, out spawnPos))
            return true;

        if (TryGetStairInteractSpawnPosition(module, out spawnPos))
            return true;

        Bounds bounds = module.WorldBounds();
        if (bounds.size.sqrMagnitude < 0.01f)
            return false;

        spawnPos = new Vector3(bounds.center.x, bounds.max.y + playerSpawnYOffset, bounds.center.z);
        return true;
    }

    IEnumerator CoAscendFloorToShop(DungeonModule gateModule, int fromDepth)
    {
        bool transitionStarted = false;
        SceneLoadOverlay overlay = null;

        try
        {
            Transform player = null;
            GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
            if (playerGo != null)
                player = playerGo.transform;

            if (player != null)
            {
                if (gatePassageSetupPrefab != null)
                {
                    yield return GatePassageDemo.CoPlayAtDungeonGate(
                        player,
                        gateModule != null ? gateModule.transform : null,
                        gatePassageSetupPrefab,
                        leaveForSceneTravel: true);
                }
                else
                {
                    GatePassageDemo passage = GatePassageDemo.EnsureRunner(this);
                    if (passage != null)
                    {
                        Transform gateRoot = gateModule != null ? gateModule.transform : null;
                        yield return passage.CoPlayPassageAt(player, gateRoot, leaveForSceneTravel: true);
                    }
                }
            }

            overlay = SceneLoadOverlay.Instance ?? SceneLoadOverlay.EnsureExists(null);
            if (overlay != null && overlay.IsVisible)
                overlay.SetStatus(GameStrings.Get("dungeon.loading.ascend"));
            else
                overlay = ShowGenerationOverlay("dungeon.loading.ascend");

            yield return null;

            GameSessionState session = GameSessionState.Instance;
            SceneFlowCoordinator coord = SceneFlowCoordinator.ResolveActive();
            string blockReason = null;
            if (session == null || coord == null
                || !session.TryEnterShopFromFloorGate(fromDepth, GameSessionState.ShopSceneName, out blockReason))
            {
                if (!string.IsNullOrEmpty(blockReason))
                    GameLoopObjectiveController.FlashBlockReason(blockReason);
                Debug.LogWarning("[DungeonRunController] 上りゲートからのショップ遷移に失敗しました。", this);
                PlayerInputModeState.SetCinematicBlock(false);
                yield break;
            }

            ShopSceneArrivalController.PendingOpenFromTravel = true;
            transitionStarted = true;
            bool skipScreenFade = SceneLoadOverlay.Instance != null && SceneLoadOverlay.Instance.IsVisible;
            coord.RequestGoToScene(GameSessionState.ShopSceneName, useScreenFade: !skipScreenFade);
        }
        finally
        {
            if (!transitionStarted)
            {
                SceneLoadOverlay activeOverlay = overlay ?? SceneLoadOverlay.Instance;
                if (activeOverlay != null && activeOverlay.IsVisible)
                    activeOverlay.Hide();
            }

            descendRoutine = null;
        }
    }

    /// <summary>同一ラン内で次層をその場生成する旧経路（再訪フェーズ用に残す）。</summary>
    /// <summary>
    /// 同一ラン内で次層をその場生成する経路。TGSデモの層3→層5もここを通る。
    ///
    /// TGSデモでは画の順番を「シーン遷移と同じ形」に揃える。
    ///   暗転 → UIを伏せる → 暗幕の裏で生成・着地 → 舞台を組む → 明転して昇る → 暗転 → UIを戻して明転
    /// ロード表示は出さない。暗幕で塞いでいるので二重になるうえ、
    /// ScreenSpaceOverlay は演出カメラより手前に描かれて演出に被る。
    /// </summary>
    // 2026-11-14: 拠点を通らない上り（TGS デモ・撮影ラン）を無くしたので、どこからも呼ばれない。残しているのは戻せるように。
    IEnumerator CoAscendFloor(DungeonModule gateModule, int fromDepth)
    {
        int targetDepth = TgsDemoMode.Enabled
            ? TgsDemoMode.NextDepth(fromDepth)
            : fromDepth + 1;
        bool tgs = TgsDemoMode.Enabled;
        bool overlayShown = false;
        SceneLoadOverlay overlay = null;
        List<Canvas> hiddenUi = null;

        Debug.Log($"[TGS昇層] 開始 from={fromDepth} → target={targetDepth} tgs={tgs}", this);

        try
        {
            if (tgs)
            {
                // 1) まず画面を落とす。ここから先の作り込みは全部暗幕の裏でやる。
                PlayerInputModeState.SetCinematicBlock(true);
                SceneTransitionScreenFade fadeOut = SceneTransitionScreenFade.Resolve(this);
                if (fadeOut != null)
                    yield return fadeOut.CoFadeOut();

                // 2) HUD を伏せる。暗幕より手前には出ないが、演出中に残ると浮く。
                hiddenUi = TgsDemoMode.HideGameplayUi();
                Debug.Log($"[TGS昇層] 1/5 暗転・UI退避 完了（伏せた Canvas={hiddenUi.Count}）", this);
            }
            else
            {
                overlay = ShowGenerationOverlay("dungeon.loading.ascend");
                overlayShown = overlay != null;
                yield return null;
            }

            layers.TryGetValue(targetDepth, out DungeonLayerRecord layer);

            if (layer == null)
            {
                Debug.Log($"[TGS昇層] 2/5 depth {targetDepth} を生成します（bossFloor={IsBossFloor(targetDepth)}）", this);

                yield return CoTryGenerateFromStairWithSeedFallback(
                    targetDepth,
                    gateModule,
                    gateModule,
                    descendSeedMaxAttempts,
                    runtimeGeneratorMaxRetries);

                if (!lastCoroutineSucceeded)
                {
                    Debug.LogError($"[TGS昇層] 中断: depth {targetDepth} の生成に失敗しました（上りゲート）。", this);
                    yield break;
                }

                WireFloorGateInteractables(targetDepth);
                PlaceWallCracksForLayer(targetDepth);
                layers.TryGetValue(targetDepth, out layer);
                yield return null;

                if (!BakeNavMeshForLayer(targetDepth))
                {
                    CleanupFailedLayerRoot(targetDepth);
                    Debug.LogError("[TGS昇層] 中断: 上昇後の NavMesh Bake に失敗しました。", this);
                    yield break;
                }

                if (layer != null && layer.field != null)
                {
                    PlaceFieldContent(layer);
                }
                else if (layer != null)
                {
                    SpawnEnemiesForLayer(layer);
                    PlaceFloorKeyForLayer(layer);
                    PlaceStartWeaponForLayer(layer);
                    DungeonFloorChestGuarantee.Apply(layer.depth, layer.modules, layer.entryStair);
                    DungeonMaterialChestPlacement.Apply(layer.depth, layer.modules, layer.entryStair);
                    DungeonGen.DungeonMagicWallPlacer.PlaceForLayer(layer.depth, layer.modules, layer.layerRoot);
                    DungeonFloorThemePlacer.PlaceForLayer(layer.depth, layer.modules, layer.layerRoot, layer.entryStair);
                    DungeonGen.FirstRoomLockWatcher.RegisterLayer(layer.depth, layer.modules, layer.entryStair);
                }

                yield return null;
                Debug.Log("[TGS昇層] 3/5 生成・NavMesh・配置 完了", this);
            }

            if (!TryFinishAscendToDepth(targetDepth))
            {
                Debug.LogError($"[TGS昇層] 中断: depth {targetDepth} への着地に失敗しました。", this);
                yield break;
            }
            Debug.Log("[TGS昇層] 4/5 着地 完了（暗幕の裏）", this);

            if (tgs)
            {
                // 3) 舞台を組み終えてから暗幕を開けて見せる（fadeInFromBlackAtStart）。
                yield return ShopToDungeonLayerAscentTransition.CoPlay(
                    this,
                    targetDepth,
                    Mathf.Max(1, targetDepth - fromDepth),
                    waitForSceneSettle: false,
                    fadeInFromBlackAtStart: true);

                Debug.Log("[TGS昇層] 5/5 塔の上昇演出 完了", this);
            }
        }
        finally
        {
            HideGenerationOverlay(overlay, overlayShown);
            descendRoutine = null;

            // 演出は真っ暗で終わる（SetOpaqueImmediate）。中断した場合も含めてここで必ず戻す。
            // UI を戻してから明転する順番は崩さないこと。逆にすると HUD が後から出て見える。
            TgsDemoMode.RestoreGameplayUi(hiddenUi);
            if (tgs)
                PlayerInputModeState.SetCinematicBlock(false);

            SceneTransitionScreenFade fadeIn = SceneTransitionScreenFade.Resolve(this);
            if (fadeIn != null && fadeIn.IsOpaque)
                StartCoroutine(fadeIn.CoFadeInIfOpaque());
        }
    }

    bool TryFinishAscendToDepth(int targetDepth)
    {
        SetActiveLayerDepth(targetDepth);

        if (!TryResolveDepthSpawnPosition(targetDepth, out Vector3 spawnPos))
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {targetDepth} のスポーン位置を解決できません。",
                this);
            return false;
        }

        float? arriveYaw = layers.TryGetValue(targetDepth, out DungeonLayerRecord arriveLayer) && arriveLayer.field != null
            ? arriveLayer.field.playerYaw
            : (float?)null;
        TeleportPlayer(spawnPos, arriveYaw);
        currentDepth = targetDepth;
        MarkLayerEntered(targetDepth);
        PruneOldLayers(targetDepth);
        NotifyLayoutChanged();
        PersistFloorEntered(targetDepth);
        return true;
    }

    /// <summary>
    /// 上がった後、今の層と 1 つ前の層だけを残し、それより前の層を消す（2026-11-15）。
    ///
    /// 前は上った層を全部（見えないまま）持ち続けていた。1 層 3000〜5000 個の物で、
    /// 体験版の 3 層なら困らないが、無限の塔では上がるほど増え続ける（11-15 夜の点検で見つけた）。
    /// 下の層へ戻る道（上り階段 <see cref="TryAscendStair"/>）は今は使っていない（StairUpInteractable.IsAvailable が false）。
    /// 1 つ前の層は残す: 次の層はその層のゲートの部屋につないで作るので、作り直しや戻り口の計算で参照される。
    /// 戻す: <see cref="KeepAllLayers"/> = true。
    /// </summary>
    public static bool KeepAllLayers = false;

    void PruneOldLayers(int current)
    {
        if (KeepAllLayers)
            return;
        var drop = new List<int>();
        foreach (KeyValuePair<int, DungeonLayerRecord> kv in layers)
            if (kv.Key < current - 1)
                drop.Add(kv.Key);
        foreach (int d in drop)
        {
            if (!layers.TryGetValue(d, out DungeonLayerRecord rec))
                continue;
            layers.Remove(d);
            DungeonFloorGridService.Clear(d);
            if (activeNavMeshInstanceValid && activeNavMeshDepth == d)
                continue;   // 念のため: 今読み込んでいる NavMesh の層は消さない（起きないはず）
            if (rec != null && rec.navMeshData != null)
                Destroy(rec.navMeshData);
            if (rec != null && rec.layerRoot != null)
                Destroy(rec.layerRoot.gameObject);
            Debug.Log($"[DungeonRunController] depth {d} を片付けた（今 {current}・1 つ前まで残す）", this);
        }
    }

    /// <summary>層を上がりきった時点でセーブする。</summary>
    void PersistFloorEntered(int depth)
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        RunSaveData run = session.ActiveSave.run;
        if (run == null || run.phase != RunPhase.InDungeon)
            return;

        DungeonRunSaveBridge.RecordFloorEntered(run, depth);
        session.SaveCheckpoint("第 " + (depth + 1) + " 層に入った");
    }

    public bool TryGetActiveLayerModules(out IReadOnlyList<DungeonModule> modules)
    {
        modules = null;
        if (!layers.TryGetValue(currentDepth, out DungeonLayerRecord layer))
            return false;

        modules = layer.modules;
        return modules != null && modules.Count > 0;
    }

    public bool TryGetActiveLayerProfile(out DungeonLayerProfile profile)
    {
        profile = null;
        if (!layers.TryGetValue(currentDepth, out DungeonLayerRecord layer))
            return false;

        profile = layer.layerProfile;
        return profile != null;
    }

    void NotifyLayoutChanged()
    {
        layoutRevision++;
        LayoutChanged?.Invoke();
    }

    void RegisterLayer(
        int depth,
        Transform layerRoot,
        Transform dungeonRoot,
        DungeonModule entryStair,
        DungeonModule parentDownStair = null,
        DungeonLayerProfile layerProfile = null)
    {
        var record = new DungeonLayerRecord
        {
            depth = depth,
            layerRoot = layerRoot,
            dungeonRoot = dungeonRoot,
            layerProfile = layerProfile,
            entryStair = entryStair,
            parentDownStair = parentDownStair,
        };

        IReadOnlyList<DungeonModule> placed = generator.PlacedModules;
        for (int i = 0; i < placed.Count; i++)
        {
            DungeonModule module = placed[i];
            if (module == null)
                continue;

            if (!record.modules.Contains(module))
                record.modules.Add(module);
            if (!allRunModules.Contains(module))
                allRunModules.Add(module);
        }

        if (entryStair != null && !allRunModules.Contains(entryStair))
            allRunModules.Add(entryStair);

        layers[depth] = record;
        EnsureLayerContentRoots(record);
    }

    // ───────────────────────────────────────────────
    //  野外の層（2026-10-26 第 1 段階。設計: design/野外の層_草原と集落_設計.md）
    //    生成 → NavMesh → 歩けるかの検査までは FieldLayerBuilder が持つ（失敗したらシードを変えて作り直す）。
    //    ここは層の登録と、焼いた後の住人・主・鍵・目標の配置だけ。
    // ───────────────────────────────────────────────

    bool BuildFieldLayer(int depth, int seedOffset)
    {
        // 検査で NavMesh を一時的に載せるので、前の層の NavMesh は先に全部降ろす
        PurgeAllLoadedNavMesh();

        Transform layerRoot = EnsureLayerRoot(depth);
        bool wasActive = layerRoot.gameObject.activeSelf;
        layerRoot.gameObject.SetActive(true);

        int seed;
        unchecked
        {
            seed = (ResolveMasterSeedForProfilePick() * 31 + depth * seedStridePerDepth + seedOffset) & 0x7FFFFFFF;
        }

        if (seed == 0)
            seed = 1;
        if (FieldLayerRule.DebugSeedOverride != 0)
            seed = FieldLayerRule.DebugSeedOverride & 0x7FFFFFFF;

        FieldIslandResult result = FieldLayerBuilder.Build(layerRoot, depth, seed, out string log);
        if (result == null)
        {
            Debug.LogWarning(log, this);
            layerRoot.gameObject.SetActive(wasActive);
            return false;
        }

        Debug.Log(log, this);
        FieldLayerRule.LastBuiltSeed = result.seed;

        var record = new DungeonLayerRecord
        {
            depth = depth,
            layerRoot = layerRoot,
            dungeonRoot = result.root,
            layerProfile = null,
            entryStair = null,
            parentDownStair = null,
            field = result,
            navMeshData = result.navMeshData,
        };

        foreach (DungeonModule module in new[] { result.terrainModule, result.padModule, result.gateModule })
        {
            if (module == null)
                continue;
            record.modules.Add(module);
            if (!allRunModules.Contains(module))
                allRunModules.Add(module);
        }

        layers[depth] = record;
        EnsureLayerContentRoots(record);
        return true;
    }

    /// <summary>野外の層: 住人・主（鍵持ち）・施錠・層の目標・ゲートの演出。NavMesh を載せた後に呼ぶ。</summary>
    void PlaceFieldContent(DungeonLayerRecord layer)
    {
        FieldLayerDirector.NavMeshReplacer = ReplaceLayerNavMesh;
        FieldIslandResult field = layer.field;
        EnsureLayerEnemyRoot(layer);
        DungeonFloorThemePlacer.RememberEnemyRoot(layer.enemyRoot);
        DungeonStartRoomSanctuary.RegisterFromModules(layer.modules, null);

        FieldIslandSettings settings = FieldIslandSettings.Load();
        FieldSettlementDefinition settlement = settings != null ? FieldLayerBuilder.PickSettlement(settings, field.seed) : null;
        GameObject chief = FieldLayerPopulator.Populate(field, settlement, layer.depth, layer.enemyRoot, field.seed);

        FieldLayerDirector director = field.root.GetComponent<FieldLayerDirector>();
        if (director == null)
            director = field.root.gameObject.AddComponent<FieldLayerDirector>();
        director.Initialize(field, settings, settlement, chief);
        // 迷宮と同じく、出口（ゲート部屋）の開口に鍵付きの扉を立てる。部屋は鍵を取るまで地中なので、
        // 生えてきた時点で扉は「鍵あり」の光り方になり、近づくと鍵が飛んで開く
        if (FloorKeyState.IsLayerLocked && field.gateModule != null)
        {
            int doors = DungeonFloorKeyPlacer.PlaceDoorsOnExit(
                field.gateModule,
                generator != null ? generator.sealWallSize : new Vector2(4f, 3f),
                generator != null ? generator.sealWallThickness : 0.3f);
            Debug.Log($"[FieldLayer] depth {layer.depth}: ゲート部屋に鍵付きの扉 {doors} 枚");
        }

        if (!FloorKeyState.IsLayerLocked)
            director.OpenGate(true);

        // 迷宮の出口ナビ（床の矢印）は使わない。前の層の分を片付けるだけ
        DungeonExitGuide.SetupForLayer(layer.depth, null, null);
        MainObjectives.BeginForFloor(layer.depth);
    }

    /// <summary>野外の層が実行時に作ったメッシュ・材質を捨てる（GameObject と違い、シーンを抜けても消えない）。</summary>
    void DestroyFieldAssets()
    {
        foreach (KeyValuePair<int, DungeonLayerRecord> kv in layers)
        {
            FieldIslandResult field = kv.Value?.field;
            if (field == null)
                continue;
            foreach (Object asset in field.ownedAssets)
            {
                if (asset != null)
                    Destroy(asset);
            }

            field.ownedAssets.Clear();
        }
    }

    bool ShouldUseFixedFloor0() => useFixedFloor0 && fixedFloor0Prefab != null;

    // ボス層は生成器を通さず固定プレハブで構築する（1層目の固定と同じ扱い）。
    bool ShouldUseFixedBossFloor(int depth) => IsBossFloor(depth) && bossFloorPrefab != null;

    bool BuildFixedBossFloorLayer(int depth)
    {
        // カタログがあれば深度から抽選する。無ければ従来の単一プレハブへフォールバック。
        BossEncounterDefinition encounter = PickBossEncounterForDepth(depth);
        GameObject roomPrefab = ResolveBossRoomPrefab(encounter);
        GameObject bossToSpawn = encounter != null && encounter.bossPrefab != null
            ? encounter.bossPrefab
            : bossPrefab;

        if (roomPrefab == null)
            return false;

        Transform layerRoot = EnsureLayerRoot(depth);
        GameObject instance = Instantiate(roomPrefab, layerRoot);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.SetActive(true);

        RegisterHandPlacedLayer(depth, layerRoot, instance.transform);

        // ボス配置。Director が居れば生成を委譲し、入室時まで出さない。
        DungeonBossRoomDirector director = instance.GetComponentInChildren<DungeonBossRoomDirector>(true);
        if (director != null)
        {
            if (encounter != null)
                director.Initialize(encounter, layerRoot);
            else
                director.Initialize(bossToSpawn, layerRoot);

            string who = encounter != null ? encounter.displayName : "（カタログ未設定）";
            Debug.Log(
                $"[DungeonRunController] depth {depth}: ボス '{who}' の生成を {nameof(DungeonBossRoomDirector)} へ委譲します（入室時に出現）。",
                this);
        }
        else if (spawnBossOnFloorBuild && bossToSpawn != null)
        {
            // 旧挙動: 層生成と同時に "BossSpawn" マーカー（無ければ層原点）へ出す。
            Transform spawn = FindDeepChildByName(instance.transform, "BossSpawn");
            Vector3 pos = spawn != null ? spawn.position : instance.transform.position;
            Quaternion rot = spawn != null ? spawn.rotation : Quaternion.identity;
            Instantiate(bossToSpawn, pos, rot, layerRoot);
        }

        return layers.TryGetValue(depth, out DungeonLayerRecord layer) && layer.modules.Count > 0;
    }

    /// <summary>カタログから今回の深度のボスを決める。カタログ未設定なら null。</summary>
    BossEncounterDefinition PickBossEncounterForDepth(int depth)
    {
        if (bossEncounterCatalog == null)
            return null;

        // 層プロファイルの抽選と同じシードを使う。Continue で再生成しても同じボスが出る。
        int masterSeed = ResolveMasterSeedForProfilePick();
        return bossEncounterCatalog.PickForDepth(depth, masterSeed, defeatedBossIds);
    }

    GameObject ResolveBossRoomPrefab(BossEncounterDefinition encounter)
    {
        if (bossEncounterCatalog != null)
        {
            GameObject fromCatalog = bossEncounterCatalog.ResolveRoomPrefab(encounter);
            if (fromCatalog != null)
                return fromCatalog;
        }

        return bossFloorPrefab;
    }

    /// <summary>撃破済みのボスを記録し、同じランでの再抽選の重みを下げる。</summary>
    public void NotifyBossDefeatedForCatalog(string bossId)
    {
        if (string.IsNullOrEmpty(bossId) || defeatedBossIds.Contains(bossId))
            return;

        defeatedBossIds.Add(bossId);
    }

    /// <summary>
    /// depth0 を手置きプレハブ（fixedFloor0Prefab）で固定構築する。生成器は通さず、
    /// LayerRoot_0 配下に Instantiate して層レコードを登録するだけ。以降の
    /// WireFloorGateInteractables / BakeNavMeshForLayer / スポーン解決 / SetActiveLayerDepth
    /// は通常生成と同じ共通処理（CoBuildFirstLayer の後半）に乗る。
    /// </summary>
    bool BuildFixedFloor0Layer()
    {
        if (fixedFloor0Prefab == null)
            return false;

        Transform layerRoot = EnsureLayerRoot(0);
        GameObject instance = Instantiate(fixedFloor0Prefab, layerRoot);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.SetActive(true);

        RegisterHandPlacedLayer(0, layerRoot, instance.transform);

        if (!layers.TryGetValue(0, out DungeonLayerRecord layer) || layer.modules.Count == 0)
        {
            Debug.LogWarning(
                "[DungeonRunController] 固定 floor0 プレハブに DungeonModule が見つかりません。", this);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 手置き層を登録する。RegisterLayer は generator.PlacedModules 前提のため流用できない。
    /// 手置きでは Instantiate 済み root 配下の DungeonModule から modules を充填する。
    /// </summary>
    void RegisterHandPlacedLayer(int depth, Transform layerRoot, Transform contentRoot)
    {
        var record = new DungeonLayerRecord
        {
            depth = depth,
            layerRoot = layerRoot,
            dungeonRoot = contentRoot,
            layerProfile = null,
            entryStair = null,
            parentDownStair = null,
        };

        DungeonModule[] modules = contentRoot.GetComponentsInChildren<DungeonModule>(true);
        for (int i = 0; i < modules.Length; i++)
        {
            DungeonModule module = modules[i];
            if (module == null)
                continue;

            if (!record.modules.Contains(module))
                record.modules.Add(module);
            if (!allRunModules.Contains(module))
                allRunModules.Add(module);
        }

        layers[depth] = record;
        EnsureLayerContentRoots(record);
    }

    void EnsureLayerContentRoots(DungeonLayerRecord layer)
    {
        if (layer == null || layer.layerRoot == null)
            return;

        EnsureLayerEnemyRoot(layer);
        EnsureLayerLootRoot(layer);
    }

    void EnsureLayerEnemyRoot(DungeonLayerRecord layer)
    {
        if (layer.enemyRoot == null)
        {
            Transform existing = layer.layerRoot.Find(LayerEnemiesPrefix + layer.depth);
            if (existing != null)
                layer.enemyRoot = existing;
        }

        if (layer.enemyRoot == null)
        {
            EnsureSpawnRoot();
            Transform legacy = spawnRoot != null
                ? spawnRoot.Find(LayerEnemiesPrefix + layer.depth)
                : null;
            if (legacy != null)
                layer.enemyRoot = legacy;
        }

        if (layer.enemyRoot == null)
        {
            var rootGo = new GameObject(LayerEnemiesPrefix + layer.depth);
            layer.enemyRoot = rootGo.transform;
        }

        if (layer.enemyRoot.parent != layer.layerRoot)
            layer.enemyRoot.SetParent(layer.layerRoot, false);
    }

    void EnsureLayerLootRoot(DungeonLayerRecord layer)
    {
        if (layer.lootRoot == null)
        {
            Transform existing = layer.layerRoot.Find(LayerLootPrefix + layer.depth);
            if (existing != null)
                layer.lootRoot = existing;
        }

        if (layer.lootRoot == null)
        {
            var rootGo = new GameObject(LayerLootPrefix + layer.depth);
            layer.lootRoot = rootGo.transform;
        }

        if (layer.lootRoot.parent != layer.layerRoot)
            layer.lootRoot.SetParent(layer.layerRoot, false);
    }

    void SetActiveLayerDepth(int depth)
    {
        foreach (KeyValuePair<int, DungeonLayerRecord> kv in layers)
        {
            DungeonLayerRecord layer = kv.Value;
            bool active = layer.depth == depth;

            if (layer.layerRoot != null)
                layer.layerRoot.gameObject.SetActive(active);
        }

        ApplyActiveLayerNavMesh(depth);
    }

    static DungeonModule ResolveDownStairModule(DungeonLayerRecord layer)
    {
        if (layer == null)
            return null;

        for (int i = 0; i < layer.modules.Count; i++)
        {
            DungeonModule module = layer.modules[i];
            if (module == null || module.kind != ModuleKind.Stair)
                continue;

            if (layer.entryStair != null && module == layer.entryStair)
                continue;

            if (module.GetComponentInChildren<FloorAscendGateInteractable>(true) != null)
                return module;
        }

        return null;
    }

    void SpawnEnemiesForLayer(DungeonLayerRecord layer)
    {
        if (layer == null || layer.modules.Count == 0)
            return;

        // 層の性質（群れの層の HP 倍率など）を敵の生成より先に確定する。同じ depth なら Apply は何もしない
        DungeonGen.FloorTraits.Apply(layer.depth);

        // 聖域（開始部屋）と敵の親は、敵を出さずに戻る層でも先に今の層へ合わせる。
        // 前は手置きの層・ボスの層で更新されず、前の層の開始部屋の範囲が聖域のまま残っていた（2026-11-13 見回り）
        DungeonStartRoomSanctuary.RegisterFromModules(layer.modules, layer.entryStair);
        EnsureLayerEnemyRoot(layer);
        DungeonFloorThemePlacer.RememberEnemyRoot(layer.enemyRoot);

        // depth0 を手置きプレハブで固定している場合だけ、敵はプレハブに手で置く前提なので
        // 自動生成を打ち切る。
        // useFixedFloor0 を切って depth0 も生成器で作るようにしたときは、
        // ここで止めると 1 層目だけ敵が湧かなくなるので通す。
        if (ShouldUseFixedFloor0() && layer.depth <= 0)
        {
            Debug.Log(
                $"[DungeonRunController] depth {layer.depth} = 手置きチュートリアル層のため通常の敵スポーンをスキップします。",
                this);
            return;
        }

        // 固定ボス層は雑魚を出さずボス1体に集中させる。
        // 危険度スポーン / 層スポーン / 強制戦闘部屋のすべてをここで打ち切る。
        if (suppressNormalSpawnOnBossFloor && ShouldUseFixedBossFloor(layer.depth))
        {
            Debug.Log(
                $"[DungeonRunController] depth {layer.depth} = 固定ボス層のため通常の敵スポーンをスキップします。",
                this);
            return;
        }

        DungeonLayerProfile profile = ResolveEnemyProfile(layer);
        if (profile == null || !profile.HasEnemySpawn)
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {layer.depth}: 敵プールが未設定です。"
                + " Layer Profile の Enemy Variant Set または Enemy Prefab を割り当ててください。",
                this);
            return;
        }

        EnsureLayerEnemyRoot(layer);
        DungeonFloorThemePlacer.RememberEnemyRoot(layer.enemyRoot);

        // 静寂の層（2026-10-15）: 普通の敵は出さず、番人を 1 体だけ置く
        if (DungeonFloorTheme.SuppressNormalSpawn(layer.depth))
        {
            DungeonStartRoomSanctuary.RegisterFromModules(layer.modules, layer.entryStair);
            if (DungeonFloorThemePlacer.SpawnSilentWarden(layer.depth, layer.modules, layer.enemyRoot, layer.entryStair))
                return;
            Debug.LogWarning($"[DungeonRunController] depth {layer.depth}: 番人を置けなかったので、普通の敵を出す", this);
        }

        // 魔法仕掛けの層（2026-10-18）: 普通の敵は出さず、徘徊する敵だけ（祭壇の待ち伏せは別）
        if (DungeonFloorThemePlacer.RiggedUsesRoamers(layer.depth))
        {
            DungeonStartRoomSanctuary.RegisterFromModules(layer.modules, layer.entryStair);
            if (DungeonFloorThemePlacer.SpawnRiggedRoamers(layer.depth, layer.modules, layer.enemyRoot, layer.entryStair))
                return;
            Debug.LogWarning($"[DungeonRunController] depth {layer.depth}: 徘徊する敵を置けなかったので、普通の敵を出す", this);
        }

        DungeonDangerSpawnCatalog catalog = ResolveDangerSpawnCatalog(profile);
        DungeonStartRoomSanctuary.RegisterFromModules(layer.modules, layer.entryStair);
        if (profile.useDangerBasedSpawn && catalog != null)
        {
            DungeonRoomDangerSpawnController controller =
                layer.enemyRoot.GetComponent<DungeonRoomDangerSpawnController>();
            if (controller == null)
                controller = layer.enemyRoot.gameObject.AddComponent<DungeonRoomDangerSpawnController>();

            // マップ生成と同じシード系列から層ごとの敵シードを派生させる。
            // これで同じ階に入り直しても編成・種類・座標・レベルが再現される。
            int enemyLayerSeed = ResolveEnemyLayerSeed(layer.depth);

            controller.Initialize(
                layer.depth,
                layer.modules,
                profile,
                catalog,
                layer.enemyRoot,
                layer.entryStair,
                enemyLayerSeed);
        }
        else
        {
            DungeonEnemySpawnPlanner.SpawnForLayer(
                layer.depth,
                layer.modules,
                profile,
                layer.enemyRoot,
                layer.entryStair,
                moduleSpawnChance,
                minEnemiesPerModule,
                maxEnemiesPerModule,
                handPlacedSpawnsOnly: handPlacedEnemySpawnsOnly);
        }

        DungeonForcedCombatRoom.InitializeLayer(
            layer.depth,
            layer.modules,
            profile,
            layer.enemyRoot);

    }

    /// <summary>
    /// 鍵持ち 1 体と階段部屋の扉を置く。
    ///
    /// <see cref="SpawnEnemiesForLayer"/> の中には「手置き層」「固定ボス層」「敵プール未設定」で
    /// 打ち切る return が複数あり、そこに相乗りさせると鍵まで一緒に消える。
    /// 進行の可否そのものを決める処理なので、敵スポーンとは独立させて必ず通す。
    /// </summary>
    void PlaceFloorKeyForLayer(DungeonLayerRecord layer)
    {
        if (layer == null || layer.modules.Count == 0)
            return;

        // ボスの層（雑魚を出さない）は施錠しない。鍵持ちの雑魚を足して出口を閉めていた ―― ボスを倒しても出られない（2026-11-13 見回り）
        if (ShouldUseFixedBossFloor(layer.depth))
        {
            DungeonGen.FloorKeyState.ResetForLayer(layer.depth);   // 前の層の「施錠中」を持ち越さない（置く側がいつも最初に戻していた）
            // ここで帰ると、層の目標（ボスを倒せ）と今の層の番号（RunGoal）が前の層のままになっていた（2026-11-14 自動生成の点検）。
            // 層の番号が変わらないと、層の性質（霧など）も前の層のまま残る
            DungeonExitGuide.SetupForLayer(layer.depth, null, null);
            MainObjectives.BeginForFloor(layer.depth);
            return;
        }

        DungeonLayerProfile profile = ResolveEnemyProfile(layer);
        if (profile == null)
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {layer.depth}: Layer Profile が引けないので鍵を配置できません。",
                this);
            return;
        }

        EnsureLayerEnemyRoot(layer);

        // 扉のサイズは封鎖壁と同じ値を使い、部屋キットごとの開口寸法に合わせる。
        DungeonFloorKeyPlacer.Apply(
            layer.depth,
            layer.modules,
            profile,
            layer.enemyRoot,
            layer.entryStair,
            generator != null ? generator.sealWallSize : new Vector2(4f, 3f),
            generator != null ? generator.sealWallThickness : 0.3f);

        // 出口ナビ（床の矢印＋距離付きマーカー）。鍵の有無が決まった後で準備する。
        // 鍵が要る層は鍵を拾った瞬間から、要らない層はゲート部屋の手前の部屋に入ったときに出る。
        DungeonExitGuide.SetupForLayer(layer.depth, layer.modules, layer.entryStair);

        // メイン目標（鍵を手に入れろ → ゲートへ進め など）。鍵の有無が決まった後で始める。
        MainObjectives.BeginForFloor(layer.depth);
    }

    /// <summary>
    /// 1 層の開始部屋の出口手前に「最初の武器」を落としておく。
    ///
    /// 鍵の配置と同じく、敵スポーンとは独立させて必ず通す。
    /// ここを敵スポーンの中に相乗りさせると、手置き層・固定ボス層の早期 return に
    /// 巻き込まれて武器が置かれず、丸腰のまま 1 層を歩くことになる。
    /// 深度の判定は <see cref="DungeonGen.DungeonStartWeaponPlacer"/> 側が持つ。
    /// </summary>
    void PlaceStartWeaponForLayer(DungeonLayerRecord layer)
    {
        // 2026-10-12: 最初の武器は床に置かず、背中（控えの武器）に持たせるようにした
        // （StartWeaponReserveGrant／DungeonWakeUpSequence の抜刀）。床置きに戻すときはこの return を外す。
        return;
    }


    /// <summary>
    /// 敵配置用の層シード。マップ生成の seed とストライドを共有するので、
    /// 同じマスターシード・同じ depth なら必ず同じ編成になる。
    /// </summary>
    int ResolveEnemyLayerSeed(int depth)
    {
        // generator.seed は「いま生成した層」のシードで、生成側で既に depth 分ずらされている。
        // ここで seedStridePerDepth を再度足すと depth が二重に乗るので足さない。
        int baseSeed = generator != null ? generator.seed : 0;
        if (baseSeed == 0)
            baseSeed = DungeonRunSaveBridge.TryGetRunMasterSeed();
        if (baseSeed == 0)
            baseSeed = 1;

        unchecked
        {
            // depth で撹拌しておく（同じ seed のまま層だけ変わった場合の保険）。
            // System.Random に int.MinValue を渡さないよう正の値に丸める。
            return (baseSeed ^ (depth * 73856093)) & 0x7FFFFFFF;
        }
    }

    DungeonDangerSpawnCatalog ResolveDangerSpawnCatalog(DungeonLayerProfile profile)
    {
        if (profile?.dangerSpawnCatalog != null)
            return profile.dangerSpawnCatalog;

        return null;
    }

    DungeonLayerProfile ResolveEnemyProfile(DungeonLayerRecord layer)
    {
        if (layer?.layerProfile != null && layer.layerProfile.HasEnemySpawn)
            return layer.layerProfile;

        if (enemyVariantSet == null && enemyPrefab == null)
            return null;

        if (ephemeralEnemyProfile == null)
            ephemeralEnemyProfile = ScriptableObject.CreateInstance<DungeonLayerProfile>();

        ephemeralEnemyProfile.enemyVariantSet = enemyVariantSet;
        ephemeralEnemyProfile.enemyPrefab = enemyPrefab;
        ephemeralEnemyProfile.enemyPrefabs.Clear();
        return ephemeralEnemyProfile;
    }

    Transform EnsureLayersRoot()
    {
        if (layersRoot != null)
            return layersRoot;

        Transform existing = transform.Find(LayersRootName);
        if (existing != null)
        {
            layersRoot = existing;
            return layersRoot;
        }

        var go = new GameObject(LayersRootName);
        layersRoot = go.transform;
        layersRoot.SetParent(transform, false);
        return layersRoot;
    }

    Transform EnsureLayerRoot(int depth)
    {
        Transform root = EnsureLayersRoot();
        string name = LayerRootPrefix + depth;
        Transform existing = root.Find(name);
        if (existing != null)
            return existing;

        var go = new GameObject(name);
        Transform layerRoot = go.transform;
        layerRoot.SetParent(root, false);

        // 全 depth 同一 Y。層切替は SetActiveLayerDepth のみ（背景を動かさない）。
        layerRoot.localPosition = Vector3.zero;
        return layerRoot;
    }

    void WireFloorGateInteractables(int depth)
    {
        if (!layers.TryGetValue(depth, out DungeonLayerRecord layer))
            return;

        for (int i = 0; i < layer.modules.Count; i++)
        {
            DungeonModule module = layer.modules[i];
            if (module == null || module.kind != ModuleKind.Stair)
                continue;

            bool isEntry = layer.entryStair != null && module == layer.entryStair;
            WireFloorGateModuleInteractables(module, depth, isEntry);
        }
    }

    void WireFloorGateModuleInteractables(DungeonModule gateModule, int depth, bool isEntry)
    {
        // 再訪フェーズまで戻りゲートは無効化のみ（Initialize は位置解決用に残す）。
        foreach (StairUpInteractable up in gateModule.GetComponentsInChildren<StairUpInteractable>(true))
            up.Initialize(this, gateModule, depth - 1);

        if (isEntry)
            return;

        HideLegacyDungeonGateMeshes(gateModule.transform);

        foreach (FloorAscendGateInteractable ascend in gateModule.GetComponentsInChildren<FloorAscendGateInteractable>(true))
            ascend.Initialize(this, gateModule, depth);

        if (gateModule.GetComponentInChildren<FloorAscendGateInteractable>(true) == null)
        {
            EnsureRuntimeFloorAscendGate(gateModule, depth);
        }
    }

    static void HideLegacyDungeonGateMeshes(Transform moduleRoot)
    {
        if (moduleRoot == null)
            return;

        HideLegacyStairMeshes(moduleRoot);

        foreach (Transform child in moduleRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child == moduleRoot)
                continue;

            if (child.name.StartsWith("dungeonGate") || child.name == "GateVisual")
                child.gameObject.SetActive(false);
        }
    }

    static void HideLegacyStairMeshes(Transform moduleRoot)
    {
        if (moduleRoot == null)
            return;

        foreach (Transform child in moduleRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child == moduleRoot)
                continue;

            string name = child.name;
            if (name == "Step_A" || name == "Arch" || name.StartsWith("Step_"))
                child.gameObject.SetActive(false);
        }
    }

    static Transform ResolveAscendGateAnchor(DungeonModule gateModule)
    {
        if (gateModule == null)
            return null;

        FloorAscendGateInteractable ascend = gateModule.GetComponentInChildren<FloorAscendGateInteractable>(true);
        if (ascend != null)
            return ascend.transform;

        return null;
    }

    void EnsureRuntimeFloorAscendGate(DungeonModule gateModule, int depth)
    {
        if (gateModule == null)
            return;

        var go = new GameObject("FloorAscendGate_Runtime");
        go.transform.SetParent(gateModule.transform, false);

        Transform anchor = ResolveAscendGateAnchor(gateModule);
        if (anchor != null)
        {
            go.transform.position = anchor.position;
            go.transform.rotation = anchor.rotation;
        }
        else
        {
            Bounds b = gateModule.WorldBounds();
            go.transform.position = new Vector3(b.center.x, b.min.y + 0.05f, b.center.z);
        }

        var gate = go.AddComponent<FloorAscendGateInteractable>();
        gate.Initialize(this, gateModule, depth);
    }

    // 互換名
    void WireStairInteractables(int depth) => WireFloorGateInteractables(depth);

        // 2026-10-05: 壁の裂け目は、層の生成（SealOpenings / DoorFill で壁が消えたり増えたりする）が終わってから貼る。
        // 各モジュールの Start で貼ると、あとで消えた壁の位置に裂け目が空中に残っていた。
        void PlaceWallCracksForLayer(int depth)
        {
            if (!layers.TryGetValue(depth, out DungeonLayerRecord rec) || rec == null || rec.field != null)
                return;
            DungeonGen.DungeonWallCrackPlacer.PlaceForLayer(rec.modules);
            // 2026-11-12: アスレの部屋と戦闘の部屋を分ける。敵を出す前に選ぶ（アスレの部屋には敵を出さない）
            // 固定編成表の層（部屋の番号で敵を決めている）は 1 部屋だけ。
            // アスレの部屋は番号を数えないので、後ろの部屋の編成が 1 つずつ前へずれ、最後の部屋の編成が余る（層 1 は全部屋ほぼ同じ群れなので困らない）
            bool fixedTableLayer = TgsDemoMode.UseFixedSpawnTable && TgsFixedSpawnTable.Active != null && TgsFixedSpawnTable.Active.HasDepth(depth);
            int maxBefore = DungeonGen.DungeonAthleticRooms.MaxPerLayer;
            if (fixedTableLayer) DungeonGen.DungeonAthleticRooms.MaxPerLayer = Mathf.Min(maxBefore, 1);
            try { DungeonGen.DungeonAthleticRooms.ChooseForLayer(rec.modules, ResolveEnemyLayerSeed(depth)); }
            finally { DungeonGen.DungeonAthleticRooms.MaxPerLayer = maxBefore; }
            // 2026-11-09: 部屋の中の高低差（バルコニー・段・台）。NavMesh を焼く前に置くので敵も坂で上り下りできる
            DungeonGen.DungeonRoomTerrain.PlaceForLayer(rec.modules);
            DungeonGen.DungeonThemeDresser.PlaceForLayer(rec.modules, depth);   // ダンジョンの種類（2026-11-09）
        }

    /// <summary>
    /// このシーンに手置きした Dungeon_PlayerSpawn を返す。1 層目の入口スポーンに使う。
    /// セッションの lastSpawnId 等には依存せず、PlayerSpawnPoint（優先度最大）→ 名前一致の順で直接探す。
    /// </summary>
    bool TryResolveHandPlacedStartSpawn(out Vector3 spawnPos, out float? spawnYaw)
    {
        spawnPos = default;
        spawnYaw = null;

        Scene scene = gameObject.scene;
        if (!scene.IsValid() || !scene.isLoaded)
            return false;

        PlayerSpawnPoint best = null;
        int bestPriority = int.MinValue;
        Transform namedFallback = null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            foreach (PlayerSpawnPoint sp in root.GetComponentsInChildren<PlayerSpawnPoint>(true))
            {
                if (sp == null)
                    continue;

                // GameObject を非アクティブにすれば「使わない」を表明できるようにする。
                if (!sp.isActiveAndEnabled)
                    continue;

                if (sp.priority > bestPriority)
                {
                    bestPriority = sp.priority;
                    best = sp;
                }
            }

            if (namedFallback == null)
            {
                Transform named = FindDeepChildByName(root.transform, "Dungeon_PlayerSpawn");
                if (named != null && named.gameObject.activeInHierarchy)
                    namedFallback = named;
            }
        }

        Transform spawn = best != null ? best.transform : namedFallback;
        if (spawn == null)
            return false;

        spawnPos = spawn.position;
        spawnYaw = spawn.eulerAngles.y;
        return true;
    }

    static Transform FindDeepChildByName(Transform root, string exact)
    {
        if (root == null)
            return null;
        if (root.name == exact)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDeepChildByName(root.GetChild(i), exact);
            if (found != null)
                return found;
        }

        return null;
    }

    bool TryResolveLayerZeroSpawn(out Vector3 spawnPos)
    {
        spawnPos = default;
        if (generator == null)
            return false;

        if (generator.TryGetStartSpawnPosition(playerSpawnYOffset, out spawnPos))
            return true;

        if (layers.TryGetValue(0, out DungeonLayerRecord layer) && layer.dungeonRoot != null)
        {
            spawnPos = layer.dungeonRoot.position + Vector3.up * playerSpawnYOffset;
            return true;
        }

        return false;
    }

    public void NotifyContentSceneReady()
    {
        if (!pendingPlayerSpawnPos.HasValue || playerSpawnApplied)
            return;

        TeleportPlayer(
            pendingPlayerSpawnPos.Value,
            pendingPlayerSpawnYaw,
            snapToNavMesh: !pendingPlayerSpawnIsHandPlaced);
        playerSpawnApplied = true;
        pendingPlayerSpawnPos = null;
        pendingPlayerSpawnYaw = null;
        pendingPlayerSpawnIsHandPlaced = false;
    }

    public static void NotifyAllContentSceneReady(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        foreach (DungeonRunController controller in FindControllersInScene(scene))
            controller.NotifyContentSceneReady();
    }

    public static bool AnyDeferringPlayerSpawn(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return false;

        foreach (DungeonRunController controller in FindControllersInScene(scene))
        {
            if (controller != null && controller.HasPendingPlayerSpawn)
                return true;
        }

        return false;
    }

    /// <summary>ダンジョン生成（deferPlayerTeleport）完了まで待つ。フェードイン前に呼ぶ。</summary>
    public static IEnumerator CoWaitForBootstrapInScene(Scene scene, float timeoutSeconds = 45f)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            yield break;

        float elapsed = 0f;
        while (elapsed < timeoutSeconds)
        {
            bool waiting = false;
            foreach (DungeonRunController controller in FindControllersInScene(scene))
            {
                if (controller != null && controller.IsBootstrapPending)
                {
                    waiting = true;
                    break;
                }
            }

            if (!waiting)
                yield break;

            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        Debug.LogWarning(
            $"[DungeonRunController] {scene.name} のダンジョン生成がタイムアウトしました（{timeoutSeconds:F0}s）。");
    }

    static IEnumerable<DungeonRunController> FindControllersInScene(Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null)
                continue;

            DungeonRunController[] controllers = roots[i].GetComponentsInChildren<DungeonRunController>(true);
            for (int j = 0; j < controllers.Length; j++)
            {
                if (controllers[j] != null)
                    yield return controllers[j];
            }
        }
    }

    bool BakeNavMeshForLayer(int depth)
    {
        if (!layers.TryGetValue(depth, out DungeonLayerRecord layer) || layer.layerRoot == null)
            return false;

        if (layer.navMeshData != null)
        {
            // 焼き直しは要らなくても「今ロードされているのはこの層だけ」は保証して返す。
            LoadLayerNavMesh(depth, layer);
            return true;
        }

        // ここから先は「この層の NavMesh だけがロードされている」状態を作る。
        // BuildFloorGridForLayer が NavMesh.CalculateTriangulation() を読むので、
        // 前の層が 1 枚でも載っていると、その床が今の層の歩ける床として
        // 床占有グリッドに焼き込まれ、敵が部屋の外（前の層の床の上）に湧く。
        PurgeAllLoadedNavMesh();

        var previousActive = new Dictionary<int, bool>(layers.Count);
        foreach (KeyValuePair<int, DungeonLayerRecord> kv in layers)
        {
            if (kv.Value.layerRoot == null)
                continue;

            previousActive[kv.Key] = kv.Value.layerRoot.gameObject.activeSelf;
            kv.Value.layerRoot.gameObject.SetActive(kv.Key == depth);
        }

        NavMeshSurface surface = ResolveNavMeshSurfaceForLayer(layer);
        if (surface == null)
        {
            RestoreLayerActiveStates(previousActive);
            return false;
        }

        surface.useGeometry = NavMeshCollectGeometry.RenderMeshes;

        // 床マーカー（見た目には出さない薄板）は Prefab 側で Renderer を切ってあるが、
        // RenderMeshes ベイクは無効な MeshRenderer を収集しない。
        // 切ったままだと「歩ける床」が 1 枚も渡らず、下の Apply が壁・天井を
        // NotWalkable にした分だけが残って部屋の NavMesh 面積が 0 になる。
        // ベイクは同期なのでこのフレーム内で復元し、描画には出さない。
        List<MeshRenderer> reenabledFloors =
            DungeonNavMeshBakeMask.EnableFloorRenderersForBake(layer.modules);

        try
        {
            // ベイク前に床以外を NotWalkable へ落とす。
            // これをやらないと天井・壁の上面にも NavMesh が張られ、敵が屋根の上に湧く。
            // reenabledFloors（見えない床マーカー）を渡すのが重要。
            // 洞窟通路のように「岩の筒の中に薄い床板を置く」作りだと、
            // 筒を NotWalkable にした瞬間に床板ごと潰れて通路の NavMesh が消える。
            // マスク側はマーカーを知っていれば、その筒だけ焼き対象から外して逃がせる。
            if (maskNonFloorFromNavMesh)
                DungeonNavMeshBakeMask.Apply(layer.modules, navMeshWalkableNameKeywords, reenabledFloors);

            surface.BuildNavMesh();
            layer.navMeshData = surface.navMeshData;

            // 床占有グリッドはこのタイミングでしか作れない。
            // NavMesh.CalculateTriangulation() は「今ロードされている NavMesh」しか返さず、
            // ここは PurgeAllLoadedNavMesh() で前の層のロード済み NavMesh を落とし、
            // かつ他の層を非アクティブにしてこの層だけを焼いた直後なので、
            // 取れる三角形＝この層の歩ける床そのものになる。
            // RestoreLayerActiveStates で他層が戻ると混ざるので、必ずその前に作る。
            BuildFloorGridForLayer(layer);
        }
        finally
        {
            DungeonNavMeshBakeMask.RestoreRenderers(reenabledFloors);
        }

        RestoreLayerActiveStates(previousActive);

        // RestoreLayerActiveStates で他層のルートが再アクティブになると、
        // その NavMeshSurface.OnEnable() が前の層の NavMesh を勝手に載せ直す。
        // ロードの窓口を activeNavMeshInstance 一本に戻すため、
        // Surface が自分で持っている分はここで全部降ろす。
        RemoveAllLayerSurfaceNavMeshData();

        if (layer.navMeshData == null)
            return false;

        LoadLayerNavMesh(depth, layer);
        return true;
    }


    /// <summary>
    /// 層の「実際に立てる床」をセル単位で持つグリッドを作り、共有置き場へ登録する。
    /// 敵スポーンの位置検証とミニマップの形状描画が、これ 1 つを共通の真実として参照する。
    /// </summary>
    void BuildFloorGridForLayer(DungeonLayerRecord layer)
    {
        if (layer == null || layer.modules.Count == 0)
            return;

        DungeonFloorGrid grid = DungeonFloorGrid.Build(layer.modules, floorGridCellSize);
        DungeonFloorGridService.Register(layer.depth, grid, layer.modules);

        if (grid == null)
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {layer.depth}: 床占有グリッドを作れませんでした。"
                + " NavMesh が 1 枚も張られていない可能性があります。"
                + " 敵スポーンとミニマップは従来の AABB 方式にフォールバックします。",
                this);
        }
    }

    /// <summary>
    /// ベイク結果の大きさをログに出す。
    ///
    /// このベイクは NavMeshCollectGeometry.RenderMeshes なので、収集対象のメッシュが
    /// Read/Write 無効だとビルドでは頂点を読めず、そのメッシュがベイクから丸ごと落ちる
    /// （エディタは元データを読めるので落ちない）。結果、ビルドの NavMesh だけ穴だらけになり、
    /// 突進・跳躍・壁登りの着地点が NavMesh 外になって敵の位置復帰が壊れる。
    ///
    /// エディタとビルドでこの数値がずれていたら、その層のモデルの Read/Write を疑う。
    /// </summary>
    void LogActiveNavMeshSize(int depth, DungeonLayerRecord layer)
    {
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        int triangleCount = tri.indices != null ? tri.indices.Length / 3 : 0;

        float area = 0f;
        if (tri.vertices != null && tri.indices != null)
        {
            for (int i = 0; i + 2 < tri.indices.Length; i += 3)
            {
                Vector3 a = tri.vertices[tri.indices[i]];
                Vector3 b = tri.vertices[tri.indices[i + 1]];
                Vector3 c = tri.vertices[tri.indices[i + 2]];
                area += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
            }
        }

        string message =
            $"[DungeonRunController] depth {depth} NavMesh ベイク結果: "
            + $"三角形 {triangleCount} / 面積 {area:F1} m2 "
            + $"（モジュール {(layer.modules != null ? layer.modules.Count : 0)} 個, "
            + $"{(Application.isEditor ? "Editor" : "Build")}）";

        if (triangleCount <= 0)
            Debug.LogError(message + " — NavMesh が張られていません。", this);
        else
            Debug.Log(message, this);
    }

    void RestoreLayerActiveStates(Dictionary<int, bool> previousActive)
    {
        foreach (KeyValuePair<int, bool> kv in previousActive)
        {
            if (!layers.TryGetValue(kv.Key, out DungeonLayerRecord layer) || layer.layerRoot == null)
                continue;

            layer.layerRoot.gameObject.SetActive(kv.Value);
        }
    }

    void ApplyActiveLayerNavMesh(int depth)
    {
        // 層ルートの表示切替が終わった直後に呼ばれる。
        // まず今載っているものを全部降ろしてから、目的の層だけを載せ直す。
        PurgeAllLoadedNavMesh();

        if (!layers.TryGetValue(depth, out DungeonLayerRecord layer))
            return;

        if (layer.navMeshData == null && !BakeNavMeshForLayer(depth))
        {
            Debug.LogWarning(
                $"[DungeonRunController] depth {depth} の NavMesh を復元できません。",
                this);
            return;
        }

        LoadLayerNavMesh(depth, layer);
    }

    /// <summary>
    /// この層の NavMesh だけをロードする。ロードの窓口はここ 1 本だけ。
    /// 既に同じ層が載っているなら載せ直さない。
    /// </summary>
    void LoadLayerNavMesh(int depth, DungeonLayerRecord layer)
    {
        if (layer == null || layer.navMeshData == null)
            return;

        // NavMeshSurface は BuildNavMesh() でも OnEnable() でも勝手に AddData() するので、
        // 放っておくと同じ層が二重に載り、層を切り替えても片方が残る。
        RemoveAllLayerSurfaceNavMeshData();

        if (activeNavMeshInstanceValid && activeNavMeshDepth == depth)
            return;

        ReleaseActiveNavMeshInstance();

        activeNavMeshInstance = NavMesh.AddNavMeshData(layer.navMeshData);
        activeNavMeshInstanceValid = true;
        activeNavMeshDepth = depth;
        addedNavMeshInstances.Add(activeNavMeshInstance);
        LogActiveNavMeshSize(depth, layer);
    }

    /// <summary>
    /// 野外の層: ゲート部屋が生えたとき、層の NavMesh を「部屋が生えた後」に差し替える（生成時に焼いて検査済み）。
    /// 前の NavMesh は層の持ち物に移す（層を壊すときに一緒に消える）。今その層が載っていれば載せ直す。
    /// </summary>
    public bool ReplaceLayerNavMesh(int depth, NavMeshData data)
    {
        if (data == null || !layers.TryGetValue(depth, out DungeonLayerRecord layer) || layer == null)
            return false;
        if (layer.navMeshData == data)
            return true;

        NavMeshData old = layer.navMeshData;
        bool loaded = activeNavMeshInstanceValid && activeNavMeshDepth == depth;
        if (loaded)
            ReleaseActiveNavMeshInstance();
        layer.navMeshData = data;
        if (old != null)
        {
            if (layer.field != null)
                layer.field.ownedAssets.Add(old);
            else
                Destroy(old);
        }

        if (loaded)
            LoadLayerNavMesh(depth, layer);
        return true;
    }

    /// <summary>ロード中の NavMesh を、誰が載せたものであれ全部降ろす。</summary>
    void PurgeAllLoadedNavMesh()
    {
        RemoveAllLayerSurfaceNavMeshData();
        ReleaseActiveNavMeshInstance();
    }

    /// <summary>
    /// AddNavMeshData で載せた実体を全部降ろす。
    /// 前のシーンの個体が残していったものもここで一緒に消える。
    /// </summary>
    void ReleaseActiveNavMeshInstance()
    {
        for (int i = 0; i < addedNavMeshInstances.Count; i++)
        {
            NavMeshDataInstance instance = addedNavMeshInstances[i];
            if (instance.valid)
                NavMesh.RemoveNavMeshData(instance);
        }

        addedNavMeshInstances.Clear();

        if (activeNavMeshInstanceValid && activeNavMeshInstance.valid)
            NavMesh.RemoveNavMeshData(activeNavMeshInstance);

        activeNavMeshInstanceValid = false;
        activeNavMeshDepth = int.MinValue;
    }

    /// <summary>
    /// 各層の NavMeshSurface が自前で載せている NavMesh を全部降ろす。
    ///
    /// NavMeshSurface は BuildNavMesh() でも OnEnable() でも AddData() するため、
    /// 層ルートを再アクティブにしただけで前の層の NavMesh が復活する。
    /// Destroy 予約済みのルートもそのフレーム中は生きているので、
    /// layers 辞書ではなく実際の子オブジェクトを走査して取りこぼしを無くす。
    /// </summary>
    void RemoveAllLayerSurfaceNavMeshData()
    {
        Transform root = layersRoot != null ? layersRoot : transform.Find(LayersRootName);
        if (root == null)
            return;

        NavMeshSurface[] surfaces = root.GetComponentsInChildren<NavMeshSurface>(true);
        for (int i = 0; i < surfaces.Length; i++)
        {
            if (surfaces[i] != null)
                surfaces[i].RemoveData();
        }
    }

    /// <summary>
    /// 層が持っていた NavMeshData の実体を破棄する。
    /// 実行時生成の NavMeshData はシーンに属さないので、
    /// 明示的に消さないとフロアを移るたびに増え続ける。
    /// </summary>
    void DestroyLayerNavMeshData()
    {
        foreach (KeyValuePair<int, DungeonLayerRecord> kv in layers)
        {
            DungeonLayerRecord layer = kv.Value;
            if (layer == null || layer.navMeshData == null)
                continue;

            NavMeshData data = layer.navMeshData;
            layer.navMeshData = null;
            Destroy(data);
        }
    }

    NavMeshSurface ResolveNavMeshSurfaceForLayer(DungeonLayerRecord layer)
    {
        if (layer == null || layer.layerRoot == null)
            return null;

        NavMeshSurface surface = layer.layerRoot.GetComponent<NavMeshSurface>();
        if (surface == null)
        {
            surface = layer.layerRoot.gameObject.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = NavMeshCollectGeometry.RenderMeshes;
        }

        return surface;
    }

    /// <param name="snapToNavMesh">
    /// false のとき <paramref name="spawnPos"/> をそのまま使う。
    /// 手置きスポーン点は作者が決めた座標が正なので吸着させない
    /// （吸着すると最大 8m 動き、その座標を前提にした演出カメラの構図が崩れる）。
    /// Y の接地補正だけは残す。
    /// </param>
    void TeleportPlayer(Vector3 spawnPos, float? yawDegrees = null, bool snapToNavMesh = true)
    {
        Transform target = ResolvePlayer();
        if (target == null)
        {
            Debug.LogWarning("[DungeonRunController] Player が見つかりません（Tag=Player）。", this);
            return;
        }

        Vector3 resolved = spawnPos;
        if (snapToNavMesh)
        {
            if (!TrySampleNavMeshNear(spawnPos, out resolved))
            {
                Debug.LogWarning(
                    "[DungeonRunController] NavMesh 上にスポーン地点が見つかりません。"
                    + " pos=" + spawnPos
                    + " depth=" + currentDepth,
                    this);
                resolved = spawnPos;
            }
        }
        else if (!TrySampleNavMeshNear(spawnPos, out Vector3 nearest))
        {
            // 吸着はしないが、NavMesh から外れていること自体は知らせる。
            // ここに立つと敵の経路探索がプレイヤーへ到達できないことがある。
            Debug.LogWarning(
                "[DungeonRunController] 手置きスポーン点が NavMesh 外です（座標はそのまま使います）。"
                + " pos=" + spawnPos
                + " depth=" + currentDepth,
                this);
        }
        else if ((nearest - spawnPos).sqrMagnitude > 0.01f)
        {
            Debug.Log(
                "[DungeonRunController] 手置きスポーン点を NavMesh へ吸着させずに使用します。"
                + " pos=" + spawnPos
                + " 吸着した場合の座標=" + nearest
                + $" 差={Vector3.Distance(nearest, spawnPos):F2}m",
                this);
        }

        CharacterController cc = target.GetComponent<CharacterController>();
        if (cc != null)
            cc.enabled = false;

        Rigidbody rb = target.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        Quaternion rotation = yawDegrees.HasValue
            ? Quaternion.Euler(0f, yawDegrees.Value, 0f)
            : target.rotation;
        target.SetPositionAndRotation(resolved, rotation);

        if (cc != null)
        {
            cc.enabled = true;
            PlayerSpawnUtility.SnapCharacterControllerToGround(target);
        }

        lastSpawnPosition = target.position;
        lastSpawnYaw = target.rotation.eulerAngles.y;
        lastSpawnWasHandPlaced = !snapToNavMesh;
    }

    static bool TrySampleNavMeshNear(Vector3 desired, out Vector3 resolved)
    {
        if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
        {
            resolved = hit.position;
            return true;
        }

        if (NavMesh.SamplePosition(desired, out hit, 8f, NavMesh.AllAreas))
        {
            resolved = hit.position;
            return true;
        }

        resolved = desired;
        return false;
    }

    Transform ResolvePlayer()
    {
        if (player != null)
            return player;

        GameObject found = GameObject.FindGameObjectWithTag("Player");
        if (found != null)
            player = found.transform;
        return player;
    }

    void EnsureSpawnRoot()
    {
        if (spawnRoot != null)
            return;

        var go = new GameObject(SpawnRootName);
        spawnRoot = go.transform;
        spawnRoot.SetParent(transform, false);
    }
}
