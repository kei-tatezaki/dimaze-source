using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// マジャーク（5 層ボス）の近接の技：狂い連斬（左右交互の袈裟斬り）と地団駄（踏みつけ→衝撃の輪）。
/// AirSlash（<see cref="MajakAirSlashAttack"/>）と同じやり方で、技の間だけ追跡・向きを止めて自分で動かす。
/// 2026-10-29 試作（Claude）。数値は設計書 `design/マジャーク_狂乱する炎の番人_設計.md` の仮の値。
/// </summary>
[DisallowMultipleComponent]
public sealed class MajakCombatSkills : MonoBehaviour
{
    [Header("参照（空なら自動）")]
    [SerializeField] Animator animator;
    [SerializeField] EnemyController enemyController;
    [SerializeField] NavMeshAgent navAgent;
    [SerializeField] Health health;
    [SerializeField] MajakAirSlashAttack airSlash;
    [SerializeField] EnemyEngagementBrain engagement;

    [Header("Animator のステート名")]
    [SerializeField] string frenzyRState = "FrenzyR";
    [SerializeField] string frenzyLState = "FrenzyL";
    [SerializeField] string stompStartState = "StompStart";
    [SerializeField] string stompLoopState = "StompLoop";
    [SerializeField] string stompEndState = "StompEnd";
    [SerializeField] string idleState = "Idle";
    [SerializeField] int animatorLayer;

    [Header("AI（自動で使う）")]
    [SerializeField] bool autoUse = true;
    [SerializeField, Min(0f)] float firstUseDelaySeconds = 3f;
    [SerializeField] Vector2 cooldownSeconds = new Vector2(1.6f, 2.6f);
    [SerializeField, Min(0f)] float frenzyMaxDistance = 4.8f;
    [SerializeField, Min(0f)] float stompMaxDistance = 8f;
    [SerializeField, Range(0f, 1f)] float stompChanceNear = 0.35f;

    [Header("狂い連斬")]
    [Tooltip("連撃の回数（HP 60% より上 / 60〜25% / 25% 以下）。")]
    [SerializeField] Vector2Int frenzyCountGuard = new Vector2Int(3, 4);
    [SerializeField] Vector2Int frenzyCountRage = new Vector2Int(4, 6);
    [SerializeField] Vector2Int frenzyCountBurn = new Vector2Int(5, 7);
    [Tooltip("1 振り目の溜め（秒）。この間は振りかぶりの手前で遅く再生する。")]
    [SerializeField, Min(0f)] float frenzyWindupSeconds = 0.6f;
    [Tooltip("2 振り目以降の再生速度（クリップ 0.6 秒 → 0.45 秒）。")]
    [SerializeField, Min(0.1f)] float frenzySwingSpeed = 1.33f;
    [Tooltip("当たる時間（クリップの正規化時間）。")]
    [SerializeField] Vector2 frenzyHitWindow = new Vector2(0.30f, 0.62f);
    [SerializeField, Min(0.1f)] float frenzyHitRadius = 3.4f;
    [SerializeField, Range(10f, 180f)] float frenzyHitHalfAngle = 75f;
    [SerializeField, Min(0f)] float frenzyDamage = 10f;
    [Tooltip("1 振りごとに前へ出る距離（m）。")]
    [SerializeField, Min(0f)] float frenzyStepPerSwing = 0.7f;
    [SerializeField, Min(0f)] float frenzyRecoverSeconds = 1.1f;

    [Header("地団駄")]
    [SerializeField] Vector2Int stompCyclesGuard = new Vector2Int(1, 1);
    [SerializeField] Vector2Int stompCyclesRage = new Vector2Int(1, 2);
    [SerializeField] Vector2Int stompCyclesBurn = new Vector2Int(2, 3);
    [Tooltip("ループのクリップ（54f）の中で足が床を打つ正規化時間。")]
    [SerializeField] float[] stompImpactNormalized = { 16f / 54f, 43f / 54f };
    [Tooltip("締めのクリップ（54f）の中で最後の踏みつけが床を打つ正規化時間。")]
    [SerializeField] float stompEndImpactNormalized = 18f / 54f;
    [SerializeField] Vector2 ringRadius = new Vector2(0.8f, 6f);
    [SerializeField, Min(0.05f)] float ringExpandSeconds = 0.45f;
    [SerializeField, Min(0.1f)] float ringThickness = 0.9f;
    [SerializeField, Min(0f)] float ringDamage = 10f;
    [SerializeField, Min(0f)] float finalDamage = 25f;
    [SerializeField, Min(0f)] float finalRadius = 3.2f;
    [SerializeField] Color ringOutline = new Color(1f, 0.45f, 0.1f, 0.9f);
    [SerializeField] Color ringFill = new Color(1f, 0.3f, 0.05f, 0.35f);
    [SerializeField] Color warnOutline = new Color(1f, 0.25f, 0.12f, 0.85f);
    [SerializeField] Color warnFill = new Color(0.92f, 0.1f, 0.06f, 0.4f);

