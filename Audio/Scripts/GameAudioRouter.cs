using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// シーン内の AudioSource を BGM / SFX ミキサーグループへ自動で振り分ける。
/// 出力先が既に設定されている AudioSource は尊重して触らない。
///
/// ミキサーを経由しない音は、音量設定にもダッキングにも従わない。
/// つまり「振り分け漏れ」はそのまま「設定を無視して鳴り続ける音」になる。
/// 実行時に生成した AudioSource は <see cref="Route"/> 系を明示的に呼ぶこと。
/// 呼び忘れの保険として <see cref="SweepIntervalSeconds"/> ごとの掃除も走らせている。
/// </summary>
public static class GameAudioRouter
{
    /// <summary>取りこぼし掃除の間隔（実時間秒）。0 以下で掃除を止める。</summary>
    public static float SweepIntervalSeconds { get; set; } = 0.5f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        // Domain Reload を切っていると静的フィールドが再生をまたいで残る。
        // 「一度きり」のフラグで守ると、2 回目の再生で掃除役が二度と作られない。
        // 二重登録だけ外して、毎回素直に組み直す。
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;

        GameAudioMixerService.InvalidateCache();
        RouteAll();
        GameAudioRouterSweeper.Ensure();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => RouteAll();

    /// <summary>読み込み済みシーン内の未設定 AudioSource をすべて振り分ける。</summary>
    public static void RouteAll()
    {
        if (GameAudioMixerService.Mixer == null)
            return;

        AudioSource[] sources = Object.FindObjectsByType<AudioSource>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (int i = 0; i < sources.Length; i++)
            Route(sources[i]);
    }

    /// <summary>1 つの AudioSource を振り分ける。出力先が設定済みなら何もしない。</summary>
    public static void Route(AudioSource source)
    {
        if (source == null || source.outputAudioMixerGroup != null)
            return;

        source.outputAudioMixerGroup = IsBgm(source)
            ? GameAudioMixerService.BgmGroup
            : GameAudioMixerService.SfxGroup;
    }

    /// <summary>明示的に SFX として扱いたい実行時生成の AudioSource 用。</summary>
    public static void RouteAsSfx(AudioSource source)
    {
        if (source == null)
            return;

        source.outputAudioMixerGroup = GameAudioMixerService.SfxGroup;
    }

    /// <summary>明示的に BGM として扱いたい AudioSource 用。</summary>
    public static void RouteAsBgm(AudioSource source)
    {
        if (source == null)
            return;

        source.outputAudioMixerGroup = GameAudioMixerService.BgmGroup;
    }

    /// <summary>
    /// GetComponent で拾った既存の AudioSource 用。
    /// インスペクタで別のグループを指定してあるなら、その意図を上書きしない。
    /// </summary>
    public static void RouteAsSfxIfUnset(AudioSource source)
    {
        if (source == null || source.outputAudioMixerGroup != null)
            return;

        RouteAsSfx(source);
    }

    /// <summary><see cref="RouteAsSfxIfUnset"/> の BGM 版。</summary>
    public static void RouteAsBgmIfUnset(AudioSource source)
    {
        if (source == null || source.outputAudioMixerGroup != null)
            return;

        RouteAsBgm(source);
    }

    /// <summary>
    /// スロー中も絞られない SFX 用。奪取音や吸収の成立音など、
    /// 「他が引いたぶんだけ立たせたい音」だけをここへ通す。
    /// 何でもここへ逃がすとダッキング自体が無意味になる。
    /// </summary>
    public static void RouteAsNoDuck(AudioSource source)
    {
        if (source == null)
            return;

        source.outputAudioMixerGroup = GameAudioMixerService.SfxNoDuckGroup;
    }

    /// <summary>
    /// UI 操作音の行き先。既定では SFX（＝スロー中は絞られる）。
    /// スロー中に UI 音が鳴る場面はほぼ無いので既定は素直な方に倒してある。
    /// 絞りたくなければ <see cref="DuckUiSounds"/> を false にすれば NoDuck バスへ流れる。
    /// </summary>
    public static bool DuckUiSounds { get; set; } = true;

    public static void RouteAsUi(AudioSource source)
    {
        if (source == null)
            return;

        if (DuckUiSounds)
            RouteAsSfx(source);
        else
            RouteAsNoDuck(source);
    }

    /// <summary><see cref="RouteAsUi"/> の、既存の指定を上書きしない版。</summary>
    public static void RouteAsUiIfUnset(AudioSource source)
    {
        if (source == null || source.outputAudioMixerGroup != null)
            return;

        RouteAsUi(source);
    }

    static bool IsBgm(AudioSource source)
    {
        if (source.GetComponent<GameBgmController>() != null)
            return true;

        string objectName = source.gameObject.name;
        return objectName.IndexOf("BGM", System.StringComparison.OrdinalIgnoreCase) >= 0
            || objectName.IndexOf("Music", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

/// <summary>
/// 実行時に Instantiate されたプレハブの AudioSource を拾うための掃除役。
/// sceneLoaded だけでは、あとから湧いた敵や VFX の音を取りこぼす。
/// 短命なワンショットには間に合わないので、あくまで保険であって本筋ではない。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameAudioRouterSweeper : MonoBehaviour
{
    static GameAudioRouterSweeper _instance;

    float _nextSweepUnscaledTime;

    public static void Ensure()
    {
        if (_instance != null)
            return;

        var go = new GameObject("GameAudioRouterSweeper")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        _instance = go.AddComponent<GameAudioRouterSweeper>();
        DontDestroyOnLoad(go);
    }

    void Update()
    {
        float interval = GameAudioRouter.SweepIntervalSeconds;
        if (interval <= 0f)
            return;

        if (Time.unscaledTime < _nextSweepUnscaledTime)
            return;

        _nextSweepUnscaledTime = Time.unscaledTime + interval;
        GameAudioRouter.RouteAll();
    }
}
