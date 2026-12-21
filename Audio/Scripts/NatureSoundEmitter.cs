using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 音を出す自然物（木・茂み）。プレハブそのものに付けておく（実行時に足さない）。
///
/// <para>
/// ・子の <see cref="loopSource"/>（プレハブに置いた AudioSource）で葉擦れをその場で鳴らす。<br/>
/// ・葉擦れの強さは「風がどれだけ当たっているか」（<see cref="WindOpening.ExposureAt"/>）で決まる。
///   壁の裂け目から遠く、風の届かない木はほとんど鳴らない。<br/>
/// ・<see cref="DungeonAmbienceController"/> が木の葉の揺れ・枝の音をここから鳴らす。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class NatureSoundEmitter : MonoBehaviour
{
    public enum Kind
    {
        Tree = 0,
        Bush = 1,
    }

    static readonly List<NatureSoundEmitter> s_all = new List<NatureSoundEmitter>(64);

    /// <summary>いま有効な自然の音源すべて。</summary>
    public static IReadOnlyList<NatureSoundEmitter> All => s_all;

    [SerializeField] Kind kind = Kind.Tree;

    [Header("葉擦れのループ（プレハブの子に置いた AudioSource）")]
    [SerializeField] AudioSource loopSource;
    [SerializeField, Range(0f, 1f)] float rustleVolume = 0.6f;

    [Tooltip("風がまったく当たらないときの音量の割合。0 なら無風で完全に黙る")]
    [SerializeField, Range(0f, 1f)] float stillAirFloor = 0.08f;

    [Header("木の葉・枝の単発音を鳴らす高さ")]
    [SerializeField, Tooltip("見た目の高さに対する割合。木なら枝葉のあたり、茂みなら上面")]
    [Range(0f, 1.2f)] float soundHeight01 = 0.72f;

    float _height = 2f;
    float _phase;
    float _windExposure;

    public Kind EmitterKind => kind;

    /// <summary>この木に当たっている風の強さ 0..1。</summary>
    public float WindExposure => _windExposure;

    /// <summary>単発音を鳴らす位置（枝葉のあたり）。</summary>
    public Vector3 SoundPoint => transform.position + Vector3.up * (_height * soundHeight01);

    void OnEnable()
    {
        if (!s_all.Contains(this))
            s_all.Add(this);
        _phase = Random.Range(0f, 100f);
        MeasureHeight();

        if (loopSource == null)
        {
            Debug.LogWarning($"[NatureSoundEmitter] {name}: loopSource が未設定です（プレハブの子 RustleSource を割り当ててください）", this);
            return;
        }

        GameAudioRouter.RouteAsBgmIfUnset(loopSource);
        loopSource.volume = 0f;
        if (loopSource.clip != null && !loopSource.isPlaying)
        {
            loopSource.time = Random.Range(0f, Mathf.Max(0f, loopSource.clip.length - 0.5f));
            loopSource.pitch = Random.Range(0.92f, 1.08f);
            loopSource.Play();
        }
    }

    void OnDisable()
    {
        s_all.Remove(this);
        if (loopSource != null && loopSource.isPlaying)
            loopSource.Stop();
    }

    void Update()
    {
        // 風の当たり具合は重くないが毎フレームは要らない
        if (Time.frameCount % 15 == (GetInstanceID() & 15) % 15)
            _windExposure = WindOpening.ExposureAt(SoundPoint);

        if (loopSource == null || loopSource.clip == null)
            return;

        // 自然モードのときだけ鳴らす。洞窟モードでは木は黙る
        DungeonAmbienceController amb = DungeonAmbienceController.Instance;
        bool natureMode = amb == null || amb.Mode == DungeonAmbienceController.AmbienceMode.Nature;

        // 風の強さ（裂け目からの距離）× 突風の揺らぎ。木ごとに位相をずらす
        float t = Time.unscaledTime * 0.23f + _phase;
        float gust = Mathf.Lerp(0.45f, 1.1f, Mathf.PerlinNoise(t, _phase * 0.37f));
        float wind = Mathf.Lerp(stillAirFloor, 1f, _windExposure) * gust;
        float duck = Mathf.Clamp01(GameBgmController.CinematicDuck01) * Mathf.Clamp01(GameBgmController.FloorSilence01);
        float target = natureMode ? rustleVolume * wind * duck : 0f;
        loopSource.volume = Mathf.MoveTowards(loopSource.volume, target, Time.unscaledDeltaTime * 0.5f);

        if (loopSource.volume > 0.0005f && !loopSource.isPlaying)
            loopSource.Play();
    }

    void MeasureHeight()
    {
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        if (rs.Length == 0)
            return;
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++)
            b.Encapsulate(rs[i].bounds);
        _height = Mathf.Max(0.5f, b.max.y - transform.position.y);
    }
}
