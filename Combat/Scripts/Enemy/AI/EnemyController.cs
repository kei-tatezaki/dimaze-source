using UnityEngine;

/// <summary>
/// 敵の基本行動（プレイヤー追従・Animator 攻撃送出など）。追従は <c>LateUpdate</c> 1 箇所に統一。
/// </summary>
/// <remarks>
/// 追従（移動/回転）を <c>LateUpdate</c> 1箇所に統一し、Animator と同一 Transform を奪い合わない構成にする。
/// Animator がルート姿勢を書き戻す場合は、非アニメの親（MotionRoot）を自動生成し、その親だけを動かす。
/// </remarks>
[DisallowMultipleComponent]
[DefaultExecutionOrder(32767)]
public partial class EnemyController : MonoBehaviour
{
    /// <summary>
    /// 原因切り分け用。ON の間、シーン内すべての <see cref="EnemyController"/> が LateUpdate の追従（移動・向き・歩行アニメ更新）をスキップする。
    /// デバッガや一時スクリプトから <c>EnemyController.DebugGlobalBisectDisableChase = true;</c> で設定する。
    /// </summary>
    public static bool DebugGlobalBisectDisableChase { get; set; }

    [Header("Target")]
    [SerializeField] Transform playerTarget;
    [Tooltip("付いていれば、警戒コライダー内かつ攻撃範囲外で直進の代わりに周方向移動する。")]
    [SerializeField] EnemyAlertOrbitMovement alertOrbitMovement;
    [Tooltip("付いていれば、接敵（Engagement）に入るまで追従移動しない。警戒は脳側の Alert。")]
    [SerializeField] EnemyEngagementBrain engagementBrain;

    [Header("Chase")]
    [Tooltip("ON のとき LateUpdate で追従移動・プレイヤー向き・歩行アニメを更新する。OFF は移動方向の追従を止める（向きのみは facePlayerWhenMovementHeld）。別系統の移動と同時に ON にすると位置が二重になることがあります。同一オブジェクトに EnemyNavMeshSimpleTwinDriver が有効なときは Nav 追跡に任せ、こちらの並進は自動で無効扱いになる。")]
    public bool chasePlayer = true;
    [Tooltip("0 なら無制限。正の値なら、この XZ 距離より外では追従移動しない（索敵は円で切る）。")]
    [SerializeField, Min(0f)] float maxChaseDistance = 0f;
    [Tooltip("ON のとき、自身または子に Enemy Vision Sensor がある場合、PlayerVisibleNow が false の間は直進追従・警戒周回の並進をしない（視界外から寄るのを防ぐ）。センサーが無い敵では従来どおり。")]
    [SerializeField] bool requireEnemyVisionForChaseMovement = true;
    [SerializeField, Min(0f)] public float moveSpeed = 2.2f;
    [Tooltip("直進追従がこれより近づかない XZ 距離（m）。0 に近いと従来どおり minApproachPadding まで詰める。攻撃射程の既定にも使う。")]
    [SerializeField, Min(0f)] public float stopDistance = 1.7f;
    [Tooltip("OFF のとき LateUpdate でプレイヤー方向への回転を行わない。")]
    [SerializeField] bool facePlayer = true;
    [Tooltip("CombatAI 無しのときのみ有効。CombatAI がある敵は射程内で chase を切ったあと向きをいじらない（攻撃アニメと競合させない）。")]
    [SerializeField] bool facePlayerWhenMovementHeld = true;
    [Tooltip("検証用: ON の間は座標移動のみ行い、回転・アニメ更新を止める。通常は OFF（プレイヤーの方を向く）。")]
    [SerializeField] bool movePositionOnly = false;
    [SerializeField, Min(0f)] float turnSpeed = 540f;

    /// <summary>接敵・追跡時の Yaw 上限（度/秒）。<see cref="EnemyNavMeshSimpleTwinDriver"/> から参照。</summary>
    public float ChaseTurnSpeedDegreesPerSecond => Mathf.Max(0f, turnSpeed);
    [Header("Facing vs Attack")]
    [Tooltip("攻撃ステート／パリィテレグラフ／パリィ窓の間は LateUpdate でプレイヤー向きを上書きしない。アニメの根回転・フリーズした_pose と競合して逆を向くのを防ぐ。")]
    [SerializeField] bool suppressChaseFacingDuringEnemyCombatAnimator = true;
    [SerializeField, Min(0)] int attackFacingAnimatorLayer = 0;
    [SerializeField] string attackFacingStateTag = "Attack";
    [SerializeField] string attackFacingClipKeyword = "attack";
    [Tooltip("ON のとき、攻撃ステート（Attack タグ／クリップ名 keyword）中は追従の平行移動を行わない。攻撃中に体がずれて近接が連続ヒットしやすいのを防ぐ。")]
    [SerializeField] bool freezeChaseTranslationDuringEnemyAttack = true;

    [Header("Chase locomotion gate")]
    [Tooltip("ON のとき、追跡移動・プレイヤー向き・警戒周回は Base 等のクリップ名が Idle/Walk（＋任意で Run）のときだけ（ダウン／死亡／走り中の追跡暴走を防ぐ）。Walk を追わせたくないときは Walk Substring を空に。")]
    [SerializeField] bool requireIdleWalkRunLocomotionForChaseMovement = true;
    [Tooltip("OFF のとき Run クリップ名はロコモ判定に含めない（Idle+Walk のみで追従可＝走り中は追わない）。")]
    [SerializeField] bool chaseLocomotionIncludeRunInGate = false;
    [SerializeField, Min(0)] int chaseLocomotionAnimatorLayer = 0;
    [SerializeField] string chaseLocomotionIdleSubstring = "idle";
    [SerializeField] string chaseLocomotionWalkSubstring = "walk";
    [SerializeField] string chaseLocomotionRunSubstring = "run";

