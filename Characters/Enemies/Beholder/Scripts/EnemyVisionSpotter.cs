using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「見張り役」。自分の EnemyVisionSensor が捉えたプレイヤーを、周囲の味方に中継する。
///
/// 狙い: ウィザード単体だと weight 1 で近づかれた瞬間に無力化されるが、
/// 目玉に索敵させることで「まず目を潰す → それからウィザードを殴る」という
/// 二段階の手順がプレイヤー側に生まれる。目を残したまま突っ込むと、
/// 遮蔽に隠れても撃たれ続ける。
///
/// 静的レジストリなので、中継される側（WizardCombatAI）は個別の参照配線が要らない。
/// 見張りが死ねば自動的にリストから外れ、視界の共有も止まる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-70)] // EnemyVisionSensor(-80) の後、WizardCombatAI(-44) の前
public sealed class EnemyVisionSpotter : MonoBehaviour
{
    [Header("参照（空なら自動取得）")]
    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] Health health;

    [Header("中継")]
    [Tooltip("この距離内の味方に索敵結果を渡す。")]
    [SerializeField, Min(1f)] float shareRadius = 16f;
    [Tooltip("見失ってからも中継を続ける秒数。プレイヤーが物陰に入った直後の挙動を安定させる。")]
    [SerializeField, Min(0f)] float shareLingerSeconds = 2.5f;

    static readonly List<EnemyVisionSpotter> Active = new List<EnemyVisionSpotter>();

    float _lastSeenTime = -999f;
    Transform _lastSeenPlayer;

    public float ShareRadius => shareRadius;
    public bool IsAlive => isActiveAndEnabled && (health == null || !health.IsDead);

    /// <summary>今まさに見えている、または見失って間もない。</summary>
    public bool IsRelayingPlayer =>
        IsAlive && Time.time - _lastSeenTime <= shareLingerSeconds;

    public Transform RelayedPlayer => _lastSeenPlayer;

    void Awake()
    {
        if (vision == null) vision = GetComponent<EnemyVisionSensor>();
        if (health == null) health = GetComponent<Health>();
    }

    void OnEnable() => Active.Add(this);
    void OnDisable() => Active.Remove(this);

    void Update()
    {
        if (!IsAlive || vision == null)
            return;

        if (!vision.PlayerVisibleNow)
            return;

        _lastSeenTime = Time.time;
        if (_lastSeenPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) _lastSeenPlayer = p.transform;
        }
    }

    /// <summary>
    /// origin から linkRadius 以内に、プレイヤーを中継中の見張りがいるか。
    /// 見張り側の shareRadius と、問い合わせ側の linkRadius の「短いほう」を採用する。
    /// </summary>
    public static bool TryGetRelayingSpotter(Vector3 origin, float linkRadius, out EnemyVisionSpotter found)
    {
        found = null;
        float bestSqr = float.MaxValue;

        for (int i = 0; i < Active.Count; i++)
        {
            EnemyVisionSpotter s = Active[i];
            if (s == null || !s.IsRelayingPlayer)
                continue;

            float reach = Mathf.Min(linkRadius, s.shareRadius);
            float sqr = (s.transform.position - origin).sqrMagnitude;
            if (sqr > reach * reach || sqr >= bestSqr)
                continue;

            bestSqr = sqr;
            found = s;
        }

        return found != null;
    }

    public static int ActiveSpotterCount => Active.Count;

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.35f);
        Gizmos.DrawWireSphere(transform.position, shareRadius);
    }
#endif
}