    [Header("向き")]
    [SerializeField, Min(0f)] float turnDegreesPerSecond = 300f;

    [Header("調査")]
    [SerializeField] bool debugLog;
    [SerializeField] bool enableDebugKeys = true;
    [SerializeField] KeyCode frenzyKey = KeyCode.F4;
    [SerializeField] KeyCode stompKey = KeyCode.F5;

    public bool IsBusy => _busy;
    public string CurrentSkill => _skill;
    /// <summary>技のあとの隙（検証用ボットが殴りに行く目安）。</summary>
    public bool IsInRecoverWindow => Time.time < _recoverUntil;

    bool _busy, _locked, _steer;
    string _skill = "";
    Coroutine _routine;
    float _nextUseTime, _nextCheckTime, _recoverUntil;
    Transform _player;
    Health _playerHealth;
    float _baseAnimatorSpeed = 1f;

    void Awake()
    {
        if (animator == null) animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (enemyController == null) enemyController = GetComponent<EnemyController>();
        if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
        if (health == null) health = GetComponent<Health>();
        if (airSlash == null) airSlash = GetComponent<MajakAirSlashAttack>();
        if (engagement == null) engagement = GetComponent<EnemyEngagementBrain>();
    }

    void OnEnable() => _nextUseTime = Time.time + firstUseDelaySeconds;

    void OnDisable() => Abort();

    // ───────────────────────── 選ぶ ─────────────────────────

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 開発用キー（製品ビルドでは読まない）
        if (enableDebugKeys && !_busy)
        {
            bool f = false, s = false;
            try { f = Input.GetKeyDown(frenzyKey); s = Input.GetKeyDown(stompKey); }
            catch (System.InvalidOperationException) { }
            if (f) { TryStartFrenzy(true); return; }
            if (s) { TryStartStomp(true); return; }
        }
#endif

        if (SceneTravelCombatSuspend.IsActive)
        {
            _nextUseTime = Mathf.Max(_nextUseTime, Time.time + firstUseDelaySeconds);
            return;
        }
        if (!autoUse || _busy || Time.time < _nextUseTime || Time.time < _nextCheckTime)
            return;
        _nextCheckTime = Time.time + 0.25f;
        if (!CanStartNow(out float dist))
            return;

