using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 武器装備枠。Button の OnClick から OnSlotClicked が呼ばれる前提。
/// </summary>
public class EquipmentSlotWeapon : MonoBehaviour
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

        EquipmentSlotSelectableSetup.Ensure(gameObject, ItemBox.EquipSlotWeapon);
        EquipmentSlotSelectableSetup.BindClickOnce(gameObject, OnSlotClicked, nameof(OnSlotClicked));
    }

    void OnEnable()
    {
        TrySubscribeAndRefresh();
    }

    void Start()
    {
        TrySubscribeAndRefresh();
    }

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

    void CacheFallbackEmptySprite()
    {
        var frameImage = GetComponent<Image>();
        if (emptySlotSprite != null)
        {
            _fallbackEmptySprite = emptySlotSprite;
            return;
        }

        var slotUi = GetComponent<WeaponSlotUI>();
        if (slotUi != null && slotUi.emptySlotSprite != null)
        {
            emptySlotSprite = slotUi.emptySlotSprite;
            _fallbackEmptySprite = slotUi.emptySlotSprite;
            return;
        }

        EquipmentSlotVisual.CacheEmptyFrameSprite(frameImage, emptySlotSprite, ref _fallbackEmptySprite);
    }

    /// <summary>
    /// 武器枠クリック。
    /// ダブルタップなら最初の空きバックパック枠へ外す。
    /// 移動モード中なら装備確定／入れ替え、そうでなければこの枠から移動モードを開始する。
    /// </summary>
    public void OnSlotClicked()
    {
        var box = ItemBox.instance;
        if (box == null) return;

        var slotRect = transform as RectTransform;

        // ===== ダブルタップ：最初の空きバックパック枠へ外す =====
        float now = Time.unscaledTime;
        bool isDoubleTap = now - _lastClickUnscaledTime <= DoubleTapWindowSeconds;
        _lastClickUnscaledTime = now;

        if (isDoubleTap
            && ItemBoxUI.AllowsInventoryItemManipulation
            && !string.IsNullOrEmpty(box.GetEquippedWeaponItemId())
            && (!InventoryMoveMode.IsActive || InventoryMoveMode.Kind == InventoryMoveMode.SourceKind.Weapon))
        {
            _lastClickUnscaledTime = float.NegativeInfinity; // 3連打で再び移動モードに入らないように
            if (TryUnequipToFirstEmptyBackpackSlot(box))
            {
                InventoryMoveMode.Cancel();
                ItemBoxUI.instance?.RefreshAllSlotsUI();
                RefreshVisual();
            }
            else
            {
                // 空きが無い：赤フラッシュして選択は解除
                InventoryMoveMode.FlashInvalid(slotRect);
                InventoryMoveMode.Cancel();
            }
            return;
        }

        // ===== 移動モード中：確定 =====
        var result = InventoryEquipClickRouter.CommitToWeaponSlot(slotRect);
        if (result != InventoryEquipClickRouter.Result.NotHandled)
        {
            RefreshVisual();
            return;
        }

        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        // ===== 移動モード開始（外す先を自分で選ばせる）=====
        if (string.IsNullOrEmpty(box.GetEquippedWeaponItemId()))
            return;

        InventoryMoveMode.BeginFromWeapon(slotRect);
    }

    static bool TryUnequipToFirstEmptyBackpackSlot(ItemBox box)
    {
        int backpackSlot = box.FindFirstEmptyInventorySlotIndex();
        if (backpackSlot < 0)
            return false;

        return box.UnequipWeaponToUiSlot(ItemBoxUiSlots.BackpackToUiIndex(backpackSlot));
    }

    public void RefreshVisual()
    {
        var frameImage = GetComponent<Image>();
        if (frameImage == null)
            return;

        CacheFallbackEmptySprite();

        if (ItemBox.instance == null)
        {
            EquipmentSlotVisual.Apply(transform, frameImage, ResolveEmptyFrameSprite(), null, null, ItemRarity.Common);
            return;
        }

        var id = ItemBox.instance.GetEquippedWeaponItemId();
        var icon = !string.IsNullOrEmpty(id) ? ItemBox.instance.GetItemIconSprite(id) : null;
        EquipmentSlotVisual.Apply(
            transform,
            frameImage,
            ResolveEmptyFrameSprite(),
            icon,
            id,
            ItemBox.instance.GetEquippedWeaponRarity());
    }

    // 素手の時の枠も、体力バー横・控え枠と同じ真鍮の拳に（2026-11-16）
    Sprite ResolveEmptyFrameSprite() =>
        EquipmentSlotWeaponReserve.BrassIfHand(emptySlotSprite != null ? emptySlotSprite : _fallbackEmptySprite);
}
