using UnityEngine;

/// <summary>
/// 会話AI（NPCInterview / LLM）とは別系統の「戦闘用」行動フロー。
/// 現状はルールベース。将来 LLM や行動テーブルを挟むなら
/// <see cref="RuleBasedCombatBrain.Evaluate"/> の置き換えで拡張する。
/// </summary>
/// <remarks>非推奨: <see cref="EnemyNavMeshSimpleTwinDriver"/> + <see cref="EnemyEngagementBrain"/> に統一。Boss 以外では使用しない。</remarks>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
public class CombatAIController : MonoBehaviour
{
    [Header("目標")]
    [Tooltip("追いかける対象（未設定なら Tag:Player を探す）")]
    public Transform target;

    [Header("移動")]
    public float moveSpeed = 4f;
    public float stopDistance = 1.5f;
    public float rotationSpeed = 8f;

    [Header("攻撃")]
    [Tooltip("旧ロジック／ログ用。TwinTap 敵では EnemyController.attackRange に同期される。")]
    public float attackRange = 2f;
    [Tooltip("1回の攻撃ダメージ")]
    public float attackDamage = 15f;
    [Tooltip("攻撃間隔（秒）")]
    public float attackInterval = 1.2f;
    [Tooltip("PreviewRoot は攻撃アニメで揺れるため、射程ギリギリで「攻撃／回転」がチラつく。一度射程内なら、この距離だけ余裕を持って離れないと射程外扱いに戻す（0 で無効＝毎フレーム raw 距離）。")]
    [SerializeField, Min(0f)] float attackRangeReleaseExtra = 0.18f;

    [Header("攻撃命令フロー（ダメージ当り判定ではない）")]
    [Tooltip("ON: 脳が攻撃命令をラッチしたあと、攻撃命令範囲に入ったら TryDispatchAnimatorAttack。OFF: 従来どおりヒステリシス付き attackRange 内で即攻撃。")]
    [SerializeField] bool useAttackCommandFlow = true;
    [Tooltip("プレイヤーがこの XZ 円内にいて「その場にいても振りに合いそう」とみなす半径（ダメージ判定の当たりより広い想定）。")]
    [SerializeField, Min(0.05f)] float attackCommandRange = 2.2f;
    [SerializeField, Min(0f)] float attackCommandRangeReleaseExtra = 0.22f;
    [Tooltip("この距離より外では攻撃命令を出さない（PreviewRoot 基準 XZ）。")]
    [SerializeField, Min(0.1f)] float attackEngageMaxDistance = 10f;
    [Tooltip("攻撃命令を視界と結びつける。未設定なら視界チェックなし（常に見えている扱い）。")]
    [SerializeField] EnemyVisionSensor visionSensor;
    [SerializeField, Min(0f)] float unlatchAttackCommandAfterUnseenSeconds = 2f;

    [Header("デバッグ")]
    public bool logDecisions;

    CharacterController _cc;
    float _nextAttackTime;
    IUnitCombatStats _stats;
    EnemyController _enemyController;
    EnemyCombatRangeTrigger _combatRangeTrigger;
    Health _health;
    EnemyEngagementBrain _engagementBrain;
    /// <summary>ヒステリシス付き「攻撃射程ゾーン」内か（ReleaseExtra 参照）。従来フロー用。</summary>
    bool _attackRangeZoneActive;
    bool _attackCommandZoneActive;
    bool _attackCommandLatched;
    float _unseenForAttackLatchSinceUnscaled = float.NaN;

    public bool UsesAttackCommandFlow => useAttackCommandFlow;
    public bool HasAttackCommandLatched => _attackCommandLatched;
    public bool IsInAttackCommandZone => _attackCommandZoneActive;

    void Awake()
    {
        _combatRangeTrigger = this.GetComponentOrNull<EnemyCombatRangeTrigger>()
            ?? GetComponentInParent<EnemyCombatRangeTrigger>()
            ?? GetComponentInChildren<EnemyCombatRangeTrigger>(true);
        if (visionSensor == null)
            visionSensor = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        _engagementBrain = GetComponent<EnemyEngagementBrain>();
    }

