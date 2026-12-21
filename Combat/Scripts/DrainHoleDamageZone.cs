using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// ドレインホールの渦に、<b>攻撃判定</b>と<b>引き寄せ</b>を持たせる。
///
/// <b>ダメージは1キャストにつき1体1回。</b>
/// 渦が出ている時間は 0.5 秒しかないので、連続ヒットにすると
/// 「何発入ったか」がフレームレートと立ち位置のわずかな差で変わる。
/// 1回に固定すれば、出した本数がそのまま与ダメージになる。
///
/// <b>判定 Box はスキル本体のものをそのまま借りる。</b>
/// 自前でコライダーを持たない ―― 持つと「絵の箱」「回避判定の箱」「ダメージの箱」の
/// 3つがそれぞれズレて、どれが本当の当たり判定なのか誰も言えなくなる。
/// <see cref="PlayerDrainHoleSkill.CurrentBoxCenter"/> /
/// <see cref="PlayerDrainHoleSkill.CurrentBoxSize"/> /
/// <see cref="PlayerDrainHoleSkill.CastRotation"/> を毎フレーム読むだけにしてある。
///
/// <b>引き寄せの範囲はダメージより広い。</b>
/// 口に入った物だけが動くと、渦ではなく「当たり判定のある箱」に見える。
/// 縁の外にいる敵がわずかに引かれて初めて、空間そのものが引っ張られていると読める。
/// 逆にダメージ範囲まで広げると、見えている渦の外で削れることになるので、そちらは広げない。
///
/// 与ダメージは <c>IUnitCombatStats.Attack × <see cref="attackPowerMultiplier"/></c>。
/// <see cref="MeleeDamageHitbox"/> の Player→Enemy と同じ式なので、
/// 武器やレベルで攻撃力が動けばこちらも一緒に動く。
/// ただし<b>コンボのばらつき（<see cref="PlayerCombatDamageVariance"/>）は通さない</b>。
/// あれは「何段目か」で振れ幅を変えるもので、渦にはコンボ段が無い。
/// 通すと直前に振った近接の段数がそのまま乗って、同じ渦なのに毎回別の数字が出る。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerDrainHoleSkill))]
// スキル本体(60)が LateUpdate で箱を動かした後、
// 吸収の判定(100)より前。箱の位置は必ず今フレームのものになる。
[DefaultExecutionOrder(90)]
public sealed class DrainHoleDamageZone : MonoBehaviour
{
    [Header("ダメージ")]
    [Tooltip("OFF: 渦は当たり判定を持たない（回避・回収の機能だけになる）。")]
    [SerializeField] bool enableDamage = true;

    [Tooltip("プレイヤーの攻撃力に対する倍率。1キャストにつき1体1回入る。")]
    [SerializeField, Min(0f)] float attackPowerMultiplier = 1.8f;

    [Tooltip("IUnitCombatStats が見つからないときに使う攻撃力（倍率をかける前の値）。")]
    [SerializeField, Min(0f)] float fallbackAttackPower = 10f;

    [Tooltip("スキルの判定 Box に対する、ダメージ範囲の比率。\n\n"
        + "1 で回避判定とまったく同じ大きさ。ここは広げないこと ――"
        + "見えている渦の外で敵が削れるのが、一番たちの悪いズレになる。")]
    [SerializeField, Range(0.3f, 1f)] float damageBoxScale = 1f;

    [Header("引き寄せ")]
    [Tooltip("ON: 範囲内の敵を渦の中心へ引き込む。")]
    [SerializeField] bool pullEnabled = true;

    [Tooltip("引き寄せる速さ（m/秒）。\n\n"
        + "敵の移動速度を超えると、向かってくる敵を追い越して"
        + "『後ろへすっ飛ぶ』ように見える。歩行速度と同じくらいから始めるのが安全。")]
    [SerializeField, Min(0f)] float pullSpeed = 4.5f;

    [Tooltip("引き寄せ範囲。判定 Box に対する倍率。\n\n"
        + "1 より大きくすること。口に入った物だけが動くと、渦ではなく"
        + "『当たり判定のある箱』に見える。縁の外がわずかに引かれて初めて"
        + "空間が引っ張られていると読める。")]
    [SerializeField, Range(1f, 3f)] float pullRangeScale = 1.6f;

