using UnityEngine;

/// <summary>
/// 落下地点の予兆を、弾が落ちきるまで進めるだけの小さな部品。
///
/// <b>なぜ弾に持たせるのか。</b>
/// 予兆は敵が溜めている間に出したいが、弾が飛んでいる間も出し続けたい。
/// 溜めを回しているコルーチンは発射した時点で終わるので、
/// AI 側だけで持つと<b>撃った瞬間に輪が消える</b> ―― 一番見ていてほしい
/// 「落ちてくる1秒」に何も出ていない状態になる。
///
/// なので輪の持ち主を発射時に弾へ引き継ぐ。弾が消えれば輪も消えるので、
/// 着弾・壁・渦に飲まれた、のどれでも後始末が要らない。
/// </summary>
[DisallowMultipleComponent]
public sealed class ProjectileLandingMarker : MonoBehaviour
{
    EnemyExpandingRangeTelegraph _telegraph;
    float _startedAt;
    float _flightSeconds;
    float _startFill01;

    /// <summary>自分 → 着弾点の床に敷いた帯。輪と同じ時計で濃くなる。</summary>
    EnemyExpandingRangeTelegraph _lane;

    /// <summary>
    /// 既に出ている輪を引き取って、着弾までの進捗を描かせる。
    /// </summary>
    /// <param name="telegraph">溜め中に AI が出していた輪。引き取ったら AI 側は手を離すこと。</param>
    /// <param name="flightSeconds">落ちきるまでの秒数。輪が満ちる瞬間＝着弾の瞬間になる。</param>
    /// <param name="startFill01">
    /// 引き取った時点で既に貯まっている量。
    ///
    /// <b>0 から描き直してはいけない。</b>溜めの間から貯め始めている予兆を
    /// 発射の瞬間に空へ戻すと、一番緊張している所でゲージが巻き戻って
    /// 『まだ来ない』と読ませてしまう。溜めで進んだぶんを受け取って続きを描く。
    /// </param>
    /// <param name="lane">
    /// 自分から着弾点までの床の帯。弾は<b>落ちる前にも当たる</b>ので、
    /// 輪だけ引き取って帯を置き去りにすると、飛んでいる1秒のあいだ
    /// 「通り道」が消えて、手前に立っている人が理由の分からない被弾をする。
    /// </param>
    public void Adopt(
        EnemyExpandingRangeTelegraph telegraph,
        float flightSeconds,
        float startFill01 = 0f,
        EnemyExpandingRangeTelegraph lane = null)
    {
        _telegraph = telegraph;
        _flightSeconds = Mathf.Max(0.05f, flightSeconds);
        _startFill01 = Mathf.Clamp01(startFill01);
        _lane = lane;
        _startedAt = Time.time;
    }

    void Update()
    {
        if (_telegraph == null)
            return;

        // 満ちきる瞬間と落ちてくる瞬間を同じ時計で動かす。
        // 別々に持つと、絵と実際の着弾がズレて予兆が嘘になる。
        float fill = Mathf.Lerp(
            _startFill01, 1f, Mathf.Clamp01((Time.time - _startedAt) / _flightSeconds));
        _telegraph.SetFill01(fill);
        if (_lane != null)
            _lane.SetFill01(fill);
    }

    void OnDestroy()
    {
        // 弾が消える理由は着弾だけではない（壁・寿命・渦に飲まれた）。
        // どれで消えても輪を残さないよう、破棄をここ1箇所に集める。
        _telegraph?.Dispose();
        _telegraph = null;
        _lane?.Dispose();
        _lane = null;
    }
}
