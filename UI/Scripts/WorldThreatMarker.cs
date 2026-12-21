using UnityEngine;

/// <summary>
/// 敵ではないもの（転がる石球、落下物、罠）に付けて、
/// <see cref="PlayerThreatDirectionHud"/> の方向マーカーに出すためのコンポーネント。
///
/// 使い方:
/// 1. 脅威になるオブジェクト（石球など）に付ける。
/// 2. 起動前は表示させないので <see cref="armedOnStart"/> は OFF のまま。
/// 3. 転がり始めた瞬間に <see cref="Arm"/> を呼ぶ。止まったら <see cref="Disarm"/>。
///
/// このコンポーネントは <c>Health</c> も <c>EnemyStance</c> も要求しない。
/// つまり付けてもロックオン対象にならず、HP バーも出ない。
/// 「壊せないもの」であることが実装側から自動的に伝わる。
/// </summary>
[DisallowMultipleComponent]
public class WorldThreatMarker : MonoBehaviour, IPlayerThreatSource
{
    [Header("起動")]
    [Tooltip("最初から脅威として表示するか。石球のように途中で起動するものは OFF のまま。")]
    [SerializeField] bool armedOnStart = false;

    [Header("表示")]
    [Tooltip("この距離より遠いと非表示。0 なら HUD 既定値（20m）を使う。")]
    [SerializeField, Min(0f)] float warnRadiusMeters = 0f;

    [Tooltip("濃度を固定する（0〜1）。負の値なら距離から自動計算。" +
             "追いかけてくる石球のように「常に最大の圧」を出したい時だけ 1 にする。")]
    [SerializeField, Range(-1f, 1f)] float intensityOverride = -1f;

    [Tooltip("マーカー色。アルファ 0 なら HUD 既定色（赤〜橙）。" +
             "敵と区別したい罠は、アルファを上げて別の色にする。")]
    [SerializeField] Color colorOverride = new Color(1f, 0.85f, 0.2f, 0f);

    [Tooltip("マーカーの基準位置。空なら自分の Transform。")]
    [SerializeField] Transform markerAnchor;

    bool _armed;

    /// <summary>今 HUD に出ているか。</summary>
    public bool IsArmed => _armed;

    // --- IPlayerThreatSource ---
    public bool IsThreatActive => _armed && isActiveAndEnabled;
    public Transform ThreatTransform => markerAnchor != null ? markerAnchor : transform;
    public float ThreatIntensityOverride => intensityOverride;
    public float ThreatWarnRadiusOverride => warnRadiusMeters;
    public Color ThreatColorOverride => colorOverride;

    void Awake()
    {
        _armed = armedOnStart;
    }

    void OnEnable()
    {
        PlayerThreatSourceRegistry.Register(this);
    }

    void OnDisable()
    {
        PlayerThreatSourceRegistry.Unregister(this);
    }

    /// <summary>脅威として表示を始める。石球なら転がり出した瞬間に呼ぶ。</summary>
    public void Arm() => _armed = true;

    /// <summary>表示を止める。止まった／消えた時に呼ぶ。</summary>
    public void Disarm() => _armed = false;

    /// <summary>UnityEvent から使えるトグル。</summary>
    public void SetArmed(bool value) => _armed = value;
}
