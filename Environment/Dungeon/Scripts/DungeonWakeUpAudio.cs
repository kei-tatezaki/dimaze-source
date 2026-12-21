using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// <see cref="DungeonWakeUpSequence"/> の音を担当する。
///
/// <para>
/// 音は3層で構成する。
/// </para>
/// <list type="number">
/// <item><description>
/// <b>世界の音</b> — 演出中ずっと鳴る低いアンビエンス。無音を埋める土台。
/// </description></item>
/// <item><description>
/// <b>意識が戻る音</b> — 耳鳴り（手続き生成のサイン波）と、AudioListener 全体のローパス。
/// 籠った音から開いていくことで「音が戻ってくる＝意識が戻る」を作る。
/// カメラの引き→顔寄りと同じ方向に動く。
/// </description></item>
/// <item><description>
/// <b>体の動きの音</b> — <see cref="cues"/> に秒数で並べたワンショット。布擦れ・接地・呼吸など。
/// </description></item>
/// </list>
///
/// <para>
/// <b>時間の単位はすべて「クリップ時間」</b>（<c>wakeUpSpeed = 1.0</c> のときの秒数）。
/// 実時間ではないので、再生速度を変えても打ち込んだ秒数はそのまま使える。
/// </para>
///
/// <para>
/// ワンショットに <c>CombatOneShotAudio</c> を使っていないのは、あちらが
/// <c>WorldCombatSound.Emit</c> で敵に音を知らせてしまうため。演出中に敵を起こしたくない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonWakeUpAudio : MonoBehaviour
{
    /// <summary>演出中の任意のタイミングで鳴らすワンショット。</summary>
    [System.Serializable]
    public sealed class Cue
    {
        [Tooltip("何の音か。Inspector で読むためだけの名前。")]
        public string label = "";

        [Tooltip("演出開始からの秒数（クリップ時間。wakeUpSpeed の影響を受けない）。")]
        [Min(0f)] public float atSeconds;

        [Tooltip("鳴らすクリップ。variants があるとそちらが優先される。")]
        public AudioClip clip;

        [Tooltip("複数入れるとランダムに1つ選ばれる。同じ音の連続を避けたいとき用。")]
        public AudioClip[] variants;

        [Range(0f, 1.5f)] public float volume = 1f;
        [Range(0.5f, 1.5f)] public float pitchMin = 1f;
        [Range(0.5f, 1.5f)] public float pitchMax = 1f;

        [Tooltip("ON=プレイヤーの位置から3Dで鳴る（布擦れ・接地音）。"
                 + "OFF=2Dで直接鳴る（呼吸・うめきなど、主観の音）。")]
        public bool spatial = true;

        [Tooltip("OFF にするとこのキューだけ鳴らない。差し替え検討中の音を残しておく用。")]
        public bool enabled = true;
    }

    // ------------------------------------------------------------- Inspector

    [Header("有効化")]
    [Tooltip("OFF で音を丸ごと止める（デバッグ用）。")]
    [SerializeField] bool enableAudio = true;

    [Header("① 世界の音（演出中ずっと鳴るアンビエンス）")]
    [Tooltip("低い風・地響きなどのループ。Audio/BGM/rumble_03_loop.mp3 が流用できる。")]
    [SerializeField] AudioClip ambienceClip;
    [SerializeField, Range(0f, 1f)] float ambienceVolume = 0.45f;
    [Tooltip("暗転中から鳴らし始めて、この秒数かけて立ち上げる。")]
    [SerializeField, Min(0f)] float ambienceFadeInSeconds = 0.8f;

    [Header("② 耳鳴り（クリップ不要。サイン波を実行時に生成する）")]
    [SerializeField] bool enableTinnitus = true;
    [Tooltip("高いほど鋭い。人間の耳は 3〜4kHz が最も敏感で、4kHz 付近は同じ音量でも刺さって聞こえる。"
             + "耳鳴りらしさは 2800〜3200Hz でも十分出るので、うるさいと言われたらまずここを下げる。")]
    [SerializeField, Range(600f, 12000f)] float tinnitusHz = 3000f;
    [Tooltip("純音は同じ音量のノイズより遥かにうるさく感じる。0.06 を超えたら疑ったほうがいい。")]
    [SerializeField, Range(0f, 0.5f)] float tinnitusVolume = 0.045f;
    [SerializeField, Min(0f)] float tinnitusFadeInSeconds = 0.35f;
    [Tooltip("最大音量で保つ秒数（クリップ時間）。長いほど耳に残る＝うざくなる。")]
    [SerializeField, Min(0f)] float tinnitusHoldSeconds = 0.8f;
    [Tooltip("消えるまでの秒数。ローパスが開くのと重ねると効く。")]
    [SerializeField, Min(0.01f)] float tinnitusFadeOutSeconds = 2f;

    [Header("② 心音（主観のループ。意識が戻るにつれて引いていく）")]
    [Tooltip("Audio/Sound/Heartbeat01-1(Loop).mp3 がそのまま使える。空なら鳴らない。")]
    [SerializeField] AudioClip heartbeatClip;
    [SerializeField, Range(0f, 1f)] float heartbeatVolume = 0.32f;
    [Tooltip("この秒数（クリップ時間）まで等倍で鳴らし、以降フェードアウトする。")]
    [SerializeField, Min(0f)] float heartbeatHoldSeconds = 2.2f;
    [SerializeField, Min(0.01f)] float heartbeatFadeOutSeconds = 2.8f;

    [Header("② 耳が開く（AudioListener 全体のローパス）")]
    [SerializeField] bool enableEarOpen = true;
    [Tooltip("演出開始時のカットオフ。低いほど籠る。")]
    [SerializeField, Range(200f, 4000f)] float earMuffledHz = 620f;
    [Tooltip("開ききったときのカットオフ。22000 で実質フィルタなし。")]
    [SerializeField, Range(4000f, 22000f)] float earClearHz = 22000f;
    [Tooltip("開き始める時刻（クリップ時間）。")]
    [SerializeField, Min(0f)] float earOpenStartSeconds = 1.6f;
    [Tooltip("開ききるまでの秒数。")]
    [SerializeField, Min(0.01f)] float earOpenSeconds = 3.2f;
    [Tooltip("開き方のカーブ。終盤で一気に開けたいなら右上がりを強くする。")]
    [SerializeField] AnimationCurve earOpenCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("③ 体の動きの音（秒数で並べる）")]
    [Tooltip("atSeconds はクリップ時間。右クリックメニューから雛形を作れる。")]
    [SerializeField] Cue[] cues = System.Array.Empty<Cue>();

    [Header("3D で鳴らすときの減衰")]
    [SerializeField, Min(0.1f)] float spatialMinDistance = 1.5f;
    [SerializeField, Min(1f)] float spatialMaxDistance = 24f;

    [Header("BGM の扱い")]
    [Tooltip("ON にすると演出中は BGM を引っ込め、終了後にフェードインさせる。"
             + "演出を無音の底から始めたいときに効く。")]
    [SerializeField] bool duckBgmDuringSequence = true;
    [Tooltip("演出中の BGM 音量倍率。0 で完全に消える。")]
    [SerializeField, Range(0f, 1f)] float bgmDuckScale;
    [Tooltip("演出後、BGM が元の音量に戻るまでの秒数。")]
    [SerializeField, Min(0.01f)] float bgmRestoreSeconds = 2f;

    // ------------------------------------------------------------- 内部状態

    Transform _player;
    AudioSource _ambienceSource;
    AudioSource _tinnitusSource;
    AudioSource _heartbeatSource;
    AudioSource _flatSource;
    AudioLowPassFilter _listenerLowPass;
    bool _listenerLowPassWasOurs;
    bool _listenerLowPassPrevEnabled;
    float _listenerLowPassPrevCutoff;
    AudioClip _tinnitusClip;
    readonly List<AudioSource> _liveOneShots = new();
    bool[] _fired = System.Array.Empty<bool>();
    bool _running;
    bool _bgmSilenceHeld;
    Coroutine _tailRoutine;

    /// <summary>演出の本編が走っている間 true。フェードアウト中は false。</summary>
    public bool IsRunning => _running;

    /// <summary><see cref="HoldBgmSilence"/> で BGM だけ引っ込めている間 true。</summary>
    public bool IsHoldingBgmSilence => _bgmSilenceHeld;

    // ------------------------------------------------------------- 外部 API

    /// <summary>
    /// 演出の準備段階（まだ暗転中）で呼ぶ。アンビエンスと耳鳴りを立ち上げ、
    /// 耳を籠らせ、BGM を引っ込める。
    /// </summary>
    public void BeginSequence(Transform player)
    {
        if (!enableAudio || !isActiveAndEnabled)
            return;

        StopTail();
        ForceStop();

        _player = player;
        _running = true;
        _bgmSilenceHeld = false;   // 引っ込めていた BGM はこのまま演出が引き継ぐ

        _fired = new bool[cues != null ? cues.Length : 0];

        EnsureSources();
        StartAmbience();
        StartTinnitus();
        StartHeartbeat();
        InstallListenerLowPass();
        ApplyBgmDuck(duckBgmDuringSequence ? bgmDuckScale : 1f);

        // 開始フレームぶんを先に適用しておく。
        // これをしないと明転した最初の1フレームだけ耳が開いた状態の音が漏れる。
        Tick(0f);
    }

    /// <summary>
    /// 本編（<see cref="BeginSequence"/>）より前に、BGM だけ先に引っ込めておく。
    ///
    /// <para>
    /// 1層ゲート到着演出では、起床の音（アンビエンス・耳鳴り）は「ゲートが主人公を置いていった瞬間」に
    /// 立ち上げる。それまでのセリフとゲートの間に BGM が鳴っていると、解放の瞬間に BGM が消えることになり
    /// 「世界の音が戻ってくる」の逆になる。なので BGM だけは準備の段階で絞っておく。
    /// </para>
    ///
    /// <para>
    /// 本編に届かずに畳むときは <see cref="ReleaseBgmSilence"/> で戻すこと。
    /// <see cref="BeginSequence"/> に届けばそちらが引き継ぐので呼ばなくてよい（呼んでも何もしない）。
    /// </para>
    /// </summary>
    public void HoldBgmSilence()
    {
        if (!enableAudio || !isActiveAndEnabled)
            return;

        StopTail();
        _bgmSilenceHeld = true;
        ApplyBgmDuck(duckBgmDuringSequence ? bgmDuckScale : 1f);
    }

    /// <summary>
    /// <see cref="HoldBgmSilence"/> で引っ込めた BGM を、演出の終わりと同じ速さで戻す。
    /// 引っ込めていない／本編が引き継いだあとなら何もしない。
    /// </summary>
    public void ReleaseBgmSilence()
    {
        if (!_bgmSilenceHeld || _running)
            return;

        _bgmSilenceHeld = false;
        StopTail();
        if (isActiveAndEnabled)
            _tailRoutine = StartCoroutine(CoRestoreBgmThenClear());
        else
            ApplyBgmDuck(1f);
    }

    IEnumerator CoRestoreBgmThenClear()
    {
        yield return CoRestoreBgm();
        _tailRoutine = null;
    }

    /// <summary>
    /// 演出の毎フレーム更新。<paramref name="clipSeconds"/> は
    /// <b>クリップ時間</b>（実経過秒 × wakeUpSpeed）で渡すこと。
    /// </summary>
    public void Tick(float clipSeconds)
    {
        if (!_running)
            return;

        UpdateAmbience(clipSeconds);
        UpdateTinnitus(clipSeconds);
        UpdateHeartbeat(clipSeconds);
        UpdateEarOpen(clipSeconds);
        FireDueCues(clipSeconds);
    }

    /// <summary>
    /// 演出の後始末。暗転と同じ秒数を渡す。呼び出し側を待たせず、
    /// 自前のコルーチンでフェードアウトしてから片付ける。
    /// </summary>
    public void EndSequence(float fadeSeconds)
    {
        if (!_running)
            return;

        _running = false;
        StopTail();
        _tailRoutine = StartCoroutine(CoTail(Mathf.Max(0.01f, fadeSeconds)));
    }

    /// <summary>即座に全部止めて元に戻す。演出が中断されたときの保険。</summary>
    public void ForceStop()
    {
        _running = false;
        _bgmSilenceHeld = false;
        StopTail();

        if (_ambienceSource != null)
            _ambienceSource.Stop();
        if (_tinnitusSource != null)
            _tinnitusSource.Stop();
        if (_heartbeatSource != null)
            _heartbeatSource.Stop();
        KillOneShots();

        RestoreListenerLowPass();
        ApplyBgmDuck(1f);
    }

    void OnDisable() => ForceStop();

    void OnDestroy()
    {
        RestoreListenerLowPass();
        ApplyBgmDuck(1f);

        if (_tinnitusClip != null)
        {
            Destroy(_tinnitusClip);
            _tinnitusClip = null;
        }
    }

    IEnumerator CoTail(float fadeSeconds)
    {
        float ambienceStart = _ambienceSource != null ? _ambienceSource.volume : 0f;
        float tinnitusStart = _tinnitusSource != null ? _tinnitusSource.volume : 0f;
        float heartbeatStart = _heartbeatSource != null ? _heartbeatSource.volume : 0f;
        float cutoffStart = _listenerLowPass != null ? _listenerLowPass.cutoffFrequency : earClearHz;
        List<float> oneShotVolumes = CaptureOneShotVolumes();

        float elapsed = 0f;
        while (elapsed < fadeSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / fadeSeconds);
            FadeOneShots(oneShotVolumes, t);

            if (_ambienceSource != null)
                _ambienceSource.volume = Mathf.Lerp(ambienceStart, 0f, t);
            if (_tinnitusSource != null)
                _tinnitusSource.volume = Mathf.Lerp(tinnitusStart, 0f, t);
            if (_heartbeatSource != null)
                _heartbeatSource.volume = Mathf.Lerp(heartbeatStart, 0f, t);
            if (_listenerLowPass != null)
                _listenerLowPass.cutoffFrequency = Mathf.Lerp(cutoffStart, earClearHz, t);

            yield return null;
        }

        if (_ambienceSource != null)
            _ambienceSource.Stop();
        if (_tinnitusSource != null)
            _tinnitusSource.Stop();
        if (_heartbeatSource != null)
            _heartbeatSource.Stop();
        KillOneShots();

        RestoreListenerLowPass();

        // BGM だけは演出の暗転より長くかけて戻す。明転してから入ってくるほうが「ここから始まる」感が出る。
        yield return CoRestoreBgm();
        _tailRoutine = null;
    }

    IEnumerator CoRestoreBgm()
    {
        float restore = Mathf.Max(0.01f, bgmRestoreSeconds);
        float from = duckBgmDuringSequence ? bgmDuckScale : 1f;
        float elapsed = 0f;
        while (elapsed < restore)
        {
            elapsed += Time.unscaledDeltaTime;
            ApplyBgmDuck(Mathf.Lerp(from, 1f, Mathf.Clamp01(elapsed / restore)));
            yield return null;
        }

        ApplyBgmDuck(1f);
    }

    void StopTail()
    {
        if (_tailRoutine == null)
            return;

        StopCoroutine(_tailRoutine);
        _tailRoutine = null;
    }

    // ------------------------------------------------------------- ① アンビエンス

    void StartAmbience()
    {
        if (_ambienceSource == null || ambienceClip == null)
            return;

        _ambienceSource.clip = ambienceClip;
        _ambienceSource.loop = true;
        _ambienceSource.volume = 0f;
        _ambienceSource.Play();
    }

    void UpdateAmbience(float clipSeconds)
    {
        if (_ambienceSource == null || !_ambienceSource.isPlaying)
            return;

        float t = ambienceFadeInSeconds <= 0.001f
            ? 1f
            : Mathf.Clamp01(clipSeconds / ambienceFadeInSeconds);

        _ambienceSource.volume = ambienceVolume * t * MasterVolume;
    }

    // ------------------------------------------------------------- ② 耳鳴り

    void StartTinnitus()
    {
        if (_tinnitusSource == null || !enableTinnitus)
            return;

        _tinnitusClip = EnsureTinnitusClip(_tinnitusClip, tinnitusHz);

        _tinnitusSource.clip = _tinnitusClip;
        _tinnitusSource.loop = true;
        _tinnitusSource.volume = 0f;
        // 耳鳴りは「耳の中の音」なので、耳を籠らせるローパスの外側で鳴らす。
        _tinnitusSource.bypassListenerEffects = true;
        _tinnitusSource.Play();
    }

    void UpdateTinnitus(float clipSeconds)
    {
        if (_tinnitusSource == null || !_tinnitusSource.isPlaying)
            return;

        _tinnitusSource.volume = EvaluateTinnitusEnvelope(clipSeconds) * tinnitusVolume * MasterVolume;
    }

    /// <summary>フェードイン → ホールド → フェードアウト の 0..1 包絡。</summary>
    float EvaluateTinnitusEnvelope(float clipSeconds)
    {
        float fadeIn = Mathf.Max(0.001f, tinnitusFadeInSeconds);
        if (clipSeconds < fadeIn)
            return Mathf.Clamp01(clipSeconds / fadeIn);

        float holdEnd = fadeIn + tinnitusHoldSeconds;
        if (clipSeconds < holdEnd)
            return 1f;

        float t = (clipSeconds - holdEnd) / Mathf.Max(0.01f, tinnitusFadeOutSeconds);
        return Mathf.Clamp01(1f - t);
    }

    /// <summary>
    /// サイン波のループクリップを実行時に作る。素材を用意しなくても耳鳴りが出せる。
    /// サンプル数を周期の整数倍にしてあるので、ループ継ぎ目でプチッと鳴らない。
    /// </summary>
    static AudioClip EnsureTinnitusClip(AudioClip existing, float hz)
    {
        const int sampleRate = 44100;
        float safeHz = Mathf.Clamp(hz, 60f, 16000f);
        int cycles = Mathf.Max(1, Mathf.RoundToInt(safeHz));
        int samples = Mathf.Max(64, Mathf.RoundToInt(cycles * sampleRate / safeHz));

        if (existing != null && existing.samples == samples)
            return existing;

        if (existing != null)
            Destroy(existing);

        var data = new float[samples];
        double step = 2.0 * System.Math.PI * cycles / samples;
        for (int i = 0; i < samples; i++)
            data[i] = (float)System.Math.Sin(step * i);

        AudioClip clip = AudioClip.Create("WakeUpTinnitusTone", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // ------------------------------------------------------------- ② 心音

    void StartHeartbeat()
    {
        if (_heartbeatSource == null || heartbeatClip == null)
            return;

        _heartbeatSource.clip = heartbeatClip;
        _heartbeatSource.loop = true;
        _heartbeatSource.volume = 0f;
        // 自分の心臓の音なので、耳の籠りの影響を受けない。
        _heartbeatSource.bypassListenerEffects = true;
        _heartbeatSource.Play();
    }

    void UpdateHeartbeat(float clipSeconds)
    {
        if (_heartbeatSource == null || !_heartbeatSource.isPlaying)
            return;

        float envelope = clipSeconds < heartbeatHoldSeconds
            ? 1f
            : Mathf.Clamp01(1f - (clipSeconds - heartbeatHoldSeconds) / Mathf.Max(0.01f, heartbeatFadeOutSeconds));

        _heartbeatSource.volume = envelope * heartbeatVolume * MasterVolume;
    }

    // ------------------------------------------------------------- ② 耳が開く

    void InstallListenerLowPass()
    {
        if (!enableEarOpen)
            return;

        AudioListener listener = AudioListenerUtility.ResolveActiveListener();
        if (listener == null)
            return;

        _listenerLowPass = listener.GetComponent<AudioLowPassFilter>();
        if (_listenerLowPass == null)
        {
            _listenerLowPass = listener.gameObject.AddComponent<AudioLowPassFilter>();
            _listenerLowPassWasOurs = true;
            _listenerLowPassPrevEnabled = true;
            _listenerLowPassPrevCutoff = 22000f;
        }
        else
        {
            // 既にあるものを借りる場合は、必ず元の設定に戻せるよう控えておく。
            _listenerLowPassWasOurs = false;
            _listenerLowPassPrevEnabled = _listenerLowPass.enabled;
            _listenerLowPassPrevCutoff = _listenerLowPass.cutoffFrequency;
        }

        _listenerLowPass.enabled = true;
        _listenerLowPass.cutoffFrequency = earMuffledHz;
        _listenerLowPass.lowpassResonanceQ = 1f;
    }

    void UpdateEarOpen(float clipSeconds)
    {
        if (_listenerLowPass == null)
            return;

        float t = Mathf.Clamp01((clipSeconds - earOpenStartSeconds) / Mathf.Max(0.01f, earOpenSeconds));
        float shaped = Mathf.Clamp01(earOpenCurve != null ? earOpenCurve.Evaluate(t) : t);
        _listenerLowPass.cutoffFrequency = Mathf.Lerp(earMuffledHz, earClearHz, shaped);
    }

    void RestoreListenerLowPass()
    {
        if (_listenerLowPass == null)
            return;

        if (_listenerLowPassWasOurs)
        {
            Destroy(_listenerLowPass);
        }
        else
        {
            _listenerLowPass.cutoffFrequency = _listenerLowPassPrevCutoff;
            _listenerLowPass.enabled = _listenerLowPassPrevEnabled;
        }

        _listenerLowPass = null;
        _listenerLowPassWasOurs = false;
    }

    // ------------------------------------------------------------- ③ キュー

    void FireDueCues(float clipSeconds)
    {
        if (cues == null)
            return;

        if (_fired.Length != cues.Length)
            System.Array.Resize(ref _fired, cues.Length);

        for (int i = 0; i < cues.Length; i++)
        {
            if (_fired[i])
                continue;

            Cue cue = cues[i];
            if (cue == null)
                continue;

            if (clipSeconds < cue.atSeconds)
                continue;

            _fired[i] = true;

            if (!cue.enabled)
                continue;

            PlayCue(cue);
        }
    }

    void PlayCue(Cue cue)
    {
        AudioClip clip = PickClip(cue);
        if (clip == null)
            return;

        float volume = cue.volume * MasterVolume;
        if (volume <= 0.0001f)
            return;

        float pitch = cue.pitchMin >= cue.pitchMax
            ? cue.pitchMin
            : Random.Range(cue.pitchMin, cue.pitchMax);

        if (!cue.spatial || _player == null)
        {
            if (_flatSource == null)
                return;

            _flatSource.pitch = pitch;
            _flatSource.PlayOneShot(clip, volume);
            return;
        }

        PlaySpatialOneShot(clip, _player.position, volume, pitch);
    }

    static AudioClip PickClip(Cue cue)
    {
        if (cue.variants != null && cue.variants.Length > 0)
        {
            AudioClip picked = cue.variants[Random.Range(0, cue.variants.Length)];
            if (picked != null)
                return picked;
        }

        return cue.clip;
    }

    void PlaySpatialOneShot(AudioClip clip, Vector3 at, float volume, float pitch)
    {
        var go = new GameObject("WakeUpCueSfx")
        {
            // 使い捨てなので、再生中にシーンを保存しても .unity に焼き付かないようにする。
            hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
        };
        go.transform.position = at;

        AudioSource src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = clip;
        src.volume = volume;
        src.pitch = pitch;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = spatialMinDistance;
        src.maxDistance = spatialMaxDistance;
        src.playOnAwake = false;
        src.Play();

        // timeScale に左右されない寿命管理は既存の実装を借りる。
        float lifetime = clip.length / Mathf.Max(0.01f, pitch) + 0.12f;
        go.AddComponent<CombatOneShotAudioAutoRelease>().Arm(lifetime);

        // 演出が畳まれたときに一緒に消せるよう控えておく。
        // これが無いと、スキップした瞬間に鳴っていたキューが暗転後まで鳴り続ける。
        // 寿命で自動破棄されたぶんはここで掃除する（放っておくと死んだ参照が溜まる）。
        _liveOneShots.RemoveAll(s => s == null);
        _liveOneShots.Add(src);
    }

    /// <summary>
    /// まだ鳴っているキューを畳む。<paramref name="t01"/> は 0=そのまま 1=無音。
    /// 毎フレーム呼ばれるので、掛け算ではなく開始音量からの補間で減らす。
    /// </summary>
    void FadeOneShots(IList<float> baseVolumes, float t01)
    {
        float k = 1f - Mathf.Clamp01(t01);
        for (int i = 0; i < _liveOneShots.Count; i++)
        {
            AudioSource s = _liveOneShots[i];
            if (s != null)
                s.volume = baseVolumes[i] * k;
        }
    }

    List<float> CaptureOneShotVolumes()
    {
        var list = new List<float>(_liveOneShots.Count);
        for (int i = 0; i < _liveOneShots.Count; i++)
            list.Add(_liveOneShots[i] != null ? _liveOneShots[i].volume : 0f);
        return list;
    }

    void KillOneShots()
    {
        for (int i = 0; i < _liveOneShots.Count; i++)
        {
            AudioSource s = _liveOneShots[i];
            if (s != null)
                Destroy(s.gameObject);
        }

        _liveOneShots.Clear();
    }

    // ------------------------------------------------------------- 共通

    // マスターは AudioListener.volume で一括適用されるため、ここでは掛けない（二重適用防止）。
    static float MasterVolume => 1f;

    static void ApplyBgmDuck(float scale)
    {
        GameBgmController.CinematicDuck01 = Mathf.Clamp01(scale);
    }

    void EnsureSources()
    {
        _ambienceSource = EnsureChildSource(_ambienceSource, "WakeUpAmbience", loop: true);
        _tinnitusSource = EnsureChildSource(_tinnitusSource, "WakeUpTinnitus", loop: true);
        _heartbeatSource = EnsureChildSource(_heartbeatSource, "WakeUpHeartbeat", loop: true);
        _flatSource = EnsureChildSource(_flatSource, "WakeUpVoice", loop: false);

        // 呼吸・うめきは主観の音なので 2D。耳の籠りは受ける（世界の音と一緒に開いていく）。
        if (_flatSource != null)
            _flatSource.bypassListenerEffects = false;
    }

    AudioSource EnsureChildSource(AudioSource current, string childName, bool loop)
    {
        if (current != null)
            return current;

        Transform child = transform.Find(childName);
        GameObject host;
        if (child != null)
        {
            host = child.gameObject;
        }
        else
        {
            host = new GameObject(childName);
            host.transform.SetParent(transform, false);
        }

        AudioSource src = host.GetComponent<AudioSource>();
        if (src == null)
            src = host.AddComponent<AudioSource>();

        GameAudioRouter.RouteAsSfxIfUnset(src);

        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = 0f;
        src.volume = 0f;
        src.priority = 32;
        return src;
    }

    // ------------------------------------------------------------- 雛形

    void Reset() => BuildCueTemplate();

    /// <summary>
    /// 6.79 秒の <c>wakeUp</c> を想定したキューの雛形を作る。
    /// クリップは空なので、Inspector で音を差すだけで動く状態になる。
    /// </summary>
    [ContextMenu("キューの雛形を作る（6.79秒版）")]
    void BuildCueTemplate()
    {
        var list = new List<Cue>
        {
            NewCue("息を吸う（意識が戻る）", 0.15f, spatial: false, volume: 0.85f),
            NewCue("身じろぎ・布擦れ", 0.60f, spatial: true, volume: 0.7f),
            NewCue("うめき声", 1.35f, spatial: false, volume: 0.8f),
            NewCue("手を床につく", 2.15f, spatial: true, volume: 0.75f),
            NewCue("布擦れ（上体を起こす）", 2.95f, spatial: true, volume: 0.7f),
            NewCue("息をつく", 3.65f, spatial: false, volume: 0.75f),
            NewCue("膝／足を床につく", 4.45f, spatial: true, volume: 0.8f),
            NewCue("立ち上がる衣擦れ", 5.35f, spatial: true, volume: 0.7f),
            NewCue("足を踏みしめる", 6.10f, spatial: true, volume: 0.85f),
        };

        cues = list.ToArray();
    }

    static Cue NewCue(string label, float at, bool spatial, float volume) =>
        new()
        {
            label = label,
            atSeconds = at,
            spatial = spatial,
            volume = volume,
            pitchMin = 0.96f,
            pitchMax = 1.04f,
            enabled = true,
        };
}
