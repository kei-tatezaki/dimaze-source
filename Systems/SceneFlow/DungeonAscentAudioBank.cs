using UnityEngine;

/// <summary>
/// 層上昇演出とポータル登場演出で鳴らすクリップの置き場。
///
/// <para>
/// 演出本体は static クラスやシーンをまたぐコルーチンなので、Inspector で
/// クリップを刺せる場所が無い。Resources に置いたこの ScriptableObject が
/// その受け皿になる。Resources 経由にしているのは、参照が無いアセットが
/// ビルドから落ちて<b>エディタでは鳴るのにビルドで無音</b>になるのを防ぐため。
/// </para>
/// </summary>
[CreateAssetMenu(
    fileName = "DungeonAscentAudio",
    menuName = "DIMAZE/Dungeon Ascent Audio Bank")]
public sealed class DungeonAscentAudioBank : ScriptableObject
{
    const string ResourcePath = "LayerAscent/DungeonAscentAudio";

    [Header("層上昇")]
    [Tooltip("溜めから飛び出す瞬間の一撃。")]
    public AudioClip departure;

    [Tooltip("上昇中ずっと鳴らすうねり。ループ素材を入れること。"
             + "音量とピッチが上昇の速さに追従する。")]
    public AudioClip riseLoop;

    [Tooltip("層の境目を越えた瞬間。複数入れると順に切り替わって単調さが消える。")]
    public AudioClip[] floorPass;

    [Tooltip("到達して止まる瞬間の着地。")]
    public AudioClip arrival;

    [Tooltip("到達層を告げる余韻。着地の少しあとに重ねる。")]
    public AudioClip arrivalChime;

    [Header("石の塔の点火")]
    [Tooltip("到達層の松明が点く瞬間の「ボウッ」。低めで、耳に刺さらない素材にする。")]
    public AudioClip torchIgnite;
    [Range(0f, 1f)] public float torchIgniteVolume = 0.55f;
    [Tooltip("点火が塔の裏へ回っていく余韻（同じ音を遅らせ、小さく低く重ねる）。0 で重ねない。")]
    [Range(0, 4)] public int torchIgniteTails = 2;
    [Tooltip("ボス層に着いたときの点火のピッチ（低く重く）。")]
    [Range(0.5f, 1.2f)] public float bossIgnitePitch = 0.78f;

    [Header("ポータル登場")]
    public AudioClip portalOpen;

    [Tooltip("ポータルが開いているあいだ鳴らすループ。")]
    public AudioClip portalLoop;

    public AudioClip portalClose;

    [Header("音量")]
    [Range(0f, 1f)] public float departureVolume = 0.9f;
    [Range(0f, 1f)] public float riseLoopVolume = 0.85f;
    [Range(0f, 1f)] public float floorPassVolume = 0.7f;
    [Range(0f, 1f)] public float arrivalVolume = 0.95f;
    [Range(0f, 1f)] public float arrivalChimeVolume = 0.6f;
    [Range(0f, 1f)] public float portalVolume = 0.85f;
    [Range(0f, 1f)] public float portalLoopVolume = 0.5f;

    [Header("うねりの追従")]
    [Tooltip("この速さ（層/秒）で音量とピッチが上限に達する。")]
    [Min(0.1f)] public float riseLoopFullSpeed = 2.6f;

    [Tooltip("止まっているときの音量（riseLoopVolume への比）。0 で完全に消える。")]
    [Range(0f, 1f)] public float riseLoopIdleVolume = 0.18f;

    [Tooltip("最大速度でのピッチ。1 で変化なし。")]
    [Range(0.5f, 2f)] public float riseLoopMaxPitch = 1.22f;

    static DungeonAscentAudioBank s_cached;
    static bool s_searched;

    /// <summary>Resources から読む。無ければ null（演出は無音のまま進む）。</summary>
    public static DungeonAscentAudioBank Load()
    {
        if (s_cached != null)
            return s_cached;

        if (s_searched)
            return null;

        s_searched = true;
        s_cached = Resources.Load<DungeonAscentAudioBank>(ResourcePath);

        if (s_cached == null)
        {
            Debug.LogWarning(
                $"[{nameof(DungeonAscentAudioBank)}] Resources/{ResourcePath} がありません。"
                + " 演出は無音で進みます。");
        }

        return s_cached;
    }
}
