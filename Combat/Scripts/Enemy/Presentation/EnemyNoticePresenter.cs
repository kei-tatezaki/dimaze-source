using UnityEngine;

/// <summary>
/// 敵がプレイヤーに気づいた瞬間、頭上に「!」＋SE を出す。
///
/// 「気づく＝敵対」。中立の敵はそもそも気づかないので演出も出ない。
/// 攻撃されて中立→敵対に転じた個体は、その瞬間に EnemyStance が敵対＋アグロ状態になるため
/// 同じ NoticedPlayer が立ち上がる。つまり演出は1種類でよい。
///
/// EnemyStance と同じ GameObject に付けるだけで動く。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyStance))]
public class EnemyNoticePresenter : MonoBehaviour
{
    [Header("参照（空なら自動取得）")]
    [SerializeField] EnemyStance stance;
    [Tooltip("「!」を出す位置。空なら本体の頭上（headHeight）に出す。")]
    [SerializeField] Transform markAnchor;

    [Header("表示")]
    [SerializeField, Min(0f)] float headHeight = 1.6f;
    [SerializeField, Min(0.1f)] float markSize = 0.55f;
    [Tooltip("「!」の色。")]
    [SerializeField] Color noticeColor = new Color(1f, 0.24f, 0.2f, 1f);
    [Tooltip("連続して「!」が出ないようにする最小間隔（秒）。")]
    [SerializeField, Min(0f)] float markCooldownSeconds = 2.5f;

    [Header("SE")]
    [SerializeField] bool enableSfx = true;
    [SerializeField] AudioClip noticeClip;
    [SerializeField, Range(0f, 1f)] float sfxVolume = 0.75f;
    [Tooltip("同じ音の連発を避けるためのピッチ揺らし幅。")]
    [SerializeField, Range(0.7f, 1.3f)] float sfxPitchMin = 0.94f;
    [SerializeField, Range(0.7f, 1.3f)] float sfxPitchMax = 1.08f;
    [Tooltip("この距離より遠い敵の SE は鳴らさない。0 で距離制限なし。")]
    [SerializeField, Min(0f)] float sfxMaxDistance = 24f;
    [Tooltip("同時に大量が気づいたとき音が重なって割れないよう、全体でこの秒数だけ間隔を空ける。")]
    [SerializeField, Min(0f)] float globalSfxSpacingSeconds = 0.09f;

    static float _globalNextSfxAllowedTime = float.NegativeInfinity;

    float _nextMarkAllowedTime = float.NegativeInfinity;

    void Awake()
    {
        if (stance == null)
            stance = GetComponent<EnemyStance>();
    }

    void OnEnable()
    {
        if (stance != null)
            stance.NoticedPlayer += HandleNoticed;
    }

    void OnDisable()
    {
        if (stance != null)
            stance.NoticedPlayer -= HandleNoticed;
    }

    void HandleNoticed(EnemyStance _)
    {
        if (Time.time < _nextMarkAllowedTime)
            return;
        _nextMarkAllowedTime = Time.time + markCooldownSeconds;

        Vector3 pos = markAnchor != null
            ? markAnchor.position
            : transform.position + Vector3.up * headHeight;

        EnemyNoticeMark.Spawn(
            markAnchor != null ? markAnchor : transform,
            pos,
            noticeColor,
            markSize);

        TryPlaySfx(pos);
    }

    void TryPlaySfx(Vector3 worldPosition)
    {
        if (!enableSfx || noticeClip == null)
            return;

        if (sfxMaxDistance > 0.01f)
        {
            Camera cam = Camera.main;
            Vector3 listener = cam != null ? cam.transform.position : worldPosition;
            if ((listener - worldPosition).sqrMagnitude > sfxMaxDistance * sfxMaxDistance)
                return;
        }

        // 群れが一斉に気づいたときに同じ音が積み重なって割れるのを防ぐ。
        if (Time.unscaledTime < _globalNextSfxAllowedTime)
            return;
        _globalNextSfxAllowedTime = Time.unscaledTime + globalSfxSpacingSeconds;

        float pitch = Random.Range(Mathf.Min(sfxPitchMin, sfxPitchMax), Mathf.Max(sfxPitchMin, sfxPitchMax));

        var go = new GameObject("EnemyNoticeSfx");
        go.transform.position = worldPosition;
        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = noticeClip;
        src.volume = sfxVolume;
        src.pitch = pitch;
        src.spatialBlend = 1f;
        src.minDistance = 4f;
        src.maxDistance = Mathf.Max(8f, sfxMaxDistance);
        src.rolloffMode = AudioRolloffMode.Linear;
        src.Play();
        Destroy(go, noticeClip.length / Mathf.Max(0.1f, pitch) + 0.2f);
    }
}
