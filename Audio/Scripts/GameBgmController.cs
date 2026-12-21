using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Persistent 上でコンテンツシーンに応じた BGM を再生する。
/// ダンジョンでは1曲ループのまま、危険度に応じて音量・ピッチ・ローパスを変化させ、
/// 近くの警戒／接敵敵から気配（敵声）SE を鳴らす。
/// </summary>
[DisallowMultipleComponent]
public class GameBgmController : MonoBehaviour
{
    public static GameBgmController Instance { get; private set; }

    /// <summary>
    /// 演出中に BGM を引っ込めるための音量倍率。1 = 通常、0 = 無音。
    /// <see cref="DungeonWakeUpAudio"/> のような演出側が一時的に下げて、終わったら 1 に戻す。
    /// 戻し忘れると BGM が鳴らないままになるので、下げた側が必ず責任を持つこと。
    /// </summary>
    public static float CinematicDuck01 { get; set; } = 1f;

    /// <summary>
    /// 層そのものの静けさ（2026-10-15・静寂の層）。1 = 通常、0 = 環境音も曲も消える。
    /// 層に入ったときに <see cref="DungeonFloorTheme"/> が決め、層を出るときに 1 へ戻す。
    /// </summary>
    public static float FloorSilence01 { get; set; } = 1f;

    /// <summary>
    /// 戦闘中に環境音（松明の火・風）を下げる倍率 0..1（2026-11-06）。近くに戦っている敵がいるほど小さくなる。
    /// 本人「戦闘中に松明の音とか風の音がなっても意味ない」。戦闘の音に耳と鳴らせる枠を空ける。
    /// </summary>
    public static float AmbienceCombatDuck01 { get; private set; } = 1f;
    float _ambienceCombatTarget = 1f;

    const string DefaultDungeonSceneName = "DungeonScene";
    const string DefaultHubSceneName = "ShopScene";

    [Header("拠点 BGM")]
    [Tooltip("拠点では脅威度アレンジをしない。何も起きない場所であることがダンジョンとの対比になる。")]
    [SerializeField] bool enableHubBgm = true;
    [SerializeField] AudioClip hubBgmClip;
    [SerializeField, Range(0f, 1f)] float hubBgmVolume = 0.32f;
    [SerializeField] string hubSceneName = DefaultHubSceneName;

    [Header("ダンジョン BGM")]
    [SerializeField] bool enableDungeonBgm;
    [SerializeField] AudioClip dungeonBgmClip;
    [SerializeField, Range(0f, 1f)] float dungeonBgmVolume = 0.1f;
    [SerializeField] string dungeonSceneName = DefaultDungeonSceneName;

    [Header("危険度アレンジ（1曲）")]
    [Tooltip("安全時の音量倍率。小さめにして緊張時との差をはっきりさせる。")]
    [SerializeField, Range(0.35f, 1.1f)] float calmVolumeScale = 0.72f;
    [Tooltip("脅威最大時の音量倍率。")]
    [SerializeField, Range(0.8f, 1.5f)] float tenseVolumeScale = 1.28f;
    [Tooltip("安全時ピッチ。")]
    [SerializeField, Range(0.92f, 1.05f)] float calmPitch = 0.985f;
    [Tooltip("脅威最大時ピッチ。大きくしすぎると音痴に聞こえる。")]
    [SerializeField, Range(0.98f, 1.12f)] float tensePitch = 1.035f;
    [Tooltip("安全時ローパス（Hz）。低いほど遠くて暗い。低すぎると無音に聞こえる。")]
    [SerializeField, Range(2500f, 22000f)] float calmLowPassHz = 6200f;
    [Tooltip("脅威最大時ローパス（Hz）。開けて迫力を出す。")]
    [SerializeField, Range(8000f, 22000f)] float tenseLowPassHz = 22000f;
    [SerializeField, Min(0.1f)] float intensitySmoothSpeed = 2.2f;
    [SerializeField, Min(1f)] float proximitySenseRadius = 18f;
    [SerializeField, Min(1)] int floorDangerReference = 10;
    [SerializeField, Range(0f, 0.6f)] float floorDangerWeight = 0.28f;
    [SerializeField, Range(0f, 1f)] float proximityWeight = 0.85f;

