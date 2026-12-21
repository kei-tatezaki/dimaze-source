using UnityEngine;

/// <summary>
/// スピードアクション化の調整値（2026-10-25）。
///
/// 考え方: <b>普段は速く、当てた瞬間だけ強く止める</b>。
/// 速さと止まりの落差がそのまま手応えになる。普段が遅いと、止めても「もっさり」にしか見えない。
///
/// ・<see cref="GameplaySpeed"/>: 操作できる場面の世界の速さ。<see cref="TimeScaleGuard"/> が
///   等速（1）を毎フレームこの値へ引き上げる。演出・メニュー中は 1 に戻す。
/// ・攻撃ヒット時のヒットストップは長さ×<see cref="AttackHitStopDurationMultiplier"/>（最低 <see cref="AttackHitStopMinSeconds"/>）、
///   止まっている間の速さは <see cref="AttackHitStopTimeScale"/> 以下（ほぼ静止）。
///   被弾・吸収・ボス演出のヒットストップには掛けない（「当てたときだけ」）。
/// ・攻撃の突っ込み: 攻撃を振ると、<see cref="AttackChaseRange"/> 以内の敵へ
///   <see cref="AttackChaseSeconds"/> 秒で一気に詰める（最大 <see cref="AttackChaseMaxMeters"/>）。振っている間も敵を追う。
/// </summary>
public static class ActionSpeedTuning
{
    /// <summary>操作中の世界の速さ。1 で元どおり。</summary>
    public static float GameplaySpeed = 1.25f;

    // ---- 普通の当たり（1・2 段目）: 短く止めるだけ。テンポを落とさない ----
    /// <summary>普通の当たりの止めの最短（秒）。</summary>
    public static float NormalHitStopMinSeconds = 0.08f;
    /// <summary>普通の当たりの止めの最長（秒）。これより長いと連打でもっさりする。</summary>
    public static float NormalHitStopMaxSeconds = 0.1f;

    // ---- フィニッシュ（3 段目）: 一瞬止めて → スロー → 元の速さへ ----
    // 2026-10-25: 止め 0.15＋スロー 0.28（合計 0.5 秒以上）は、手で触ると「固まった」に感じた。合計 0.25 秒前後に抑える。
    public static float FinisherFreezeSeconds = 0.1f;
    public static float FinisherSlowSeconds = 0.1f;
    public static float FinisherSlowTimeScale = 0.5f;

    // ---- 撃破: フィニッシュより少し長く ----
    public static float KillFreezeSeconds = 0.1f;
    public static float KillFinisherFreezeSeconds = 0.12f;
    public static float KillSlowSeconds = 0.15f;
    public static float KillSlowTimeScale = 0.4f;

    /// <summary>スローから元の速さへ戻すのにかける時間（秒）。</summary>
    public static float SlowRecoverSeconds = 0.08f;

    // ---- ダウンさせた瞬間: 撃破と同じくらい特別な瞬間なので長めに（合計 0.4 秒前後）----
    public static float DownFreezeSeconds = 0.15f;
    public static float DownSlowSeconds = 0.2f;
    public static float DownSlowTimeScale = 0.35f;

    // ---- 止まっている間の演出（HitImpactPresentation）----
    /// <summary>敵の震え・ズームパンチ・インパクトフレーム・音引きをまとめて ON/OFF。</summary>
    public static bool ImpactPresentationEnabled = true;
    /// <summary>当たった敵だけを固める時間（秒）。世界の止めより長い。</summary>
    public static float EnemyFreezeSeconds = 0.17f;
    public static float EnemyFreezeFinisherSeconds = 0.24f;
    /// <summary>敵の震え幅（m）。最初が最大で、だんだん小さくなる。</summary>
    public static float EnemyShakeMeters = 0.06f;
    public static float EnemyShakeFinisherMeters = 0.11f;
    /// <summary>ズームパンチ: カメラを当たった点へ突っ込ませる距離（m）。</summary>
    public static float ZoomPunchMeters = 0.12f;
    public static float ZoomPunchHeavyMeters = 0.35f;
    /// <summary>インパクトフレーム（フィニッシュ・撃破で 1〜2 コマ光らせる）。</summary>
    /// 2026-10-25: 画面に UI として貼る白黒フラッシュはゲームの絵柄（様式化リアル）から浮いて安っぽく見えたので OFF。
    /// 合図は HitTimeFeedback（グレーディングの中で光らせる）に任せる。
    public static bool ImpactFrameEnabled = false;
    public static float ImpactFrameAlpha = 0.55f;

    /// <summary>攻撃ヒットのヒットストップ中の timeScale の上限（小さいほど完全に止まる）。</summary>
    public static float AttackHitStopTimeScale = 0.02f;

    /// <summary>攻撃で突っ込む相手を探す距離（m）。</summary>
    public static float AttackChaseRange = 7.5f;

    /// <summary>攻撃 1 回で突っ込める最大距離（m）。</summary>
    public static float AttackChaseMaxMeters = 6f;

    /// <summary>突っ込みにかける時間（秒）。距離が長いほど速く飛び込む。</summary>
    public static float AttackChaseSeconds = 0.2f;
}

/// <summary>
/// ヒットストップの長さを数える時計（2026-10-25）。
///
/// 現実の時間（WaitForSecondsRealtime）で数えると、録画のコマ撮り（Time.captureFramerate）中は
/// 1 コマ描くのに現実で 0.2〜0.3 秒かかるので、0.1 秒の停止が動画では 1 コマに潰れて見えなかった。
/// コマ撮り中は「1 コマ = 1/captureFramerate 秒」で数え、普段は現実の時間で数える。
/// </summary>
public static class HitStopClock
{
    public static float Delta =>
        Time.captureFramerate > 0 ? 1f / Time.captureFramerate : Time.unscaledDeltaTime;

    /// <summary>コルーチン用: この時計で seconds 秒待つ。</summary>
    public static System.Collections.IEnumerator Wait(float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            yield return null;
            t += Delta;
        }
    }
}
