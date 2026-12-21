using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>ボス部屋の進行状態。</summary>
    public enum BossRoomState
    {
        /// <summary>未入室。バリアは開放されている。</summary>
        Idle = 0,

        /// <summary>入室を検知し、バリアを封鎖している最中。</summary>
        Sealing = 1,

        /// <summary>登場演出中。プレイヤー入力はブロックされる。</summary>
        Intro = 2,

        /// <summary>戦闘中。</summary>
        Battle = 3,

        /// <summary>ボス撃破済み。バリアは解除されている。</summary>
        Cleared = 4,
    }

    /// <summary>
    /// ボス部屋の司令塔。入室検知からバリア封鎖、登場演出、戦闘開始までを一本の流れで管理する。
    ///
    /// Phase 1（実装済み）: 入室検知 → リングバリア封鎖 → カメラ演出 → 戦闘開始。
    /// Phase 2（未実装）: ボスの降下演出、着地 VFX、テレグラフ。
    /// Phase 3（未実装）: 咆哮、HP バー演出、撃破後のバリア解除と出口出現。
    /// </summary>
    /// <remarks>
    /// <see cref="DungeonBossRoomTrigger"/> から <see cref="NotifyPlayerEntered"/> を呼ばれて動き出す。
    /// カメラ演出は <see cref="CinematicCameraDirector"/> と <see cref="CinematicShotRig"/> に委譲する。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed partial class DungeonBossRoomDirector : MonoBehaviour
    {
        [Header("参照")]
        [Tooltip("入室検知トリガ。未設定なら子から自動取得。")]
        [SerializeField] DungeonBossRoomTrigger entryTrigger;

        [Tooltip("ボス部屋を囲むリングバリア。未設定なら子から自動取得。")]
        [SerializeField] DungeonBossRoomRingBarrier ringBarrier;

        [Tooltip("ボスの立ち位置。位置固定の基準になる空オブジェクト。")]
        [SerializeField] Transform bossSpawnPoint;

        [Header("入室時のプレイヤー位置補正")]
        [Tooltip("入室トリガを踏んだ瞬間にプレイヤーをここへ移動させる。壁に挟まる・バリアにめり込むのを防ぐ。未設定なら移動しない。")]
        [SerializeField] Transform playerEntryWarpPoint;

        [Tooltip("プレイヤーの向きもマーカーの向きに合わせる。")]
        [SerializeField] bool alignPlayerRotationOnWarp = true;

        [Tooltip("反応するタグ。")]
        [SerializeField] string playerTag = "Player";

        [Header("演出")]
        [Tooltip("登場演出のカメラ（Wide → Close の 2 台構成）。未設定ならカメラ演出をスキップして即戦闘へ。")]
        [SerializeField] CinematicShotRig introShotRig;

        [Tooltip("登場演出中にカメラが見る高さ（着地点からの高さ, m）。"
            + "ボスの胸あたりを狙う。大きすぎると足元が切れ、小さすぎると床を見る。")]
        [SerializeField, Min(0f)] float introLookHeight = 1.8f;

        [Tooltip("入室検知からバリア封鎖までの待ち（秒）。0 なら即座に封鎖。")]
        [SerializeField, Min(0f)] float sealDelaySeconds = 0f;

        [Tooltip("バリア封鎖からカメラ切替までの待ち（秒）。0 なら同時に走らせる。")]
        [SerializeField, Min(0f)] float cameraDelaySeconds = 0f;

        [Tooltip("カメラ演出が終わらない場合の保険。この秒数で強制的に戦闘へ移行する。")]
        [SerializeField, Min(1f)] float introTimeoutSeconds = 20f;

        [Tooltip("ON: 段取り演出の最後（2 ショット）から、操作カメラ（主人公の背面）までカメラを動かして繋ぐ。\n"
            + "秒数と緩急は CinematicCameraDirector の returnBlendSeconds / returnBlendCurve。\n"
            + "OFF: 従来どおり即カットで操作カメラへ戻す。")]
        [SerializeField] bool blendCameraAfterIntro = true;

        [Header("ボス")]
        [Tooltip("生成するボスの Prefab。DungeonRunController から渡された場合はそちらが優先される。")]
        [SerializeField] GameObject bossPrefab;

        [Tooltip("ボスを生成するタイミング。OFF なら生成せず、手置きのボスを使う。")]
        [SerializeField] bool spawnBossOnEncounter = true;

        [Tooltip("ボスの降下開始点。BossSpawn の真上に置く。Phase 2 で使用。")]
        [SerializeField] Transform bossDropOrigin;

        [Tooltip("撃破後に有効化する出口（階段など）。Phase 3 で使用。")]
        [SerializeField] GameObject exitRoot;

        [Header("松明")]
        [Tooltip("部屋の松明を順に点けるシーケンサ。未設定なら子から自動取得。\n"
            + "BossEncounterDefinition に introStaging が刺さっているときだけ使われる。")]
        [SerializeField] BossRoomTorchSequencer torchSequencer;

        [Header("撃破検知")]
        [Tooltip("生成したボスの Health.OnDeath を自動で購読し、撃破を検知する。OFF なら NotifyBossDefeated を手動で呼ぶ。")]
        [SerializeField] bool autoDetectBossDeath = true;

        [Header("撃破後の出口ゲート")]
        [Tooltip("撃破後に部屋の中央へ生やす上りゲート Prefab。未設定なら生成しない。")]
        [SerializeField] GameObject ascendGatePrefab;

        /// <summary>
        /// 上りゲートの見た目。到着時のポータル演出（<see cref="DungeonPortalArrivalSequence"/>）が
        /// 同じ門を流用するために読む。割り当てが無ければ null。
        /// </summary>
        public GameObject AscendGatePrefab => ascendGatePrefab;

        [Tooltip("ゲートの出現位置。未設定ならボスの立ち位置（BossSpawn）を使う。")]
        [SerializeField] Transform ascendGateSpawnPoint;

        [Tooltip("撃破からゲートが生え始めるまでの待ち（秒）。ボスの消滅演出の尺に合わせる。")]
        [SerializeField, Min(0f)] float ascendGateDelaySeconds = 2.5f;

        [Tooltip("ゲートが属する DungeonModule。未設定なら層のモジュールを自動で探す。")]
        [SerializeField] DungeonModule ascendGateModuleOverride;

        [Header("登場演出：接地")]
        [Tooltip("着地点を床へスナップする。マーカーの高さが床とわずかにズレていても、ボスが浮いたまま止まらない。")]
        [SerializeField] bool snapBossLandingToGround = true;

        [Tooltip("床を探し始める高さ。着地点のこの高さ上から下向きに探す。")]
        [SerializeField, Min(0.1f)] float landingGroundProbeHeight = 3f;

        [Tooltip("床を探す最大距離。これを超えて見つからなければマーカーの高さをそのまま使う。")]
        [SerializeField, Min(0.1f)] float landingGroundMaxDistance = 12f;

        [Tooltip("着地したあと、ボスの<b>見た目</b>の最下点が床に触れるまで高さを詰める。\n\n"
            + "ピボットが足裏に無いボス専用の逃げ道。既定は OFF。\n\n"
            + "「見た目の最下点」は足裏とは限らない。Majak はマントが足より 14cm 下へ垂れているので、\n"
            + "これを ON にするとマントの裾を床に合わせようとしてボスが 14cm 浮く。\n"
            + "プレハブのピボットが足裏にあるなら（普通はそう）触らないこと。")]
        [SerializeField] bool alignBossFeetToFloorOnLanding;

        [Tooltip("足元合わせで動かしてよい最大量（m）。これを超える差はモデル側の異常なので触らない。\n"
            + "布や尻尾が足より下へ垂れているボスを、この補正で床へ埋めないための歯止め。")]
        [SerializeField, Min(0f)] float feetAlignMaxCorrection = 0.4f;

        [Tooltip("着地したあと、演出のあいだだけ<b>足が床を突き抜けないように</b>ボスを持ち上げる。\n\n"
            + "着地・咆哮のクリップは腰を深く落とすので、足が床の下へ入る（Majak の咆哮は最大 16cm）。"
            + "戦闘中は誰も見ていないが、この演出は足元の寄りから始まるので画面いっぱいに映る。\n\n"
            + "持ち上げ量は『一番高い足が床に触れる』ところまで。両足とも合わせようとすると"
            + "開いた方の足が宙に浮くので、浮かせるより沈ませる側に倒す。")]
        [SerializeField] bool keepBossFeetOnFloorDuringIntro = true;

        [Tooltip("持ち上げの上限（m）。これ以上は姿勢の作りがおかしいので触らない。")]
        [SerializeField, Min(0f)] float footFloorLiftMax = 0.35f;

        [Tooltip("持ち上げの追従の速さ（1/秒）。大きいほど即座に効くが、震えやすい。")]
        [SerializeField, Min(1f)] float footFloorLiftSharpness = 18f;

        [Tooltip("接地の基準にする「立ちポーズ」のクリップ名（部分一致で探す）。\n"
            + "このポーズのつま先の高さを『足が床に着いている状態』とみなす。")]
        [SerializeField] string idlePoseStateName = "idle";

        [Header("登場演出：UI")]
        [Tooltip("登場演出の間だけ HUD（Main Canvas）を隠す。戻すときはフェードイン。")]
        [SerializeField] bool hideHudDuringIntro = true;

        [Header("デバッグ")]
        [Tooltip("状態遷移を Console へ出力する。")]
        [SerializeField] bool logStateChanges = true;


        BossEncounterDefinition encounter;
        Coroutine introRoarRoutine;
        bool bossDropPending;
        Vector3 bossLandingPosition;

        /// <summary>着地ポーズでの「足裏 − ルート原点」の差（m）。生成時に 1 度だけ実測する。</summary>
        float bossFeetOffsetY;

        /// <summary>足の接地判定に使うつま先ボーン。生成時に名前で拾う。</summary>
        readonly List<Transform> bossToeBones = new List<Transform>();

        /// <summary>立ちポーズでの「一番高いつま先ボーン − ルート原点」の高さ（m）。持ち上げ量の基準。</summary>
        float bossToeReferenceOffsetY;

        /// <summary>足が床へ潜らないように今フレーム持ち上げている量（m）。</summary>
        float bossFootFloorLift;

        /// <summary>着地して以降だけ持ち上げを効かせる。落下中は当然足が浮いている。</summary>
        bool bossFootGroundingActive;

        /// <summary>ボスが自前の音響リグを持っていれば、演出の節目をここへ流す。</summary>
        IBossIntroAudio bossIntroAudio;

        /// <summary>咆哮の合図を二重に出さないための札。</summary>
        bool bossRoarAudioCued;
        UnityEngine.AI.NavMeshAgent droppedAgent;
        Transform detachedIntroRig;
        Transform introLookAnchor;
        /// <summary>段取り演出で使う手続きカメラ。旧方式の再生中は null。</summary>
        BossIntroCameraMove introCamera;

        /// <summary>
        /// 咆哮を最後まで見せ終えたか。段取り演出では 2 ショットに着いた時点で true になる。
        ///
        /// <para>
        /// 体験版の打ち切り（<see cref="DemoEndOnBossReveal"/>）は、旧方式では
        /// 「咆哮が始まる瞬間」に呼ばれるので Animator が咆哮を終えるまで待つ必要があった。
        /// 段取り演出では呼ばれる時点で咆哮はとっくに終わっているため、
        /// 同じ待ちをすると入らないステートを数秒待って空振りする。
        /// </para>
        /// </summary>
        bool introRoarAlreadyShown;

        /// <summary>段取り演出でプレイヤーの操作を封じているか。二重解除を防ぐ。</summary>
        bool playerIntroLockHeld;

        /// <summary>実測した咆哮アニメの長さ（秒）。測れなければ 0。</summary>
        float measuredRoarSeconds;
        /// <summary>予兆のあいだ隠した Renderer。元から無効だったものは入れない。</summary>
        readonly System.Collections.Generic.List<Renderer> _hiddenRenderers = new();
        /// <summary>診断用。CoDropBoss が何回走ったか。</summary>
        int _dropCallCount;

        /// <summary>
        /// 演出中のボスのポーズ。<see cref="SetBossIntroPose"/> だけが書き、
        /// <see cref="LateUpdate"/> が毎フレーム押さえ直す。演出が終わると手を離す。
        /// </summary>
        bool introPoseHeld;
        bool introLoadHoldHeld;
        float nextBossWatchdogAt;

        /// <summary>戦闘中に「倒せる相手が居るか」を確かめ直す間隔（秒）。</summary>
        const float BossWatchdogInterval = 2f;
        Vector3 bossIntroPosePosition;

        /// <summary>見た目を向ける回転（プレハブ固有のズレを含む）。</summary>
        Quaternion bossIntroFacing = Quaternion.identity;

        /// <summary>カメラ構図の基準になる正面（入口の方向。プレハブのズレを含まない）。</summary>
        Vector3 bossIntroFrontDirection = Vector3.forward;

        BossRoomState state = BossRoomState.Idle;
        Coroutine encounterRoutine;
        Transform bossParent;
        GameObject bossInstance;
        GameObject ascendGateInstance;
        Coroutine ascendGateRoutine;
        Health hookedBossHealth;

        /// <summary>現在の状態。</summary>
        public BossRoomState State => state;

        /// <summary>ボス撃破済みか。</summary>
        public bool IsCleared => state == BossRoomState.Cleared;

        /// <summary>
        /// <see cref="OnIntroCameraCutToClose"/> が鳴った時点で、咆哮を既に見せ終えているか。
        /// true なら、咆哮の完走を待つ処理は不要（待っても空振りする）。
        /// </summary>
        public bool IntroRoarAlreadyShown => introRoarAlreadyShown;

        /// <summary>ボスの立ち位置（位置固定の基準）。未設定なら自分の Transform。</summary>
        public Transform BossSpawnPoint => bossSpawnPoint != null ? bossSpawnPoint : transform;

        /// <summary>生成済みのボス。まだ出していなければ null。</summary>
        public GameObject BossInstance => bossInstance;

        /// <summary>撃破後に生やした上りゲート。まだ出していなければ null。</summary>
        public GameObject AscendGateInstance => ascendGateInstance;

        /// <summary>ゲートの出現位置。未設定なら <see cref="BossSpawnPoint"/>。</summary>
        public Transform AscendGateSpawnPoint =>
            ascendGateSpawnPoint != null ? ascendGateSpawnPoint : BossSpawnPoint;

        /// <summary>バリアが封鎖され、登場演出が始まった瞬間に発火。</summary>
        public event Action OnEncounterBegan;

        /// <summary>登場演出が終わり、プレイヤーが操作可能になった瞬間に発火。</summary>
        public event Action OnBattleStarted;

        /// <summary>
        /// 引きの絵から寄りの絵へカメラが切り替わる、まさにその瞬間。
        /// 演出の完了（<see cref="OnBattleStarted"/>）より手前で、絵がボスのまま動いている最中に鳴る。
        /// 体験版のように「戦わせずに切りたい」処理はここを使う。
        /// </summary>
        public event System.Action OnIntroCameraCutToClose;

        /// <summary>ボス撃破が確定した瞬間に発火（Phase 3 で使用）。</summary>
        public event Action OnBossDefeated;

        void Awake()
        {
            if (entryTrigger == null)
                entryTrigger = GetComponentInChildren<DungeonBossRoomTrigger>(true);

            if (ringBarrier == null)
                ringBarrier = GetComponentInChildren<DungeonBossRoomRingBarrier>(true);

            if (torchSequencer == null)
                torchSequencer = GetComponentInChildren<BossRoomTorchSequencer>(true);

            if (ringBarrier == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] {nameof(DungeonBossRoomRingBarrier)} が見つかりません。"
                    + " 封鎖なしで演出だけ再生します。",
                    this);
            }
        }

        /// <summary>
        /// <see cref="DungeonRunController"/> 等から呼ぶ初期化。
        /// Phase 1 では参照の差し替えのみで、ボス生成は行わない。
        /// </summary>
        /// <param name="bossPrefabOverride">層側から渡されたボス Prefab。null なら Inspector の設定を使う。</param>
        /// <param name="spawnParent">生成したボスの親。null なら自分の Transform の親。</param>
        public void Initialize(GameObject bossPrefabOverride, Transform spawnParent = null)
        {
            if (bossPrefabOverride != null)
                bossPrefab = bossPrefabOverride;

            if (spawnParent != null)
                bossParent = spawnParent;

            SetState(BossRoomState.Idle);
        }

        /// <summary>
        /// カタログの定義でこの部屋を初期化する。ボスの実体・登場演出・撃破後の尺をまとめて受け取る。
        /// 部屋は共通のまま、ボスごとの差分はすべて定義側に持たせる。
        /// </summary>
        public void Initialize(BossEncounterDefinition definition, Transform spawnParent = null)
        {
            encounter = definition;

            if (definition != null)
            {
                if (definition.bossPrefab != null)
                    bossPrefab = definition.bossPrefab;

                introTimeoutSeconds = Mathf.Max(1f, definition.introTimeoutSeconds);
                ascendGateDelaySeconds = Mathf.Max(0f, definition.ascendGateDelaySeconds);
            }

            if (spawnParent != null)
                bossParent = spawnParent;

            SetState(BossRoomState.Idle);
        }

        /// <summary>
        /// 今回の登場演出で使う ShotRig を決める。
        /// ボスごとに体格が違うので、既定ではボスのプレハブに同梱された Rig を優先する。
        /// </summary>
        CinematicShotRig ResolveIntroShotRig()
        {
            bool preferBossRig = encounter == null || encounter.useShotRigOnBossPrefab;

            if (preferBossRig)
            {
                // 生成時に着地点へ切り離した Rig を最優先で使う（DetachIntroShotRigToLandingPoint）。
                if (detachedIntroRig != null)
                {
                    CinematicShotRig detached = detachedIntroRig.GetComponent<CinematicShotRig>();
                    if (detached != null && detached.IsConfigured)
                        return detached;
                }

                if (bossInstance != null)
                {
                    CinematicShotRig onBoss = bossInstance.GetComponentInChildren<CinematicShotRig>(true);
                    if (onBoss != null && onBoss.IsConfigured)
                        return onBoss;
                }
            }

            bool allowRoomRig = encounter == null || encounter.fallBackToRoomShotRig;
            if (allowRoomRig && introShotRig != null && introShotRig.IsConfigured)
                return introShotRig;

            return null;
        }

        /// <summary>
        /// ボスを <see cref="BossSpawnPoint"/> に生成する。生成済みなら何もしない。
        /// 位置固定の実体はこのメソッド（マーカーの座標以外は一切参照しない）。
        /// </summary>
        public GameObject SpawnBoss()
        {
            if (bossInstance != null)
                return bossInstance;

            if (bossPrefab == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ボス Prefab が未設定です。生成をスキップします。",
                    this);
                return null;
            }

            Transform marker = BossSpawnPoint;
            Transform parent = bossParent != null ? bossParent : transform.parent;

            // 落下演出があるなら、最初から上空に出す。
            // 一度床に置いてから持ち上げると、その 1 フレームが見えてしまう。
            bossLandingPosition = SnapBossLandingToGround(
                bossDropOrigin != null ? bossDropOrigin.position : marker.position);
            bossDropPending = encounter != null && encounter.WantsDropEntrance;

            // 演出が使う向きをここで 1 度だけ決める。以降これが唯一の基準になる。
            ResolveBossIntroFacing(marker);

            Vector3 spawnPos = bossDropPending
                ? bossLandingPosition + Vector3.up * encounter.dropHeight
                : marker.position;

            bossInstance = Instantiate(bossPrefab, spawnPos, bossIntroFacing, parent);
            ApplyBossEncoreIfNeeded(bossInstance);

            // 体格の倍率は、Animator が触らない親（MotionRoot）に掛ける。
            // 本体に掛けると、ルートの拡大率を持つクリップ（着地など）で 1 に書き戻されて縮む（2026-10-17）。
            if (encounter != null && Mathf.Abs(encounter.bossScale - 1f) > 0.001f)
            {
                Transform scaleRoot = ResolveBossMoveRoot();
                if (scaleRoot == null) scaleRoot = bossInstance.transform;
                scaleRoot.localScale *= encounter.bossScale;
            }

            // Instantiate は EnemyController.Awake をこの行の中で走らせ切るので、
            // 戻ってきた時点で MotionRoot は既に差し込まれている。
            // ここから演出が終わるまで、ボスのポーズは director が所有する。
            introPoseHeld = true;
            SetBossIntroPose(spawnPos);

            // Animator の「既定値」を、MotionRoot を挟んだ後の姿勢で取り直す。
            // これをやらないと演出の終わりでボスが生成座標へ飛ぶ。
            RebindBossAnimatorAfterMotionRoot();

            // ボスが自前の音響リグを持っているなら、演出の節目をそこへ流す。
            bossIntroAudio = bossInstance.GetComponentInChildren<IBossIntroAudio>(true);
            bossRoarAudioCued = false;

            if (logStateChanges)
                Debug.Log(
                    bossIntroAudio != null
                        ? $"[{nameof(DungeonBossRoomDirector)}] ボスの音響リグ"
                            + $" {bossIntroAudio.GetType().Name} を演出に接続しました。"
                        : $"[{nameof(DungeonBossRoomDirector)}] ボスに {nameof(IBossIntroAudio)} が無いので、"
                            + " 音は BossEncounterDefinition の SE 欄だけになります。",
                    this);

            // 足裏オフセットは着地の瞬間ではなく、ここで測る（理由は MeasureBossFeetOffset 参照）。
            MeasureBossFeetOffset();

            DetachIntroShotRigToLandingPoint();

            // 落下の有無に関わらず、登場演出のあいだは足を止めておく。
            // NavMeshAgent を生かしたままだと、湧いた直後から AI が歩き出して
            // 演出の途中でボスが定位置から離れてしまう（実測で 17m 移動していた）。
            // 戦闘開始のタイミングで CoRunEncounter が戻す。
            SuspendBossAgentForDrop();

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] ボス生成 pos={spawnPos}"
                    + (bossDropPending ? $"（{encounter.dropHeight:F1}m 上空から落下）" : ""),
                    this);

            AttachBoss(bossInstance);
            return bossInstance;
        }

        /// <summary>今回のボスが強化版（10 層の 2 度目）か。名前札が見る。</summary>
        bool bossIsEncore;

        /// <summary>
        /// 深さ 9 以上のボス層なら、HP ×倍率・名前・攻めの間隔を強化版にする。
        /// Instantiate 直後＝Awake の HP 初期化が済んだ後なので、ここで上限を上げて満タンにすれば戻されない
        /// （SyncMaxHealthFromCombatStats は MaxHp プロパティを読み直すだけで、ボーナス込みの値になる）。
        /// HP バーは Start 以降に値を読むので、ずれない。
        /// </summary>
        void ApplyBossEncoreIfNeeded(GameObject boss)
        {
            bossIsEncore = false;
            if (boss == null || !BossEncoreRules.IsEncore(RunGoal.Depth))
                return;

            bossIsEncore = true;

            // マジャークは UnitStats（EnemyCombatVitality ではない）。どちらでも効くよう、体力の部品と数値の口で掛ける
            Health bossHp = boss.GetComponentInChildren<Health>(true);
            if (bossHp != null)
            {
                IUnitCombatStats stats = bossHp.GetComponent<IUnitCombatStats>();
                if (stats != null)
                {
                    stats.AddMaxHpBonus(stats.MaxHp * (BossEncoreRules.HpScale - 1f));
                    bossHp.SyncMaxHealthFromCombatStatsPublic();
                }
                else
                {
                    bossHp.maxHealth = Mathf.Round(bossHp.maxHealth * BossEncoreRules.HpScale);
                }
                bossHp.ResetHealthToMax();
            }

            CombatDisplayName named = boss.GetComponentInChildren<CombatDisplayName>(true);
            if (named != null)
                named.OverrideName(BossEncoreRules.DisplayName);

            MajakCombatSkills skills = boss.GetComponentInChildren<MajakCombatSkills>(true);
            if (skills != null)
                skills.SetCooldownScale(BossEncoreRules.AttackIntervalScale);
        }

        /// <summary>
        /// 手置きのボスをこの Director に紐付ける。<see cref="autoDetectBossDeath"/> が ON なら
        /// <see cref="Health.OnDeath"/> を購読し、撃破を自動で拾う。
        /// </summary>
        public void AttachBoss(GameObject boss)
        {
            if (boss == null)
                return;

            bossInstance = boss;

            if (!autoDetectBossDeath)
                return;

            Health health = boss.GetComponentInChildren<Health>(true);
            if (health == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ボスに {nameof(Health)} が無く、撃破を自動検知できません。"
                    + $" {nameof(NotifyBossDefeated)} を手動で呼んでください。",
                    boss);
                return;
            }

            if (hookedBossHealth == health)
                return;

            if (health.OnDeath == null)
                health.OnDeath = new UnityEngine.Events.UnityEvent();

            health.OnDeath.AddListener(NotifyBossDefeated);
            hookedBossHealth = health;

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] ボスの撃破検知を接続しました。", this);
        }

        /// <summary>
        /// プレイヤーがボス部屋へ入ったことを通知する。
        /// <see cref="DungeonBossRoomTrigger"/> から呼ばれる。二度目以降は無視される。
        /// </summary>
        public void NotifyPlayerEntered()
        {
            if (state != BossRoomState.Idle)
                return;

            if (encounterRoutine != null)
                return;

            encounterRoutine = StartCoroutine(CoRunEncounter());
        }

        /// <summary>エディタ実行中に演出だけ確認したい時用。</summary>
        [ContextMenu("演出テスト実行")]
        void DebugPlayEncounter()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning($"[{nameof(DungeonBossRoomDirector)}] 再生中のみ実行できます。", this);
                return;
            }

            state = BossRoomState.Idle;
            encounterRoutine = null;
            NotifyPlayerEntered();
        }

        /// <summary>撃破演出を待たずにゲートの出現だけ確認したい時用。</summary>
        [ContextMenu("出口ゲート出現テスト")]
        void DebugSpawnAscendGate()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning($"[{nameof(DungeonBossRoomDirector)}] 再生中のみ実行できます。", this);
                return;
            }

            SpawnAscendGate();
        }

        IEnumerator CoRunEncounter()
        {
            // --- 0. プレイヤーを安全な位置へ ---
            // 封鎖より先に動かす。壁が実体化してからでは押し出しで暴れる。
            WarpPlayerToEntryPoint();

            // --- 1. 封鎖 ---
            SetState(BossRoomState.Sealing);
            OnEncounterBegan?.Invoke();
            QuestSignals.Raise(QuestSignalTypes.BossEncounterBegan);

            if (sealDelaySeconds > 0f)
                yield return new WaitForSeconds(sealDelaySeconds);

            if (ringBarrier != null)
                ringBarrier.SetSealed(true);

            // --- 2. ボス生成（落下演出があれば上空に出る） ---
            if (spawnBossOnEncounter)
                SpawnBoss();

            if (cameraDelaySeconds > 0f)
                yield return new WaitForSeconds(cameraDelaySeconds);

            // --- 3. 登場演出 ---
            // 演出中は世界を止める。全敵 AI が Update 冒頭で SceneTravelCombatSuspend を見ているので、
            // これでボスがカメラ演出中に動き出したり殴ってきたりしなくなる。
            SetState(BossRoomState.Intro);
            WorldSimulationPause.EnterLoadHold();
            introLoadHoldHeld = true;
            try
            {
                yield return CoPlayIntro();
            }
            finally
            {
                ReleaseIntroLoadHold();
            }

            // --- 4. 戦闘開始 ---
            // ここでボスのポーズを AI へ返す。手を離す順番が大事で、
            // 離す前に Agent を戻すと、こちらが毎フレーム書き戻して歩き出せない。
            introPoseHeld = false;
            bossFootGroundingActive = false;

            if (bossIntroAudio != null)
                bossIntroAudio.OnBossIntroFinished();

            // 演出のあいだ止めていた足をここで戻す。
            // 位置は着地点（落下なしなら生成点）へ確実に戻してから動かす。
            RestoreBossAgentAfterDrop(bossLandingPosition);

            SetState(BossRoomState.Battle);
            OnBattleStarted?.Invoke();

            encounterRoutine = null;
        }

        /// <summary>カメラ演出を再生し、完了まで待つ。Rig / Director が無い場合は即座に抜ける。</summary>
        IEnumerator CoPlayIntro()
        {
            // 咆哮は「着地してから」に統一する。
            // ここで先に鳴らすと落下中の空中で吼えることになり、
            // 落ちてきて着地して吼える、という順番が壊れる。
            // カメラの有無に関わらず、下の 2 箇所（リグ有り／無し）で
            // CoDropBoss の後にだけ鳴らす。

            // 段取りが刺さっているなら、そちらが演出の全部（暗闇・松明・カメラ・咆哮）を持つ。
            // 旧方式（Wide → Close の 2 台切り替え）はこの下にそのまま残してあるので、
            // introStaging を外せば元の絵に戻せる。
            // ワンカット版（2026-10-17）。刺さっていればこちらが全部持つ。
            BossIntroOneTakeProfile oneTake = encounter != null ? encounter.introOneTake : null;
            if (oneTake != null)
            {
                yield return CoPlayOneTakeIntro(oneTake);
                yield break;
            }

            BossIntroStagingProfile staging = encounter != null ? encounter.introStaging : null;
            if (staging != null)
            {
                yield return CoPlayStagedIntro(staging);
                yield break;
            }

            CinematicShotRig rig = ResolveIntroShotRig();
            if (rig == null)
            {
                if (logStateChanges)
                    Debug.Log($"[{nameof(DungeonBossRoomDirector)}] ShotRig 未設定のためカメラ演出をスキップします。", this);

                // 落下はカメラの有無と独立させる（咆哮と同じ扱い）。
                // ここをスキップすると、ボスが空中に湧いたまま一瞬で戦闘へ入り、
                // 登場演出そのものが無かったことになる。ShotRig が無い現場でも
                // 「落ちてきて着地する」だけは必ず見せる。
                if (bossDropPending)
                    yield return CoDropBoss();

                // 着地してから吼える（カメラ演出が無い現場でも順番は同じ）。
                BeginIntroRoar();

                yield break;
            }

            CinematicCameraDirector cameraDirector = CinematicCameraDirector.TryResolve();
            if (cameraDirector == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] シーンに {nameof(CinematicCameraDirector)} がありません。"
                    + " カメラ演出をスキップします。",
                    this);

                // カメラが無くても、落下と着地と咆哮だけは他の経路と揃える。
                // ここを素通りさせると、ボスが上空に湧いたまま戦闘へ入る。
                if (bossDropPending)
                    yield return CoDropBoss();

                BeginIntroRoar();

                yield break;
            }

            bool completed = false;
            Transform lookTarget = ResolveIntroLookTarget();

            // 落下登場のときは
            //   ・ゲームプレイカメラからのブレンドを挟まず、1 フレーム目から演出カメラの絵にする
            //   ・Rig の Inspector にある lookAt（ボスの子＝落下中は上空）を無視して着地点を見る
            // ようにする。どちらか片方でも欠けると、開幕でカメラが別方向を向き、
            // その間に落下と着地シェイクが終わって「揺れたあとにボスが居る」絵になる。
            bool dropping = bossDropPending;

            // 引きの絵に主人公を手前として入れる。大きさの基準が画面に無いと
            // ボスがどれだけ大きいのか読み取れないので、ここで肩越しに組み替える。
            ApplyOverShoulderWideShot(rig, lookTarget);

            cameraDirector.PlayBossIntro(
                rig,
                lookTarget,
                () => completed = true,
                cutToShotImmediately: dropping,
                overrideRigLookAt: dropping,
                onCutToClose: () => OnIntroCameraCutToClose?.Invoke());

            // 落下があるなら、着地してから咆哮する。無いならすぐ咆哮する。
            if (bossDropPending)
                yield return CoDropBoss();

            BeginIntroRoar();

            float elapsed = 0f;
            while (!completed && elapsed < introTimeoutSeconds)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (!completed)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] カメラ演出が {introTimeoutSeconds:F0} 秒で終わりませんでした。"
                    + " 強制的に戦闘へ移行します。",
                    this);
            }

            // 部屋側の共有 Rig を使っている場合に備えて、引き位置は必ず戻す。
            rig.RestoreWideShot();
        }

        /// <summary>
        /// 段取り演出。暗闇から 2 ショットまでを 1 本の時間軸で回す。
        ///
        /// <para>
        /// 順番そのものが演出になっている。
        /// <list type="number">
        /// <item><b>暗闇</b> ── 松明を全部消す。部屋の形すら見えない。</item>
        /// <item><b>1 本目</b> ── 重い音と一緒に炎が点き、そこが「舞台」だと分かる。</item>
        /// <item><b>落下</b> ── 点いた明かりの中へ落ちてくる。</item>
        /// <item><b>足元</b> ── 着地の衝撃と 2 本目。カメラは足元に付いていて、全体像はまだ見えない。</item>
        /// <item><b>舐め上げ</b> ── 足から顔へ。見上げていく時間そのものが体格の説明になる。</item>
        /// <item><b>咆哮</b> ── 顔のアップで吼える。主人公がひるむ。</item>
        /// <item><b>引き</b> ── 吼え続けるボスから離れながら、残りの松明が次々点く。部屋が現れる。</item>
        /// <item><b>2 ショット</b> ── 斜めから主人公とボスを 1 枚に。ここで初めて両者の大きさが並ぶ。</item>
        /// </list>
        /// </para>
        ///
        /// <para>
        /// 引きで「絵が広がる」のと「明かりが増える」を重ねているのが肝。片方だけだと
        /// ただカメラが下がった／ただ明るくなっただけになる。同時に起こすと、
        /// <b>部屋が姿を現していく</b>という 1 つの出来事になる。
        /// </para>
        /// </summary>
        IEnumerator CoPlayStagedIntro(BossIntroStagingProfile p)
        {
            GameObject player = GameObject.FindGameObjectWithTag(playerTag);
            CinematicCameraDirector cameraDirector = CinematicCameraDirector.TryResolve();

            // --- ⓪ プレイヤーを止める ---
            // カメラを取れたかどうかに関わらず、演出のあいだは必ず操作を封じる。
            // BeginProceduralShot も内部で同じ封じ方をするが、カメラが無い現場
            // （CinematicCameraDirector 不在・別の演出が再生中）ではそれが走らない。
            // そこを素通りさせると、暗闇のあいだプレイヤーが自由に歩き回れてしまう。
            BeginPlayerIntroLock(player);

            // --- ① 暗闇 ---
            if (p.extinguishTorchesAtStart && torchSequencer != null)
                torchSequencer.ExtinguishAll();

            bool cameraTaken = false;

            if (cameraDirector != null)
            {
                introCamera = BossIntroCameraMove.Create(
                    this, bossParent != null ? bossParent : transform.parent);
                introCamera.Bind(
                    bossInstance,
                    bossLandingPosition,
                    player != null ? player.transform : null,
                    p,
                    encounter != null && encounter.bossHeightOverride > 0.1f ? encounter.ScaledBossHeight(0f) : 0f,
                    ResolveBossMoveRoot(),
                    bossIntroFrontDirection);

                // ブレンドを挟まず 1 フレーム目から演出の絵にする。
                // 暗闇から始まるので、ブレンド中のゲームプレイ寄りの絵を見せる意味がない。
                introCamera.SnapTo(BossIntroCameraMove.Shot.Feet);
                cameraTaken = cameraDirector.BeginProceduralShot(introCamera.Vcam, 0f);

                if (!cameraTaken)
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonBossRoomDirector)}] 別の演出が再生中のため、"
                        + " 段取り演出をカメラ無しで進めます。",
                        this);

                    Destroy(introCamera.gameObject);
                    introCamera = null;
                }
            }
            else
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] シーンに {nameof(CinematicCameraDirector)} が無いため、"
                    + " 段取り演出をカメラ無しで進めます（落下・咆哮・松明だけ再生）。",
                    this);
            }

            try
            {
                LogBeat(p, "⓪ カメラ確保直後");
                LogBeat(p, "① 暗闇");
                if (p.darknessSeconds > 0f)
                    yield return new WaitForSeconds(p.darknessSeconds);

                // --- ② 1 本目の松明 → 落下 ---
                LogBeat(p, "② 1 本目の松明");
                IgniteTorches(1);

                if (p.afterFirstTorchSeconds > 0f)
                    yield return new WaitForSeconds(p.afterFirstTorchSeconds);

                LogBeat(p, "③ 落下");
                if (bossDropPending)
                    yield return CoDropBoss();

                // 落下前は Renderer を隠していることがあり、その状態では身長が測れない。
                // 着地して見えるようになってから測り直す。ここで測った値で
                // 顔の高さも 2 ショットの距離も決まるので、飛ばすと構図が全部ずれる。
                if (introCamera != null)
                {
                    introCamera.Bind(
                        bossInstance,
                        bossLandingPosition,
                        player != null ? player.transform : null,
                        p,
                        encounter != null && encounter.bossHeightOverride > 0.1f ? encounter.ScaledBossHeight(0f) : 0f,
                        ResolveBossMoveRoot(),
                        bossIntroFrontDirection);
                    introCamera.SnapTo(BossIntroCameraMove.Shot.Feet);
                }

                LogBeat(p, "③b 着地直後（足元ショット）");

                // --- ④ 着地と同時に次の松明。足元で溜める ---
                IgniteTorches(p.torchesOnLanding);
                yield return CoStagedHold(BossIntroCameraMove.Shot.Feet, p.feetHoldSeconds);

                // --- ⑤ 舐め上げ（足元 → 顔） ---
                LogBeat(p, "④ 舐め上げ");

                // 音の合図はここ。顔に着いてからでは前振りの助走が足りない。
                // マジャークの前振りは 2.07 秒あるのに、顔ショットの溜めは 0.45 秒しかない。
                // 舐め上げの頭（＝吼えるまで 1.9 + 0.45 + 0.95 秒）から数えれば、
                // 唸りは昇っていくカメラの下で立ち上がり、顔に着いて吼えた瞬間に叫びが重なる。
                CueIntroRoarAudio(p.craneUpSeconds + p.faceHoldSeconds);

                yield return CoStagedMove(
                    BossIntroCameraMove.Shot.Feet, BossIntroCameraMove.Shot.Face, p.craneUpSeconds);
                LogBeat(p, "④b 舐め上げ完了（顔ショット）");

                // 舐め上げの頭で合図済みなら二度は出ない。
                // 尺を詰めて助走が足りなくなったときの保険としてここにも置く。
                CueIntroRoarAudio(p.faceHoldSeconds);

                yield return CoStagedHold(BossIntroCameraMove.Shot.Face, p.faceHoldSeconds);

                // --- ⑥ 咆哮 ---
                LogBeat(p, "⑤ 咆哮");
                BeginIntroRoar();
                IgniteTorches(p.torchesOnRoar);

                if (player != null)
                {
                    Vector3 bossPos = bossInstance != null
                        ? bossInstance.transform.position
                        : bossLandingPosition;
                    BossIntroPlayerFlinch.Play(player, bossPos, p);
                }

                // 咆哮アニメが実際に何秒あるかを測り、寄りと引きの尺をそれに合わせる。
                // 測定中の待ち時間も寄りの尺の一部として使い切る。
                float closeSeconds = p.roarCloseSeconds;
                float pullSeconds = p.pullBackSeconds;

                if (p.fitRoarBeatsToClip)
                {
                    measuredRoarSeconds = 0f;
                    float spent = Time.time;
                    yield return CoMeasureRoarSeconds();
                    spent = Time.time - spent;

                    if (measuredRoarSeconds > 0.1f)
                    {
                        float total = Mathf.Max(
                            0.4f, (measuredRoarSeconds * p.roarBeatClipCoverage) - spent);

                        // 寄りと引きの比率だけ Inspector から受け取り、合計はアニメに従わせる。
                        float ratio = Mathf.Clamp01(
                            p.roarCloseSeconds / Mathf.Max(0.01f, p.roarCloseSeconds + p.pullBackSeconds));

                        closeSeconds = total * ratio;
                        pullSeconds = total * (1f - ratio);

                        if (p.logStaging)
                            Debug.Log(
                                $"[{nameof(DungeonBossRoomDirector)}] 咆哮アニメ {measuredRoarSeconds:F2} 秒に合わせ、"
                                + $"寄り {closeSeconds:F2} 秒 → 引き {pullSeconds:F2} 秒に調整"
                                + $"（Inspector の {p.roarCloseSeconds:F1}/{p.pullBackSeconds:F1} 秒は比率としてのみ使用）。",
                                this);
                    }
                    else
                    {
                        Debug.LogWarning(
                            $"[{nameof(DungeonBossRoomDirector)}] 咆哮ステート"
                            + $" '{(encounter != null ? encounter.introRoarStateName : "?")}' を実測できませんでした。"
                            + " プロファイルの固定秒数で進めます。"
                            + " ステート名が Animator と一致しているか確認してください。",
                            bossInstance);
                    }
                }

                // 顔のアップのまま吼えさせる。ここを急ぐと、吼えたことより
                // 「カメラが引いた」ことのほうが印象に残ってしまう。
                yield return CoStagedHold(BossIntroCameraMove.Shot.Face, closeSeconds);

                // --- ⑦ 引き。残りの松明が次々点いて部屋が現れる ---
                LogBeat(p, "⑥ 引き＋松明の連鎖");
                BeginTorchTrickle(p, pullSeconds);

                yield return CoStagedMove(
                    BossIntroCameraMove.Shot.Face, BossIntroCameraMove.Shot.RoarWide, pullSeconds);
                yield return CoStagedHold(BossIntroCameraMove.Shot.RoarWide, p.roarWideHoldSeconds);

                // --- ⑧ 斜めから 2 ショット ---
                LogBeat(p, "⑦ 2 ショット");

                if (p.cutToTwoShot)
                {
                    // 引き（プレイヤーの前方）から 2 ショット（プレイヤーの後ろ）へは
                    // 補間で繋がない。2 点の間にプレイヤーが立っているので、
                    // 繋ぐとカメラが真横をすり抜けて正面を舐めてから背後へ回る。
                    if (introCamera != null)
                        introCamera.SnapTo(BossIntroCameraMove.Shot.TwoShot);
                }
                else
                {
                    yield return CoStagedMove(
                        BossIntroCameraMove.Shot.RoarWide, BossIntroCameraMove.Shot.TwoShot, p.toTwoShotSeconds);
                }

                LogTwoShotFraming(player);

                // 最後に映る 1 枚は、部屋が完全に照らされた状態でなければならない。
                // 連鎖が尺に間に合わなかったぶんはここで揃える（保険であって、
                // 通常は ResolveTorchTrickleInterval が先に点け終えている）。
                if (p.igniteAllTorchesOnTwoShot && torchSequencer != null)
                    torchSequencer.IgniteAllImmediate();

                // 演出が完成した瞬間。咆哮は終わり、松明は全部点き、
                // 主人公とボスが 1 枚に収まっている。体験版はここで切る。
                // 旧方式では「引き→寄りの切り替わり」がこの役だったが、
                // 段取り演出で絵が完成するのはここ。
                introRoarAlreadyShown = true;
                OnIntroCameraCutToClose?.Invoke();

                // 対峙の間。ここで初めて、主人公とボスが同じ画面に並ぶ。
                yield return CoStagedHold(BossIntroCameraMove.Shot.TwoShot, p.twoShotHoldSeconds);

                // --- ⑨ 操作カメラへ戻す ---
                // 2 ショットから主人公の背面まで、カメラを動かして繋ぐ。即カットだと
                // 「演出が終わった」ではなく「画面が切り替わった」に見える。
                // 操作はカメラが着いてから返る（途中で動くと着いた瞬間に段差が出る）。
                if (blendCameraAfterIntro && cameraTaken && cameraDirector != null)
                {
                    LogBeat(p, "⑧ 操作カメラへ戻す");

                    // finally で即カットの復帰を重ねない。途中でこのコルーチンが止まっても、
                    // 戻りは director 側のコルーチンなので最後まで走って画と入力を返す。
                    cameraTaken = false;

                    Coroutine cameraReturn = cameraDirector.BlendToGameplay(snapBehindPlayer: true);
                    if (cameraReturn != null)
                        yield return cameraReturn;
                }
            }
            finally
            {
                // 例外やシーン破棄で抜けても、必ずカメラと入力を返す。
                // ここを飛ばすと操作不能のまま戦闘が始まる。
                if (cameraTaken && cameraDirector != null)
                    cameraDirector.EndProceduralShot(snapBehindPlayer: true);

                // カメラを取れなかった経路でも操作を必ず返す。
                // EndProceduralShot が既に解除していれば、ここは何もしない。
                EndPlayerIntroLock();

                if (introCamera != null)
                {
                    Destroy(introCamera.gameObject);
                    introCamera = null;
                }
            }
        }

        /// <summary>
        /// 演出のあいだプレイヤーを完全に止める。
        ///
        /// <para>
        /// 入力を塞ぐだけでは足りない。トリガーを踏んだ瞬間に剣を振っていたり
        /// 回避の最中だったりすると、その動作は入力とは無関係に走り続ける。
        /// 暗闇の中で主人公だけが斬り抜けていく絵になるので、進行中の動作も畳む。
        /// </para>
        /// </summary>
        void BeginPlayerIntroLock(GameObject player)
        {
            PlayerInputModeState.SetCinematicBlock(true);
            playerIntroLockHeld = true;

            if (player == null)
                return;

            // 回避の最中なら止める。移動を自前で積分しているので、
            // 入力を切っただけでは滑り続ける。
            PlayerDodgeController.CancelActiveDodgeForExternalHitReaction();

            SimpleSwordAttack attack = player.GetComponentOrNull<SimpleSwordAttack>()
                ?? player.GetComponentInChildren<SimpleSwordAttack>(true);
            if (attack != null)
                attack.InterruptForHitReaction();

            // 慣性を殺す。ワープ地点が未設定だと WarpPlayerToEntryPoint が走らないので、
            // ここを省くと入室時の速度のまま演出中に壁へ滑っていく。
            var body = player.GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        void EndPlayerIntroLock()
        {
            if (!playerIntroLockHeld)
                return;

            playerIntroLockHeld = false;
            PlayerInputModeState.SetCinematicBlock(false);
        }

        /// <summary>
        /// 咆哮アニメが実際に何秒あるかを測る。結果は <see cref="measuredRoarSeconds"/> に入る。
        ///
        /// <para>
        /// トリガーを打った直後はまだ遷移中で、ステートに入っていない。入るまで数フレーム
        /// 待つ必要があるが、待ちすぎると寄りの尺を食うので上限を切る。
        /// 遷移中は <c>GetNextAnimatorStateInfo</c> に遷移先が入っているので、そちらも見る。
        /// </para>
        /// <para>
        /// <c>AnimatorStateInfo.length</c> はステートの速度を反映した実尺なので、
        /// クリップ長を speed で割り直す必要はない。
        /// </para>
        /// </summary>
        IEnumerator CoMeasureRoarSeconds()
        {
            measuredRoarSeconds = 0f;

            if (encounter == null || bossInstance == null)
                yield break;

            string stateName = encounter.introRoarStateName;
            if (string.IsNullOrEmpty(stateName))
                yield break;

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.runtimeAnimatorController == null)
                yield break;

            const float timeout = 0.6f;
            float waited = 0f;

            while (waited < timeout)
            {
                AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
                if (current.IsName(stateName) && current.length > 0.05f)
                {
                    measuredRoarSeconds = current.length;
                    yield break;
                }

                if (animator.IsInTransition(0))
                {
                    AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                    if (next.IsName(stateName) && next.length > 0.05f)
                    {
                        measuredRoarSeconds = next.length;
                        yield break;
                    }
                }

                waited += Time.deltaTime;
                yield return null;
            }
        }

        /// <summary>
        /// 2 ショットの実測診断。「ボスが映っていない」を推測ではなく数値で切り分ける。
        ///
        /// <para>
        /// 想定と実機がずれる原因は主に 3 つ ──
        /// ボスが思った場所にいない、プレイヤーが思った場所にいない、
        /// 何かが間に挟まっている。3 つとも同時に出す。
        /// </para>
        /// </summary>
        void LogTwoShotFraming(GameObject player)
        {
            if (introCamera == null || bossInstance == null)
                return;

            Camera cam = Camera.main;
            if (cam == null)
            {
                Debug.LogWarning($"[{nameof(DungeonBossRoomDirector)}][2ショット診断] Camera.main が null です。", this);
                return;
            }

            Transform bossT = ResolveBossMoveRoot();
            Vector3 bossFeet = bossT != null ? bossT.position : bossLandingPosition;
            Vector3 bossHead = bossFeet + (Vector3.up * introCamera.BossHeight);
            Vector3 bossMid = bossFeet + (Vector3.up * (introCamera.BossHeight * 0.5f));

            Vector3 vFeet = cam.WorldToViewportPoint(bossFeet);
            Vector3 vHead = cam.WorldToViewportPoint(bossHead);

            bool headIn = vHead.z > 0f && vHead.x > 0f && vHead.x < 1f && vHead.y > 0f && vHead.y < 1f;
            bool feetIn = vFeet.z > 0f && vFeet.x > 0f && vFeet.x < 1f && vFeet.y > 0f && vFeet.y < 1f;

            // 実際に描かれているか。座標が合っていても Renderer が消えていれば映らない。
            int visible = 0, total = 0;
            foreach (Renderer r in bossInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer)
                    continue;
                total++;
                if (r.isVisible)
                    visible++;
            }

            // カメラとボスの間に何が挟まっているか。
            var blockers = new System.Text.StringBuilder();
            Vector3 origin = cam.transform.position;
            Vector3 dir = bossMid - origin;
            float dist = dir.magnitude;

            if (dist > 0.01f)
            {
                foreach (RaycastHit hit in Physics.RaycastAll(
                    origin, dir / dist, dist, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider == null || hit.collider.transform.IsChildOf(bossInstance.transform))
                        continue;

                    blockers.Append($"{hit.collider.name}({hit.distance:F1}m) ");
                }
            }

            Debug.Log(
                $"[{nameof(DungeonBossRoomDirector)}][2ショット診断]\n"
                + $"  カメラ pos={cam.transform.position} fov={cam.fieldOfView:F1} aspect={cam.aspect:F2}\n"
                + $"  ボス   足={bossFeet} 身長={introCamera.BossHeight:F2}m"
                + $" 想定着地={bossLandingPosition}\n"
                + $"  画面内 頭={(headIn ? "○" : "×")} viewport=({vHead.x:F2},{vHead.y:F2},z={vHead.z:F1})"
                + $" / 足={(feetIn ? "○" : "×")} viewport=({vFeet.x:F2},{vFeet.y:F2},z={vFeet.z:F1})\n"
                + $"  Renderer {visible}/{total} が isVisible\n"
                + $"  プレイヤー={(player != null ? player.transform.position.ToString() : "見つからず")}\n"
                + $"  遮蔽物: {(blockers.Length == 0 ? "なし" : blockers.ToString())}",
                this);
        }

        /// <summary>段取り演出のホールド。カメラが無い現場でも尺だけは同じに保つ。</summary>
        IEnumerator CoStagedHold(BossIntroCameraMove.Shot shot, float seconds)
        {
            if (introCamera != null)
                yield return introCamera.CoHold(shot, seconds);
            else if (seconds > 0f)
                yield return new WaitForSeconds(seconds);
        }

        /// <summary>段取り演出のカメラ移動。カメラが無い現場でも尺だけは同じに保つ。</summary>
        IEnumerator CoStagedMove(BossIntroCameraMove.Shot from, BossIntroCameraMove.Shot to, float seconds)
        {
            if (introCamera != null)
                yield return introCamera.CoMove(from, to, seconds);
            else if (seconds > 0f)
                yield return new WaitForSeconds(seconds);
        }

        /// <summary>
        /// 演出カメラを揺らす。揺らす先が方式によって違うので、呼び出し側から隠す。
        ///
        /// <para>
        /// 段取り演出では手続きカメラの<b>子</b>（Vcam）を揺らす。親はこちらが
        /// 毎フレーム位置を書いているので、そこに揺れを乗せると即座に潰される。
        /// 旧方式では従来どおり Rig の 2 台をまとめて揺らす。
        /// </para>
        /// </summary>
        void ShakeIntroCamera(float amplitude, float seconds, float frequency, float rotationDegrees)
        {
            if (introCamera != null)
            {
                CinematicShotShaker.ShakeTransform(
                    introCamera.ShakeTarget, amplitude, seconds, frequency, rotationDegrees);
                return;
            }

            CinematicShotShaker.Shake(
                ResolveIntroShotRig(), amplitude, seconds, frequency, rotationDegrees);
        }

        /// <summary>弱→強へ育つ揺れ（地鳴り）。揺らす先の選び方は <see cref="ShakeIntroCamera"/> と同じ。</summary>
        void RumbleIntroCamera(
            float startAmplitude, float endAmplitude, float seconds, float frequency, float rotationDegrees)
        {
            if (introCamera != null)
            {
                CinematicShotShaker.RumbleTransform(
                    introCamera.ShakeTarget,
                    startAmplitude, endAmplitude, seconds, frequency, rotationDegrees);
                return;
            }

            CinematicShotShaker.Rumble(
                ResolveIntroShotRig(), startAmplitude, endAmplitude, seconds, frequency, rotationDegrees);
        }

        void IgniteTorches(int count)
        {
            if (count <= 0 || torchSequencer == null)
                return;

            torchSequencer.IgniteNext(count);
        }

        /// <summary>
        /// 残りの松明を、引き〜2 ショットのカメラ移動が終わるまでに点け切る。
        ///
        /// <para>
        /// 間隔は残り本数から逆算する。固定間隔にすると、部屋に松明を 1 本足しただけで
        /// 点け終わりがカメラの停止より後ろへずれ、最後の 1 枚に暗い壁が残る。
        /// そこまで積み上げてきたものが、その 1 枚で台無しになる。
        /// </para>
        /// </summary>
        void BeginTorchTrickle(BossIntroStagingProfile p, float pullBackSeconds)
        {
            if (torchSequencer == null)
                return;

            int remaining = torchSequencer.RemainingCount;
            if (remaining <= 0)
                return;

            float interval = p.ResolveTorchTrickleInterval(remaining, pullBackSeconds);
            torchSequencer.IgniteRemainingOverTime(interval);

            if (p.logStaging)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 松明の連鎖を開始（残り {remaining} 本 / "
                    + $"{interval:F2} 秒間隔 = 約 {remaining * interval:F1} 秒で点灯完了）。",
                    this);
        }

        void LogBeat(BossIntroStagingProfile p, string label)
        {
            if (p == null || !p.logStaging)
                return;

            if (introCamera == null)
            {
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 段取り {label} ★演出カメラ無し（cameraTaken=false）",
                    this);
                return;
            }

            Debug.Log(
                $"[{nameof(DungeonBossRoomDirector)}] 段取り {label}\n"
                + introCamera.Describe(label, bossInstance, Camera.main),
                this);
        }

        /// <summary>
        /// 引きの絵を主人公の肩越しに置き直す。
        ///
        /// <para>
        /// 人は絶対的な大きさを目で測れないので、既知の大きさのもの（＝主人公）が
        /// 同じ画面に写って初めて「ボスが大きい」が成立する。手前に主人公、奥にボス、
        /// という前後関係を作るのが肝で、横並びにすると遠近が効かず逆に平坦になる。
        /// </para>
        /// </summary>
        void ApplyOverShoulderWideShot(CinematicShotRig rig, Transform lookTarget)
        {
            if (rig == null)
                return;

            if (encounter != null && !encounter.overShoulderWideShot)
                return;

            GameObject player = GameObject.FindGameObjectWithTag(playerTag);
            if (player == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] タグ「{playerTag}」のプレイヤーが見つからず、"
                    + " 肩越し構図をスキップしました。",
                    this);
                return;
            }

            Vector3 feet = player.transform.position;

            Vector3 target = lookTarget != null
                ? lookTarget.position
                : (bossInstance != null ? bossInstance.transform.position : bossLandingPosition);

            Vector3 forward = target - feet;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                forward = player.transform.forward;
            forward.Normalize();

            Vector3 right = Vector3.Cross(Vector3.up, forward);

            float back = encounter != null ? encounter.shoulderBackDistance : 8f;
            float side = encounter != null ? encounter.shoulderSideOffset : 2.6f;
            float height = encounter != null ? encounter.shoulderHeight : 2.2f;

            rig.PlaceWideShot(feet - (forward * back) + (right * side) + (Vector3.up * height));

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 引きの絵を肩越し構図に置き直しました"
                    + $"（主人公からボスまで {Vector3.Distance(feet, target):F1}m）。",
                    this);
        }

        /// <summary>
        /// 上空から落下させて着地させる。
        /// 落下中は NavMeshAgent を切っておく。付けたままだと毎フレーム NavMesh 上へ引き戻されて落ちない。
        /// </summary>
        /// <summary>
        /// ボスを動かすときに掴むべき Transform。
        ///
        /// <see cref="EnemyController"/> を持つ敵は Awake で
        /// 「<c>&lt;名前&gt;_MotionRoot</c>」という親を実行時に作り、自分をその子へ移す。
        /// 移動を担当するのはその親のほうなので、子の座標だけ動かしても
        /// 親が元の位置（＝生成した上空）に残り、AI が動き出した瞬間に引き戻される。
        /// 親が居ればそれを、居なければ本体を返す。
        /// </summary>
        Transform ResolveBossMoveRoot()
        {
            if (bossInstance == null)
                return null;

            Transform t = bossInstance.transform;
            Transform parent = t.parent;

            // 実行時に差し込まれた MotionRoot だけを対象にする。
            // 層のルート（bossParent）まで遡ってしまわないよう名前で判定する。
            if (parent != null && parent != bossParent && parent.name.EndsWith("_MotionRoot"))
                return parent;

            return t;
        }

        /// <summary>
        /// 演出が使う「ボスの正面」と「見た目の向き」を 1 度だけ決める。
        ///
        /// <para>
        /// この 2 つは別物である。<see cref="bossIntroFrontDirection"/> は
        /// <b>着地点から見た部屋の入口の方向</b>で、カメラの構図はすべてこれを基準に組む。
        /// <see cref="bossIntroFacing"/> はそこにプレハブ固有のズレ
        /// （<see cref="BossEncounterDefinition.bossFacingYawOffsetDegrees"/>）を足した、
        /// 見た目を向けるための回転。分けておかないと、モデルを 180° 回した瞬間に
        /// カメラまで背中側へ回り込む。
        /// </para>
        /// </summary>
        void ResolveBossIntroFacing(Transform marker)
        {
            Vector3 front = Vector3.zero;

            if (playerEntryWarpPoint != null)
            {
                front = playerEntryWarpPoint.position - bossLandingPosition;
                front.y = 0f;
            }

            // 入口マーカーが無い部屋ではマーカーの向きで代用する。
            if (front.sqrMagnitude < 1e-4f && marker != null)
            {
                front = marker.forward;
                front.y = 0f;
            }

            bossIntroFrontDirection = front.sqrMagnitude > 1e-4f ? front.normalized : Vector3.forward;

            Quaternion look = Quaternion.LookRotation(bossIntroFrontDirection, Vector3.up);
            float yawOffset = encounter != null ? encounter.bossFacingYawOffsetDegrees : 0f;

            bossIntroFacing = Mathf.Abs(yawOffset) > 0.01f
                ? look * Quaternion.AngleAxis(yawOffset, Vector3.up)
                : look;
        }

        /// <summary>
        /// 演出中のボスのポーズを更新する。<b>演出が終わるまでボスの位置と向きは director のもの。</b>
        ///
        /// <para>
        /// ボスの Transform には <c>EnemyController</c>（MotionRoot の差し込み）、Animator
        /// （WriteDefaults）、ロコモーションの同期が書き込む。演出がそこから位置や向きを
        /// <b>読もう</b>とすると必ず負ける。読まずに、決めた値を毎フレーム書く。
        /// </para>
        /// </summary>
        void SetBossIntroPose(Vector3 worldPosition)
        {
            bossIntroPosePosition = worldPosition;
            ApplyBossIntroPose();
        }

        void ApplyBossIntroPose()
        {
            if (!introPoseHeld || bossInstance == null)
                return;

            Transform body = bossInstance.transform;
            Transform moveRoot = ResolveBossMoveRoot();
            Transform posed = moveRoot != null && moveRoot != body ? moveRoot : body;

            posed.SetPositionAndRotation(bossIntroPosePosition, bossIntroFacing);

            if (posed != body)
            {
                // 本体は運動 root に重ねる。ここを畳まないと、実体だけが
                // 生成時の座標に取り残されて「演出は完璧だがボスが居ない」絵になる。
                body.localPosition = Vector3.zero;
                body.localRotation = Quaternion.identity;
            }

            // ここまでで「演出が決めた座標」に立っている。
            // その姿勢のまま足が床へ潜っていたら、潜ったぶんだけ持ち上げる。
            ApplyFootFloorLift(posed);
        }

        /// <summary>
        /// 足が床を突き抜けていたら、そのぶんだけボスを持ち上げる。
        ///
        /// <para>
        /// 着地と咆哮のクリップは腰を 0.3〜0.4m 落とすが、足はその場に置いたままではなく
        /// 一緒に下がる。床の高さが正しくても、姿勢のほうが床の下へ潜る。
        /// 戦闘中なら誰も見ないが、この演出は足元の寄りから始まる。
        /// </para>
        ///
        /// <para>
        /// 持ち上げるのは<b>一番高い足が床に触れるところまで</b>。両足を床に乗せようとすると、
        /// 開いた側の足が宙に浮く。浮いた足は目立つが、沈んだ足は床に隠れて見えない。
        /// </para>
        /// </summary>
        void ApplyFootFloorLift(Transform posed)
        {
            if (!keepBossFeetOnFloorDuringIntro || !bossFootGroundingActive || bossToeBones.Count == 0)
            {
                bossFootFloorLift = 0f;
                return;
            }

            // 一番「高い」足＝先に床へ着く足。
            float highestToe = float.NegativeInfinity;
            for (int i = 0; i < bossToeBones.Count; i++)
            {
                Transform toe = bossToeBones[i];
                if (toe == null)
                    continue;

                if (toe.position.y > highestToe)
                    highestToe = toe.position.y;
            }

            if (float.IsNegativeInfinity(highestToe))
                return;

            // つま先ボーンは足裏より少し上にある。立ちポーズで実測した差を引いて足裏に直す。
            float highestSole = highestToe - bossToeReferenceOffsetY;
            float target = Mathf.Clamp(bossIntroPosePosition.y - highestSole, 0f, footFloorLiftMax);

            // 生の値をそのまま入れるとフレームごとに跳ねる。追従させて滑らかにする。
            bossFootFloorLift = Mathf.Lerp(
                bossFootFloorLift,
                target,
                1f - Mathf.Exp(-footFloorLiftSharpness * Time.deltaTime));

            if (bossFootFloorLift <= 0.001f)
                return;

            posed.position = bossIntroPosePosition + (Vector3.up * bossFootFloorLift);
        }

        /// <summary>
        /// つま先ボーンと、立ちポーズでの「つま先 − ルート」の高さを控える。
        /// <see cref="ApplyFootFloorLift"/> の基準になる。
        /// </summary>
        void MeasureBossToeReference()
        {
            bossToeBones.Clear();
            bossToeReferenceOffsetY = 0f;
            bossFootFloorLift = 0f;
            bossFootGroundingActive = false;

            if (!keepBossFeetOnFloorDuringIntro || bossInstance == null)
                return;

            foreach (Transform t in bossInstance.GetComponentsInChildren<Transform>(true))
            {
                if (t == null)
                    continue;

                string n = t.name.ToLowerInvariant();

                // 「toe」だけを見る。foot/ankle は足首なので、床との距離の基準にならない。
                if (n.Contains("toe"))
                    bossToeBones.Add(t);
            }

            if (bossToeBones.Count == 0)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ボス '{bossInstance.name}' に"
                    + " つま先ボーン（名前に toe を含む）が見つからず、足の接地補正を行いません。",
                    this);
                return;
            }

            Transform root = ResolveBossMoveRoot() ?? bossInstance.transform;
            float highestToe = float.NegativeInfinity;

            for (int i = 0; i < bossToeBones.Count; i++)
                highestToe = Mathf.Max(highestToe, bossToeBones[i].position.y);

            bossToeReferenceOffsetY = highestToe - root.position.y;

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] つま先ボーン {bossToeBones.Count} 本、"
                    + $" 立ちポーズの基準高さ {bossToeReferenceOffsetY:F3}m を控えました。",
                    this);
        }

        void LateUpdate() => ApplyBossIntroPose();

        IEnumerator CoDropBoss()
        {
            // 落下が何回走ったかを数える診断。二重再生の切り分け用。
            _dropCallCount++;
            Debug.Log(
                $"[{nameof(DungeonBossRoomDirector)}] 落下開始 #{_dropCallCount}"
                + $" pending={bossDropPending} boss={(bossInstance == null ? "null" : bossInstance.name)}",
                this);

            bossDropPending = false;

            if (bossInstance == null || encounter == null)
                yield break;

            Vector3 groundPos = bossLandingPosition;
            Vector3 airPos = groundPos + Vector3.up * encounter.dropHeight;
            SetBossIntroPose(airPos);

            // 落下の前に、部屋が揺れて砂埃が立つ間を挟む。
            // ボスは既に上空に居るので、映り込まないようこの間だけ消しておく。
            if (encounter.dropPremonition && encounter.premonitionSeconds > 0.01f)
            {
                if (encounter.hideBossDuringPremonition)
                    HideBossRenderers();

                yield return CoDropPremonition();

                RestoreBossRenderers();
            }

            if (encounter.dropStartDelaySeconds > 0f)
                yield return new WaitForSeconds(encounter.dropStartDelaySeconds);

            // 落下中の空中姿勢へ。実際の移動はこのコルーチンが担当し、
            // アニメ側は姿勢だけを持つ（落下を二重に持たせない）。
            PlayDropPose();

            float duration = Mathf.Max(0.05f, encounter.dropSeconds);
            float power = Mathf.Clamp(encounter.dropAccelerationPower, 1f, 4f);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                // 加速させて重力っぽく見せる
                SetBossIntroPose(Vector3.Lerp(airPos, groundPos, Mathf.Pow(t, power)));
                yield return null;
            }

            SetBossIntroPose(groundPos);
            // ここでは Agent を戻さない。戻すと着地した瞬間から歩き出して、
            // 演出の残り時間でボスが画面外へ出ていく。復帰は戦闘開始時に行う。

            // 空中姿勢から地上の姿勢へ戻す。座標だけ着地させても、
            // Animator が空中姿勢のままでは「落ちてきて着地した」ようには見えない。
            ExitDropPose();

            // 生成時に実測した足裏オフセットぶんだけ詰めて、見た目の足を床に触れさせる。
            if (Mathf.Abs(bossFeetOffsetY) >= 0.005f)
            {
                bossLandingPosition = groundPos - (Vector3.up * bossFeetOffsetY);
                SetBossIntroPose(bossLandingPosition);
            }

            // ここから先は地に足が着いている前提。沈み込みの補正を有効にする。
            // 着地の瞬間だけは補正を効かせたまま入りたいので、追従の初期値を目標に合わせておく。
            bossFootGroundingActive = true;
            bossFootFloorLift = 0f;

            // 衝撃は「床」で起きる。足元合わせでルートが下がっていても、
            // VFX と揺れの基準は床のままにする。
            PlayLandingImpact(groundPos);

            if (bossIntroAudio != null)
                bossIntroAudio.OnBossIntroLanded();

            // 音と絵より先に、時間を持っていく。
            // ヒットストップは「接地の 1 フレーム目」に入らないと効かない。
            if (encounter.hitStopOnLanding && encounter.landingHitStopSeconds > 0.001f)
                CombatHitStop.Request(
                    encounter.landingHitStopSeconds,
                    encounter.landingHitStopTimeScale);

            if (encounter.landingHoldSeconds > 0f)
                yield return new WaitForSeconds(encounter.landingHoldSeconds);
        }

        /// <summary>
        /// 落下前の予兆。揺れを弱→強へ育てながら、着地予定地の周りに砂埃を撒く。
        ///
        /// <para>
        /// 揺れは <see cref="CinematicShotShaker.Rumble"/>（立ち上がり型）を使う。
        /// 着地で使う <see cref="CinematicShotShaker.Shake"/> は減衰型なので、
        /// ここで使うと「最初に一発揺れて静かになってから落ちてくる」ことになり溜めにならない。
        /// </para>
        /// </summary>
        IEnumerator CoDropPremonition()
        {
            float duration = Mathf.Max(0.05f, encounter.premonitionSeconds);

            RumbleIntroCamera(
                encounter.premonitionShakeStartAmplitude,
                encounter.premonitionShakeEndAmplitude,
                duration,
                encounter.premonitionShakeFrequency,
                encounter.premonitionShakeRotationDegrees);

            if (encounter.premonitionSfx != null && encounter.premonitionSfxVolume > 0.001f)
                GameSfx.PlayAtPoint(
                    encounter.premonitionSfx,
                    bossLandingPosition,
                    encounter.premonitionSfxVolume);

            // 自前の音響リグを持つボスは、単発の SE ではなく地響きのループを立ち上げる。
            if (bossIntroAudio != null)
                bossIntroAudio.OnBossIntroPremonition();

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 落下前の予兆を開始（{duration:F2} 秒）。", this);

            float elapsed = 0f;
            float nextDustAt = 0f;

            while (elapsed < duration)
            {
                if (elapsed >= nextDustAt)
                {
                    SpawnPremonitionDust();

                    // 落下が近いほど密にする。等間隔だと「ただ砂が出ている」だけになる。
                    float k = Mathf.Clamp01(elapsed / duration);
                    nextDustAt = elapsed + Mathf.Lerp(
                        encounter.premonitionDustIntervalStart,
                        encounter.premonitionDustIntervalEnd,
                        k);
                }

                elapsed += Time.deltaTime;
                yield return null;
            }
        }

        void SpawnPremonitionDust()
        {
            GameObject prefab = encounter.premonitionDustVfxPrefab != null
                ? encounter.premonitionDustVfxPrefab
                : encounter.landingVfxPrefab;

            if (prefab == null)
                return;

            // 円の内側に一様に散らす。半径を直接乱数にすると中心へ寄る。
            // using System; があるので UnityEngine 側だと明示する（System.Random と衝突する）。
            Vector2 disc = UnityEngine.Random.insideUnitCircle
                * Mathf.Max(0f, encounter.premonitionDustRadius);
            Vector3 pos = bossLandingPosition + new Vector3(disc.x, 0f, disc.y);

            GameObject fx = Instantiate(prefab, pos, Quaternion.identity);
            fx.transform.localScale = Vector3.one * Mathf.Max(0.01f, encounter.premonitionDustScale);
            Destroy(fx, encounter.premonitionDustLifetimeSeconds);
        }

        /// <summary>
        /// ボスの見た目だけを隠す。GameObject ごと消すと Animator が巻き戻り、
        /// 落下姿勢のトリガーが飛ぶことがあるので Renderer だけ触る。
        ///
        /// <para>
        /// 「今 有効なものだけ」を覚えて、戻すときもそれだけを戻す。
        /// 一律に true を書き戻すと、プレハブ側で意図的に切ってある Renderer
        /// （破損パーツや差し替え用のメッシュなど）まで点いてしまう。
        /// </para>
        /// </summary>
        bool HideBossRenderers()
        {
            _hiddenRenderers.Clear();

            if (bossInstance == null)
                return false;

            foreach (Renderer r in bossInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled)
                    continue;

                r.enabled = false;
                _hiddenRenderers.Add(r);
            }

            return _hiddenRenderers.Count > 0;
        }

        void RestoreBossRenderers()
        {
            foreach (Renderer r in _hiddenRenderers)
                if (r != null)
                    r.enabled = true;

            _hiddenRenderers.Clear();
        }

        /// <summary>落下開始時に空中姿勢のクリップへ切り替える。トリガーが無ければ何もしない。</summary>
        void PlayDropPose()
        {
            if (encounter == null || !encounter.HasDropTrigger || bossInstance == null)
                return;

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.runtimeAnimatorController == null)
                return;

            if (!HasAnimatorTrigger(animator, encounter.dropTriggerName))
            {
                if (logStateChanges)
                    Debug.Log(
                        $"[{nameof(DungeonBossRoomDirector)}] Animator にトリガー"
                        + $" '{encounter.dropTriggerName}' が無いので空中姿勢を飛ばします。",
                        bossInstance);
                return;
            }

            animator.SetTrigger(encounter.dropTriggerName);
        }

        /// <summary>
        /// 空中姿勢のステートから抜けて、地上の姿勢へ戻す。
        ///
        /// <para>
        /// 落下用のクリップは「落ちている最中の絵」なので、多くの場合ループもせず
        /// 出口の遷移も持たない（Majak の <c>Fall</c> は遷移 0 本の行き止まり）。
        /// トリガーを打ちっぱなしにすると、着地して座標は床にあるのに、
        /// 見た目は宙に浮いた姿勢のまま次のトリガーまで固まる。
        /// Animator 側に着地遷移を足すのが本筋だが、ボスを増やすたびに
        /// その作業を強いないよう、演出側から明示的に戻す。
        /// </para>
        /// </summary>
        void ExitDropPose()
        {
            if (encounter == null || bossInstance == null)
                return;

            string stateName = encounter.landedStateName;
            if (string.IsNullOrEmpty(stateName))
                return;

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.runtimeAnimatorController == null)
                return;

            // 打ち残しのトリガーが後から発火して、着地後に空中姿勢へ戻るのを防ぐ。
            if (!string.IsNullOrEmpty(encounter.dropTriggerName)
                && HasAnimatorTrigger(animator, encounter.dropTriggerName))
                animator.ResetTrigger(encounter.dropTriggerName);

            int hash = Animator.StringToHash(stateName);
            if (!animator.HasState(0, hash))
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] Animator に着地ステート '{stateName}' がありません。"
                    + " 空中姿勢のまま演出が続きます。"
                    + $" {nameof(BossEncounterDefinition)}.{nameof(BossEncounterDefinition.landedStateName)} を確認してください。",
                    bossInstance);
                return;
            }

            float fade = Mathf.Max(0f, encounter.landedCrossFadeSeconds);
            if (fade <= 0.001f)
                animator.Play(hash, 0, 0f);
            else
                animator.CrossFadeInFixedTime(hash, fade, 0);

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 着地姿勢 '{stateName}' へ戻しました。", bossInstance);
        }

        void PlayLandingImpact(Vector3 position)
        {
            if (encounter == null)
                return;

            if (encounter.landingVfxPrefab != null)
            {
                GameObject fx = Instantiate(encounter.landingVfxPrefab, position, Quaternion.identity);
                fx.transform.localScale = Vector3.one * Mathf.Max(0.1f, encounter.landingVfxScale);
                Destroy(fx, encounter.landingVfxLifetimeSeconds);
            }

            if (encounter.landingSfx != null && encounter.landingSfxVolume > 0.001f)
                GameSfx.PlayAtPoint(encounter.landingSfx, position, encounter.landingSfxVolume);

            if (encounter.shakeCameraOnLanding)
            {
                ShakeIntroCamera(
                    encounter.landingShakeAmplitude,
                    encounter.landingShakeSeconds,
                    encounter.landingShakeFrequency,
                    encounter.landingShakeRotationDegrees);
            }

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] ボス着地 pos={position}", this);
        }

        /// <summary>
        /// ボスに同梱した ShotRig を親から切り離し、<b>着地点</b>を基準に据え置く。
        ///
        /// <para>
        /// Rig をボスの子のままにすると、上空に出したボスと一緒にカメラも 14m 上がってしまい、
        /// 落下をカメラが並走して追いかける形になる。切り離して固定すると、
        /// 「据えたカメラのフレームにボスが落ちてくる」正しい絵になる。
        /// 注視先（lookAt）はボスの子のままなので、落ちてくるボスをカメラが追い続ける。
        /// </para>
        /// </summary>
        /// <summary>
        /// 登場演出中にカメラが見つめる先。
        ///
        /// <para>
        /// ボス本体を直接見せてはいけない。落下がある場合、演出が始まる時点で
        /// ボスはまだ <c>dropHeight</c> 分だけ上空にいる。そこを注視先にすると
        /// <b>カメラは開幕で天井の何も無い所を向き</b>、落下に合わせて下を向いていく。
        /// 「変な方向を向いて始まる」の正体はこれ。
        /// </para>
        /// <para>
        /// 代わりに着地点へ固定のアンカーを置く。カメラは最初から着地点を framing し、
        /// そこへボスが落ちてくる。<see cref="DetachIntroShotRigToLandingPoint"/> で
        /// カメラ位置を着地点基準に据えたのと対になる処理。
        /// </para>
        /// </summary>
        Transform ResolveIntroLookTarget()
        {
            // 落下しないなら本体をそのまま見ればよい（既に定位置にいる）。
            if (!bossDropPending)
                return bossInstance != null ? bossInstance.transform : BossSpawnPoint;

            if (introLookAnchor == null)
            {
                var go = new GameObject("BossIntroLookAnchor");
                RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(go, this);
                introLookAnchor = go.transform;
                // 層のルートにぶら下げる。層を抜けるときに一緒に消える。
                introLookAnchor.SetParent(bossParent != null ? bossParent : transform.parent, true);
            }

            introLookAnchor.position = bossLandingPosition + Vector3.up * ResolveIntroLookAnchorHeight();
            return introLookAnchor;
        }

        /// <summary>
        /// 着地点アンカーを置く高さ。
        ///
        /// <para>
        /// ボスに同梱した Rig が Inspector で注視先（<c>LookAtPoint</c> など）を持っているなら、
        /// その「ボスのルートから見た高さ」をそのまま使う。カメラの画角と距離は
        /// その高さを狙う前提で作られているので、ここを <see cref="introLookHeight"/> の
        /// 汎用値で上書きすると、体格の大きいボスほど頭が画面から切れる。
        /// Rig が注視先を持っていない場合だけ <see cref="introLookHeight"/> に落ちる。
        /// </para>
        /// </summary>
        float ResolveIntroLookAnchorHeight()
        {
            if (bossInstance == null)
                return introLookHeight;

            CinematicShotRig rig = ResolveIntroShotRig();
            Transform authored = rig != null ? rig.AuthoredLookAt : null;
            if (authored == null)
                return introLookHeight;

            float height = bossInstance.transform.InverseTransformPoint(authored.position).y;
            return height > 0.01f ? height : introLookHeight;
        }

        void DetachIntroShotRigToLandingPoint()
        {
            if (bossInstance == null)
                return;

            CinematicShotRig rig = bossInstance.GetComponentInChildren<CinematicShotRig>(true);
            if (rig == null || rig.transform == bossInstance.transform)
                return;

            Transform rigT = rig.transform;

            // ボスのルートから見たローカル姿勢を保ったまま、着地点基準へ据え直す。
            // 回転はヨーだけ使う。ピッチ／ロールが混ざるとカメラの高さが暴れて壁を抜ける。
            Vector3 localOffset = bossInstance.transform.InverseTransformPoint(rigT.position);
            Quaternion localRot = Quaternion.Inverse(bossInstance.transform.rotation) * rigT.rotation;
            Quaternion yaw = FlattenToYaw(bossInstance.transform.rotation);

            Transform parent = bossParent != null ? bossParent : transform.parent;
            rigT.SetParent(parent, true);
            rigT.position = bossLandingPosition + yaw * localOffset;
            rigT.rotation = yaw * localRot;

            detachedIntroRig = rigT;
        }

        /// <summary>
        /// 回転からヨー（Y軸）成分だけを取り出す。
        ///
        /// <para>
        /// シーンに手置きしたマーカーはピッチ／ロールが入っていることがある。
        /// それをそのままボスに渡すと傾いて出現し、同梱カメラも一緒に持ち上がって
        /// 壁の外へ飛ぶ。向きの情報として意味があるのはヨーだけなので、ここで落とす。
        /// </para>
        /// </summary>
        static Quaternion FlattenToYaw(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            forward.y = 0f;

            if (forward.sqrMagnitude < 1e-6f)
                return Quaternion.identity;

            return Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        /// <summary>
        /// 着地点を床の高さへ合わせる。
        ///
        /// <para>
        /// 着地点は BossSpawn マーカーの高さをそのまま使っていた。マーカーは手で置くので
        /// 床から数十 cm 浮いていることがあり、その差がそのままボスの浮きになる。
        /// </para>
        ///
        /// <para>
        /// <b>高さは床コライダで決める。NavMesh では決めない。</b>
        /// NavMesh は床の上にボクセル解像度ぶん浮いた面として焼かれる。この部屋の実測で
        /// 床コライダ y=-0.723 に対して NavMesh は y=-0.580、つまり 14cm 高い。
        /// 戦闘中は歩いているので誰も気づかないが、この演出の 1 枚目は<b>足元の寄り</b>なので、
        /// 14cm の隙間が画面いっぱいに映る。「浮いている」の正体はこれ。
        /// </para>
        ///
        /// <para>
        /// NavMesh は「そこに立てるか」の判定にだけ使い、横位置が大きく外れているときの
        /// 保険と、床コライダが見つからなかったときの代替に留める。戦闘開始時の
        /// <see cref="RestoreBossAgentAfterDrop"/> は Warp なので、渡した点から
        /// 最寄りの NavMesh へ自分で吸着する。演出の足元と戦闘の足元がズレることはない。
        /// </para>
        /// </summary>
        Vector3 SnapBossLandingToGround(Vector3 position)
        {
            if (!snapBossLandingToGround)
                return position;

            // NavMesh は球状に探すので、横へ大きく飛んだ結果は採用しない。
            bool hasNav = UnityEngine.AI.NavMesh.SamplePosition(
                position,
                out UnityEngine.AI.NavMeshHit navHit,
                landingGroundMaxDistance,
                UnityEngine.AI.NavMesh.AllAreas);

            Vector3 navFlat = hasNav ? navHit.position - position : Vector3.zero;
            navFlat.y = 0f;
            bool navUsable = hasNav && navFlat.magnitude <= 1f;

            Vector3 probe = position + (Vector3.up * landingGroundProbeHeight);
            float reach = landingGroundProbeHeight + landingGroundMaxDistance;
            RaycastHit[] hits = Physics.RaycastAll(probe, Vector3.down, reach, ~0, QueryTriggerInteraction.Ignore);

            bool found = false;
            Vector3 best = position;

            foreach (RaycastHit hit in hits)
            {
                // プレイヤーや敵の体を床と間違えない。
                if (hit.collider == null || hit.collider.CompareTag(playerTag))
                    continue;

                if (!found || hit.point.y > best.y)
                {
                    best = hit.point;
                    found = true;
                }
            }

            if (found)
            {
                // 床が NavMesh から極端に離れているときは、橋の下や床下の別階を
                // 拾っている可能性が高い。そのときだけ NavMesh を信じる。
                if (navUsable && Mathf.Abs(best.y - navHit.position.y) > 2f)
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonBossRoomDirector)}] 床コライダ y={best.y:F2} が"
                        + $" NavMesh y={navHit.position.y:F2} から 2m 以上離れています。"
                        + " 床下の別の面を拾った可能性が高いので NavMesh を採用します。",
                        this);

                    LogLandingSnap(position, navHit.position, "NavMesh（床コライダを棄却）");
                    return navHit.position;
                }

                LogLandingSnap(position, best, "床コライダ");
                return best;
            }

            if (navUsable)
            {
                LogLandingSnap(position, navHit.position, "NavMesh（床コライダなし）");
                return navHit.position;
            }

            Debug.LogWarning(
                $"[{nameof(DungeonBossRoomDirector)}] 着地点 {position} の下に床が見つからず、"
                + " マーカーの高さのまま着地させます。",
                this);

            return position;
        }

        /// <summary>
        /// MotionRoot を挟んだ後の姿勢で、Animator の「既定値」を取り直す。
        ///
        /// <para>
        /// 症状：<b>演出が終わった瞬間、ボスが生成座標（上空 9m）へ飛ぶ。</b>
        /// </para>
        ///
        /// <para>
        /// 原因：Animator は初期化時に、animate する Transform の既定値を控える。
        /// ボスは <c>Instantiate</c> の中で Animator も <c>EnemyController</c> も起動するが、
        /// Animator が控えるほうが先で、そのときボス本体はまだ部屋の子であり、
        /// <c>localPosition</c> は「上空の生成座標」そのものになっている。
        /// その直後に EnemyController が MotionRoot を差し込んで本体の local を 0 にするが、
        /// Animator が控えた既定値は上空の座標のまま残る。
        /// Write Defaults が有効なステートへ入るたびに、Animator はその古い既定値を
        /// <c>localPosition</c> へ書き戻す。演出中は <see cref="ApplyBossIntroPose"/> が
        /// 毎フレーム 0 に潰しているので表に出ないが、戦闘開始で手を離した瞬間に露呈する。
        /// </para>
        ///
        /// <para>
        /// 対処：MotionRoot が入り、本体の local が 0 になった状態で
        /// <c>Rebind()</c> を呼び、既定値をこの姿勢で取り直す。
        /// 生成直後なので、ステートが巻き戻っても失われるものは無い。
        /// </para>
        /// </summary>
        void RebindBossAnimatorAfterMotionRoot()
        {
            if (bossInstance == null)
                return;

            Transform body = bossInstance.transform;
            Transform moveRoot = ResolveBossMoveRoot();

            // MotionRoot が挟まっていないボスは、そもそもこの問題を持たない。
            if (moveRoot == null || moveRoot == body)
                return;

            body.localPosition = Vector3.zero;
            body.localRotation = Quaternion.identity;

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.isActiveAndEnabled)
                return;

            animator.Rebind();
            animator.Update(0f);

            // Rebind は既定値を取り直すだけでなく姿勢も戻すので、もう一度 0 を保証する。
            body.localPosition = Vector3.zero;
            body.localRotation = Quaternion.identity;
        }

        /// <summary>
        /// ボスの<b>着地ポーズでの</b>足裏とルート原点の差を 1 度だけ測る。
        ///
        /// <para>
        /// 床の高さを正しく取れても、それは「ルートの原点をどこへ置くか」でしかない。
        /// モデルのピボットが足裏に無ければ、その差はそのまま浮き（沈み）になる。
        /// コライダやピボットの申告ではなく、スキン適用後のメッシュを実測する。
        /// </para>
        ///
        /// <para>
        /// <b>測るのは生成直後、着地の瞬間ではない。</b>
        /// 着地の瞬間はまだ空中姿勢から着地姿勢へのクロスフェードの途中で、
        /// 足は空中の位置にある。そこで測ると空中の足を床に合わせることになり、
        /// 逆にボスが 17cm 沈む（実測）。ここでは着地ステートを 0 フレーム目で
        /// 直接評価してから測るので、クロスフェードの途中経過に左右されない。
        /// </para>
        /// </summary>
        void MeasureBossFeetOffset()
        {
            bossFeetOffsetY = 0f;

            if (bossInstance == null)
                return;

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);

            // 基準は「立って待っている姿勢」＝ Idle。着地クリップは沈み込みの途中なので
            // これを基準にすると、沈み込みぶんが常に持ち上げ量として乗ってしまう。
            //
            // Animator.Play + Update(0) は、生成した直後のこのタイミングでは反映されない
            // （バインドポーズのまま測ってしまう。Majak のバインドポーズはつま先が 0.195m、
            // Idle は 0.078m で、10cm 以上ずれる）。クリップを直接サンプルして確定させる。
            SampleBossPose(animator, idlePoseStateName);

            // つま先の基準は、着地補正を使わない場合も要る（咆哮の沈み込み対策）。
            MeasureBossToeReference();

            if (!alignBossFeetToFloorOnLanding)
                return;

            Transform root = ResolveBossMoveRoot() ?? bossInstance.transform;
            float lowest = MeasureBossLowestVisibleY();

            if (float.IsInfinity(lowest))
                return;

            float offset = lowest - root.position.y;

            if (Mathf.Abs(offset) > feetAlignMaxCorrection)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] 着地ポーズの足裏がルートから {offset:+0.00;-0.00}m ずれていますが、"
                    + $" 上限 {feetAlignMaxCorrection:F2}m を超えるので補正しません。"
                    + " ボスのプレハブのピボットか、着地ステート名を疑ってください。",
                    this);
                return;
            }

            bossFeetOffsetY = offset;

            if (logStateChanges && Mathf.Abs(offset) >= 0.005f)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 着地ポーズの足裏オフセット {offset:+0.000;-0.000}m を実測しました。"
                    + " 着地時にこのぶん詰めます。",
                    this);
        }

        /// <summary>
        /// 計測のために、指定ステートのクリップをその場でボスへ焼き付ける。
        ///
        /// <para>
        /// <c>Animator.Play</c> + <c>Update(0)</c> は「次の評価から効く」ので、
        /// 生成直後に呼んでも Transform はまだバインドポーズのまま。
        /// ここでは <c>AnimationClip.SampleAnimation</c> で直接ポーズを作る。
        /// 呼ぶのは生成時の 1 回だけなので、コストは問題にならない。
        /// </para>
        /// </summary>
        void SampleBossPose(Animator animator, string stateName)
        {
            if (animator == null || string.IsNullOrEmpty(stateName))
                return;

            RuntimeAnimatorController rac = animator.runtimeAnimatorController;
            if (rac == null)
                return;

            // ステート名とクリップ名は普通は一致しないので、両方を見る。
            AnimationClip target = null;
            foreach (AnimationClip c in rac.animationClips)
            {
                if (c == null)
                    continue;

                if (string.Equals(c.name, stateName, StringComparison.OrdinalIgnoreCase))
                {
                    target = c;
                    break;
                }

                if (target == null && c.name.IndexOf(stateName, StringComparison.OrdinalIgnoreCase) >= 0)
                    target = c;
            }

            if (target == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] 計測用のクリップ '{stateName}' が"
                    + $" ボス '{bossInstance.name}' の Animator に見つかりません。"
                    + " 足の接地補正の基準がバインドポーズになります。",
                    this);
                return;
            }

            target.SampleAnimation(animator.gameObject, 0f);
        }

        /// <summary>スキン適用後のメッシュの最下点（ワールド y）。無ければ Renderer の境界で代用する。</summary>
        float MeasureBossLowestVisibleY()
        {
            float lowest = float.PositiveInfinity;

            foreach (SkinnedMeshRenderer smr in bossInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || !smr.enabled)
                    continue;

                Mesh baked = new Mesh();
                smr.BakeMesh(baked, true);
                Vector3[] verts = baked.vertices;

                for (int i = 0; i < verts.Length; i++)
                {
                    float y = smr.transform.TransformPoint(verts[i]).y;
                    if (y < lowest)
                        lowest = y;
                }

                Destroy(baked);
            }

            if (!float.IsInfinity(lowest))
                return lowest;

            foreach (Renderer r in bossInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer)
                    continue;

                lowest = Mathf.Min(lowest, r.bounds.min.y);
            }

            return lowest;
        }

        void LogLandingSnap(Vector3 from, Vector3 to, string source)
        {
            float delta = to.y - from.y;

            if (Mathf.Abs(delta) < 0.001f || !logStateChanges)
                return;

            Debug.Log(
                $"[{nameof(DungeonBossRoomDirector)}] 着地点を {source} に合わせて"
                + $" {delta:+0.00;-0.00}m 補正しました（y {from.y:F2} → {to.y:F2}）。",
                this);
        }

        void SuspendBossAgentForDrop()
        {
            if (bossInstance == null)
                return;

            droppedAgent = bossInstance.GetComponentInChildren<UnityEngine.AI.NavMeshAgent>(true);
            if (droppedAgent != null)
                droppedAgent.enabled = false;
        }

        void RestoreBossAgentAfterDrop(Vector3 landedPosition)
        {
            if (droppedAgent == null)
                return;

            droppedAgent.enabled = true;
            if (droppedAgent.isActiveAndEnabled)
                droppedAgent.Warp(landedPosition);

            droppedAgent = null;
        }

        /// <summary>
        /// 咆哮を予約する。カメラが寄り始める頃に Animator のトリガーを打ち、SE を鳴らす。
        /// </summary>
        /// <summary>
        /// 咆哮の SE を鳴らす。<b>距離減衰なし（2D）。</b>
        ///
        /// <para>
        /// 3D で鳴らすと minDistance 1m の対数減衰に従うので、音量が距離にほぼ反比例する。
        /// 足音や剣戟には正しいが、AudioListener はカメラに付いていて、演出中のカメラは
        /// 足元から顔、引き、2 ショットへと飛び回る。同じ咆哮の音量がカットごとに変わるうえ、
        /// 引きの位置では聞こえなくなる。カットシーンの咆哮に距離感は要らない。
        /// </para>
        /// </summary>
        void PlayIntroRoarSfx()
        {
            if (encounter == null)
                return;

            if (encounter.roarSfx == null)
            {
                // 音響リグを持つボスは、そちらが前振り→無音→叫びを鳴らす。
                // ここに単発のクリップを足すと二重に吼えることになるので、空が正しい。
                if (bossIntroAudio == null)
                    Debug.LogWarning(
                        $"[{nameof(DungeonBossRoomDirector)}] ボス '{encounter.displayName}' の"
                        + $" {nameof(BossEncounterDefinition.roarSfx)} が未設定です。咆哮は無音になります。",
                        this);

                return;
            }

            if (encounter.roarSfxVolume <= 0.001f)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] {nameof(BossEncounterDefinition.roarSfxVolume)}"
                    + $" が {encounter.roarSfxVolume:F3} なので咆哮が鳴りません。",
                    this);
                return;
            }

            GameSfx.Play2D(encounter.roarSfx, encounter.roarSfxVolume);

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 咆哮 SE を再生"
                    + $" clip={encounter.roarSfx.name} vol={encounter.roarSfxVolume:F2}（2D）",
                    this);
        }

        /// <summary>
        /// 咆哮の音を、<b>アニメが吼える瞬間から逆算して</b>合図する。
        ///
        /// <para>
        /// 前振りを持つ音は合図と同時には吼えない（マジャークは 2.07 秒後）。
        /// 一方アニメが実際に口を開けるのはトリガーから
        /// <see cref="BossEncounterDefinition.roarDistortionDelaySeconds"/> 後。
        /// この差ぶんだけ音を先に出さないと、吼え終わったボスから叫び声が遅れて出る。
        /// </para>
        ///
        /// <param name="secondsUntilRoarTrigger">
        /// この呼び出しから Animator のトリガーを打つまでの秒数。
        /// 顔ショットの溜めの頭で呼ぶなら faceHoldSeconds を渡す。
        /// </param>
        /// </summary>
        void CueIntroRoarAudio(float secondsUntilRoarTrigger)
        {
            if (bossIntroAudio == null || bossRoarAudioCued || encounter == null)
                return;

            bossRoarAudioCued = true;

            // 合わせる先は「画面が歪む瞬間」ではなく「ボスが口を開ける瞬間」。
            // 歪みの遅延は演出の好みで動かす値なので、そこに音を釣ると
            // 歪みを調整するたびに声の位置まで動いてしまう。
            float voicePeak = encounter.roarVoicePeakSeconds > 0.001f
                ? encounter.roarVoicePeakSeconds
                : Mathf.Max(0f, encounter.roarDistortionDelaySeconds);

            float peakFromNow = secondsUntilRoarTrigger + voicePeak;
            float wait = peakFromNow - Mathf.Max(0f, bossIntroAudio.RoarCueLeadSeconds);

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 咆哮の音を合図"
                    + $"（叫びまで {bossIntroAudio.RoarCueLeadSeconds:F2}s、"
                    + $" アニメの吼える瞬間まで {peakFromNow:F2}s → {Mathf.Max(0f, wait):F2}s 待って開始）。",
                    this);

            if (wait <= 0.01f)
            {
                bossIntroAudio.OnBossIntroRoarCue();
                return;
            }

            StartCoroutine(CoCueRoarAudioAfter(wait));
        }

        /// <summary>
        /// 声が出る瞬間に、部屋の松明とボス自身の炎を煽る。
        ///
        /// <para>
        /// 咆哮の見せ場は「ボスが吼えた」ことではなく「吼えられた側が動いた」ことで成立する。
        /// カメラの揺れと画面の歪みは<b>観客の</b>反応で、部屋そのものは無反応のままだった。
        /// 15 本の炎が同時に煽られると、声が空間を渡ったことが画面に残る。
        /// </para>
        /// </summary>
        IEnumerator CoRoarFlameReaction()
        {
            float voicePeak = encounter.roarVoicePeakSeconds > 0.001f
                ? encounter.roarVoicePeakSeconds
                : Mathf.Max(0f, encounter.roarDistortionDelaySeconds);
            if (suppressOldRoarVfx && v4PeakDelayOverride >= 0f)
                voicePeak = v4PeakDelayOverride;

            if (voicePeak > 0f)
                yield return new WaitForSeconds(voicePeak);

            int flared = 0;
            if (torchSequencer != null)
                flared = torchSequencer.FlareAllLitTorches();

            int bossFlames = 0;
            if (bossInstance != null)
            {
                foreach (BossRoarFlameFlare flare in
                         bossInstance.GetComponentsInChildren<BossRoarFlameFlare>(true))
                {
                    flare.Flare();
                    bossFlames++;
                }
            }

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 咆哮に反応：松明 {flared} 本、"
                    + $" ボスの炎 {bossFlames} 箇所。",
                    this);
        }

        IEnumerator CoCueRoarAudioAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);

            if (bossIntroAudio != null)
                bossIntroAudio.OnBossIntroRoarCue();
        }

        void BeginIntroRoar()
        {
            // 顔ショットの頭で合図済みなら二度は出ない。
            // 段取りを使わない旧方式ではここが唯一の合図点になる。
            CueIntroRoarAudio(0f);

            if (encounter == null || !encounter.HasIntroTrigger || bossInstance == null)
                return;

            if (introRoarRoutine != null)
                StopCoroutine(introRoarRoutine);

            introRoarRoutine = StartCoroutine(CoIntroRoar());
        }

        /// <summary>
        /// 咆哮のピークに合わせて、足元に砂埃と衝撃波を出す。
        ///
        /// <para>
        /// 画面の歪みとカメラの揺れは<b>観客側</b>の反応で、部屋そのものは何も動いていない。
        /// 声が空間を押した事実は、床の砂が飛び、埃が舞い上がることでしか画面に残らない。
        /// </para>
        /// </summary>
        IEnumerator CoRoarVfx()
        {
            float delay = Mathf.Max(0f, encounter.roarVfxDelaySeconds);
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            if (encounter == null || encounter.roarVfxPrefab == null)
                yield break;

            Vector3 pos = bossLandingPosition + (Vector3.up * encounter.roarVfxHeightOffset);

            GameObject fx = Instantiate(encounter.roarVfxPrefab, pos, bossIntroFacing);
            fx.transform.localScale = Vector3.one * Mathf.Max(0.01f, encounter.roarVfxScale);
            Destroy(fx, Mathf.Max(0.1f, encounter.roarVfxLifetimeSeconds));

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 咆哮の VFX を出しました"
                    + $" prefab={encounter.roarVfxPrefab.name} pos={pos}",
                    this);
        }

        IEnumerator CoIntroRoar()
        {
            float delay = Mathf.Max(0f, encounter.introTriggerDelaySeconds);
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            if (bossInstance == null)
            {
                introRoarRoutine = null;
                yield break;
            }

            Animator animator = bossInstance.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                if (suppressIntroRoarTrigger)
                {
                    // 1 本の登場アニメ（v4）が咆哮まで含んでいる。トリガーを引くと別のクリップへ切り替わってしまう
                }
                else if (HasAnimatorTrigger(animator, encounter.introTriggerName))
                {
                    animator.SetTrigger(encounter.introTriggerName);

                    if (logStateChanges)
                        Debug.Log(
                            $"[{nameof(DungeonBossRoomDirector)}] 咆哮 '{encounter.introTriggerName}' を発火しました。",
                            this);
                }
                else
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonBossRoomDirector)}] ボス '{encounter.displayName}' の Animator に"
                        + $" トリガー '{encounter.introTriggerName}' がありません。咆哮を飛ばします。",
                        bossInstance);
                }
            }

            PlayIntroRoarSfx();

            // 揺れは歪みと尺が違う（歪みは短く鋭く、揺れは長く残す）ので別コルーチンで回す。
            // 同じコルーチンに並べると、片方の待ちがもう片方を押し出してタイミングがずれる。
            if (encounter.shakeCameraOnRoar && encounter.roarShakeAmplitude > 0.001f && Mk(MakingOfRoarLayer.Shake))
                StartCoroutine(CoRoarShake());

            // VFX も同じ理由で別コルーチン。歪みの待ちに巻き込むと、
            // 歪みを OFF にした瞬間にエフェクトのタイミングまで変わる。
            if (encounter.roarVfxPrefab != null && !suppressOldRoarVfx) // v4 は作り直したエフェクトを使う
                StartCoroutine(CoRoarVfx());

            // 部屋と本人の炎を、声が出る瞬間に煽る。
            if (Mk(MakingOfRoarLayer.FlameReaction))
                StartCoroutine(CoRoarFlameReaction());

            // 重さは時間で作る。揺れと同じ瞬間に、着地より短く浅く止める。
            if (encounter.hitStopOnRoar && encounter.roarHitStopSeconds > 0.001f)
                StartCoroutine(CoRoarHitStop());

            if (encounter.roarScreenDistortion && !suppressOldRoarVfx) // 画面全体の歪みは顔を覆うので v4 では使わない
            {
                float distortDelay = Mathf.Max(0f, encounter.roarDistortionDelaySeconds);
                if (distortDelay > 0f)
                    yield return new WaitForSeconds(distortDelay);

                RogueAI.ScreenEffects.BossRoarDistortion distortion =
                    RogueAI.ScreenEffects.BossRoarDistortion.Instance;

                if (distortion != null)
                {
                    distortion.Roar(encounter.roarDistortionScale);

                    if (logStateChanges)
                        Debug.Log(
                            $"[{nameof(DungeonBossRoomDirector)}] 咆哮の画面歪みを再生しました。",
                            this);
                }
                else
                {
                    Debug.LogWarning(
                        $"[{nameof(DungeonBossRoomDirector)}] BossRoarDistortion がシーンにありません。"
                        + " 画面歪みを飛ばします。",
                        this);
                }
            }

            introRoarRoutine = null;
        }

        /// <summary>
        /// 咆哮のピークでカメラを揺らす。着地の揺れと同じ <see cref="CinematicShotShaker"/> を使う。
        ///
        /// <para>
        /// 以前は「声が続くあいだ低く長く残す」設定（0.14m / 1.1秒 / 17Hz）だったが、
        /// 振幅も回転も着地の6割で尺だけ倍という配分は、衝撃ではなく<b>ふらつき</b>に読める。
        /// 咆哮も一発の打撃として扱い、着地と同じか少し上の振幅を短く入れる。
        /// 長く残したいのは揺れではなく歪みと砂埃のほう。
        /// </para>
        /// </summary>
        /// <summary>
        /// 咆哮のピークで時間を止める。
        ///
        /// <para>
        /// 着地のヒットストップと違い、こちらは接地フレームのような「絶対に外せない1フレーム」が無い。
        /// 代わりに声が最大になる瞬間へ置く。<see cref="CoRoarShake"/> と同じ待ちを別に持たせてあるのは、
        /// 揺れだけ／止めだけを切って比べられるようにするため。
        /// </para>
        ///
        /// <para>
        /// <see cref="CombatHitStop"/> は timeScale を触るので、待ちは
        /// <see cref="WaitForSecondsRealtime"/> で数える。<see cref="WaitForSeconds"/> だと、
        /// 直前に別のヒットストップが入っていたときに待ちまで引き伸ばされる。
        /// </para>
        /// </summary>
        IEnumerator CoRoarHitStop()
        {
            float delay = Mathf.Max(0f, encounter.roarHitStopDelaySeconds);
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            if (bossInstance == null)
                yield break;

            CombatHitStop.Request(
                encounter.roarHitStopSeconds,
                encounter.roarHitStopTimeScale);

            if (logStateChanges)
                Debug.Log(
                    $"[{nameof(DungeonBossRoomDirector)}] 咆哮のヒットストップ"
                    + $"（{encounter.roarHitStopSeconds:F2}s / timeScale {encounter.roarHitStopTimeScale:F2}）。",
                    this);
        }

        IEnumerator CoRoarShake()
        {
            float delay = Mathf.Max(0f, encounter.roarShakeDelaySeconds);
            // v4 の作り直したエフェクトでは、揺れを声の山（クリップの中で口が開き切るコマ）に揃える
            if (suppressOldRoarVfx && v4PeakDelayOverride >= 0f)
                delay = v4PeakDelayOverride;
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            if (bossInstance == null)
                yield break;

            ShakeIntroCamera(
                encounter.roarShakeAmplitude,
                encounter.roarShakeSeconds,
                encounter.roarShakeFrequency,
                encounter.roarShakeRotationDegrees);

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] 咆哮のカメラ揺れを再生しました。", this);
        }

        static bool HasAnimatorTrigger(Animator animator, string triggerName)
        {
            if (animator == null || string.IsNullOrEmpty(triggerName))
                return false;

            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// ボス撃破時の後始末。Phase 3 でボスの Health.OnDeath から呼ぶ。
        /// </summary>
        public void NotifyBossDefeated()
        {
            if (state == BossRoomState.Cleared)
                return;

            // このランで倒したボスとして記録し、次のボス層での抽選の重みを下げる。
            if (encounter != null && !string.IsNullOrEmpty(encounter.bossId))
            {
                DungeonRunController run = FindFirstObjectByType<DungeonRunController>(FindObjectsInactive.Include);
                if (run != null)
                    run.NotifyBossDefeatedForCatalog(encounter.bossId);
            }

            SetState(BossRoomState.Cleared);

            if (ringBarrier != null)
                ringBarrier.SetSealed(false);

            if (exitRoot != null)
                exitRoot.SetActive(true);

            if (ascendGatePrefab != null && ascendGateInstance == null && ascendGateRoutine == null)
                ascendGateRoutine = StartCoroutine(CoSpawnAscendGateAfterDelay());

            OnBossDefeated?.Invoke();
            QuestSignals.Raise(QuestSignalTypes.BossDefeated);
            // EnemyCombatVitality を持たないボスは AnyEnemyDied に乗らないので、ここで数える（二重計上を避ける）。
            if (bossInstance != null && bossInstance.GetComponentInChildren<EnemyCombatVitality>(true) == null)
            {
                LifeRunCounters.AddBossDefeated();
                SlotLifetimeStatsRecorder.AddBossDefeated();
            }

            // 塔の頂（10 層）の登頂回数。層番号は 1 始まり。
            // ボスが居ない・消えた時の救済（倒していない）では数えない
            if (RunGoal.Depth >= 0 && BossClearCard.IsTowerTop(RunGoal.Depth + 1)
                && hookedBossHealth != null && hookedBossHealth.IsDead)
                SlotLifetimeStatsRecorder.AddTowerClear();

            BossClearCard.Notify(RunGoal.Depth);   // 撃破の結果カード
        }

        IEnumerator CoSpawnAscendGateAfterDelay()
        {
            if (ascendGateDelaySeconds > 0f)
                yield return new WaitForSeconds(ascendGateDelaySeconds);

            SpawnAscendGate();
            ascendGateRoutine = null;
        }

        /// <summary>
        /// 次の層へ進むゲートを <see cref="AscendGateSpawnPoint"/> に生やす。
        /// Prefab 側の <see cref="AscendGateAppearGrow"/> が「小さく生まれて原寸まで育つ」演出を担当する。
        /// </summary>
        public GameObject SpawnAscendGate()
        {
            if (ascendGateInstance != null)
                return ascendGateInstance;

            if (ascendGatePrefab == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] 出口ゲート Prefab が未設定です。生成をスキップします。",
                    this);
                return null;
            }

            Transform marker = AscendGateSpawnPoint;
            Transform parent = bossParent != null ? bossParent : transform.parent;
            ascendGateInstance = Instantiate(ascendGatePrefab, marker.position, marker.rotation, parent);

            // 手置きゲートと同じ Prefab を使い回すので、成長演出はここで明示的に起動する。
            var grow = ascendGateInstance.GetComponentInChildren<AscendGateAppearGrow>(true);
            if (grow != null)
                grow.Play();
            else
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ゲート Prefab に {nameof(AscendGateAppearGrow)} が無く、"
                    + " 出現演出なしでいきなり原寸で出ます。",
                    ascendGateInstance);

            WireAscendGate(ascendGateInstance);

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] 出口ゲート生成 pos={marker.position}", this);

            return ascendGateInstance;
        }

        /// <summary>
        /// 生成したゲートを層の進行系へ接続する。
        /// <see cref="FloorAscendGateInteractable"/> は runController と gateModule が揃って初めて反応する。
        /// </summary>
        void WireAscendGate(GameObject gate)
        {
            if (gate == null)
                return;

            var interactables = gate.GetComponentsInChildren<FloorAscendGateInteractable>(true);
            if (interactables.Length == 0)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ゲート Prefab に {nameof(FloorAscendGateInteractable)} がありません。",
                    gate);
                return;
            }

            DungeonRunController controller = DungeonRunController.FindActive();

            // 通過演出は gateModule.transform を基準に再生される。
            // 層のモジュール（start 等）を渡すと演出が別の部屋で始まってしまうので、
            // 生成したゲート自身へ「実行時だけ」モジュールを付けてアンカーにする。
            // Prefab 資産には付けない（手置きゲートが余計なモジュールとして数えられるのを避けるため）。
            DungeonModule module = ascendGateModuleOverride;
            if (module == null)
                module = gate.GetComponent<DungeonModule>();
            if (module == null)
            {
                module = gate.AddComponent<DungeonModule>();
                module.kind = ModuleKind.Stair;
            }

            if (controller == null || module == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ゲートの結線に失敗しました。"
                    + $" runController={(controller != null ? "OK" : "null")}"
                    + $" gateModule={(module != null ? module.name : "null")}",
                    gate);
                return;
            }

            int depth = controller.CurrentDepth;
            for (int i = 0; i < interactables.Length; i++)
                interactables[i].Initialize(controller, module, depth);
        }

        /// <summary>
        /// プレイヤーを <see cref="playerEntryWarpPoint"/> へ移動させる。
        /// <see cref="CharacterController"/> は有効なままだと座標の書き換えを打ち消すので、
        /// 一時的に無効化してから位置を書き、すぐ戻す。
        /// </summary>
        void WarpPlayerToEntryPoint()
        {
            if (playerEntryWarpPoint == null)
                return;

            GameObject player = GameObject.FindGameObjectWithTag(playerTag);
            if (player == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] タグ「{playerTag}」のプレイヤーが見つからず、位置補正をスキップしました。",
                    this);
                return;
            }

            Transform t = player.transform;
            var controller = player.GetComponent<CharacterController>();
            var body = player.GetComponent<Rigidbody>();

            bool controllerWasEnabled = controller != null && controller.enabled;
            if (controllerWasEnabled)
                controller.enabled = false;

            if (body != null && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            t.position = playerEntryWarpPoint.position;
            if (alignPlayerRotationOnWarp)
                t.rotation = playerEntryWarpPoint.rotation;

            if (controllerWasEnabled)
                controller.enabled = true;

            Physics.SyncTransforms();

            // ワープでプレイヤーの位置と向きを変えたので、追従カメラの yaw も作り直す。
            // これをしないとカメラが旧 yaw のまま残り、プレイヤーの正面に回り込んで
            // 「逆向きにスポーンした」ように見える。
            if (alignPlayerRotationOnWarp)
            {
                // Include にすると PersistentBootstrap 側の「無効な複製 Main Camera」を先に掴んでしまい、
                // 実際に映っている DungeonScene のカメラは動かないまま置き去りになる。
                // （プレイヤーだけ 30m 以上ワープするので、カメラが遠景に取り残されて
                //   ボスも部屋も画面に入らなくなる。）
                // 映っているカメラだけを対象にする。
                ThirdPersonFollowCamera followCamera =
                    FindFirstObjectByType<ThirdPersonFollowCamera>(FindObjectsInactive.Exclude);
                if (followCamera != null)
                    followCamera.SnapBehindTargetImmediate();
            }

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] プレイヤーを {playerEntryWarpPoint.position} へ移動しました。", this);
        }

        void OnDisable()
        {
            // 演出の途中でシーンが落ちても HUD が消えたままにならないようにする。
            if (state == BossRoomState.Intro)
                GameplayHudVisibility.ShowImmediate();

            // 同じ理由で操作も必ず返す。コルーチンごと止まると finally は走らないので、
            // ここを省くと層の破棄と演出が重なったときに操作不能のまま復帰する。
            EndPlayerIntroLock();

            // ロードホールドも同じ理由で必ず返す。EnterLoadHold は
            // PlayerInputModeState.SetEntryLoadingBlock(true) を握っており、
            // static なのでビルドではプロセスが生きている限り残る。
            // 返し忘れるとタイトルへ戻るまで一切操作できなくなる。
            ReleaseIntroLoadHold();
        }

        /// <summary>
        /// 登場演出のあいだ握っていたロードホールドを返す。二重解放しない。
        /// コルーチンが GameObject ごと止められると finally は走らないので、
        /// <see cref="OnDisable"/> からも必ず通す。
        /// </summary>
        void ReleaseIntroLoadHold()
        {
            if (!introLoadHoldHeld)
                return;

            introLoadHoldHeld = false;
            WorldSimulationPause.ExitLoadHold();
        }

        /// <summary>
        /// 戦闘中の「倒せる相手が居ない」を拾い直す。
        ///
        /// リングバリアは入室で無条件に閉じるのに、開くのは
        /// <see cref="NotifyBossDefeated"/> ＝ ボスの <c>Health.OnDeath</c> だけ。
        /// ボスの抽選が外れて生成されなかった場合や、死亡イベントを通らずに
        /// ボスが消えた場合、部屋に敵が居ないのに封鎖だけが残り、
        /// 出口ゲートも出ないので永久に閉じ込められる。
        /// </summary>
        void Update()
        {
            if (state != BossRoomState.Battle)
                return;

            if (Time.time < nextBossWatchdogAt)
                return;

            nextBossWatchdogAt = Time.time + BossWatchdogInterval;

            // 撃破イベントを取りこぼした（購読が外れた・OnDeath が飛ばなかった）。
            if (hookedBossHealth != null && hookedBossHealth.IsDead)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] ボスは死亡済みなのに撃破通知が来ていません。"
                    + " 封鎖を解除します。",
                    this);
                NotifyBossDefeated();
                return;
            }

            // このディレクタが生成するはずのボスが存在しない。
            if (spawnBossOnEncounter && bossInstance == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomDirector)}] 戦うべきボスが居ません（生成失敗 or 消滅）。"
                    + " 閉じ込めを避けるため封鎖を解除します。",
                    this);
                NotifyBossDefeated();
            }
        }

        void SetState(BossRoomState next)
        {
            if (state == next)
                return;

            BossRoomState prev = state;
            state = next;

            // 登場演出の間は HUD を退かせる。戻すのはフェードイン。
            // Intro から抜ける経路（戦闘開始・タイムアウト・中断）すべてをここで拾う。
            if (hideHudDuringIntro)
            {
                if (next == BossRoomState.Intro)
                    GameplayHudVisibility.HideImmediate();
                else if (prev == BossRoomState.Intro)
                    GameplayHudVisibility.FadeIn();
            }

            if (logStateChanges)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] 状態 {prev} → {next}", this);
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (bossSpawnPoint != null)
            {
                Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.9f);
                Gizmos.DrawWireSphere(bossSpawnPoint.position, 1.2f);
                Gizmos.DrawLine(bossSpawnPoint.position, bossSpawnPoint.position + (Vector3.up * 3f));
            }

            if (playerEntryWarpPoint != null)
            {
                Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.9f);
                Gizmos.DrawWireSphere(playerEntryWarpPoint.position, 0.6f);
                Gizmos.DrawLine(
                    playerEntryWarpPoint.position,
                    playerEntryWarpPoint.position + (playerEntryWarpPoint.forward * 2f));
            }

            if (ascendGateSpawnPoint != null)
            {
                Gizmos.color = new Color(0.35f, 0.8f, 1f, 0.9f);
                Gizmos.DrawWireCube(
                    ascendGateSpawnPoint.position + (Vector3.up * 1.2f),
                    new Vector3(2.4f, 2.4f, 0.6f));
                Gizmos.DrawLine(
                    ascendGateSpawnPoint.position,
                    ascendGateSpawnPoint.position + (ascendGateSpawnPoint.forward * 2f));
            }

            if (bossDropOrigin != null && bossSpawnPoint != null)
            {
                Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.7f);
                Gizmos.DrawLine(bossDropOrigin.position, bossSpawnPoint.position);
                Gizmos.DrawWireSphere(bossDropOrigin.position, 0.8f);
            }
        }
#endif
    }
}
