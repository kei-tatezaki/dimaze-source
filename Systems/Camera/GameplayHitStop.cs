using System.Collections;
using UnityEngine;

/// <summary>
/// 一瞬だけ世界を止める（ヒットストップ）。
///
/// <b>迫力を作る道具として、これが一番安い。</b>
/// エフェクトを大きくしても明るくしても「重さ」は出ないが、
/// 2〜4フレーム止めるだけで、当たった瞬間に質量が生まれる。
/// 格闘・アクションで例外なく使われているのはそのため。
///
/// <b>止めるのは timeScale なので、誰かと取り合いになる。</b>
/// このプロジェクトには吸収の世界スロー（<c>PlayerAbsorbState</c>）と
/// 剣のヒットストップ（<c>SimpleSwordAttack</c>）が既にいる。
/// 三者が同時に触ると、戻すときに「誰が保存した値か」が分からなくなり、
/// スローのまま戻らない・二重に遅くなる、といった壊れ方をする。
///
/// なので<b>既に誰かが遅くしているときは何もしない</b>。
/// 譲るほうが、演出が一つ抜けるより安全 ―― ヒットストップは無くても
/// ゲームは壊れないが、timeScale が戻らないとゲームが終わる。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayHitStop : MonoBehaviour
{
    static GameplayHitStop _instance;
    static Coroutine _routine;

    /// <summary>
    /// 世界を止める。
    /// </summary>
    /// <param name="durationUnscaled">止める長さ（実時間）。0.03〜0.09 くらいが目安。</param>
    /// <param name="timeScale">止めている間の時間の速さ。0.05 でほぼ静止。</param>
    public static void Play(float durationUnscaled, float timeScale = 0.05f)
    {
        if (durationUnscaled <= 0.001f)
            return;

        // 既に誰かが遅くしている（吸収のスロー、剣のヒットストップ）なら譲る。
        // 割り込むと、戻すときに元の値が分からなくなる。
        if (Time.timeScale < 0.9f)
            return;

        EnsureHost();
        if (_instance == null)
            return;

        if (_routine != null)
            _instance.StopCoroutine(_routine);

        _routine = _instance.StartCoroutine(_instance.CoHitStop(durationUnscaled, timeScale, 1f));
    }

    /// <summary>
    /// 短く止めてから、<b>指定の速さへ戻す</b>（1 ではなく）。
    ///
    /// 「止めてからスロー」を作るための口。捕らえた瞬間を1回止めて、
    /// そのあとスローで見せる ―― アクションゲームの定番の2拍。
    ///
    /// <b><see cref="Play"/> と違って、既にスロー中でも実行する。</b>
    /// この呼び方をするのは「これからスローに入る／既に入っている」と分かっている
    /// 側だけなので、譲る理由がない。代わりに<b>戻す先を呼び出し側が明示する</b>
    /// 責任を負う ―― 1 へ戻してしまうと、後から来るスローの復帰処理が
    /// 「自分が保存した値」を見失う。
    /// </summary>
    /// <param name="resumeTimeScale">止め終わったあとに戻す速さ。スローの値を渡す。</param>
    public static void PlayThenResume(float durationUnscaled, float stopScale, float resumeTimeScale)
    {
        if (durationUnscaled <= 0.001f)
            return;

        EnsureHost();
        if (_instance == null)
            return;

        if (_routine != null)
            _instance.StopCoroutine(_routine);

        _routine = _instance.StartCoroutine(
            _instance.CoHitStop(durationUnscaled, stopScale, resumeTimeScale));
    }

    static void EnsureHost()
    {
        if (_instance != null)
            return;

        var go = new GameObject("GameplayHitStop")
        {
            hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
        };

        _instance = go.AddComponent<GameplayHitStop>();
        DontDestroyOnLoad(go);
    }

    IEnumerator CoHitStop(float durationUnscaled, float timeScale, float resumeTimeScale)
    {
        // 基準の刻み。今の timeScale が何であれ、等倍のときの値を復元したい。
        float baseFixedDelta = Time.timeScale > 0.001f
            ? Time.fixedDeltaTime / Time.timeScale
            : 0.02f;

        Time.timeScale = Mathf.Clamp(timeScale, 0.01f, 1f);

        // 物理の刻みも一緒に縮める。これを忘れると、止めている間だけ
        // 物理が粗くなって当たり判定がすり抜ける。
        Time.fixedDeltaTime = baseFixedDelta * Time.timeScale;

        yield return HitStopClock.Wait(durationUnscaled);

        // 戻す先は呼び出し側が決める。
        // 単発（Play）は 1 へ、「止めてからスロー」はスローの値へ ――
        // ここで一律 1 に戻すと、後から来るスローの復帰処理が
        // 自分の保存値を見失って、スローが固定される事故になる。
        float resume = Mathf.Clamp(resumeTimeScale, 0.01f, 1f);
        Time.timeScale = resume;
        Time.fixedDeltaTime = baseFixedDelta * resume;
        _routine = null;
    }

    void OnDisable()
    {
        // 何かの拍子にこのオブジェクトが消えても、世界は必ず戻す。
        if (!Mathf.Approximately(Time.timeScale, 1f) && Time.timeScale < 0.9f)
            Time.timeScale = 1f;
    }
}
