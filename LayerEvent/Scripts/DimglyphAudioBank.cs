using UnityEngine;

/// <summary>
/// ディムグリフ（石碑）の開封まわりで鳴らすクリップの置き場。
///
/// <para>
/// 開封画面（<see cref="DimglyphRevealScreen"/>）は実行時に自分でオブジェクトを作るので、
/// Inspector でクリップを刺せる場所が無い。Resources に置いたこの ScriptableObject が受け皿になる。
/// <b>Resources 経由にしているのは、参照が無いアセットがビルドから落ちて
/// 「エディタでは鳴るのにビルドで無音」になるのを防ぐため</b>（HubAudioBank と同じ流儀）。
/// </para>
///
/// <para>
/// クリップは空のままでよい。入っていないものは黙って鳴らさないので、
/// 音を決めた順に少しずつ差していける。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "DimglyphAudio", menuName = "DIMAZE/Dimglyph Audio Bank")]
public sealed class DimglyphAudioBank : ScriptableObject
{
    const string ResourcePath = "Dimglyph/DimglyphAudio";

    [Header("開封画面")]
    [Tooltip("石板がせり上がって選択肢が出る瞬間。1枚ごとに鳴る。")]
    public AudioClip revealOpen;

    [Tooltip("カードにカーソルが乗った瞬間。気づかないくらい小さく。")]
    public AudioClip cardHover;

    [Tooltip("最後の1枚を選び終えて画面が閉じる瞬間。")]
    public AudioClip revealClose;

    [Range(0f, 1f)] public float revealVolume = 0.7f;
    [Range(0f, 1f)] public float hoverVolume = 0.25f;

    [Header("決定 — 色ごとに鳴らし分ける")]
    [Tooltip("色別のクリップが無いときに鳴らす、共通の決定音。")]
    public AudioClip chooseDefault;

    [Tooltip("赤（危険）を選んだ。重く、軋む音。")]
    public AudioClip chooseDanger;

    [Tooltip("金（報酬）を選んだ。澄んだ、伸びる音。")]
    public AudioClip chooseReward;

    [Tooltip("紫（縛り）を選んだ。締まる、閉じる音。")]
    public AudioClip chooseBind;

    [Range(0f, 1f)] public float chooseVolume = 0.85f;

    [Header("死亡で効果が消えた（2026-10-12）")]
    [Tooltip("再開後に「石板の効果が消えてしまった」を出す瞬間。空なら revealClose で代用する。")]
    public AudioClip lossBreak;

    /// <summary>色に対応する決定音。無ければ共通音へ落ちる。</summary>
    public AudioClip ResolveChoose(DimglyphType type)
    {
        AudioClip byType = null;
        switch (type)
        {
            case DimglyphType.Danger: byType = chooseDanger; break;
            case DimglyphType.Reward: byType = chooseReward; break;
            case DimglyphType.Bind:   byType = chooseBind;   break;
        }

        return byType != null ? byType : chooseDefault;
    }

    static DimglyphAudioBank s_cached;
    static bool s_searched;

    /// <summary>Resources から読む。無ければ null（開封画面は無音のまま動く）。</summary>
    public static DimglyphAudioBank Load()
    {
        if (s_cached != null)
            return s_cached;

        if (s_searched)
            return null;

        s_searched = true;
        s_cached = Resources.Load<DimglyphAudioBank>(ResourcePath);

        if (s_cached == null)
        {
            Debug.LogWarning(
                $"[{nameof(DimglyphAudioBank)}] Resources/{ResourcePath} がありません。開封画面は無音で動きます。");
        }

        return s_cached;
    }

    /// <summary>2D で1回鳴らす。クリップが無ければ何もしない。</summary>
    public static void Play(AudioClip clip, float volume)
    {
        if (clip == null)
            return;

        GameSfx.Play2D(clip, volume);
    }
}
