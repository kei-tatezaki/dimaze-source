using UnityEngine;

/// <summary>
/// プレイヤーモデル（hero.fbx）の手ボーンへ装備アンカーを正しく配置する。
/// </summary>
public static class PlayerHandAttachUtility
{
    public const string RightHandBoneName = "hand.R";
    public const string LeftHandBoneName = "hand.L";
    public const string WeaponPositionName = "WeaponPosition";
    public const string LeftHandPositionName = "LeftHandPosition";

    public static bool CanModifyHierarchy =>
        Application.isPlaying;

    public static Transform FindChildByExactName(Transform root, string exactName)
    {
        if (root == null || string.IsNullOrEmpty(exactName))
            return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == exactName)
                return all[i];
        }

        return null;
    }

    public static bool IsPlausibleHandBone(Transform bone)
    {
        if (bone == null || bone.root == null)
            return false;

        float height = bone.position.y - bone.root.position.y;
        return height > 0.55f;
    }

    /// <summary>
    /// プレイヤー階層から手ボーンを探す。複数候補がある場合は妥当な高さのものを優先する。
    /// </summary>
    public static Transform FindPlausibleHandBone(Transform playerRoot, string handBoneName)
    {
        if (playerRoot == null || string.IsNullOrEmpty(handBoneName))
            return null;

        Transform[] all = playerRoot.GetComponentsInChildren<Transform>(true);
        Transform fallback = null;
        for (int i = 0; i < all.Length; i++)
        {
            Transform candidate = all[i];
            if (candidate == null || candidate.name != handBoneName)
                continue;

            if (IsPlausibleHandBone(candidate))
                return candidate;

            if (fallback == null)
                fallback = candidate;
        }

        return fallback;
    }

    public static Transform FindAttachPointOnHand(Transform playerRoot, string handBoneName, string attachPointName)
    {
        if (playerRoot == null || string.IsNullOrEmpty(handBoneName) || string.IsNullOrEmpty(attachPointName))
            return null;

        Transform handBone = FindChildByExactName(playerRoot, handBoneName);
        if (handBone != null)
        {
            for (int i = 0; i < handBone.childCount; i++)
            {
                Transform child = handBone.GetChild(i);
                if (child != null && child.name == attachPointName)
                    return child;
            }
        }

        return FindChildByExactName(playerRoot, attachPointName);
    }

    public static Transform EnsureAttachPointOnHand(
        Transform playerRoot,
        string handBoneName,
        string attachPointName,
        bool resetMisplacedTransform = true)
    {
        if (!CanModifyHierarchy)
            return FindAttachPointOnHand(playerRoot, handBoneName, attachPointName);

        if (playerRoot == null || string.IsNullOrEmpty(handBoneName) || string.IsNullOrEmpty(attachPointName))
            return null;

        Transform handBone = FindChildByExactName(playerRoot, handBoneName);
        if (handBone == null || !IsPlausibleHandBone(handBone))
            return null;

        Transform onHand = null;
        for (int i = 0; i < handBone.childCount; i++)
        {
            Transform child = handBone.GetChild(i);
            if (child != null && child.name == attachPointName)
            {
                onHand = child;
                break;
            }
        }

        if (onHand != null)
            return onHand;

        Transform attach = FindChildByExactName(playerRoot, attachPointName);
        if (attach == null)
        {
            var anchor = new GameObject(attachPointName);
            anchor.transform.SetParent(handBone, false);
            anchor.transform.localPosition = Vector3.zero;
            anchor.transform.localRotation = Quaternion.identity;
            anchor.transform.localScale = Vector3.one;
            return anchor.transform;
        }

        if (attach.parent == handBone)
            return attach;

        attach.SetParent(handBone, false);
        if (resetMisplacedTransform)
        {
            attach.localPosition = Vector3.zero;
            attach.localRotation = Quaternion.identity;
            attach.localScale = Vector3.one;
        }

        return attach;
    }

    public static Transform EnsureWeaponPositionOnRightHand(Transform playerRoot) =>
        EnsureAttachPointOnHand(playerRoot, RightHandBoneName, WeaponPositionName);

    public static Transform EnsureLeftHandPositionOnLeftHand(Transform playerRoot) =>
        EnsureAttachPointOnHand(playerRoot, LeftHandBoneName, LeftHandPositionName, resetMisplacedTransform: false);
}
