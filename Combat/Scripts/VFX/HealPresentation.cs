using UnityEngine;

/// <summary>
/// 回復の見た目（VFX ＋ 体の発光）をまとめて出す。アイテムでもスキルでも同じ見え方にするための入口。
/// 回復量の数字と HP ゲージの光りは呼び出し側（量を知っている側）が出す。
/// </summary>
public static class HealPresentation
{
    public enum VfxAnchor
    {
        /// <summary>体の中心（CharacterController.center の高さ）。旧 vfx_Heal_01/03 用。</summary>
        Chest,
        /// <summary>足元（ルートの位置）。湧き上がる vfx_Heal_Rise_S / L 用。</summary>
        Feet,
    }

    public static void Play(
        Transform user,
        GameObject vfxPrefab,
        VfxAnchor anchor,
        Vector3 localOffset,
        float vfxLifetime,
        HealBodyGlow.Settings bodyGlow)
    {
        if (user == null)
            return;

        SpawnVfx(user, vfxPrefab, anchor, localOffset, vfxLifetime);
        HealBodyGlow.Play(user, bodyGlow);
    }

    static void SpawnVfx(Transform user, GameObject prefab, VfxAnchor anchor, Vector3 localOffset, float lifetime)
    {
        if (prefab == null)
            return;

        GameObject instance = VfxPrefabUtility.Instantiate(prefab, user);
        if (instance == null)
            return;

        instance.transform.localPosition = ResolveLocalOffset(user, anchor, localOffset);
        instance.transform.localRotation = Quaternion.identity;

        if (lifetime > 0f)
            Object.Destroy(instance, lifetime);
    }

    static Vector3 ResolveLocalOffset(Transform user, VfxAnchor anchor, Vector3 localOffset)
    {
        if (anchor == VfxAnchor.Feet)
            return localOffset;

        CharacterController cc = user.GetComponent<CharacterController>();
        if (cc == null)
            cc = user.GetComponentInChildren<CharacterController>(true);
        if (cc == null)
            return localOffset;

        return new Vector3(localOffset.x, cc.center.y, localOffset.z);
    }
}
