using UnityEngine;

/// <summary>
/// 瀕死時の心臓バクバク演出のチューニング値。
/// 発動閾値は <see cref="PlayerHpGaugeHud"/> の lowHpThreshold を優先して参照するため、
/// ここに持つのは HUD が見つからなかった場合のフォールバックのみ。
/// </summary>
[CreateAssetMenu(
    menuName = "Combat/Player Low HP Heartbeat Profile",
    fileName = "LowHpHeartbeat_Default")]
public class PlayerLowHpHeartbeatProfile : ScriptableObject
{
    [Header("発動条件")]
    [Tooltip("PlayerHpGaugeHud が見つからない場合にのみ使う発動閾値。通常は HUD 側の lowHpThreshold が使われる。")]
    [SerializeField, Range(0.05f, 0.5f)] float fallbackLowHpThreshold = 0.25f;

    [Tooltip("解除側のヒステリシス幅。閾値 + この値まで回復したら停止する。")]
    [SerializeField, Range(0f, 0.1f)] float exitMargin = 0.02f;

    [Tooltip("danger01 が 1 になる HP 割合。")]
    [SerializeField, Range(0f, 0.2f)] float fullDangerRatio = 0.03f;

    [Tooltip("danger01 の追従時間（秒）。大きいほど緩やかに変化する。")]
    [SerializeField, Min(0.01f)] float dangerSmoothTime = 0.35f;

    [Tooltip("danger01 のカーブ。1 で線形、>1 で終盤に一気に上がる。")]
    [SerializeField, Range(0.25f, 4f)] float dangerCurveExponent = 1f;

    [Header("オーディオ")]
    [Tooltip("ループ再生する心音クリップ。")]
    [SerializeField] AudioClip loopClip;

    [Tooltip("danger01 = 0 のときのピッチ。クリップ本来のテンポ基準で 1.0 = 約 50 BPM。")]
    [SerializeField, Range(0.5f, 3f)] float pitchMin = 1f;

    [Tooltip("danger01 = 1 のときのピッチ。1.6 で約 80 BPM。上げすぎると音が細く軽くなる。")]
    [SerializeField, Range(0.5f, 3f)] float pitchMax = 1.6f;

    [SerializeField, Range(0f, 1f)] float volumeMin = 0.35f;
    [SerializeField, Range(0f, 1f)] float volumeMax = 1f;

    [SerializeField, Min(0.01f)] float fadeInSeconds = 0.6f;
    [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.8f;
    [Tooltip("死亡時の停止フェード。短くして余韻を残さない。")]
    [SerializeField, Min(0.01f)] float deathFadeSeconds = 0.2f;

    [Tooltip("ワールドスロー（吸収など）に鼓動を追従させる度合い。0 で無視、1 で完全追従。")]
    [SerializeField, Range(0f, 1f)] float slowdownInfluence01 = 1f;

    [Header("拍タイミング（クリップ内の秒位置）")]
    [Tooltip("「ドッ」の位置。既定値は Heartbeat01-1(Loop) を解析した実測値。")]
    [SerializeField]
    float[] primaryOnsetSeconds =
    {
        0.051f, 1.294f, 2.528f, 3.690f, 4.860f, 6.078f, 7.194f, 8.396f,
    };

    [Tooltip("「クン」の位置。")]
    [SerializeField]
    float[] secondaryOnsetSeconds =
    {
        0.448f, 1.713f, 2.923f, 4.108f, 5.279f, 6.475f, 7.611f, 8.813f,
    };

    [SerializeField, Range(0f, 1f)] float secondaryStrength = 0.55f;

    [Tooltip("拍イベントを実際の音より何秒早く出すか。映像は僅かに先行させた方が同時に感じられる。"
           + "mp3 のデコード時パディングによる数十 ms のズレもここで吸収する（負値で後ろへずらす）。")]
    [SerializeField, Range(-0.15f, 0.15f)] float beatLeadSeconds = 0.02f;

    [Header("画面ふちの脈動")]
    [Tooltip("ゲージの赤 (0.9, 0.2, 0.2) を暗く落とした色。ゲージの赤が画面に滲み出したように見せる。")]
    [SerializeField] Color vignetteColor = new(0.50f, 0.06f, 0.06f, 1f);

    [Tooltip("拍と拍の間も維持される濃さ。これが無いと単なる点滅に見える。")]
    [SerializeField, Range(0f, 1f)] float vignetteBaseAlphaMin = 0.06f;
    [SerializeField, Range(0f, 1f)] float vignetteBaseAlphaMax = 0.22f;

    [Tooltip("拍のたびに上乗せされる濃さ。")]
    [SerializeField, Range(0f, 1f)] float vignettePulseAlphaMin = 0.10f;
    [SerializeField, Range(0f, 1f)] float vignettePulseAlphaMax = 0.30f;

    [SerializeField, Min(0.01f)] float vignetteAttackSeconds = 0.06f;
    [SerializeField, Min(0.01f)] float vignetteDecaySeconds = 0.34f;

    [Tooltip("透明を保つ半径。小さいほどふちが広く侵食する。")]
    [SerializeField, Range(0f, 0.95f)] float vignetteInnerRadius = 0.45f;
    [SerializeField, Range(0.1f, 1.5f)] float vignetteOuterRadius = 1f;

    [Tooltip("被弾フラッシュ（4000）より下に敷く。被弾は鼓動より手前で光るべき。")]
    [SerializeField] int vignetteSortingOrder = 3900;

    [Header("デバッグ")]
    [SerializeField] bool logBeats;

    public float FallbackLowHpThreshold => fallbackLowHpThreshold;
    public float ExitMargin => exitMargin;
    public float FullDangerRatio => fullDangerRatio;
    public float DangerSmoothTime => dangerSmoothTime;
    public float DangerCurveExponent => dangerCurveExponent;

    public AudioClip LoopClip => loopClip;
    public float PitchMin => pitchMin;
    public float PitchMax => pitchMax;
    public float VolumeMin => volumeMin;
    public float VolumeMax => volumeMax;
    public float FadeInSeconds => fadeInSeconds;
    public float FadeOutSeconds => fadeOutSeconds;
    public float DeathFadeSeconds => deathFadeSeconds;
    public float SlowdownInfluence01 => slowdownInfluence01;

    public float[] PrimaryOnsetSeconds => primaryOnsetSeconds;
    public float[] SecondaryOnsetSeconds => secondaryOnsetSeconds;
    public float SecondaryStrength => secondaryStrength;
    public float BeatLeadSeconds => beatLeadSeconds;

    public Color VignetteColor => vignetteColor;
    public float VignetteBaseAlphaMin => vignetteBaseAlphaMin;
    public float VignetteBaseAlphaMax => vignetteBaseAlphaMax;
    public float VignettePulseAlphaMin => vignettePulseAlphaMin;
    public float VignettePulseAlphaMax => vignettePulseAlphaMax;
    public float VignetteAttackSeconds => vignetteAttackSeconds;
    public float VignetteDecaySeconds => vignetteDecaySeconds;
    public float VignetteInnerRadius => vignetteInnerRadius;
    public float VignetteOuterRadius => vignetteOuterRadius;
    public int VignetteSortingOrder => vignetteSortingOrder;

    public bool LogBeats => logBeats;
}
