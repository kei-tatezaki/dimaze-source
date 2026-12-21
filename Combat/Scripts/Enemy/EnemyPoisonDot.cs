using UnityEngine;

/// <summary>
/// 敵に刻む毒。一定間隔で <see cref="Health.TakeDamage"/> を呼ぶだけの小さな部品。
///
/// <b>なぜ状態異常フレームワークを使わないのか。</b>
/// <see cref="PlayerStatusAilmentController"/> はプレイヤー専用で、
/// 敵側には状態異常の仕組みが<b>1つも無い</b>（HUD もアイコンも耐性も無い）。
/// 奪ったヘドロを敵に効かせるためだけに、その全部を敵側へ作り直すのは釣り合わない。
///
/// なのでこれは<b>毒の代役</b>であって、状態異常システムではない。
/// 敵に本当の状態異常が要るようになったら（耐性・重ねがけ・解除・表示）、
/// そのときは共通の仕組みを作ってここを畳むこと。
/// 先に一般化すると、使われるかも分からない機能を抱えることになる。
///
/// <b>重ねがけは延長であって加算ではない。</b>
/// 同じ相手に2発当てても刻みは倍にならず、残り時間が上書きされる。
/// 加算にすると、遠距離から連射するだけで硬い相手が溶ける技になり、
/// 「1発ずつ狙って当てる」という技の形が崩れる。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyPoisonDot : MonoBehaviour
{
    Health _health;
    Transform _source;
    float _tickDamage;
    float _tickInterval;
    float _expireAt;
    float _nextTickAt;

    /// <summary>
    /// 毒を乗せる（既に乗っていれば掛け直す）。
    /// </summary>
    /// <param name="target">毒を受ける相手。Health が無ければ何もしない。</param>
    /// <param name="source">誰が撒いたか。撃破の手柄とヒット表示の向きに使う。</param>
    public static void Apply(
        Health target,
        Transform source,
        float tickDamage,
        float tickIntervalSeconds,
        float durationSeconds)
    {
        if (target == null || target.IsDead || tickDamage <= 0.01f || durationSeconds <= 0.01f)
            return;

        var dot = target.GetComponent<EnemyPoisonDot>();
        if (dot == null)
            dot = target.gameObject.AddComponent<EnemyPoisonDot>();

        dot.Arm(target, source, tickDamage, tickIntervalSeconds, durationSeconds);
    }

    void Arm(
        Health target,
        Transform source,
        float tickDamage,
        float tickIntervalSeconds,
        float durationSeconds)
    {
        _health = target;
        _source = source;
        _tickDamage = Mathf.Max(0.01f, tickDamage);
        _tickInterval = Mathf.Max(0.05f, tickIntervalSeconds);
        _expireAt = Time.time + durationSeconds;

        // 掛け直しでも刻みの周期は保つ。ここを Time.time + interval で作り直すと、
        // 連射するたびに刻みが先送りされて、当てるほど毒が効かなくなる。
        if (_nextTickAt <= Time.time)
            _nextTickAt = Time.time + _tickInterval;
    }

    void Update()
    {
        // 戦闘が止まっている間（シーン移動など）は刻まない。
        // 止めないと、暗転の裏で毒だけが進んで戻ったら死んでいる、が起きる。
        if (SceneTravelCombatSuspend.IsActive)
        {
            _expireAt += Time.deltaTime;
            _nextTickAt += Time.deltaTime;
            return;
        }

        if (_health == null || _health.IsDead)
        {
            Destroy(this);
            return;
        }

        if (Time.time >= _expireAt)
        {
            Destroy(this);
            return;
        }

        if (Time.time < _nextTickAt)
            return;

        _nextTickAt = Time.time + _tickInterval;

        Transform source = _source != null ? _source : transform;
        var hitContext = DamageHitContext.AtPoint(
            _health.transform.position + Vector3.up * 0.9f,
            -1,
            source).AsSkillDamage();

        _health.TakeDamage(_tickDamage, in hitContext);
    }
}
