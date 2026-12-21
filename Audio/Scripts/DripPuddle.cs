using UnityEngine;

/// <summary>
/// 水たまりに天井から水滴が落ちる（P_Puddle に付けておく）。
/// 2.2〜6.5 秒ごとに 1 滴: 波紋のパーティクルを 1 つ出し、洞窟の水滴音を 1 つ鳴らす。
/// AudioListener（主人公）から activeDistance 以内のときだけ動く。
///
/// 2026-10-01: SSD 破損で中身が 0 バイトになったため、設計メモ（dungeon_ambience_0930.md）と
/// AmbientPropsBuilder の設定項目（audioSource / ripple / clips）から作り直した版。
/// </summary>
[DisallowMultipleComponent]
public sealed class DripPuddle : MonoBehaviour
{
    [SerializeField] AudioSource audioSource;
    [SerializeField] ParticleSystem ripple;
    [SerializeField] AudioClip[] clips;
    [SerializeField] Vector2 interval = new Vector2(2.2f, 6.5f);
    [SerializeField] Vector2 volume = new Vector2(0.35f, 0.7f);
    [SerializeField] Vector2 pitch = new Vector2(0.9f, 1.12f);
    [Tooltip("波紋が出る範囲（水たまりの中心からの半径 m。拡大率も掛かる）")]
    [SerializeField, Min(0f)] float rippleRadius = 0.45f;
    [SerializeField, Min(1f)] float activeDistance = 20f;

    float _next;
    static AudioListener s_listener;

    void OnEnable()
    {
        _next = Time.time + Random.Range(0f, interval.y);
    }

    void Update()
    {
        if (Time.time < _next)
            return;
        _next = Time.time + Random.Range(interval.x, interval.y);

        if (!ListenerNear())
            return;

        Drip();
    }

    void Drip()
    {
        if (ripple != null)
        {
            Vector2 c = Random.insideUnitCircle * rippleRadius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
            var ep = new ParticleSystem.EmitParams
            {
                position = transform.position + new Vector3(c.x, 0.01f, c.y),
                applyShapeToPosition = false,
            };
            ripple.Emit(ep, 1);
        }

        if (audioSource != null && clips != null && clips.Length > 0)
        {
            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip != null)
            {
                GameAudioRouter.RouteAsBgmIfUnset(audioSource);
                audioSource.pitch = Random.Range(pitch.x, pitch.y);
                audioSource.PlayOneShot(clip, Random.Range(volume.x, volume.y) * Mathf.Clamp01(GameBgmController.CinematicDuck01));
            }
        }
    }

    bool ListenerNear()
    {
        if (s_listener == null || !s_listener.isActiveAndEnabled)
            s_listener = FindFirstObjectByType<AudioListener>();
        if (s_listener == null)
            return true;
        return (s_listener.transform.position - transform.position).sqrMagnitude <= activeDistance * activeDistance;
    }
}