    [Header("Attack (Simple)")]
    [Tooltip("ON のとき、attackRange 内に入ったら一定間隔で Attack Trigger を送る。")]
    [SerializeField] bool attackWhenInRange = true;
    [SerializeField] Animator attackAnimator;
    [SerializeField] string attackTriggerName = "Attack";
    [Tooltip("ON のとき、ロコモーション層のクリップ名が Idle / Walk / Run のいずれかのときだけ Attack トリガーを送る（ノックバック起き上がり中の誤爆防止）。")]
    [SerializeField] bool requireIdleOrWalkLocomotionForSimpleAttackTrigger = true;
    [SerializeField, Min(0)] int simpleAttackLocomotionClipLayer = 0;
    [SerializeField] string simpleAttackLocomotionIdleSubstring = "idle";
    [SerializeField] string simpleAttackLocomotionWalkSubstring = "walk";
    [SerializeField] string simpleAttackLocomotionRunSubstring = "run";
    [Tooltip("パリィモード中でない通常攻撃（Attack トリガー）のあと、この秒数は追従移動と射程内自律攻撃を行わない（Unscaled）。0 で無効。")]
    [SerializeField, Min(0f)] float holdChaseSecondsAfterNonParryAttack = 0f;
    [Tooltip("攻撃が発動する距離。0 以下なら stopDistance を流用。stopDistance より少し大きめにすると、止まりつつ振り回す感じになる。シーン／プレハブに置いた値をそのまま使う（実行時に書き換えない）。")]
    [SerializeField, Min(0f)] public float attackRange = 2.0f;
    [Tooltip("攻撃トリガー発火時にもログを出す。多数の敵で ON にするとラグの原因になるので普段は OFF。")]
    [SerializeField] bool verboseAttackLog = false;
    [Tooltip("モデルの正面が world forward とズレている場合の補正（度）。Orc が後ろ向き追従するなら 180 を推奨。")]
    [SerializeField] float facingYawOffsetDegrees = 0f;
    [Tooltip("開始直後のプレイヤースポーン/テレポート直後に追従が走って寄り付くのを避けたい場合の遅延（秒, unscaled）。0で無効。")]
    [SerializeField, Min(0f)] float chaseStartDelaySeconds = 0f;
    [Tooltip("有効時、開始直後の数フレームは追従処理を呼ばない（初期スポーン補正と衝突解決の安定待ち）。")]
    [SerializeField] bool deferChaseForInitialFrames = false;
    [SerializeField, Min(0)] int initialDeferredChaseFrames = 0;
    [Tooltip("ロード直後などで deltaTime が跳ねたフレームに 1フレーム瞬間移動しないよう、追従で使う dt の上限（秒）。")]
    [SerializeField, Min(0f)] float chaseDeltaTimeClampSeconds = 0.05f;
    [Tooltip("原因切り分け用。ON で MotionRoot/CC などの複雑経路を使わず、Transform を一定速度で追従させる最小実装に固定する。")]
    [SerializeField] bool forceSimpleTransformChase = true;
    [Tooltip("forceSimpleTransformChase 中は Animator の root 書き戻しを止めるため Animator を無効化する。")]
    [SerializeField] bool disableAnimatorWhileSimpleChase = true;
    [Tooltip("追従中に歩行モーションを再生する。新しい敵では既定 ON。Orc など root 書き戻しと干渉する敵で問題が出るときだけ OFF。")]
    [SerializeField] bool animateWalkWhileChasing = true;
    [Tooltip("追従が触るルートを Animator の Transform に固定する（別骨/別Rootを触らない）。")]
    [SerializeField] bool useAnimatorTransformAsSingleSharedRoot = false;
    [Tooltip("MotionRoot 構成のとき、子（見た目側）の localRotation を毎フレーム identity に強制する。Animator のクリップが root bone の localRotation を上書きして「見た目が回らない」問題への対策。")]
    [SerializeField] bool keepChildLocalRotationIdentityWhileChasing = true;
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMotionSpeedParam = "MotionSpeed";
    [SerializeField] string animatorMoveParam = "Move";
    [SerializeField, Min(0f)] float animatorSpeedScale = 2f;
    [SerializeField, Min(0f)] float animatorMoveSpeedSmoothing = 12f;
    [SerializeField, Min(0.01f)] float animatorMotionSpeedValue = 1f;
    [Header("Movement（Playerと同じ土台）")]
    [Tooltip("ON のとき移動は CharacterController.Move で行う（プレイヤーと同じ方式）。推奨。")]
    [SerializeField] bool useCharacterControllerMove = true;
    [Tooltip("未設定なら moveRoot 上の CharacterController を探す。MotionRoot を生成した場合はそこへ自動で付与する。")]
    [SerializeField] CharacterController characterController;
    [Tooltip("CC 運用時、同一 GameObject 上の CapsuleCollider を無効化して二重衝突を避ける。")]
    [SerializeField] bool disableCapsuleColliderWhenUsingCharacterController = true;
    [Tooltip("CC 運用で移動ルートに Rigidbody が付いているときキネマティック化する（物理巻き戻し防止）。")]
    [SerializeField] bool forceKinematicRigidbodyWhileChasing = true;
    [Tooltip("MotionRoot の子で forceSimpleTransformChase するとき、このオブジェクトの Rigidbody を破棄する。親を Transform で動かすのに子が Dynamic だと物理が別座標を書き、ギズモと見た目が離れる根因になる。")]
    [SerializeField] bool removeRigidbodyOnChaseHostUnderMotionRoot = true;
    [Tooltip("移動・回転の基準。空なら本オブジェクトの transform（敵ルート）を使う。")]
    [SerializeField] Transform moveRootOverride;
    [Tooltip("プレイヤー方向へ向ける回転の対象。空なら移動ルートと同じ Transform を使う。")]
    [SerializeField] Transform facingRootOverride;
    [Tooltip("Animator が Transform を毎フレーム書き戻す場合、上位に非アニメの親(MotionRoot)を自動生成してそこを動かす。")]
    [SerializeField] bool autoCreateNonAnimatedMotionRootIfAnimatorResetsTransform = true;
    [Tooltip("Prefab のルート自体が Y=180° で保存されていて、そのままだと見た目が常に逆向きになる敵だけ ON にする。" +
             " MotionRoot を作るときに 180° を子の local から取り除く。" +
             " 通常の Prefab（ルート 0°）で ON にすると生成時の向きが 180° ずれるので触らないこと。")]
    [SerializeField] bool prefabRootIsYaw180 = false;
    [Header("Debug")]
    [Tooltip("シーン上の矢印/マーカー等。指定すると、この Transform の forward(青軸) が常にプレイヤー方向を向くように更新する。")]
    [SerializeField] Transform debugForwardArrow;
    [Tooltip("前フレームに EnemyController が確定した姿勢と、次フレーム開始時の実姿勢を比較し、外部上書きを検出してログ出力する。多数の敵で ON にすると LogWarning スパムでラグるので普段は OFF。")]
    [SerializeField] bool debugDetectExternalTransformOverwrite = false;
    [SerializeField, Min(0f)] float externalOverwritePositionEpsilon = 0.02f;
    [SerializeField, Min(0f)] float externalOverwriteAngleEpsilonDeg = 2f;
    [Tooltip("ON のとき、敵が出現するたびに verboseChaseLog/verboseAttackLog/debugDetectExternalTransformOverwrite を強制 OFF にする。シーンに古い ON 値が保存されていてもラグらないための保険。普段 ON 推奨。")]
    [SerializeField] bool forceDisableVerboseLogsAtAwake = true;
    [Tooltip("ON のとき、追従の判定状況（プレイヤー解決有無・距離・移動量など）を一定間隔で Console に出力する。動かないときの切り分け用。多数の敵で ON にするとラグの原因になるので普段は OFF。")]
    [SerializeField] bool verboseChaseLog = false;
    [SerializeField, Min(0.1f)] float verboseChaseLogIntervalSeconds = 0.5f;
    [Tooltip("ON のとき、追従平行移動が実際に進んだフレームごとに Orbit/Direct と距離をログ（検証用敵1体向け）。")]
    [SerializeField] bool debugLogChaseTranslationApply;
    [Tooltip("ON のとき、追従平行移動ブロックの Push/Pop と深度をログ（旧 EnemyLocomotionCoordinator と同じ）。")]
    [SerializeField] bool debugLogChaseTranslationGateEvents;
    [Tooltip("ON のとき、Pop で深度が既に 0 のときに警告する。")]
    [SerializeField] bool debugWarnChaseTranslationPopWhenAlreadyUnlocked;
    [Tooltip("原因切り分け: ON の間、この敵だけ LateUpdate の追従を止める。シーン全体はコードで DebugGlobalBisectDisableChase = true。")]
    [SerializeField] bool debugBisectDisableChaseThisEnemy;
    float nextVerboseChaseLogUnscaledTime;

