using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ItemBox のスロット表示を任意 Transform 群へ同期する。</summary>
public static class ItemBoxSlotDisplaySync
{
    static readonly Regex SlotNameRegex = new(@"^Slot(\d+)$", RegexOptions.Compiled);

    public struct Style
    {
        public Color BaseFrameColor;
        public Color ExpandedFrameColor;
        public Color LockedFrameColor;
        public Color HotbarFrameColor;
        public Color HotbarExpandedFrameColor;
        public Color HotbarLockedFrameColor;
        public Sprite EmptySlotSprite;

        public static Style FromItemBoxUi(ItemBoxUI ui, Sprite emptySprite)
        {
            if (ui == null)
                return Default(emptySprite);

            return new Style
            {
                BaseFrameColor = ui.BaseSlotFrameColor,
                ExpandedFrameColor = ui.ExpandedSlotFrameColor,
                LockedFrameColor = ui.LockedSlotFrameColor,
                HotbarFrameColor = ui.HotbarSlotFrameColor,
                HotbarExpandedFrameColor = ui.HotbarExpandedSlotFrameColor,
                HotbarLockedFrameColor = ui.HotbarLockedSlotFrameColor,
                EmptySlotSprite = emptySprite,
            };
        }

        public static Style Default(Sprite emptySprite)
        {
            return new Style
            {
                BaseFrameColor = Color.white,
                ExpandedFrameColor = new Color(0.72f, 0.84f, 1f, 1f),
                LockedFrameColor = new Color(0.35f, 0.35f, 0.38f, 0.75f),
                HotbarFrameColor = new Color(0.62f, 0.78f, 1f, 1f),
                HotbarExpandedFrameColor = new Color(0.78f, 0.90f, 1f, 1f),
                HotbarLockedFrameColor = new Color(0.30f, 0.38f, 0.52f, 0.75f),
                EmptySlotSprite = emptySprite,
            };
        }
    }

    public static void RefreshSlotTransform(Transform slotTransform, int uiSlotIndex, Style style)
    {
        if (slotTransform == null || ItemBox.instance == null)
            return;

        ApplySlotVisual(slotTransform, uiSlotIndex, style, ItemBox.instance);
    }

    public static void RefreshRoot(
        Transform slotRoot,
        Style style,
        bool showOnlyUnlockedSlots,
        int visibleHotbarSlots = -1,
        int visibleBackpackSlots = -1)
    {
        if (slotRoot == null || ItemBox.instance == null)
            return;

        ItemBox box = ItemBox.instance;
        int hotbarVisible = visibleHotbarSlots >= 0
            ? visibleHotbarSlots
            : box.GetUnlockedHotbarSlotCount();
        int backpackVisible = visibleBackpackSlots >= 0
            ? visibleBackpackSlots
            : box.GetUnlockedInventorySlotCount();

        foreach (Transform t in slotRoot.GetComponentsInChildren<Transform>(true))
        {
            if (t == null)
                continue;

            Match match = SlotNameRegex.Match(t.name);
            if (!match.Success)
                continue;

            int slotIndex = ResolveSlotIndex(t, match);
            if (slotIndex < 0)
                continue;

            bool isHotbar = ItemBoxUiSlots.IsHotbarUiSlot(slotIndex);
            bool shouldShow = isHotbar
                ? ItemBoxUiSlots.ToHotbarIndex(slotIndex) < hotbarVisible
                : ItemBoxUiSlots.ToBackpackIndex(slotIndex) < backpackVisible;

            if (showOnlyUnlockedSlots)
                t.gameObject.SetActive(shouldShow);

            if (!shouldShow)
                continue;

            ApplySlotVisual(t, slotIndex, style, box);
        }
    }

    static void ApplySlotVisual(Transform slotTransform, int slotIndex, Style style, ItemBox box)
    {
        string id = box.GetUiSlotItemId(slotIndex);
        Image frameImage = slotTransform.GetComponent<Image>();
        Image iconImage = GetSlotIconImage(slotTransform);
        bool unlocked = box.IsUiSlotUnlocked(slotIndex);
        bool expanded = box.IsExpandedUiSlot(slotIndex);
        bool isHotbar = ItemBoxUiSlots.IsHotbarUiSlot(slotIndex);
        ApplyFrameColor(frameImage, style, unlocked, expanded, isHotbar);

        if (!unlocked)
        {
            HideIcon(iconImage);
            ApplyRaritySlotFill(slotTransform, box, slotIndex, null);
            return;
        }

        if (string.IsNullOrEmpty(id))
        {
            HideIcon(iconImage);
            ApplyRaritySlotFill(slotTransform, box, slotIndex, null);
            if (frameImage != null && style.EmptySlotSprite != null)
            {
                frameImage.sprite = style.EmptySlotSprite;
                frameImage.preserveAspect = false;
                ApplyFrameColor(frameImage, style, true, expanded, isHotbar);
            }

            return;
        }

        Sprite icon = box.GetItemIconSprite(id);
        if (icon == null || iconImage == null)
        {
            HideIcon(iconImage);
            return;
        }

        ConfigureIconImage(iconImage);
        iconImage.enabled = true;
        iconImage.sprite = icon;
        iconImage.gameObject.SetActive(true);

        // 中身があるスロットは枠をレア度色にする。
        // 空きスロットとロック中は既存の配色のままにして、区別が消えないようにする。
        ApplyRaritySlotFill(slotTransform, box, slotIndex, id);
    }

