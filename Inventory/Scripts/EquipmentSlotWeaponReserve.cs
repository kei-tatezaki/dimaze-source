using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 控え武器枠。見た目と操作は武器枠（EquipmentSlotWeapon）と同じで、対象が装備リストの 6 番になる。
/// 武器枠との間でクリック移動すると、手の武器と控えの武器が入れ替わる。
/// </summary>
public class EquipmentSlotWeaponReserve : MonoBehaviour
{
    [Tooltip("空スロット時に表示するスプライト")]
    public Sprite emptySlotSprite;

    const float DoubleTapWindowSeconds = 0.35f;

    Sprite _fallbackEmptySprite;
    bool _subscribed;
    float _lastClickUnscaledTime = float.NegativeInfinity;

    void Awake()
    {
        CacheFallbackEmptySprite();

        EquipmentSlotSelectableSetup.Ensure(gameObject, ItemBox.EquipSlotWeaponReserve);
        EquipmentSlotSelectableSetup.BindClickOnce(gameObject, OnSlotClicked, nameof(OnSlotClicked));
    }

    void OnEnable() => TrySubscribeAndRefresh();

    void Start() => TrySubscribeAndRefresh();

    void OnDisable()
    {
        if (!_subscribed)
            return;

        ItemBox.EquipmentChanged -= RefreshVisual;
        _subscribed = false;
    }

    void TrySubscribeAndRefresh()
    {
        if (!_subscribed)
        {
            ItemBox.EquipmentChanged += RefreshVisual;
            _subscribed = true;
        }

        RefreshVisual();
    }

    /// <summary>
    /// ON: 空いた控え枠の「素手」の絵を、真鍮の拳の絵（体力バー横の装備の印と同じ）にする（2026-11-16）。
    /// 前の hand.png は白い額縁つきの写真のような絵で、ほかの枠（真鍮の縁）から浮いていた。OFF で前の絵。
    /// </summary>
    public static bool UseBrassBareHandsIcon = true;

    /// <summary>空き枠の絵が古い「hand」なら真鍮の拳に差し替える（主武器の枠からも使う）。</summary>
    public static Sprite BrassIfHand(Sprite s)
    {
        if (!UseBrassBareHandsIcon || s == null || s.name != "hand")
            return s;
        Sprite brass = Resources.Load<Sprite>("WeaponHud/BareHands_Icon");
        return brass != null ? brass : s;
    }

    void CacheFallbackEmptySprite()
    {
        if (UseBrassBareHandsIcon && emptySlotSprite != null && emptySlotSprite.name == "hand")
        {
            Sprite brass = Resources.Load<Sprite>("WeaponHud/BareHands_Icon");
            if (brass != null) emptySlotSprite = brass;
        }
        if (emptySlotSprite != null)
        {
            _fallbackEmptySprite = emptySlotSprite;
            return;
        }

        EquipmentSlotVisual.CacheEmptyFrameSprite(GetComponent<Image>(), emptySlotSprite, ref _fallbackEmptySprite);
    }

    /// <summary>
    /// 控え枠クリック。ダブルタップで最初の空きバックパック枠へ外す。
    /// 移動モード中なら確定／入れ替え、そうでなければこの枠から移動モードを開始する。
    /// </summary>
    public void OnSlotClicked()
    {
        ItemBox box = ItemBox.instance;
        if (box == null)
            return;

        var slotRect = transform as RectTransform;

        float now = Time.unscaledTime;
        bool isDoubleTap = now - _lastClickUnscaledTime <= DoubleTapWindowSeconds;
        _lastClickUnscaledTime = now;

        if (isDoubleTap
            && ItemBoxUI.AllowsInventoryItemManipulation
            && !string.IsNullOrEmpty(box.GetEquippedReserveWeaponItemId())
            && (!InventoryMoveMode.IsActive || InventoryMoveMode.Kind == InventoryMoveMode.SourceKind.ReserveWeapon))
        {
            _lastClickUnscaledTime = float.NegativeInfinity;
            int backpackSlot = box.FindFirstEmptyInventorySlotIndex();
            if (backpackSlot >= 0 && box.UnequipReserveWeaponToUiSlot(ItemBoxUiSlots.BackpackToUiIndex(backpackSlot)))
            {
                InventoryMoveMode.Cancel();
                ItemBoxUI.instance?.RefreshAllSlotsUI();
                RefreshVisual();
            }
            else
            {
                InventoryMoveMode.FlashInvalid(slotRect);
                InventoryMoveMode.Cancel();
            }
            return;
        }

        var result = InventoryEquipClickRouter.CommitToReserveWeaponSlot(slotRect);
        if (result != InventoryEquipClickRouter.Result.NotHandled)
        {
            RefreshVisual();
            return;
        }

        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        if (string.IsNullOrEmpty(box.GetEquippedReserveWeaponItemId()))
            return;

        InventoryMoveMode.BeginFromReserveWeapon(slotRect);
    }

    public void RefreshVisual()
    {
        var frameImage = GetComponent<Image>();
        if (frameImage == null)
            return;

        CacheFallbackEmptySprite();
        // 2026-11-16: 枠の絵（emptySlotSprite）が空のプレハブでは、今の Image の「hand」を拾っていて拳に変わっていなかった
        Sprite empty = BrassIfHand(emptySlotSprite != null ? emptySlotSprite : _fallbackEmptySprite);

        ItemBox box = ItemBox.instance;
        if (box == null)
        {
            EquipmentSlotVisual.Apply(transform, frameImage, empty, null, null, ItemRarity.Common);
            return;
        }

        string id = box.GetEquippedReserveWeaponItemId();
        Sprite icon = !string.IsNullOrEmpty(id) ? box.GetItemIconSprite(id) : null;
        EquipmentSlotVisual.Apply(transform, frameImage, empty, icon, id, box.GetEquippedReserveWeaponRarity());
    }
}
