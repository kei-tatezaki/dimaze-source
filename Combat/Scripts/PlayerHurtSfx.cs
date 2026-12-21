using UnityEngine;

/// <summary>
/// プレイヤーが攻撃を食らったときの音（ドスッ／ドゴォッ）。
///
/// <see cref="PlayerHitImpact"/> がヒットストップを掛けた瞬間に 1 回だけ鳴らす。
/// ・毒などの継続ダメージ、無敵・パリィで弾いた接触では鳴らない（PlayerHitImpact と同じ線引き）
/// ・同じ一撃の二重報告や多段ヒットは PlayerHitImpact 側で間引かれている
/// 重さ（最大 HP に対する割合）で軽い音と重い音を出し分け、とどめは必ず重い音。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerHurtSfx : MonoBehaviour
{
    [Header("軽い被弾（ドスッ）")]
    [SerializeField] AudioClip[] lightClips;
    [SerializeField, Range(0f, 2f)] float lightVolume = 0.85f;

    [Header("重い被弾（ドゴォッ）")]
    [SerializeField] AudioClip[] heavyClips;
    [SerializeField, Range(0f, 2f)] float heavyVolume = 1.0f;

    [Tooltip("重さ（0-1）がこれ以上なら重い音。PlayerHitImpact.HeavyHitFraction で 1 になる。")]
    [SerializeField, Range(0f, 1f)] float heavyThreshold = 0.55f;

    [Tooltip("重さに応じて音程を下げる幅。重いほど低く太く聞こえる。")]
    [SerializeField, Range(0f, 0.3f)] float heavyPitchDrop = 0.08f;

    [SerializeField, Range(0f, 0.2f)] float pitchJitter = 0.05f;

    int _lastLight = -1;
    int _lastHeavy = -1;

    static PlayerHurtSfx s_instance;

    void OnEnable()
    {
        s_instance = this;
        PlayerHitImpact.Played -= HandlePlayed;
        PlayerHitImpact.Played += HandlePlayed;
    }

    void OnDisable()
    {
        if (s_instance == this) s_instance = null;
        PlayerHitImpact.Played -= HandlePlayed;
    }

    /// <summary>軽い被弾音を 1 回だけ鳴らす（火傷の刻みなど、ヒットの手応えを出さない痛み用。2026-11-16）。</summary>
    public static void PlayLightOnce(float volumeScale = 1f)
    {
        if (s_instance == null) return;
        AudioClip clip = Pick(s_instance.lightClips, ref s_instance._lastLight);
        if (clip == null) return;
        GameSfx.Play2D(clip, s_instance.lightVolume * volumeScale, 1.05f + Random.Range(-s_instance.pitchJitter, s_instance.pitchJitter));
    }

    void HandlePlayed(Vector3 victimPosition, float heavy01, bool lethal)
    {
        bool heavy = lethal || heavy01 >= heavyThreshold;
        AudioClip clip = heavy ? Pick(heavyClips, ref _lastHeavy) : Pick(lightClips, ref _lastLight);
        if (clip == null)
            return;

        float volume = heavy
            ? heavyVolume
            : Mathf.Lerp(lightVolume * 0.8f, lightVolume, Mathf.Clamp01(heavy01 / Mathf.Max(0.01f, heavyThreshold)));
        float pitch = 1f - heavyPitchDrop * Mathf.Clamp01(heavy01) + Random.Range(-pitchJitter, pitchJitter);

        // 自分の体に紐づく音なので距離減衰なし（2D）。
        GameSfx.Play2D(clip, volume, pitch);
    }

    /// <summary>同じ音が 2 回続かないように選ぶ。</summary>
    static AudioClip Pick(AudioClip[] clips, ref int last)
    {
        if (clips == null || clips.Length == 0)
            return null;
        if (clips.Length == 1)
            return clips[0];

        int i = Random.Range(0, clips.Length - 1);
        if (last >= 0 && i >= last)
            i++;
        last = i;
        return clips[i];
    }
}
