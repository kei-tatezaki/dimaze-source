using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Animator の Down / GetUp トリガーで倒れ～起き上がりを再生。ダウン中は AI・移動を止める想定。
///
/// <para><b>倒れた姿で止める（2026-10-16）。</b>Down_Loop は倒れるクリップの最後の方で止めて「倒れたまま」を作る。
/// 止める位置は Animator の float「DownHoldTime」（Motion Time）で決める。以前の「速度 0 ＋ サイクルオフセット」は
/// ループしないクリップでは効かず、1 コマ目（立ち姿）で止まって「ダウン中に突っ立っている」になっていた。</para>
///
/// <para><b>逆再生で起き上がる。</b>起き上がり用のクリップが無い敵（ウィザード・ゴロツキ）は、Down_End に同じ倒れる
/// クリップを Motion Time「DownGetUpTime」で置き、ここで DownHoldTime → 0 へ動かして起き上がらせる。</para>
///
/// <para><b>壁に埋まらない。</b>倒れ始めに、倒れる向き（<see cref="fallDirectionLocal"/>）を一番空いている方へ向け直し、
/// それでも倒れる長さ（<see cref="fallReach"/>）が足りなければ壁から離れる向きへ押し出す（NavMesh の上だけ動く）。</para>
/// </summary>
[DisallowMultipleComponent]
public class EnemyDownStateController : MonoBehaviour, IGuaranteedCriticalSource
{
    [Header("Animator")]
    [SerializeField] Animator animator;
    [SerializeField, Min(0)] int animatorLayer;
    [SerializeField] string downTriggerName = "Down";
    [SerializeField] string getUpTriggerName = "GetUp";
    [SerializeField] string downStartStateName = "Down_Start";
    [SerializeField] string downLoopStateName = "Down_Loop";
    [SerializeField] string downEndStateName = "Down_End";

    [Header("タイミング")]
    [SerializeField, Min(0.2f)] float minDownLoopSeconds = 1.8f;
    [SerializeField, Min(0.5f)] float maxDownSeconds = 12f;
    [SerializeField, Min(0.1f)] float getUpMaxWaitSeconds = 4f;

    [Header("倒れた姿・逆再生の起き上がり（Animator の float があれば使う）")]
    [SerializeField] string downHoldTimeParam = "DownHoldTime";
    [SerializeField] string getUpTimeParam = "DownGetUpTime";
    [Tooltip("逆再生で起き上がるのにかける秒。")]
    [SerializeField, Min(0.2f)] float reverseGetUpSeconds = 1.1f;

    [Header("倒れるときに壁に埋まらない")]
    [SerializeField] bool keepClearOfWalls = true;
    [Tooltip("倒れる向き（体のローカル）。後ろへ倒れるなら (0,0,-1)。その場で崩れる敵は大きさだけ見る。")]
    [SerializeField] Vector3 fallDirectionLocal = new Vector3(0f, 0f, -1f);
    [Tooltip("倒れた体が伸びる長さ（ローカル単位。体の大きさ＝lossyScale を掛ける）。")]
    [SerializeField, Min(0f)] float fallReach = 1.0f;
    [Tooltip("倒れる向き以外にも、この半径（ローカル単位）は空ける。")]
    [SerializeField, Min(0f)] float bodyRadius = 0.45f;
    [Tooltip("向き直り・押し出しにかける秒（倒れ始めの動きに混ぜる）。")]
    [SerializeField, Min(0.05f)] float wallAdjustSeconds = 0.3f;

    [Header("Animator 無し（かかし等）")]
    [Tooltip("ON: Animator が無くても倒れ扱いにする。倒れる見た目は別のスクリプトが IsDowned を見て作る。")]
    [SerializeField] bool proceduralDown;

    [Header("ダウン中の被ダメージ")]
    [Tooltip("ダウン中にプレイヤーから受けるダメージの倍率。ダウン＝斬れる時間の報酬。（2026-11-18 から Health は使わない。会心に一本化）")]
    [SerializeField, Min(1f)] float damageMultiplierWhileDowned = 2f;
    // 2026-11-18 本人「条件は敵ごとに違う。ない敵もいる」: ダウン中を会心にするかは敵ごとに決める
    [Tooltip("ダウン中にプレイヤーの攻撃を必ず会心にするか。敵ごとに決める。")]
    [SerializeField] bool criticalWhileDowned = true;

