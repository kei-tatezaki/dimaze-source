using UnityEngine;

/// <summary>
/// 浮いている敵（ウィザード・見張り）の移動音（2026-10-03）。
/// 足音の代わりに、ずっと鳴っている低いうなり（loop）を速さに合わせて大きく・高くし、
/// 速く動いているときは時々はためき（flutter：ローブ・翼）を重ねる。
/// </summary>
[DisallowMultipleComponent]
public sealed class HoverMovementSound : MonoBehaviour
{
    [Header("うなり（ループ）")]
    [SerializeField] AudioClip loopClip;
    [Tooltip("止まっているとき／fullSpeed で動いているときの音量。")]
    [SerializeField] Vector2 loopVolume = new(0.05f, 0.3f);
    [SerializeField] Vector2 loopPitch = new(0.9f, 1.12f);
    [SerializeField, Min(0.1f)] float fullSpeed = 3.5f;
    [Tooltip("音量・高さの追従の速さ（大きいほどすぐ変わる）。")]
    [SerializeField, Min(0.1f)] float response = 4f;

    [Header("はためき（ワンショット）")]
    [SerializeField] AudioClip[] flutterClips;
    [SerializeField, Range(0f, 1f)] float flutterVolume = 0.35f;
    [Tooltip("fullSpeed のときのはためきの間隔（秒）。遅いほど間が開き、minSpeed 未満では鳴らない。")]
    [SerializeField, Min(0.1f)] float flutterIntervalAtFullSpeed = 0.55f;
    [SerializeField, Min(0f)] float flutterMinSpeed = 0.8f;

    [Header("聞こえる距離")]
    [SerializeField, Min(1f)] float maxDistance = 18f;

    AudioSource _loop;
    AudioSource _oneShot;
    Vector3 _lastPos;
    float _speedSmoothed;
    float _nextFlutter;
    Health _health;

    void Awake()
    {
        _health = GetComponent<Health>();
        _loop = CreateSource("HoverLoopAudio");
        _loop.loop = true;
        _loop.clip = loopClip;
        _oneShot = CreateSource("HoverFlutterAudio");
    }

    AudioSource CreateSource(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.2f;
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 1.5f;
        src.maxDistance = maxDistance;
        src.dopplerLevel = 0f;
        GameAudioRouter.RouteAsSfxIfUnset(src);
        return src;
    }

    void OnEnable()
    {
        _lastPos = transform.position;
        if (_loop != null && loopClip != null)
        {
            _loop.time = Random.Range(0f, Mathf.Max(0f, loopClip.length - 0.05f));
            _loop.volume = 0f;
            _loop.Play();
        }
    }

    void OnDisable()
    {
        if (_loop != null)
            _loop.Stop();
    }

    void Update()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 pos = transform.position;
        Vector3 d = pos - _lastPos; d.y *= 0.5f;
        _lastPos = pos;
        float speed = d.magnitude / dt;
        if (speed > 20f) speed = 0f; // 転移
        _speedSmoothed = Mathf.Lerp(_speedSmoothed, speed, 1f - Mathf.Exp(-response * dt));

        bool dead = _health != null && _health.IsDead;
        float t = Mathf.Clamp01(_speedSmoothed / fullSpeed);
        if (_loop != null && loopClip != null)
        {
            float targetVol = dead ? 0f : Mathf.Lerp(loopVolume.x, loopVolume.y, t);
            if (Time.timeScale < 0.5f) targetVol *= 0.4f;
            _loop.volume = Mathf.MoveTowards(_loop.volume, targetVol, dt * 1.5f);
            _loop.pitch = Mathf.Lerp(loopPitch.x, loopPitch.y, t);
        }

        if (dead || flutterClips == null || flutterClips.Length == 0 || _speedSmoothed < flutterMinSpeed)
            return;
        if (Time.time < _nextFlutter)
            return;

        AudioClip c = flutterClips[Random.Range(0, flutterClips.Length)];
        if (c != null)
        {
            _oneShot.pitch = Random.Range(0.92f, 1.08f);
            _oneShot.PlayOneShot(c, flutterVolume * Mathf.Lerp(0.5f, 1f, t));
        }
        float interval = flutterIntervalAtFullSpeed / Mathf.Max(0.25f, t);
        _nextFlutter = Time.time + interval * Random.Range(0.85f, 1.2f);
    }
}