    float chaseEnableUnscaledTime;
    int deferredChaseFramesRemaining;
    bool hasExpectedTransformSnapshot;
    Vector3 expectedMoveRootPosition;
    Quaternion expectedFacingRootRotation = Quaternion.identity;
    Animator enemyAnimator;
    bool enemyAnimatorWasEnabledBeforeSimpleChase;
    bool disabledAnimatorBySimpleChase;
    int animIdSpeed;
    int animIdMotionSpeed;
    int animIdMove;
    bool hasAnimSpeedParam;
    bool hasAnimMotionSpeedParam;
    bool hasAnimMoveParam;
    float animMoveSpeedSmoothed;
    float chaseHoldUntilUnscaled;
    int programmaticChaseTranslationBlockDepth;
    Health _healthForDeathGuard;
    EnemyNavMeshVisionChase _navMeshVisionChaseLocomotionOwner;
    EnemyNavMeshSimpleTwinDriver _navMeshSimpleTwinDriver;
    EnemyVisionSensor _chaseVisionGate;
    /// <summary>
    /// 通常の Attack トリガーが出たあと、追従移動を止める秒数を延長する（<see cref="holdChaseSecondsAfterNonParryAttack"/>）。
    /// </summary>
    public void RegisterNonParryAttackMovementHold()
    {
        if (holdChaseSecondsAfterNonParryAttack <= 0f)
            return;
        float until = Time.unscaledTime + holdChaseSecondsAfterNonParryAttack;
        if (until > chaseHoldUntilUnscaled)
            chaseHoldUntilUnscaled = until;
    }

    /// <summary>
    /// ノックダウン剣ヒット後の復帰など、外部演出で追従を再開したいときに通常攻撃後ホールドを打ち切る。
    /// </summary>
    public void ClearNonParryAttackMovementHold()
    {
        chaseHoldUntilUnscaled = 0f;
    }

    /// <summary>
    /// パリィ側のノック演出などが <see cref="CharacterController"/> を動かす間、追従の平行移動だけを止める（同一フレーム二重 Move の抑止）。
    /// </summary>
    public void BeginChaseTranslationExternalLock(string reason = null)
    {
        PushChaseTranslationBlock(reason);
    }

    public void EndChaseTranslationExternalLock(string reason = null)
    {
        PopChaseTranslationBlock(reason);
    }

    bool IsChaseTranslationExternallyLocked() => programmaticChaseTranslationBlockDepth > 0;

    void PushChaseTranslationBlock(string reason)
    {
        programmaticChaseTranslationBlockDepth++;
        if (debugLogChaseTranslationGateEvents)
        {
            Debug.Log(
                $"[EnemyLocomotionGate] {name} Push → depth={programmaticChaseTranslationBlockDepth} " +
                $"reason={reason ?? "-"} frame={Time.frameCount} ut={Time.unscaledTime:F3}",
                this);
        }
    }

    void PopChaseTranslationBlock(string reason)
    {
        if (programmaticChaseTranslationBlockDepth <= 0)
        {
            if (debugWarnChaseTranslationPopWhenAlreadyUnlocked || debugLogChaseTranslationGateEvents)
            {
                Debug.LogWarning(
                    $"[EnemyLocomotionGate] {name} Pop ignored (already 0) reason={reason ?? "-"} frame={Time.frameCount}",
                    this);
            }
            return;
        }

        programmaticChaseTranslationBlockDepth--;
        if (debugLogChaseTranslationGateEvents)
        {
            Debug.Log(
                $"[EnemyLocomotionGate] {name} Pop → depth={programmaticChaseTranslationBlockDepth} " +
                $"reason={reason ?? "-"} frame={Time.frameCount} ut={Time.unscaledTime:F3}",
                this);
        }
    }

    bool IsPostNonParryAttackChaseHoldActive()
    {
        if (holdChaseSecondsAfterNonParryAttack <= 0f)
            return false;
        if (Time.unscaledTime >= chaseHoldUntilUnscaled)
            return false;
        return true;
    }

    /// <summary>攻撃モーション直後のクールダウン（TwinDriver 等から参照）。</summary>
    public bool IsNonParryAttackRecoveryHoldActive() => IsPostNonParryAttackChaseHoldActive();

    /// <summary>攻撃モーション中は平行移動を止める（NavMesh TwinDriver 等から参照）。</summary>
    public bool IsEnemyAttackLikeBlockingLocomotion() => ShouldFreezeChaseTranslationDuringEnemyAttackAnim();

    /// <summary>
    /// このコンポーネントが TwinTap 追従を実際に駆動しているか（<see cref="IdlePatrol"/> 等が譲るべきかの判定用）。
    /// </summary>
    public bool IsChasePlayerDriving =>
        isActiveAndEnabled
        && chasePlayer
        && !NavMeshSimpleTwinDriverDrivesExternalChasePath()
        && !DebugGlobalBisectDisableChase
        && !debugBisectDisableChaseThisEnemy;

    public Transform SyncedChaseFacingTransform => ResolvedFacingRoot();

    /// <summary>追跡・射程判定用のプレイヤー Transform。</summary>
    public Transform ResolvedPlayerTarget => ResolvedPlayer();

    /// <summary>
    /// <see cref="EnemyNavMeshSimpleTwinDriver"/> が Nav で追跡しているとき、
    /// 本クラスの Transform 直追跡と併用すると座標が二重になり、エージェントの進行方向と見た目が逆になることがある。
    /// </summary>
    bool NavMeshSimpleTwinDriverDrivesExternalChasePath()
    {
        return _navMeshSimpleTwinDriver != null && _navMeshSimpleTwinDriver.isActiveAndEnabled;
    }

    void Awake()
    {
        _healthForDeathGuard = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        if (alertOrbitMovement == null)
            alertOrbitMovement = GetComponent<EnemyAlertOrbitMovement>();
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInParent<EnemyEngagementBrain>();
        _navMeshVisionChaseLocomotionOwner =
            this.GetComponentOrNull<EnemyNavMeshVisionChase>()
            ?? GetComponentInChildren<EnemyNavMeshVisionChase>(true)
            ?? GetComponentInParent<EnemyNavMeshVisionChase>();
        _navMeshSimpleTwinDriver =
            this.GetComponentOrNull<EnemyNavMeshSimpleTwinDriver>()
            ?? GetComponentInChildren<EnemyNavMeshSimpleTwinDriver>(true)
            ?? GetComponentInParent<EnemyNavMeshSimpleTwinDriver>();
        _chaseVisionGate = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        if (enemyAnimator == null)
            enemyAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (attackAnimator == null)
            attackAnimator = enemyAnimator;
        CacheAnimatorParameterIds();

        if (forceDisableVerboseLogsAtAwake)
        {
            verboseChaseLog = false;
            verboseAttackLog = false;
            debugDetectExternalTransformOverwrite = false;
        }

        if (useAnimatorTransformAsSingleSharedRoot && enemyAnimator != null)
        {
            moveRootOverride = enemyAnimator.transform;
            facingRootOverride = enemyAnimator.transform;
        }

        ApplySimpleChaseAnimatorGuard();

        // 単純追従モード中は、実行時生成オブジェクト参照をシリアライズ対象に残さない。
        // ただし「Animator と同じルートを使う」設定時は明示的にその Transform を採用する。
        if (forceSimpleTransformChase && !useAnimatorTransformAsSingleSharedRoot)
        {
            moveRootOverride = null;
            facingRootOverride = null;
        }
        if (forceSimpleTransformChase)
            useAnimatorTransformAsSingleSharedRoot = false;

        // Animator が同一 Transform にいるときは、攻撃クリップ等が毎フレーム root.position を書き戻して
        // 追従の積算が見えなくなるため、forceSimpleTransformChase でも MotionRoot を作って親を動かす。
        EnsureNonAnimatedMotionRootIfNeeded();
        RemoveRigidbodyFromChaseHostIfMotionRootConflict();

        EnsureEnemySolidBodyForBlocking();
        if (!forceSimpleTransformChase)
            EnsureCharacterControllerOnMoveRootIfNeeded();
        chaseEnableUnscaledTime = Time.unscaledTime + Mathf.Max(0f, chaseStartDelaySeconds);
        deferredChaseFramesRemaining = deferChaseForInitialFrames ? Mathf.Max(0, initialDeferredChaseFrames) : 0;
    }

