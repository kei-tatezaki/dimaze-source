using System.Collections;
using UnityEngine;

/// <summary>
/// 被弾リアクション（のけぞり・ダウン）の時計。
///
/// のけぞりアニメは Animator が再生する。敵の Animator は UpdateMode=Normal、
/// つまり <see cref="Time.timeScale"/> で進む。
/// 一方この時計が実時間（unscaledTime）だと、ヒットストップで timeScale が 0.04 まで落ちた瞬間に
///   ・アニメ側：0.05 秒のトランジションが実時間 1.2 秒ぶんかかる
///   ・コード側：0.65 秒の硬直が実時間どおり終わる
/// とズレて、**のけぞりに入りきる前に硬直が明けてしまう**。
/// 見た目には「殴っても敵が全くのけぞらない」になる。
///
/// なのでこの時計は常に timeScale 側（Time.time）に合わせる。
/// ヒットストップ中はアニメもコードも一緒に止まり、明けたら一緒に動き出す。
/// timeScale が 1 のときは Time.time と Time.unscaledTime は同じ速さで進むので、
/// 通常戦闘の体感は今までと変わらない。
/// </summary>
public static class CombatPresentationClock
{
    /// <summary>常に timeScale 基準。ヒットストップ／スローとアニメを同じ速度で進めるため。</summary>
    public static bool PreferScaledTime => true;

    public static float Now => Time.time;

    public static float Delta => Time.deltaTime;

    public static IEnumerator WaitSeconds(float seconds)
    {
        if (seconds <= 0f)
            yield break;

        yield return new WaitForSeconds(seconds);
    }
}
