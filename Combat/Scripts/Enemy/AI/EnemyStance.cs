using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>敵の対プレイヤー姿勢。中立＝こちらから手を出さない限り無害。敵対＝見つけ次第襲ってくる。</summary>
public enum EnemyStanceKind
{
    /// <summary>中立。プレイヤーを視認しても追跡・攻撃しない。攻撃されると敵対へ転じる。</summary>
    Neutral,
    /// <summary>敵対。視認したら追跡・攻撃する（従来の挙動）。</summary>
    Hostile,
}

/// <summary>
/// 敵1体ぶんの「中立／敵対」ステータスを保持する共通コンポーネント。
///
/// ・初期値は <see cref="EnemyStanceKind.Hostile"/>（＝既存の敵はこれまで通り襲ってくる）。
///   スライムキノコなど大人しい種はプレハブ側で Neutral に設定する。
/// ・被弾すると敵対化し、<see cref="aggroPropagationRadius"/> 内の
///   「同種（speciesId 一致）」または「同種族（familyId 一致）」へ敵対を伝播する。
///   例: スライムキノコを殴る → 近くのスライムキノコ＋幽霊スライムキノコ（どちらも familyId="mushroom"）が一斉に敵対。
/// ・元が中立だった個体は、プレイヤーを見失って <see cref="calmDownAfterUnseenSeconds"/> 経つと中立へ戻る。
///   最初から敵対の個体は戻らない（＝常時敵対のまま）。
///
/// 各 CombatAI は <see cref="EvaluateEngage"/> を通して「プレイヤーを敵として認識してよいか」を判定する。
/// このコンポーネントが付いていない敵は従来通り（＝常に敵対）動作する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-120)]
public class EnemyStance : MonoBehaviour
{
    static readonly List<EnemyStance> ActiveList = new();

    /// <summary>有効な全 EnemyStance。HUD やレーダー用に読み取り専用で公開。</summary>
    public static IReadOnlyList<EnemyStance> Active => ActiveList;

    [Header("ステータス")]
    [Tooltip("初期姿勢。Neutral なら攻撃されるまで襲ってこない。既存の敵は Hostile のままでよい。")]
    [SerializeField] EnemyStanceKind initialStance = EnemyStanceKind.Hostile;

    [Header("種族")]
    [Tooltip("同種の識別子。例: slime_mushroom / ghost_slime_mushroom。空なら同種判定に使わない。")]
    [SerializeField] string speciesId = "";
    [Tooltip("同種族（大分類）の識別子。例: mushroom。スライムキノコと幽霊キノコを仲間扱いにするのはここ。")]
    [SerializeField] string familyId = "";

    [Header("敵対の伝播")]
    [Tooltip("この XZ 半径内の仲間へ敵対を伝播する。同種・同種族どちらも同じ半径。0 で無効。")]
    [SerializeField, Min(0f)] float aggroPropagationRadius = 14f;
    [Tooltip("speciesId が一致する個体へ伝播する。")]
    [SerializeField] bool propagateToSameSpecies = true;
    [Tooltip("familyId が一致する個体へ伝播する（種が違っても同種族なら怒る）。")]
    [SerializeField] bool propagateToSameFamily = true;

    [Header("沈静化（中立へ戻る）")]
    [Tooltip("元が中立の個体だけ、プレイヤーを見失うと中立へ戻す。")]
    [SerializeField] bool calmDownToNeutral = true;
    [Tooltip("プレイヤーを見失ってからこの秒数で中立へ戻る。")]
    [SerializeField, Min(1f)] float calmDownAfterUnseenSeconds = 20f;

    [Header("敵対の記憶")]
    [Tooltip("敵対化した直後、視界に入っていなくてもこの秒数はプレイヤーへ向かう（伝播で怒った仲間が突っ込んでくるため）。")]
    [SerializeField, Min(0f)] float aggroMemorySeconds = 12f;

