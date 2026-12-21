using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// ウィザードの戦闘AI。モジュール型（Treant / AngryMushroom と同形）。
///
/// 役割: 単体で強い敵ではなく「隊列を意味あるものにする敵」。
/// weight 1 のためプレイヤーの剣ヒットスタンで詠唱が潰れる。つまり近づけば黙る。
/// 逆に近づけない状況（前衛の雑魚が生きている、通路が塞がっている）では撃ち続ける。
///
/// 呪文を増やすときは WizardAttackBase 派生を同じ GameObject に足すだけでよい。
/// attacks[] が空なら自動収集する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-44)]
[RequireComponent(typeof(NavMeshAgent))]
public sealed class WizardCombatAI : MonoBehaviour, IEnemyAbsorbCancelReceiver
{
    enum State
    {
        Roam,
        Combat,
        Attack,
        /// <summary>吸収されて離脱している最中。足も向きも離脱側が握る。</summary>
        Escape,
    }

    [Header("参照（空なら自動取得）")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] Health health;
    [SerializeField] Animator animator;
    [SerializeField] EnemyVisionSensor vision;
    [Tooltip("中立/敵対ステータス。未設定なら常に敵対（従来挙動）。")]
    [SerializeField] EnemyStance stance;
    [SerializeField] EnemyCombatVitality combatVitality;
    [Tooltip("呪文の発射位置。杖の先端に空オブジェクトを置いて割り当てる。")]
    [SerializeField] Transform castOrigin;

    [Tooltip("ON: 呪文は魔法陣の位置（体から見た決まった場所。MagicCastAnchorSettings）から出す。プレイヤーと同じ位置。\n"
        + "OFF: castOrigin（杖先など）から出す。")]
    [SerializeField] bool useMagicCastAnchor = true;

    [Header("呪文モジュール（空なら同一 GameObject から自動収集）")]
    [SerializeField] WizardAttackBase[] attacks;

    [Header("接敵・間合い")]
    [SerializeField, Min(0.5f)] float chaseSpeed = 2.3f;
    [SerializeField, Min(0.5f)] float retreatSpeed = 2.0f;
    [Tooltip("これより近いと後退する。")]
    [SerializeField, Min(0.5f)] float preferredMinRange = 4.5f;
    [Tooltip("これより遠いと詰める。")]
    [SerializeField, Min(0.5f)] float preferredMaxRange = 9f;
    [SerializeField, Min(0f)] float globalAttackGapSeconds = 0.55f;
    [Tooltip("吸収されたあとの隙。通常の globalAttackGap より長く取ること。\n" +
             "ここが短いと『詠唱を潰した直後に同じ相手が撃ち返してくる』ため、\n" +
             "吸収の報酬がスキル奪取だけになり、吸収した実感が消える。")]
    [UnityEngine.Serialization.FormerlySerializedAs("justDodgedGapSeconds")]
    [SerializeField, Min(0f)] float absorbedGapSeconds = 2.4f;
    [SerializeField] bool enableAttacks = true;
    [SerializeField, Range(1f, 90f)] float attackMaxFacingDeltaDegrees = 35f;
    [Tooltip("近接帯とみなす距離。ここ以下だと Melee 帯の呪文を優先する。")]
    [SerializeField, Min(0.5f)] float meleeBandMax = 3f;
    [SerializeField, Min(0.05f)] float disengageAfterUnseenSeconds = 5f;

    [Header("吸収された後の離脱")]
    [Tooltip("詠唱を潰されたら間合いを取り直す。切ると隙だけ入って棒立ちになる。")]
    [UnityEngine.Serialization.FormerlySerializedAs("retreatAfterJustDodge")]
    [SerializeField] bool retreatAfterAbsorb = true;
    [Tooltip("ゲートワープ。空なら同一 GameObject から自動取得。無ければ地上後退にフォールバック。")]
    [SerializeField] WizardGateBlinkRetreat gateRetreat;
    [Tooltip("地上後退にフォールバックしたときの後退時間。")]
    [SerializeField, Min(0f)] float groundRetreatSeconds = 1.3f;
    [Tooltip("地上後退の速さ倍率。逃げ足なので retreatSpeed より速くてよい。")]
    [SerializeField, Min(0.1f)] float groundRetreatSpeedMultiplier = 1.35f;

