using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// GameAudioMixer（Resources/Audio/GameAudioMixer.mixer）への薄いアクセス層。
/// Master 配下に BGM / SFX / SfxNoDuck グループがあり、
/// 露出パラメータは MasterVol / BgmVol / SfxVol / SfxNoDuckVol。
/// マスターは AudioListener.volume 側で掛けるため、ここでは BGM / SFX 系のみ使う。
///
/// SfxNoDuck は「絞られない SFX」用のバス。音量設定は SFX と同じ値が入るが、
/// <see cref="CombatSlowdownAudioDuck"/> はここへ書き込まない。
/// ダッキングは残った音を立たせる仕掛けなので、その残す音自体まで絞ると何も立たなくなる。
/// </summary>
public static class GameAudioMixerService
{
    public const string ResourcePath = "Audio/GameAudioMixer";

    public const string MasterParam = "MasterVol";
    public const string BgmParam = "BgmVol";
    public const string SfxParam = "SfxVol";
    public const string SfxNoDuckParam = "SfxNoDuckVol";

    /// <summary>BGM / SFX グループの Lowpass カットオフ（Hz）。SfxNoDuck には掛かっていない。</summary>
    public const string BgmLowpassParam = "BgmLowpassHz";
    public const string SfxLowpassParam = "SfxLowpassHz";

    /// <summary>ローパスを実質無効にするカットオフ。可聴域の上限より上。</summary>
    public const float NeutralCutoffHz = 22000f;

    /// <summary>無音として扱う dB。Unity のミキサー下限。</summary>
    public const float MinDecibels = -80f;

    static AudioMixer _mixer;
    static AudioMixerGroup _bgmGroup;
    static AudioMixerGroup _sfxGroup;
    static AudioMixerGroup _sfxNoDuckGroup;
    static bool _loadAttempted;
    static bool _warned;

    public static AudioMixer Mixer
    {
        get
        {
            EnsureLoaded();
            return _mixer;
        }
    }

    public static AudioMixerGroup BgmGroup
    {
        get
        {
            EnsureLoaded();
            return _bgmGroup;
        }
    }

    public static AudioMixerGroup SfxGroup
    {
        get
        {
            EnsureLoaded();
            return _sfxGroup;
        }
    }

    /// <summary>
    /// 絞られない SFX バス。ミキサーに SfxNoDuck グループが無い場合は SFX へ落とす。
    /// 落ちた場合その音はダッキング対象になるが、無音になるよりはよい。
    /// </summary>
    public static AudioMixerGroup SfxNoDuckGroup
    {
        get
        {
            EnsureLoaded();
            return _sfxNoDuckGroup != null ? _sfxNoDuckGroup : _sfxGroup;
        }
    }

    /// <summary>SfxNoDuck グループが実在するか。エディタの検証用。</summary>
    public static bool HasSfxNoDuckGroup
    {
        get
        {
            EnsureLoaded();
            return _sfxNoDuckGroup != null;
        }
    }

    static void EnsureLoaded()
    {
        if (_loadAttempted)
            return;
        _loadAttempted = true;

        _mixer = Resources.Load<AudioMixer>(ResourcePath);
        if (_mixer == null)
        {
            if (!_warned)
            {
                _warned = true;
                Debug.LogWarning($"[GameAudioMixerService] Resources/{ResourcePath} が見つかりません。BGM/SFX 音量は無効になります。");
            }
            return;
        }

        _bgmGroup = FindGroup("BGM");
        _sfxGroup = FindGroup("SFX");
        _sfxNoDuckGroup = FindGroup("SfxNoDuck");
    }

    static AudioMixerGroup FindGroup(string groupName)
    {
        AudioMixerGroup[] groups = _mixer.FindMatchingGroups(groupName);
        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i] != null && groups[i].name == groupName)
                return groups[i];
        }

        return null;
    }

    /// <summary>0〜1 の線形音量を dB へ。0 は無音（-80dB）扱い。</summary>
    public static float ToDecibels(float value01)
    {
        float clamped = Mathf.Clamp01(value01);
        if (clamped <= 0.0001f)
            return MinDecibels;

        return Mathf.Log10(clamped) * 20f;
    }

    /// <summary>露出パラメータへ 0〜1 の音量を適用する。ミキサー未配置なら何もしない。</summary>
    public static bool SetVolume01(string parameterName, float value01)
    {
        EnsureLoaded();
        if (_mixer == null)
            return false;

        return _mixer.SetFloat(parameterName, ToDecibels(value01));
    }

    /// <summary>露出パラメータへ生の値を書く。音量以外（カットオフ等）向け。</summary>
    public static bool SetFloat(string parameterName, float value)
    {
        EnsureLoaded();
        if (_mixer == null)
            return false;

        return _mixer.SetFloat(parameterName, value);
    }

    /// <summary>その名前の露出パラメータがミキサーに存在するか。</summary>
    public static bool HasParameter(string parameterName)
    {
        EnsureLoaded();
        return _mixer != null && _mixer.GetFloat(parameterName, out _);
    }

    /// <summary>テスト・エディタ用。キャッシュを破棄して次回に読み直す。</summary>
    public static void InvalidateCache()
    {
        _loadAttempted = false;
        _mixer = null;
        _bgmGroup = null;
        _sfxGroup = null;
        _sfxNoDuckGroup = null;
    }
}
