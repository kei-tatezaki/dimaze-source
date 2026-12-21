using UnityEngine;

/// <summary>
/// 一時的な<b>近接攻撃速度</b>アップ。
///
/// <para>
/// <b>なぜ近接だけなのか。</b>
/// 弓と杖は <c>SimpleSwordAttack</c> の攻撃ステートを通らない。
/// 杖は StaffCast レイヤーの専用 float（<c>StaffCastSpeed</c>）で回っているし、
/// 弓は単発扱いで <c>animator.speed</c> のブーストを受けない。
/// つまり「近接だけ」は後付けの制限ではなく、素の構造がそうなっている。
/// ここで無理に全部へ広げると、呪文の詠唱時間と着弾タイミングの前提が崩れる。
/// </para>
///
/// <para>
/// <b>なぜアニメ速度とクールダウンの両方を触るのか。</b>
/// 攻撃の間隔を決めているのは <c>cooldownTimer</c> という<b>絶対秒</b>で、
/// ヒットボックスの開閉は正規化時間で動いている。
/// アニメ速度だけ上げると、振りは速くなるのに次の入力を受け付ける時刻は変わらず、
/// 「モーションが速いだけで手数は増えない」という一番わかりにくい嘘になる。
/// だから <see cref="CurrentMultiplier"/> はアニメ速度に掛けると同時に、
/// クールダウンを割る側でも読まれる。
/// </para>
///
/// <para>
/// 値は <see cref="PlayerMoveSpeedBuffController"/> と同じ流儀で持つ。
/// UnitStats を経由せず倍率だけを抱えて、読む側が毎フレーム引きに来る。
/// 重ねがけは<b>強いほうと、遅いほうの期限</b>を採る。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerTemporaryAttackSpeedController : MonoBehaviour
{
    /// <summary>倍率の上限。これ以上はヒットボックスの開閉が1フレームに満たなくなる。</summary>
    public const float MaxMultiplier = 3f;

    float _multiplier = 1f;
    float _expiresAtUnscaled = -1f;

    public bool IsActive => _expiresAtUnscaled > Time.unscaledTime && _multiplier > 1.0001f;

    /// <summary>今かかっている倍率。かかっていなければ 1。</summary>
    public float CurrentMultiplier => IsActive ? _multiplier : 1f;

    /// <summary>残り秒。かかっていなければ 0。</summary>
    public float RemainingSeconds =>
        IsActive ? Mathf.Max(0f, _expiresAtUnscaled - Time.unscaledTime) : 0f;

    /// <summary>プレイヤーに付いているものを探す。無ければ付ける。</summary>
    public static PlayerTemporaryAttackSpeedController ResolveForPlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return null;

        var c = player.GetComponent<PlayerTemporaryAttackSpeedController>();
        if (c == null)
            c = player.AddComponent<PlayerTemporaryAttackSpeedController>();
        return c;
    }

    /// <summary>
    /// 倍率をかける。既にかかっているときは強いほうと、遅いほうの期限を採る。
    /// 弱い効果を後から入れて強い効果が消えるのは事故なので、上書きはしない。
    /// </summary>
    public void Apply(float multiplier, float durationSeconds)
    {
        if (multiplier <= 1.0001f || durationSeconds <= 0f)
            return;

        float clamped = Mathf.Clamp(multiplier, 1f, MaxMultiplier);
        float until = Time.unscaledTime + durationSeconds;

        _multiplier = Mathf.Max(IsActive ? _multiplier : 1f, clamped);
        _expiresAtUnscaled = Mathf.Max(_expiresAtUnscaled, until);
    }

    public void ClearImmediate()
    {
        _multiplier = 1f;
        _expiresAtUnscaled = -1f;
    }

    void OnDisable() => ClearImmediate();
}