    [Header("参照（空なら自動取得）")]
    [SerializeField] Health health;
    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] string playerTag = "Player";

    EnemyStanceKind _kind;
    float _aggroSinceTime = float.NegativeInfinity;
    float _lastThreatContactTime = float.NegativeInfinity;
    Transform _aggroTarget;
    bool _aggroActivePrev;

    /// <summary>姿勢が変化したとき（中立⇄敵対）。</summary>
    public event Action<EnemyStance> StanceChanged;

    /// <summary>中立から敵対に転じた瞬間。</summary>
    public event Action<EnemyStance> BecameHostile;

    /// <summary>「プレイヤーを敵として認識した」立ち上がり。頭上の「!」演出などに使う。</summary>
    public event Action<EnemyStance> NoticedPlayer;

    public EnemyStanceKind CurrentStance => _kind;
    public bool IsHostile => _kind == EnemyStanceKind.Hostile;
    public bool IsNeutral => _kind == EnemyStanceKind.Neutral;
    public string SpeciesId => speciesId;
    public string FamilyId => familyId;

    /// <summary>敵対に転じた相手（通常はプレイヤー）。</summary>
    public Transform AggroTarget => _aggroTarget;

    /// <summary>敵対化直後の「突撃記憶」が生きているか。</summary>
    public bool HasFreshAggroMemory =>
        IsHostile && aggroMemorySeconds > 0f && Time.time - _aggroSinceTime <= aggroMemorySeconds;

    /// <summary>敵対中で、いま実際にプレイヤーを敵として認識しているか（視認 or 記憶中）。</summary>
    public bool IsAggroActive
    {
        get
        {
            if (!IsHostile)
                return false;
            if (Time.time < _keepAggroUntil)
                return true;
            if (vision != null && vision.PlayerVisibleNow)
                return true;
            return HasFreshAggroMemory;
        }
    }

    float _keepAggroUntil = float.NegativeInfinity;

    /// <summary>
    /// しばらく「見えている」扱いのままにする（2026-10-19）。番人がプレイヤーを掴んで持ち上げている間など、
    /// 視線が体に遮られて一瞬見失う → 叩きつけた後に「!」でもう一度気づく、という変な見え方を防ぐ。
    /// </summary>
    public void KeepAggroFor(float seconds) => _keepAggroUntil = Mathf.Max(_keepAggroUntil, Time.time + Mathf.Max(0f, seconds));

    void Awake()
    {
        _kind = initialStance;
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true) ?? GetComponentInChildren<Health>(true);
        if (vision == null)
            vision = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);

        if (initialStance == EnemyStanceKind.Hostile)
        {
            // 元から敵対の個体は「記憶」を持たせない（視認だけで判断させる）。
            _aggroSinceTime = float.NegativeInfinity;
        }
    }

    void OnEnable()
    {
        ActiveList.Add(this);
        if (health != null)
            health.DamageApplied += HandleDamaged;
    }

    void OnDisable()
    {
        ActiveList.Remove(this);
        if (health != null)
            health.DamageApplied -= HandleDamaged;
    }

    void Update()
    {
        if (health != null && health.IsDead)
            return;

        bool seesPlayer = vision != null && vision.PlayerVisibleNow;
        if (seesPlayer)
            _lastThreatContactTime = Time.time;

        TickCalmDown();
        TickNoticeEdge();
    }

    void TickCalmDown()
    {
        if (!calmDownToNeutral || initialStance != EnemyStanceKind.Neutral || !IsHostile)
            return;

        if (Time.time - _lastThreatContactTime < calmDownAfterUnseenSeconds)
            return;

        SetStance(EnemyStanceKind.Neutral);
        _aggroTarget = null;
        _aggroSinceTime = float.NegativeInfinity;
    }

    void TickNoticeEdge()
    {
        bool active = IsAggroActive;
        if (active && !_aggroActivePrev)
            NoticedPlayer?.Invoke(this);
        _aggroActivePrev = active;
    }

    void HandleDamaged(float damage, DamageHitContext context)
    {
        if (damage <= 0f)
            return;
        if (health != null && health.IsDead)
            return;

        Transform attacker = EnemyCombatThreatTargeting.ResolveThreatRoot(context.DamageSource);
        MakeHostile(attacker, propagate: true);
    }

    /// <summary>敵対化させる。<paramref name="propagate"/> が true なら周囲の同種・同種族へも伝播する。</summary>
    public void MakeHostile(Transform attacker, bool propagate = true)
    {
        if (!isActiveAndEnabled)
            return;
        if (health != null && health.IsDead)
            return;

        if (attacker == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag(playerTag);
            attacker = p != null ? p.transform : null;
        }

        bool wasNeutral = IsNeutral;
        _aggroTarget = attacker;
        _aggroSinceTime = Time.time;
        _lastThreatContactTime = Time.time;

        if (wasNeutral)
        {
            SetStance(EnemyStanceKind.Hostile);
            BecameHostile?.Invoke(this);
        }

        if (attacker != null)
            EnemyCombatThreatTargeting.AssignThreatTarget(gameObject, attacker);

        if (propagate)
            PropagateAggro(attacker);
    }

    /// <summary>強制的に中立へ戻す（デバッグ・スクリプトイベント用）。</summary>
    public void ForceNeutral()
    {
        _aggroTarget = null;
        _aggroSinceTime = float.NegativeInfinity;
        SetStance(EnemyStanceKind.Neutral);
    }

    void SetStance(EnemyStanceKind next)
    {
        if (_kind == next)
            return;
        _kind = next;
        StanceChanged?.Invoke(this);
    }

    /// <summary>
    /// 半径内の「同種」または「同種族」を敵対化する。
    /// 伝播先は再伝播しないので、連鎖して全マップに広がることはない。
    /// </summary>
    void PropagateAggro(Transform attacker)
    {
        if (aggroPropagationRadius <= 0.01f)
            return;
        if (!propagateToSameSpecies && !propagateToSameFamily)
            return;

        int woke = 0;
        float radiusSqr = aggroPropagationRadius * aggroPropagationRadius;
        Vector3 origin = transform.position;

        for (int i = 0; i < ActiveList.Count; i++)
        {
            EnemyStance other = ActiveList[i];
            if (other == null || other == this || !other.isActiveAndEnabled)
                continue;
            if (other.health != null && other.health.IsDead)
                continue;
            if (!IsKin(other))
                continue;

            Vector3 d = other.transform.position - origin;
            d.y = 0f;
            if (d.sqrMagnitude > radiusSqr)
                continue;

            other.MakeHostile(attacker, propagate: false);
            woke++;
        }

        // 「同じ部屋なのに1体だけリンチできる」を切り分けるための一時ログ。
        // 伝播が発火しているのか、届いていないのかがこれで分かる。調整が済んだら消してよい。
        Debug.Log($"[敵対伝播] {name} が起こした仲間 = {woke} 体（半径 {aggroPropagationRadius:0.#}m / species={speciesId}）", this);
    }

    /// <summary>同種（speciesId 一致）または同種族（familyId 一致）か。</summary>
    public bool IsKin(EnemyStance other)
    {
        if (other == null)
            return false;

        if (propagateToSameSpecies
            && !string.IsNullOrEmpty(speciesId)
            && string.Equals(other.speciesId, speciesId, StringComparison.Ordinal))
            return true;

        if (propagateToSameFamily
            && !string.IsNullOrEmpty(familyId)
            && string.Equals(other.familyId, familyId, StringComparison.Ordinal))
            return true;

        return false;
    }

    /// <summary>階層から EnemyStance を解決する（自分→親→子の順）。</summary>
    public static EnemyStance ResolveIn(Component owner)
    {
        if (owner == null)
            return null;
        return owner.GetComponentOrNull<EnemyStance>()
            ?? owner.GetComponentInParent<EnemyStance>(true)
            ?? owner.GetComponentInChildren<EnemyStance>(true);
    }

    /// <summary>
    /// 各 CombatAI の「プレイヤーを敵として認識したか」判定の共通入口。
    /// stance が null（未設定の敵）なら従来通り視認だけで判定する。
    /// </summary>
    public static bool EvaluateEngage(EnemyStance stance, EnemyVisionSensor vision)
    {
        bool visible = vision != null && vision.PlayerVisibleNow;
        if (stance == null)
            return visible;
        if (!stance.IsHostile)
            return false;
        return visible || stance.HasFreshAggroMemory;
    }

    /// <summary>視界センサーを持たない AI 用。距離などで検知した結果を渡して姿勢だけゲートする。</summary>
    public static bool EvaluateEngage(EnemyStance stance, bool detectedByOtherMeans)
    {
        if (stance == null)
            return detectedByOtherMeans;
        if (!stance.IsHostile)
            return false;
        return detectedByOtherMeans || stance.HasFreshAggroMemory;
    }
}
