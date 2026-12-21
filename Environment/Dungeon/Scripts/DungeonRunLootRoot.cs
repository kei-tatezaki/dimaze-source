using UnityEngine;

/// <summary>
/// ドロップを階層ルート配下に親付けするための解決ヘルパー。
/// </summary>
public static class DungeonRunLootRoot
{
    const string LayerRootPrefix = "LayerRoot_";
    const string LayerEnemiesPrefix = "LayerEnemies_";
    const string LayerLootPrefix = "LayerLoot_";

    public static Transform Resolve(Transform source)
    {
        DungeonRunController controller = DungeonRunController.FindActive();
        if (controller == null)
            return null;

        int depth = InferDepthFromHierarchy(source);
        if (depth < 0)
            depth = controller.CurrentDepth;

        return controller.GetLootRoot(depth);
    }

    public static int InferDepthFromHierarchy(Transform source)
    {
        if (source == null)
            return -1;

        for (Transform t = source; t != null; t = t.parent)
        {
            string name = t.name;
            if (TryParseDepthSuffix(name, LayerRootPrefix, out int depth)
                || TryParseDepthSuffix(name, LayerEnemiesPrefix, out depth)
                || TryParseDepthSuffix(name, LayerLootPrefix, out depth))
                return depth;
        }

        return -1;
    }

    static bool TryParseDepthSuffix(string objectName, string prefix, out int depth)
    {
        depth = -1;
        if (string.IsNullOrEmpty(objectName) || !objectName.StartsWith(prefix))
            return false;

        string suffix = objectName.Substring(prefix.Length);
        return int.TryParse(suffix, out depth);
    }
}