    [Header("逃げの追加条件")]
    [Tooltip("プレイヤーがこの距離まで詰めてきたらワープで離脱する。\n"
        + "剣で殴り殺せてしまうと、プレイヤーはドレインホールを一度も押さずに終わる。\n"
        + "『近づいても倒せない』を作ることで、初めて別の手を探しにいく。")]
    [SerializeField] bool escapeWhenPlayerClose = true;
    [SerializeField, Min(0.5f)] float escapePlayerDistance = 4.5f;
    [Tooltip("被弾したらワープで離脱する。殴られ続ける状況そのものを成立させない。")]
    [SerializeField] bool escapeOnDamage = true;
    [Tooltip("離脱要求の間引き。ワープ自体の待ちは WizardGateBlinkRetreat 側が持つ。")]
    [SerializeField, Min(0f)] float escapeRequestCooldownSeconds = 1.2f;

    float _nextEscapeRequestTime;
    bool _shootAfterBlink;

    [Header("射線")]
    [Tooltip("ON: 呪文の通り道が壁で塞がっているあいだは撃たず、射線が通る位置まで詰める。\n\n"
        + "<b>『見えている』と『撃てる』は別物。</b>見張りの中継や被弾で交戦に入ると、"
        + "通路の角の向こうにいる相手にも詠唱を始めてしまい、弾が全部通路の壁で潰れる。")]
    [SerializeField] bool requireLineOfFire = true;
    [Tooltip("射線チェックの太さ（m）。弾の当たり判定半径より少し太くしておくと、"
        + "アーチの縁をかすめて消える弾も拾える。")]
    [SerializeField, Min(0f)] float lineOfFireProbeRadius = 0.3f;

    static readonly RaycastHit[] s_lineOfFireHits = new RaycastHit[16];

    
[Header("見張りとの視界共有")]
    [Tooltip("周囲の EnemyVisionSpotter（目玉）が捉えたプレイヤーを、自分の視界として扱う。")]
    [SerializeField] bool useSpotterNetwork = true;
    [Tooltip("この距離内の見張りから索敵結果を受け取る。")]
    [SerializeField, Min(1f)] float spotterLinkRadius = 16f;

    [Header("徘徊")]
    [SerializeField] Transform roamCenter;
    [SerializeField, Min(1f)] float roamRadius = 5f;
    [SerializeField, Min(0.1f)] float roamWalkSpeed = 1.0f;
    [SerializeField, Min(0.15f)] float roamArriveDistance = 0.6f;
    [SerializeField] Vector2 roamIdleWaitSeconds = new Vector2(3.5f, 7f);
    [SerializeField, Min(0.1f)] float roamRepickIntervalSeconds = 0.75f;

    [Header("Animator")]
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMoveBoolParam = "Move";
    [SerializeField] string animatorRunBoolParam = "IsRunning";
    [SerializeField, Min(0f)] float animatorSpeedScale = 1f;
    [SerializeField, Min(0f)] float animatorSpeedSmoothing = 12f;

    [Header("対象")]
    [SerializeField] string playerTag = "Player";

    [Header("デバッグ")]
    [SerializeField] bool debugAttackSelection;

    State _state = State.Roam;
    WizardAttackContext _attackContext;
    WizardAttackBase _activeAttack;
    Coroutine _attackRoutine;
    Coroutine _escapeRoutine;
    bool _escapeRunning; // RunEscapeRoutine が走っている間だけ true。StartEscapeRoutine を参照
    Transform _player;

    bool _engaged;
    float _lastSeenPlayerTime = -999f;
    float _nextAnyAttackTime;
    float _nextAttackDebugLogTime;

    Vector3 _fixedRoamCenterXZ;
    bool _roamWaitingIdle;
    float _roamIdleUntil;
    float _nextRoamRepick;

    float _animSpeedSmoothed;
    int _animSpeedId, _animMoveId, _animRunId;
    bool _hasAnimSpeed, _hasAnimMove, _hasAnimRun;

    void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (health == null) health = GetComponent<Health>();
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        if (vision == null) vision = GetComponent<EnemyVisionSensor>();
        if (stance == null)
            stance = EnemyStance.ResolveIn(this);
        if (combatVitality == null) combatVitality = GetComponent<EnemyCombatVitality>();
        if (gateRetreat == null) gateRetreat = GetComponent<WizardGateBlinkRetreat>();

