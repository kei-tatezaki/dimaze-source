using System.Collections;
using UnityEngine;
using UnityEngine.AI;

public enum MajakAirSlashKind
{
    /// <summary>ただの剣圧。魔力が無いので渦（ドレインホール）では飲めない。</summary>
    Physical,
    /// <summary>魔法剣から放つ青い斬撃。魔力を帯びているので飲める・奪える。</summary>
    Magic,
}

/// <summary>AirSlash 1 種類ぶんの動きと弾の設定。</summary>
[System.Serializable]
public sealed class MajakAirSlashVariant
{
    [Tooltip("攻撃 ID。EnemySkillRewardOnDeath の stealSkills に登録すると『魔力を帯びた攻撃』になる。\n"
        + "物理側は<b>登録しない</b>こと ―― 登録が無いことが『飲めない』の根拠になる。")]
    public string attackId = "MajakAirSlash";

    [Header("振り")]
    [Min(1)] public int slashCount = 3;
    [Tooltip("1 振り目の振りかぶりの再生速度。遅いほど予兆が長い。")]
    [Min(0.1f)] public float windupSpeed = 1.25f;
    [Tooltip("振りかぶった頂点で止める秒数。魔法剣はこの間に刃へ魔力が満ちる。")]
    [Min(0f)] public float windupHoldSeconds;
    [Tooltip("2 振り目以降の再生速度。高速の連撃。")]
    [Min(0.1f)] public float swingSpeed = 1.8f;
    [Tooltip("最後の振りのあとの戻りの再生速度。")]
    [Min(0.1f)] public float recoverSpeed = 1.1f;

    [Header("弾")]
    [Min(0.1f)] public float projectileSpeed = 17f;
    [Min(0.2f)] public float lifetimeSeconds = 1.3f;
    [Tooltip("UnitStats の攻撃力に掛ける倍率。")]
    [Min(0.05f)] public float damageMultiplier = 0.7f;
    [Tooltip("当たり判定（球）の半径。見た目の三日月より小さくする。")]
    [Min(0.1f)] public float hitRadius = 0.75f;
    [Tooltip("1 振りごとに相手へ向き直れる最大角度。0 だと最初の向きのまま撃ち続ける。")]
    [Range(0f, 90f)] public float maxTurnPerSlashDegrees = 22f;
    [Tooltip("連撃ごとの左右のずらし（度）。0, -x, +x ... の順。")]
    [Range(0f, 30f)] public float spreadDegrees = 7f;

    [Header("見た目")]
    public MajakAirSlashLook look;

    [Header("音")]
    public AudioClip[] swingClips;
    [Range(0f, 1f)] public float swingVolume = 0.8f;
    [Range(0.4f, 1.6f)] public float swingPitch = 0.85f;
    public AudioClip[] impactClips;
    [Range(0f, 1f)] public float impactVolume = 0.7f;
    [Tooltip("魔法剣が灯る音。物理側は空でよい。")]
    public AudioClip igniteClip;
    [Range(0f, 1f)] public float igniteVolume = 0.8f;
}