    [Tooltip("渦の中心からこの距離までしか寄せない（m）。\n\n"
        + "0 にすると敵が中心の1点へ全部集まって、体が重なった団子になる。")]
    [SerializeField, Min(0f)] float pullStopDistance = 0.6f;

    [Tooltip("最大 HP がこの値以下の相手だけ引き寄せる（0 で制限なし）。\n\n"
        + "重い相手まで引けると、渦が『間合いを詰める道具』になって"
        + "受けるための技という前提が崩れる。雑魚だけ動かすための線引き。")]
    [SerializeField, Min(0f)] float pullMaxHp = 200f;

    [Tooltip("ON: ボス（BossScreenHealthBar を持つ相手）は引き寄せない。\n\n"
        + "HP のしきい値とは別に用意してある。ボスの HP をいじるたびに"
        + "引けたり引けなくなったりするのは、調整として危なすぎる。")]
    [SerializeField] bool excludeBossesFromPull = true;

    [Header("対象")]
    [Tooltip("拾うレイヤー。敵のヒット用コライダーが乗っているレイヤーを含めること。")]
    [SerializeField] LayerMask targetMask = ~0;

    [Tooltip("このタグを持つ相手だけ対象にする。コライダー自身に無ければ親を辿る"
        + "（子に Hurt 用コライダーだけ置く構成のため）。")]
    [SerializeField] string targetTag = "Enemy";

    [Header("詠唱中の敵から直接吸う")]
    [Tooltip("ON: <b>詠唱中の敵の体に渦を当てると、その技を奪って詠唱を潰す。</b>\n\n"
        + "通常の吸収は「飛んできた攻撃判定を飲む」ので、"
        + " 自分にバフを掛けるだけの技（Banja のバーサーク等）は"
        + " 飲む対象そのものが存在せず、永久に奪えない。\n\n"
        + "<b>窓は詠唱の長さそのもの。</b>"
        + " EnemySkillRewardOnDeath.ActiveAttackId は BeginAttack〜EndAttack の間しか立たないので、"
        + " 詠唱が通り切ったあとは自動的に奪えなくなる ―― 発動済みのバフは剥がせない。"
        + " バフ除去（ディスペル）の汎用機構を作らずに"
        + "『発動前に潰す』だけを成立させているのがここ。\n\n"
        + "魔力判定は飛び道具・近接と同じものを通す。"
        + " 奪えない技には吸引シャードの予兆も出ないので、"
        + " どの詠唱を狙えばいいかは見れば分かる。")]
    [SerializeField] bool absorbFromCastingEnemies = true;

    [Header("デバッグ")]
    [Tooltip("ヒットと引き寄せを Console に出す。")]
    [SerializeField] bool enableDebugLog;

    [Tooltip("ダメージ範囲（赤）と引き寄せ範囲（青）を Scene ビューに描く。")]
    [SerializeField] bool drawGizmos = true;

    PlayerDrainHoleSkill skill;
    IUnitCombatStats cachedStats;
    bool wasActive;

    static readonly Collider[] OverlapBuffer = new Collider[32];

    /// <summary>このキャストで既に殴った相手。キーは BodyPart / Health の InstanceID。</summary>
    readonly HashSet<int> damagedThisCast = new();

    /// <summary>今フレーム既に引いた相手。1体が複数のコライダーを持つので畳むために要る。</summary>
    readonly HashSet<int> pulledThisFrame = new();

    /// <summary>このキャストで既に詠唱を吸った相手。1回の渦で同じ敵から二度奪わせない。</summary>
    readonly HashSet<int> absorbedCastThisCast = new();

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();