    void Start()
    {
        _cc = GetComponent<CharacterController>();
        _stats = GetComponent<IUnitCombatStats>();
        _enemyController = GetComponent<EnemyController>();
        _health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        if (_stats != null)
        {
            moveSpeed = _stats.MoveSpeed;
            attackDamage = _stats.Attack;
        }

        if (target == null)
        {
            var go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) target = go.transform;
        }
        _nextAttackTime = Time.time;
    }

    void OnDisable()
    {
        if (_enemyController != null)
            _enemyController.SyncCombatAIChaseTranslationAllowFromBrain(true);
    }

    void Update()
    {
        bool combatAiEvaluatedPursue = false;
        bool pursueFromBrain = true;

        try
        {
            if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
                return;
            if (_health != null && _health.IsDead)
                return;
            if (_engagementBrain != null && !_engagementBrain.IsEngagement)
                return;

            if (_enemyController != null
                && !_enemyController.IsChaseLocomotionStateAllowedForMovement()
                && !useAttackCommandFlow)
                return;

            if (target == null)
            {
                var go = GameObject.FindGameObjectWithTag("Player");
                if (go != null) target = go.transform;
            }
            if (target == null)
                return;

            if (_enemyController != null)
                attackRange = _enemyController.attackRange;

            _combatRangeTrigger?.RefreshAttackZoneState();

            var ctx = BuildContext();
            bool doAttackLegacy;
            if (useAttackCommandFlow)
            {
                bool extendedCmd = attackCommandRangeReleaseExtra > 0.01f
                    && QueryPlayerInAttackCommandRangeXZ(attackCommandRange + attackCommandRangeReleaseExtra);
                bool rawCmd = QueryPlayerInAttackCommandRangeXZ(attackCommandRange);
                UpdateAttackCommandZoneSticky(rawCmd, extendedCmd);

                pursueFromBrain = ctx.HasTarget && !_attackCommandZoneActive;
                combatAiEvaluatedPursue = true;
                if (_enemyController != null)
                    _enemyController.SyncCombatAIChaseTranslationAllowFromBrain(pursueFromBrain);

                UpdateAttackLatchFromVision();

                bool visible = visionSensor == null || visionSensor.PlayerVisibleNow;
                bool inEngage = ctx.DistanceToTargetXZ <= attackEngageMaxDistance;
                // クールダウンは EnemyController の単一ゲートに一元化（EC が無い場合のみ従来のローカル管理）。
                bool cooldownOk = _enemyController != null
                    ? !_enemyController.IsAttackOnCooldown
                    : Time.time >= _nextAttackTime;

                if (cooldownOk && visible && inEngage)
                    _attackCommandLatched = true;

                if (logDecisions && (_attackCommandLatched || pursueFromBrain))
                    Debug.Log("[CombatAI] " + name + " cmdLatched=" + _attackCommandLatched + " pursue=" + pursueFromBrain
                        + " cmdZone=" + _attackCommandZoneActive + " atkDist=" + ctx.DistanceToTargetXZ.ToString("F2"));

                if (_attackCommandLatched && _attackCommandZoneActive && cooldownOk)
                {
                    if (TryAttackPlayer())
                    {
                        if (_enemyController == null)
                            _nextAttackTime = Time.time + attackInterval;
                        _attackCommandLatched = false;
                    }
                    else if (_enemyController == null)
                    {
                        _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + Mathf.Clamp(attackInterval * 0.25f, 0.12f, 0.5f));
                    }
                }

                doAttackLegacy = false;
            }
            else
            {
                bool extendedIn = attackRangeReleaseExtra > 0.01f && QueryPlayerWithinAttackRangeXZ(attackRange + attackRangeReleaseExtra);
                UpdateAttackZoneSticky(ctx.InAttackRangeZoneRaw, extendedIn);
                RuleBasedCombatBrain.Evaluate(ctx, attackRange, stopDistance, _attackRangeZoneActive, out doAttackLegacy, out pursueFromBrain);
                combatAiEvaluatedPursue = true;
                if (_enemyController != null)
                    _enemyController.SyncCombatAIChaseTranslationAllowFromBrain(pursueFromBrain);

                if (logDecisions && (doAttackLegacy || pursueFromBrain))
                    Debug.Log("[CombatAI] " + name + " attack=" + doAttackLegacy + " pursue=" + pursueFromBrain
                        + " inRange=" + ctx.InAttackRangeZoneRaw + " atkDist=" + ctx.DistanceToTargetXZ.ToString("F2") + " chaseDist=" + ctx.DistanceForChaseXZ.ToString("F2"));

                if (doAttackLegacy)
                {
                    if (TryAttackPlayer())
                    {
                        if (_enemyController == null)
                            _nextAttackTime = Time.time + attackInterval;
                    }
                    else if (_enemyController == null)
                    {
                        _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + Mathf.Clamp(attackInterval * 0.25f, 0.12f, 0.5f));
                    }
                }
            }

            if (_enemyController == null && pursueFromBrain)
            {
                PursueTarget();
            }
        }
        finally
        {
            if (_enemyController != null && !combatAiEvaluatedPursue)
                _enemyController.SyncCombatAIChaseTranslationAllowFromBrain(true);
        }
    }

    void UpdateAttackLatchFromVision()
    {
        if (visionSensor == null || unlatchAttackCommandAfterUnseenSeconds <= 0f)
        {
            _unseenForAttackLatchSinceUnscaled = float.NaN;
            return;
        }

        if (visionSensor.PlayerVisibleNow)
        {
            _unseenForAttackLatchSinceUnscaled = float.NaN;
            return;
        }

        float now = Time.unscaledTime;
        if (float.IsNaN(_unseenForAttackLatchSinceUnscaled))
            _unseenForAttackLatchSinceUnscaled = now;
        else if (now - _unseenForAttackLatchSinceUnscaled >= unlatchAttackCommandAfterUnseenSeconds)
        {
            _attackCommandLatched = false;
            _unseenForAttackLatchSinceUnscaled = float.NaN;
        }
    }

    CombatAIContext BuildContext()
    {
        Transform attackRoot = _enemyController != null ? _enemyController.StableChaseDistanceRoot : transform;
        Vector3 toAtk = target.position - attackRoot.position;
        toAtk.y = 0f;
        float distAtk = toAtk.magnitude;

        Transform chaseRoot = transform;
        if (_enemyController != null)
            chaseRoot = _enemyController.StableChaseDistanceRoot;
        Vector3 toChase = target.position - chaseRoot.position;
        toChase.y = 0f;
        float distChase = toChase.magnitude;

        bool inRange = attackRange > 0.01f && QueryPlayerWithinAttackRangeXZ(attackRange);

        return new CombatAIContext
        {
            HasTarget = true,
            DistanceToTargetXZ = distAtk,
            DistanceForChaseXZ = distChase,
            CanAttackByCooldown = Time.time >= _nextAttackTime,
            InAttackRangeZoneRaw = inRange,
        };
    }

    /// <summary>
    /// 攻撃開始は距離のみ（前方扇は使わない）。基準は BuildContext と同じ PreviewRoot／transform。
    /// </summary>
    bool QueryPlayerWithinAttackRangeXZ(float radius)
    {
        if (target == null || radius <= 0.01f)
            return false;

        Transform origin = _enemyController != null ? _enemyController.StableChaseDistanceRoot : transform;

        if (_combatRangeTrigger != null
            && _combatRangeTrigger.enabled
            && _combatRangeTrigger.gameObject.activeInHierarchy
            && Mathf.Abs(radius - attackRange) < 0.02f)
            return _combatRangeTrigger.PlayerInsideAttackZone;

        Vector3 to = target.position - origin.position;
        to.y = 0f;
        return to.sqrMagnitude <= radius * radius;
    }

    /// <summary>
    /// ダメージ当たりではない「攻撃命令範囲」（立ち止まりで振りに合う円筒）の XZ 判定。
    /// </summary>
    bool QueryPlayerInAttackCommandRangeXZ(float radius)
    {
        if (target == null || radius <= 0.01f)
            return false;

        Transform origin = _enemyController != null ? _enemyController.StableChaseDistanceRoot : transform;

        Vector3 to = target.position - origin.position;
        to.y = 0f;
        return to.sqrMagnitude <= radius * radius;
    }

    /// <summary>
    /// ヒステリシス：コア射程はトリガー／距離、外側リング（attackRangeReleaseExtra）は距離で維持。
    /// </summary>
    void UpdateAttackZoneSticky(bool coreIn, bool extendedIn)
    {
        if (attackRange <= 0.01f)
        {
            _attackRangeZoneActive = false;
            return;
        }

        if (coreIn)
        {
            _attackRangeZoneActive = true;
            return;
        }

        if (attackRangeReleaseExtra <= 0f)
        {
            _attackRangeZoneActive = false;
            return;
        }

        if (!extendedIn)
            _attackRangeZoneActive = false;
    }

    void UpdateAttackCommandZoneSticky(bool coreIn, bool extendedIn)
    {
        if (attackCommandRange <= 0.01f)
        {
            _attackCommandZoneActive = false;
            return;
        }

        if (coreIn)
        {
            _attackCommandZoneActive = true;
            return;
        }

        if (attackCommandRangeReleaseExtra <= 0f)
        {
            _attackCommandZoneActive = false;
            return;
        }

        if (!extendedIn)
            _attackCommandZoneActive = false;
    }

    void PursueTarget()
    {
        if (_cc == null)
            return;

        Transform chaseRoot = transform;
        if (_enemyController != null)
            chaseRoot = _enemyController.StableChaseDistanceRoot;
        Vector3 toStopCheck = target.position - chaseRoot.position;
        toStopCheck.y = 0f;
        if (toStopCheck.sqrMagnitude < 0.01f)
            return;

        Vector3 toPlayerFromRoot = target.position - transform.position;
        toPlayerFromRoot.y = 0f;
        if (toPlayerFromRoot.sqrMagnitude < 1e-8f) return;

        toPlayerFromRoot.Normalize();
        Vector3 move = toPlayerFromRoot * (moveSpeed * Time.deltaTime);
        _cc.Move(move);
        Quaternion look = Quaternion.LookRotation(toPlayerFromRoot);
        transform.rotation = Quaternion.Slerp(transform.rotation, look, rotationSpeed * Time.deltaTime);
    }

    /// <returns>攻撃が実際に発行されたら true（クールダウン進行に使用）。</returns>
    bool TryAttackPlayer()
    {
        EnemyController ec = _enemyController
            ?? this.GetComponentOrNull<EnemyController>()
            ?? GetComponentInParent<EnemyController>()
            ?? GetComponentInChildren<EnemyController>(true);
        if (ec != null)
            return ec.RequestAnimatorAttack();

        if (target == null)
            return false;
        var health = target.GetComponent<Health>();
        if (health != null)
        {
            float damage = _stats != null ? _stats.Attack : attackDamage;
            // Attack を _stats から取っているので、貫通も同じ出所から載せる。
            var hitContext = default(DamageHitContext)
                .WithPenetration(_stats != null ? Mathf.Max(0f, _stats.Penetration) : 0f);
            health.TakeDamage(damage, in hitContext);
        }
        return true;
    }
}

