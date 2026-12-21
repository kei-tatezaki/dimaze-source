using UnityEngine;
using UnityEngine.UI;

/// <summary>左手装備枠（武器・盾）。</summary>
public class EquipmentSlotLeftHand : MonoBehaviour
{
    [Tooltip("空スロット時に表示するスプライト")]
    public Sprite emptySlotSprite;

    Sprite _fallbackEmptySprite;
    bool _subscribed;

    void Awake()
    {
        Image frameImage = GetComponent<Image>();
        EquipmentSlotVisual.CacheEmptyFrameSprite(frameImage, emptySlotSprite, ref _fallbackEmptySprite);
        EquipmentSlotSelectableSetup.Ensure(gameObject, ItemBox.EquipSlotLeftHand);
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
    /// 左手枠クリック。
    /// 移動モード中なら装備確定／入れ替え、そうでなければこの枠から移動モードを開始する。
    /// </summary>
    public void OnSlotClicked()
    {
        ItemBox box = ItemBox.instance;
        if (box == null)
            return;

        var slotRect = transform as RectTransform;

        var result = InventoryEquipClickRouter.CommitToLeftHandSlot(slotRect);
        if (result != InventoryEquipClickRouter.Result.NotHandled)
        {
            RefreshVisual();
            return;
        }

        if (!ItemBoxUI.AllowsInventoryItemManipulation)
            return;

        if (string.IsNullOrEmpty(box.GetEquippedLeftHandItemId()))
            return;

        InventoryMoveMode.BeginFromLeftHand(slotRect);
    }

    public void RefreshVisual()
    {
        Image frameImage = GetComponent<Image>();
        if (frameImage == null)
            return;

        EquipmentSlotVisual.CacheEmptyFrameSprite(frameImage, emptySlotSprite, ref _fallbackEmptySprite);

        if (ItemBox.instance == null)
        {
            EquipmentSlotVisual.Apply(transform, frameImage, ResolveEmptyFrameSprite(), null, null, ItemRarity.Common);
            return;
        }

        string id = ItemBox.instance.GetEquippedLeftHandItemId();
        Sprite icon = !string.IsNullOrEmpty(id) ? ItemBox.instance.GetItemIconSprite(id) : null;
        EquipmentSlotVisual.Apply(
            transform,
            frameImage,
            ResolveEmptyFrameSprite(),
            icon,
            id,
            ItemBox.instance.GetEquippedLeftHandRarity());
    }

    Sprite ResolveEmptyFrameSprite() =>
        emptySlotSprite != null ? emptySlotSprite : _fallbackEmptySprite;
}
