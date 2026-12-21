using UnityEngine;

/// <summary>
/// クリック移動方式（InventoryMoveMode）から使う装備操作 API。
/// 既存の EquipXxxFromInventory 系との違い:
///   - すべて「UI スロット index（0〜9=ホットバー, 10〜39=バックパック）」基準で統一する
///   - 装備枠が埋まっている場合は「最初の空き」ではなく、クリックした UI スロットへ入れ替える
/// </summary>
public partial class ItemBox
{
    public const int EquipSlotWeapon = 0;

    public const int BodySlotCount = 4;

    // ───────────────────────────────────────────────
    //  判定
    // ───────────────────────────────────────────────

    /// <summary>UI スロットの中身を武器枠へ装備できるか。空スロットは false。</summary>
    public bool CanEquipUiSlotToWeapon(int uiSlotIndex)
    {
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        ItemData data = GetUiSlotItemData(uiSlotIndex);
        return data != null && data.IsWeapon;
    }

    /// <summary>UI スロットの中身を左手枠へ装備できるか。</summary>
    public bool CanEquipUiSlotToLeftHand(int uiSlotIndex)
    {
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        ItemData data = GetUiSlotItemData(uiSlotIndex);
        return CanEquipToLeftHand(data);
    }

    /// <summary>UI スロットの中身を指定の体装備枠へ装備できるか。</summary>
    public bool CanEquipUiSlotToBody(int uiSlotIndex, int bodySlotIndex)
    {
        if (bodySlotIndex < 0 || bodySlotIndex >= BodySlotCount)
            return false;
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        string id = GetUiSlotItemId(uiSlotIndex);
        return !string.IsNullOrEmpty(id) && CanEquipToBodySlot(id, bodySlotIndex);
    }

    /// <summary>武器枠の中身を指定 UI スロットへ外せるか（入れ替えを含む）。</summary>
    public bool CanUnequipWeaponToUiSlot(int uiSlotIndex)
    {
        if (string.IsNullOrEmpty(GetEquippedWeaponItemId()))
            return false;
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        ItemData occupant = GetUiSlotItemData(uiSlotIndex);
        return occupant == null || occupant.IsWeapon;
    }

    /// <summary>左手枠の中身を指定 UI スロットへ外せるか（入れ替えを含む）。</summary>
    public bool CanUnequipLeftHandToUiSlot(int uiSlotIndex)
    {
        if (string.IsNullOrEmpty(GetEquippedLeftHandItemId()))
            return false;
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        ItemData occupant = GetUiSlotItemData(uiSlotIndex);
        return occupant == null || CanEquipToLeftHand(occupant);
    }

    /// <summary>体装備枠の中身を指定 UI スロットへ外せるか（入れ替えを含む）。</summary>
    public bool CanUnequipBodyToUiSlot(int bodySlotIndex, int uiSlotIndex)
    {
        if (bodySlotIndex < 0 || bodySlotIndex >= BodySlotCount)
            return false;
        if (string.IsNullOrEmpty(GetEquippedBodyItemId(bodySlotIndex)))
            return false;
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        string occupantId = GetUiSlotItemId(uiSlotIndex);
        return string.IsNullOrEmpty(occupantId) || CanEquipToBodySlot(occupantId, bodySlotIndex);
    }

    // ───────────────────────────────────────────────
    //  装備（インベントリ → 装備枠 / 入れ替え対応）
    // ───────────────────────────────────────────────