/// <summary>
/// マジャークの AirSlash。右手の大剣を縦に高速で振り、斬撃を飛ばす。
///
/// ・物理: 剣圧の刃。背景を歪ませるだけで光らない。渦では飲めない。
/// ・魔力: 剣が青く灯ってから放つ魔力の刃。渦で飲める（＝奪える）。
///
/// 近接の Attack ステートとは別の Animator ステート（AirSlash）で動かす。
/// 近接の当たり判定は Attack タグ / "attack" を含むクリップで開くので、
/// 別名のクリップにしておけば剣を振っても近接判定は開かない ―― 弾だけが当たる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MajakAirSlashAttack : MonoBehaviour, IEnemyAbsorbCancelReceiver
{
    [Header("参照（空なら自動）")]
    [SerializeField] Animator animator;
    [SerializeField] EnemyController enemyController;
    [SerializeField] NavMeshAgent navAgent;
    [SerializeField] MajakSwordEnchant swordEnchant;
    [SerializeField] EnemySkillRewardOnDeath skillReward;
    [SerializeField] Health health;

    [Header("予兆（ウィザードと同じ）")]
    [Tooltip("本体の赤いパルス・射線の帯・狙点の円。空なら本体から自動取得。")]
    [SerializeField] EnemyCastTelegraph telegraph;
    [SerializeField] bool useTelegraph = true;

    [Header("予兆レーン（ゴロツキの突進と同じ）")]
    [Tooltip("斬撃が通る帯。塗りが斬撃と同じ速さで足元から伸び、満ちた瞬間に放つ。")]
    [SerializeField] bool useLaneTelegraph = true;
    [SerializeField] Color laneOutlineColor = new Color(1f, 0.25f, 0.12f, 0.85f);
    [SerializeField] Color laneFillColor = new Color(0.92f, 0.1f, 0.06f, 0.55f);

    [Header("Animator")]
    [SerializeField] string stateName = "AirSlash";
    [Tooltip("連撃用の2つ目のステート（中身は同じ）。同じステートへの CrossFade は Animator に無視されるので、\n"
        + "2つを交互に行き来させて毎回振り直しをブレンドする。")]
    [SerializeField] string chainStateName = "AirSlashB";
    [SerializeField] string speedParameter = "AirSlashSpeed";
    [SerializeField] int animatorLayer;
    [Tooltip("剣を頭上に振りかぶった位置（正規化時間）。2 振り目以降はここから振り直す。")]
    [SerializeField, Range(0f, 1f)] float raisedNormalizedTime = 0.30f;
    [Tooltip("剣が前へ振り下ろされる瞬間（正規化時間）。ここで弾を放つ。")]
    [SerializeField, Range(0f, 1f)] float releaseNormalizedTime = 0.47f;
    [Tooltip("連撃で次の振りへ移る位置（正規化時間）。")]
    [SerializeField, Range(0f, 1f)] float chainNormalizedTime = 0.54f;
    [SerializeField, Range(0f, 0.3f)] float chainCrossFadeSeconds = 0.07f;

    [Header("放つ位置（向きの基準からの距離）")]
    [SerializeField] float launchForward = 2.6f;
    [SerializeField] float launchHeight = 1.3f;

    [Header("向き")]
    [SerializeField, Min(0f)] float windupTurnDegreesPerSecond = 240f;

    [Header("種類")]
    [SerializeField] MajakAirSlashVariant physical = new();
    [SerializeField] MajakAirSlashVariant magic = new()
    {
        attackId = "MajakMagicAirSlash",
        slashCount = 3,
        windupHoldSeconds = 0.75f,
        projectileSpeed = 14f,
        damageMultiplier = 0.9f,
    };

    [Header("その場から動かない")]
    [Tooltip("ON: 追跡・周回の部品を止めて、その場から動かなくする（向き直りと AirSlash はそのまま）。\n"
        + "吸収を撮りたいときなど、近づいてこられると困る場面用。ボス戦のプレハブでは OFF のまま。")]
    [SerializeField] bool holdPosition;

    static readonly string[] MovementComponents =
    {
        "EnemyNavMeshSimpleTwinDriver", "CombatAIController", "EnemyAlertOrbitMovement",
        "EnemyNavMeshVisionChase", "EnemyEngagementBrain",
    };

    [Header("AI（自動で使う）")]
    [SerializeField] bool autoUse = true;
    [SerializeField, Min(0f)] float minDistance = 4.5f;
    [SerializeField, Min(0f)] float maxDistance = 18f;
    [SerializeField, Min(0.5f)] float cooldownSeconds = 6.5f;
    [SerializeField, Min(0f)] float firstUseDelaySeconds = 4f;
    [Tooltip("条件を満たしている間、0.5 秒ごとにこの確率で撃つ。")]
    [SerializeField, Range(0f, 1f)] float useChancePerCheck = 0.35f;
    [SerializeField, Range(0f, 1f)] float magicChance = 0.5f;

    [Header("調査")]
    [SerializeField] bool debugLog;

    [Header("トレーラー撮影用キー")]
    [SerializeField] bool enableDebugKeys = true;
    [SerializeField] KeyCode physicalKey = KeyCode.F6;
    [SerializeField] KeyCode magicKey = KeyCode.F7;
    [Tooltip("ON: キーで撃ったあとは自動使用を止める（撮影中に勝手に撃たせない）。")]
    [SerializeField] bool debugKeysDisableAutoUse = false;

    int _stateHash;
    int _stateHashB;
    int _currentHash;
    bool _busy;
    Coroutine _routine;
    MajakAirSlashVariant _active;
    float _nextUseTime;
    float _nextCheckTime;
    bool _locked;
    bool _tellOn;
    AudioSource _audio;
    Transform _player;
    Vector3 _desiredForward;
    bool _telegraphing;
    EnemyExpandingRangeTelegraph _lane;
    MajakAirSlashVariant _laneVariant;
    float _laneStart;
    float _laneFillSeconds = 1f;
    float _laneLength;
    float _laneWidth;
    bool _laneLinger;
    float _laneLingerUntil;
    EnemyRangedProjectile _lastProjectile;
    float _telegraphStart;
    float _telegraphDuration = 1f;
    bool _steerFacing;

    public bool IsBusy => _busy;
    public MajakAirSlashVariant Physical => physical;
    public MajakAirSlashVariant Magic => magic;

    void Awake()
    {
        if (animator == null) animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (enemyController == null) enemyController = GetComponent<EnemyController>();
        if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
        if (swordEnchant == null) swordEnchant = GetComponent<MajakSwordEnchant>();
        if (skillReward == null) skillReward = GetComponent<EnemySkillRewardOnDeath>();
        if (health == null) health = GetComponent<Health>();
        if (telegraph == null) telegraph = GetComponent<EnemyCastTelegraph>();
        _stateHash = Animator.StringToHash(stateName);
        _stateHashB = Animator.StringToHash(chainStateName);
        _currentHash = _stateHash;
    }

    void OnEnable() => _nextUseTime = Time.time + firstUseDelaySeconds;

    void Start()
    {
        if (holdPosition)
            SetHoldPosition(true);
    }

    /// <summary>
    /// 移動を止める / 戻す。止めている間も、振りかぶりの向き直りと AirSlash は動く。
    /// </summary>
    public void SetHoldPosition(bool hold)
    {
        holdPosition = hold;
        foreach (string n in MovementComponents)
            if (GetComponent(n) is Behaviour b)
                b.enabled = !hold;

        if (navAgent != null)
        {
            if (hold && navAgent.enabled && navAgent.isOnNavMesh)
            {
                navAgent.isStopped = true;
                navAgent.velocity = Vector3.zero;
            }
            navAgent.enabled = !hold;
        }

        // 歩きアニメが残らないように止める
        if (hold && animator != null)
        {
            animator.SetBool("Move", false);
            animator.SetFloat("Speed", 0f);
        }
    }

    public bool HoldsPosition => holdPosition;

    void OnDisable()
    {
        Abort();
        DisposeLane();
    }

    /// <summary>AI による自動使用を切り替える（テスト台から使う）。キー入力は常に有効。</summary>
    public void SetAutoUse(bool enabled)
    {
        autoUse = enabled;
        _nextUseTime = Time.time + (enabled ? 1.5f : 0f);
    }

    /// <summary>
    /// 渦で飲まれたとき、飲まれた斬撃を消す。
    ///
    /// 吸収の成立は敵側の受け手に配られ、<b>何を畳むかは受け手が決める</b>。
    /// これが無いと斬撃は飲まれても飛び続け、次のフレームでまた飲める ―― 1 発で無限に吸えていた。
    /// 自分の斬撃（MajakAirSlash_*）だけを消し、近接や他の攻撃には触らない。
    /// </summary>
    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info)
    {
        if (info.ThreatSource is EnemyRangedProjectile projectile
            && projectile != null
            && projectile.name.StartsWith("MajakAirSlash"))
        {
            // 見た目だけ弾から切り離して『掴まれて吸い込まれる』を演じさせる。
            // 弾本体（当たり判定・脅威登録）はいつもどおり即座に畳む ―― 演出中に当たられては困る。
            MajakAirSlashVisual visual = projectile.GetComponentInChildren<MajakAirSlashVisual>(true);
            if (visual != null)
            {
                visual.transform.SetParent(null, true);
                if (!visual.TryShatterIntoVortex())
                    visual.BeginAbsorb();
            }
            EnemyAbsorbCancelUtility.CancelDodgedInstance(in info);
            if (projectile == _lastProjectile)
                DisposeLane();
        }
    }

    [ContextMenu("Fire Physical AirSlash")]
    public void DebugFirePhysical() => TryStart(MajakAirSlashKind.Physical, force: true);

    [ContextMenu("Fire Magic AirSlash")]
    public void DebugFireMagic() => TryStart(MajakAirSlashKind.Magic, force: true);

    /// <summary>AirSlash を始める。force で距離・クールダウンの条件を無視する（撮影用）。</summary>
    public bool TryStart(MajakAirSlashKind kind, bool force = false)
    {
        if (_busy || !isActiveAndEnabled || animator == null)
            return false;
        if (health != null && health.IsDead)
            return false;
        if (!force && !CanAutoUseNow())
            return false;

        _player = ResolvePlayer();
        _active = kind == MajakAirSlashKind.Magic ? magic : physical;
        _routine = StartCoroutine(CoRun(kind, _active));
        return true;
    }

    void Update()
    {
        TickTelegraph();
        TickLane();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 開発用キー（製品ビルドでは読まない）
        if (enableDebugKeys && !_busy)
        {
            bool p = false, m = false;
            try
            {
                p = Input.GetKeyDown(physicalKey);
                m = Input.GetKeyDown(magicKey);
            }
            catch (System.InvalidOperationException) { }

            if (p || m)
            {
                if (debugKeysDisableAutoUse)
                    autoUse = false;
                TryStart(m ? MajakAirSlashKind.Magic : MajakAirSlashKind.Physical, force: true);
                return;
            }
        }
#endif

        // 登場演出・シーン遷移の間（WorldSimulationPause のロード保持中）は撃たない。
        // 演出が明けた直後にも撃たないよう、最初の待ちを毎フレーム先へ送る。
        if (SceneTravelCombatSuspend.IsActive)
        {
            _nextUseTime = Mathf.Max(_nextUseTime, Time.time + firstUseDelaySeconds);
            return;
        }

        if (!autoUse || _busy || Time.time < _nextUseTime || Time.time < _nextCheckTime)
            return;

        _nextCheckTime = Time.time + 0.5f;
        if (!CanAutoUseNow() || Random.value > useChancePerCheck)
            return;

        TryStart(Random.value < magicChance ? MajakAirSlashKind.Magic : MajakAirSlashKind.Physical);
    }

    bool CanAutoUseNow()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return false;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return false;
        if (enemyController != null && enemyController.IsAttackOnCooldown)
            return false;

        Transform player = ResolvePlayer();
        if (player == null)
            return false;

        Vector3 to = player.position - Body.position;
        to.y = 0f;
        float d = to.magnitude;
        if (d < minDistance || d > maxDistance)
            return false;

        // 立ち・歩き以外（近接の振り・咆哮・ダウン中など）では出さない
        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        if (animator.IsInTransition(animatorLayer))
            return false;
        return st.IsName("Idle") || st.IsName("WalkRun");
    }

    Transform FacingRoot
    {
        get
        {
            Transform t = enemyController != null ? enemyController.SyncedChaseFacingTransform : null;
            return t != null ? t : transform;
        }
    }

    /// <summary>
    /// 見えている体（Animator）。<b>放つ位置</b>はこちらで取る ―― クリップの Root 曲線で追跡用の親から
    /// ずれることがあるので、親の位置から撃つと剣と弾が離れる。
    /// <b>向き</b>は親（FacingRoot）で取る。体の transform の向きは Root 曲線で書き換わり、見た目の正面と一致しない。
    /// </summary>
    Transform Body => animator != null ? animator.transform : transform;

    Transform ResolvePlayer()
    {
        if (_player != null)
            return _player;
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        _player = go != null ? go.transform : null;
        return _player;
    }

    // ───────────────────────── 本体 ─────────────────────────

    IEnumerator CoRun(MajakAirSlashKind kind, MajakAirSlashVariant v)
    {
        _busy = true;
        bool isMagic = kind == MajakAirSlashKind.Magic;
        try
        {
            Lock();

            if (isMagic && skillReward != null)
            {
                // 溜め中は ID を立てずに予告だけ出す（弾が自分で ID を持ち歩くため）。
                skillReward.BeginAbsorbableTellOnly();
                _tellOn = true;
            }

            // ── 振りかぶり ──
            animator.SetFloat(speedParameter, v.windupSpeed);
            _currentHash = _stateHash;
            animator.CrossFadeInFixedTime(_currentHash, 0.12f, animatorLayer, 0f);
            _steerFacing = true;

            // 振り下ろしにかかる時間（振りかぶりの頂点 → 放つ瞬間）。
            float clipLen = 1.625f;
            float swingSeconds = (releaseNormalizedTime - raisedNormalizedTime) * clipLen / Mathf.Max(0.1f, v.swingSpeed);
            float windupSeconds = raisedNormalizedTime * clipLen / Mathf.Max(0.1f, v.windupSpeed);
            BeginLane(v, windupSeconds + swingSeconds);
            BeginTelegraph(v);

            if (isMagic && swordEnchant != null)
            {
                swordEnchant.Ignite();
                PlayOneShot(v.igniteClip, v.igniteVolume, 1f);
            }

            yield return WaitForNormalized(raisedNormalizedTime, 3f);
            if (Interrupted()) yield break;

            // 頂点で止める。レーンの塗りが『放つ瞬間にちょうど満ちる』ところまで待つ。
            float holdEnd = Mathf.Max(Time.time + v.windupHoldSeconds, _laneStart + _laneFillSeconds - swingSeconds);
            if (holdEnd > Time.time + 0.01f)
            {
                animator.SetFloat(speedParameter, 0.02f);
                while (Time.time < holdEnd)
                {
                    if (Interrupted()) yield break;
                    yield return null;
                }
            }

            // ── 振り下ろし ──
            for (int i = 0; i < v.slashCount; i++)
            {
                if (i > 0)
                {
                    // 開始位置は正規化時間で渡す。固定時間で渡すとステート速度が掛かってずれる。
                    float realLen = CurrentClipLength() / Mathf.Max(0.1f, v.swingSpeed);
                    _currentHash = _currentHash == _stateHash ? _stateHashB : _stateHash;
                    animator.CrossFade(_currentHash, chainCrossFadeSeconds / Mathf.Max(0.05f, realLen), animatorLayer,
                        raisedNormalizedTime);
                    yield return null;
                }

                animator.SetFloat(speedParameter, v.swingSpeed);
                yield return WaitForNormalized(releaseNormalizedTime, 2f);
                if (Interrupted()) yield break;

                if (debugLog)
                    Debug.Log($"[MajakAirSlash] fire {i} t={Time.time:0.000} laneFill={LaneFill01:0.00} {DescribeState()}", this);
                _lastProjectile = Fire(v, i);
                _steerFacing = false;
                if (i == v.slashCount - 1)
                {
                    EndTelegraph();
                    LockLaneAfterFire();
                }

                if (i < v.slashCount - 1)
                {
                    yield return WaitForNormalized(chainNormalizedTime, 1f);
                    if (Interrupted()) yield break;
                    _steerFacing = true;
                }
            }

            // ── 戻り ──
            animator.SetFloat(speedParameter, v.recoverSpeed);
            if (isMagic && swordEnchant != null)
                swordEnchant.Extinguish();
            if (_tellOn && skillReward != null)
            {
                skillReward.EndAbsorbableTellOnly();
                _tellOn = false;
            }

            float until = Time.time + 1.6f;
            while (Time.time < until && IsInAirSlashState())
            {
                if (Interrupted()) yield break;
                yield return null;
            }
        }
        finally
        {
            Cleanup();
        }
    }

    // ───────────────────────── 予兆 ─────────────────────────
    //
    // 2 つを重ねる:
    //   ・レーン（ゴロツキの突進と同じ EnemyExpandingRangeTelegraph の長方形）
    //       斬撃が通る帯。塗りは足元から先へ<b>斬撃と同じ速さ</b>で伸び、満ちた瞬間に放つ。
    //       塗りの速さを見れば、飛んでくる速さがそのまま分かる。
    //   ・本体の赤いパルス（EnemyCastTelegraph。線と円は切ってある）

    float LaneFill01 => _lane != null ? _lane.Fill01 : 0f;

    void BeginLane(MajakAirSlashVariant v, float minFillSeconds)
    {
        DisposeLane();
        _laneLinger = false;
        if (!useLaneTelegraph)
            return;

        _laneLength = Mathf.Max(2f, v.projectileSpeed * v.lifetimeSeconds + launchForward);
        _laneWidth = Mathf.Max(0.5f, v.hitRadius * 2f);
        // 塗りの速さ = 斬撃の速さ。ただし振りかぶりより短くはできない。
        _laneFillSeconds = Mathf.Max(minFillSeconds, _laneLength / Mathf.Max(0.1f, v.projectileSpeed));
        _laneStart = Time.time;
        _laneVariant = v;

        ResolveLanePose(v, out Vector3 near, out Vector3 dir);
        _lane = EnemyExpandingRangeTelegraph.SpawnRectangle(near, dir, _laneLength, _laneWidth,
            laneOutlineColor, laneFillColor);
        _lane.SetFill01(0f);
    }

    void TickLane()
    {
        if (_lane == null)
            return;

        if (_laneLinger)
        {
            // 放ったあとは満ちたまま残し、斬撃が消えたら片付ける。
            if (_lastProjectile == null || Time.time > _laneLingerUntil)
                DisposeLane();
            return;
        }

        ResolveLanePose(_laneVariant, out Vector3 near, out Vector3 dir);
        _lane.SetWorldPose(near, dir);
        _lane.SetFill01(Mathf.Clamp01((Time.time - _laneStart) / _laneFillSeconds));
    }

    void LockLaneAfterFire()
    {
        if (_lane == null)
            return;
        _lane.SetFill01(1f);
        _laneLinger = true;
        _laneLingerUntil = Time.time + (_laneVariant != null ? _laneVariant.lifetimeSeconds + 0.2f : 2f);
    }

    void DisposeLane()
    {
        if (_lane != null)
            _lane.Dispose();
        _lane = null;
        _laneLinger = false;
    }

    /// <summary>レーンの根元（足元）と向き。放つときと同じ計算で出すので、帯と実弾がずれない。</summary>
    void ResolveLanePose(MajakAirSlashVariant v, out Vector3 near, out Vector3 dir)
    {
        dir = ComputeFireDirection(v, 0);
        near = Body.position;
        near.y = FacingRoot.position.y;
    }

    void BeginTelegraph(MajakAirSlashVariant v)
    {
        if (!useTelegraph || telegraph == null)
            return;
        _telegraphDuration = Mathf.Max(0.2f, _laneFillSeconds);
        _telegraphStart = Time.time;
        _telegraphing = true;
        telegraph.BeginTelegraph();
        TickTelegraph();
    }

    void TickTelegraph()
    {
        if (!_telegraphing || telegraph == null)
            return;
        Transform player = ResolvePlayer();
        if (player == null)
            return;
        float progress = Mathf.Clamp01((Time.time - _telegraphStart) / _telegraphDuration);
        Vector3 aim = player.position;
        aim.y = Body.position.y;
        telegraph.TickTelegraph(progress, aim);
    }

    void EndTelegraph()
    {
        if (!_telegraphing)
            return;
        _telegraphing = false;
        if (telegraph != null)
            telegraph.EndTelegraph();
    }

    Vector3 ComputeFireDirection(MajakAirSlashVariant v, int index)
    {
        Transform root = FacingRoot;
        Vector3 fwd = root.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 dir = fwd;
        Transform player = ResolvePlayer();
        if (player != null && v != null)
        {
            Vector3 to = player.position - Body.position;
            to.y = 0f;
            if (to.sqrMagnitude > 1e-4f)
                dir = Vector3.RotateTowards(fwd, to.normalized, v.maxTurnPerSlashDegrees * Mathf.Deg2Rad, 0f);
        }

        if (v != null && index > 0 && v.spreadDegrees > 0.01f)
        {
            int k = (index + 1) / 2;
            float sign = index % 2 == 1 ? -1f : 1f;
            dir = Quaternion.AngleAxis(sign * k * v.spreadDegrees, Vector3.up) * dir;
        }
        return dir;
    }

    EnemyRangedProjectile Fire(MajakAirSlashVariant v, int index)
    {
        Transform root = FacingRoot;
        Vector3 dir = ComputeFireDirection(v, index);

        Vector3 basePos = Body.position;
        basePos.y = root.position.y;
        Vector3 origin = basePos + dir * launchForward + Vector3.up * launchHeight;

        var go = new GameObject(v == magic ? "MajakAirSlash_Magic" : "MajakAirSlash_Physical");
        go.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(dir, Vector3.up));
        Transform lootParent = DungeonRunLootRoot.Resolve(transform);
        if (lootParent != null)
            go.transform.SetParent(lootParent, true);

        var visualGo = new GameObject("Visual");
        visualGo.transform.SetParent(go.transform, false);
        var visual = visualGo.AddComponent<MajakAirSlashVisual>();
        visual.Init(v.look, v.lifetimeSeconds, -launchHeight);

        var projectile = go.AddComponent<EnemyRangedProjectile>();
        projectile.ConfigureVisualEmissionBoost(false);
        projectile.ConfigureColliderRadius(v.hitRadius);
        projectile.ConfigureStealAttackId(v.attackId);
        projectile.ConfigureAudio(null, v.impactClips, v.impactClips, -1f, v.impactVolume);
        projectile.Launch(transform, dir, ResolveDamage(v), v.projectileSpeed, v.lifetimeSeconds);

        go.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);

        if (swordEnchant != null && v == magic)
            swordEnchant.Flare(1f);

        AudioClip clip = v.swingClips != null && v.swingClips.Length > 0
            ? v.swingClips[Random.Range(0, v.swingClips.Length)]
            : null;
        PlayOneShot(clip, v.swingVolume, v.swingPitch * Random.Range(0.96f, 1.04f));
        return projectile;
    }

    float ResolveDamage(MajakAirSlashVariant v)
    {
        IUnitCombatStats stats = this.GetComponentOrNull<IUnitCombatStats>() ?? GetComponentInChildren<IUnitCombatStats>(true);
        float atk = stats != null ? stats.Attack : 20f;
        return Mathf.Max(1f, atk * v.damageMultiplier);
    }

    // ───────────────────────── 向き ─────────────────────────

    void LateUpdate()
    {
        if (!_busy)
            return;

        // 追跡や周回の部品が向きを書き換えても、振っている間はこちらが勝つ
        if (enemyController != null)
            enemyController.RegisterExternalAttackConsumed(0.6f);
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
        {
            navAgent.isStopped = true;
            navAgent.velocity = Vector3.zero;
        }
        if (animator != null && !animator.enabled)
            animator.enabled = true;

        Transform body = Body;
        Transform root = FacingRoot;
        Transform player = ResolvePlayer();
        if (_steerFacing && player != null)
        {
            Vector3 to = player.position - body.position;
            to.y = 0f;
            if (to.sqrMagnitude > 1e-4f)
                _desiredForward = to.normalized;
        }

        if (_steerFacing && _desiredForward.sqrMagnitude > 0.5f)
        {
            Vector3 cur = root.forward;
            cur.y = 0f;
            if (cur.sqrMagnitude > 1e-6f)
            {
                cur.Normalize();
                Vector3 next = Vector3.RotateTowards(cur, _desiredForward,
                    windupTurnDegreesPerSecond * Mathf.Deg2Rad * Time.deltaTime, 0f);
                root.rotation = Quaternion.LookRotation(next, Vector3.up);
            }
        }
    }

    // ───────────────────────── 状態 ─────────────────────────

    void Lock()
    {
        if (_locked)
            return;
        _locked = true;
        _desiredForward = Vector3.zero;
        animator.enabled = true;
        animator.ResetTrigger("Attack");
        if (enemyController != null)
        {
            enemyController.BeginChaseTranslationExternalLock("majakAirSlash");
            enemyController.RegisterExternalAttackConsumed(2f);
        }
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
            navAgent.isStopped = true;
    }

    void Cleanup()
    {
        EndTelegraph();
        if (!_laneLinger)
            DisposeLane();
        if (_tellOn && skillReward != null)
            skillReward.EndAbsorbableTellOnly();
        _tellOn = false;

        if (swordEnchant != null)
            swordEnchant.Extinguish();

        if (animator != null)
            animator.SetFloat(speedParameter, 1f);

        if (_locked)
        {
            _locked = false;
            if (enemyController != null)
            {
                enemyController.EndChaseTranslationExternalLock("majakAirSlash");
                enemyController.RegisterExternalAttackConsumed(1.2f);
            }
            if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
                navAgent.isStopped = false;
        }

        _steerFacing = false;
        _busy = false;
        _routine = null;
        _active = null;
        _nextUseTime = Time.time + cooldownSeconds;
    }

    void Abort()
    {
        if (_routine != null)
            StopCoroutine(_routine);
        if (_busy)
            Cleanup();
        if (swordEnchant != null)
            swordEnchant.ForceOff();
    }

    bool Interrupted()
    {
        if (health != null && health.IsDead)
            return true;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return true;
        return !IsInAirSlashState();
    }

    bool IsInAirSlashState()
    {
        if (animator == null)
            return false;
        int cur = animator.GetCurrentAnimatorStateInfo(animatorLayer).shortNameHash;
        if (cur == _stateHash || cur == _stateHashB)
            return true;
        if (!animator.IsInTransition(animatorLayer))
            return false;
        int next = animator.GetNextAnimatorStateInfo(animatorLayer).shortNameHash;
        return next == _stateHash || next == _stateHashB;
    }

    /// <summary>AirSlash ステートの正規化時間。遷移中は遷移先を読む（自分自身への遷移も含む）。</summary>
    bool TryGetNormalized(out float nt)
    {
        nt = 0f;
        if (animator.IsInTransition(animatorLayer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(animatorLayer);
            if (next.shortNameHash == _currentHash)
            {
                nt = next.normalizedTime;
                return true;
            }
        }

        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        if (cur.shortNameHash != _currentHash)
            return false;
        nt = cur.normalizedTime;
        return true;
    }

    IEnumerator WaitForNormalized(float target, float timeoutSeconds)
    {
        float giveUp = Time.time + timeoutSeconds;
        // CrossFade は次のフレームで反映される
        yield return null;
        while (Time.time < giveUp)
        {
            if (TryGetNormalized(out float nt) && nt >= target)
                yield break;
            if (health != null && health.IsDead)
                yield break;
            yield return null;
        }
    }

    string DescribeState()
    {
        var cur = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        string s = $"cur={(cur.shortNameHash == _stateHash ? "A" : cur.shortNameHash == _stateHashB ? "B" : cur.shortNameHash.ToString())} nt={cur.normalizedTime:0.00}";
        if (animator.IsInTransition(animatorLayer))
        {
            var nx = animator.GetNextAnimatorStateInfo(animatorLayer);
            s += $" -> {(nx.shortNameHash == _stateHash ? "A" : nx.shortNameHash == _stateHashB ? "B" : nx.shortNameHash.ToString())} nt={nx.normalizedTime:0.00}";
        }
        return s + $" target={(_currentHash == _stateHash ? "A" : "B")}";
    }

    float CurrentClipLength()
    {
        AnimatorClipInfo[] infos = animator.GetCurrentAnimatorClipInfo(animatorLayer);
        for (int i = 0; i < infos.Length; i++)
            if (infos[i].clip != null)
                return infos[i].clip.length;
        return 1.625f;
    }

    void PlayOneShot(AudioClip clip, float volume, float pitch)
    {
        if (clip == null || volume <= 0.001f)
            return;
        if (_audio == null)
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 1f;
            _audio.rolloffMode = AudioRolloffMode.Linear;
            _audio.minDistance = 3f;
            _audio.maxDistance = 45f;
            GameAudioRouter.RouteAsSfxIfUnset(_audio);
        }
        _audio.pitch = pitch;
        _audio.PlayOneShot(clip, volume);
    }
}