    [Header("敵の気配 SE")]
    [SerializeField] AudioClip[] enemyPresenceClips;
    [SerializeField, Range(0f, 1f)] float presenceVolume = 0.48f;
    [SerializeField, Min(0.1f)] float presenceMinInterval = 2.2f;
    [SerializeField, Min(0.1f)] float presenceMaxInterval = 7f;
    [SerializeField, Range(0f, 1f)] float presenceIntensityThreshold = 0.08f;
    [SerializeField, Min(1f)] float presenceSenseRadius = 22f;

    AudioSource _source;
    AudioLowPassFilter _lowPass;
    string _playingSceneKey;
    float _intensity01;
    float _presenceCooldown;
    bool _dungeonActive;

    /// <summary>ダンジョン BGM 用の平滑化済み脅威 0..1（層危険度＋近接敵）。非ダンジョン時は 0。</summary>
    public float DungeonIntensity01 => _dungeonActive ? _intensity01 : 0f;

    /// <summary>ダンジョンにいる間 true（曲を鳴らしていなくても）。</summary>
    public bool IsDungeonActive => _dungeonActive;

    /// <summary>BGM 音量・ピッチと同じカーブを通した 0..1。</summary>
    public float DungeonArrangementShaped01 =>
        _dungeonActive ? ShapeIntensityForArrangement(_intensity01) : 0f;

    public static float ShapeIntensityForArrangement(float intensity01)
    {
        float t = Mathf.Clamp01(intensity01);
        float shaped = t * t * (3f - 2f * t);
        return Mathf.Lerp(shaped, t, 0.35f);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        // ドメインリロード無しの Play では static が前回の値を持ち越す。
        // 演出中に Play を止めたぶんが残って無音になるのを防ぐ。
        CinematicDuck01 = 1f;
        AmbienceCombatDuck01 = 1f;
        EnsureSource();
    }

    void OnEnable()
    {
        GameSettings.MasterVolumeChanged += OnMasterVolumeChanged;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
    }

    void OnDisable()
    {
        GameSettings.MasterVolumeChanged -= OnMasterVolumeChanged;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
    }

    void OnActiveSceneChanged(Scene _, Scene next)
    {
        if (next.IsValid())
            ApplyForScene(next.name);
    }

    void Start()
    {
        ApplyForActiveContentScene();
    }

    float _evalTimer;
    float _evalTarget;

    void Update()
    {
        TickAmbienceCombatDuck();
        if (!_dungeonActive || _source == null)
            return;

        // Play が落ちていたら復帰させる
        if (_source.clip != null && !_source.isPlaying)
            _source.Play();

        // 脅威度は 0.2 秒ごとに測る（値はなめらかに追うので聞き分けはつかない。毎フレームだと検索が重い）2026-10-17 軽量化
        _evalTimer -= Time.unscaledDeltaTime;
        if (_evalTimer <= 0f)
        {
            _evalTimer = 0.2f;
            _evalTarget = EvaluateDungeonIntensity01();
        }
        float target = _evalTarget;
        _intensity01 = Mathf.MoveTowards(
            _intensity01,
            target,
            intensitySmoothSpeed * Time.unscaledDeltaTime);
        ApplyDungeonArrangement(_intensity01);
        TickEnemyPresence(_intensity01);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        StopBgm();
    }

    public static void NotifyContentSceneReady(string sceneName)
    {
        if (Instance == null)
        {
            Instance = FindAnyObjectByType<GameBgmController>();
            if (Instance == null)
                return;
        }

        Instance.ApplyForScene(sceneName);
    }