    /// <summary>スロット内側のレア度塗りの濃さ。ItemBoxUI 側と揃えている。</summary>
    const float RaritySlotFillAlpha = 0.45f;

    /// <summary>
    /// スロットの内側をレア度色で塗る。
    /// スロット本体の Image は枠スプライトなので色が乗らない。
    /// アイコンの背面に専用の塗りつぶし子（RarityFill）を作ってそこへ入れる。
    /// </summary>
    static void ApplyRaritySlotFill(Transform slot, ItemBox box, int slotIndex, string itemId)
    {
        Image fill = ResolveRarityFillImage(slot);
        if (fill == null)
            return;

        if (box == null || string.IsNullOrEmpty(itemId))
        {
            fill.enabled = false;
            return;
        }

        ItemData data = box.GetItemData(itemId);
        if (data == null)
        {
            fill.enabled = false;
            return;
        }

        ItemRarity rarity = WeaponRarityRules.SupportsRarity(data)
            ? box.GetUiWeaponRarity(slotIndex)
            : MagicStoneRules.UsesRarityTiers(data)
                ? MagicStoneRules.RarityFromLevel(box.GetUiMagicStoneLevel(slotIndex))
                : data.rarity;

        // 四角い色の塗り → 八角形の内側をなぞる色の輪（2026-10-26）
        InventorySlotSkin.ApplyRarityFill(fill, rarity);
        fill.enabled = true;
    }

    /// <summary>
    /// 装備枠など、UI スロット index を持たない枠へレア度塗りを適用する。
    /// itemId が空なら塗りを消す。
    /// </summary>
    public static void ApplyRarityFillForItem(Transform slot, ItemBox box, string itemId, ItemRarity rarity)
    {
        Image fill = ResolveRarityFillImage(slot);
        if (fill == null)
            return;

        if (box == null || string.IsNullOrEmpty(itemId))
        {
            fill.enabled = false;
            return;
        }

        ItemData data = box.GetItemData(itemId);
        if (data == null)
        {
            fill.enabled = false;
            return;
        }

        ItemRarity resolved = WeaponRarityRules.SupportsRarity(data) ? rarity : data.rarity;

        InventorySlotSkin.ApplyRarityFill(fill, resolved);
        fill.enabled = true;
    }

    static Image ResolveRarityFillImage(Transform slot)
    {
        if (slot == null)
            return null;

        Transform found = slot.Find("RarityFill");
        if (found == null)
        {
            var go = new GameObject("RarityFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            found = go.transform;
            found.SetParent(slot, false);

            var rt = (RectTransform)found;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;

            var img = go.GetComponent<Image>();
            img.raycastTarget = false;

            found.SetAsFirstSibling();
        }

        return found.GetComponent<Image>();
    }

    static void ApplyFrameColor(Image frameImage, Style style, bool unlocked, bool expanded, bool isHotbar)
    {
        if (frameImage == null)
            return;

        // 枠は真鍮の八角形に統一（2026-10-26）。Style の色分けは使わない。
        InventorySlotSkin.ApplyFrame(frameImage, unlocked);
        if (frameImage.sprite == UiTheme.SlotEmpty)
            return;

        if (!unlocked)
        {
            frameImage.color = isHotbar ? style.HotbarLockedFrameColor : style.LockedFrameColor;
            return;
        }

        if (isHotbar)
            frameImage.color = expanded ? style.HotbarExpandedFrameColor : style.HotbarFrameColor;
        else
            frameImage.color = expanded ? style.ExpandedFrameColor : style.BaseFrameColor;
    }

    static void HideIcon(Image iconImage)
    {
        if (iconImage == null)
            return;

        iconImage.enabled = false;
        iconImage.sprite = null;
        iconImage.gameObject.SetActive(false);
    }

    static int ResolveSlotIndex(Transform slot, Match match)
    {
        var slotUi = slot.GetComponent<ItemSlotUI>();
        if (slotUi != null)
            return slotUi.ResolvedSlotIndex;

        return int.TryParse(match.Groups[1].Value, out int index) ? index : -1;
    }

    static Image GetSlotIconImage(Transform slot)
    {
        Transform iconChild = slot.Find("Icon");
        return iconChild != null ? iconChild.GetComponent<Image>() : null;
    }

    static void ConfigureIconImage(Image image)
    {
        if (image == null)
            return;

        image.material = null;
        image.type = Image.Type.Simple;
        image.color = Color.white;
        image.raycastTarget = false;
        image.preserveAspect = true;
    }
}