        if (dist <= frenzyMaxDistance)
        {
            if (Random.value < stompChanceNear) TryStartStomp(false);
            else TryStartFrenzy(false);
        }
        else if (dist <= stompMaxDistance && Random.value < 0.25f)
        {
            TryStartStomp(false);
        }
    }

    bool CanStartNow(out float dist)
    {
        dist = 999f;
        if (health != null && health.IsDead) return false;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform)) return false;
        if (airSlash != null && airSlash.IsBusy) return false;
        if (engagement != null && engagement.isActiveAndEnabled && !engagement.IsEngagement) return false;
        Transform p = ResolvePlayer();
        if (p == null) return false;
        if (_playerHealth != null && _playerHealth.IsDead) return false;
        Vector3 to = p.position - Body.position; to.y = 0f;
        dist = to.magnitude;
        if (animator == null || animator.IsInTransition(animatorLayer)) return false;
        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        return st.IsName("Idle") || st.IsName("WalkRun");
    }

    public bool TryStartFrenzy(bool force)
    {
        if (_busy || animator == null) return false;
        if (!force && !CanStartNow(out _)) return false;
        _routine = StartCoroutine(CoFrenzy());
        return true;
    }

    public bool TryStartStomp(bool force)
    {
        if (_busy || animator == null) return false;
        if (!force && !CanStartNow(out _)) return false;
        _routine = StartCoroutine(CoStomp());
        return true;
    }

    int Phase()
    {
        if (health == null) return 0;
        float r = health.HealthRatio01;
        return r <= 0.25f ? 2 : (r <= 0.6f ? 1 : 0);
    }

    static int RandomIn(Vector2Int r) => Random.Range(Mathf.Min(r.x, r.y), Mathf.Max(r.x, r.y) + 1);

    // ───────────────────────── 狂い連斬 ─────────────────────────

    IEnumerator CoFrenzy()
    {
        Begin("Frenzy");
        int phase = Phase();
        int count = RandomIn(phase == 2 ? frenzyCountBurn : phase == 1 ? frenzyCountRage : frenzyCountGuard);
        Log($"frenzy x{count} phase={phase}");

        EnemyExpandingRangeTelegraph warn = null;
        try
        {
            for (int i = 0; i < count; i++)
            {
                string st = i % 2 == 0 ? frenzyRState : frenzyLState;
                int hash = Animator.StringToHash(st);
                _steer = true;
                animator.CrossFadeInFixedTime(hash, i == 0 ? 0.15f : 0.08f, animatorLayer, 0f);
                yield return null;
                yield return null;

                // 1 振り目だけ溜める（振りかぶりを遅く再生）
                if (i == 0 && frenzyWindupSeconds > 0.01f)
                {
                    warn = EnemyExpandingRangeTelegraph.SpawnSector(Body.position, FacingForward(), frenzyHitRadius,
                        frenzyHitHalfAngle, warnOutline, warnFill);
                    float clipLen = ClipLength(0.6f);
                    float needNorm = frenzyHitWindow.x * 0.85f;
                    animator.speed = Mathf.Clamp(needNorm * clipLen / frenzyWindupSeconds, 0.05f, 2f);
                    float t0 = Time.time;
                    while (Time.time - t0 < frenzyWindupSeconds && Normalized(hash) < needNorm)
                    {
                        if (Interrupted()) yield break;
                        warn.SetWorldPose(Body.position, FacingForward());
                        warn.SetFill01((Time.time - t0) / frenzyWindupSeconds);
                        yield return null;
                    }
                    warn.Dispose(); warn = null;
                }

                animator.speed = frenzySwingSpeed;
                bool hit = false;
                float stepped = 0f;
                float guard = Time.time + 2f;
                while (Time.time < guard)
                {
                    if (Interrupted()) yield break;
                    float n = Normalized(hash);
                    if (n >= frenzyHitWindow.x && n <= frenzyHitWindow.y)
                    {
                        _steer = false;
                        if (!hit && TryHitSector(frenzyHitRadius, frenzyHitHalfAngle, frenzyDamage))
                            hit = true;
                        float want = frenzyStepPerSwing * Mathf.InverseLerp(frenzyHitWindow.x, frenzyHitWindow.y, n);
                        StepForward(want - stepped);
                        stepped = want;
                    }
                    if (n >= 0.92f) break;
                    yield return null;
                }
            }

            animator.speed = _baseAnimatorSpeed;
            animator.CrossFadeInFixedTime(idleState, 0.2f, animatorLayer, 0f);
            _recoverUntil = Time.time + frenzyRecoverSeconds;
            float rEnd = Time.time + frenzyRecoverSeconds;
            while (Time.time < rEnd)
            {
                if (Interrupted()) yield break;
                yield return null;
            }
        }
        finally
        {
            if (warn != null) warn.Dispose();
            End();
        }
    }

    // ───────────────────────── 地団駄 ─────────────────────────

    IEnumerator CoStomp()
    {
        Begin("Stomp");
        int phase = Phase();
        int cycles = RandomIn(phase == 2 ? stompCyclesBurn : phase == 1 ? stompCyclesRage : stompCyclesGuard);
        Log($"stomp cycles={cycles} phase={phase}");
        EnemyExpandingRangeTelegraph warn = null;
        try
        {
            animator.speed = _baseAnimatorSpeed;
            _steer = true;
            int startHash = Animator.StringToHash(stompStartState);
            animator.CrossFadeInFixedTime(startHash, 0.15f, animatorLayer, 0f);
            warn = EnemyExpandingRangeTelegraph.SpawnCircle(Body.position, ringRadius.y, warnOutline, warnFill);
            float t0 = Time.time, startLen = 0.7f;
            while (Time.time - t0 < startLen)
            {
                if (Interrupted()) yield break;
                warn.SetWorldCenter(Body.position);
                warn.SetFill01((Time.time - t0) / startLen);
                yield return null;
            }
            warn.Dispose(); warn = null;
            _steer = false;

            int loopHash = Animator.StringToHash(stompLoopState);
            for (int c = 0; c < cycles; c++)
            {
                animator.CrossFadeInFixedTime(loopHash, c == 0 ? 0.08f : 0f, animatorLayer, 0f);
                yield return null;
                yield return null;
                int k = 0;
                float guard = Time.time + 3f;
                while (Time.time < guard)
                {
                    if (Interrupted()) yield break;
                    float n = Normalized(loopHash);
                    if (k < stompImpactNormalized.Length && n >= stompImpactNormalized[k])
                    {
                        StartCoroutine(CoRing(Body.position, ringDamage));
                        k++;
                    }
                    if (n >= 0.985f || (k >= stompImpactNormalized.Length && n < stompImpactNormalized[0] && n > 0f)) break;
                    yield return null;
                }
            }

            int endHash = Animator.StringToHash(stompEndState);
            animator.CrossFadeInFixedTime(endHash, 0.05f, animatorLayer, 0f);
            yield return null;
            yield return null;
            bool finalDone = false;
            float g2 = Time.time + 3f;
            while (Time.time < g2)
            {
                if (Interrupted()) yield break;
                float n = Normalized(endHash);
                if (!finalDone && n >= stompEndImpactNormalized)
                {
                    finalDone = true;
                    TryHitCircle(Body.position, finalRadius, finalDamage);
                    StartCoroutine(CoRing(Body.position, ringDamage));
                    _recoverUntil = Time.time + 1.4f;
                }
                if (n >= 0.97f) break;
                yield return null;
            }
        }
        finally
        {
            if (warn != null) warn.Dispose();
            End();
        }
    }

    IEnumerator CoRing(Vector3 center, float damage)
    {
        var tel = EnemyExpandingRangeTelegraph.SpawnCircle(center, ringRadius.y, ringOutline, ringFill);
        bool hit = false;
        float t0 = Time.time;
        while (Time.time - t0 < ringExpandSeconds)
        {
            float u = (Time.time - t0) / ringExpandSeconds;
            float r = Mathf.Lerp(ringRadius.x, ringRadius.y, u);
            tel.SetFill01(r / ringRadius.y);
            if (!hit)
            {
                Transform p = ResolvePlayer();
                if (p != null)
                {
                    Vector3 d = p.position - center; d.y = 0f;
                    float dist = d.magnitude;
                    bool grounded = Mathf.Abs(p.position.y - center.y) < 0.9f;
                    if (grounded && Mathf.Abs(dist - r) <= ringThickness * 0.5f)
                        hit = ApplyToPlayer(damage, PlayerDamageChannel.AreaEffect, center);
                }
            }
            yield return null;
        }
        tel.Dispose();
    }

    // ───────────────────────── 当たり ─────────────────────────

    bool TryHitSector(float radius, float halfAngle, float damage)
    {
        Transform p = ResolvePlayer();
        if (p == null) return false;
        Vector3 to = p.position - Body.position; to.y = 0f;
        if (to.magnitude > radius) return false;
        if (Vector3.Angle(FacingForward(), to) > halfAngle) return false;
        return ApplyToPlayer(damage, PlayerDamageChannel.MeleeHitbox, Body.position);
    }

    bool TryHitCircle(Vector3 c, float radius, float damage)
    {
        Transform p = ResolvePlayer();
        if (p == null) return false;
        Vector3 to = p.position - c; to.y = 0f;
        if (to.magnitude > radius) return false;
        return ApplyToPlayer(damage, PlayerDamageChannel.AreaEffect, c);
    }

    bool ApplyToPlayer(float damage, PlayerDamageChannel channel, Vector3 from)
    {
        if (_playerHealth == null || _playerHealth.IsDead) return false;
        if (PlayerDodgeController.IsDodging) { Log("dodged"); return false; }
        var gate = new PlayerDamageHitContext
        {
            Channel = channel,
            Target = _playerHealth,
            DealerRoot = transform,
            Source = this,
            DamageAmount = damage,
            ApplyKnockback = true,
        };
        if (!PlayerDamageReceiveGate.ShouldAcceptDamage(in gate, out _)) return false;
        float before = _playerHealth.CurrentHealth;
        _playerHealth.TakeDamage(damage, DamageHitContext.AtPoint(_playerHealth.transform.position + Vector3.up, -1, transform));
        PlayerHitImpact.Report(_playerHealth.transform.position, from, Mathf.Max(0f, before - _playerHealth.CurrentHealth));
        Log($"hit player {damage} ({_skill})");
        return true;
    }

    // ───────────────────────── 状態 ─────────────────────────

    void Begin(string skill)
    {
        _busy = true;
        _skill = skill;
        ResolvePlayer();
        if (!_locked)
        {
            _locked = true;
            animator.enabled = true;
            animator.ResetTrigger("Attack");
            _baseAnimatorSpeed = animator.speed > 0.01f ? animator.speed : 1f;
            if (enemyController != null)
            {
                enemyController.BeginChaseTranslationExternalLock("majakCombat");
                enemyController.RegisterExternalAttackConsumed(2f);
            }
            if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
                navAgent.isStopped = true;
        }
    }

    void End()
    {
        if (animator != null) animator.speed = _baseAnimatorSpeed;
        if (_locked)
        {
            _locked = false;
            if (enemyController != null)
            {
                enemyController.EndChaseTranslationExternalLock("majakCombat");
                enemyController.RegisterExternalAttackConsumed(1.2f);
            }
            if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
                navAgent.isStopped = false;
        }
        _steer = false;
        _busy = false;
        _routine = null;
        _skill = "";
        _nextUseTime = Time.time + Random.Range(cooldownSeconds.x, cooldownSeconds.y) * _cooldownScale;
    }

    float _cooldownScale = 1f;

    /// <summary>技の合間の待ち時間の倍率（強化版は 1 未満）。</summary>
    public void SetCooldownScale(float scale) => _cooldownScale = Mathf.Clamp(scale, 0.1f, 3f);

    void Abort()
    {
        if (_routine != null) StopCoroutine(_routine);
        if (_busy) End();
    }

    bool Interrupted()
    {
        if (health != null && health.IsDead) return true;
        return EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform);
    }

    void LateUpdate()
    {
        if (!_busy) return;
        if (enemyController != null) enemyController.RegisterExternalAttackConsumed(0.6f);
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
        {
            navAgent.isStopped = true;
            navAgent.velocity = Vector3.zero;
        }
        if (!_steer) return;
        Transform p = ResolvePlayer();
        if (p == null) return;
        Transform root = FacingRoot;
        Vector3 to = p.position - Body.position; to.y = 0f;
        if (to.sqrMagnitude < 1e-4f) return;
        Vector3 cur = root.forward; cur.y = 0f;
        if (cur.sqrMagnitude < 1e-6f) return;
        Vector3 next = Vector3.RotateTowards(cur.normalized, to.normalized, turnDegreesPerSecond * Mathf.Deg2Rad * Time.deltaTime, 0f);
        root.rotation = Quaternion.LookRotation(next, Vector3.up);
    }

    void StepForward(float meters)
    {
        if (meters <= 0f) return;
        Vector3 d = FacingForward() * meters;
        Transform p = ResolvePlayer();
        if (p != null)
        {
            Vector3 to = p.position - Body.position; to.y = 0f;
            if (to.magnitude < 1.6f) return;
        }
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
            navAgent.Move(d);
        else
            FacingRoot.position += d;
    }

    float Normalized(int hash)
    {
        var cur = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        if (cur.shortNameHash == hash) return cur.normalizedTime;
        var nx = animator.GetNextAnimatorStateInfo(animatorLayer);
        if (nx.shortNameHash == hash) return nx.normalizedTime;
        return 0f;
    }

    float ClipLength(float fallback)
    {
        var infos = animator.GetNextAnimatorClipInfo(animatorLayer);
        if (infos.Length == 0) infos = animator.GetCurrentAnimatorClipInfo(animatorLayer);
        return infos.Length > 0 && infos[0].clip != null ? infos[0].clip.length : fallback;
    }

    Vector3 FacingForward()
    {
        Vector3 f = FacingRoot.forward; f.y = 0f;
        return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
    }

    Transform FacingRoot
    {
        get
        {
            Transform t = enemyController != null ? enemyController.SyncedChaseFacingTransform : null;
            return t != null ? t : transform;
        }
    }

    Transform Body => animator != null ? animator.transform : transform;

    Transform ResolvePlayer()
    {
        if (_player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            _player = go != null ? go.transform : null;
            _playerHealth = go != null ? go.GetComponent<Health>() : null;
        }
        return _player;
    }

    void Log(string s)
    {
        if (debugLog) Debug.Log($"[MajakCombat] {s}", this);
    }
}
