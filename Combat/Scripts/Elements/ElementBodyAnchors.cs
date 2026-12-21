using UnityEngine;

/// <summary>キャラの骨（chest / head / shoulder.L など）を名前で探す。見つからなければ null。</summary>
public static class ElementBodyAnchors
{
    public static Transform Find(Transform root, params string[] names)
    {
        if (root == null || names == null)
            return null;

        for (int n = 0; n < names.Length; n++)
        {
            Transform t = FindDeep(root, names[n]);
            if (t != null)
                return t;
        }
        return null;
    }

    static Transform FindDeep(Transform t, string exactName)
    {
        if (t.name == exactName)
            return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform found = FindDeep(t.GetChild(i), exactName);
            if (found != null)
                return found;
        }
        return null;
    }

    /// <summary>プレイヤーの胸のあたり（光の粒の吸い込み先など）。</summary>
    public static Vector3 ChestPosition(Transform root)
    {
        if (root == null)
            return Vector3.zero;
        Transform chest = Find(root, "chest", "Socket_chest", "spine");
        return chest != null ? chest.position : root.position + Vector3.up * 1f;
    }
}