        ResolveStats();
    }

    void OnDisable()
    {
        damagedThisCast.Clear();
        pulledThisFrame.Clear();
        absorbedCastThisCast.Clear();
        wasActive = false;
    }

    void LateUpdate()
    {
        bool active = skill != null && skill.IsNetActive;

        // キャストが切り替わった瞬間に履歴を捨てる。
        // 持ち越すと、2回目の渦が同じ敵に当たらない。
        if (active && !wasActive)
        {
            damagedThisCast.Clear();
            absorbedCastThisCast.Clear();
        }

        wasActive = active;

        if (!active)
            return;

        // ダメージより先に見る。詠唱を潰すのが目的なので、
        // 渦のダメージで敵が怯んで詠唱が消えたあとに奪おうとしても手遅れになる。
        if (absorbFromCastingEnemies)
            TryAbsorbFromCastingEnemy();

        if (enableDamage)
            ApplyDamageInBox();

        if (pullEnabled)
            ApplyPull();
    }

    // ─────────────────────────────────────────────
    // 詠唱中の敵から直接吸う
    // ─────────────────────────────────────────────

    /// <summary>
    /// 渦の中に<b>詠唱中の敵の体</b>があれば、その技を奪って詠唱を潰す。
    ///
    /// <para>
    /// 通常の吸収経路（<see cref="PlayerAbsorbResolver"/>）は
    /// 敵の攻撃コライダーか飛び道具を探すので、自分にバフを掛けるだけの技には効かない。
    /// 飲む対象が世界に存在しないからで、これは判定の漏れではなく構造上の穴。
    /// 「敵の体そのものを飲みに行く」経路をここに1本足して塞ぐ。
    /// </para>
    ///
    /// <para>
    /// 成立したら <see cref="PlayerAbsorbState.NotifyAbsorbSuccess"/> を鳴らすだけで、
    /// あとは既存の連鎖に乗る ―― スキル奪取、演出、
    /// そして <see cref="EnemyAbsorbCancelDispatcher"/> 経由の詠唱中断まで全部。
    /// ここに奪取のロジックを書かないのは、書けば経路ごとに条件がずれていくため。
    /// </para>
    /// </summary>
    void TryAbsorbFromCastingEnemy()
    {
        // 渦が開いている間だけ。閉じたあとに吸えると、
        // 撃ち終わった渦の残骸で奪えることになる。
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
            return;
        if (PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return;

        Vector3 half = skill.CurrentBoxSize * 0.5f;
        if (half.x <= 1e-4f || half.y <= 1e-4f || half.z <= 1e-4f)
            return;

        int count = OverlapVortex(half);
        for (int i = 0; i < count; i++)
        {
            if (!IsValidTarget(OverlapBuffer[i], out Health health))
                continue;

            // .root は部屋の親になり得る。そうなると FindOn が別の敵の奪取表を拾い、
            // 中断も部屋じゅうの敵へ配られる。吸った1体の本体に絞る。
            Transform root = EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(health.transform);
            if (absorbedCastThisCast.Contains(health.GetInstanceID()))
                continue;

            EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(root);
            if (reward == null)
                continue;

            // 風の突進の魔法陣が出ている敵は、魔法陣の側（EnemyTelegraphedSpinCharge）が吸わせる。
            // ここでも吸うと 1 回の溜めで 2 回吸えてしまう（覚える＋魔力が二重に入る）（2026-10-16）。
            EnemyTelegraphedSpinCharge windSpin = root.GetComponentInChildren<EnemyTelegraphedSpinCharge>();
            if (windSpin != null && windSpin.IsWindRush && windSpin.IsBusy)
                continue;

            // ここが「詠唱中だけ」の実体。ActiveAttackId は BeginAttack〜EndAttack の間しか立たない。
            string attackId = reward.ActiveAttackId;
            if (string.IsNullOrEmpty(attackId))
                continue;

            // 魔力判定は飛び道具・近接と同じものを通す。経路ごとに条件を変えない。
            if (!EnemySkillRewardOnDeath.AttackCarriesAbsorbableMagic(
                    root, attackId, out PlayerSkillDefinition skillDef, out _))
            {
                continue;
            }

            absorbedCastThisCast.Add(health.GetInstanceID());

            // threatSource は null。飲んだのは飛び道具でも振りでもなく詠唱そのものなので、
            // 「その1発だけ消す」の対象が存在しない。中断は詠唱側が受け持つ。
            PlayerAbsorbState.NotifyAbsorbSuccess(root, attackId, null, AbsorbKind.Body);

            if (enableDebugLog)
            {
                Debug.Log(
                    $"[{nameof(DrainHoleDamageZone)}] {root.name} の詠唱を吸った: "
                    + $"attackId='{attackId}' skill={skillDef?.displayName}", this);
            }

            // 1回の渦で奪えるのは1つ。まとめて全部奪えると、
            // 複数体が同時に詠唱している場面が「渦を置くだけ」で片付く。
            return;
        }
    }

    // ─────────────────────────────────────────────
    // ダメージ
    // ─────────────────────────────────────────────

    void ApplyDamageInBox()
    {
        Vector3 half = skill.CurrentBoxSize * (0.5f * Mathf.Clamp(damageBoxScale, 0.3f, 1f));
        if (half.x <= 1e-4f || half.y <= 1e-4f || half.z <= 1e-4f)
            return;

        float damage = ResolveDamage();
        if (damage <= 0f)
            return;

        int count = OverlapVortex(half);
        for (int i = 0; i < count; i++)
            TryDamage(OverlapBuffer[i], damage);
    }

    void TryDamage(Collider other, float damage)
    {
        if (!IsValidTarget(other, out Health health))
            return;

        // 殴っても通らない体。ここに入れると硬直だけ増えて手応えが嘘になる。
        if (EnemySolidBody.IsBlockingCollider(other))
            return;

        // 部位を優先する。部位ごとの倍率とヒット演出はそちらに乗っている。
        BodyPart bodyPart = other.GetComponentOrNull<BodyPart>() ?? other.GetComponentInParent<BodyPart>();
        if (bodyPart == null && !EnemyHurtVolume.IsWeaponDamageTarget(other))
            return;

        // 1キャスト1回。部位があっても Health 単位で数える ――
        // 部位ごとに数えると、腕と胴に同時に触れた敵だけ2回入って
        // 「大きい敵ほど余計に削れる」になる。
        if (!damagedThisCast.Add(health.GetInstanceID()))
            return;

        DamageHitContext context = DamageHitContext
            .AtPoint(DamageHitContext.ResolveHitPoint(other, transform), -1, transform)
            .WithPenetration(ResolvePenetration());

        if (bodyPart != null)
            bodyPart.OnHit(damage, in context);
        else
            CombatHit.Apply(health, damage, in context, HitFeedback.DamageOnly);

        if (enableDebugLog)
        {
            Debug.Log(
                $"[{nameof(DrainHoleDamageZone)}] {health.name} に {damage:F1}"
                + $"（攻撃力 ×{attackPowerMultiplier:F2}）", this);
        }
    }

    // ─────────────────────────────────────────────
    // 引き寄せ
    // ─────────────────────────────────────────────

    void ApplyPull()
    {
        Vector3 half = skill.CurrentBoxSize * (0.5f * Mathf.Max(1f, pullRangeScale));

        // 敵はスケール時間で動いているので、こちらもスケール時間で引く。
        // 実時間で引くと、回収成功後の世界スロー中だけ敵が高速で吸い寄せられる。
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        int count = OverlapVortex(half);

        for (int i = 0; i < count; i++)
        {
            if (!IsValidTarget(OverlapBuffer[i], out Health health))
                continue;

            // 1体が複数のコライダーを持つ。畳まないと本数ぶん速く引かれる。
            if (!pulledThisFrame.Add(health.GetInstanceID()))
                continue;

            if (!IsPullable(health))
                continue;

            PullToward(health.transform, dt);
        }

        pulledThisFrame.Clear();
    }

    /// <summary>
    /// 引いてよい相手か。
    ///
    /// 重い相手まで引けると、渦が「間合いを詰める道具」になって
    /// 受けるための技だという前提が崩れる。
    /// </summary>
    bool IsPullable(Health health)
    {
        if (excludeBossesFromPull && health.GetComponent<BossScreenHealthBar>() != null)
            return false;

        if (pullMaxHp <= 0f)
            return true;

        IUnitCombatStats stats = health as IUnitCombatStats
            ?? health.GetComponentInParent<IUnitCombatStats>(true);

        return stats == null || stats.MaxHp <= pullMaxHp;
    }

    /// <summary>
    /// 渦の中心へ寄せる。
    ///
    /// <b>上下には引かない（y を捨てる）。</b>
    /// 浮かせると NavMesh から外れて、落ちてくるまで敵が操作不能の置物になる。
    /// 渦が斜め上を向いていても、動くのは床の上だけにしておく。
    /// </summary>
    void PullToward(Transform target, float dt)
    {
        Vector3 to = skill.CurrentBoxCenter - target.position;
        to.y = 0f;

        float distance = to.magnitude;
        float allowed = distance - Mathf.Max(0f, pullStopDistance);
        if (distance < 1e-4f || allowed <= 0f)
            return;

        Vector3 delta = to / distance * Mathf.Min(pullSpeed * dt, allowed);

        // NavMeshAgent.Move が「外力で動かす」正式な口。
        // transform を直接書くと agent の内部位置とズレて、
        // 次のフレームに元の場所へ戻される（引いているのに動かない、の正体）。
        NavMeshAgent agent = target.GetComponentOrNull<NavMeshAgent>()
            ?? target.GetComponentInChildren<NavMeshAgent>(true);
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.Move(delta);
            return;
        }

        CharacterController controller = target.GetComponent<CharacterController>();
        if (controller != null && controller.enabled)
        {
            controller.Move(delta);
            return;
        }

        target.position += delta;
    }

    // ─────────────────────────────────────────────
    // 共通
    // ─────────────────────────────────────────────

    /// <summary>敵のヒット用コライダーは Trigger のことが多いので Collide で拾う。</summary>
    int OverlapVortex(Vector3 halfExtents) =>
        Physics.OverlapBoxNonAlloc(
            skill.CurrentBoxCenter,
            halfExtents,
            OverlapBuffer,
            skill.CastRotation,
            targetMask,
            QueryTriggerInteraction.Collide);

    bool IsValidTarget(Collider other, out Health health)
    {
        health = null;

        if (other == null || !other.enabled)
            return false;

        // 自分（プレイヤー階層）。渦は手元から出るので、ここを抜くと自分を巻き込む。
        if (other.transform == transform || other.transform.IsChildOf(transform))
            return false;

        if (!PassesTargetTag(other))
            return false;

        health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return false;

        return health.transform != transform && !health.transform.IsChildOf(transform);
    }

    /// <summary>
    /// タグ一致。コライダー自身 → 付いている Rigidbody → 親を辿る、の順で見る。
    /// <see cref="MeleeDamageHitbox"/> と同じ規則に揃えてある ――
    /// ここがズレると「剣では斬れるのに渦では削れない敵」が出る。
    /// </summary>
    bool PassesTargetTag(Collider other)
    {
        if (string.IsNullOrEmpty(targetTag))
            return true;

        if (other.CompareTag(targetTag))
            return true;

        Rigidbody attached = other.attachedRigidbody;
        if (attached != null && attached.CompareTag(targetTag))
            return true;

        for (Transform t = other.transform.parent; t != null; t = t.parent)
        {
            if (t.CompareTag(targetTag))
                return true;
        }

        return false;
    }

    float ResolveDamage()
    {
        ResolveStats();
        float attack = cachedStats != null ? cachedStats.Attack : fallbackAttackPower;
        return Mathf.Max(0f, attack * Mathf.Max(0f, attackPowerMultiplier));
    }

    float ResolvePenetration()
    {
        ResolveStats();
        return cachedStats != null ? Mathf.Max(0f, cachedStats.Penetration) : 0f;
    }

    /// <summary>一度 null になったら探し直す（毎フレーム探すほどではない）。</summary>
    void ResolveStats()
    {
        if (cachedStats != null)
            return;

        cachedStats = GetComponentInChildren<IUnitCombatStats>(true)
            ?? GetComponentInParent<IUnitCombatStats>(true);
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying || skill == null || !skill.IsNetActive)
            return;

        Gizmos.matrix = Matrix4x4.TRS(skill.CurrentBoxCenter, skill.CastRotation, Vector3.one);

        if (pullEnabled)
        {
            Gizmos.color = new Color(0.4f, 0.6f, 1f, 0.5f);
            Gizmos.DrawWireCube(Vector3.zero, skill.CurrentBoxSize * Mathf.Max(1f, pullRangeScale));
        }

        if (enableDamage)
        {
            Gizmos.color = new Color(1f, 0.35f, 0.35f, 0.9f);
            Gizmos.DrawWireCube(
                Vector3.zero, skill.CurrentBoxSize * Mathf.Clamp(damageBoxScale, 0.3f, 1f));
        }

        Gizmos.matrix = Matrix4x4.identity;
    }
}
