using PotCrusherCore;
using UnityEngine;

/// <summary>
/// 倒れたらコインをばらまく（2026-11-06 本人「敵から何かをドロップ…金かな？」）。
/// 壺と同じ仕組み（<see cref="CoinRewardService"/>）で出すので、コインは吸い寄せ（<see cref="CoinMagnet"/>）で勝手に集まる。
/// 子ゴロツキの群れを一掃すると、倒した数だけコインが流れ込んでくる。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyCoinDropOnDeath : MonoBehaviour
{
    [SerializeField, Min(0)] int minCoins = 1;
    [SerializeField, Min(0)] int maxCoins = 1;
    [Tooltip("シーンにコインの仕組み（CoinRewardService）が無いとき、これを 1 つ置く。PotCrusherServices.prefab。")]
    [SerializeField] GameObject servicesPrefab;

    Health _health;
    bool _dropped;
    static CoinRewardService s_service;

    public void Configure(int min, int max)
    {
        minCoins = Mathf.Max(0, min);
        maxCoins = Mathf.Max(minCoins, max);
    }

    void Awake()
    {
        _health = GetComponent<Health>();
        if (_health == null) _health = GetComponentInChildren<Health>();
        if (_health != null) _health.OnDeath.AddListener(OnDied);
    }

    void OnDestroy()
    {
        if (_health != null) _health.OnDeath.RemoveListener(OnDied);
    }

    void OnDied()
    {
        if (_dropped) return;
        _dropped = true;
        int n = Random.Range(minCoins, maxCoins + 1);
        if (n <= 0) return;
        if (s_service == null) s_service = FindObjectOfType<CoinRewardService>();
        if (s_service == null && servicesPrefab != null)
        {
            // 2026-11-06 調べたら、どのシーンにもコインの仕組みが置かれていなかった（壺のコインも出ていなかった）。
            // 無ければ原点に 1 つ置く。壺もこれを見つけてコインを出すようになる
            GameObject go = Instantiate(servicesPrefab, Vector3.zero, Quaternion.identity);
            go.name = servicesPrefab.name;
            s_service = go.GetComponentInChildren<CoinRewardService>();
        }
        if (s_service == null)
        {
            Debug.LogWarning("[EnemyCoinDrop] CoinRewardService がシーンに無いので、コインを出せない", this);
            return;
        }
        Vector3 at = transform.position + Vector3.up * 0.4f;
        s_service.pendingBreakPosition = at;
        s_service.pendingIsRare = false;
        s_service.pendingImpactPoint = at;
        s_service.pendingImpactDirection = Vector3.up;
        s_service.pendingImpactStrength = 0.8f;
        s_service.pendingCoinCountOverride = n;
        s_service.OnHostPotBroken();
        s_service.pendingCoinCountOverride = 0;
    }
}
