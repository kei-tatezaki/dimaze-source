using System;

/// <summary>
/// 控え武器枠（装備リストの 6 番）。
///
/// <para>
/// 手に持っている武器は従来どおり枠 0 のまま。持ち替えは「枠 0 と枠 6 の中身を入れ替える」だけなので、
/// 攻撃・ステータス・見た目・当たり判定・スキルの武器条件・武器ドロップなど、
/// 枠 0 を読んでいる側は控え枠の存在を知らなくてよい（EquipmentChanged で全部張り替わる）。
/// </para>
/// <para>
/// 中身は raw（wr:itemId:rarity:roll）のまま動かすので、レア度・個体値は持ち替えても保たれる。
/// 控えの武器は性能に一切乗らない（ステータスは手に持っている枠 0 だけ）。
/// </para>
/// </summary>
public partial class ItemBox
{
    public const int EquipSlotWeaponReserve = 6;

    /// <summary>装備リストの枠数（0=武器, 1〜4=防具, 5=左手, 6=控え武器）。</summary>
    public const int EquipSlotCount = 7;

    /// <summary>手の武器と控えの武器を入れ替えた直後（持ち替えの音・HUD 用）。</summary>
    public static event Action WeaponsSwapped;

    public string GetEquippedReserveWeaponItemId() => GetEquippedItemId(EquipSlotWeaponReserve);

    public ItemRarity GetEquippedReserveWeaponRarity() =>
        WeaponRaritySlotCodec.ResolveRarity(GetEquippedSlotRaw(EquipSlotWeaponReserve));

    // ───────────────────────────────────────────────
    //  持ち替え（手 ⇔ 控え）
    // ───────────────────────────────────────────────

    /// <summary>
    /// 持ち替えられるか。どちらか片方にでも武器があれば可。
    /// 控えが空なら「手の武器を控えへしまって素手になる」、手が空なら「控えを手に取る」。
    /// </summary>
    public bool CanSwapActiveAndReserveWeapon() =>
        !string.IsNullOrEmpty(GetEquippedWeaponItemId())
        || !string.IsNullOrEmpty(GetEquippedReserveWeaponItemId());

    /// <summary>手の武器と控えの武器を入れ替える。体の状態（攻撃中など）の判定は呼び出し側で行うこと。</summary>
    public bool SwapActiveAndReserveWeapon()
    {
        if (!CanSwapActiveAndReserveWeapon())
            return false;

        EnsureEquipCapacity(EquipSlotWeaponReserve);

        string activeRaw = GetEquippedSlotRaw(EquipSlotWeapon);
        string reserveRaw = GetEquippedSlotRaw(EquipSlotWeaponReserve);

        equippedItemIds[EquipSlotWeapon] = reserveRaw ?? "";
        equippedItemIds[EquipSlotWeaponReserve] = activeRaw ?? "";

        NotifyEquipmentChanged();
        WeaponsSwapped?.Invoke();
        return true;
    }

    // ───────────────────────────────────────────────
    //  インベントリ ⇔ 控え枠
    // ───────────────────────────────────────────────

    public bool CanEquipUiSlotToReserveWeapon(int uiSlotIndex) => CanEquipUiSlotToWeapon(uiSlotIndex);

    /// <summary>UI スロットから控え枠へ装備。控え枠にあった武器は同じ UI スロットへ戻す。</summary>
    public bool EquipReserveWeaponFromUiSlotSwap(int uiSlotIndex)
    {
        if (!CanEquipUiSlotToReserveWeapon(uiSlotIndex))
            return false;

        string raw = GetUiSlotRaw(uiSlotIndex);
        string prevRaw = GetEquippedSlotRaw(EquipSlotWeaponReserve);

        EnsureEquipCapacity(EquipSlotWeaponReserve);
        equippedItemIds[EquipSlotWeaponReserve] = raw;
        PlaceSwappedBackRaw(uiSlotIndex, prevRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>
    /// インベントリ（ドラッグ・右クリックの「装備」）から控え枠へ。
    /// 控えにあった武器は最初の空きへ戻す。
    /// </summary>
    public bool EquipReserveWeaponFromInventory(int uiSlotIndex)
    {
        if (uiSlotIndex < 0)
            return false;

        string raw = GetUiSlotRaw(uiSlotIndex);
        ItemData data = GetItemData(GetItemIdFromRaw(raw));
        if (data == null || !data.IsWeapon)
            return false;

        string prevRaw = GetEquippedSlotRaw(EquipSlotWeaponReserve);
        EnsureEquipCapacity(EquipSlotWeaponReserve);
        equippedItemIds[EquipSlotWeaponReserve] = raw;
        SetUiSlotRaw(uiSlotIndex, "");
        if (!string.IsNullOrEmpty(prevRaw))
            AddRawToInventoryFirstEmpty(prevRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>控え枠の中身を指定 UI スロットへ外せるか（相手が武器なら入れ替え）。</summary>
    public bool CanUnequipReserveWeaponToUiSlot(int uiSlotIndex)
    {
        if (string.IsNullOrEmpty(GetEquippedReserveWeaponItemId()))
            return false;
        if (!IsUiSlotAcceptableForEquipment(uiSlotIndex))
            return false;

        ItemData occupant = GetUiSlotItemData(uiSlotIndex);
        return occupant == null || occupant.IsWeapon;
    }

    public bool UnequipReserveWeaponToUiSlot(int uiSlotIndex)
    {
        if (!CanUnequipReserveWeaponToUiSlot(uiSlotIndex))
            return false;

        string equippedRaw = GetEquippedSlotRaw(EquipSlotWeaponReserve);
        string occupantRaw = GetUiSlotRaw(uiSlotIndex);

        EnsureEquipCapacity(EquipSlotWeaponReserve);
        equippedItemIds[EquipSlotWeaponReserve] = occupantRaw ?? "";
        SetUiSlotRaw(uiSlotIndex, equippedRaw);

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    /// <summary>拾った武器を、控え枠が空のときだけ控えへ入れる（手が埋まっているとき用）。</summary>
    public bool TryAutoEquipReserveWeaponIfEmpty(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !string.IsNullOrEmpty(GetEquippedReserveWeaponItemId()))
            return false;

        ItemData data = GetItemData(itemId);
        if (data == null || !data.IsWeapon)
            return false;

        int uiSlot = FindUiSlotForItemId(itemId);
        return uiSlot >= 0 && EquipReserveWeaponFromInventory(uiSlot);
    }
}