    [Header("連携")]
    [SerializeField] EnemyDownGauge downGauge;
    [SerializeField] Health health;

    Coroutine activeRoutine;

    // 決まった秒数だけ倒れる（アニメの倒れは使わず、見た目は別のスクリプトが作る）。魔力を吸い尽くされたダウン用（2026-11-10）
    float _scriptedHoldSeconds = -1f;
    bool _skipPresentation;   // 呼ぶ側が自分で止め・演出を出すとき（魔力を吸い尽くされたダウン）

    /// <summary>
    /// 決まった秒数だけダウンさせる。Animator の倒れ・起き上がりは使わない（見た目は IsDowned と IsScriptedDown を見る別のスクリプトが作る）。
    /// ダウン中の被ダメージ倍率・ヒットストップ・壁から離すのは普通のダウンと同じ。
    /// </summary>
    /// <param name="damageBonus">
    /// false: 動きは止まるが、ダウンの被ダメージ倍率（＝会心の表示）は付けない。
    /// 魔力を吸われて目を回している間用（2026-11-18 本人「ごろつきの魔力を吸うと全部クリティカルになるから直して」）。
    /// </param>
    public void BeginScriptedDown(float seconds, bool presentation = true, bool damageBonus = true)
    {
        if (!isActiveAndEnabled || IsDowned || (health != null && health.IsDead))
            return;
        _scriptedHoldSeconds = Mathf.Max(0.3f, seconds);
        _skipPresentation = !presentation;
        _noDamageBonusPending = !damageBonus;
        BeginDown();
        _noDamageBonusPending = false;
        _skipPresentation = false;
        if (!IsDowned)
            _scriptedHoldSeconds = -1f;
    }

    bool _noDamageBonus;          // 今のダウンは被ダメージ倍率（会心）を付けない
    bool _noDamageBonusPending;   // BeginScriptedDown → BeginDown の間だけ立つ

    /// <summary>ダウン中で、被ダメージ倍率（会心）が付く状態か。数字の見た目（会心の札）はこれを見る。</summary>
    public bool IsDownedWithDamageBonus => criticalWhileDowned && IsDowned && !_noDamageBonus;

    /// <summary>
    /// 止まっているだけで、ダウンの報酬（会心）は無い状態か。魔力を吸われて目を回している間（魔力切れ）がこれ。
    /// 画面の「ダウン」表示は出さず、「魔力切れ」と出す（2026-11-18 本人「ダウンじゃなくて、魔力切れ状態にしない？」）。
    /// </summary>
    public bool IsStaggerOnly => IsDowned && _noDamageBonus;

    /// <summary>ダウン中にプレイヤーの攻撃を必ず会心にするか（敵ごとの設定）。</summary>
    public bool CriticalWhileDowned { get => criticalWhileDowned; set => criticalWhileDowned = value; }

    /// <summary>ダウン中（会心が付く状態）なら必ず会心。</summary>
    public bool GuaranteesCritical(in DamageHitContext context) => criticalWhileDowned && IsDowned && !_noDamageBonus;

    /// <summary>
    /// Animator の倒れ・起き上がりを使わず、決まった秒数だけ倒れる形にする（見た目は IsDowned を見る別のスクリプトが作る）。
    /// ゴロツキは倒れのクリップが「丸まる」動きで、ダウンなのに固くなったように見えたので、仰向けに替える（2026-11-10）。
    /// </summary>
    public void UseProceduralDown(float holdSeconds)
    {
        proceduralDown = true;
        downTriggerName = "";
        getUpTriggerName = "";
        getUpTimeParam = "";
        minDownLoopSeconds = Mathf.Max(0.3f, holdSeconds);
    }

    /// <summary>今のダウンが BeginScriptedDown のものか。</summary>
    public bool IsScriptedDown => IsDowned && _scriptedHoldSeconds > 0f;

    public bool IsDowned { get; private set; }

    /// <summary>ダウン中は damageMultiplierWhileDowned、それ以外は 1。</summary>
    public float DamageMultiplierWhileDowned => IsDownedWithDamageBonus ? damageMultiplierWhileDowned : 1f;

