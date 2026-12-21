using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 見張りの声と体の音。<b>生き物に聞こえること</b>が要点 ―― 機械のうなりではなく、
/// 湿った呼吸・喉の鳴り・ぬめった音が、不規則に鳴る。
///
/// - 呼吸ループ: 警戒すると速く・大きくなる
/// - ぬめった単発: 数秒おきに不規則に鳴る（等間隔にすると機械に戻る）
/// - 出来事の声: 発見の叫び／突進前の吸い込み／突進のシュッ／溜めの喉鳴り／被弾の悲鳴
///
/// 追ってくる敵は、耳で位置と距離を伝えられないと理不尽になる。
/// 背後から迫っているのが音で分かることが、この敵の速さを許容できるかどうかを決める。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public sealed class BeholderHoverAudio : MonoBehaviour
{
    [SerializeField] AudioSource source;
    [SerializeField] NavMeshAgent agent;
    [SerializeField] BeholderWatcherAI watcher;
    [SerializeField] Health health;
    [Tooltip("呼吸ループ（湿った呼吸＋うがい＋喉のうなり）。")]
    [SerializeField] AudioClip loopClip;

    [Header("呼吸ループ")]
    [SerializeField, Range(0f, 1f)] float idleVolume = 0.3f;
    [SerializeField, Range(0f, 1f)] float alertVolume = 0.55f;
    [SerializeField, Range(0.2f, 2f)] float idlePitch = 0.92f;
    [SerializeField, Range(0.2f, 2f)] float alertPitch = 1.06f;
    [Tooltip("速さ 1 m/s あたりに上がる音程。")]
    [SerializeField, Range(0f, 0.1f)] float pitchPerSpeed = 0.012f;
    [SerializeField, Min(0.1f)] float smoothing = 4f;

    [Header("減衰")]
    [SerializeField, Min(1f)] float maxDistance = 24f;
    [SerializeField, Min(0.1f)] float minDistance = 2.5f;

    [Header("ぬめった音（不規則に）")]
    [SerializeField] AudioClip[] wetClips;
    [SerializeField] Vector2 idleWetInterval = new Vector2(3.5f, 8f);
    [SerializeField] Vector2 alertWetInterval = new Vector2(1.2f, 3.2f);
    [SerializeField, Range(0f, 1f)] float wetVolume = 0.55f;
    [SerializeField] Vector2 wetPitchRange = new Vector2(0.85f, 1.15f);

    [Header("出来事の声")]
    [SerializeField] AudioClip shriekClip;
    [SerializeField, Range(0f, 1f)] float shriekVolume = 0.95f;
    [SerializeField] AudioClip inhaleClip;
    [SerializeField, Range(0f, 1f)] float inhaleVolume = 0.6f;
    [SerializeField] AudioClip dartClip;
    [SerializeField, Range(0f, 1f)] float dartVolume = 0.7f;
    [SerializeField] AudioClip chargeCroakClip;
    [SerializeField, Range(0f, 1f)] float chargeCroakVolume = 0.5f;
    [SerializeField] AudioClip[] hurtClips;
    [SerializeField, Range(0f, 1f)] float hurtVolume = 0.8f;
    [Tooltip("連続ヒットで悲鳴が重なりすぎないように。")]
    [SerializeField, Min(0f)] float hurtCooldown = 0.18f;

    [SerializeField, Min(0.05f)] float deathFadeSeconds = 0.35f;

    AudioSource[] _voices;
    int _nextVoice;
    float _volume;
    float _pitch;
    float _nextWet;
    float _nextHurt;
    int _lastWet = -1;
    bool _dying;

    void Awake()
    {
        if (source == null) source = GetComponent<AudioSource>();
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (watcher == null) watcher = GetComponent<BeholderWatcherAI>();
        if (health == null) health = GetComponent<Health>();

        Configure(source);
        source.loop = true;
        if (loopClip != null)
            source.clip = loopClip;
        GameAudioRouter.RouteAsSfx(source);

        // 単発は体に付いて動く別の口で鳴らす。1つだと音程を変えたとき鳴っている音まで変わるので3つ回す。
        _voices = new AudioSource[3];
        for (int i = 0; i < _voices.Length; i++)
        {
            var go = new GameObject("WatcherVoice" + i);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * 1.6f;
            var v = go.AddComponent<AudioSource>();
            Configure(v);
            v.loop = false;
            GameAudioRouter.RouteAsSfx(v);
            _voices[i] = v;
        }

        _volume = 0f;
        _pitch = idlePitch;
        source.volume = 0f;
        source.pitch = _pitch;
        _nextWet = Time.time + Random.Range(idleWetInterval.x, idleWetInterval.y);
    }

    void Configure(AudioSource s)
    {
        s.playOnAwake = false;
        s.spatialBlend = 1f;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.minDistance = minDistance;
        s.maxDistance = maxDistance;
        s.dopplerLevel = 0.2f;
    }

    void OnEnable()
    {
        if (source != null && source.clip != null && !source.isPlaying)
        {
            source.time = Random.value * source.clip.length;
            source.Play();
        }
        Hook(true);
    }

    void OnDisable() => Hook(false);

    void Hook(bool on)
    {
        if (watcher != null)
        {
            watcher.Discovered -= OnDiscovered;
            watcher.DartWindup -= OnWindup;
            watcher.DartLaunched -= OnDart;
            watcher.DartLanded -= OnLanded;
            watcher.AttackStarted -= OnAttackStarted;
            watcher.Hurt -= OnHurt;
            if (on)
            {
                watcher.Discovered += OnDiscovered;
                watcher.DartWindup += OnWindup;
                watcher.DartLaunched += OnDart;
                watcher.DartLanded += OnLanded;
                watcher.AttackStarted += OnAttackStarted;
                watcher.Hurt += OnHurt;
            }
        }

        if (health != null)
        {
            health.OnDeath.RemoveListener(OnDeath);
            if (on)
                health.OnDeath.AddListener(OnDeath);
        }
    }

    void Update()
    {
        if (source == null)
            return;

        float dt = Time.deltaTime;

        if (_dying)
        {
            _volume = Mathf.MoveTowards(_volume, 0f, dt / Mathf.Max(0.05f, deathFadeSeconds));
            _pitch = Mathf.MoveTowards(_pitch, idlePitch * 0.6f, dt / Mathf.Max(0.05f, deathFadeSeconds));
            source.volume = _volume;
            source.pitch = _pitch;
            if (_volume <= 0.001f && source.isPlaying)
                source.Stop();
            return;
        }

        float speed = 0f;
        if (agent != null && agent.isActiveAndEnabled)
        {
            Vector3 v = agent.velocity;
            v.y = 0f;
            speed = v.magnitude;
        }

        bool alert = watcher != null && watcher.Mode != BeholderWatcherAI.WatcherMode.Skim;

        float targetVolume = alert ? alertVolume : idleVolume;
        float targetPitch = (alert ? alertPitch : idlePitch) + Mathf.Min(speed, 14f) * pitchPerSpeed;

        float k = 1f - Mathf.Exp(-smoothing * dt);
        _volume = Mathf.Lerp(_volume, targetVolume, k);
        _pitch = Mathf.Lerp(_pitch, targetPitch, k);
        source.volume = _volume;
        source.pitch = _pitch;

        // ぬめった音。間隔を毎回ばらつかせる。
        if (Time.time >= _nextWet)
        {
            Vector2 range = alert ? alertWetInterval : idleWetInterval;
            _nextWet = Time.time + Random.Range(range.x, Mathf.Max(range.x, range.y));
            PlayWet(wetVolume * (alert ? 1f : 0.7f));
        }
    }

    void PlayWet(float volume)
    {
        if (wetClips == null || wetClips.Length == 0)
            return;
        int i = Random.Range(0, wetClips.Length);
        if (wetClips.Length > 1 && i == _lastWet)
            i = (i + 1) % wetClips.Length;
        _lastWet = i;
        Play(wetClips[i], volume, wetPitchRange.x, wetPitchRange.y);
    }

    void Play(AudioClip clip, float volume, float pitchMin = 0.95f, float pitchMax = 1.05f)
    {
        if (clip == null || _voices == null)
            return;
        AudioSource v = _voices[_nextVoice];
        _nextVoice = (_nextVoice + 1) % _voices.Length;
        v.pitch = Random.Range(pitchMin, pitchMax);
        v.PlayOneShot(clip, volume);
    }

    // ------------------------------------------------------------------

    void OnDiscovered() => Play(shriekClip, shriekVolume, 0.96f, 1.04f);

    void OnWindup(Vector3 _) => Play(inhaleClip, inhaleVolume, 1.05f, 1.2f);

    void OnDart(Vector3 _) => Play(dartClip, dartVolume, 0.92f, 1.1f);

    void OnLanded() => PlayWet(wetVolume * 0.6f);

    void OnAttackStarted() => Play(chargeCroakClip, chargeCroakVolume, 0.9f, 1.0f);

    void OnHurt(Vector3 _, float amount)
    {
        if (Time.time < _nextHurt || hurtClips == null || hurtClips.Length == 0)
            return;
        _nextHurt = Time.time + hurtCooldown;
        Play(hurtClips[Random.Range(0, hurtClips.Length)], hurtVolume, 0.92f, 1.12f);
    }

    void OnDeath()
    {
        if (_dying)
            return;
        _dying = true;
        if (hurtClips != null && hurtClips.Length > 0)
            Play(hurtClips[Random.Range(0, hurtClips.Length)], 1f, 0.62f, 0.7f);
        if (shriekClip != null)
            Play(shriekClip, 0.55f, 0.6f, 0.66f);
    }
}
