using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 構えモード（バンジャ・剣）。
///
/// <para>
/// <b>遠くから魔法を撃っていれば倒せる、を止める敵。</b>
/// プレイヤーが離れているあいだ、剣を正眼に構え（両手で刃先を相手へ向ける）、
/// 足元に青白い扇（斬れる範囲）を出して、横歩きで間合いを測る。
/// 扇の中へ飛んできた魔法の弾（氷槍・火球・ヘドロ）は振り下ろして斬り落とす。
/// 近くにウィザードがいれば、プレイヤーとウィザードを結ぶ線の上に立って弾を受け止める。
/// </para>
///
/// <para><b>答え（構えの崩し方）</b></para>
/// <list type="bullet">
/// <item>近づく: <see cref="exitDistance"/> まで寄ると構えを解いて斬り合いに来る</item>
/// <item>連射: 1 発斬ると <see cref="cutRecoverSeconds"/> は振れない。2 発目は通る</item>
/// <item>横・背中: 扇（<see cref="guardHalfArcDegrees"/>）の外から来た弾は斬れない</item>
/// <item>光線: 見張りのレーザーは弾ではないので斬れない</item>
/// <item>攻撃・突進・怯み・ダウンの最中: 構えられない</item>
/// </list>
///
/// <para>
/// <b>構えていない時に弾が来たら。</b>手が空いていれば（攻撃・怯み・ダウン中でなく、
/// プレイヤーが <see cref="exitDistance"/> より遠い）、その場で構えて斬る。
/// 単体のバンジャが追いかけて間合いを詰めている最中でも、魔法を撃てば必ず構えが見える。
/// </para>
///
/// 移動は構えている間だけこのコンポーネントが握る（<see cref="OwnsLocomotion"/>）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-60)] // 弾（既定 0）より先に見る。先に弾が進むと、当たってから斬ることになる
public class EnemyMagicGuardStance : MonoBehaviour, IEnemyLocomotionOwner
{
    [Header("構えに入る／解く（プレイヤーとの水平距離）")]
    [Tooltip("これより離れたら構える。")]
    [SerializeField, Min(0f)] float enterDistance = 5.5f;
    [Tooltip("これより近づかれたら構えを解いて斬り合いに行く。")]
    [SerializeField, Min(0f)] float exitDistance = 3.8f;
    [Tooltip("構えを解いてから、次に（距離で）構え直せるまでの秒。弾が来たときの咄嗟の構えはこれを待たない。")]
    [SerializeField, Min(0f)] float reenterDelaySeconds = 1.0f;
    [Tooltip("構えていないときに魔法の弾が来たら、その場で構えて斬る。")]
    [SerializeField] bool reactiveGuard = true;

    [Header("斬る")]
    [Tooltip("体の中心からこの距離に入った弾を斬る（m）。足元の扇の半径もこれ。")]
    [SerializeField, Min(0.3f)] float cutReach = 2.2f;
    [SerializeField] float cutCenterHeight = 1.0f;
    [Tooltip("正面からこの角度（片側）の内側から来た弾だけ斬る。外は素通り＝回り込みの答え。")]
    [SerializeField, Range(10f, 180f)] float guardHalfArcDegrees = 60f;
    [Tooltip("弾の進みを何フレーム先まで見るか。氷槍は 1 フレームで 1m 進むので、先読みしないと当たってから気づく。")]
    [SerializeField, Range(1f, 4f)] float lookaheadFrames = 2f;
    [Tooltip("咄嗟の構え（構えていないときに弾を見つける）の距離。これより手前の弾を見つけたら構える。")]
    [SerializeField, Min(1f)] float reactiveSpotDistance = 9f;
    [Tooltip("1 発斬ったあと、次に斬れるまでの秒。ここが『2 発目は通る』の窓。")]
    [SerializeField, Min(0f)] float cutRecoverSeconds = 0.7f;
    [Tooltip("斬ってからこの秒数のうちに来た次の弾は、続けて斬る（連射・氷の連弾をまとめて払う）。"
        + "斬るたびに延びる。途切れてから Cut Recover Seconds までが『通る窓』。0 で連続斬り無し。")]
    [SerializeField, Min(0f)] float chainCutWindowSeconds = 0.3f;

    [Header("構えの姿勢: Animator の上半身レイヤー（あればこちらを使う）")]
    [Tooltip("上半身だけの構えレイヤー名。Animator にこのレイヤーがあれば、重みで構えを出し、斬りはトリガーで振る。無ければ下の IK 姿勢を使う。")]
    [SerializeField] string guardLayerName = "UpperGuard";
    [SerializeField] string guardCutTrigger = "GuardCut";

    [Header("構えの姿勢（レイヤーが無いとき: EnemyLanceChargePose を借りる）")]
    [SerializeField] EnemyLanceChargePose pose;
    [Tooltip("正眼の刃先の起こし（度）。")]
    [SerializeField] float guardBladePitch = 32f;
    [SerializeField] float guardRearHandUp = 0.18f;
    [SerializeField, Min(0f)] float guardTorsoLean = 6f;
    [Tooltip("構えに入る／解くまでの秒。")]
    [SerializeField, Min(0.01f)] float poseBlendInSeconds = 0.16f;
    [SerializeField, Min(0.01f)] float poseBlendOutSeconds = 0.2f;
    [Tooltip("構えている間、刃先がゆっくり揺れる幅（度）。止まった剣は置物に見える。")]
    [SerializeField, Min(0f)] float idleSwayDegrees = 4f;

