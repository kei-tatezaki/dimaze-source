using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 風の入口（壁の裂け目）。プレハブそのものに付けておく。
///
/// <para>
/// ・子の <see cref="windSource"/>（プレハブに置いた AudioSource）で、裂け目を抜ける風の音を鳴らす。<br/>
/// ・<see cref="ExposureAt"/> で「その場所にどれだけ風が当たるか」を返す。
///   木・茂みの葉擦れ（<see cref="NatureSoundEmitter"/>）はこれを見て鳴る強さを決める。
///   裂け目と木の間が壁で遮られていれば、風は届かない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class WindOpening : MonoBehaviour
{
    static readonly List<WindOpening> s_all = new List<WindOpening>(16);

    public static IReadOnlyList<WindOpening> All => s_all;

    [Header("風が届く範囲")]
    [SerializeField, Min(0.5f), Tooltip("この距離までは風が最大")]
    float innerRadius = 4f;
    [SerializeField, Min(1f), Tooltip("この距離で風が 0 になる")]
    float outerRadius = 18f;
    [SerializeField, Range(0f, 1f)] float strength = 1f;
    [SerializeField, Tooltip("風の吹き出す向き（ローカル +Z が部屋の内側）。正面ほど遠くまで届く")]
    bool directional = true;

    [Header("音（プレハブの子に置いた AudioSource）")]
    [SerializeField] AudioSource windSource;
    [SerializeField, Range(0f, 1f)] float windVolume = 0.55f;

    [Header("遮り判定")]
    [SerializeField] LayerMask occluderMask = 1; // Default（壁・柱）
    [SerializeField, Range(0f, 1f), Tooltip("壁越しのときに残る割合")]
    float occludedFactor = 0f;

    float _phase;

    /// <summary>風の出口（裂け目の中心）。</summary>
    public Vector3 Origin => transform.position;

    void OnEnable()
    {
        if (!s_all.Contains(this))
            s_all.Add(this);
        _phase = Random.Range(0f, 100f);

        if (windSource == null)
        {
            Debug.LogWarning($"[WindOpening] {name}: windSource が未設定です（プレハブの子 WindSource を割り当ててください）", this);
            return;
        }

        GameAudioRouter.RouteAsBgmIfUnset(windSource);
        windSource.volume = 0f;
        if (windSource.clip != null && !windSource.isPlaying)
        {
            windSource.time = Random.Range(0f, Mathf.Max(0f, windSource.clip.length - 0.5f));
            windSource.Play();
        }
    }

    void OnDisable()
    {
        s_all.Remove(this);
        if (windSource != null && windSource.isPlaying)
            windSource.Stop();
    }

    void Update()
    {
        if (windSource == null || windSource.clip == null)
            return;

        DungeonAmbienceController amb = DungeonAmbienceController.Instance;
        bool natureMode = amb == null || amb.Mode == DungeonAmbienceController.AmbienceMode.Nature;

        // 突風。裂け目ごとに位相をずらす
        float t = Time.unscaledTime * 0.11f + _phase;
        float gust = Mathf.Lerp(0.55f, 1.15f, Mathf.PerlinNoise(t, _phase * 0.21f));
        float duck = Mathf.Clamp01(GameBgmController.CinematicDuck01) * GameBgmController.AmbienceCombatDuck01;   // 戦闘中は下げる（2026-11-06）
        float target = natureMode ? windVolume * strength * gust * duck : 0f;
        windSource.volume = Mathf.MoveTowards(windSource.volume, target, Time.unscaledDeltaTime * 0.4f);
        windSource.pitch = Mathf.Lerp(0.92f, 1.06f, Mathf.InverseLerp(0.55f, 1.15f, gust));
    }

    /// <summary>この裂け目から <paramref name="point"/> に届く風 0..1。</summary>
    public float ExposureFrom(Vector3 point)
    {
        Vector3 d = point - Origin;
        float dist = d.magnitude;
        float reach = outerRadius;
        if (directional && dist > 0.01f)
        {
            // 正面（部屋の内側）は遠くまで、横・後ろは近くまで
            float facing = Vector3.Dot(transform.forward, d / dist);
            reach *= Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(facing * 0.5f + 0.5f));
        }

        if (dist >= reach)
            return 0f;

        float e = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(innerRadius, reach, dist));
        e *= strength;

        if (occludedFactor < 1f && dist > 0.5f)
        {
            // 裂け目の壁そのもの・相手の木の幹に当たらないよう、両端を少し詰める
            Vector3 from = Origin + transform.forward * 0.4f;
            Vector3 to = point - d / dist * 0.8f;
            if (Physics.Linecast(from, to, occluderMask, QueryTriggerInteraction.Ignore))
                e *= occludedFactor;
        }

        return e;
    }

    /// <summary>すべての裂け目から <paramref name="point"/> に届く風 0..1（強い方を取る）。</summary>
    public static float ExposureAt(Vector3 point)
    {
        float best = 0f;
        for (int i = 0; i < s_all.Count; i++)
        {
            WindOpening w = s_all[i];
            if (w == null)
                continue;
            float e = w.ExposureFrom(point);
            if (e > best)
                best = e;
        }
        return best;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.6f, 0.9f, 1f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, innerRadius);
        Gizmos.color = new Color(0.6f, 0.9f, 1f, 0.25f);
        Gizmos.DrawWireSphere(transform.position, outerRadius);
        Gizmos.DrawRay(transform.position, transform.forward * 3f);
    }
}
