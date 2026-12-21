using UnityEngine;

/// <summary>
/// プレイヤー本体用アウトライン。WeaponPosition 配下（装備武器）は <see cref="WeaponCharacterOutline"/> が担当する。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerCharacterOutline : CharacterMeshOutline
{
    Transform weaponPositionRoot;

    protected override bool ShouldIncludeRenderer(Renderer renderer)
    {
        if (!base.ShouldIncludeRenderer(renderer))
            return false;

        EnsureWeaponPositionRootCached();
        return weaponPositionRoot == null || !renderer.transform.IsChildOf(weaponPositionRoot);
    }

    void EnsureWeaponPositionRootCached()
    {
        if (weaponPositionRoot != null)
            return;

        weaponPositionRoot = FindDeepChild(transform, "WeaponPosition");
    }

    static Transform FindDeepChild(Transform root, string exactName)
    {
        if (root == null || string.IsNullOrEmpty(exactName))
            return null;

        if (root.name == exactName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDeepChild(root.GetChild(i), exactName);
            if (found != null)
                return found;
        }

        return null;
    }
}