    public bool CanPlayDownAnimation =>
        proceduralDown
        || animator != null
        && animator.runtimeAnimatorController != null
        && HasAnimatorTrigger(animator, downTriggerName);

    public static bool IsHierarchyDowned(Transform t)
    {
        if (t == null)
            return false;
        EnemyDownStateController c = t.GetComponentInParent<EnemyDownStateController>(true);
        return c != null && c.BlocksLocomotion();
    }

    /// <summary>ダウン演出コルーチン稼働中のみ移動を止める（GetUp 失敗で Animator だけ残って永続ブロックしない）。</summary>
    public bool BlocksLocomotion()
    {
        return IsDowned || activeRoutine != null;
    }

    void Awake()
    {
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (health == null)
            health = GetComponent<Health>();
        if (downGauge == null)
            downGauge = GetComponent<EnemyDownGauge>();
    }

    public void BeginDown()
    {
        if (!isActiveAndEnabled || IsDowned)
            return;

        if (health != null && health.IsDead)
            return;

        CancelStunOnHierarchy();
        if (activeRoutine != null)
            StopCoroutine(activeRoutine);

        IsDowned = true;
        _noDamageBonus = _noDamageBonusPending;   // 普通のダウン（ゲージ）は必ず倍率あり
        FreezeLocomotionForDown();
        activeRoutine = StartCoroutine(CoDownRoutine());

        // ダウンさせた瞬間は長めに止める（2026-10-25）。止め → スロー → 戻す ＋ ズーム・インパクトフレーム・音引き
        if (!_skipPresentation)
        {
            CombatHitStop.RequestFreezeThenSlow(
                ActionSpeedTuning.DownFreezeSeconds,
                ActionSpeedTuning.AttackHitStopTimeScale,
                ActionSpeedTuning.DownSlowSeconds,
                ActionSpeedTuning.DownSlowTimeScale,
                ActionSpeedTuning.SlowRecoverSeconds);
            HitImpactPresentation.Play(HitImpactPresentation.Weight.Down, transform,
                transform.position + Vector3.up * 1.1f);
        }
        if (keepClearOfWalls)
            StartCoroutine(CoKeepClearOfWalls());
    }

    public void CancelDownImmediately()
    {
        _scriptedHoldSeconds = -1f;
        IsDowned = false;
        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        ForceLeaveDownAnimator();
    }

    /// <summary>
    /// 死亡時用のキャンセル。Animator には一切触らない。
    /// GetUp トリガや Idle への CrossFade を撃つと死亡アニメと競合し、
    /// 死亡ステートに入れないまま死亡待ちが上限まで伸びて死体が残る。
    /// </summary>
    public void CancelDownForDeath()
    {
        IsDowned = false;
        if (activeRoutine == null)
            return;

        StopCoroutine(activeRoutine);
        activeRoutine = null;
    }

    bool IsDeadNow => health != null && health.IsDead;

    void OnDisable()
    {
        CancelDownImmediately();
    }

