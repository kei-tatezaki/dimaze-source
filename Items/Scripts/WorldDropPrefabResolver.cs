using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// ItemData.worldDropPrefab の壊れた参照を itemId から DropItem プレハブへ解決する。
/// </summary>
public static class WorldDropPrefabResolver
{
    static Dictionary<string, GameObject> _prefabsByItemId;

    public static GameObject Resolve(ItemData item)
    {
        if (item == null || string.IsNullOrEmpty(item.itemId))
            return null;

        EnsureCache();
        if (_prefabsByItemId != null
            && _prefabsByItemId.TryGetValue(item.itemId, out GameObject cached))
        {
            return cached;
        }

        GameObject fromField = ResolveDropPrefab(SafeReadWorldDropPrefab(item));
        if (fromField != null)
            return fromField;

        Debug.LogWarning(
            $"[WorldDropPrefabResolver] DropItem が見つかりません: itemId={item.itemId}",
            item);
        return null;
    }

    public static GameObject ResolveByItemId(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return null;

        EnsureCache();
        if (_prefabsByItemId != null && _prefabsByItemId.TryGetValue(itemId, out GameObject cached))
            return cached;

        ItemBox box = ItemBox.ResolveInstance();
        ItemData data = box != null ? box.GetItemData(itemId) : null;
        if (data == null)
        {
            // Resolve(ItemData) は警告を出すのに、こちらは無言で null を返していた。
            // 敵の装備ドロップはこの経路なので、失敗が表に出ないと原因を追えない。
            Debug.LogWarning(
                $"[WorldDropPrefabResolver] itemId から DropItem を解決できません: itemId='{itemId}' " +
                (box == null
                    ? "（ItemBox がシーンに見つかりません）"
                    : "（ItemBox.itemDataList に未登録です）"));
            return null;
        }

        return Resolve(data);
    }

    public static GameObject ResolveDropPrefab(GameObject dropPrefab)
    {
        if (!IsGameObjectAlive(dropPrefab))
            return null;

        if (IsValidPrefabAsset(dropPrefab))
            return dropPrefab;

        if (!TryGetWorldDroppedItem(dropPrefab, out WorldDroppedItem marker))
            return null;

        EnsureCache();
        string itemId = marker.ItemId;
        if (string.IsNullOrEmpty(itemId) || _prefabsByItemId == null)
            return null;

        if (_prefabsByItemId.TryGetValue(itemId, out GameObject resolved))
            return resolved;

        return null;
    }

    public static bool IsValidPrefabAsset(GameObject prefab)
    {
        if (!IsGameObjectAlive(prefab))
            return false;

        try
        {
#if UNITY_EDITOR
            if (PrefabUtility.IsPartOfPrefabAsset(prefab))
                return true;
            // GameObject フィールドがプレハブ内サブアセットを指す場合もシーン外なら生成可能
            return !prefab.scene.IsValid();
#else
            return true;
#endif
        }
        catch (MissingReferenceException)
        {
            return false;
        }
    }

    static GameObject SafeReadWorldDropPrefab(ItemData item)
    {
        if (item == null)
            return null;

        try
        {
            return item.worldDropPrefab;
        }
        catch (MissingReferenceException)
        {
            return null;
        }
    }

    public static bool IsGameObjectAlive(GameObject go)
    {
        if (ReferenceEquals(go, null))
            return false;

        try
        {
            if (go == null)
                return false;

            _ = go.name;
            return true;
        }
        catch (MissingReferenceException)
        {
            return false;
        }
    }

    static bool TryGetWorldDroppedItem(GameObject go, out WorldDroppedItem component)
    {
        component = null;
        if (!IsGameObjectAlive(go))
            return false;

        try
        {
            component = go.GetComponent<WorldDroppedItem>();
            return component != null;
        }
        catch (MissingReferenceException)
        {
            return false;
        }
    }

    static void EnsureCache()
    {
        if (_prefabsByItemId != null)
            return;

        _prefabsByItemId = new Dictionary<string, GameObject>();

#if UNITY_EDITOR
        const string dropFolder = "Assets/_Project/RogueAI/Items/Prefabs/DropItems";
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { dropFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            RegisterPrefab(prefab);
        }
#endif
        RegisterFromItemBox();
    }

    static void RegisterFromItemBox()
    {
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return;

        foreach (ItemData data in box.GetRegisteredItemDataList())
        {
            if (data == null)
                continue;

            GameObject dropPrefab = SafeReadWorldDropPrefab(data);
            if (dropPrefab == null)
                continue;

            RegisterPrefab(dropPrefab);
        }
    }

    static void RegisterPrefab(GameObject prefab)
    {
        if (!IsValidPrefabAsset(prefab))
            return;

        if (!TryGetWorldDroppedItem(prefab, out WorldDroppedItem drop))
            return;

        string itemId = drop.ItemId;
        if (string.IsNullOrEmpty(itemId))
            return;

        _prefabsByItemId.TryAdd(itemId, prefab);
    }
}
