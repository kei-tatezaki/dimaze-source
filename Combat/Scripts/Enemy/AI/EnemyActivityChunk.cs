using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ダンジョンの「読み込みチャンク」。プレイヤーが範囲内に入ると、登録された敵の Free 巡回を有効化する。
/// 視認距離とは別（遠くから見てもうろついて見える）。
/// </summary>
[DisallowMultipleComponent]
public class EnemyActivityChunk : MonoBehaviour
{
    [Header("プレイヤー近接")]
    [SerializeField, Min(1f)] float activationRadius = 44f;
    [SerializeField, Min(1f)] float deactivationRadius = 54f;
    [SerializeField, Min(0.05f)] float checkIntervalSeconds = 0.2f;
    [SerializeField] string playerTag = "Player";

    [Header("登録")]
    [SerializeField] bool autoCollectFreeRoamsInChildren = true;
    [SerializeField] EnemyNavMeshFreeRoam[] registeredFreeRoams;

    bool isActive;
    float nextCheckAt;
    Transform cachedPlayer;

    public bool IsActive => isActive;
    public float ActivationRadius => activationRadius;
    public float DeactivationRadius => deactivationRadius;

    void Awake()
    {
        if (deactivationRadius < activationRadius)
            deactivationRadius = activationRadius + 10f;

        if (autoCollectFreeRoamsInChildren)
            CollectFreeRoamsInChildren();

        BindRegisteredFreeRoams();
    }

    void OnEnable()
    {
        nextCheckAt = 0f;
    }

    void Update()
    {
        if (Time.time < nextCheckAt)
            return;
        nextCheckAt = Time.time + checkIntervalSeconds;

        if (!TryResolvePlayer(out Transform player))
        {
            if (isActive)
                SetActive(false);
            return;
        }

        float distSq = HorizontalDistanceSq(transform.position, player.position);
        if (!isActive)
        {
            if (distSq <= activationRadius * activationRadius)
                SetActive(true);
        }
        else if (distSq > deactivationRadius * deactivationRadius)
        {
            SetActive(false);
        }
    }

    public void Register(EnemyNavMeshFreeRoam roam)
    {
        if (roam == null)
            return;

        roam.BindActivityChunk(this);

        if (registeredFreeRoams == null || registeredFreeRoams.Length == 0)
        {
            registeredFreeRoams = new[] { roam };
            return;
        }

        for (int i = 0; i < registeredFreeRoams.Length; i++)
        {
            if (registeredFreeRoams[i] == roam)
                return;
        }

        var list = new List<EnemyNavMeshFreeRoam>(registeredFreeRoams) { roam };
        registeredFreeRoams = list.ToArray();
    }

    void CollectFreeRoamsInChildren()
    {
        registeredFreeRoams = GetComponentsInChildren<EnemyNavMeshFreeRoam>(true);
    }

    void BindRegisteredFreeRoams()
    {
        if (registeredFreeRoams == null)
            return;

        for (int i = 0; i < registeredFreeRoams.Length; i++)
        {
            if (registeredFreeRoams[i] != null)
                registeredFreeRoams[i].BindActivityChunk(this);
        }
    }

    void SetActive(bool active)
    {
        isActive = active;
    }

    /// <summary>フェーズ開始など、距離判定なしで Free 巡回を有効化する。</summary>
    public void ForceActivate()
    {
        if (autoCollectFreeRoamsInChildren)
            CollectFreeRoamsInChildren();
        BindRegisteredFreeRoams();
        SetActive(true);
    }

    public void ForceDeactivate() => SetActive(false);

    bool TryResolvePlayer(out Transform player)
    {
        if (cachedPlayer != null && cachedPlayer.gameObject.activeInHierarchy)
        {
            player = cachedPlayer;
            return true;
        }

        GameObject playerObject = GameObject.FindGameObjectWithTag(playerTag);
        cachedPlayer = playerObject != null ? playerObject.transform : null;
        player = cachedPlayer;
        return player != null;
    }

    static float HorizontalDistanceSq(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (deactivationRadius < activationRadius)
            deactivationRadius = activationRadius + 10f;

        if (autoCollectFreeRoamsInChildren)
            CollectFreeRoamsInChildren();
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.95f, 0.45f, 0.22f);
        DrawHorizontalWireDisc(transform.position, activationRadius, 32);
        Gizmos.color = new Color(0.15f, 0.65f, 0.35f, 0.12f);
        DrawHorizontalWireDisc(transform.position, deactivationRadius, 32);
    }

    static void DrawHorizontalWireDisc(Vector3 center, float radius, int segments)
    {
        if (segments < 3)
            segments = 3;

        Vector3 prev = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            Vector3 next = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
#endif
}