    IEnumerator CoDownRoutine()
    {
        float startUnscaled = Time.unscaledTime;

        if (_scriptedHoldSeconds > 0f)
        {
            float t0 = Time.time;
            while (Time.time - t0 < _scriptedHoldSeconds && !IsDeadNow)
            {
                FreezeLocomotionForDown();
                yield return null;
            }
            _scriptedHoldSeconds = -1f;
            IsDowned = false;
            activeRoutine = null;
            downGauge?.OnDownStateEnded();
            yield break;
        }

        if (animator != null && animator.isActiveAndEnabled && HasAnimatorTrigger(animator, downTriggerName))
        {
            animator.ResetTrigger(downTriggerName);
            animator.SetTrigger(downTriggerName);
        }

        yield return null;

        float loopStart = Time.unscaledTime;
        while (Time.unscaledTime - startUnscaled < maxDownSeconds)
        {
            if (health != null && health.IsDead)
                break;

            if (IsInAnyDownState())
            {
                if (IsInState(downLoopStateName) && Time.unscaledTime - loopStart >= minDownLoopSeconds)
                    break;
                if (IsInState(downStartStateName) && Time.unscaledTime - loopStart > 0.5f)
                    loopStart = Time.unscaledTime;
            }
            else if (Time.unscaledTime - startUnscaled >= minDownLoopSeconds
                     && Time.unscaledTime - startUnscaled > 0.35f)
                break;

            yield return null;
        }

        // 死んでいるなら起き上がらせない。ここで GetUp を撃つと死亡アニメを上書きしてしまう。
        if (IsDeadNow)
        {
            IsDowned = false;
            activeRoutine = null;
            yield break;
        }

        // 起き上がり用クリップが無い敵: 倒れたクリップを逆再生（DownGetUpTime を止めた位置 → 0）
        bool reverse = animator != null && animator.isActiveAndEnabled && HasAnimatorFloat(animator, getUpTimeParam);
        float holdTime = reverse && HasAnimatorFloat(animator, downHoldTimeParam) ? animator.GetFloat(downHoldTimeParam) : 0.97f;
        if (reverse)
            animator.SetFloat(getUpTimeParam, holdTime);

        if (animator != null && animator.isActiveAndEnabled && HasAnimatorTrigger(animator, getUpTriggerName))
        {
            animator.ResetTrigger(getUpTriggerName);
            animator.SetTrigger(getUpTriggerName);
        }

        if (reverse)
        {
            float t0 = Time.time;
            while (Time.time - t0 < reverseGetUpSeconds)
            {
                if (health != null && health.IsDead)
                    break;
                float k = Mathf.Clamp01((Time.time - t0) / reverseGetUpSeconds);
                k = k * k * (3f - 2f * k);
                animator.SetFloat(getUpTimeParam, Mathf.Lerp(holdTime, 0f, k));
                yield return null;
            }
            if (!IsDeadNow)
                animator.SetFloat(getUpTimeParam, 0f);
        }

        float getUpStart = Time.unscaledTime;
        while (Time.unscaledTime - getUpStart < getUpMaxWaitSeconds)
        {
            if (health != null && health.IsDead)
                break;
            if (!IsInAnyDownState())
                break;
            yield return null;
        }

        IsDowned = false;
        activeRoutine = null;
        ForceLeaveDownAnimator();
        downGauge?.OnDownStateEnded();
    }

    void ForceLeaveDownAnimator()
    {
        // 死亡後は Animator を死亡側に任せる（起き上がりで死亡ステートを潰さない）
        if (IsDeadNow)
            return;

        if (animator == null || !animator.isActiveAndEnabled || !IsInAnyDownState())
            return;

        // 普段の移動ステートへ戻す（敵ごとに名前が違う）
        foreach (string stateName in RecoverStateNames)
        {
            int hash = Animator.StringToHash(stateName);
            if (animator.HasState(animatorLayer, hash))
            {
                animator.CrossFadeInFixedTime(hash, 0.15f, animatorLayer);
                return;
            }
        }

        if (HasAnimatorTrigger(animator, getUpTriggerName))
        {
            animator.ResetTrigger(getUpTriggerName);
            animator.SetTrigger(getUpTriggerName);
        }
    }

    static readonly string[] RecoverStateNames = { "Idle Walk Run Blend", "Locomotion", "WalkRun", "Idle" };

    /// <summary>
    /// 倒れ始めに、倒れる向きを一番空いている方へ向け直し、それでも足りなければ壁から離す。
    /// 動かすのは NavMeshAgent.Move（NavMesh の外へは出ない）。Agent が無ければ動かさない。
    /// </summary>
    IEnumerator CoKeepClearOfWalls()
    {
        float scale = Mathf.Max(0.1f, transform.lossyScale.y);
        float reach = fallReach * scale;
        float radius = bodyRadius * scale;
        Vector3 fallLocal = fallDirectionLocal;
        fallLocal.y = 0f;
        bool directional = fallLocal.sqrMagnitude > 0.01f && reach > radius + 0.05f;

        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        Vector3 origin = transform.position + Vector3.up * 0.5f * scale;

        // 1) 一番空いている向き（16 方向）
        Quaternion startRot = transform.rotation;
        Quaternion targetRot = startRot;
        if (directional)
        {
            Vector3 fallWorld = transform.TransformDirection(fallLocal.normalized);
            fallWorld.y = 0f;
            float currentClear = Clearance(origin, fallWorld.normalized, reach + 0.5f);
            if (currentClear < reach)
            {
                float best = currentClear;
                Vector3 bestDir = fallWorld.normalized;
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI * 2f / 16f;
                    var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    float c = Clearance(origin, d, reach + 0.5f);
                    if (c > best + 0.05f) { best = c; bestDir = d; }
                }
                // 倒れる向きが bestDir になるような体の向き
                Quaternion delta = Quaternion.FromToRotation(fallWorld.normalized, bestDir);
                targetRot = delta * startRot;
            }
        }

