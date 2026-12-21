using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// ネスト構成の敵プレハブ（Banja 等）を生成する。
/// </summary>
public static class EnemyPrefabInstantiate
{
    public static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (prefab == null)
            return null;

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            try
            {
                Object editorCreated = PrefabUtility.InstantiatePrefab(prefab);
                GameObject fromEditor = ResolveGameObject(editorCreated);
                if (fromEditor != null)
                {
                    fromEditor.transform.SetPositionAndRotation(position, rotation);
                    return fromEditor;
                }
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning(
                    $"[EnemyPrefabInstantiate] PrefabUtility 失敗、GameObject.Instantiate にフォールバック: {exception.Message}",
                    prefab);
            }
        }
#endif

        GameObject instance = GameObject.Instantiate(prefab, position, rotation);
        if (instance == null)
        {
            Debug.LogError(
                $"[EnemyPrefabInstantiate] 生成失敗: {prefab.name}",
                prefab);
        }

        DungeonGen.FloorTraits.ApplyEnemyHp(instance);   // 層の性質（群れの層: HP −20%）
        return instance;
    }

    static GameObject ResolveGameObject(Object created)
    {
        if (created == null)
            return null;

        if (created is GameObject gameObject)
            return gameObject;

        if (created is Component component)
            return component.gameObject;

        return null;
    }
}
