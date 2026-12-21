using UnityEngine;

/// <summary>
/// ItemBox の武器レア度・個体値まわり。スロット raw に埋めた値の読み書きを担当する。
/// 保存形式は WeaponRaritySlotCodec（Common かつ個体値中央なら素の itemId のまま）。
/// </summary>
public partial class ItemBox
{
    // ───────────────────────────────────────────────
    //  raw の取得
    // ───────────────────────────────────────────────

    /// <summary>装備スロットの raw 文字列（レア度・個体値込み）。0=武器, 5=左手。</summary>
    public string GetEquippedSlotRaw(int slotIndex)
    {
        if (slotIndex < 0 || equippedItemIds == null || slotIndex >= equippedItemIds.Count)
            return "";

        return equippedItemIds[slotIndex] ?? "";
    }

    // ───────────────────────────────────────────────
    //  レア度・個体値の取得
    // ───────────────────────────────────────────────

    public ItemRarity GetInventoryWeaponRarity(int backpackSlotIndex) =>
        WeaponRaritySlotCodec.ResolveRarity(GetInventorySlotRaw(backpackSlotIndex));

    public ItemRarity GetHotbarWeaponRarity(int hotbarIndex) =>
        WeaponRaritySlotCodec.ResolveRarity(GetHotbarSlotRaw(hotbarIndex));

    public ItemRarity GetUiWeaponRarity(int uiSlotIndex) =>
        WeaponRaritySlotCodec.ResolveRarity(GetUiSlotRaw(uiSlotIndex));

    public int GetInventoryWeaponRoll(int backpackSlotIndex) =>
        WeaponRaritySlotCodec.ResolveRoll(GetInventorySlotRaw(backpackSlotIndex));

    public int GetUiWeaponRoll(int uiSlotIndex) =>
        WeaponRaritySlotCodec.ResolveRoll(GetUiSlotRaw(uiSlotIndex));

    /// <summary>装備中の武器のレア度。未装備なら Common。</summary>
    public ItemRarity GetEquippedWeaponRarity() =>
        WeaponRaritySlotCodec.ResolveRarity(GetEquippedSlotRaw(0));

    public int GetEquippedWeaponRoll() =>
        WeaponRaritySlotCodec.ResolveRoll(GetEquippedSlotRaw(0));

    public ItemRarity GetEquippedLeftHandRarity() =>
        WeaponRaritySlotCodec.ResolveRarity(GetEquippedSlotRaw(EquipSlotLeftHand));

    public int GetEquippedLeftHandRoll() =>
        WeaponRaritySlotCodec.ResolveRoll(GetEquippedSlotRaw(EquipSlotLeftHand));

    // ── オプション（2026-10-12）──

    /// <summary>装備中の武器のオプション。未装備なら空。</summary>
    public WeaponAffixSet GetEquippedWeaponAffixes() =>
        WeaponRaritySlotCodec.ResolveAffixes(GetEquippedSlotRaw(0));

    public WeaponAffixSet GetUiWeaponAffixes(int uiSlotIndex) =>
        WeaponRaritySlotCodec.ResolveAffixes(GetUiSlotRaw(uiSlotIndex));

    public WeaponAffixSet GetEquippedAffixesForEquipIndex(int equipIndex) =>
        WeaponRaritySlotCodec.ResolveAffixes(GetEquippedSlotRaw(equipIndex));

    /// <summary>スロットのオプション文字列（落とすときに落とし物へ引き継ぐ）。</summary>
    public string GetUiWeaponAffixCode(int uiSlotIndex) =>
        WeaponRaritySlotCodec.ResolveAffixCode(GetUiSlotRaw(uiSlotIndex));

    public string GetEquippedAffixCodeForEquipIndex(int equipIndex) =>
        WeaponRaritySlotCodec.ResolveAffixCode(GetEquippedSlotRaw(equipIndex));

    // ───────────────────────────────────────────────
    //  スナップショット（実効ステータス）
    // ───────────────────────────────────────────────

    public WeaponStatSnapshot ResolveEquippedWeaponSnapshot() =>
        WeaponStatSnapshot.ResolveFromRaw(this, GetEquippedSlotRaw(0));

    public WeaponStatSnapshot ResolveEquippedLeftHandSnapshot() =>
        WeaponStatSnapshot.ResolveFromRaw(this, GetEquippedSlotRaw(EquipSlotLeftHand));

    public WeaponStatSnapshot ResolveInventoryWeaponSnapshot(int backpackSlotIndex) =>
        WeaponStatSnapshot.ResolveFromRaw(this, GetInventorySlotRaw(backpackSlotIndex));

    public WeaponStatSnapshot ResolveUiWeaponSnapshot(int uiSlotIndex) =>
        WeaponStatSnapshot.ResolveFromRaw(this, GetUiSlotRaw(uiSlotIndex));

    // ───────────────────────────────────────────────
    //  追加（拾得）
    // ───────────────────────────────────────────────

    /// <summary>
    /// レア度付きで武器をインベントリへ入れられるか。
    /// 武器は maxStack=1 かつホットバー不可なので、空きスロットが 1 つあるかだけ見ればよい。
    /// </summary>
    public bool CanAddWeaponToInventory(string itemId, ItemRarity rarity)
    {
        ItemData data = GetItemData(itemId);
        if (!WeaponRarityRules.SupportsRarity(data))
            return CanAddItemToInventory(itemId);

        return FindFirstEmptyInventorySlotIndex() >= 0;
    }

