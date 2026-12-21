using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// 体装備枠（頭/胴/腕/靴など）。slotIndex: 0=頭,1=胴,2=腕,3=靴
/// </summary>
public class EquipmentSlotBody : MonoBehaviour, IPointerClickHandler, ISubmitHandler
{
    [Tooltip("0=頭, 1=胴, 2=脚, 3=靴")]
    public int slotIndex = 0;

    [Tooltip("空スロット時に表示するスプライト")]
    public Sprite emptySlotSprite;

    [Tooltip("まだ開放していない枠。暗く沈め、装備も外しもできない。"
             + "防具の ItemData が 0 個の間はこれを立てておく（設計 Docs/Hub_ShopScene_Design.md §7-1l）")]
    public bool locked;

    Sprite _fallbackEmptySprite;
    bool _subscribed;

    void Awake()
    {
        var frameImage = GetComponent<Image>();
        EquipmentSlotVisual.CacheEmptyFrameSprite(frameImage, emptySlotSprite, ref _fallbackEmptySprite);
        EquipmentSlotSelectableSetup.Ensure(gameObject, slotIndex + 1);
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

    public void RefreshVisual()
    {
        var frameImage = GetComponent<Image>();
        if (frameImage == null)
            return;

        EquipmentSlotVisual.CacheEmptyFrameSprite(frameImage, emptySlotSprite, ref _fallbackEmptySprite);

        if (locked || ItemBox.instance == null)
        {
            EquipmentSlotVisual.Apply(
                transform, frameImage, ResolveEmptyFrameSprite(), null, null, ItemRarity.Common, locked);
            return;
        }

        var id = ItemBox.instance.GetEquippedBodyItemId(slotIndex);
        var icon = !string.IsNullOrEmpty(id) ? ItemBox.instance.GetItemIconSprite(id) : null;
        EquipmentSlotVisual.Apply(
            transform,
            frameImage,
            ResolveEmptyFrameSprite(),
            icon,
            id,
            ItemBox.instance.GetEquippedBodyRarity(slotIndex));
    }

    Sprite ResolveEmptyFrameSprite() =>
        emptySlotSprite != null ? emptySlotSprite : _fallbackEmptySprite;
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData != null && eventData.dragging)
            return;
        if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
            return;

        OnSlotClicked();
    }

    public void OnSubmit(BaseEventData eventData) => OnSlotClicked();

    /// <summary>
    /// 体装備枠クリック。
    /// 移動モード中なら装備確定／入れ替え、そうでなければこの枠から移動モードを開始する。
    /// </summary>
    public void OnSlotClicked()
    {
        var box = ItemBox.instance;
        if (box == null) return;

        var slotRect = transform as RectTransform;

        var result = InventoryEquipClickRouter.CommitToBodySlot(slotIndex, slotRect);
        if (result != InventoryEquipClickRouter.Result.NotHandled)
        {
            RefreshVisual();
            return;
        }

        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        if (string.IsNullOrEmpty(box.GetEquippedBodyItemId(slotIndex)))
            return;

        InventoryMoveMode.BeginFromBody(slotIndex, slotRect);
    }
}
