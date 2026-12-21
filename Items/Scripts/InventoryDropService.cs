using UnityEngine;

/// <summary>インベントリからワールドへ 1 個ドロップする。</summary>
public static class InventoryDropService
{
    const float DropForwardMeters = 1.15f;
    const float DropUpMeters = 0.55f;
    const float DropLaunchUp = 2.2f;

    /// <summary>
    /// 捨てた直後に自分で拾い直さないための猶予。
    /// 落下地点(前方 1.15m)が WorldDroppedItem の取得半径(既定 1.35m)の内側なので、
    /// これが無いと着地した瞬間にインベントリへ戻ってしまう。
    /// </summary>
    const float AutoPickupBlockSeconds = 3f;

    public static bool CanDropFromSlot(int slotIndex)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || slotIndex < 0)
            return false;

        slotIndex = box.ResolveUiContextSlot(slotIndex);
        if (slotIndex < 0)
            return false;

        string raw = box.GetUiSlotRaw(slotIndex);
        if (string.IsNullOrEmpty(raw))
            return false;

        if (VehicleSlotCodec.TryParseInstanceId(raw, out _)
            || VehicleSlotCodec.IsContinuationSlot(raw))
            return false;

        string itemId = box.GetUiSlotItemId(slotIndex);
        ItemData data = box.GetItemData(itemId);
        if (data == null || data.IsVehicle)
            return false;

        return data.worldDropPrefab != null && WorldDropPrefabResolver.Resolve(data) != null;
    }

    public static bool TryDropOneFromSlot(int slotIndex, out string failReason)
    {
        failReason = null;

        if (!CanDropFromSlot(slotIndex))
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        slotIndex = box.ResolveUiContextSlot(slotIndex);
        if (slotIndex < 0)
        {
            failReason = GameStrings.Get("error.empty_slot");
            return false;
        }

        string itemId = box.GetUiSlotItemId(slotIndex);
        ItemData data = box.GetItemData(itemId);
        GameObject dropPrefab = WorldDropPrefabResolver.Resolve(data);
        if (data == null || dropPrefab == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        int magicStoneLevel = -1;
        if (MagicStoneRules.IsMagicStone(data))
            magicStoneLevel = box.GetUiMagicStoneLevel(slotIndex);

        // スロットを消す前にレア度を控える。控えないと捨てて拾い直すと Common に戻る。
        ItemRarity droppedRarity = box.GetUiWeaponRarity(slotIndex);
        int droppedRoll = box.GetUiWeaponRoll(slotIndex);
        string droppedAffix = box.GetUiWeaponAffixCode(slotIndex);   // オプション（2026-10-12）も落とし物へ引き継ぐ

        if (!box.TryRemoveOneFromUiSlot(slotIndex))
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        Vector3 spawnPos = ResolveDropSpawnPosition(player.transform);
        Transform parent = DungeonRunLootRoot.Resolve(player.transform);
        // 調べた方と同じ物を出す（worldDropPrefab が空で代わりが引かれた時、スロットを消してから null を出してアイテムが消えていた・2026-11-13 見回り）
        GameObject instance = VfxPrefabUtility.Instantiate(dropPrefab, spawnPos, Quaternion.identity);
        if (instance == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        if (parent != null)
            instance.transform.SetParent(parent, true);

        WorldDroppedItem dropped = instance.GetComponent<WorldDroppedItem>();
        if (dropped != null)
        {
            if (magicStoneLevel > 0)
                dropped.ConfigureMagicStonePickupLevel(magicStoneLevel);

            dropped.ConfigureWeaponRarity(droppedRarity, droppedRoll);
            dropped.ConfigureWeaponAffixes(droppedAffix);
            dropped.LaunchDrop(Vector3.up * DropLaunchUp, AutoPickupBlockSeconds);
        }

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        return true;
    }

    public static bool CanDropEquippedWeapon()
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return false;

        string itemId = box.GetEquippedWeaponItemId();
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = box.GetItemData(itemId);
        return data != null && WorldDropPrefabResolver.Resolve(data) != null;
    }

    public static bool TryDropEquippedWeapon(out string failReason)
    {
        failReason = null;

        if (!CanDropEquippedWeapon())
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        string itemId = box.GetEquippedWeaponItemId();
        ItemData data = box.GetItemData(itemId);
        ItemRarity droppedRarity = box.GetEquippedWeaponRarity();
        int droppedRoll = box.GetEquippedWeaponRoll();
        string droppedAffix = box.GetEquippedAffixCodeForEquipIndex(0);   // オプション（2026-10-12）も落とし物へ引き継ぐ

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        Vector3 spawnPos = ResolveDropSpawnPosition(player.transform);
        Transform parent = DungeonRunLootRoot.Resolve(player.transform);
        GameObject instance = VfxPrefabUtility.Instantiate(WorldDropPrefabResolver.Resolve(data), spawnPos, Quaternion.identity);
        if (instance == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        // 出せてから装備を外す（前は外してから出していて、出せない時に装備が消えた・2026-11-13 見回り）
        box.SetEquippedItemId(0, "");
        box.NotifyEquipmentChangedPublic();

        if (parent != null)
            instance.transform.SetParent(parent, true);

        WorldDroppedItem dropped = instance.GetComponent<WorldDroppedItem>();
        if (dropped != null)
        {
            dropped.ConfigureWeaponRarity(droppedRarity, droppedRoll);
            dropped.ConfigureWeaponAffixes(droppedAffix);
            dropped.LaunchDrop(Vector3.up * DropLaunchUp, AutoPickupBlockSeconds);
        }

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        return true;
    }

    public static bool CanDropEquippedLeftHand()
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return false;

        string itemId = box.GetEquippedLeftHandItemId();
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = box.GetItemData(itemId);
        return data != null && WorldDropPrefabResolver.Resolve(data) != null;
    }

    public static bool TryDropEquippedLeftHand(out string failReason)
    {
        failReason = null;

        if (!CanDropEquippedLeftHand())
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        string itemId = box.GetEquippedLeftHandItemId();
        ItemData data = box.GetItemData(itemId);
        ItemRarity droppedRarity = box.GetEquippedLeftHandRarity();
        int droppedRoll = box.GetEquippedLeftHandRoll();
        string droppedAffix = box.GetEquippedAffixCodeForEquipIndex(ItemBox.EquipSlotLeftHand);   // オプション（2026-10-12）も落とし物へ引き継ぐ

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        Vector3 spawnPos = ResolveDropSpawnPosition(player.transform);
        Transform parent = DungeonRunLootRoot.Resolve(player.transform);
        GameObject instance = VfxPrefabUtility.Instantiate(WorldDropPrefabResolver.Resolve(data), spawnPos, Quaternion.identity);
        if (instance == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        // 出せてから装備を外す（前は外してから出していて、出せない時に装備が消えた・2026-11-13 見回り）
        box.SetEquippedItemId(ItemBox.EquipSlotLeftHand, "");
        box.NotifyEquipmentChangedPublic();

        if (parent != null)
            instance.transform.SetParent(parent, true);

        WorldDroppedItem dropped = instance.GetComponent<WorldDroppedItem>();
        if (dropped != null)
        {
            dropped.ConfigureWeaponRarity(droppedRarity, droppedRoll);
            dropped.ConfigureWeaponAffixes(droppedAffix);
            dropped.LaunchDrop(Vector3.up * DropLaunchUp, AutoPickupBlockSeconds);
        }

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        return true;
    }

    /// <summary>装備スロット（0=武器, 1〜4=体, 5=左手）の中身を捨てられるか。</summary>
    public static bool CanDropEquipSlot(int equipIndex)
    {
        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || equipIndex < 0)
            return false;

        string itemId = box.GetEquippedItemIdForEquipIndex(equipIndex);
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = box.GetItemData(itemId);
        return data != null && WorldDropPrefabResolver.Resolve(data) != null;
    }

    /// <summary>装備スロットの中身をワールドへ捨てる。武器・体装備・左手のすべてに対応する。</summary>
    public static bool TryDropEquipSlot(int equipIndex, out string failReason)
    {
        failReason = null;

        if (!CanDropEquipSlot(equipIndex))
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        string itemId = box.GetEquippedItemIdForEquipIndex(equipIndex);
        ItemData data = box.GetItemData(itemId);
        ItemRarity droppedRarity = box.GetEquippedRarityForEquipIndex(equipIndex);
        int droppedRoll = box.GetEquippedRollForEquipIndex(equipIndex);
        string droppedAffix = box.GetEquippedAffixCodeForEquipIndex(equipIndex);   // オプション（2026-10-12）も落とし物へ引き継ぐ

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        GameObject prefab = WorldDropPrefabResolver.Resolve(data);
        Vector3 spawnPos = ResolveDropSpawnPosition(player.transform);
        GameObject instance = VfxPrefabUtility.Instantiate(prefab, spawnPos, Quaternion.identity);
        if (instance == null)
        {
            failReason = GameStrings.Get("error.cannot_drop_item");
            return false;
        }

        // 生成に成功してから装備を外す（失敗時にアイテムが消えないようにする）。
        box.SetEquippedItemId(equipIndex, "");
        box.NotifyEquipmentChangedPublic();

        Transform parent = DungeonRunLootRoot.Resolve(player.transform);
        if (parent != null)
            instance.transform.SetParent(parent, true);

        WorldDroppedItem dropped = instance.GetComponent<WorldDroppedItem>();
        if (dropped != null)
        {
            dropped.ConfigureWeaponRarity(droppedRarity, droppedRoll);
            dropped.ConfigureWeaponAffixes(droppedAffix);
            dropped.LaunchDrop(Vector3.up * DropLaunchUp, AutoPickupBlockSeconds);
        }

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        return true;
    }

    static Vector3 ResolveDropSpawnPosition(Transform player)
    {
        Vector3 forward = player.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
            forward = Vector3.forward;
        forward.Normalize();

        // 前が壁なら壁の手前に落とす（壁の向こうへ落ちて拾えなくなっていた・2026-11-13 見回り）
        Vector3 from = player.position + Vector3.up * DropUpMeters;
        float reach = DropForwardMeters;
        if (Physics.SphereCast(from, 0.2f, forward, out RaycastHit wall, DropForwardMeters + 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && wall.collider != null && !wall.collider.transform.IsChildOf(player))
            reach = Mathf.Max(0f, wall.distance - 0.3f);
        return from + forward * reach;
    }
}