    [Header("斬りの動き（刃を振り上げ → 振り下ろす）")]
    [SerializeField] float cutRaisePitch = 75f;
    [SerializeField] float cutChopPitch = -40f;
    [Tooltip("斜めに振る幅（度）。1 振りごとに左右が入れ替わる。")]
    [SerializeField] float cutYaw = 28f;
    [SerializeField, Min(0.01f)] float cutRaiseSeconds = 0.05f;
    [SerializeField, Min(0.01f)] float cutChopSeconds = 0.09f;
    [SerializeField, Min(0.01f)] float cutReturnSeconds = 0.4f;

    [Header("斬りの演出")]
    [SerializeField] GameObject cutVfxPrefab;
    [SerializeField, Min(0.1f)] float cutVfxLifetimeSeconds = 1.5f;
    [SerializeField, Min(0.1f)] float cutVfxScale = 1.2f;
    [SerializeField] AudioClip[] cutSfxClips;
    [SerializeField, Range(0f, 1f)] float cutSfxVolume = 0.9f;
    [Tooltip("構えに入った瞬間に鳴らす（刃を立てる音）。")]
    [SerializeField] AudioClip[] enterSfxClips;
    [SerializeField, Range(0f, 1f)] float enterSfxVolume = 0.55f;

    [Header("構えの印: 足元の扇（斬れる範囲）")]
    [SerializeField] bool showGroundFan = true;
    [SerializeField] Color fanColor = new Color(0.4f, 0.8f, 1f, 0.38f);
    [SerializeField] Color fanRimColor = new Color(0.7f, 0.95f, 1f, 0.95f);
    [Tooltip("斬った瞬間に扇を明るくする倍率。")]
    [SerializeField, Min(1f)] float fanFlashBoost = 2.4f;
    [SerializeField, Min(0.01f)] float fanFlashSeconds = 0.25f;
    [SerializeField] float fanHeight = 0.05f;

    [Header("構えの印: 刃を光らせる")]
    [SerializeField] Renderer bladeRenderer;
    [SerializeField, Min(0)] int bladeGlowMaterialIndex = 2;
    [ColorUsage(false, true)]
    [SerializeField] Color bladeGuardEmission = new Color(2.6f, 3.2f, 4.2f, 1f);

    [Header("守る相手")]
    [SerializeField] string[] wardComponentTypeNames = { "WizardCombatAI" };
    [SerializeField, Min(0f)] float wardSearchRadius = 16f;
    [Tooltip("守る相手からプレイヤー側へ、この距離の点に立つ。")]
    [SerializeField, Min(0.5f)] float wardCoverDistance = 2.4f;
    [SerializeField, Min(0.5f)] float wardRescanSeconds = 0.5f;

    [Header("動き")]
    [Tooltip("構えて守りに行くときの速さ（m/s）。")]
    [SerializeField, Min(0.1f)] float guardMoveSpeed = 3.0f;
    [Tooltip("単体のとき、横へ回りながら詰める速さ（m/s）。")]
    [SerializeField, Min(0f)] float soloCircleSpeed = 1.7f;
    [Tooltip("単体のとき、前へ詰める割合（0＝真横に回るだけ、1＝まっすぐ詰める）。")]
    [SerializeField, Range(0f, 1f)] float soloAdvanceShare = 0.35f;
    [Tooltip("単体のとき、回る向きを切り替える間隔（秒）。")]
    [SerializeField] Vector2 soloSwitchSeconds = new Vector2(1.4f, 2.6f);
    [SerializeField, Min(0f)] float turnSpeedDegrees = 360f;
    [SerializeField, Min(0.1f)] float agentAcceleration = 10f;
    [Tooltip("Animator の横歩き値のなめらかさ（秒）。")]
    [SerializeField, Min(0f)] float animatorDampSeconds = 0.12f;

    [Header("Animator（横歩き）")]
    [SerializeField] string strafeBoolParam = "IsStrafing";
    [SerializeField] string moveXParam = "MoveX";
    [SerializeField] string moveZParam = "MoveZ";
    [SerializeField] string speedParam = "Speed";
    [SerializeField] string moveBoolParam = "Move";

