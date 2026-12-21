using UnityEngine;

/// <summary>
/// 拠点（ShopScene）で鳴らすクリップの置き場。設計 Docs/Hub_Audio_Design.md。
///
/// <para>
/// 呼び出し側（ショップ UI・台の Interactable・ポータル演出）はシーンをまたいで生きたり
/// 実行時に生成されたりするので、Inspector でクリップを刺せる場所が無いものが多い。
/// Resources に置いたこの ScriptableObject が受け皿になる。
/// <b>Resources 経由にしているのは、参照が無いアセットがビルドから落ちて
/// 「エディタでは鳴るのにビルドで無音」になるのを防ぐため</b>（DungeonAscentAudioBank と同じ流儀）。
/// </para>
///
/// <para>
/// 音の分類は見た目の3分類（塔・機械・異空間）に対応する。
/// <b>異空間には音源が無い</b>ので、ここにワープ音の類は入れない。
/// ポータルの音は全部「機械音」。設計 §1 規則1。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "HubAudio", menuName = "DIMAZE/Hub Audio Bank")]
public sealed class HubAudioBank : ScriptableObject
{
    const string ResourcePath = "Hub/HubAudio";

    [Header("塔 — 常時鳴っている駆動音")]
    [Tooltip("部屋の底に流れる低い機械音。ループ素材を入れること。"
             + "ポータルが『吸う』対象なので、これが無いと §4-10 規則3 の演出が成立しない。")]
    public AudioClip machineDriveLoop;

    [Range(0f, 1f)] public float machineDriveVolume = 0.35f;

    [Header("機械 — ポータル（§5-4 の受け渡し 1.5 秒）")]
    [Tooltip("到着ポータルが閉じる。アンカーが外れる金属音。")]
    public AudioClip portalAnchorRelease;

    [Tooltip("導管を光が渡る 0.6 秒。")]
    public AudioClip portalConduitTransfer;

    [Tooltip("正面のリングが開く。重い機械の起動。")]
    public AudioClip portalOpen;

    [Range(0f, 1f)] public float portalVolume = 0.8f;

    [Header("機械 — 3つの台")]
    [Tooltip("強化台のレバー。E で開いた瞬間に鳴らす。")]
    public AudioClip stationLever;

    [Tooltip("強化が成立したとき、上の導管が一度だけ鳴る。")]
    public AudioClip stationGear;

    [Tooltip("購買棚のシュート。")]
    public AudioClip stationChute;

    [Range(0f, 1f)] public float stationVolume = 0.7f;

    [Header("取引の成否")]
    public AudioClip sellConfirm;
    public AudioClip upgradeConfirm;
    public AudioClip buyConfirm;

    [Tooltip("金が足りない／これ以上増やせない。ピー音ではなく鈍い金属音。短いこと。")]
    public AudioClip denied;

    [Range(0f, 1f)] public float tradeVolume = 0.8f;
    [Range(0f, 1f)] public float deniedVolume = 0.55f;

    [Header("UI")]
    public AudioClip panelOpen;
    public AudioClip panelClose;

    [Tooltip("強化パネルのタブ切替。")]
    public AudioClip tabSwitch;

    [Tooltip("売却で品を選ぶ／外す。外すときは pitch を下げて同じクリップを使う。")]
    public AudioClip slotToggle;

    [Tooltip("「E 調べる」が出た瞬間。気づかないくらい小さく。")]
    public AudioClip interactAvailable;

    [Range(0f, 1f)] public float uiVolume = 0.6f;
    [Range(0f, 1f)] public float interactAvailableVolume = 0.25f;

    [Tooltip("選択を外すときのピッチ。上がる／下がるが分かればよい。")]
    [Range(0.5f, 1f)] public float slotToggleOffPitch = 0.84f;

    static HubAudioBank s_cached;
    static bool s_searched;

    /// <summary>Resources から読む。無ければ null（拠点は無音のまま動く）。</summary>
    public static HubAudioBank Load()
    {
        if (s_cached != null)
            return s_cached;

        if (s_searched)
            return null;

        s_searched = true;
        s_cached = Resources.Load<HubAudioBank>(ResourcePath);

        if (s_cached == null)
        {
            Debug.LogWarning(
                $"[{nameof(HubAudioBank)}] Resources/{ResourcePath} がありません。拠点は無音で動きます。");
        }

        return s_cached;
    }
}
