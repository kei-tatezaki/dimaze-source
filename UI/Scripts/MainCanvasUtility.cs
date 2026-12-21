using UnityEngine;

/// <summary>
/// Persistent の Main Canvas を常時表示可能に保つ。
/// </summary>
public static class MainCanvasUtility
{
    const string MainCanvasName = "Main Canvas";

    public static GameObject Find(bool includeInactive = true)
    {
        GameObject active = GameObject.Find(MainCanvasName);
        if (active != null)
            return active;

        if (!includeInactive)
            return null;

        Canvas[] canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas != null && canvas.gameObject.name == MainCanvasName)
                return canvas.gameObject;
        }

        return null;
    }

    public static void EnsureActiveAndVisible()
    {
        GameObject canvasRoot = Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        if (!canvasRoot.activeSelf)
            canvasRoot.SetActive(true);

        Transform root = canvasRoot.transform;
        if (root.localScale.sqrMagnitude < 0.001f)
            root.localScale = Vector3.one;
    }

    public static Transform FindChild(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;

        string normalized = objectName.Replace(" ", string.Empty);
        return FindChildRecursive(root, objectName, normalized);
    }

    static Transform FindChildRecursive(Transform root, string exactName, string normalizedName)
    {
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            string childName = child.name.Replace(" ", string.Empty);
            if (child.name == exactName
                || childName.Equals(normalizedName, System.StringComparison.OrdinalIgnoreCase))
                return child;

            Transform nested = FindChildRecursive(child, exactName, normalizedName);
            if (nested != null)
                return nested;
        }

        return null;
    }
}
