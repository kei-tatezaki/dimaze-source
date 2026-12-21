using UnityEngine;

/// <summary>
/// 敵ごとに DIM グリッチの見え方を上書きしたいときだけ、その敵の Prefab に付ける。
///
/// <para>
/// <b>付けなくても成立する。</b>
/// 既定では <see cref="EnemyDimGlitch"/> が敵の bounds からセルの大きさを自動で決めるので、
/// 新しい敵を足しても無設定でそれらしい粗さになる。
/// ボスなど「ここだけ特別にしたい」敵にだけこれを付けて、必要な項目だけ上書きする。
/// </para>
///
/// 各項目は override フラグが ON のときだけ効く。OFF の項目は共通設定のまま。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyDimGlitchProfile : MonoBehaviour
{
    [Header("色")]
    public bool overrideColor;
    [Tooltip("バグったブロックの色。敵の属性ごとに変えたいとき用。")]
    public Color color = new(1f, 0.25f, 0.55f, 1f);

    [Header("モザイクの粗さ")]
    public bool overrideCellRatio;
    [Range(0.01f, 0.4f)]
    [Tooltip("敵の高さに対するセルの比率。0.06 なら体を約16分割した粗さになる。"
        + " 上げるほど粗く、原形が失われる。")]
    public float cellRatio = 0.06f;

    [Header("抜け落ち")]
    public bool overrideDropAmount;
    [Range(0f, 1f)]
    [Tooltip("消えるブロックの割合。バグ感の主成分。")]
    public float dropAmount = 0.45f;

    [Header("横ずれ")]
    public bool overrideSliceRatio;
    [Range(0f, 1f)]
    [Tooltip("敵の高さに対する横ずれ幅の比率。")]
    public float sliceRatio = 0.09f;

    [Header("長さ")]
    public bool overrideDuration;
    [Min(0.05f)]
    [Tooltip("バグっている長さ（実時間）。")]
    public float durationUnscaled = 0.22f;
}