    public void ApplyForActiveContentScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid())
            ApplyForScene(active.name);
    }

    void ApplyForScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
            return;

        if (IsDungeonScene(sceneName))
        {
            if (enableDungeonBgm)
                PlayDungeonBgm();
            else
            {
                // 曲は流さない（環境音だけで戦う方針 2026-09-30）。ただし脅威度と敵の気配 SE は回し続ける。
                // DungeonAmbienceController がこの脅威度を読んで環境音の鳴り方を変える。
                StopBgm();
                _dungeonActive = true;
            }
        }
        else if (IsHubScene(sceneName))
        {
            if (enableHubBgm)
                PlayHubBgm();
            else
                StopBgm();
        }
        else
            StopBgm();
    }

    bool IsDungeonScene(string sceneName) =>
        !string.IsNullOrEmpty(dungeonSceneName)
        && string.Equals(sceneName, dungeonSceneName, System.StringComparison.Ordinal);

    bool IsHubScene(string sceneName) =>
        !string.IsNullOrEmpty(hubSceneName)
        && string.Equals(sceneName, hubSceneName, System.StringComparison.Ordinal);

    /// <summary>
    /// 拠点 BGM。ダンジョンと違って脅威度で変化させない —— 拠点は**何も起きない場所**であることが
    /// ダンジョンとの対比になる（設計 Docs/Hub_Audio_Design.md §1）。
    /// 鳴らすだけで、ローパスもピッチも触らない。
    /// </summary>
    void PlayHubBgm()
    {
        if (hubBgmClip == null)
        {
            Debug.LogWarning("[GameBgmController] hubBgmClip が未設定です。", this);
            return;
        }

        EnsureSource();
        _dungeonActive = false;
        _intensity01 = 0f;

        if (!hubBgmClip.preloadAudioData && hubBgmClip.loadState != AudioDataLoadState.Loaded)
            hubBgmClip.LoadAudioData();

        if (_source.clip != hubBgmClip)
            _source.clip = hubBgmClip;

        _source.loop = true;
        _source.spatialBlend = 0f;
        _source.mute = false;
        _source.bypassEffects = false;
        _source.bypassListenerEffects = false;
        _source.priority = 0;
        _source.pitch = 1f;
        _playingSceneKey = hubSceneName;

        if (_lowPass != null)
        {
            _lowPass.enabled = true;
            _lowPass.cutoffFrequency = 22000f;
        }

        _source.volume = hubBgmVolume * Mathf.Clamp01(CinematicDuck01);

        if (!_source.isPlaying)
            _source.Play();

        AudioListenerUtility.EnforceSingleListener();
    }

    void PlayDungeonBgm()
    {
        if (dungeonBgmClip == null)
        {
            Debug.LogWarning("[GameBgmController] dungeonBgmClip が未設定です。", this);
            return;
        }

        EnsureSource();
        _dungeonActive = true;

        if (!dungeonBgmClip.preloadAudioData && dungeonBgmClip.loadState != AudioDataLoadState.Loaded)
            dungeonBgmClip.LoadAudioData();

        if (_source.clip != dungeonBgmClip)
            _source.clip = dungeonBgmClip;

        _source.loop = true;
        _source.spatialBlend = 0f;
        _source.mute = false;
        // ローパスを効かせるため bypass は切る
        _source.bypassEffects = false;
        _source.bypassListenerEffects = false;
        _source.priority = 0;
        _playingSceneKey = dungeonSceneName;
        _intensity01 = EvaluateDungeonIntensity01();
        ApplyDungeonArrangement(_intensity01);

        if (!_source.isPlaying)
            _source.Play();

        AudioListenerUtility.EnforceSingleListener();

        if (!_source.isPlaying)
            Debug.LogWarning("[GameBgmController] BGM の Play() に失敗しました。", this);
    }

    void StopBgm()
    {
        _dungeonActive = false;
        _intensity01 = 0f;
        _presenceCooldown = 0f;
        if (_source == null)
            return;

        if (_source.isPlaying)
            _source.Stop();
        _source.clip = null;
        _playingSceneKey = null;
    }

    float _ambienceEvalTimer;
    static float s_lastCombatHit = -999f;
    static bool s_hookedDamage;

    static void HandleAnyDamageForAmbience(Health victim, float amount, DamageHitContext context)
    {
        if (victim == null)
            return;
        if (victim.CompareTag("Player") || (context.DamageSource != null && context.DamageSource.root.CompareTag("Player")))
            s_lastCombatHit = Time.unscaledTime;
    }

    void TickAmbienceCombatDuck()
    {
        if (!s_hookedDamage)
        {
            Health.AnyDamageApplied += HandleAnyDamageForAmbience;
            s_hookedDamage = true;
        }
        _ambienceEvalTimer -= Time.unscaledDeltaTime;
        if (_ambienceEvalTimer <= 0f)
        {
            _ambienceEvalTimer = 0.25f;
            // 戦闘中 = 近く（18m）にプレイヤーに気づいている敵がいる、または 3 秒以内にプレイヤーが殴った・殴られた
            // （目標の表示を隠す QuestTrackerHud と同じ見方。ゴロツキは EnemyEngagementBrain を持たないので脅威度では拾えない）
            bool combat = _dungeonActive && Time.unscaledTime - s_lastCombatHit < 3f;
            Transform listener = _dungeonActive && !combat ? ResolveListenerTransform() : null;
            if (listener != null)
            {
                Vector3 lp = listener.position;
                var list = EnemyStance.Active;
                for (int i = 0; i < list.Count && !combat; i++)
                {
                    EnemyStance st = list[i];
                    if (st != null && st.isActiveAndEnabled && st.IsAggroActive && (st.transform.position - lp).sqrMagnitude <= 18f * 18f)
                        combat = true;
                }
            }
            _ambienceCombatTarget = combat ? 0.15f : 1f;
        }
        // 戦いが始まったらすぐ下げ、終わったらゆっくり戻す
        float speed = _ambienceCombatTarget < AmbienceCombatDuck01 ? 1.5f : 0.35f;
        AmbienceCombatDuck01 = Mathf.MoveTowards(AmbienceCombatDuck01, _ambienceCombatTarget, speed * Time.unscaledDeltaTime);
    }

    float EvaluateDungeonIntensity01()
    {
        float floorPart = 0f;
        DungeonRunController run = DungeonRunController.FindActive();
        if (run != null && floorDangerReference > 0)
        {
            float n = Mathf.Clamp01(run.CurrentFloorDangerLevel / (float)floorDangerReference);
            floorPart = n * floorDangerWeight;
        }

        float proximityPart = 0f;
        Transform listener = ResolveListenerTransform();
        if (listener != null)
        {
            proximityPart = EnemyEngagementBrain.EvaluateProximityThreat01(
                listener.position,
                proximitySenseRadius) * proximityWeight;
        }

        return Mathf.Clamp01(floorPart + proximityPart);
    }

    void ApplyDungeonArrangement(float intensity01)
    {
        if (_source == null)
            return;

        // 拠点で鳴っているときにここへ来ると、ダンジョンの音量・ピッチ・ローパスで
        // 上書きされて拠点 BGM がこもる。音量設定の変更イベント経由で実際に起きる。
        if (!_dungeonActive)
        {
            if (_playingSceneKey == hubSceneName)
                _source.volume = hubBgmVolume * Mathf.Clamp01(CinematicDuck01);
            return;
        }

        float t = Mathf.Clamp01(intensity01);
        float shaped = ShapeIntensityForArrangement(t);

        float volScale = Mathf.Lerp(calmVolumeScale, tenseVolumeScale, shaped);
        _source.volume = dungeonBgmVolume * volScale * Mathf.Clamp01(CinematicDuck01) * Mathf.Clamp01(FloorSilence01);
        _source.pitch = Mathf.Lerp(calmPitch, tensePitch, shaped);

        if (_lowPass != null)
        {
            _lowPass.enabled = true;
            _lowPass.cutoffFrequency = Mathf.Lerp(calmLowPassHz, tenseLowPassHz, shaped);
            _lowPass.lowpassResonanceQ = 1f;
        }
    }

    void TickEnemyPresence(float intensity01)
    {
        if (enemyPresenceClips == null || enemyPresenceClips.Length == 0)
            return;
        if (intensity01 < presenceIntensityThreshold)
            return;

        _presenceCooldown -= Time.unscaledDeltaTime;
        if (_presenceCooldown > 0f)
            return;

        Transform listener = ResolveListenerTransform();
        if (listener == null)
            return;

        if (!EnemyEngagementBrain.TryGetRandomThreatPosition(
                listener.position,
                presenceSenseRadius,
                out Vector3 at))
        {
            _presenceCooldown = 0.75f;
            return;
        }

        AudioClip clip = enemyPresenceClips[Random.Range(0, enemyPresenceClips.Length)];
        if (clip == null)
        {
            _presenceCooldown = 0.5f;
            return;
        }

        float t = Mathf.InverseLerp(presenceIntensityThreshold, 1f, intensity01);
        float vol = presenceVolume * Mathf.Lerp(0.55f, 1f, t);
        PlayPresenceAtPoint(clip, at, vol);

        float interval = Mathf.Lerp(presenceMaxInterval, presenceMinInterval, t);
        _presenceCooldown = interval * Random.Range(0.85f, 1.2f);
    }

    static void PlayPresenceAtPoint(AudioClip clip, Vector3 worldPosition, float volume)
    {
        if (clip == null || volume <= 0.0001f)
            return;

        var go = new GameObject("EnemyPresenceSfx");
        go.transform.position = worldPosition;
        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = clip;
        src.volume = volume;
        src.pitch = Random.Range(0.9f, 1.08f);
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 2.5f;
        src.maxDistance = 28f;
        src.playOnAwake = false;
        src.Play();
        // Destroy の遅延は timeScale に従う。スロー中に溜まらないよう実時間で片付ける。
        go.AddComponent<CombatOneShotAudioAutoRelease>()
          .Arm(clip.length / Mathf.Max(0.1f, src.pitch) + 0.15f);
    }

    static Transform ResolveListenerTransform()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
            return player.transform;
        if (Camera.main != null)
            return Camera.main.transform;
        return null;
    }

    void EnsureSource()
    {
        if (_source != null)
        {
            if (_lowPass == null)
                _lowPass = _source.GetComponentOrNull<AudioLowPassFilter>()
                    ?? _source.gameObject.AddComponent<AudioLowPassFilter>();
            return;
        }

        Transform child = transform.Find("DungeonBgmSource");
        GameObject host;
        if (child != null)
        {
            host = child.gameObject;
        }
        else
        {
            host = new GameObject("DungeonBgmSource");
            host.transform.SetParent(transform, false);
        }

        _source = host.GetComponent<AudioSource>();
        if (_source == null)
            _source = host.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsBgmIfUnset(_source);

        _lowPass = host.GetComponent<AudioLowPassFilter>();
        if (_lowPass == null)
            _lowPass = host.AddComponent<AudioLowPassFilter>();

        _source.playOnAwake = false;
        _source.loop = true;
        _source.spatialBlend = 0f;
        _source.bypassEffects = false;
        _source.priority = 0;
        _source.mute = false;
        _lowPass.cutoffFrequency = calmLowPassHz;
        _lowPass.lowpassResonanceQ = 1f;
    }

    void OnMasterVolumeChanged(float _) => ApplyDungeonArrangement(_intensity01);
}
