using UnityEngine;

/// <summary>
/// 敵の装備武器を死亡ドロップへ反映する。スポーン時・Start 時に呼ぶ。
/// </summary>
public static class EnemyWeaponLootUtility
{
    public static void ApplyEquippedWeaponDrop(GameObject enemyRoot)
    {
        if (enemyRoot == null)
            return;

        EnemyEquipmentSync equipment = enemyRoot.GetComponentOrNull<EnemyEquipmentSync>()
            ?? enemyRoot.GetComponentInChildren<EnemyEquipmentSync>(true);
        if (equipment == null)
            return;

        ItemData weapon = equipment.EquippedWeapon;
        if (weapon == null || !weapon.IsWeapon)
            return;

        EnemyLootDropper dropper = enemyRoot.GetComponentOrNull<EnemyLootDropper>()
            ?? enemyRoot.GetComponentInChildren<EnemyLootDropper>(true);
        if (dropper == null)
            dropper = enemyRoot.AddComponent<EnemyLootDropper>();

        // レア度を固定で渡す。ここを itemId だけにすると、
        // 精鋭が持っていた上位レア度の武器が拾うと Common に戻ってしまう。
        dropper.EnsureDropItemId(
            weapon.itemId,
            count: 1,
            spawnChance: 1f,
            useFixedRarity: true,
            rarity: equipment.EquippedWeaponRarity,
            rarityRoll: equipment.EquippedWeaponRoll);
    }
}
