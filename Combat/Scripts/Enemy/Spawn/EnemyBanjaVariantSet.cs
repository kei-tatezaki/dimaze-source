using UnityEngine;

/// <summary>
/// Banja 兵種別プレハブ（Prefab Variant）の抽選セット。ダンジョン／テストスポーンで使用。
/// </summary>
[CreateAssetMenu(fileName = "EnemyBanjaVariantSet", menuName = "Combat/Enemy Banja Variant Set")]
public class EnemyBanjaVariantSet : ScriptableObject
{
    [Header("兵種プレハブ")]
    public GameObject unarmedPrefab;
    public GameObject bowPrefab;
    public GameObject swordPrefab;
    [Tooltip("強化版ボス（Banja_Boss）。低確率で通常スポーンに混ざる。")]
    public GameObject bossPrefab;

    [Header("抽選重み")]
    [Min(0f)] public float unarmedWeight = 1f;
    [Min(0f)] public float bowWeight = 1f;
    [Min(0f)] public float swordWeight = 1f;
    [Tooltip("ボスの抽選重み。0 で出現なし。例: 通常各1・ボス0.15 なら約5%。")]
    [Min(0f)] public float bossWeight = 0f;

    public GameObject RollPrefab()
    {
        float total = unarmedWeight + bowWeight + swordWeight + bossWeight;
        if (total <= 0f)
            return FirstAvailablePrefab();

        float roll = Random.value * total;
        if (roll < unarmedWeight)
            return unarmedPrefab != null ? unarmedPrefab : FirstAvailablePrefab();
        roll -= unarmedWeight;
        if (roll < bowWeight)
            return bowPrefab != null ? bowPrefab : FirstAvailablePrefab();
        roll -= bowWeight;
        if (roll < swordWeight)
            return swordPrefab != null ? swordPrefab : FirstAvailablePrefab();
        roll -= swordWeight;
        return bossPrefab != null ? bossPrefab : FirstAvailablePrefab();
    }

    GameObject FirstAvailablePrefab() =>
        bowPrefab != null ? bowPrefab
        : swordPrefab != null ? swordPrefab
        : unarmedPrefab;
}
