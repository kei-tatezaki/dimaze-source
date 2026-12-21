using UnityEngine;

/// <summary>
/// 時間の倍率（Time.timeScale）と物理の刻み（Time.fixedDeltaTime）の見張り番。起動時に自分で作られる。
///
/// <para><b>なぜ要るのか（2026-10-16）</b></para>
/// 吸収のスロー（×0.25）・ヒットストップ・ポーズなど、時間を止める仕組みがそれぞれ
/// 「今の値を保存 → 下げる → 保存した値へ戻す」をしている。どこかが timeScale だけ 1 に戻すと
/// 物理の刻みが 1/4 のまま残り、次の吸収がそれを「普段の値」として保存して、さらに 1/4 にする。
/// 実際に 0.02 → 0.0003125（1/64）まで縮み、物理が 64 倍の頻度で回って層 2・3 が激しく重くなった。
/// しかもエディタの再生中に変えた値はプロジェクト設定にそのまま書かれ、ビルドにも入っていた。
///
/// <para><b>やること</b></para>
/// <list type="bullet">
/// <item>毎フレーム最後に、物理の刻みを「<see cref="BaseFixedDelta"/> × timeScale」へ揃える（止まっている 0 のときは触らない）</item>
/// <item>0 より大きく 0.95 未満のスローが <see cref="StuckSlowSeconds"/> 秒続いたら、取り残されたとみなして等速へ戻す</item>
/// </list>
/// 時間を止める側のコードはそのままでよい（ここが最後に整える）。
/// </summary>
[DefaultExecutionOrder(10000)]
public sealed class TimeScaleGuard : MonoBehaviour
{
    /// <summary>等速のときの物理の刻み（Unity の既定・各所の予備値と同じ 0.02 秒＝毎秒 50 回）。</summary>
    public const float BaseFixedDelta = 0.02f;

    /// <summary>スローがこれ以上続いたら、取り残されたとみなして等速へ戻す（実時間の秒）。</summary>
    public const float StuckSlowSeconds = 8f;

    static TimeScaleGuard s_instance;
    float _slowSinceUnscaled = -1f;
    float _nextWarnAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        if (s_instance != null)
            return;
        if (Time.timeScale > 0f)
            Time.fixedDeltaTime = BaseFixedDelta * Time.timeScale;
        var go = new GameObject("[TimeScaleGuard]");
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<TimeScaleGuard>();
    }

    void LateUpdate()
    {
        float ts = Time.timeScale;
        if (ts <= 0f)
        {
            _slowSinceUnscaled = -1f;
            return;
        }

        ts = ApplyGameplaySpeed(ts);

        float want = BaseFixedDelta * ts;
        if (Mathf.Abs(Time.fixedDeltaTime - want) > want * 0.01f)
        {
            if (Time.unscaledTime >= _nextWarnAt && Time.fixedDeltaTime < want * 0.5f)
            {
                Debug.LogWarning($"[TimeScaleGuard] 物理の刻みが縮んでいたので戻した: {Time.fixedDeltaTime:0.######} → {want:0.######}（timeScale={ts:0.##}）");
                _nextWarnAt = Time.unscaledTime + 5f;
            }
            Time.fixedDeltaTime = want;
        }

        if (ts < 0.95f)
        {
            // 取り残されたスローの判定。等速の基準はゲーム速度。
            if (_slowSinceUnscaled < 0f)
                _slowSinceUnscaled = Time.unscaledTime;
            else if (Time.unscaledTime - _slowSinceUnscaled > StuckSlowSeconds)
            {
                Debug.LogWarning($"[TimeScaleGuard] スロー（timeScale={ts:0.##}）が {StuckSlowSeconds} 秒続いたので等速へ戻した");
                Time.timeScale = 1f;
                Time.fixedDeltaTime = BaseFixedDelta;
                _slowSinceUnscaled = -1f;
            }
        }
        else
        {
            _slowSinceUnscaled = -1f;
        }
    }

    /// <summary>
    /// 操作中は等速（1）を <see cref="ActionSpeedTuning.GameplaySpeed"/> へ引き上げ、演出・メニュー中は 1 へ戻す（2026-10-25）。
    ///
    /// 時間を止める側（ヒットストップ・吸収スロー・ポーズ）は今までどおり「1 に戻す」を書いたままでよい。
    /// ここが最後に整えるので、戻した次の描画からゲーム速度になる。スロー中（0.95 未満）には触らない。
    /// </summary>
    static float ApplyGameplaySpeed(float ts)
    {
        float speed = ActionSpeedTuning.GameplaySpeed;
        if (speed <= 0f || ts < 0.95f)
            return ts;

        bool gameplay = PlayerInputModeState.IsGameplay && !SimplePlayerController.IsPresentationHoldActive;
        float want = gameplay ? speed : 1f;
        if (Mathf.Abs(ts - want) < 0.001f)
            return ts;

        // 等速か、ゲーム速度のどちらかにいるときだけ切り替える（誰かが意図して別の値にしているときは譲る）。
        bool atNormal = Mathf.Abs(ts - 1f) < 0.001f;
        bool atGameSpeed = Mathf.Abs(ts - speed) < 0.001f;
        if (!atNormal && !atGameSpeed)
            return ts;

        Time.timeScale = want;
        return want;
    }
}
