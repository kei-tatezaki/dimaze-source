using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の行動モード: フリー（巡回・待機）→警戒（発見直後、本格的な追従・戦闘AIの前）→接敵（NavMesh 追跡・戦闘）。
/// プレイヤーが視界／近接に入るとまず警戒。一定秒経過後に接敵。視界喪失でフリーへ戻したあとは再接敵クールダウンを挟む。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-108)]
public class EnemyEngagementBrain : MonoBehaviour
{
    static readonly List<EnemyEngagementBrain> Active = new();
    public enum Mode
    {
        Free,
        /// <summary>発見直後。追従・Nav 接敵は行わず、連続で詰められないようにする。</summary>
        Alert,
        Engagement,
    }

    [Header("検知")]
    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] EnemyHearingSensor hearing;
    [Tooltip("中立/敵対ステータス。未設定なら常に敵対（従来挙動）。中立のあいだは検知しても Free のまま。")]
    [SerializeField] EnemyStance stance;
    [Tooltip("0 より大きいとき、この XZ 距離内かつ壁で遮られていなければ視界なしでも検知する。0 なら視界のみ。")]
    [SerializeField, Min(0f)] float proximityDetectRadius;
    [SerializeField] string playerTag = "Player";

    [Header("警戒→接敵")]
    [Tooltip("検知後、この秒数（Unscaled）経過してから Engagement（本追従）へ。ランダム範囲の最小〜最大。")]
    [SerializeField, Min(0f)] float alertBeforeEngageMinSeconds = 0.85f;
    [SerializeField, Min(0f)] float alertBeforeEngageMaxSeconds = 2.15f;

    [Header("解除・クールダウン")]
    [Tooltip("接敵中に視界・近接から外れた状態がこの秒（Unscaled）続くとフリーへ戻す。")]
    [SerializeField, Min(0.5f)] float disengageAfterUnseenSeconds = 3f;
    [Tooltip("接敵中に使う視界距離（m）。通常視界より長くする。")]
    [SerializeField, Min(0.1f)] float engagedViewDistanceMeters = 22f;
    [Tooltip("警戒中にプレイヤーを見失ったとみなしてから、この秒でフリーへ戻す（接敵より短め推奨）。")]
    [SerializeField, Min(0.2f)] float alertDisengageAfterUnseenSeconds = 2.2f;
    [Tooltip("フリーに戻ったあと、この秒は再検知しても警戒に入れない（すぐ詰め直されないように）。")]
    [SerializeField, Min(0f)] float reAlertCooldownAfterLeaveSeconds = 3.4f;

    [Header("被弾")]
    [Tooltip("ダメージを受けたらプレイヤーを検知した扱いにする。")]
    [SerializeField] bool noticePlayerWhenDamaged = true;
    [Tooltip("被弾時は Alert を飛ばして即 Engagement（追跡・攻撃）へ。")]
    [SerializeField] bool engageImmediatelyWhenDamaged = true;
    [Tooltip("被弾でヘイトした対象を追い続ける最大 XZ 距離。0 なら解除判定に使わない。")]
    [SerializeField, Min(0f)] float threatChaseRadius = 24f;

    [Header("仲間の被弾で敵対")]
    [Tooltip("仲間がこの XZ 距離内で攻撃されたら、同じ攻撃者に敵対する。0 で無効。")]
    [SerializeField, Min(0f)] float allyAlertRadius = 12f;

    Mode _mode = Mode.Free;
    Mode _previousMode = Mode.Free;
    float _baseViewDistanceMeters = 12f;
    float _unnoticedSinceUnscaled = float.NaN;
    float _alertEngageAtUnscaled;
    float _reAlertAllowedAfterUnscaled;
    Transform _combatThreatTarget;
    Health _health;
    Health _threatHealth;

    public Mode CurrentMode => _mode;
    public bool IsEngagement => _mode == Mode.Engagement;
    public bool IsAlert => _mode == Mode.Alert;
    public bool IsFree => _mode == Mode.Free;


    void Awake()
    {
        if (vision == null)
            vision = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);

        if (hearing == null)
            hearing = this.GetComponentOrNull<EnemyHearingSensor>() ?? GetComponentInChildren<EnemyHearingSensor>(true);
        if (hearing == null)
            hearing = gameObject.AddComponent<EnemyHearingSensor>();

        if (stance == null)
            stance = EnemyStance.ResolveIn(this);

        if (vision != null)
            _baseViewDistanceMeters = vision.ViewDistanceMeters;

        _health = this.GetComponentOrNull<Health>()
            ?? GetComponentInParent<Health>()
            ?? GetComponentInChildren<Health>(true);
    }

    void OnEnable()
    {
        Active.Add(this);
        if (_health != null)
            _health.DamageApplied += HandleDamaged;
    }

    void OnDisable()
    {
        Active.Remove(this);
        if (_health != null)
            _health.DamageApplied -= HandleDamaged;
    }

    void HandleDamaged(float damage, DamageHitContext context)
    {
        if (!noticePlayerWhenDamaged || damage <= 0f)
            return;

        Transform attacker = EnemyCombatThreatTargeting.ResolveThreatRoot(context.DamageSource);
        NotifyDamagedByAttacker(attacker);
        AlertNearbyAllies(attacker);
    }

    /// <summary>
    /// 自分が被弾したとき、周囲の味方に同じ攻撃者を通知して敵対させる。
    /// 通知を受けた側は再通知しないため、被弾者の「周囲」だけが反応し連鎖暴走しない。
    /// </summary>
    void AlertNearbyAllies(Transform attacker)
    {
        if (allyAlertRadius <= 0.01f)
            return;

        float radiusSqr = allyAlertRadius * allyAlertRadius;
        Vector3 origin = transform.position;

        for (int i = 0; i < Active.Count; i++)
        {
            EnemyEngagementBrain ally = Active[i];
            if (ally == null || ally == this || !ally.isActiveAndEnabled)
                continue;

            if (ally._mode == Mode.Engagement)
                continue;

            // 中立の相手は、同種・同種族のときだけ巻き込む（EnemyStance 側の伝播ルールに委ねる）。
            if (ally.stance != null && !ally.stance.IsHostile)
                continue;

            Vector3 d = ally.transform.position - origin;
            d.y = 0f;
            if (d.sqrMagnitude > radiusSqr)
                continue;

            ally.NotifyDamagedByAttacker(attacker);
        }
    }

    /// <summary>被弾時。攻撃者が分かればそちらを、なければプレイヤーをヘイトする。</summary>
    public void NotifyDamagedByAttacker(Transform attacker)
    {
        if (!isActiveAndEnabled)
            return;

        _reAlertAllowedAfterUnscaled = 0f;
        _unnoticedSinceUnscaled = float.NaN;

        if (attacker != null)
            AssignCombatThreatTarget(attacker);
        else
            TryAssignPlayerTarget();

        if (engageImmediatelyWhenDamaged)
        {
            _mode = Mode.Engagement;
            ApplyVisionForMode(_mode);
            _previousMode = _mode;
            return;
        }

        if (_mode != Mode.Free)
            return;

        _mode = Mode.Alert;
        float now = Time.unscaledTime;
        float lo = Mathf.Min(alertBeforeEngageMinSeconds, alertBeforeEngageMaxSeconds);
        float hi = Mathf.Max(alertBeforeEngageMinSeconds, alertBeforeEngageMaxSeconds);
        _alertEngageAtUnscaled = now + Random.Range(lo, hi);
    }

    /// <summary>プレイヤー攻撃などでダメージを受けたとき。視界外でも接敵へ移行する。</summary>
    public void NotifyDamagedByPlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag(playerTag);
        NotifyDamagedByAttacker(player != null ? player.transform : null);
    }

    void AssignCombatThreatTarget(Transform threat)
    {
        if (threat == null)
            return;

        _combatThreatTarget = threat;
        BindThreatHealth(threat);
        EnemyCombatThreatTargeting.AssignThreatTarget(gameObject, threat);
    }

    void BindThreatHealth(Transform threat)
    {
        if (_threatHealth != null)
            _threatHealth.OnDeath.RemoveListener(HandleThreatDied);

        _threatHealth = threat.GetComponentOrNull<Health>() ?? threat.GetComponentInParent<Health>(true);
        if (_threatHealth != null)
            _threatHealth.OnDeath.AddListener(HandleThreatDied);
    }

    void HandleThreatDied()
    {
        ClearCombatThreatTarget();
    }

    void ClearCombatThreatTarget()
    {
        if (_threatHealth != null)
        {
            _threatHealth.OnDeath.RemoveListener(HandleThreatDied);
            _threatHealth = null;
        }

        _combatThreatTarget = null;
    }

    void OnDestroy()
    {
        ClearCombatThreatTarget();
    }

    void TryAssignPlayerTarget()
    {
        GameObject player = GameObject.FindGameObjectWithTag(playerTag);
        if (player == null)
            return;

        AssignCombatThreatTarget(player.transform);
    }

    void TryAssignThreatFromHeardSound(Transform heardSource)
    {
        if (heardSource != null)
        {
            Transform threat = EnemyCombatThreatTargeting.ResolveThreatRoot(heardSource) ?? heardSource;
            AssignCombatThreatTarget(threat);
            return;
        }

        TryAssignPlayerTarget();
    }

    void Update()
    {
        if (_mode != _previousMode)
        {
            ApplyVisionForMode(_mode);
            _previousMode = _mode;
        }

        bool seenVision = vision != null && vision.PlayerVisibleNow;
        bool proximity = IsPlayerWithinProximityDetectRadius();
        Transform heardSource = null;
        bool heardSound = hearing != null && hearing.HeardRecentCombatSound(out _, out heardSource);
        bool threatActive = IsCombatThreatNoticeable();
        bool noticed = seenVision || proximity || heardSound || threatActive;
        bool stayEngaged = seenVision || proximity || (heardSound && heardSource != null) || threatActive;
        float now = Time.unscaledTime;

        // 中立のあいだは何を検知しても敵対しない。中立へ戻された場合は即 Free へ落とす。
        if (stance != null && !stance.IsHostile)
        {
            if (_mode != Mode.Free)
            {
                _mode = Mode.Free;
                _unnoticedSinceUnscaled = float.NaN;
                ClearCombatThreatTarget();
            }

            return;
        }

        if (heardSound && _mode == Mode.Free)
            TryAssignThreatFromHeardSound(heardSource);

        if (_mode == Mode.Free)
        {
            if (!noticed)
            {
                _unnoticedSinceUnscaled = float.NaN;
                return;
            }

            if (now < _reAlertAllowedAfterUnscaled)
                return;

            _mode = Mode.Alert;
            _unnoticedSinceUnscaled = float.NaN;
            float lo = Mathf.Min(alertBeforeEngageMinSeconds, alertBeforeEngageMaxSeconds);
            float hi = Mathf.Max(alertBeforeEngageMinSeconds, alertBeforeEngageMaxSeconds);
            _alertEngageAtUnscaled = now + Random.Range(lo, hi);
            return;
        }

        if (_mode == Mode.Alert)
        {
            if (!noticed)
            {
                if (float.IsNaN(_unnoticedSinceUnscaled))
                    _unnoticedSinceUnscaled = now;
                if (now - _unnoticedSinceUnscaled >= alertDisengageAfterUnseenSeconds)
                {
                    _mode = Mode.Free;
                    _unnoticedSinceUnscaled = float.NaN;
                    _reAlertAllowedAfterUnscaled = now + Mathf.Max(0f, reAlertCooldownAfterLeaveSeconds);
                }

                return;
            }

            _unnoticedSinceUnscaled = float.NaN;
            if (now >= _alertEngageAtUnscaled)
                _mode = Mode.Engagement;
            return;
        }

        // Engagement — 見えている間は追跡継続。見失ってから N 秒で解除。
        if (!stayEngaged)
        {
            if (float.IsNaN(_unnoticedSinceUnscaled))
                _unnoticedSinceUnscaled = now;
            if (now - _unnoticedSinceUnscaled >= disengageAfterUnseenSeconds)
            {
                _mode = Mode.Free;
                _unnoticedSinceUnscaled = float.NaN;
                _reAlertAllowedAfterUnscaled = now + Mathf.Max(0f, reAlertCooldownAfterLeaveSeconds);
                ClearCombatThreatTarget();
            }
        }
        else
            _unnoticedSinceUnscaled = float.NaN;
    }

    void ApplyVisionForMode(Mode mode)
    {
        if (vision == null)
            return;

        if (mode == Mode.Engagement)
            vision.SetViewDistanceMeters(Mathf.Max(_baseViewDistanceMeters, engagedViewDistanceMeters));
        else
            vision.SetViewDistanceMeters(_baseViewDistanceMeters);
    }

    float ResolveProximityDetectRadiusMeters()
    {
        return proximityDetectRadius > 0.01f ? proximityDetectRadius : 0f;
    }

    bool IsPlayerWithinProximityDetectRadius()
    {
        float radius = ResolveProximityDetectRadiusMeters();
        if (radius <= 0.01f)
            return false;

        GameObject p = GameObject.FindGameObjectWithTag(playerTag);
        if (p == null)
            return false;

        Vector3 d = p.transform.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > radius * radius)
            return false;

        if (vision == null)
            return true;

        Vector3 eye = vision.EyeWorldPosition;
        Vector3 targetPoint = p.transform.position + Vector3.up * 0.35f;
        return CombatLineOfSightUtility.HasClearLineOfSight(eye, targetPoint, transform, p.transform, vision.OcclusionMask, seeThroughMagicWalls: true);
    }

    bool IsCombatThreatNoticeable()
    {
        if (_combatThreatTarget == null)
            return false;

        if (_combatThreatTarget.gameObject == null)
        {
            ClearCombatThreatTarget();
            return false;
        }

        if (_threatHealth != null && _threatHealth.IsDead)
        {
            ClearCombatThreatTarget();
            return false;
        }

        if (threatChaseRadius <= 0.01f)
            return true;

        Vector3 d = _combatThreatTarget.position - transform.position;
        d.y = 0f;
        return d.sqrMagnitude <= threatChaseRadius * threatChaseRadius;
    }

    /// <summary>
    /// プレイヤー周辺の警戒／接敵敵から 0〜1 の脅威スコアを返す（BGM・気配SE用）。
    /// </summary>
    public static float EvaluateProximityThreat01(
        Vector3 origin,
        float radius,
        float alertWeight = 0.45f,
        float engageWeight = 1f,
        float freeWeight = 0.18f)
    {
        if (radius <= 0.01f || Active.Count == 0)
            return 0f;

        float radiusSqr = radius * radius;
        float score = 0f;
        for (int i = 0; i < Active.Count; i++)
        {
            EnemyEngagementBrain brain = Active[i];
            if (brain == null || !brain.isActiveAndEnabled)
                continue;

            Vector3 d = brain.transform.position - origin;
            d.y = 0f;
            float sqr = d.sqrMagnitude;
            if (sqr > radiusSqr)
                continue;

            float falloff = 1f - Mathf.Sqrt(sqr) / radius;
            if (brain._mode == Mode.Engagement)
                score += engageWeight * falloff;
            else if (brain._mode == Mode.Alert)
                score += alertWeight * falloff;
            else
                score += freeWeight * falloff;
        }

        return Mathf.Clamp01(score);
    }

    /// <summary>気配SE用。近くの敵位置を1つ返す（フリー含む）。</summary>
    public static bool TryGetRandomThreatPosition(Vector3 origin, float radius, out Vector3 worldPosition)
    {
        worldPosition = origin;
        if (radius <= 0.01f || Active.Count == 0)
            return false;

        float radiusSqr = radius * radius;
        int pick = -1;
        int seen = 0;
        for (int i = 0; i < Active.Count; i++)
        {
            EnemyEngagementBrain brain = Active[i];
            if (brain == null || !brain.isActiveAndEnabled)
                continue;

            Vector3 d = brain.transform.position - origin;
            d.y = 0f;
            if (d.sqrMagnitude > radiusSqr)
                continue;

            seen++;
            if (Random.Range(0, seen) == 0)
                pick = i;
        }

        if (pick < 0)
            return false;

        worldPosition = Active[pick].transform.position + Vector3.up * 1.2f;
        return true;
    }
}