    [Header("参照（空なら自動取得）")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] Animator animator;
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] EnemyCombatVitality vitality;
    [SerializeField] EnemyDownStateController downState;
    [SerializeField] EnemyTelegraphedSpinCharge spinCharge;
    [SerializeField] EnemyBerserkCaster berserkCaster;
    [SerializeField] EnemyStepDodge stepDodge;
    [SerializeField] EnemyController enemyController;
    [SerializeField] string playerTag = "Player";

    [Header("デバッグ")]
    [SerializeField] bool logCuts;
    [SerializeField] bool logStance;
    [SerializeField] bool drawGizmos = true;

    bool _guarding;
    float _reenterAllowedAt;
    float _nextCutAllowedAt;
    float _nextWardScanAt;
    Transform _player;
    Transform _ward;
    Vector3 _lastPos;

    float _savedSpeed, _savedAccel;
    bool _savedUpdateRotation, _savedCaptured;
    Vector3 _lastGoal = new Vector3(float.NaN, 0f, 0f);

    float _poseBlend;
    float _cutStartedAt = -99f;
    float _cutYawSign = 1f;

    int _soloSide = 1;
    float _soloSwitchAt;

    float _fanFlashUntil;
    GameObject _fanGo;
    MeshRenderer _fanRenderer;
    Material _fanMat;

    Color _bladeBaseEmission;
    bool _bladeBaseCaptured;
    MaterialPropertyBlock _mpb;

    int _strafeHash, _moveXHash, _moveZHash, _speedHash, _moveHash;
    int _guardLayer = -1;
    int _guardCutHash;

    public bool IsGuarding => _guarding;
    public bool OwnsLocomotion => _guarding && isActiveAndEnabled && !_external;

    // ── 外部制御（剣士の足さばき BanjaSwordsmanMovement などが構えの出し入れと移動を決める） ──
    bool _external;
    bool _externalWant;
    float _reactiveHoldUntil;

    /// <summary>ON にすると、構えに入る／解くは <see cref="RequestStance"/> で決まり、移動もしない（斬る・印・咄嗟の構えだけ受け持つ）。</summary>
    public void SetExternalControl(bool on) => _external = on;

    /// <summary>外部制御のとき、構えていてほしいか。</summary>
    public void RequestStance(bool want) => _externalWant = want;

    IEnemyEngagementSource _engagementSource;
    bool _reactiveAllowed = true;

    /// <summary>外部制御のとき、咄嗟の構え（魔法を見て構える）を許すか。攻撃の最中は切る。</summary>
    public void SetReactiveAllowed(bool allowed) => _reactiveAllowed = allowed;

    bool _cutOnly;

    /// <summary>
    /// 外部制御のとき、構えの姿勢を出さずに<b>弾だけ斬る</b>（突進で走っている間など、体は別の動きをしている）。
    /// 構え（<see cref="RequestStance"/>）とは別枠。斬ったときの火花・音は出すが、上半身の斬りモーションは出さない。
    /// </summary>
    public void SetCutOnly(bool on) => _cutOnly = on;

    /// <summary>今この瞬間に弾が来たら斬れるか（斬った直後の戻りの間は false ＝ 魔法が通る窓）。</summary>
    public bool CanCutNow => Time.time >= _nextCutAllowedAt || Time.time <= _chainCutUntil;

    float _chainCutUntil = float.NegativeInfinity;

    /// <summary>自分か守る相手へ、斬れる魔法の弾が向かってきているか。</summary>
    public bool IsMagicIncomingNow => IsMagicIncoming();

    /// <summary>
    /// 外部制御のとき、今すぐ構えて、届く弾があればこのフレームで斬る（斬りの溜めを払いに切り替えたときなど）。
    /// 実行順の都合で「次のフレームに構える」と、至近で撃たれた弾が先に当たってしまう。
    /// </summary>
    public void GuardAndCutNow()
    {
        _reactiveAllowed = true;
        _externalWant = true;
        if (!_guarding)
        {
            if (!CanGuardNow(out _))
                return;
            EnterGuard("斬りをやめて払う");
        }
        TryCutIncoming();
    }
    public Transform CurrentWard => _ward;
    public int CutCount { get; private set; }

    /// <summary>構えられない理由（確認用）。</summary>
    public string LastBlockReason { get; private set; } = "";

    void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (animator == null) animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (engagementBrain == null) engagementBrain = GetComponent<EnemyEngagementBrain>();
        if (vitality == null) vitality = GetComponent<EnemyCombatVitality>();
        if (downState == null) downState = GetComponent<EnemyDownStateController>();
        if (spinCharge == null) spinCharge = GetComponent<EnemyTelegraphedSpinCharge>();
        if (berserkCaster == null) berserkCaster = GetComponent<EnemyBerserkCaster>();
        if (stepDodge == null) stepDodge = GetComponent<EnemyStepDodge>();
        if (enemyController == null) enemyController = GetComponent<EnemyController>();
        if (pose == null) pose = GetComponent<EnemyLanceChargePose>();
        if (bladeRenderer == null) bladeRenderer = FindBladeRenderer();

        _strafeHash = HashIfExists(strafeBoolParam, AnimatorControllerParameterType.Bool);
        _moveXHash = HashIfExists(moveXParam, AnimatorControllerParameterType.Float);
        _moveZHash = HashIfExists(moveZParam, AnimatorControllerParameterType.Float);
        _speedHash = HashIfExists(speedParam, AnimatorControllerParameterType.Float);
        _moveHash = HashIfExists(moveBoolParam, AnimatorControllerParameterType.Bool);
        _guardCutHash = HashIfExists(guardCutTrigger, AnimatorControllerParameterType.Trigger);
        if (animator != null && !string.IsNullOrEmpty(guardLayerName))
            _guardLayer = animator.GetLayerIndex(guardLayerName);
        _mpb = new MaterialPropertyBlock();
        _lastPos = transform.position;
    }

    void OnDisable()
    {
        if (_guarding)
            ExitGuard("無効化");
        _poseBlend = 0f;
        ApplyPose();
        ApplyIndicators();
    }

    void OnDestroy()
    {
        if (_fanGo != null) Destroy(_fanGo);
        if (_fanMat != null) Destroy(_fanMat);
    }

    void Update()
    {
        ResolvePlayer();

        bool canGuard = CanGuardNow(out float distToPlayer);

        if (_external)
        {
            if (_guarding)
            {
                if (!canGuard || (!_externalWant && Time.time >= _reactiveHoldUntil))
                    ExitGuard(!canGuard ? "手が塞がった" : "足さばきが解いた");
            }
            else if (canGuard)
            {
                if (_externalWant)
                    EnterGuard("足さばきが構えた");
                else if (reactiveGuard && IsMagicIncoming())
                {
                    _reactiveHoldUntil = Time.time + 0.8f;
                    EnterGuard("魔法が来た");
                }
            }
            if (_guarding)
                TryCutIncoming();
            else if (_cutOnly && !IsHardBlocked())
                TryCutIncoming(showPose: false);
        }
        else if (_guarding)
        {
            if (!canGuard)
                ExitGuard("手が塞がった");
            else if (distToPlayer <= exitDistance)
                ExitGuard("寄られた");
        }
        else if (canGuard && distToPlayer > exitDistance)
        {
            if (distToPlayer >= enterDistance && Time.time >= _reenterAllowedAt)
                EnterGuard("離れた");
            else if (reactiveGuard && IsMagicIncoming())
                EnterGuard("魔法が来た");
        }

        if (_guarding && !_external)
        {
            TryCutIncoming();
            TickGuardMovement();
        }

        float target = _guarding ? 1f : 0f;
        float rate = _guarding ? 1f / poseBlendInSeconds : 1f / poseBlendOutSeconds;
        // 咄嗟の構えは弾が数フレームで来るので、入りは待たずに寄せきる
        _poseBlend = Mathf.MoveTowards(_poseBlend, target, rate * Time.deltaTime);

        _lastPos = transform.position;
    }

    void LateUpdate()
    {
        // 姿勢の値は Update で決め、ポーズ本体（実行順 120）が LateUpdate で掛ける。
        ApplyPose();
        ApplyIndicators();
    }

    // ── 状態 ─────────────────────────────────────────

    bool CanGuardNow(out float distToPlayer)
    {
        distToPlayer = float.PositiveInfinity;
        LastBlockReason = Block();
        if (LastBlockReason.Length > 0)
            return false;

        Vector3 d = _player.position - transform.position;
        d.y = 0f;
        distToPlayer = d.magnitude;
        return true;
    }

    string Block()
    {
        if (_player == null) return "player";
        if (vitality != null && (vitality.IsDead || vitality.IsStunned)) return "stun/dead";
        if (downState != null && (downState.IsDowned || downState.BlocksLocomotion())) return "down";
        if (engagementBrain != null && !engagementBrain.IsEngagement) return "not engaged";
        if (engagementBrain == null)
        {
            if (_engagementSource == null) _engagementSource = GetComponent<IEnemyEngagementSource>();
            if (_engagementSource != null && !_engagementSource.IsEngagedWithPlayer) return "not engaged";
        }
        if (!_reactiveAllowed && !_guarding && !_externalWant) return "busy";
        // 突進の一連（溜め・走り・外した硬直）は構えの姿勢を出さない。
        // 溜めと走りの間に飛んでくる弾は、外から SetCutOnly で「斬るだけ」を頼まれる
        if (spinCharge != null && spinCharge.IsBusy) return "charge";
        if (berserkCaster != null && berserkCaster.IsCasting) return "cast";
        if (berserkCaster != null && berserkCaster.IsExhausted) return "exhausted";
        if (stepDodge != null && stepDodge.IsStepping) return "step";
        // 自分の近接を振っている最中は構えない（振り終わってから）
        if (!_guarding && enemyController != null && enemyController.IsEnemyAttackLikeBlockingLocomotion()) return "attack";
        return "";
    }

    void EnterGuard(string reason)
    {
        _guarding = true;
        _nextWardScanAt = 0f;
        _lastGoal = new Vector3(float.NaN, 0f, 0f);
        _soloSide = Random.value < 0.5f ? -1 : 1;
        _soloSwitchAt = Time.time + Random.Range(soloSwitchSeconds.x, soloSwitchSeconds.y);

        if (!_external && agent != null && agent.isActiveAndEnabled)
        {
            _savedSpeed = agent.speed;
            _savedAccel = agent.acceleration;
            _savedUpdateRotation = agent.updateRotation;
            _savedCaptured = true;
            agent.acceleration = agentAcceleration;
            agent.updateRotation = false;
            if (agent.isOnNavMesh)
            {
                agent.isStopped = false;
                agent.ResetPath();
            }
        }

        if (!_external)
            SetBool(_strafeHash, true);
        PlayRandom(enterSfxClips, transform.position + Vector3.up * cutCenterHeight, enterSfxVolume);

        if (logStance)
            Debug.Log($"[EnemyMagicGuardStance] {name}: 構えた（{reason}）", this);
    }

    void ExitGuard(string reason)
    {
        _guarding = false;
        _ward = null;
        _reenterAllowedAt = Time.time + reenterDelaySeconds;

        if (agent != null && agent.isActiveAndEnabled && _savedCaptured)
        {
            agent.speed = _savedSpeed;
            agent.acceleration = _savedAccel;
            agent.updateRotation = _savedUpdateRotation;
            if (agent.isOnNavMesh)
                agent.ResetPath();
        }
        _savedCaptured = false;

        if (!_external)
        {
            SetBool(_strafeHash, false);
            if (animator != null && animator.isActiveAndEnabled)
            {
                if (_moveXHash != 0) animator.SetFloat(_moveXHash, 0f);
                if (_moveZHash != 0) animator.SetFloat(_moveZHash, 0f);
            }
        }

        if (logStance)
            Debug.Log($"[EnemyMagicGuardStance] {name}: 構えを解いた（{reason}）", this);
    }

    // ── 斬る ─────────────────────────────────────────

    Vector3 CutCenter => transform.position + Vector3.up * cutCenterHeight;

    Vector3 FlatForward
    {
        get
        {
            Vector3 f = transform.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Vector3.forward : f.normalized;
        }
    }

    /// <summary>自分か守る相手へ向かってくる魔法の弾があるか（咄嗟の構え用）。</summary>
    bool IsMagicIncoming()
    {
        IReadOnlyList<IMagicGuardCuttable> list = MagicGuardCuttableRegistry.Active;
        if (list.Count == 0)
            return false;

        Vector3 center = CutCenter;
        for (int i = 0; i < list.Count; i++)
        {
            IMagicGuardCuttable c = list[i];
            if (c == null || (c is Object o && o == null) || !c.IsCuttableNow)
                continue;
            Vector3 p = c.GuardProbePosition;
            Vector3 v = c.GuardVelocity;
            Vector3 to = center - p;
            if (to.sqrMagnitude > reactiveSpotDistance * reactiveSpotDistance)
                continue;
            if (v.sqrMagnitude < 1e-4f || Vector3.Dot(to, v) <= 0f)
                continue; // 離れていく弾
            // 弾の進路が、斬れる範囲をかすめるか
            Vector3 closest = ClosestPointOnRay(p, v.normalized, center);
            if ((closest - center).sqrMagnitude <= cutReach * cutReach)
                return true;
        }
        return false;
    }

    // 怯み・ダウン・死亡のときは、構え以外の「弾だけ斬る」もしない
    bool IsHardBlocked() =>
        _player == null
        || (vitality != null && (vitality.IsDead || vitality.IsStunned))
        || (downState != null && (downState.IsDowned || downState.BlocksLocomotion()));

    void TryCutIncoming(bool showPose = true)
    {
        if (!CanCutNow)
            return;

        IReadOnlyList<IMagicGuardCuttable> list = MagicGuardCuttableRegistry.Active;
        if (list.Count == 0)
            return;

        Vector3 center = CutCenter;
        Vector3 fwd = FlatForward;
        float dt = Mathf.Max(Time.deltaTime, 1f / 60f);
        float cosArc = Mathf.Cos(guardHalfArcDegrees * Mathf.Deg2Rad);

        for (int i = list.Count - 1; i >= 0; i--)
        {
            IMagicGuardCuttable c = list[i];
            if (c == null || (c is Object o && o == null) || !c.IsCuttableNow)
                continue;

            Vector3 p0 = c.GuardProbePosition;
            Vector3 p1 = p0 + c.GuardVelocity * (dt * lookaheadFrames);
            Vector3 closest = ClosestPointOnSegment(p0, p1, center);
            if ((closest - center).sqrMagnitude > cutReach * cutReach)
                continue;

            // 正面の扇の中から来ているか。見るのは「弾が今いる場所」の向き。
            Vector3 fromDir = p0 - center;
            fromDir.y = 0f;
            if (fromDir.sqrMagnitude > 1e-4f && Vector3.Dot(fromDir.normalized, fwd) < cosArc)
                continue;

            Cut(c, closest, showPose);
            if (chainCutWindowSeconds <= 0f) return; // 連続斬り無しなら 1 振りで 1 発
        }
    }

    void Cut(IMagicGuardCuttable c, Vector3 point, bool showPose = true)
    {
        c.CutByMagicGuard(point);
        CutCount++;
        _nextCutAllowedAt = Time.time + cutRecoverSeconds;
        _chainCutUntil = Time.time + chainCutWindowSeconds;
        _cutStartedAt = Time.time;
        _cutYawSign = -_cutYawSign;
        if (showPose)
            _poseBlend = 1f; // 咄嗟の構えでも、振る瞬間には構えきっている
        _fanFlashUntil = Time.time + fanFlashSeconds;
        if (showPose && _guardLayer >= 0 && _guardCutHash != 0 && animator != null && animator.isActiveAndEnabled)
            animator.SetTrigger(_guardCutHash);

        if (cutVfxPrefab != null)
        {
            Vector3 n = point - CutCenter;
            Quaternion rot = n.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(n.normalized, Vector3.up) : transform.rotation;
            GameObject vfx = VfxPrefabUtility.Instantiate(cutVfxPrefab, point, rot);
            if (vfx != null)
            {
                vfx.transform.localScale *= cutVfxScale;
                Destroy(vfx, cutVfxLifetimeSeconds);
            }
        }

        PlayRandom(cutSfxClips, point, cutSfxVolume);

        if (logCuts)
            Debug.Log($"[EnemyMagicGuardStance] {name}: 魔法を斬った（{CutCount} 発目）", this);
    }

    static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-8f)
            return a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return a + ab * t;
    }

    static Vector3 ClosestPointOnRay(Vector3 origin, Vector3 dir, Vector3 p)
    {
        float t = Mathf.Max(0f, Vector3.Dot(p - origin, dir));
        return origin + dir * t;
    }

    // ── 動き ─────────────────────────────────────────

    void TickGuardMovement()
    {
        if (_player == null)
            return;

        if (Time.time >= _nextWardScanAt)
        {
            _ward = FindWard();
            _nextWardScanAt = Time.time + wardRescanSeconds;
        }

        Vector3 self = transform.position;
        Vector3 toPlayer = _player.position - self;
        toPlayer.y = 0f;
        Vector3 toPlayerN = toPlayer.sqrMagnitude > 1e-4f ? toPlayer.normalized : FlatForward;

        Vector3 goal;
        float speed;
        if (_ward != null)
        {
            Vector3 wardToPlayer = _player.position - _ward.position;
            wardToPlayer.y = 0f;
            goal = wardToPlayer.sqrMagnitude > 1e-4f
                ? _ward.position + wardToPlayer.normalized * wardCoverDistance
                : self;
            speed = guardMoveSpeed;
        }
        else
        {
            // 単体: 横へ回りながら少しずつ詰める。回る向きはときどき入れ替える。
            if (Time.time >= _soloSwitchAt)
            {
                _soloSide = -_soloSide;
                _soloSwitchAt = Time.time + Random.Range(soloSwitchSeconds.x, soloSwitchSeconds.y);
            }
            Vector3 side = Vector3.Cross(Vector3.up, toPlayerN) * _soloSide;
            Vector3 dir = (side * (1f - soloAdvanceShare) + toPlayerN * soloAdvanceShare).normalized;
            goal = self + dir * 2f;
            speed = soloCircleSpeed;
        }

        // 斬った直後は足を止める（振り下ろしながら滑らない）
        if (Time.time - _cutStartedAt < cutRaiseSeconds + cutChopSeconds + 0.1f)
            speed *= 0.2f;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.speed = speed;
            bool far = (goal - self).sqrMagnitude > 0.25f * 0.25f;
            if (far)
            {
                // 行き先は動いたときだけ引き直す。毎フレーム止めて引き直すとカクつく。
                if (float.IsNaN(_lastGoal.x) || (goal - _lastGoal).sqrMagnitude > 0.3f * 0.3f)
                {
                    if (NavMesh.SamplePosition(goal, out NavMeshHit hit, 2f, agent.areaMask))
                    {
                        agent.isStopped = false;
                        agent.SetDestination(hit.position);
                        _lastGoal = goal;
                    }
                    else if (_ward == null)
                    {
                        _soloSide = -_soloSide; // 壁に当たったら反対へ回る
                    }
                }
            }
            else if (!agent.isStopped)
            {
                agent.isStopped = true;
                _lastGoal = new Vector3(float.NaN, 0f, 0f);
            }
        }

        // 位置の同期を切ったまま渡された（他のスクリプト移動の後など）なら、こちらで体を付いていかせる。
        // 放っておくとエージェントだけが歩いて、体はその場で固まる。
        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh && !agent.updatePosition)
            transform.position = agent.nextPosition;

        // 常にプレイヤーを向く（正面の扇で受けるため）
        if (toPlayer.sqrMagnitude > 1e-4f)
        {
            Quaternion want = Quaternion.LookRotation(toPlayerN, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, want, turnSpeedDegrees * Time.deltaTime);
        }

        // 横歩きの Animator。なめらかに寄せる
        Vector3 vel = Time.deltaTime > 1e-5f ? (transform.position - _lastPos) / Time.deltaTime : Vector3.zero;
        vel.y = 0f;
        Vector3 local = transform.InverseTransformDirection(vel);
        float norm = Mathf.Max(0.1f, guardMoveSpeed);
        SetBool(_strafeHash, true);
        SetFloatDamped(_moveXHash, Mathf.Clamp(local.x / norm, -1f, 1f));
        SetFloatDamped(_moveZHash, Mathf.Clamp(local.z / norm, -1f, 1f));
        SetFloatDamped(_speedHash, vel.magnitude);
        SetBool(_moveHash, vel.sqrMagnitude > 0.04f);
    }

    /// <summary>守る相手を探す（外部制御用）。</summary>
    public Transform FindWardPublic() => FindWard();

    Transform FindWard()
    {
        Transform best = null;
        float bestD = wardSearchRadius * wardSearchRadius;
        Vector3 self = transform.position;

        List<EnemyCombatVitality> list = AllVitalities();
        for (int i = 0; i < list.Count; i++)
        {
            EnemyCombatVitality v = list[i];
            if (v == null || v == vitality || v.IsDead || !v.isActiveAndEnabled)
                continue;
            if (!HasWardComponent(v.gameObject))
                continue;
            float d = (v.transform.position - self).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = v.transform;
            }
        }
        return best;
    }

    static readonly List<EnemyCombatVitality> s_vitalityScratch = new List<EnemyCombatVitality>();
    static int s_vitalityScratchFrame = -1;

    static List<EnemyCombatVitality> AllVitalities()
    {
        if (s_vitalityScratchFrame != Time.frameCount)
        {
            s_vitalityScratchFrame = Time.frameCount;
            s_vitalityScratch.Clear();
            s_vitalityScratch.AddRange(Object.FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None));
        }
        return s_vitalityScratch;
    }

    bool HasWardComponent(GameObject go)
    {
        if (wardComponentTypeNames == null)
            return false;
        for (int i = 0; i < wardComponentTypeNames.Length; i++)
        {
            string n = wardComponentTypeNames[i];
            if (!string.IsNullOrEmpty(n) && go.GetComponent(n) != null)
                return true;
        }
        return false;
    }

    // ── 姿勢 ─────────────────────────────────────────

    void ApplyPose()
    {
        if (_guardLayer >= 0 && animator != null && animator.isActiveAndEnabled)
        {
            animator.SetLayerWeight(_guardLayer, SmoothStep01(_poseBlend));
            return;
        }
        if (pose == null || !pose.IsUsable)
            return;
        // 突進が姿勢を使っている間は触らない
        if (spinCharge != null && spinCharge.IsBusy)
            return;

        if (_poseBlend <= 0.0001f)
        {
            if (pose.Blend01 > 0f || pose.ExtraBladePitchDegrees != 0f)
            {
                pose.Blend01 = 0f;
                pose.ExtraBladePitchDegrees = 0f;
                pose.ExtraBladeYawDegrees = 0f;
                pose.ExtraRearHandUp = 0f;
                pose.TorsoLeanOverrideDegrees = -1f;
            }
            return;
        }

        float pitch = guardBladePitch;
        float yaw = 0f;
        float lean = guardTorsoLean;

        // 待機の揺れ
        if (idleSwayDegrees > 0f)
        {
            pitch += Mathf.Sin(Time.time * 2.1f) * idleSwayDegrees * 0.6f;
            yaw += Mathf.Sin(Time.time * 1.3f + 0.7f) * idleSwayDegrees;
        }

        // 斬り: 振り上げ → 振り下ろし → 構えに戻る
        float t = Time.time - _cutStartedAt;
        float tRaise = cutRaiseSeconds, tChop = tRaise + cutChopSeconds, tBack = tChop + cutReturnSeconds;
        if (t >= 0f && t < tBack)
        {
            if (t < tRaise)
            {
                float u = t / tRaise;
                pitch = Mathf.Lerp(pitch, cutRaisePitch, u);
                yaw = Mathf.Lerp(yaw, -cutYaw * _cutYawSign, u);
            }
            else if (t < tChop)
            {
                float u = (t - tRaise) / cutChopSeconds;
                u = u * u; // 振り下ろしは加速
                pitch = Mathf.Lerp(cutRaisePitch, cutChopPitch, u);
                yaw = Mathf.Lerp(-cutYaw * _cutYawSign, cutYaw * _cutYawSign, u);
                lean = guardTorsoLean + 14f * u;
            }
            else
            {
                float u = (t - tChop) / cutReturnSeconds;
                u = 1f - (1f - u) * (1f - u); // 戻りは減速
                pitch = Mathf.Lerp(cutChopPitch, pitch, u);
                yaw = Mathf.Lerp(cutYaw * _cutYawSign, yaw, u);
                lean = Mathf.Lerp(guardTorsoLean + 14f, guardTorsoLean, u);
            }
        }

        pose.Blend01 = SmoothStep01(_poseBlend);
        pose.ExtraBladePitchDegrees = pitch;
        pose.ExtraBladeYawDegrees = yaw;
        pose.ExtraRearHandUp = guardRearHandUp;
        pose.TorsoLeanOverrideDegrees = lean;
    }

    static float SmoothStep01(float x) => x * x * (3f - 2f * x);

    // ── 印 ───────────────────────────────────────────

    void ApplyIndicators()
    {
        float vis = SmoothStep01(_poseBlend);
        // 斬った直後の戻り（＝魔法が通る窓）は扇と刃の光を落として見せる。光が戻ったらまた斬れる
        if (!CanCutNow && Time.time >= _fanFlashUntil)
            vis *= 0.3f;
        float flash = Time.time < _fanFlashUntil ? Mathf.Lerp(1f, fanFlashBoost, (_fanFlashUntil - Time.time) / fanFlashSeconds) : 1f;
        ApplyBladeGlow(vis, flash);
        ApplyFan(vis, flash);
    }

    void ApplyFan(float vis, float flash)
    {
        if (!showGroundFan)
            return;

        if (vis <= 0.001f)
        {
            if (_fanGo != null && _fanGo.activeSelf)
                _fanGo.SetActive(false);
            return;
        }

        if (_fanGo == null)
            BuildFan();
        if (_fanGo == null)
            return;
        if (!_fanGo.activeSelf)
            _fanGo.SetActive(true);

        // 体の回転に付いていく（親は自分）。高さだけ床に合わせる
        _fanGo.transform.localPosition = new Vector3(0f, fanHeight, 0f);
        _fanGo.transform.localRotation = Quaternion.identity;
        // 入るときは小さい扇がふわっと開く
        float s = Mathf.Lerp(0.6f, 1f, vis);
        _fanGo.transform.localScale = new Vector3(s, 1f, s);

        Color tint = new Color(1f, 1f, 1f, Mathf.Clamp01(vis * flash));
        _fanMat.color = tint;
    }

    void BuildFan()
    {
        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null)
            return;

        _fanGo = new GameObject("GuardFan");
        _fanGo.transform.SetParent(transform, false);
        MeshFilter mf = _fanGo.AddComponent<MeshFilter>();
        _fanRenderer = _fanGo.AddComponent<MeshRenderer>();
        _fanRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _fanRenderer.receiveShadows = false;
        _fanMat = new Material(sh) { renderQueue = 3100 };
        _fanRenderer.sharedMaterial = _fanMat;

        // 扇: 中心は透明、縁に向かって濃く、縁に明るい線
        const int seg = 28;
        float r = cutReach;
        float rim = 0.12f;
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        Color inner = fanColor; inner.a *= 0.15f;
        for (int i = 0; i <= seg; i++)
        {
            float a = Mathf.Lerp(-guardHalfArcDegrees, guardHalfArcDegrees, i / (float)seg) * Mathf.Deg2Rad;
            Vector3 d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            verts.Add(d * 0.35f); cols.Add(inner);
            verts.Add(d * (r - rim)); cols.Add(fanColor);
            verts.Add(d * (r - rim)); cols.Add(fanRimColor);
            verts.Add(d * r); cols.Add(fanRimColor);
        }
        for (int i = 0; i < seg; i++)
        {
            int a = i * 4, b = (i + 1) * 4;
            tris.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            tris.AddRange(new[] { a + 2, b + 2, a + 3, a + 3, b + 2, b + 3 });
        }
        var mesh = new Mesh { name = "GuardFanMesh" };
        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mf.sharedMesh = mesh;
    }

    void ApplyBladeGlow(float vis, float flash)
    {
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        if (bladeRenderer == null)
            return;
        Material[] mats = bladeRenderer.sharedMaterials;
        if (bladeGlowMaterialIndex >= mats.Length || mats[bladeGlowMaterialIndex] == null)
            return;

        if (!_bladeBaseCaptured)
        {
            Material m = mats[bladeGlowMaterialIndex];
            _bladeBaseEmission = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.black;
            _bladeBaseCaptured = true;
        }

        if (vis <= 0.0001f)
        {
            bladeRenderer.SetPropertyBlock(null, bladeGlowMaterialIndex);
            return;
        }

        bladeRenderer.GetPropertyBlock(_mpb, bladeGlowMaterialIndex);
        _mpb.SetColor("_EmissionColor", Color.Lerp(_bladeBaseEmission, bladeGuardEmission * flash, vis));
        bladeRenderer.SetPropertyBlock(_mpb, bladeGlowMaterialIndex);
    }

    Renderer FindBladeRenderer()
    {
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r.name.IndexOf("blade", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return r;
        }
        return null;
    }

    // ── 小物 ─────────────────────────────────────────

    void PlayRandom(AudioClip[] clips, Vector3 at, float volume)
    {
        if (clips == null || clips.Length == 0)
            return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        CombatOneShotAudio.PlayAtPoint(clip, at, volume, 0.95f, 1.05f);
    }

    void ResolvePlayer()
    {
        if (_player != null)
            return;
        GameObject go = GameObject.FindGameObjectWithTag(playerTag);
        if (go != null)
            _player = go.transform;
    }

    int HashIfExists(string param, AnimatorControllerParameterType type)
    {
        if (animator == null || string.IsNullOrEmpty(param) || animator.runtimeAnimatorController == null)
            return 0;
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == type && p.name == param)
                return p.nameHash;
        }
        return 0;
    }

    void SetBool(int hash, bool v)
    {
        if (hash != 0 && animator != null && animator.isActiveAndEnabled)
            animator.SetBool(hash, v);
    }

    void SetFloatDamped(int hash, float v)
    {
        if (hash != 0 && animator != null && animator.isActiveAndEnabled)
            animator.SetFloat(hash, v, animatorDampSeconds, Time.deltaTime);
    }

    void OnDrawGizmosSelected()
    {
        if (!drawGizmos)
            return;
        Vector3 c = transform.position + Vector3.up * cutCenterHeight;
        Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.6f);
        Gizmos.DrawWireSphere(c, cutReach);
        Vector3 f = transform.forward; f.y = 0f; f.Normalize();
        Gizmos.DrawLine(c, c + Quaternion.AngleAxis(guardHalfArcDegrees, Vector3.up) * f * cutReach);
        Gizmos.DrawLine(c, c + Quaternion.AngleAxis(-guardHalfArcDegrees, Vector3.up) * f * cutReach);
        if (_ward != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position, _ward.position);
        }
    }
}
