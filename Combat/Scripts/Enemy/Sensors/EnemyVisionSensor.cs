using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 水平視野＋距離＋遮蔽でプレイヤーが「今見えているか」を判定。
/// NavMesh 追跡の開始条件などに使う。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-80)]
public class EnemyVisionSensor : MonoBehaviour
{
    // 草むら等の外部システムが全センサーを走査できるようにする。
    // FindObjectsOfType を毎フレーム回さないための軽量レジストリ。
    static readonly List<EnemyVisionSensor> Active = new();
    public static IReadOnlyList<EnemyVisionSensor> ActiveSensors => Active;

    [Header("対象")]
    [SerializeField] string playerTag = "Player";
    [Tooltip("未設定なら Tag:Player。")]
    [SerializeField] Transform playerOverride;
    [SerializeField] EnemyController enemyControllerForPlayer;

    [Header("視界範囲")]
    [Tooltip("目から標的までの直線距離がこれより遠いと視界外。追跡開始や Engagement の「見えた」判定に使われる。")]
    [SerializeField, Min(0.1f)] float viewDistanceMeters = 12f;
    [Tooltip("正面からの左右の半角（度）。大きいほど視野が広く、遠くの横からも「見えた」になりやすい。")]
    [SerializeField, Range(1f, 179f)] float horizontalHalfAngleDegrees = 55f;
    [Tooltip("視点（目）のワールドオフセット。未使用なら transform.position + 身長分。")]
    [SerializeField] Vector3 eyeWorldOffset = new Vector3(0f, 1.5f, 0f);

    [Header("遮蔽")]
    [SerializeField] LayerMask occlusionMask = ~0;
    [Tooltip("レイの終端をプレイヤーのやや下げた位置にする（頭だけ見えて判定ブレするのを抑える）。")]
    [SerializeField] float playerProbeHeightOffset = 0.35f;

    Transform _player;

    public Vector3 EyeWorldPosition => transform.position + eyeWorldOffset;
    public float ViewDistanceMeters => viewDistanceMeters;
    public float HorizontalHalfAngleDegrees => horizontalHalfAngleDegrees;
    public LayerMask OcclusionMask => occlusionMask;

    /// <summary>ランタイムやチュートリアル用。最小 0.1m にクランプ。</summary>
    public void SetViewDistanceMeters(float meters)
    {
        viewDistanceMeters = Mathf.Max(0.1f, meters);
    }

    /// <summary>ランタイム用。1〜179 度にクランプ。</summary>
    public void SetHorizontalHalfAngleDegrees(float degrees)
    {
        horizontalHalfAngleDegrees = Mathf.Clamp(degrees, 1f, 179f);
    }

    // --- 遮蔽（背丈の高い草むら等）による視界の上限 -------------------------
    // EnemyEngagementBrain は毎フレーム viewDistanceMeters を書き戻すので
    // (EnemyEngagementBrain.cs:328/330)、SetViewDistanceMeters では打ち消される。
    // そこで「上限」として別に持ち、判定時に min で合成する。
    float _concealCapMeters = -1f;
    float _concealCapExpireUnscaledTime = -1f;

    /// <summary>
    /// 視界距離の上限を一時的にかける。草むらの中では「目の前しか見えない」を作るため。
    /// holdSeconds で自動解除されるので、かけた側が消えても視界が戻らなくなることはない。
    /// </summary>
    public void ApplyConcealmentViewDistanceCap(float meters, float holdSeconds = 0.35f)
    {
        _concealCapMeters = Mathf.Max(0.1f, meters);
        _concealCapExpireUnscaledTime = Time.unscaledTime + Mathf.Max(0.05f, holdSeconds);
    }

    public void ClearConcealmentViewDistanceCap()
    {
        _concealCapMeters = -1f;
        _concealCapExpireUnscaledTime = -1f;
    }

    public bool IsConcealmentCapped =>
        _concealCapMeters > 0f && Time.unscaledTime < _concealCapExpireUnscaledTime;

    /// <summary>上限を反映した、実際に判定へ使われる視界距離。</summary>
    public float EffectiveViewDistanceMeters =>
        IsConcealmentCapped ? Mathf.Min(viewDistanceMeters, _concealCapMeters) : viewDistanceMeters;

    /// <summary>このフレームの判定。Update 順に依存するので LateUpdate で呼ぶ想定。</summary>
    public bool PlayerVisibleNow { get; private set; }

    void Awake()
    {
        if (enemyControllerForPlayer == null)
            enemyControllerForPlayer = this.GetComponentOrNull<EnemyController>() ?? GetComponentInParent<EnemyController>();
        CachePlayer();
    }

    void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
        CachePlayer();
    }

    void OnDisable()
    {
        Active.Remove(this);
        ClearConcealmentViewDistanceCap();
    }

    void Update()
    {
        CachePlayer();
        PlayerVisibleNow = EvaluateVisible();
    }

    void CachePlayer()
    {
        if (playerOverride != null)
        {
            _player = playerOverride;
            return;
        }
        if (enemyControllerForPlayer != null && enemyControllerForPlayer.ResolvedPlayerTarget != null)
        {
            _player = enemyControllerForPlayer.ResolvedPlayerTarget;
            return;
        }
        var go = GameObject.FindGameObjectWithTag(playerTag);
        _player = go != null ? go.transform : null;
    }

    bool EvaluateVisible()
    {
        if (_player == null)
        {
            CachePlayer();
            if (_player == null)
                return false;
        }

        Vector3 eye = transform.position + eyeWorldOffset;
        Vector3 targetPoint = _player.position + Vector3.up * playerProbeHeightOffset;

        float dist3d = Vector3.Distance(eye, targetPoint);
        if (dist3d > EffectiveViewDistanceMeters + 1e-4f)
            return false;
        if (dist3d < 1e-4f)
            return true;

        Vector3 toFlat = targetPoint - eye;
        toFlat.y = 0f;
        float distFlat = toFlat.magnitude;
        if (distFlat < 1e-4f)
            return CombatLineOfSightUtility.HasClearLineOfSight(eye, targetPoint, transform, _player, occlusionMask, seeThroughMagicWalls: true);

        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-8f)
            return false;
        fwd.Normalize();
        Vector3 dirFlat = toFlat / distFlat;
        if (Vector3.Angle(fwd, dirFlat) > horizontalHalfAngleDegrees + 0.5f)
            return false;

        return CombatLineOfSightUtility.HasClearLineOfSight(eye, targetPoint, transform, _player, occlusionMask, seeThroughMagicWalls: true);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        viewDistanceMeters = Mathf.Max(0.1f, viewDistanceMeters);
        horizontalHalfAngleDegrees = Mathf.Clamp(horizontalHalfAngleDegrees, 1f, 179f);
    }

    void OnDrawGizmosSelected()
    {
        Vector3 eye = transform.position + eyeWorldOffset;
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.35f);
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-6f)
            return;
        fwd.Normalize();
        Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
        float shown = Application.isPlaying ? EffectiveViewDistanceMeters : viewDistanceMeters;
        if (Application.isPlaying && IsConcealmentCapped)
            Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.6f);   // 草むらで視界が絞られている状態
        Vector3 left = eye + rot * Quaternion.Euler(0f, -horizontalHalfAngleDegrees, 0f) * Vector3.forward * shown;
        Vector3 right = eye + rot * Quaternion.Euler(0f, horizontalHalfAngleDegrees, 0f) * Vector3.forward * shown;
        Gizmos.DrawLine(eye, left);
        Gizmos.DrawLine(eye, right);
    }
#endif
}
