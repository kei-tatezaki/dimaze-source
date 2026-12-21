using UnityEngine;

/// <summary>
/// 拠点の底に流れる機械の駆動音。設計 Docs/Hub_Audio_Design.md §1 規則2・規則3。
///
/// <para>
/// これは雰囲気づけではない。<b>ポータルが「音を吸う」演出（拠点設計 §4-10 規則3）の対象</b>で、
/// 吸われる音が無ければ演出そのものが成立しない。だから拠点に常設する。
/// </para>
///
/// <para>
/// バスは <b>SFX</b>。BGM バスに入れると、BGM 音量を絞ったときに一緒に消えて演出が壊れる。
/// また「吸う」処理はミキサーの露出パラメータではなく<b>この AudioSource 個別</b>を触ること。
/// ミキサー側を触ると UI の音まで一緒にこもる。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public sealed class HubAmbienceLoop : MonoBehaviour
{
    public static HubAmbienceLoop Instance { get; private set; }

    [Tooltip("空のままなら HubAudioBank から取る。")]
    [SerializeField] AudioClip overrideClip;

    [Tooltip("吸われるときの音量比。0 で完全に消える。")]
    [SerializeField, Range(0f, 1f)] float suckedVolumeScale = 0.12f;

    [Tooltip("吸われるときのローパス。高い倍音だけ残す（拠点設計 §4-10 規則3）。")]
    [SerializeField, Range(200f, 22000f)] float suckedLowpassHz = 700f;

    [SerializeField, Min(0.01f)] float suckLerpSeconds = 0.35f;

    AudioSource _source;
    AudioLowPassFilter _lowpass;
    float _baseVolume = 0.35f;
    float _suck;        // 0 = 通常, 1 = 完全に吸われた
    float _suckTarget;

    void Awake()
    {
        Instance = this;
        _source = GetComponent<AudioSource>();

        HubAudioBank bank = HubAudioBank.Load();
        AudioClip clip = overrideClip != null ? overrideClip : bank?.machineDriveLoop;
        _baseVolume = bank != null ? bank.machineDriveVolume : 0.35f;

        _source.clip = clip;
        _source.loop = true;
        _source.playOnAwake = false;
        _source.spatialBlend = 0f;   // 部屋そのものの音なので 2D
        _source.volume = _baseVolume;
        GameSfx.Route(_source, GameSfxBus.Sfx);

        _lowpass = GetComponent<AudioLowPassFilter>();
        if (_lowpass == null)
            _lowpass = gameObject.AddComponent<AudioLowPassFilter>();
        _lowpass.cutoffFrequency = 22000f;
    }

    void OnEnable()
    {
        if (_source != null && _source.clip != null && !_source.isPlaying)
            _source.Play();
    }

    void OnDisable()
    {
        if (_source != null)
            _source.Stop();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Update()
    {
        if (Mathf.Approximately(_suck, _suckTarget))
            return;

        // ポーズ中でも自然に戻ってほしいので unscaled。
        _suck = Mathf.MoveTowards(_suck, _suckTarget, Time.unscaledDeltaTime / suckLerpSeconds);
        _source.volume = Mathf.Lerp(_baseVolume, _baseVolume * suckedVolumeScale, _suck);
        _lowpass.cutoffFrequency = Mathf.Lerp(22000f, suckedLowpassHz, _suck);
    }

    /// <summary>ポータルの近さ（0＝遠い / 1＝くぐる直前）を渡す。ポータル側から毎フレーム呼ぶ。</summary>
    public static void SetSuck(float amount01)
    {
        if (Instance != null)
            Instance._suckTarget = Mathf.Clamp01(amount01);
    }
}
