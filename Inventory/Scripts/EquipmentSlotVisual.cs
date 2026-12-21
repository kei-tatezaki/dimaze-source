using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 装備枠 UI の枠スプライトと Icon 子を更新する共通処理。
/// </summary>
static class EquipmentSlotVisual
{
    static readonly Color EquippedFrameTint = new(1f, 1f, 1f, 0.22f);

    /// <summary>
    /// 施錠中の枠。**触れないものが真鍮より目立ってはいけない**（設計 Docs/Hub_ShopScene_Design.md §4-3）。
    /// これが無かったせいで、プレハブ側で枠を暗くしても
    /// <see cref="Apply"/> が毎回 <c>Color.white</c> で塗り直していた。
    /// </summary>
    static readonly Color LockedFrameTint = new(0.42f, 0.40f, 0.37f, 0.38f);

    public static void CacheEmptyFrameSprite(Image frameImage, Sprite assignedEmptySprite, ref Sprite cachedEmptySprite)
    {
        if (assignedEmptySprite != null)
        {
            cachedEmptySprite = assignedEmptySprite;
            return;
        }

        if (cachedEmptySprite != null || frameImage == null || frameImage.sprite == null)
            return;

        cachedEmptySprite = frameImage.sprite;
    }

    /// <summary>
    /// 装備枠の見た目を更新する。
    /// equippedItemId / rarity を渡すと、バックパックと同じレア度塗りを枠内に入れる。
    /// </summary>
    public static void Apply(
        Transform slotRoot,
        Image frameImage,
        Sprite emptyFrameSprite,
        Sprite itemIcon,
        string equippedItemId,
        ItemRarity rarity,
        bool locked = false)
    {
        Apply(slotRoot, frameImage, emptyFrameSprite, itemIcon, locked);

        if (slotRoot != null)
            ItemBoxSlotDisplaySync.ApplyRarityFillForItem(slotRoot, ItemBox.instance, equippedItemId, rarity);
    }

    /// <param name="locked">まだ開放していない枠。暗く沈め、アイコンも出さない。</param>
    public static void Apply(
        Transform slotRoot,
        Image frameImage,
        Sprite emptyFrameSprite,
        Sprite itemIcon,
        bool locked = false)
    {
        if (slotRoot == null || frameImage == null)
            return;

        Sprite frame = emptyFrameSprite != null ? emptyFrameSprite : frameImage.sprite;
        bool hasIcon = !locked && IsUsableIcon(itemIcon);

        if (hasIcon && UiTheme.SlotEmpty != null)
        {
            // 装備中は空き枠の絵（素手など）を薄く残すのをやめ、持ち物の枠と同じ真鍮の八角形を敷く（2026-10-26）
            InventorySlotSkin.ApplyFrame(frameImage, unlocked: true);
        }
        else if (frame != null)
        {
            frameImage.sprite = frame;
            frameImage.preserveAspect = false;
            frameImage.color = locked ? LockedFrameTint : (hasIcon ? EquippedFrameTint : Color.white);
        }
        else
        {
            frameImage.color = Color.clear;
        }

        HideLegacyBackdrop(slotRoot);
        Image iconImage = ResolveIconImage(slotRoot);

        if (hasIcon)
        {
            ConfigureIconImage(iconImage);
            ApplyEquippedIconLayout(iconImage.rectTransform);
            iconImage.enabled = true;
            iconImage.sprite = itemIcon;
            iconImage.gameObject.SetActive(true);
            iconImage.transform.SetAsLastSibling();
            return;
        }

        iconImage.enabled = false;
        iconImage.sprite = null;
        if (iconImage.rectTransform != null)
            iconImage.rectTransform.localScale = Vector3.one;
        iconImage.gameObject.SetActive(false);
    }

    static bool IsUsableIcon(Sprite sprite) =>
        sprite != null && sprite.texture != null;

    static void HideLegacyBackdrop(Transform slotRoot)
    {
        Transform backdropTransform = slotRoot.Find("IconBackdrop");
        if (backdropTransform == null)
            return;

        backdropTransform.gameObject.SetActive(false);
    }

    static Image ResolveIconImage(Transform slotRoot)
    {
        Transform iconTransform = slotRoot.Find("Icon");
        if (iconTransform == null)
        {
            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconTransform = iconGo.transform;
            iconTransform.SetParent(slotRoot, false);
            iconTransform.SetAsLastSibling();

            var iconRect = iconTransform as RectTransform;
            iconRect.anchorMin = new Vector2(0.08f, 0.08f);
            iconRect.anchorMax = new Vector2(0.92f, 0.92f);
            iconRect.offsetMin = Vector2.zero;
            iconRect.offsetMax = Vector2.zero;
        }

        return iconTransform.GetComponentOrNull<Image>() ?? iconTransform.gameObject.AddComponent<Image>();
    }

    static void ApplyEquippedIconLayout(RectTransform iconRect)
    {
        if (iconRect == null)
            return;

        iconRect.anchorMin = new Vector2(0.08f, 0.08f);
        iconRect.anchorMax = new Vector2(0.92f, 0.92f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;
        iconRect.localScale = Vector3.one;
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
