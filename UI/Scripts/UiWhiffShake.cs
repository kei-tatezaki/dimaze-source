using UnityEngine;

/// <summary>
/// 「押したのに出なかった」を伝える小さな揺れ。
///
/// クールダウン中・中身なしでキーを押したときに走らせる。
/// 何も起きないと入力が拾われたのかどうか分からないので、
/// 「拾ったが今は出せない」を1つの動きで返す。
///
/// MonoBehaviour ではないので、使う側の Update から <see cref="Tick"/> を回す。
/// 位置だけを動かし、スケールや色には触らない（他の演出とぶつからないため）。
/// </summary>
[System.Serializable]
public sealed class UiWhiffShake
{
    [Tooltip("揺れの長さ（実時間）。")]
    [SerializeField, Min(0.02f)] float duration = 0.2f;

    [Tooltip("横揺れの最大幅（px）。大きすぎると「壊れた」に見えるので控えめに。")]
    [SerializeField, Min(0f)] float amplitude = 7f;

    [Tooltip("1秒あたりの往復回数。duration と合わせて揺れの回数が決まる。")]
    [SerializeField, Min(1f)] float frequency = 13f;

    float timer;

    /// <summary>揺れている最中か。</summary>
    public bool IsPlaying => timer > 0f;

    /// <summary>0→1。色を混ぜる強さなどに使う。</summary>
    public float Intensity01 => duration > 0f ? Mathf.Clamp01(timer / duration) : 0f;

    /// <summary>揺れを開始する。連打されたら頭から鳴らし直す。</summary>
    public void Play() => timer = duration;

    public void Stop() => timer = 0f;

    /// <summary>
    /// 毎フレーム呼ぶ。<paramref name="restPosition"/> は揺れていないときの位置。
    /// 戻り値は、その位置に足すオフセット。
    /// </summary>
    public Vector2 Tick(float unscaledDeltaTime)
    {
        if (timer <= 0f)
            return Vector2.zero;

        timer = Mathf.Max(0f, timer - unscaledDeltaTime);

        // 残り時間に比例して減衰させる。終わりに向かって静かになる。
        float decay = Intensity01;
        float phase = (duration - timer) * frequency * Mathf.PI * 2f;
        return new Vector2(Mathf.Sin(phase) * amplitude * decay, 0f);
    }
}
