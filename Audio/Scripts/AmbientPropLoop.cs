using UnityEngine;

/// <summary>
/// 置き物から鳴り続ける環境音（たいまつの火など）。同じ GameObject の AudioSource を鳴らす。
/// プレハブそのものに付けておく（実行時には足さない）。
///
/// <para>
/// ・置き物ごとに再生位置と音程をずらす（同じ音が揃って聞こえないように）。<br/>
/// ・演出で音を引っ込める <see cref="GameBgmController.CinematicDuck01"/> に従う。<br/>
/// ・<see cref="flicker"/> で音量を少し揺らす（火のゆらぎ）。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public sealed class AmbientPropLoop : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)] float volume = 0.5f;
    [SerializeField, Range(0f, 0.3f), Tooltip("置き物ごとの音程のばらつき")]
    float pitchJitter = 0.06f;
    [SerializeField, Range(0f, 1f), Tooltip("音量のゆらぎの深さ")]
    float flicker = 0.25f;
    [SerializeField, Min(0.01f)] float flickerSpeed = 1.7f;
    [SerializeField, Min(0f), Tooltip("聞こえる距離（AudioSource の最大距離）＋これ以内に聞き手が来たら鳴らし、出たら止める")]
    float playPadding = 4f;

    AudioSource _src;
    float _phase;
    float _kindMul = 1f;

    /// <summary>壁のクリスタル（松明の代わりの光る石）のうなり音の倍率（2026-11-14 本人「光る松明代わりの石の音がうるさい」→ 0.3）。</summary>
    public static float CrystalHumVolumeMul = 0.3f;

    void Awake()
    {
        _src = GetComponent<AudioSource>();
        _src.playOnAwake = false;
        _src.loop = true;
        // 置き物の環境音は、同時に鳴らせる数が足りないときに先に譲る（戦闘の音を消さないように。2026-11-06）
        _src.priority = 220;
        GameAudioRouter.RouteAsBgmIfUnset(_src);
        if (_src.clip != null && _src.clip.name.Contains("Crystal_Hum")) _kindMul = CrystalHumVolumeMul;
    }

    void OnEnable()
    {
        if (_src == null || _src.clip == null)
            return;
        _phase = Random.Range(0f, 100f);
        _src.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
        _src.volume = 0f;
        // 鳴らすかどうかは Update で聞き手との距離を見て決める（2026-11-09）
        _nextCheck = 0f;
        _inRange = false;
    }

    // ── 近くの置き物だけ鳴らす（2026-11-09）──
    // 以前は層を作った瞬間に層じゅうの松明が一斉に鳴り始め（音量 0 でも再生は続く）、
    // 同時に鳴らせる数（512）を超えて「Ran out of virtual channels」が出続けていた。
    // 普通のゲームと同じく、聞こえる距離に入ったら鳴らし、出たら止める。
    static Transform s_listener;
    static float s_nextFind;
    float _nextCheck;
    bool _inRange;

    static Transform Listener()
    {
        if ((s_listener == null || !s_listener.gameObject.activeInHierarchy) && Time.unscaledTime >= s_nextFind)
        {
            s_nextFind = Time.unscaledTime + 1f;
            var l = FindAnyObjectByType<AudioListener>();
            s_listener = l != null ? l.transform : null;
        }
        return s_listener;
    }

    void OnDisable()
    {
        if (_src != null && _src.isPlaying)
            _src.Stop();
    }

    float _retryAt;

    void Update()
    {
        if (_src == null)
            return;
        if (_src.clip == null)
            return;
        if (Time.unscaledTime >= _nextCheck)
        {
            _nextCheck = Time.unscaledTime + 0.4f + Random.Range(0f, 0.2f);
            Transform lis = Listener();
            float r = _src.maxDistance + playPadding;
            _inRange = lis != null && (lis.position - transform.position).sqrMagnitude < r * r;
            if (!_inRange && _src.isPlaying)
                _src.Stop();
        }
        if (!_inRange)
            return;
        // 聞こえる距離の中なのに止まっている（鳴らし始め、または同時に鳴らせる数を超えて捨てられた）→ 鳴らし直す
        if (!_src.isPlaying && Time.unscaledTime >= _retryAt)
        {
            _retryAt = Time.unscaledTime + 1f + Random.Range(0f, 0.5f);
            _src.time = Random.Range(0f, Mathf.Max(0f, _src.clip.length - 0.5f));
            _src.volume = 0f;
            _src.Play();
        }
        float wobble = 1f - flicker * Mathf.PerlinNoise(Time.unscaledTime * flickerSpeed + _phase, _phase);
        float duck = Mathf.Clamp01(GameBgmController.CinematicDuck01) * Mathf.Clamp01(GameBgmController.FloorSilence01)
                     * GameBgmController.AmbienceCombatDuck01;   // 戦闘中は下げる（2026-11-06）
        float target = volume * wobble * duck * _kindMul;
        _src.volume = Mathf.MoveTowards(_src.volume, target, Time.unscaledDeltaTime * 1.5f);
    }
}
