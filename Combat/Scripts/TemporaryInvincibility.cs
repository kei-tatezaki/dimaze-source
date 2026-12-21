using UnityEngine;

/// <summary>
/// 一定時間だけ被ダメージを無効化する使い捨ての無敵ガード。
/// 復活アイテムなどが実行時に <see cref="Apply"/> で付ける。
/// <see cref="Health"/> と同じ GameObject に付いていないとガードとして拾われないので注意。
/// </summary>
[DisallowMultipleComponent]
public class TemporaryInvincibility : MonoBehaviour, IDamageIntakeGuard
{
    float endTime;
    System.Action onEnd;

    /// <summary>無敵時間中か。</summary>
    public bool IsActive => Time.time < endTime;

    /// <summary>残り無敵秒数（切れていれば 0）。</summary>
    public float RemainingSeconds => Mathf.Max(0f, endTime - Time.time);

    /// <summary>
    /// <paramref name="health"/> と同じ GameObject に無敵を付与する。既にあるときは長い方を採用して延長する。
    /// </summary>
    public static TemporaryInvincibility Apply(Health health, float seconds, System.Action onEnd = null)
    {
        if (health == null || seconds <= 0f)
            return null;

        GameObject target = health.gameObject;
        TemporaryInvincibility guard = target.GetComponent<TemporaryInvincibility>();
        if (guard == null)
        {
            guard = target.AddComponent<TemporaryInvincibility>();
            // Health は Awake で IDamageIntakeGuard をキャッシュする。実行時追加は取り直さないと効かない。
            health.ReresolveDamageGuards();
        }

        guard.Begin(seconds, onEnd);
        return guard;
    }

    void Begin(float seconds, System.Action endCallback)
    {
        endTime = Mathf.Max(endTime, Time.time + seconds);
        onEnd = endCallback;
        enabled = true;
    }

    void Update()
    {
        if (IsActive)
            return;

        System.Action callback = onEnd;
        onEnd = null;
        enabled = false;
        callback?.Invoke();
    }

    public bool ShouldBlockDamage(float amount, in DamageHitContext context) => IsActive;

    public void OnDamageBlocked(float amount, in DamageHitContext context)
    {
    }
}
