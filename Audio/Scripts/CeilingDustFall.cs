using UnityEngine;

/// <summary>
/// 天井からこぼれる砂と小石（1 回分）。プレハブそのものに付けておく。
/// 出たら子のパーティクルを流し、<see cref="clips"/> から 1 つ鳴らして、終わったら自分を消す。
/// 出す側は <see cref="DungeonCeilingDust"/>。
/// </summary>
[DisallowMultipleComponent]
public sealed class CeilingDustFall : MonoBehaviour
{
    [SerializeField] AudioSource audioSource;
    [SerializeField] AudioClip[] clips;
    [SerializeField] Vector2 volume = new Vector2(0.45f, 0.75f);
    [SerializeField] Vector2 pitch = new Vector2(0.85f, 1.1f);
    [SerializeField, Min(0.5f)] float lifetime = 6f;

    float _dieAt;

    void OnEnable()
    {
        foreach (var ps in GetComponentsInChildren<ParticleSystem>())
            ps.Play(true);

        if (audioSource != null && clips != null && clips.Length > 0)
        {
            AudioClip c = clips[Random.Range(0, clips.Length)];
            if (c != null)
            {
                GameAudioRouter.RouteAsBgmIfUnset(audioSource);
                audioSource.pitch = Random.Range(pitch.x, pitch.y);
                audioSource.PlayOneShot(c, Random.Range(volume.x, volume.y) * Mathf.Clamp01(GameBgmController.CinematicDuck01));
            }
        }

        _dieAt = Time.unscaledTime + lifetime;
    }

    void Update()
    {
        // Destroy の遅延は timeScale に従う（ポーズ中に溜まる）ので実時間で片付ける
        if (Time.unscaledTime >= _dieAt)
            Destroy(gameObject);
    }
}
