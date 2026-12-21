using UnityEngine;

/// <summary>
/// 剣気プレハブの生成。必ず <see cref="PlayerSwordQiWave"/> プレハブを Instantiate する。
/// </summary>
public static class SwordQiWaveFactory
{
    const string DefaultPrefabPath = "Assets/_Project/RogueAI/Skills/Prefabs/PlayerSwordQiWave.prefab";

    static PlayerSwordQiProjectile cachedPrefab;

    public static void RegisterDefaultPrefab(PlayerSwordQiProjectile prefab)
    {
        if (prefab != null)
            cachedPrefab = prefab;
    }

    public static GameObject Create(Vector3 worldPosition, Quaternion worldRotation)
    {
        PlayerSwordQiProjectile prefab = ResolvePrefab();
        if (prefab == null)
        {
            Debug.LogError(
                "[SwordQi] PlayerSwordQiWave プレハブが未登録です。PlayerSwordQiSkill の Projectile Prefab を設定するか、プレハブを配置してください。",
                prefab);
            return null;
        }

        PlayerSwordQiProjectile instance = Object.Instantiate(prefab, worldPosition, worldRotation);
        return instance.gameObject;
    }

    static PlayerSwordQiProjectile ResolvePrefab()
    {
        if (cachedPrefab != null)
            return cachedPrefab;

#if UNITY_EDITOR
        if (cachedPrefab == null)
            cachedPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerSwordQiProjectile>(DefaultPrefabPath);
#else
        if (cachedPrefab == null)
            Debug.LogWarning("[SwordQi] ビルドでは PlayerSwordQiSkill.projectilePrefab を設定してください。");
#endif
        return cachedPrefab;
    }
}