/// <summary> 戦闘判断に使うスナップショット（将来 LLM 入力の素にできる） </summary>
public struct CombatAIContext
{
    public bool HasTarget;
    /// <summary>PreviewRoot までの距離（ログ用）。攻撃可否は距離ベース。</summary>
    public float DistanceToTargetXZ;
    /// <summary>StableChaseDistanceRoot（MotionRoot 等）基準。追跡続行に使用。</summary>
    public float DistanceForChaseXZ;
    public bool CanAttackByCooldown;
    /// <summary>このフレーム、攻撃距離内か（ヒステリシス前）。</summary>
    public bool InAttackRangeZoneRaw;
}

public enum CombatAIIntent
{
    Hold,
    Pursue,
    AttackPlayer,
}

/// <summary> ルールベースの戦闘意思決定。将来別実装に差し替え可。 </summary>
public static class RuleBasedCombatBrain
{
    /// <summary>attack / pursue は同時に true になり得る（既存 EnemyAI 相当）</summary>
    public static void Evaluate(in CombatAIContext ctx, float attackRange, float stopDistance, out bool attack, out bool pursue)
    {
        bool inAttackZone = ctx.InAttackRangeZoneRaw;
        Evaluate(ctx, attackRange, stopDistance, inAttackZone, out attack, out pursue);
    }

    /// <summary>
    /// <paramref name="inAttackRangeZone"/> はヒステリシス等で事前計算した「射城内」フラグ。
    /// </summary>
    public static void Evaluate(in CombatAIContext ctx, float attackRange, float stopDistance, bool inAttackRangeZone, out bool attack, out bool pursue)
    {
        attack = ctx.HasTarget && inAttackRangeZone && ctx.CanAttackByCooldown;
        pursue = ctx.HasTarget && !inAttackRangeZone;
    }

    /// <summary> 単一の主目的だけ欲しい場合（UI表示・ログ用）</summary>
    public static CombatAIIntent DecidePrimary(in CombatAIContext ctx, float attackRange, float stopDistance)
    {
        Evaluate(ctx, attackRange, stopDistance, out bool atk, out bool pur);
        if (atk) return CombatAIIntent.AttackPlayer;
        if (pur) return CombatAIIntent.Pursue;
        return CombatAIIntent.Hold;
    }
}