    /// <summary>手（武器枠）が空で、これが武器なら true。バックパックが満杯でも、手へ直接持たせられる（2026-10-19）。</summary>
    public bool CanEquipWeaponDirectIfHandEmpty(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !string.IsNullOrEmpty(GetEquippedWeaponItemId()))
            return false;
        ItemData data = GetItemData(itemId);
        return data != null && data.IsWeapon;
    }

    /// <summary>
    /// 手が空なら、バックパックを通さずに武器を直接手へ持たせる（レア度・個体値・オプション付き）。
    /// 2026-10-19 本人「武器を持っていないときはバックパックが満杯でも武器は拾って装備するように」。
    /// </summary>
    public bool TryEquipWeaponDirectIfHandEmpty(string itemId, ItemRarity rarity, int roll, string affixCode)
    {
        if (!CanEquipWeaponDirectIfHandEmpty(itemId))
            return false;
        ItemData data = GetItemData(itemId);
        string raw = itemId;
        if (WeaponRarityRules.SupportsRarity(data))
        {
            if (string.IsNullOrEmpty(affixCode) && WeaponAffixRules.CountFor(rarity) > 0)
                affixCode = WeaponAffixRules.Roll(data, rarity).Encode();
            raw = WeaponRaritySlotCodec.Encode(itemId, rarity, roll, affixCode);
        }
        while (equippedItemIds.Count <= 0) equippedItemIds.Add("");
        equippedItemIds[0] = raw;
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public bool TryAddWeaponToInventory(string itemId, ItemRarity rarity) =>
        TryAddWeaponToInventory(itemId, rarity, WeaponRarityRules.NeutralRoll);

    public bool TryAddWeaponToInventory(string itemId, ItemRarity rarity, int roll) =>
        TryAddWeaponToInventory(itemId, rarity, roll, null);

    /// <summary>
    /// レア度・個体値・オプション付きで武器をインベントリへ入れる。武器以外は従来経路へ委譲する。
    /// <para>
    /// <paramref name="affixCode"/> が空で、レア度がオプションの付く値なら<b>ここで抽選する</b>。
    /// 一度抽選した武器はオプションが空にならないので、落として拾い直しても引き直しにはならない。
    /// </para>
    /// </summary>
    public bool TryAddWeaponToInventory(string itemId, ItemRarity rarity, int roll, string affixCode)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = GetItemData(itemId);
        if (data == null)
        {
            Debug.LogWarning($"[ItemBox] 未登録の itemId: {itemId}");
            return false;
        }

        if (!WeaponRarityRules.SupportsRarity(data))
            return TryAddItemToInventory(itemId);

        if (inventoryItemIds == null)
            return false;

        if (string.IsNullOrEmpty(affixCode) && WeaponAffixRules.CountFor(rarity) > 0)
            affixCode = WeaponAffixRules.Roll(data, rarity).Encode();

        string raw = WeaponRaritySlotCodec.Encode(itemId, rarity, roll, affixCode);

        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            if (!string.IsNullOrEmpty(inventoryItemIds[i]))
                continue;

            inventoryItemIds[i] = raw;
            NotifyInventoryChanged();

            // 自動装備は UI スロット経由で raw ごと移動するので、レア度も個体値も引き継がれる。
            TryAutoEquipPickupItem(itemId);
            return true;
        }

        Debug.LogWarning("[ItemBox] インベントリが満杯です。");
        return false;
    }

    // ───────────────────────────────────────────────
    //  raw を保ったままの移動（装備 ⇔ インベントリ）
    // ───────────────────────────────────────────────

    /// <summary>raw（レア度・個体値込み）のまま最初の空きスロットへ戻す。</summary>
    void AddRawToInventoryFirstEmpty(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return;

        if (!WeaponRaritySlotCodec.TryParse(raw, out string itemId, out ItemRarity rarity, out int roll))
        {
            AddToInventoryFirstEmpty(raw);
            return;
        }

        if (!TryAddWeaponToInventory(itemId, rarity, roll, WeaponRaritySlotCodec.ResolveAffixCode(raw)))
            Debug.LogWarning($"[ItemBox] {itemId} を戻せませんでした（インベントリ満杯）。");
    }

    /// <summary>raw（レア度・個体値込み）のまま指定スロットへ戻す。</summary>
    bool PlaceRawIntoInventory(string raw, int toSlot)
    {
        if (string.IsNullOrEmpty(raw) || inventoryItemIds == null || toSlot < 0)
            return false;

        if (!WeaponRaritySlotCodec.IsEncoded(raw))
            return PlaceIntoInventory(raw, toSlot);

        if (!IsInventorySlotUnlocked(toSlot))
            return false;

        while (inventoryItemIds.Count <= toSlot)
            inventoryItemIds.Add("");

        if (!string.IsNullOrEmpty(inventoryItemIds[toSlot]))
            return false;

        inventoryItemIds[toSlot] = raw;
        NotifyInventoryChanged();
        return true;
    }
}