    void EnsureEnemySolidBodyForBlocking()
    {
        EnemySolidBody[] bodies = GetComponentsInChildren<EnemySolidBody>(true);
        for (int i = 0; i < bodies.Length; i++)
            bodies[i].EnsureConfigured();
    }

    void EnsureCharacterControllerOnMoveRootIfNeeded()
    {
        if (!useCharacterControllerMove)
            return;

        Transform root = ResolvedMoveRoot();
        if (root == null)
            return;

        if (characterController == null)
            characterController = root.GetComponent<CharacterController>();

        // MotionRoot を生成した直後など、まだ CC が無い場合は追加する（プレイヤー方式に寄せる）。
        if (characterController == null)
            characterController = root.gameObject.AddComponent<CharacterController>();

        if (disableCapsuleColliderWhenUsingCharacterController)
        {
            CapsuleCollider[] caps = root.GetComponentsInChildren<CapsuleCollider>(true);
            for (int i = 0; i < caps.Length; i++)
            {
                CapsuleCollider cap = caps[i];
                if (cap == null || cap.isTrigger || !cap.enabled)
                    continue;
                if (cap.GetComponent<EnemySolidBody>() != null)
                    continue;
                cap.enabled = false;
            }
        }

        if (forceKinematicRigidbodyWhileChasing)
        {
            Rigidbody rb = root.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }
        }
    }

    void OnDestroy()
    {
        moveRootOverride = null;
        facingRootOverride = null;
    }

    /// <summary>ランタイム生成 MotionRoot をプレイヤーから切り離して破棄（破棄中は呼ばない）。</summary>
    public void TeardownRuntimeMotionRootIfOwned()
    {
        Transform mr = moveRootOverride;
        moveRootOverride = null;
        facingRootOverride = null;

        if (mr == null || !mr.name.EndsWith("_MotionRoot", System.StringComparison.Ordinal))
            return;

        if (!Application.isPlaying)
            return;

        if (transform.parent == mr)
            transform.SetParent(null, true);

        Destroy(mr.gameObject);
    }

    void EnsureNonAnimatedMotionRootIfNeeded()
    {
        if (!autoCreateNonAnimatedMotionRootIfAnimatorResetsTransform)
            return;
        if (moveRootOverride != null || facingRootOverride != null)
            return;

        // Animator が子 Transform に付いている場合も含め、クリップ/WriteDefaults による姿勢上書きを親側で受け止める。
        Animator anim = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (anim == null)
            return;

        // 既に MotionRoot らしき親が居るときだけそれを使う（無関係な親を誤採用すると座標が崩れる）。
        if (transform.parent != null && transform.parent.name.EndsWith("_MotionRoot"))
        {
            moveRootOverride = transform.parent;
            facingRootOverride = transform.parent;
            return;
        }

        // 親ではないが、Play→Stop→Play などで余り MotionRoot がシーンに残っているなら使い回す。
        // これをやらないと Awake のたびに新しい MotionRoot が増えてラグの原因になる。
        string motionRootName = $"{name}_MotionRoot";
        GameObject existingMotionRoot = GameObject.Find(motionRootName);
        if (existingMotionRoot != null && existingMotionRoot.transform != transform)
        {
            Transform existingTf = existingMotionRoot.transform;
            existingTf.SetPositionAndRotation(transform.position, transform.rotation);
            transform.SetParent(existingTf, true);
            moveRootOverride = existingTf;
            facingRootOverride = existingTf;
            RebindAnimatorAfterMotionRootReparent(anim);
            return;
        }

        // 原因: Orc Warrior は Prefab ルート自体が Y=180° で保存されている。
        // この状態で「ルートを回して追従」すると、見た目は常に逆向きになりやすい。
        // 対策: MotionRoot(親)は 0°(identity) にして運動を担当させ、180° は子(見た目)の local に閉じ込める。
        //
        // ここは Inspector の明示指定でしか効かせない。
        // 以前は「今の localEulerAngles.y が 180° 付近か」で自動判定していたが、
        // これは Prefab の作りではなく "生成された瞬間の向き" を見ているだけなので、
        // たまたま真後ろ（ワールド 180°）を向けて生成した個体を誤爆で identity に潰していた。
        // 実例: ボス部屋はボスをプレイヤー入口へ向けて生成する。入口が -Z 側にある部屋だと
        // 生成ヨーがちょうど 180.0° になり、ボスだけが登場演出で逆を向いていた。
        bool rootIsYaw180 = prefabRootIsYaw180;

        GameObject motionRoot = new GameObject(motionRootName);
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(motionRoot, this);
        Transform motionTf = motionRoot.transform;
        motionTf.SetParent(null, true);
        motionTf.SetPositionAndRotation(transform.position, rootIsYaw180 ? Quaternion.identity : transform.rotation);
        // localScale はデフォルト(1)でよい。子を world保持でぶら下げることで見た目は維持される。
        transform.SetParent(motionTf, true);
        moveRootOverride = motionTf;
        facingRootOverride = motionTf;

        if (rootIsYaw180)
        {
            // Prefab ルートの 180° は「見た目が後ろ向きになる原因」なので、MotionRoot 分離した時点で子の local から除去する。
            // 以降は MotionRoot(運動) の forward が「見た目の正面」になる。
            transform.localRotation = Quaternion.identity;

            // オフセットは不要（原因を二重化しない）。
            if (Mathf.Abs(facingYawOffsetDegrees) > 0.01f)
                facingYawOffsetDegrees = 0f;
        }

        RebindAnimatorAfterMotionRootReparent(anim);

        // 追従を CC.Move で行う場合だけ MotionRoot 側に CC を確保する。
        // forceSimpleTransformChase なら transform.position 直接更新で済むため、CC を追加しない（二重 Collider 回避）。
        EnsureEnemySolidBodyForBlocking();
        if (!forceSimpleTransformChase)
            EnsureCharacterControllerOnMoveRootIfNeeded();
    }

    /// <summary>
    /// MotionRoot の子にした直後に、Animator の「既定の姿勢」を覚え直させる。
    /// Animator は初期化した瞬間の localPosition / localRotation を既定値として覚え、毎フレーム書き戻す。
    /// シーンに直接置いた個体（原点以外）だと、覚えたワールド座標が「親からの相対位置」として書き戻され、
    /// 親の分だけ体が遠くへ飛ぶ（2026-09-26 マジャークを TestScene に置くと約 40m 先へ飛んでいた）。
    /// ダンジョンは原点で生成してから動かすので既定値が 0 になり、これまで表に出なかった。
    /// </summary>
    void RebindAnimatorAfterMotionRootReparent(Animator anim)
    {
        if (anim == null || anim.transform != transform || !Application.isPlaying)
            return;
        transform.localPosition = Vector3.zero;
        anim.Rebind();
    }

    /// <summary>
    /// Rigidbody がある場合は角速度を潰す（動的時のみ）。
    /// </summary>
    static void ApplyFacingWorldRotation(Transform facing, Quaternion nextWorldRotation)
    {
        if (facing == null)
            return;
        facing.rotation = nextWorldRotation;
        Rigidbody rb = facing.GetComponentOrNull<Rigidbody>() ?? facing.GetComponentInParent<Rigidbody>();
        if (rb != null && !rb.isKinematic)
            rb.angularVelocity = Vector3.zero;
    }

    void Start()
    {
        if (!verboseChaseLog)
            return;

        // verboseChaseLog が ON のときだけプレイヤー解決状況を 1 回ログ。
        Transform pr = ResolvedPlayer();
        if (pr == null)
            Debug.LogWarning($"[EnemyController] {name} Start: プレイヤー未解決。playerTarget 未設定で Tag:Player のオブジェクトも見つかりません。シーンに Player タグ付きのオブジェクトを置くか、Inspector の Player Target を設定してください。", this);
        else
            Debug.Log($"[EnemyController] {name} Start: プレイヤー解決 OK → {pr.name} (chasePlayer={chasePlayer}, moveSpeed={moveSpeed}, stopDistance={stopDistance})", this);
    }

    void OnEnable()
    {
        ApplySimpleChaseAnimatorGuard();
    }

    void OnValidate()
    {
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInParent<EnemyEngagementBrain>();
        if (forceSimpleTransformChase)
        {
            useAnimatorTransformAsSingleSharedRoot = false;
            moveRootOverride = null;
            facingRootOverride = null;
        }

        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref playerTarget);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref moveRootOverride);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref facingRootOverride);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref debugForwardArrow);
    }

    void OnDisable()
    {
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref moveRootOverride);
        RuntimeGeneratedGameObjectUtil.ClearSerializeRefIfDontSave(ref facingRootOverride);

        if (programmaticChaseTranslationBlockDepth > 0)
        {
            if (debugLogChaseTranslationGateEvents)
            {
                Debug.LogWarning(
                    $"[EnemyLocomotionGate] {name} OnDisable reset depth {programmaticChaseTranslationBlockDepth}→0",
                    this);
            }

            programmaticChaseTranslationBlockDepth = 0;
        }

        // 無効の Animator や Controller 未割り当てに SetFloat すると「Animator is not playing an AnimatorController」になる。
        // 追従で Animator を無効化している場合は、先に復帰してからパラメータを触る。
        RestoreAnimatorIfDisabledBySimpleChase();
        if (enemyAnimator != null
            && enemyAnimator.enabled
            && enemyAnimator.runtimeAnimatorController != null)
        {
            if (hasAnimSpeedParam)
                enemyAnimator.SetFloat(animIdSpeed, 0f);
            if (hasAnimMotionSpeedParam)
                enemyAnimator.SetFloat(animIdMotionSpeed, 1f);
        }
    }

    /// <summary>
    /// 親 MotionRoot を Transform で動かす設計では、子に Dynamic Rigidbody を残すと物理が別権限で座標を書き換える。
    /// コライダーは子に残るので衝突は維持し、Rigidbody だけ除去して原因をなくす。
    /// </summary>
    void RemoveRigidbodyFromChaseHostIfMotionRootConflict()
    {
        if (!removeRigidbodyOnChaseHostUnderMotionRoot || !forceSimpleTransformChase || !chasePlayer)
            return;
        Transform mr = moveRootOverride;
        if (mr == null)
            return;
        if (transform.parent != mr)
            return;
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
            return;
        Destroy(rb);
    }

    void LateUpdate()
    {
        if (_healthForDeathGuard != null && _healthForDeathGuard.IsDead)
            return;

        if (DebugGlobalBisectDisableChase || debugBisectDisableChaseThisEnemy)
        {
            if (enemyAnimator != null && enemyAnimator.applyRootMotion)
                enemyAnimator.applyRootMotion = false;
            return;
        }

        if (enemyAnimator != null && enemyAnimator.applyRootMotion)
            enemyAnimator.applyRootMotion = false;

        TickChaseFrame(Time.deltaTime);
        TickAttackAfterlag();
    }

    /// <summary>追跡・警戒周回が許可されるロコモーションか（ゲート OFF なら常に true）。</summary>
    public bool IsChaseLocomotionStateAllowedForMovement()
    {
        if (!requireIdleWalkRunLocomotionForChaseMovement)
            return true;
        Animator anim = enemyAnimator != null ? enemyAnimator : GetComponentInChildren<Animator>(true);
        if (anim == null || !anim.isActiveAndEnabled)
            return false;
        return EnemyAnimatorLocomotionEval.IsEnemyLocomotionIdleWalkOrRun(
            anim,
            chaseLocomotionAnimatorLayer,
            chaseLocomotionIdleSubstring,
            chaseLocomotionWalkSubstring,
            ChaseRunSubstringForLocomotionGate());
    }

    string ChaseRunSubstringForLocomotionGate()
    {
        if (!chaseLocomotionIncludeRunInGate || string.IsNullOrWhiteSpace(chaseLocomotionRunSubstring))
            return string.Empty;
        return chaseLocomotionRunSubstring.Trim();
    }

    /// <summary>
    /// NavMesh 接敵移動など、エージェント並進を許可するか（死亡・硬直・ダウン・攻撃中フリーズ）。
    /// クリップ名ベースの <see cref="IsChaseLocomotionStateAllowedForMovement"/> は含めない。
    /// Nav が Speed/Move を駆動しているとブレンドが一瞬だけロコモ外に見え、ゲート false→追跡停止→Idle→再開のループになるため。
    /// </summary>
    public bool IsNavMeshStylePathPursuitAllowed()
    {
        if (_healthForDeathGuard != null && _healthForDeathGuard.IsDead)
            return false;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return false;
        if (ShouldFreezeChaseTranslationDuringEnemyAttackAnim())
            return false;
        if (!GameSettings.AllowEnemyChaseAgainstPlayer)
            return false;
        if (IsCombatAIBlockingChaseTranslation())
            return false;
        return true;
    }

    void TickChaseFrame(float rawDt)
    {
        if (_healthForDeathGuard != null && _healthForDeathGuard.IsDead)
            return;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        if (!GameSettings.AllowEnemyChaseAgainstPlayer)
            return;

        bool brainAllowsCombatFacing = engagementBrain == null
            || engagementBrain.IsEngagement
            || engagementBrain.IsAlert;

        // Nav 追跡・接敵向き・攻撃は TwinDriver に任せる（二重回転・二重攻撃判定を防ぐ）。
        if (NavMeshSimpleTwinDriverDrivesExternalChasePath())
        {
            SyncAnimatorVisualLocalRotationIdentity();
            return;
        }

        if (!brainAllowsCombatFacing)
            return;

        if (enemyAnimator != null && enemyAnimator.applyRootMotion)
            enemyAnimator.applyRootMotion = false;

        if (!IsChaseLocomotionStateAllowedForMovement())
            return;

        bool wantMovement = chasePlayer && !NavMeshSimpleTwinDriverDrivesExternalChasePath();
        // CombatAI あり・射程内では並進を止めるが、向きだけ追うとアニメと喧嘩して爆回転するため向きも抑止。
        bool wantFacingOnly = !wantMovement && facePlayer && facePlayerWhenMovementHeld;

        if (!wantMovement && !wantFacingOnly)
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus("chasePlayer=OFF（移動・向きとも停止）");
            return;
        }

        if (wantMovement)
            DetectExternalOverwriteIfAny();

        if (deferredChaseFramesRemaining > 0)
        {
            deferredChaseFramesRemaining--;
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus($"開始直後の deferredChaseFramesRemaining={deferredChaseFramesRemaining}");
            return;
        }
        if (Time.unscaledTime < chaseEnableUnscaledTime)
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus($"開始遅延中（残り {chaseEnableUnscaledTime - Time.unscaledTime:F2}s）");
            return;
        }

        float dt = rawDt;
        float clamp = Mathf.Max(0f, chaseDeltaTimeClampSeconds);
        if (clamp > 0f)
            dt = Mathf.Min(dt, clamp);

        float moved = 0f;
        if (wantMovement)
        {
            moved = RunChaseMovement(dt);
            TryAttackWhenInRange();
        }

        if (!movePositionOnly)
        {
            if (wantMovement || wantFacingOnly)
                ApplyChaseFacing(dt, allowWithoutChaseMovement: wantFacingOnly);
            if (wantMovement)
                UpdateChaseAnimator(moved, dt);
        }

        if (wantMovement)
            CaptureExpectedTransformSnapshot();
        ForceChildLocalRotationIdentityIfNeeded();
    }

    /// <summary>
    /// MotionRoot を作ったとき、子（見た目側）の localRotation を Animator が上書きしても回るように強制リセットする。
    /// </summary>
    /// <summary>
    /// Animator が別 Transform のとき、攻撃クリップで付いた yaw を毎フレーム落とし、親（MotionRoot 等）の向きだけを見せる。
    /// </summary>
    public void SyncAnimatorVisualLocalRotationIdentity()
    {
        if (!keepChildLocalRotationIdentityWhileChasing)
            return;
        if (suppressChaseFacingDuringEnemyCombatAnimator && ShouldSuppressChaseFacingForCombatAnimator())
            return;

        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null)
            return;

        Transform visual = anim.transform;
        Transform moveRoot = ResolvedMoveRoot();
        if (visual == null || visual == transform || visual == moveRoot)
            return;

        Quaternion lr = visual.localRotation;
        if (Mathf.Abs(lr.x) < 1e-4f && Mathf.Abs(lr.y) < 1e-4f && Mathf.Abs(lr.z) < 1e-4f && Mathf.Abs(lr.w - 1f) < 1e-4f)
            return;
        visual.localRotation = Quaternion.identity;
    }

    void ForceChildLocalRotationIdentityIfNeeded()
    {
        if (!keepChildLocalRotationIdentityWhileChasing)
            return;
        if (suppressChaseFacingDuringEnemyCombatAnimator && ShouldSuppressChaseFacingForCombatAnimator())
            return;
        if (moveRootOverride == null || moveRootOverride == transform)
            return;
        if (transform.parent != moveRootOverride)
            return;
        // localRotation がほぼ identity なら何もしない（GC/書き換え抑制）。
        Quaternion lr = transform.localRotation;
        if (Mathf.Abs(lr.x) < 1e-4f && Mathf.Abs(lr.y) < 1e-4f && Mathf.Abs(lr.z) < 1e-4f && Mathf.Abs(lr.w - 1f) < 1e-4f)
            return;
        transform.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// 向きだけを確定する。移動は <see cref="RunChaseMovement"/> 側で処理する。
    /// </summary>
    void ApplyChaseFacing(float dt, bool allowWithoutChaseMovement = false)
    {
        if (!facePlayer)
            return;
        if (!chasePlayer && !allowWithoutChaseMovement)
            return;
        if (Time.unscaledTime < chaseEnableUnscaledTime)
            return;

        if (suppressChaseFacingDuringEnemyCombatAnimator && ShouldSuppressChaseFacingForCombatAnimator())
            return;

        Transform pr = ResolvedPlayer();
        Transform root = ResolvedMoveRoot();
        if (pr == null || root == null)
            return;

        if (requireEnemyVisionForChaseMovement && _chaseVisionGate != null && !_chaseVisionGate.PlayerVisibleNow)
            return;

        Vector3 toFlat = pr.position - root.position;
        toFlat.y = 0f;
        if (toFlat.sqrMagnitude < 1e-8f)
            return;

        if (maxChaseDistance > 0.01f && toFlat.sqrMagnitude > maxChaseDistance * maxChaseDistance)
            return;

        // 「矢印の前方向が常にプレイヤーを向く」要求: 見た目モデルとは独立に、矢印だけを確実に向ける。
        if (debugForwardArrow != null)
        {
            debugForwardArrow.position = root.position;
            debugForwardArrow.rotation = Quaternion.LookRotation(toFlat.normalized, Vector3.up);
        }

        Transform facing = ResolvedFacingRoot();
        if (facing == null)
            return;

        Quaternion targetRot = Quaternion.LookRotation(toFlat.normalized, Vector3.up);
        if (Mathf.Abs(facingYawOffsetDegrees) > 0.01f)
            targetRot = Quaternion.AngleAxis(facingYawOffsetDegrees, Vector3.up) * targetRot;

        Quaternion next = Quaternion.RotateTowards(facing.rotation, targetRot, Mathf.Max(0f, turnSpeed) * dt);
        ApplyFacingWorldRotation(facing, next);

        Rigidbody rbMove = forceSimpleTransformChase ? null : root.GetComponent<Rigidbody>();
        if (rbMove != null)
            Physics.SyncTransforms();
    }

    /// <summary>
    /// パリィ弓／テレグラフ開放中、または Animator が攻撃遷移〜攻撃中なら、追従の world 回転は触らない。
    /// </summary>
    bool ShouldSuppressChaseFacingForCombatAnimator()
    {
        Animator anim = enemyAnimator != null ? enemyAnimator : GetComponentInChildren<Animator>(true);
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        int layer = Mathf.Clamp(attackFacingAnimatorLayer, 0, Mathf.Max(0, anim.layerCount - 1));
        if (EnemyAnimatorLocomotionEval.IsEnemyAttackInRecoveryFollowWindow(
                anim, layer, attackFacingStateTag, attackFacingClipKeyword))
            return false;

        return EnemyAnimatorLocomotionEval.IsEnemyAttackLikeCurrentOrIncoming(anim, layer, attackFacingStateTag, attackFacingClipKeyword);
    }

    /// <summary>攻撃中の前半（振り始め〜中盤）は向き追従を抑える。</summary>
    public bool IsEnemyAttackLikeBlockingEngagementFacing()
    {
        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        int layer = Mathf.Clamp(attackFacingAnimatorLayer, 0, Mathf.Max(0, anim.layerCount - 1));
        return EnemyAnimatorLocomotionEval.IsEnemyAttackLikeCurrentOrIncoming(
            anim, layer, attackFacingStateTag, attackFacingClipKeyword);
    }

    /// <summary>攻撃モーション終盤〜次の一振り前にプレイヤーへ向き直してよい窓。</summary>
    public bool IsAttackRecoveryFollowWindowForChaseFacing()
    {
        Animator anim = attackAnimator != null ? attackAnimator : enemyAnimator;
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        int layer = Mathf.Clamp(attackFacingAnimatorLayer, 0, Mathf.Max(0, anim.layerCount - 1));
        return EnemyAnimatorLocomotionEval.IsEnemyAttackInRecoveryFollowWindow(
            anim, layer, attackFacingStateTag, attackFacingClipKeyword);
    }

    /// <summary>
    /// 攻撃モーション中は追従の位置オフセット（直進・警戒周回）を止める。向き抑制は <see cref="ShouldSuppressChaseFacingForCombatAnimator"/>。
    /// </summary>
    bool ShouldFreezeChaseTranslationDuringEnemyAttackAnim()
    {
        if (!freezeChaseTranslationDuringEnemyAttack)
            return false;
        Animator anim = enemyAnimator != null ? enemyAnimator : GetComponentInChildren<Animator>(true);
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        int layer = Mathf.Clamp(attackFacingAnimatorLayer, 0, Mathf.Max(0, anim.layerCount - 1));
        return EnemyAnimatorLocomotionEval.IsEnemyAttackLikeCurrentOrIncoming(anim, layer, attackFacingStateTag, attackFacingClipKeyword);
    }

    float RunChaseMovement(float dt)
    {
        if (!chasePlayer)
            return 0f;
        if (IsPostNonParryAttackChaseHoldActive())
            return 0f;
        if (Time.unscaledTime < chaseEnableUnscaledTime)
            return 0f;

        if (ShouldFreezeChaseTranslationDuringEnemyAttackAnim())
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus("攻撃中（追従移動スキップ）");
            return 0f;
        }

        if (requireEnemyVisionForChaseMovement && _chaseVisionGate != null && !_chaseVisionGate.PlayerVisibleNow)
            return 0f;

        Transform pr = ResolvedPlayer();
        Transform root = ResolvedMoveRoot();
        if (pr == null)
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus("プレイヤーが見つからない（playerTarget も Tag:Player も無い）");
            return 0f;
        }
        if (root == null)
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus("移動ルートが解決できない");
            return 0f;
        }

        if (!forceSimpleTransformChase && useCharacterControllerMove)
        {
            if (characterController == null || characterController.transform != root)
                characterController = root.GetComponentOrNull<CharacterController>() ?? characterController;
        }

        if (IsChaseTranslationExternallyLocked() || IsCombatAIBlockingChaseTranslation())
        {
            if (ShouldEmitVerboseChaseLogThisFrame())
                LogVerboseChaseStatus("外部ロック中（追従移動スキップ）");
            return 0f;
        }

        bool orbitThisFrame = alertOrbitMovement != null && alertOrbitMovement.ShouldTakeOverRadialChaseThisFrame();
        if (orbitThisFrame)
        {
            CharacterController ccOrbit = null;
            if (!forceSimpleTransformChase && useCharacterControllerMove)
            {
                ccOrbit = characterController != null && characterController.transform == root
                    ? characterController
                    : root.GetComponent<CharacterController>();
            }

            float movedOrbit = alertOrbitMovement.ApplyOrbitChaseStep(dt, pr, root, ccOrbit);
            if (debugLogChaseTranslationApply && movedOrbit > 1e-5f)
            {
                Vector3 d = pr.position - root.position;
                d.y = 0f;
                Debug.Log(
                    $"[EnemyChaseApply] {name} mode=Orbit moved={movedOrbit:F4}m distXZ={d.magnitude:F2} frame={Time.frameCount}",
                    this);
            }

            if (ShouldEmitVerboseChaseLogThisFrame() && movedOrbit > 1e-6f)
                LogVerboseChaseStatus($"周回追従 dist={(pr.position - root.position).magnitude:F2} → {movedOrbit:F3}m");
            return movedOrbit;
        }

        float moved = ApplySimpleChaseTranslationXZ(dt, pr, root);

        if (debugLogChaseTranslationApply && moved > 1e-5f)
        {
            Vector3 d = pr.position - root.position;
            d.y = 0f;
            Debug.Log(
                $"[EnemyChaseApply] {name} mode=Direct moved={moved:F4}m distXZ={d.magnitude:F2} frame={Time.frameCount} ut={Time.unscaledTime:F3}",
                this);
        }

        if (ShouldEmitVerboseChaseLogThisFrame() && moved > 1e-6f)
        {
            Vector3 toPlayerFromRoot = pr.position - root.position;
            toPlayerFromRoot.y = 0f;
            LogVerboseChaseStatus($"追従中 dist={toPlayerFromRoot.magnitude:F2} → 移動 {moved:F3}m / dt={dt:F3}");
        }

        return moved;
    }

    /// <summary>
    /// XZ のみ、プレイヤー方向へ <see cref="moveSpeed"/> で近づく（<see cref="stopDistance"/> より内側には入らない）。
    /// 旧 <c>EnemyChaseTranslation</c> の代わりに <see cref="EnemyController"/> 内へ集約。
    /// </summary>
    float ApplySimpleChaseTranslationXZ(float dt, Transform player, Transform moveRoot)
    {
        if (dt <= 1e-6f || player == null || moveRoot == null)
            return 0f;

        Vector3 toPlayer = player.position - moveRoot.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;
        if (dist < 1e-8f)
            return 0f;
        if (maxChaseDistance > 0.01f && dist > maxChaseDistance)
            return 0f;

        const float minApproachPadding = 0.08f;
        float holdRing = Mathf.Max(minApproachPadding, stopDistance);
        float moveCeiling = Mathf.Max(0f, dist - holdRing);
        float step = Mathf.Max(0f, moveSpeed) * dt;
        float applied = Mathf.Min(step, moveCeiling);
        if (applied <= 1e-8f)
            return 0f;

        Vector3 delta = toPlayer.normalized * applied;

        CharacterController cc = null;
        if (!forceSimpleTransformChase && useCharacterControllerMove)
        {
            cc = characterController != null && characterController.transform == moveRoot
                ? characterController
                : moveRoot.GetComponent<CharacterController>();
        }

        if (cc != null && cc.enabled)
            cc.Move(delta);
        else
            moveRoot.position += delta;

        if (delta.sqrMagnitude > 1e-16f)
            Physics.SyncTransforms();

        return applied;
    }

    /// <summary>
    /// 「次のログ間隔まで来ているか」だけを高速判定する。OFF または間隔未満なら true を返さない。
    /// 呼び出し側で先にチェックすることで、文字列フォーマット自体を回避して GC を抑える。
    /// </summary>
    bool ShouldEmitVerboseChaseLogThisFrame()
    {
        if (!verboseChaseLog)
            return false;
        if (Time.unscaledTime < nextVerboseChaseLogUnscaledTime)
            return false;
        nextVerboseChaseLogUnscaledTime = Time.unscaledTime + Mathf.Max(0.1f, verboseChaseLogIntervalSeconds);
        return true;
    }

    void LogVerboseChaseStatus(string state)
    {
        // フラグ確認は呼び出し側で済んでいる前提。
        Debug.Log($"[EnemyController] {name} {state}", this);
    }

    Transform ResolvedPlayer()
    {
        // Unity の "fake null" は破棄済み参照でも true 評価になることがあるため
        // GameObject 経由で生存確認してから採用する。
        if (playerTarget != null && playerTarget.gameObject != null)
            return playerTarget;

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
            return null;
        playerTarget = p.transform;
        return playerTarget;
    }

    Transform ResolvedMoveRoot()
    {
        if (useAnimatorTransformAsSingleSharedRoot && enemyAnimator != null)
            return enemyAnimator.transform;
        // MotionRoot を作っていれば forceSimpleTransformChase でも親側を動かす（Animator のルート上書き対策）。
        if (moveRootOverride != null)
            return moveRootOverride;
        if (forceSimpleTransformChase)
            return transform;
        return transform;
    }

    /// <summary>
    /// 追跡の「まだ近づくか／止まるか」の距離判定に使う基準。アニメで揺れない <see cref="ResolvedMoveRoot"/>。
    /// PreviewRoot（武器・胸骨など）は攻撃・パリィ見た目用でフレーム間で距離が跳ぶため、停止判定には使わない。
    /// </summary>
    public Transform StableChaseDistanceRoot => ResolvedMoveRoot();

    /// <summary>
    /// 視界で Human を確定したとき、<see cref="ResolvedPlayer"/> と同じ参照を手動で揃える。
    /// </summary>
    public void AssignSyncedPlayerTarget(Transform t)
    {
        if (t == null || t.gameObject == null)
            return;
        playerTarget = t;
    }

    Transform ResolvedFacingRoot()
    {
        // 向きも移動も同一ルートに固定して、別骨を触る経路をなくす。
        Transform root = ResolvedMoveRoot();
        if (root != null)
            return root;
        if (facingRootOverride != null)
            return facingRootOverride;
        return ResolvedMoveRoot();
    }

    void ApplySimpleChaseAnimatorGuard()
    {
        if (!forceSimpleTransformChase || !disableAnimatorWhileSimpleChase)
            return;
        // 攻撃トリガーを使う場合は Animator を止めない（止めると Attack が再生されない）。
        if (attackWhenInRange)
            return;
        if (animateWalkWhileChasing)
            return;
        if (enemyAnimator == null)
            return;
        if (disabledAnimatorBySimpleChase)
            return;

        enemyAnimatorWasEnabledBeforeSimpleChase = enemyAnimator.enabled;
        if (enemyAnimator.enabled)
            enemyAnimator.enabled = false;
        disabledAnimatorBySimpleChase = true;
    }

    void RestoreAnimatorIfDisabledBySimpleChase()
    {
        if (!disabledAnimatorBySimpleChase || enemyAnimator == null)
            return;
        enemyAnimator.enabled = enemyAnimatorWasEnabledBeforeSimpleChase;
        disabledAnimatorBySimpleChase = false;
    }


    void CacheAnimatorParameterIds()
    {
        if (enemyAnimator == null)
            return;

        animIdSpeed = Animator.StringToHash(animatorSpeedParam);
        animIdMotionSpeed = Animator.StringToHash(animatorMotionSpeedParam);
        animIdMove = Animator.StringToHash(animatorMoveParam);
        hasAnimSpeedParam = false;
        hasAnimMotionSpeedParam = false;
        hasAnimMoveParam = false;
        var ps = enemyAnimator.parameters;
        for (int i = 0; i < ps.Length; i++)
        {
            if (!hasAnimSpeedParam && ps[i].type == AnimatorControllerParameterType.Float && ps[i].name == animatorSpeedParam)
                hasAnimSpeedParam = true;
            if (!hasAnimMotionSpeedParam && ps[i].type == AnimatorControllerParameterType.Float && ps[i].name == animatorMotionSpeedParam)
                hasAnimMotionSpeedParam = true;
            if (!hasAnimMoveParam && ps[i].type == AnimatorControllerParameterType.Bool && ps[i].name == animatorMoveParam)
                hasAnimMoveParam = true;
        }
    }

    void UpdateChaseAnimator(float movedDistanceThisFrame, float dt)
    {
        if (!animateWalkWhileChasing || enemyAnimator == null)
            return;
        if (!enemyAnimator.isActiveAndEnabled || enemyAnimator.runtimeAnimatorController == null)
            return;
        if (_navMeshVisionChaseLocomotionOwner != null
            && _navMeshVisionChaseLocomotionOwner.isActiveAndEnabled
            && _navMeshVisionChaseLocomotionOwner.OwnsLocomotionParametersFromNavDriver)
            return;
        if (!enemyAnimator.enabled)
            enemyAnimator.enabled = true;
        if (enemyAnimator.applyRootMotion)
            enemyAnimator.applyRootMotion = false;
        if (enemyAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            enemyAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Chase returns moved=0 while attack root is frozen; writing Speed/Move here would yank blend trees out of wind-up.
        if (ShouldFreezeChaseTranslationDuringEnemyAttackAnim())
            return;
        // Parry 中はここを通らないだけだと Speed 浮遊が残り、攻撃ブレンドに歩きが混ざる（Animator.speed を戻した直後に顕在化しやすい）。
        float speed = dt > 1e-5f ? (movedDistanceThisFrame / dt) : 0f;
        float smooth = Mathf.Max(0f, animatorMoveSpeedSmoothing);
        animMoveSpeedSmoothed = Mathf.Lerp(animMoveSpeedSmoothed, speed, smooth > 0f ? Time.deltaTime * smooth : 1f);

        if (hasAnimSpeedParam)
            enemyAnimator.SetFloat(animIdSpeed, animMoveSpeedSmoothed * Mathf.Max(0f, animatorSpeedScale));
        if (hasAnimMotionSpeedParam)
            enemyAnimator.SetFloat(animIdMotionSpeed, animMoveSpeedSmoothed > 0.03f ? animatorMotionSpeedValue : 1f);
        if (hasAnimMoveParam)
            enemyAnimator.SetBool(animIdMove, animMoveSpeedSmoothed > 0.03f);
    }

    void TryAttackWhenInRange()
    {
        if (!attackWhenInRange || string.IsNullOrEmpty(attackTriggerName))
            return;

        if (_healthForDeathGuard != null && _healthForDeathGuard.IsDead)
            return;

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        if (IsPostNonParryAttackChaseHoldActive())
            return;

        // NavMesh 追跡＋攻撃を EnemyNavMeshSimpleTwinDriver に任せているときは、射程内自律攻撃と二重化しない
        var navTwinDriver = this.GetComponentOrNull<EnemyNavMeshSimpleTwinDriver>()
            ?? GetComponentInParent<EnemyNavMeshSimpleTwinDriver>();
        if (navTwinDriver != null && navTwinDriver.isActiveAndEnabled)
            return;

        if (attackAnimator == null)
            attackAnimator = enemyAnimator;
        if (attackAnimator == null)
            return;
        if (!attackAnimator.isActiveAndEnabled || attackAnimator.runtimeAnimatorController == null)
            return;

        Transform pr = ResolvedPlayer();
        Transform root = ResolvedMoveRoot();
        if (pr == null || root == null)
            return;

        if (!IsPlayerWithinMeleeDispatchRange(pr, root))
            return;

        // 射程・ロコモゲート・向き・トリガー・クールダウンは単一ゲート（RequestAnimatorAttack）に一元化。
        if (!RequestAnimatorAttack())
            return;

        if (verboseAttackLog)
        {
            Vector3 to = pr.position - root.position;
            to.y = 0f;
            float dist = to.magnitude;
            float effectiveRange = attackRange > 0f ? attackRange : Mathf.Max(0f, stopDistance);
            Debug.Log(
                $"[EnemyController] {name} ATTACK trigger ({attackTriggerName}) distXZ={dist:F2} effectiveRange={effectiveRange:F2}",
                this);
        }
    }

    void CaptureExpectedTransformSnapshot()
    {
        Transform move = ResolvedMoveRoot();
        Transform facing = ResolvedFacingRoot();
        if (move == null || facing == null)
            return;
        expectedMoveRootPosition = move.position;
        expectedFacingRootRotation = facing.rotation;
        hasExpectedTransformSnapshot = true;
    }

    void DetectExternalOverwriteIfAny()
    {
        if (!debugDetectExternalTransformOverwrite || !hasExpectedTransformSnapshot)
            return;

        Transform move = ResolvedMoveRoot();
        Transform facing = ResolvedFacingRoot();
        if (move == null || facing == null)
            return;

        float posDelta = Vector3.Distance(move.position, expectedMoveRootPosition);
        float rotDelta = Quaternion.Angle(facing.rotation, expectedFacingRootRotation);
        if (posDelta > Mathf.Max(0f, externalOverwritePositionEpsilon)
            || rotDelta > Mathf.Max(0f, externalOverwriteAngleEpsilonDeg))
        {
            Debug.LogWarning(
                $"[EnemyController] {name}: external transform overwrite detected before chase. posDelta={posDelta:F3}, rotDelta={rotDelta:F1}",
                this);
        }
    }
}
