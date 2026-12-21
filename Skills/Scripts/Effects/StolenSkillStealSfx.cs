using System.Collections;
using UnityEngine;

/// <summary>
/// 奪取音を3層で鳴らす。1つの音で表現しようとすると、どれかのビートが必ず抜ける。
///
///   1. Catch … 完全停止の瞬間。短く硬いアタック。ドライ（リバーブ無し）
///   2. Drain … 抜けていく間。ピッチが上がることが「得た」の意味になる
///   3. Land  … アイコンがスロットに着地。解決する短い音
///
/// 上昇ピッチ＝獲得／下降ピッチ＝喪失 はほぼ言語なので、Drain を下降させると
/// 「奪われた」に聞こえてしまう。
///
/// AudioSource は Time.timeScale の影響を受けないため、スロー中でも実速度で鳴る。
/// 世界の音は <see cref="CombatSlowdownAudioDuck"/> が絞るので、この3つだけが前に出る。
/// </summary>
[DisallowMultipleComponent]
public sealed class StolenSkillStealSfx : MonoBehaviour
{
    [Header("1. 掴んだ（完全停止の瞬間）")]
    [SerializeField] AudioClip catchClip;
    [SerializeField, Range(0f, 1.5f)] float catchVolume = 1f;

    [Header("2. 抜けていく（ピッチ上昇のもの）")]
    [SerializeField] AudioClip drainClip;
    [SerializeField, Range(0f, 1.5f)] float drainVolume = 0.9f;
    [Tooltip("Catch から Drain までの間（実時間秒）。")]
    [SerializeField, Min(0f)] float drainDelaySeconds = 0.05f;
    [Tooltip("再生中にピッチを上げる量。素材自体が上昇していれば 0 でよい。")]
    [SerializeField, Range(0f, 1.5f)] float drainPitchRise = 0.35f;
    [SerializeField, Min(0.05f)] float drainPitchRiseSeconds = 0.4f;

    [Header("3. スロットに着地")]
    [SerializeField] AudioClip landClip;
    [SerializeField, Range(0f, 1.5f)] float landVolume = 1f;
    [Tooltip("Catch から Land までの間（実時間秒）。アイコン飛行の到着に合わせる。")]
    [SerializeField, Min(0f)] float landDelaySeconds = 0.95f;

    static StolenSkillStealSfx _instance;

    AudioSource _source;
    AudioSource _drainSource;

    void Awake()
    {
        _instance = this;
        _source = CreateSource("StealSfx_OneShot");
        _drainSource = CreateSource("StealSfx_Drain");
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    AudioSource CreateSource(string sourceName)
    {
        var go = new GameObject(sourceName);
        go.transform.SetParent(transform, false);

        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f; // 2D。奪取は「自分に起きたこと」なので定位させない
        // 絞らないバスへ。世界の音が引くのはこの音のためなので、これ自体は引かない。
        GameAudioRouter.RouteAsNoDuck(source);
        return source;
    }

    /// <summary>奪取成立時に呼ぶ。コンポーネントが置かれていなければ何もしない。</summary>
    public static void Play()
    {
        if (_instance == null)
            return;

        _instance.PlayInternal();
    }

    /// <summary>
    /// もう覚えている魔法の陣を吸ったとき用の軽い版（2026-11-05 本人「魔法陣を吸ったとき、取れたか分からない」）。
    /// 掴んだ一音だけ鳴らす。着地音は <see cref="PlayLandOnly"/> をアイコンが枠に着いた瞬間に呼ぶ。
    /// </summary>
    public static void PlayCatchOnly(float volumeScale = 0.8f)
    {
        if (_instance == null || !_instance.isActiveAndEnabled || _instance.catchClip == null || _instance._source == null)
            return;
        _instance._source.PlayOneShot(_instance.catchClip, _instance.catchVolume * volumeScale);
    }

    /// <summary>着地の一音だけ鳴らす（軽い版のアイコンが枠に着いたとき）。</summary>
    public static void PlayLandOnly(float volumeScale = 0.9f)
    {
        if (_instance == null || !_instance.isActiveAndEnabled || _instance.landClip == null || _instance._source == null)
            return;
        _instance._source.PlayOneShot(_instance.landClip, _instance.landVolume * volumeScale);
    }

    void PlayInternal()
    {
        if (!isActiveAndEnabled)
            return;

        if (catchClip != null && _source != null)
            _source.PlayOneShot(catchClip, catchVolume);

        StopAllCoroutines();
        StartCoroutine(CoPlayLayers());
    }

    IEnumerator CoPlayLayers()
    {
        float elapsed = 0f;

        // 2. Drain
        while (elapsed < drainDelaySeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (drainClip != null && _drainSource != null)
        {
            _drainSource.clip = drainClip;
            _drainSource.volume = drainVolume;
            _drainSource.pitch = 1f;
            _drainSource.Play();

            if (drainPitchRise > 0f)
                StartCoroutine(CoRiseDrainPitch());
        }

        // 3. Land
        while (elapsed < landDelaySeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (landClip != null && _source != null)
            _source.PlayOneShot(landClip, landVolume);
    }

    IEnumerator CoRiseDrainPitch()
    {
        float elapsed = 0f;
        float duration = Mathf.Max(0.05f, drainPitchRiseSeconds);

        while (elapsed < duration && _drainSource != null && _drainSource.isPlaying)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            _drainSource.pitch = 1f + drainPitchRise * (t * t * (3f - 2f * t));
            yield return null;
        }

        if (_drainSource != null)
            _drainSource.pitch = 1f;
    }
}
