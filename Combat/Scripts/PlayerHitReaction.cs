using UnityEngine;

/// <summary>
/// 被弾したときに「食らった絵」をつける。
///
/// <b>これが無いと何が起きるか。</b>
/// Animator には <c>Stun</c> トリガ（<c>hero_hit</c>）が最初からあるのに、
/// 被弾では一度も呼ばれていなかった（投げていたのは <c>PlayerSpinChargeSkill</c> の壁激突だけ）。
/// 吹っ飛び（<c>KnockbackAir</c>）もヒットボックス側の <c>applyKnockbackOnHit</c> が
/// 入っている攻撃しか出ない。結果、多くの攻撃は<b>立ちポーズのまま時間だけ止まる</b>。
///
/// <b>線引き（2026-09-19 自分の指定）。</b>
/// <code>
///   ダメージ 10 以下 → 吹っ飛ばさない。その場でのけぞる（スタン）
///   ダメージ 10 超え → 従来どおり吹っ飛ぶ
/// </code>
/// 吹っ飛びの要求は攻撃側（ヒットボックス・罠）が出すので、
/// 軽い一撃だったことをここで記録しておき、
/// <see cref="PlayerKnockbackController.TryBeginKnockback"/> に握りつぶさせる。
/// ダメージ確定（<c>Health.DamageApplied</c>）は吹っ飛び要求より必ず先に飛ぶので、
/// 記録が間に合う。
///
/// とどめの一撃には触らない。死亡演出（<c>PlayerDeathAnimationOnHealthZero</c>）が
/// よろけ → 倒れる を担当する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerHitReaction : MonoBehaviour
{
    [SerializeField] Health health;
    [SerializeField] PlayerKnockbackController knockback;

    [Tooltip("この値以下のダメージなら吹っ飛ばさず、その場でのけぞるだけにする。")]
    [SerializeField, Min(0f)] float staggerMaxDamage = 10f;

    [Tooltip("軽い一撃だった記録が生きている秒数（実時間）。この間に来た吹っ飛び要求を握りつぶす。")]
    [SerializeField, Min(0.02f)] float suppressKnockbackGraceSeconds = 0.2f;

    [Tooltip("のけぞりで操作が止まる秒数。0 なら PlayerKnockbackController の既定値。")]
    [SerializeField, Min(0f)] float staggerSecondsOverride = 0f;

    static float s_lightHitAtUnscaled = -999f;
    static float s_graceSeconds = 0.2f;

    /// <summary>
    /// 直前の被弾が「吹っ飛ばさない軽さ」だったか。
    /// 吹っ飛び側はこれを見て、要求を捨てる。
    /// </summary>
    public static bool RecentHitWasLight() =>
        Time.unscaledTime - s_lightHitAtUnscaled <= s_graceSeconds;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_lightHitAtUnscaled = -999f;
        s_graceSeconds = 0.2f;
    }

    void Awake()
    {
        Transform root = transform.root;

        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? root.GetComponentInChildren<Health>(true);

        if (knockback == null)
            knockback = this.GetComponentOrNull<PlayerKnockbackController>()
                ?? root.GetComponentInChildren<PlayerKnockbackController>(true);
    }

    void OnEnable()
    {
        if (health != null)
        {
            health.DamageApplied -= HandleDamageApplied;
            health.DamageApplied += HandleDamageApplied;
        }

        // 近接だけは「殴った敵そのもの」が分かる。向きを後から足すために聞いておく。
        MeleeDamageHitbox.EnemyHitPlayer -= HandleEnemyHitPlayer;
        MeleeDamageHitbox.EnemyHitPlayer += HandleEnemyHitPlayer;
    }

    void OnDisable()
    {
        if (health != null)
            health.DamageApplied -= HandleDamageApplied;

        MeleeDamageHitbox.EnemyHitPlayer -= HandleEnemyHitPlayer;
    }

    void HandleDamageApplied(float dealt, DamageHitContext context)
    {
        if (dealt <= 0f)
            return;

        // 毒・火傷のティックではのけぞらない。毎秒よろけると操作不能になる。
        if (context.IsDamageOverTime)
            return;

        if (health == null || health.CurrentHealth <= 0f)
            return;

        if (dealt > Mathf.Max(0f, staggerMaxDamage))
        {
            // 重い一撃は吹っ飛びに任せる。
            // 直前の軽い一撃の記録が残っていると、この吹っ飛びまで握りつぶされるので消す。
            s_lightHitAtUnscaled = -999f;
            return;
        }

        // 記録は「のけぞりが始められたか」に関係なく残す。
        // 始められなかった（既に吹っ飛び中など）ときに、
        // 軽い一撃で追加の吹っ飛びが入るのを防ぎたい。
        s_lightHitAtUnscaled = Time.unscaledTime;
        s_graceSeconds = Mathf.Max(0.02f, suppressKnockbackGraceSeconds);

        if (knockback != null)
            knockback.TryBeginStagger(ResolveAwayDirection(context), staggerSecondsOverride);
    }

    /// <summary>
    /// 近接は攻撃者が分かる唯一の経路。ダメージ文脈に攻撃者が入っていないので、
    /// のけぞりを始めた直後にここで向きだけ直す。
    /// </summary>
    void HandleEnemyHitPlayer(Transform attacker, Health victim, float dealt)
    {
        if (attacker == null || victim == null || victim != health)
            return;

        if (!RecentHitWasLight() || knockback == null)
            return;

        Vector3 away = transform.position - attacker.position;
        away.y = 0f;
        knockback.FaceHitDirection(away);
    }

    Vector3 ResolveAwayDirection(DamageHitContext context)
    {
        Vector3 from;
        if (context.DamageSource != null)
            from = context.DamageSource.position;
        else if (context.WorldHitPoint.HasValue)
            from = context.WorldHitPoint.Value;
        else
            return Vector3.zero;

        Vector3 away = transform.position - from;
        away.y = 0f;
        return away;
    }
}