    /// <summary>UI スロットから武器を装備。装備中の武器は同じ UI スロットへ戻す。</summary>
    public bool EquipWeaponFromUiSlotSwap(int uiSlotIndex)
    {
        if (!CanEquipUiSlotToWeapon(uiSlotIndex))
            return false;

        string raw = GetUiSlotRaw(uiSlotIndex);
        string prevRaw = GetEquippedSlotRaw(EquipSlotWeapon);

        EnsureEquipCapacity(EquipSlotWeapon);
        equippedItemIds[EquipSlotWeapon] = raw;
        PlaceSwappedBackRaw(uiSlotIndex, prevRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>UI スロットから左手装備。装備中の物は同じ UI スロットへ戻す。</summary>
    public bool EquipLeftHandFromUiSlotSwap(int uiSlotIndex)
    {
        if (!CanEquipUiSlotToLeftHand(uiSlotIndex))
            return false;

        string raw = GetUiSlotRaw(uiSlotIndex);
        string prevRaw = GetEquippedSlotRaw(EquipSlotLeftHand);

        EnsureEquipCapacity(EquipSlotLeftHand);
        equippedItemIds[EquipSlotLeftHand] = raw;
        PlaceSwappedBackRaw(uiSlotIndex, prevRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>UI スロットから体装備。装備中の物は同じ UI スロットへ戻す。</summary>
    public bool EquipBodyFromUiSlotSwap(int uiSlotIndex, int bodySlotIndex)
    {
        if (!CanEquipUiSlotToBody(uiSlotIndex, bodySlotIndex))
            return false;

        int equipIndex = bodySlotIndex + 1;
        string raw = GetUiSlotRaw(uiSlotIndex);
        string prevRaw = GetEquippedSlotRaw(equipIndex);

        EnsureEquipCapacity(equipIndex);
        equippedItemIds[equipIndex] = raw;
        PlaceSwappedBackRaw(uiSlotIndex, prevRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    // ───────────────────────────────────────────────
    //  解除（装備枠 → インベントリ / 入れ替え対応）
    // ───────────────────────────────────────────────

    /// <summary>武器枠を指定 UI スロットへ外す。相手が武器なら入れ替える。</summary>
    public bool UnequipWeaponToUiSlot(int uiSlotIndex)
    {
        if (!CanUnequipWeaponToUiSlot(uiSlotIndex))
            return false;

        string equippedRaw = GetEquippedSlotRaw(EquipSlotWeapon);
        string occupantRaw = GetUiSlotRaw(uiSlotIndex);

        EnsureEquipCapacity(EquipSlotWeapon);
        equippedItemIds[EquipSlotWeapon] = occupantRaw ?? "";
        SetUiSlotRaw(uiSlotIndex, equippedRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>左手枠を指定 UI スロットへ外す。相手が左手装備可なら入れ替える。</summary>
    public bool UnequipLeftHandToUiSlot(int uiSlotIndex)
    {
        if (!CanUnequipLeftHandToUiSlot(uiSlotIndex))
            return false;

        string equippedRaw = GetEquippedSlotRaw(EquipSlotLeftHand);
        string occupantRaw = GetUiSlotRaw(uiSlotIndex);

        EnsureEquipCapacity(EquipSlotLeftHand);
        equippedItemIds[EquipSlotLeftHand] = occupantRaw ?? "";
        SetUiSlotRaw(uiSlotIndex, equippedRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>体装備枠を指定 UI スロットへ外す。相手が同部位なら入れ替える。</summary>
    public bool UnequipBodyToUiSlot(int bodySlotIndex, int uiSlotIndex)
    {
        if (!CanUnequipBodyToUiSlot(bodySlotIndex, uiSlotIndex))
            return false;

        int equipIndex = bodySlotIndex + 1;
        string equippedRaw = GetEquippedSlotRaw(equipIndex);
        string occupantRaw = GetUiSlotRaw(uiSlotIndex);

        EnsureEquipCapacity(equipIndex);
        equippedItemIds[equipIndex] = occupantRaw ?? "";
        SetUiSlotRaw(uiSlotIndex, equippedRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>体装備枠のレア度。防具は ItemData 側の値が使われる。</summary>
    public ItemRarity GetEquippedBodyRarity(int bodySlotIndex) =>
        WeaponRaritySlotCodec.ResolveRarity(GetEquippedSlotRaw(bodySlotIndex + 1));

    /// <summary>装備スロット index（0=武器, 1〜4=体, 5=左手）の itemId。</summary>
    public string GetEquippedItemIdForEquipIndex(int equipIndex) => GetEquippedItemId(equipIndex);

    /// <summary>装備スロット index のレア度。</summary>
    public ItemRarity GetEquippedRarityForEquipIndex(int equipIndex) =>
        WeaponRaritySlotCodec.ResolveRarity(GetEquippedSlotRaw(equipIndex));

    /// <summary>装備スロット index の個体値。</summary>
    public int GetEquippedRollForEquipIndex(int equipIndex) =>
        WeaponRaritySlotCodec.ResolveRoll(GetEquippedSlotRaw(equipIndex));

    // ───────────────────────────────────────────────
    //  装備枠どうしの入れ替え
    // ───────────────────────────────────────────────

    /// <summary>体装備枠どうしを raw（レア度・個体値）を保ったまま入れ替える。</summary>
    public bool SwapBodySlotsPreservingRaw(int sourceBodyIndex, int targetBodyIndex)
    {
        if (sourceBodyIndex == targetBodyIndex)
            return false;
        if (sourceBodyIndex < 0 || sourceBodyIndex >= BodySlotCount)
            return false;
        if (targetBodyIndex < 0 || targetBodyIndex >= BodySlotCount)
            return false;

        int sourceEquipIndex = sourceBodyIndex + 1;
        int targetEquipIndex = targetBodyIndex + 1;

        EnsureEquipCapacity(Mathf.Max(sourceEquipIndex, targetEquipIndex));

        string sourceRaw = GetEquippedSlotRaw(sourceEquipIndex);
        string targetRaw = GetEquippedSlotRaw(targetEquipIndex);

        if (!CanEquipToBodySlot(GetItemIdFromRaw(sourceRaw), targetBodyIndex))
            return false;
        if (!CanEquipToBodySlot(GetItemIdFromRaw(targetRaw), sourceBodyIndex))
            return false;

        equippedItemIds[sourceEquipIndex] = targetRaw ?? "";
        equippedItemIds[targetEquipIndex] = sourceRaw ?? "";

        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>武器枠と左手枠を入れ替えられるか。</summary>
    public bool CanSwapWeaponAndLeftHand()
    {
        string weaponId = GetEquippedWeaponItemId();
        string leftId = GetEquippedLeftHandItemId();

        if (string.IsNullOrEmpty(weaponId) && string.IsNullOrEmpty(leftId))
            return false;

        // 武器枠に入れるのは武器のみ。左手枠は武器・盾どちらも可。
        if (!string.IsNullOrEmpty(leftId))
        {
            ItemData leftData = GetItemData(leftId);
            if (leftData == null || !leftData.IsWeapon)
                return false;
        }

        if (!string.IsNullOrEmpty(weaponId) && !CanEquipToLeftHand(GetItemData(weaponId)))
            return false;

        return true;
    }

    /// <summary>武器枠と左手枠の中身を入れ替える。</summary>
    public bool SwapWeaponAndLeftHand()
    {
        if (!CanSwapWeaponAndLeftHand())
            return false;

        EnsureEquipCapacity(EquipSlotLeftHand);

        string weaponRaw = GetEquippedSlotRaw(EquipSlotWeapon);
        string leftRaw = GetEquippedSlotRaw(EquipSlotLeftHand);

        equippedItemIds[EquipSlotWeapon] = leftRaw ?? "";
        equippedItemIds[EquipSlotLeftHand] = weaponRaw ?? "";

        NotifyEquipmentChanged();
        return true;
    }

    // ───────────────────────────────────────────────
    //  内部ヘルパ
    // ───────────────────────────────────────────────

    ItemData GetUiSlotItemData(int uiSlotIndex)
    {
        string id = GetUiSlotItemId(uiSlotIndex);
        return string.IsNullOrEmpty(id) ? null : GetItemData(id);
    }

    /// <summary>
    /// 装備品を出し入れできる UI スロットか。
    /// ホットバー（装備品を置けない）と車両の占有スロット（連続スロットを壊す）は除外する。
    /// </summary>
    bool IsUiSlotAcceptableForEquipment(int uiSlotIndex)
    {
        if (uiSlotIndex < 0 || !IsUiSlotUnlocked(uiSlotIndex))
            return false;

        if (ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex))
            return false;

        // 車両は 1 台で複数スロットを占有するため、素の入れ替えでは扱えない。
        if (VehicleSlotCodec.IsVehicleSlot(GetUiSlotRaw(uiSlotIndex)))
            return false;

        // 束になっているスロットは分割できないので装備の出し入れ対象にしない。
        return GetUiSlotStackCount(uiSlotIndex) <= 1;
    }

    void EnsureEquipCapacity(int equipIndex)
    {
        while (equippedItemIds.Count <= equipIndex)
            equippedItemIds.Add("");
    }

    /// <summary>
    /// 入れ替えで押し出された装備を、装備元と同じ UI スロットへ戻す。
    /// 呼び出し前に CanEquipUiSlotToXxx で受け入れ可能なスロットだと確認済みであること
    /// （ホットバー・車両・スタックは弾いてあるので、ここで溢れて消えることはない）。
    /// </summary>
    void PlaceSwappedBackRaw(int uiSlotIndex, string prevRaw)
    {
        SetUiSlotRaw(uiSlotIndex, prevRaw ?? "");
    }
}
