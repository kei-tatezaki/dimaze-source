using System.Collections;
using UnityEngine;

/// <summary>
/// DIM DECOY に攻撃が当たった「点」を作る。
///
/// 命中フレームで <b>ほぼ完全停止</b> させ、短い無音を挟んでから、通常の吸収スローへ受け渡す。
/// 停止 → 解放 の落差が手応えの本体で、これが無いとフェードとディレイだけになって点が消える。
///
/// <para>
/// <b>CombatHitStop は使わない。</b>
/// <c>CombatHitStop</c> は復帰時に <c>Time.timeScale</c> を無条件で 1 に戻すため、
/// 吸収のスローが既に始まっているとそれを殺してしまう。
/// 代わりに <see cref="PlayerAbsorbState"/> の公開 API だけを使い、
/// スロー倍率を一時的に下げて Hold → Release する経路を通す。
/// これならスロー管理は元の持ち主のままで、二重に timeScale を触らない。
/// </para>
///
/// 既存スクリプトは一切変更しない。Player に付けて使う。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(75)]
public sealed class PlayerDimDecoyImpactStop : MonoBehaviour
{
    [Header("停止（点）")]
    [SerializeField]
    [Tooltip("OFF にすると停止を挟まず、従来どおりスローだけになる。比較用。")]
    bool enableImpactStop = true;

    [SerializeField, Range(0.01f, 0.3f)]
    [Tooltip("停止中の時間倍率。0.01〜0.03 でほぼ完全停止に見える。")]
    float freezeTimeScale = 0.02f;

    [SerializeField, Range(0.02f, 0.3f)]
    [Tooltip("停止の長さ（実時間）。0.06〜0.10 が目安。長いと引っかかって感じる。")]
    float freezeSecondsUnscaled = 0.08f;

    [Header("解放後のスロー")]
    [SerializeField, Range(0.05f, 1f)]
    [Tooltip("停止から戻す先の倍率。AbsorbSlowdownScale が異常値のときだけこの値を使う保険。")]
    float fallbackSlowdownScale = 0.18f;

    [SerializeField, Min(0.1f)]
    [Tooltip("AbsorbSlowdownDurationUnscaled が取れないときの保険。")]
    float fallbackSlowdownSeconds = 1.1f;

    [Header("デバッグ")]
    [SerializeField] bool enableDebugLog;

    Coroutine routine;
    float scaleToRestore = -1f;

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbSuccess += HandleAbsorbSuccess;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccess -= HandleAbsorbSuccess;
        AbortFreeze();
    }

    void HandleAbsorbSuccess()
    {
        if (!enableImpactStop)
            return;

        // スロー機構そのものが切られているときは何もしない（timeScale を単独で触らない）。
        if (!PlayerAbsorbState.EnableAbsorbSlowdown)
        {
            Log("EnableAbsorbSlowdown が false のため停止をスキップ。");
            return;
        }

        if (routine != null)
            StopCoroutine(routine);

        routine = StartCoroutine(CoImpactStop());
    }

    IEnumerator CoImpactStop()
    {
        // 戻す先の倍率。前回が中断されて AbsorbSlowdownScale が停止値のまま残っていても、
        // それを「通常のスロー」として掴まないようにガードする。
        float current = PlayerAbsorbState.AbsorbSlowdownScale;
        float restore = current > freezeTimeScale + 0.02f ? current : fallbackSlowdownScale;

        float duration = PlayerAbsorbState.AbsorbSlowdownDurationUnscaled > 0.05f
            ? PlayerAbsorbState.AbsorbSlowdownDurationUnscaled
            : fallbackSlowdownSeconds;

        scaleToRestore = restore;

        // ① 停止。Hold されている間は他システムが復帰させないのでロックが効く。
        //    CombatSlowdownAudioDuck がスロー連動なので、無音もここで自動的に付く。
        PlayerAbsorbState.AbsorbSlowdownScale = freezeTimeScale;
        PlayerAbsorbState.HoldSlowdownUntilReleased();
        Log($"停止 {freezeSecondsUnscaled:F3}s（scale={freezeTimeScale:F2}） → 復帰先 {restore:F2} / {duration:F2}s");

        float elapsed = 0f;
        float freeze = Mathf.Max(0.02f, freezeSecondsUnscaled);
        while (elapsed < freeze)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        // ② 解放。ここからは元のスロー機構がそのまま面倒を見る。
        PlayerAbsorbState.AbsorbSlowdownScale = restore;
        PlayerAbsorbState.ReleaseSlowdownHoldAndExtend(duration);

        scaleToRestore = -1f;
        routine = null;
    }

    /// <summary>停止中に無効化・シーン遷移されたときに世界を止めたままにしない。</summary>
    void AbortFreeze()
    {
        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }

        if (scaleToRestore < 0f)
            return;

        PlayerAbsorbState.AbsorbSlowdownScale = scaleToRestore;
        PlayerAbsorbState.CancelSlowdownHoldAndRestore();
        scaleToRestore = -1f;
        Log("停止中に無効化されたため強制復帰した。");
    }

    void Log(string message)
    {
        if (!enableDebugLog)
            return;

        Debug.Log($"[PlayerDimDecoyImpactStop] {message}", this);
    }
}
