using UnityEngine;

/// <summary>GameObject フィールドにプレハブを刺さないと起きる InvalidCastException を避ける VFX 生成。</summary>
public static class VfxPrefabUtility
{
    public static GameObject Instantiate(Object prefab, Vector3 worldPosition, Quaternion worldRotation)
    {
        if (prefab is GameObject dropPrefab)
        {
            GameObject resolved = WorldDropPrefabResolver.ResolveDropPrefab(dropPrefab);
            if (resolved != null)
                prefab = resolved;
            else if (!WorldDropPrefabResolver.IsGameObjectAlive(dropPrefab))
                return null;
        }

        GameObject prefabRoot = ResolvePrefabRoot(prefab);
        if (prefabRoot == null)
            return null;

        if (!WorldDropPrefabResolver.IsValidPrefabAsset(prefabRoot))
            return null;

        Object instance;
        try
        {
            instance = Object.Instantiate(prefabRoot, worldPosition, worldRotation);
        }
        catch (System.InvalidCastException ex)
        {
            Debug.LogError(
                $"[VfxPrefabUtility] プレハブ生成に失敗しました: {DescribePrefab(prefab)} / {ex.Message}",
                prefabRoot);
            return null;
        }

        return ResolveGameObject(instance);
    }

    public static GameObject Instantiate(Object prefab, Transform parent)
    {
        if (prefab == null || parent == null)
            return null;

        if (prefab is GameObject dropPrefab)
        {
            GameObject resolved = WorldDropPrefabResolver.ResolveDropPrefab(dropPrefab);
            if (resolved != null)
                prefab = resolved;
            else if (!WorldDropPrefabResolver.IsGameObjectAlive(dropPrefab))
                return null;
        }

        GameObject prefabRoot = ResolvePrefabRoot(prefab);
        if (prefabRoot == null)
            return null;

        if (!WorldDropPrefabResolver.IsValidPrefabAsset(prefabRoot))
            return null;

        Object instance;
        try
        {
            instance = Object.Instantiate(prefabRoot, parent, false);
        }
        catch (System.InvalidCastException ex)
        {
            Debug.LogError(
                $"[VfxPrefabUtility] プレハブ生成に失敗しました: {DescribePrefab(prefab)} / {ex.Message}",
                prefabRoot);
            return null;
        }

        return ResolveGameObject(instance);
    }

    /// <summary>Instantiate 可能なプレハブルートかどうか。</summary>
    public static bool IsInstantiatable(Object prefab)
    {
        return ResolvePrefabRoot(prefab) != null;
    }

    static string DescribePrefab(Object prefab)
    {
        if (prefab == null)
            return "(null)";

        return $"{prefab.name} ({prefab.GetType().Name})";
    }

    static GameObject ResolvePrefabRoot(Object prefab)
    {
        if (prefab == null)
            return null;

        if (prefab is GameObject go)
            return go;

        if (prefab is Component component)
            return component.gameObject;

        return null;
    }

    static GameObject ResolveGameObject(Object instance)
    {
        if (instance == null)
            return null;

        if (instance is GameObject go)
            return go;

        if (instance is Component component)
            return component.gameObject;

        Debug.LogWarning($"[VfxPrefabUtility] 生成結果が GameObject ではありません: {instance.name} ({instance.GetType().Name})");
        return null;
    }
}