        // 子まで見る。装備した杖が持ち込む呪文モジュールは子として生える。
        if (attacks == null || attacks.Length == 0)
            attacks = GetComponentsInChildren<WizardAttackBase>(true);

        Vector3 c = roamCenter != null ? roamCenter.position : transform.position;
        _fixedRoamCenterXZ = new Vector3(c.x, 0f, c.z);

        _attackContext = new WizardAttackContext
        {
            Self = transform,
            Agent = agent,
            Health = health,
            Vitality = combatVitality,
            Animator = animator,
            CastOrigin = useMagicCastAnchor ? MagicCastAnchor.EnsureAnchor(transform) : castOrigin,
            AngularSpeed = 720f,
            PlayerTag = playerTag,
        };

        CacheAnimatorParameters();
    }

    /// <summary>
    /// 吸収以外の理由（接近・被弾）でも離脱させる。
    /// retreatAfterAbsorb は「吸収されたとき」の設定なので、ここでは見ない。
    /// </summary>
    void TryBeginEscape()
    {
        if (_escapeRoutine != null)
            return;
        // 魔法の発動中（詠唱・発射・その後の硬直）は転移しない（2026-11-18 本人「ウィザードは魔法発動中はワープしないようにしよう」）。
        // 詠唱の途中で消えると、狙っていた魔法も、吸う・斬るの読み合いも消える。撃ち終わってまだ近ければ、その時に逃げる
        // （間引きの時刻はここでは進めない）。詠唱を吸われた後の離脱（BeginAbsorbRetreat）は、詠唱を畳んでから来るので別。
        if (_attackRoutine != null)
            return;
        // 転移を封じられている間は逃げない（剣で斬れる時間。2026-10-22）
        if (gateRetreat != null && gateRetreat.IsSealed)
            return;
        if (Time.time < _nextEscapeRequestTime)
            return;
        if (health != null && health.IsDead)
            return;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        Transform player = FindPlayer();
        if (player == null)
            return;

        _nextEscapeRequestTime = Time.time + escapeRequestCooldownSeconds;
        StartEscapeRoutine(player);
    }

    void HandleDamagedForEscape(float damage, DamageHitContext context)
    {
        if (damage <= 0f)
            return;

        // 魔法（奪った技・魔法の弾）を当てられたら、しばらく転移できない（2026-10-22 本人）
        if (context.IsSkillDamage && gateRetreat != null)
        {
            bool wasSealed = gateRetreat.IsSealed;
            gateRetreat.Seal(gateRetreat.SealSeconds);
            if (!wasSealed)
                EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
            return;
        }

        if (!escapeOnDamage)
            return;

        TryBeginEscape();
    }

    void LateUpdate()
    {
        // 詰められたら逃げる。Update の状態機械には触らず、条件が立った時だけ割り込む。
        if (!escapeWhenPlayerClose || _escapeRoutine != null)
            return;

        Transform player = FindPlayer();
        if (player == null)
            return;

        Vector3 d = player.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude <= escapePlayerDistance * escapePlayerDistance)
            TryBeginEscape();
    }

    void OnEnable()
    {
        if (health != null)
            health.DamageApplied += HandleDamagedForEscape;

        if (health != null)
            health.DamageApplied += OnDamaged;
    }

    void OnDisable()
    {
        if (health != null)
            health.DamageApplied -= HandleDamagedForEscape;

        if (health != null)
            health.DamageApplied -= OnDamaged;
        StopEscapeRoutine();
        StopAttackRoutine();
    }

    void Update()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        if (agent == null || !agent.isActiveAndEnabled)
            return;

        if (health != null && health.IsDead)
        {
            StopEscapeRoutine();
            StopAttackRoutine();
            StopAgent();
            DriveLocomotionAnimator(0f, false, false);
            return;
        }

        // weight 1 の約束: 殴られてスタンした瞬間に詠唱が消える。
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            StopEscapeRoutine();
            StopAttackRoutine();
            StopAgent();
            DriveLocomotionAnimator(0f, false, false);
            return;
        }

        if (!agent.isOnNavMesh)
        {
            if (!NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, Mathf.Max(roamRadius, 12f), 48f))
            {
                DriveLocomotionAnimator(0f, false, false);
                return;
            }
        }

        UpdateEngagement();

        switch (_state)
        {
            case State.Attack:
                // 詠唱中は Execute 側が向きと足を制御する
                break;
            case State.Escape:
                // 離脱中は RunEscapeRoutine 側が向きと足を制御する
                break;
            case State.Combat:
                TickCombat();
                break;
            default:
                TickRoam();
                break;
        }

        float planarSpeed = new Vector3(agent.velocity.x, 0f, agent.velocity.z).magnitude;
        DriveLocomotionAnimator(planarSpeed, planarSpeed > 0.05f, false);
    }

    /// <summary>
    /// 自前の目 + 見張りの中継。目玉が生きているうちは、自分から見えていなくても撃てる。
    /// 逆に目玉を全部潰されると自前の視界だけに戻る＝これがプレイヤー側の対処法になる。
    /// </summary>
    bool ResolvePlayerVisible()
    {
        // 中立のあいだはプレイヤーを敵として認識しない。
        if (stance != null && !stance.IsHostile)
            return false;
        if (stance != null && stance.HasFreshAggroMemory)
            return true;

        if (vision != null && vision.PlayerVisibleNow)
            return true;

        if (!useSpotterNetwork)
            return false;

        return EnemyVisionSpotter.TryGetRelayingSpotter(transform.position, spotterLinkRadius, out _);
    }

    void UpdateEngagement()
    {
        bool seesPlayer = ResolvePlayerVisible();
        if (seesPlayer)
        {
            _engaged = true;
            _lastSeenPlayerTime = Time.time;
            if (_state == State.Roam)
                _state = State.Combat;
        }
        else if (_engaged && Time.time - _lastSeenPlayerTime >= disengageAfterUnseenSeconds)
        {
            _engaged = false;
            if (_state == State.Combat)
                _state = State.Roam;
        }
    }

    void TickCombat()
    {
        Transform player = FindPlayer();
        if (player == null || !_engaged)
        {
            _state = State.Roam;
            return;
        }

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;

        _attackContext.FaceTarget(player.position);

        // 射線が壁で塞がっている: 撃たずに詰める。
        // 通路の角越しに詠唱すると弾が必ず壁で潰れるので、通るところまで出てくる。
        // 後退より優先する ―― 下がると通路の奥へ入り込んで、ますます撃てなくなる。
        if (!HasLineOfFire(player))
        {
            agent.isStopped = false;
            agent.speed = chaseSpeed;
            agent.stoppingDistance = 0.5f;
            agent.SetDestination(player.position);
            LogAttack(dist, "no line of fire");
            return;
        }

        // 近すぎる: 間合いを取り直す
        if (dist < preferredMinRange)
        {
            agent.isStopped = false;
            agent.speed = retreatSpeed;
            agent.stoppingDistance = 0.35f;
            Vector3 retreat = transform.position + (-toPlayer.normalized) * 2.5f;
            if (NavMesh.SamplePosition(retreat, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                agent.SetDestination(hit.position);
            TryStartAttack(player, dist);
            return;
        }

        // 遠すぎる: 詰める
        if (dist > preferredMaxRange)
        {
            agent.isStopped = false;
            agent.speed = chaseSpeed;
            agent.stoppingDistance = preferredMaxRange * 0.85f;
            agent.SetDestination(player.position);
            return;
        }

        // 適正距離: 止まって撃つ
        agent.isStopped = true;
        TryStartAttack(player, dist);
    }

    /// <summary>
    /// 呪文の弾が壁に当たらずプレイヤーまで届くか。
    ///
    /// 弾（<see cref="EnemyRangedProjectile.Launch"/>）は<b>詠唱位置の高さで水平に</b>飛び、
    /// 床との接触は無視して壁・アーチでだけ消える。ここも同じ条件で見る:
    /// 詠唱位置から水平に弾の太さで掃き、床っぽい面（上向きの法線）は数えない。
    /// </summary>
    bool HasLineOfFire(Transform player)
    {
        if (!requireLineOfFire || player == null)
            return true;

        Vector3 origin = _attackContext.ResolveCastPosition();
        // 杖先が壁にめり込んでいる場合も拾えるよう、体の中心から掃く。
        Vector3 start = new Vector3(transform.position.x, origin.y, transform.position.z);
        Vector3 end = new Vector3(player.position.x, origin.y, player.position.z);

        Vector3 delta = end - start;
        float distance = delta.magnitude;
        if (distance < 0.05f)
            return true;

        Vector3 dir = delta / distance;
        int count = Physics.SphereCastNonAlloc(
            start,
            Mathf.Max(0.01f, lineOfFireProbeRadius),
            dir,
            s_lineOfFireHits,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = s_lineOfFireHits[i];
            Collider col = hit.collider;
            if (col == null)
                continue;
            if (col.transform == transform || col.transform.IsChildOf(transform))
                continue;
            if (col.transform == player || col.transform.IsChildOf(player))
                continue;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(col))
                continue;

            // 床・坂は弾がすり抜けるので遮蔽に数えない（distance 0 の初期重なりは法線が当てにならないので数える）。
            if (hit.distance > 0f && hit.normal.y > 0.55f)
                continue;

            return false;
        }

        return true;
    }


    void TryStartAttack(Transform player, float dist)
    {
        if (!enableAttacks
            || _attackRoutine != null
            || _escapeRoutine != null
            || Time.time < _nextAnyAttackTime)
            return;

        WizardAttackBase selected = SelectAttack(dist);
        if (selected == null)
        {
            LogAttack(dist, "no usable spell");
            return;
        }

        float maxFacing = selected.GetMaxFacingDeltaDegrees(attackMaxFacingDeltaDegrees);
        float facingDelta = _attackContext.GetPlanarFacingDeltaDegrees(player.position);
        if (facingDelta > maxFacing)
        {
            LogAttack(dist, $"facing {facingDelta:F0} > {maxFacing:F0}");
            return;
        }

        if (!selected.TryPayCost(_attackContext))
        {
            LogAttack(dist, "cost unpaid");
            return;
        }

        _activeAttack = selected;
        _attackRoutine = StartCoroutine(RunAttackRoutine(selected, player));
    }

    WizardAttackBase SelectAttack(float dist)
    {
        WizardAttackBand preferred = dist <= meleeBandMax ? WizardAttackBand.Melee : WizardAttackBand.Ranged;

        WizardAttackBase best = FindBestAttackInBand(preferred, dist);
        if (best != null)
            return best;

        WizardAttackBand other = preferred == WizardAttackBand.Melee
            ? WizardAttackBand.Ranged
            : WizardAttackBand.Melee;
        return FindBestAttackInBand(other, dist);
    }

    WizardAttackBase FindBestAttackInBand(WizardAttackBand band, float dist)
    {
        if (attacks == null)
            return null;

        WizardAttackBase best = null;
        float bestScore = float.NegativeInfinity;

        for (int i = 0; i < attacks.Length; i++)
        {
            WizardAttackBase attack = attacks[i];
            if (attack == null || !attack.isActiveAndEnabled || attack.AttackBand != band)
                continue;

            float score = attack.GetSelectionScore(_attackContext, dist);
            if (score <= float.NegativeInfinity || score <= bestScore)
                continue;

            best = attack;
            bestScore = score;
        }

        return best;
    }

    IEnumerator RunAttackRoutine(WizardAttackBase attack, Transform player)
    {
        _state = State.Attack;
        _attackContext.Animator = animator;
        _attackContext.StopForAttack();
        DriveLocomotionAnimator(0f, false, false);

        // 強奪システムに「今どの呪文を撃っているか」を知らせる。
        // これがないとジャストドッジしてもスキルが盗めない。
        EnemySkillRewardOnDeath skillReward = EnemySkillRewardOnDeath.FindOn(transform);
        skillReward?.BeginAttack(attack.AttackId);

        try
        {
            yield return attack.Execute(_attackContext, player);

            if (attack.RecoverySeconds > 0f)
                yield return new WaitForSeconds(attack.RecoverySeconds);
        }
        finally
        {
            skillReward?.EndAttack(attack.AttackId);
            ApplyAttackTempo(attack, globalAttackGapSeconds);
            FinishAttackRoutine();
        }
    }

    /// <summary>
    /// 「1発撃った」ことにして次までの間を空ける。
    ///
    /// 中断経路（<see cref="StopAttackRoutine(float, WizardAttackBase)"/>）からも必ず通すこと。
    /// StopCoroutine はイテレータを Dispose しないので RunAttackRoutine の finally が走らない。
    /// ここを通さないと、詠唱を潰された個体だけがクールダウン 0 のまま撃ち続ける。
    /// </summary>
    void ApplyAttackTempo(WizardAttackBase attack, float gapSeconds)
    {
        float gap = Mathf.Max(0f, gapSeconds);

        if (attack != null)
        {
            attack.MarkUsed();
            attack.ApplyGlobalGap(gap);
        }

        _nextAnyAttackTime = Mathf.Max(_nextAnyAttackTime, Time.time + gap);
    }

    void FinishAttackRoutine()
    {
        _activeAttack = null;
        _attackRoutine = null;

        // 離脱中に攻撃を畳んだ場合、ステートは離脱側が持っている。奪い返さない。
        if (_state != State.Escape)
            _state = _engaged ? State.Combat : State.Roam;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
            agent.isStopped = false;
    }

    /// <summary>
    /// 吸収（＝スキル奪取）された。畳み方は呪文コンポーネント側の設定に従う。
    /// 呼ばれるのは奪取処理のあとなので、ここで attackId を消しても奪取は落ちない。
    /// </summary>
    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info)
    {
        // 弾が飛んでいる間に詠唱の硬直が明けて _activeAttack が空になることがある。
        // その場合は弾が持っている attackId から、設定を持つ呪文を引き直す。
        WizardAttackBase attack = _activeAttack ?? FindAttackById(info.AttackId);
        if (attack == null)
            return;

        switch (attack.AbsorbCancelMode)
        {
            case EnemyAbsorbCancelMode.CancelDodgedInstanceOnly:
                if (attack.CancelDodgedInstance(_attackContext, in info))
                    EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
                break;

            case EnemyAbsorbCancelMode.CancelWholeAttack:
                // 飛び道具は本体の中断だけでは消えない。吸収された弾も一緒に落とす。
                EnemyAbsorbCancelUtility.CancelDodgedInstance(in info);
                // 弾の飛行中に硬直が明けていると _attackRoutine は既に無い。
                // その経路でも隙が要るので、引き直した attack を渡して必ず待たせる。
                StopAttackRoutine(absorbedGapSeconds, attack);
                EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
                BeginAbsorbRetreat();
                break;

            case EnemyAbsorbCancelMode.None:
            default:
                break;
        }
    }

    // ------------------------------------------------------------------
    // 吸収されたあとの離脱
    // ------------------------------------------------------------------

    /// <summary>
    /// 詠唱を潰されたら間合いを取り直す。
    ///
    /// 隙だけ入れて棒立ちにすると、プレイヤーは「吸収した」のではなく「待たされた」と受け取る。
    /// 相手が下がることで初めて、吸収が盤面を動かした操作になる。
    /// </summary>
    void BeginAbsorbRetreat()
    {
        if (!retreatAfterAbsorb || _escapeRoutine != null)
            return;
        if (health != null && health.IsDead)
            return;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        Transform player = FindPlayer();
        if (player == null)
            return;

        StartEscapeRoutine(player);
    }

    /// <summary>
    /// 離脱を始める。StartCoroutine の戻り値をそのまま _escapeRoutine に入れてはいけない。
    ///
    /// <see cref="RunEscapeRoutine"/> は一度も待たずに終わることがある（ワープが再使用待ちで、
    /// しかも既に十分離れていて歩いて下がる必要もない。遠くから撃たれたときに起きやすい）。
    /// そのときは StartCoroutine が返る前に finally が _escapeRoutine = null を済ませているので、
    /// 戻り値を代入すると「終わったコルーチン」が残る。_escapeRoutine != null は離脱と攻撃の両方を
    /// 塞いでいるので、スタンか死亡で片付くまで、逃げも撃ちもしない個体になる。
    /// </summary>
    void StartEscapeRoutine(Transform player)
    {
        Coroutine routine = StartCoroutine(RunEscapeRoutine(player));
        if (_escapeRunning)
            _escapeRoutine = routine;
    }

    IEnumerator RunEscapeRoutine(Transform player)
    {
        _escapeRunning = true;
        _shootAfterBlink = false;
        _state = State.Escape;
        _attackContext.Animator = animator;

        try
        {
            // ゲートが使えるならワープ。使えない（再使用待ち・逃げ場なし）なら歩いて下がる。
            if (gateRetreat != null && gateRetreat.CanEscape(_attackContext, player))
            {
                yield return gateRetreat.Execute(_attackContext, player);
                // 転移したらすぐ撃つ（2026-10-22 本人）。呪文の待ちも空ける
                if (gateRetreat.LastTeleported)
                {
                    _nextAnyAttackTime = Time.time;
                    if (attacks != null)
                        for (int i = 0; i < attacks.Length; i++)
                            if (attacks[i] != null) attacks[i].ResetCooldown();
                    _shootAfterBlink = true;
                }
            }

            // 転移した・転移の詠唱を吸われた（封じられた。剣で斬れる時間）なら歩いて下がらない
            bool sealedNow = gateRetreat != null && gateRetreat.IsSealed;
            if (!_shootAfterBlink && !sealedNow && ShouldKeepRetreatingOnFoot(player))
                yield return GroundRetreat(player);
        }
        finally
        {
            _escapeRunning = false;
            _escapeRoutine = null;
            _state = _engaged ? State.Combat : State.Roam;

            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.isStopped = false;
        }

        if (_shootAfterBlink && player != null && health != null && !health.IsDead)
        {
            _shootAfterBlink = false;
            _state = State.Combat;
            _engaged = true;
            Vector3 d = player.position - transform.position; d.y = 0f;
            _attackContext.FaceTargetImmediate(player.position);
            TryStartAttack(player, d.magnitude);
        }
    }

    /// <summary>ワープが不発（または未搭載）で、まだ近すぎるなら足で下がる。</summary>
    bool ShouldKeepRetreatingOnFoot(Transform player)
    {
        if (player == null || groundRetreatSeconds <= 0f)
            return false;
        if (health != null && health.IsDead)
            return false;

        Vector3 to = player.position - transform.position;
        to.y = 0f;
        return to.magnitude < preferredMaxRange;
    }

    IEnumerator GroundRetreat(Transform player)
    {
        float elapsed = 0f;

        while (elapsed < groundRetreatSeconds)
        {
            if (player == null)
                yield break;
            if (health != null && health.IsDead)
                yield break;
            if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
                yield break;
            if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
                yield break;

            Vector3 away = transform.position - player.position;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f)
                away = -transform.forward;
            away.Normalize();

            // 十分離れたら早めに切り上げる。射程外まで下がると撃てなくなる。
            if (Vector3.Distance(
                    new Vector3(transform.position.x, 0f, transform.position.z),
                    new Vector3(player.position.x, 0f, player.position.z)) >= preferredMaxRange)
                yield break;

            agent.isStopped = false;
            agent.speed = retreatSpeed * groundRetreatSpeedMultiplier;
            agent.stoppingDistance = 0.2f;

            Vector3 target = transform.position + away * 3f;
            if (NavMesh.SamplePosition(target, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                agent.SetDestination(hit.position);

            // 下がりながらもプレイヤーを見る。背中を向けて逃げる絵にはしない。
            _attackContext.FaceTarget(player.position);

            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    void StopEscapeRoutine()
    {
        if (_escapeRoutine != null)
        {
            StopCoroutine(_escapeRoutine);
            _escapeRoutine = null;
        }

        // StopCoroutine では finally が走らないので、ここで下ろす。
        _escapeRunning = false;

        // ワープ中に死ぬと Renderer を消したまま止まる。必ず戻す。
        gateRetreat?.CancelAndRestore();

        if (_state == State.Escape)
            _state = _engaged ? State.Combat : State.Roam;
    }

    WizardAttackBase FindAttackById(string attackId)
    {
        if (string.IsNullOrEmpty(attackId) || attacks == null)
            return null;

        for (int i = 0; i < attacks.Length; i++)
        {
            WizardAttackBase attack = attacks[i];
            if (attack != null && attack.AttackId == attackId)
                return attack;
        }

        return null;
    }

    void StopAttackRoutine() => StopAttackRoutine(globalAttackGapSeconds, null);

    /// <summary>
    /// 詠唱を畳む。中断の理由に関わらず、必ず隙（gapSeconds）を残して抜ける。
    /// </summary>
    /// <param name="gapSeconds">次の攻撃までの最低待ち。</param>
    /// <param name="fallbackAttack">
    /// _activeAttack が既に空のときに、代わりにクールダウンを入れる呪文。
    /// 弾が飛んでいる間に硬直が明けてから避けられた場合がこれにあたる。
    /// </param>
    void StopAttackRoutine(float gapSeconds, WizardAttackBase fallbackAttack)
    {
        WizardAttackBase attack = _activeAttack != null ? _activeAttack : fallbackAttack;

        if (_attackRoutine != null)
        {
            if (_activeAttack != null)
                EnemySkillRewardOnDeath.FindOn(transform)?.EndAttack(_activeAttack.AttackId);

            StopCoroutine(_attackRoutine);
            _attackRoutine = null;
        }

        _activeAttack?.Cancel(_attackContext);
        _activeAttack = null;

        ApplyAttackTempo(attack, gapSeconds);
        FinishAttackRoutine();
    }

    void OnDamaged(float damage, DamageHitContext context)
    {
        if (damage <= 0f)
            return;

        // 視界外から撃たれても気づく
        _engaged = true;
        _lastSeenPlayerTime = Time.time;
        if (_state == State.Roam)
            _state = State.Combat;

        Transform face = context.DamageSource != null ? context.DamageSource : FindPlayer();
        if (face != null && _state != State.Attack)
            _attackContext.FaceTargetImmediate(face.position);
    }

    void TickRoam()
    {
        agent.updateRotation = true;
        agent.speed = roamWalkSpeed;

        if (DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(transform.position))
            return;

        float now = Time.time;
        if (_roamWaitingIdle)
        {
            if (now >= _roamIdleUntil)
            {
                _roamWaitingIdle = false;
            }
            else
            {
                if (!agent.isStopped)
                {
                    agent.ResetPath();
                    agent.isStopped = true;
                }
                return;
            }
        }

        if (agent.pathPending)
            return;

        if (agent.hasPath && agent.remainingDistance > roamArriveDistance)
            return;

        if (agent.hasPath
            && agent.remainingDistance <= roamArriveDistance
            && agent.velocity.sqrMagnitude < 0.06f)
        {
            _roamWaitingIdle = true;
            _roamIdleUntil = now + Random.Range(roamIdleWaitSeconds.x, roamIdleWaitSeconds.y);
            agent.ResetPath();
            agent.isStopped = true;
            _nextRoamRepick = now + roamRepickIntervalSeconds;
            return;
        }

        if (now < _nextRoamRepick)
            return;
        _nextRoamRepick = now + roamRepickIntervalSeconds;

        Vector3 center = new Vector3(_fixedRoamCenterXZ.x, transform.position.y, _fixedRoamCenterXZ.z);
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float r = roamRadius * Mathf.Sqrt(Random.value);
            Vector3 candidate = new Vector3(
                center.x + Mathf.Cos(ang) * r,
                center.y,
                center.z + Mathf.Sin(ang) * r);

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, roamRadius * 0.5f, NavMesh.AllAreas))
                continue;
            if (DungeonGen.DungeonStartRoomSanctuary.BlocksUnawareDestination(hit.position, awareOfPlayer: false))
                continue;

            agent.isStopped = false;
            agent.SetDestination(hit.position);
            return;
        }
    }

    void StopAgent()
    {
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            return;
        agent.isStopped = true;
        agent.ResetPath();
    }

    Transform FindPlayer()
    {
        if (_player != null)
            return _player;
        GameObject p = GameObject.FindGameObjectWithTag(playerTag);
        _player = p != null ? p.transform : null;
        return _player;
    }

    void CacheAnimatorParameters()
    {
        _hasAnimSpeed = _hasAnimMove = _hasAnimRun = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
            {
                _animSpeedId = p.nameHash;
                _hasAnimSpeed = true;
            }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveBoolParam)
            {
                _animMoveId = p.nameHash;
                _hasAnimMove = true;
            }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorRunBoolParam)
            {
                _animRunId = p.nameHash;
                _hasAnimRun = true;
            }
        }
    }

    void DriveLocomotionAnimator(float planarSpeed, bool moving, bool running)
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        float target = planarSpeed * animatorSpeedScale;
        if (animatorSpeedSmoothing > 0f)
            _animSpeedSmoothed = Mathf.Lerp(_animSpeedSmoothed, target, 1f - Mathf.Exp(-animatorSpeedSmoothing * Time.deltaTime));
        else
            _animSpeedSmoothed = target;

        if (_hasAnimSpeed) animator.SetFloat(_animSpeedId, _animSpeedSmoothed);
        if (_hasAnimMove) animator.SetBool(_animMoveId, moving);
        if (_hasAnimRun) animator.SetBool(_animRunId, running);
    }

    void LogAttack(float dist, string reason)
    {
        if (!debugAttackSelection || Time.time < _nextAttackDebugLogTime)
            return;
        _nextAttackDebugLogTime = Time.time + 1.5f;
        Debug.Log($"[WizardAI] attack blocked: {reason} dist={dist:F1}m", this);
    }
}