        float t0 = Time.time;
        while (Time.time - t0 < wallAdjustSeconds)
        {
            if (!IsDowned || (health != null && health.IsDead))
                yield break;
            float k = Mathf.Clamp01((Time.time - t0) / wallAdjustSeconds);
            transform.rotation = Quaternion.Slerp(startRot, targetRot, k * k * (3f - 2f * k));

            // 2) 押し出し: 倒れる向きは reach、ほかは radius だけ空ける
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
            {
                origin = transform.position + Vector3.up * 0.5f * scale;
                Vector3 push = Vector3.zero;
                Vector3 fallNow = directional ? transform.TransformDirection(fallLocal.normalized) : Vector3.zero;
                fallNow.y = 0f;
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.PI * 2f / 12f;
                    var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    float need = radius;
                    if (directional)
                        need = Mathf.Lerp(radius, reach, Mathf.Clamp01(Vector3.Dot(d, fallNow.normalized)));
                    float c = Clearance(origin, d, need + 0.05f);
                    if (c < need)
                        push -= d * (need - c);
                }
                if (push.sqrMagnitude > 0.0001f)
                {
                    Vector3 step = Vector3.ClampMagnitude(push, 6f * Time.deltaTime);
                    agent.Move(step);
                }
            }
            yield return null;
        }
        if (IsDowned && !(health != null && health.IsDead))
            transform.rotation = targetRot;
    }

    /// <summary>origin から dir へ、壁など動かない物までの距離（maxDist で打ち切り）。自分・敵・トリガーは無視。</summary>
    float Clearance(Vector3 origin, Vector3 dir, float maxDist)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, dir, maxDist, ~0, QueryTriggerInteraction.Ignore);
        float best = maxDist;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c.transform.IsChildOf(transform))
                continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)
                continue;
            if (c.GetComponentInParent<Health>() != null)
                continue;   // 敵・プレイヤー・壊せる物は押し出しの相手にしない
            if (Mathf.Abs(hits[i].normal.y) > 0.6f)
                continue;   // 床・坂
            best = Mathf.Min(best, hits[i].distance);
        }
        return best;
    }

    void FreezeLocomotionForDown()
    {
        // 自分の敵プレハブ内だけ止める（transform.root だと共有 enemyRoot 配下の全敵が止まる）
        NavMeshAgent[] agents = GetComponentsInChildren<NavMeshAgent>(true);
        for (int i = 0; i < agents.Length; i++)
        {
            NavMeshAgent a = agents[i];
            if (a == null || !a.isActiveAndEnabled)
                continue;
            a.isStopped = true;
            a.ResetPath();
            a.velocity = Vector3.zero;
        }
    }

    bool IsInAnyDownState() =>
        IsInState(downStartStateName) || IsInState(downLoopStateName) || IsInState(downEndStateName);

    bool IsInState(string stateName)
    {
        if (animator == null || !animator.isActiveAndEnabled || string.IsNullOrEmpty(stateName))
            return false;
        if (animator.layerCount <= animatorLayer)
            return false;

        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(animatorLayer);
        if (cur.IsName(stateName))
            return true;
        if (animator.IsInTransition(animatorLayer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(animatorLayer);
            if (next.IsName(stateName))
                return true;
        }

        return false;
    }

    static bool HasAnimatorFloat(Animator anim, string paramName)
    {
        if (anim == null || string.IsNullOrEmpty(paramName))
            return false;
        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == paramName)
                return true;
        }

        return false;
    }

    static bool HasAnimatorTrigger(Animator anim, string triggerName)
    {
        if (anim == null || string.IsNullOrEmpty(triggerName))
            return false;
        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
                return true;
        }

        return false;
    }

    void CancelStunOnHierarchy()
    {
        Transform root = transform;
        foreach (EnemyCombatVitality v in root.GetComponentsInChildren<EnemyCombatVitality>(true))
            v.CancelStunImmediately();
    }
}
