using UnityEngine;

/// <summary>
/// 主人公・敵の足音（床の種類つき）。プレハブに最初から付けておく（実行時に AddComponent しない）。
/// 付与は Tools > Audio > Footsteps > Setup Prefabs（EnemyFootstepSetup）。
///
/// 1 歩 = その体の踏みしめ（clips）＋ 床の音（FootstepSurfaceZone.Resolve で 水 ＞ 草 ＞ 岩）。
/// きっかけは 2 つ:
///   - 外から PlayFootstep()（アニメーションイベント・つま先の実測）
///   - 歩いた距離（歩幅。遅いと slowStrideScale 倍、fullStrengthSpeed で strideLength）
///     外から呼ばれてから externalHoldSeconds の間は歩幅方式を止めるので二重に鳴らない
/// 鳴らさない: 宙に浮いている間（足元 groundCheckDistance に床なし）、maxSpeed 超え（回避・吹き飛び）、
///             minSpeed 未満、ワープ（1 フレームで teleportDistance 超え）。演出中（timeScale 低下）は cinematicVolumeScale 倍。
///
/// 2026-10-02: SSD 破損でファイルが失われたため、設計メモ（dungeon_ambience_0930.md）と
/// EnemyFootstepSetup の設定項目から作り直した版。
/// </summary>
[DisallowMultipleComponent]
public sealed class CharacterFootsteps : MonoBehaviour
{
    [Header("音")]
    [Tooltip("鳴らす AudioSource（敵は子の FootstepSource、主人公は FootstepAudio）")]
    [SerializeField] AudioSource source;
    [Tooltip("その体の踏みしめ")]
    [SerializeField] AudioClip[] clips;
    [Tooltip("床ごとの重ね方（Audio/Sound/Footsteps/FootstepSurfaces.asset）")]
    [SerializeField] FootstepSurfaceBank surfaces;
    [Tooltip("床の音の大きさを体の大きさで増減（クモ 0.45、キノコ 0.6、ゴロツキ 1.2、ゴロツキ主 1.6 など）")]
    [SerializeField, Min(0f)] float surfaceOverlayScale = 1f;
    [Tooltip("音量（遅いとき x 〜 fullStrengthSpeed で y）")]
    [SerializeField] Vector2 volume = new Vector2(0.35f, 0.8f);
    [SerializeField] Vector2 pitch = new Vector2(0.94f, 1.06f);

    [Header("歩幅方式")]
    [Tooltip("OFF: 歩いた距離では鳴らさない（AnimSyncedFootsteps などアニメに合わせて外から鳴らす敵）。")]
    [SerializeField] bool useDistanceStride = true;
    [SerializeField, Min(0.05f)] float strideLength = 1.3f;
    [Tooltip("遅いときの歩幅の倍率（速さ 0 でこの倍率、fullStrengthSpeed で 1）")]
    [SerializeField, Range(0.1f, 1f)] float slowStrideScale = 1f;
    [SerializeField, Min(0.1f)] float fullStrengthSpeed = 3f;
    [Tooltip("これより遅いと鳴らさない（その場の揺れなど）")]
    [SerializeField, Min(0f)] float minSpeed = 0.25f;
    [Tooltip("これより速いと鳴らさない（回避・吹き飛び）。0 なら制限なし")]
    [SerializeField, Min(0f)] float maxSpeed = 0f;
    [Tooltip("外から PlayFootstep が呼ばれてから、歩幅方式を止めておく秒数")]
    [SerializeField, Min(0f)] float externalHoldSeconds = 1.5f;

    [Header("鳴らさない条件")]
    [SerializeField, Min(0.05f)] float groundCheckDistance = 0.45f;
    [SerializeField] LayerMask groundMask = ~0;
    [SerializeField, Min(0.1f)] float teleportDistance = 3f;
    [SerializeField, Range(0f, 1f)] float cinematicVolumeScale = 0.35f;

    Vector3 _lastPos;
    float _distanceAccum;
    float _lastExternalTime = -999f;
    float _speed;

    /// <summary>いまの水平の速さ（m/秒）。</summary>
    public float CurrentSpeed => _speed;
    public bool UseDistanceStride { get => useDistanceStride; set => useDistanceStride = value; }

    void Awake()
    {
        if (source == null)
        {
            Transform t = transform.Find("FootstepSource") ?? transform.Find("FootstepAudio");
            if (t != null)
                source = t.GetComponent<AudioSource>();
        }
        if (source != null)
            GameAudioRouter.RouteAsSfxIfUnset(source);
    }

    void OnEnable()
    {
        _lastPos = transform.position;
        _distanceAccum = 0f;
    }

    void Update()
    {
        Vector3 pos = transform.position;
        Vector3 delta = pos - _lastPos;
        delta.y = 0f;
        _lastPos = pos;

        float dist = delta.magnitude;
        if (dist > teleportDistance)
        {
            _distanceAccum = 0f;
            return;
        }

        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        _speed = dist / dt;

        if (!useDistanceStride)
            return;

        if (Time.time - _lastExternalTime < externalHoldSeconds)
        {
            _distanceAccum = 0f;
            return;
        }
        if (_speed < minSpeed || TooFast() || !IsGrounded())
            return;

        _distanceAccum += dist;
        float t01 = Mathf.Clamp01(_speed / fullStrengthSpeed);
        float stride = strideLength * Mathf.Lerp(slowStrideScale, 1f, t01);
        if (_distanceAccum >= stride)
        {
            _distanceAccum = 0f;
            PlayInternal(Mathf.Lerp(volume.x, volume.y, t01));
        }
    }

    /// <summary>外（アニメーションイベントなど）から 1 歩鳴らす。volumeScale は歩き 0.3／走り 1 など。</summary>
    public void PlayFootstep(float volumeScale = 1f)
    {
        _lastExternalTime = Time.time;
        if (TooFast() || !IsGrounded())
            return;
        PlayInternal(volume.y * volumeScale);
    }

    bool TooFast() => maxSpeed > 0f && _speed > maxSpeed;

    void PlayInternal(float v)
    {
        if (source == null)
            return;
        if (Time.timeScale < 0.5f)
            v *= cinematicVolumeScale;
        if (v <= 0.001f)
            return;

        FootstepSurfaceKind kind = FootstepSurfaceZone.Resolve(transform.position);
        FootstepSurfaceBank.Surface surf = surfaces != null ? surfaces.Get(kind) : null;
        float baseVol = surf != null ? surf.baseVolume : 1f;

        source.pitch = Random.Range(pitch.x, pitch.y);

        AudioClip step = Pick(clips);
        if (step != null && baseVol > 0f)
            source.PlayOneShot(step, v * baseVol);

        if (surf != null && surf.overlayClips != null && surf.overlayClips.Length > 0)
        {
            AudioClip overlay = Pick(surf.overlayClips);
            if (overlay != null)
                source.PlayOneShot(overlay, v * surf.overlayVolume * surfaceOverlayScale);
        }
    }

    bool IsGrounded()
    {
        Vector3 origin = transform.position + Vector3.up * 0.1f;
        return Physics.Raycast(origin, Vector3.down, groundCheckDistance + 0.1f, groundMask, QueryTriggerInteraction.Ignore);
    }

    static AudioClip Pick(AudioClip[] list)
    {
        if (list == null || list.Length == 0)
            return null;
        return list[Random.Range(0, list.Length)];
    }
}
