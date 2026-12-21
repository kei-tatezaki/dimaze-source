using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ギルドショップ購入リストの 1 行。アイコン / 名前 / 価格 / 在庫 / 購入ボタン。</summary>
[DisallowMultipleComponent]
public sealed class GuildShopBuyListRowUI : MonoBehaviour
{
    [SerializeField] Image iconImage;
    [SerializeField] TMP_Text nameText;
    [SerializeField] TMP_Text priceText;
    [SerializeField] TMP_Text stockText;
    [SerializeField] Button buyButton;
    [SerializeField] TMP_Text buyButtonLabel;

    Action onBuy;

    /// <summary>この行でパッドが掴む先。買えない行は null（選ばせても押せない）。</summary>
    public Selectable PadFocusTarget =>
        buyButton != null && buyButton.isActiveAndEnabled && buyButton.IsInteractable()
            ? buyButton
            : null;

    /// <summary>この行の購入ボタンかどうか（押せなくなっていても判定できる）。</summary>
    public bool OwnsButton(GameObject go) => buyButton != null && go != null && buyButton.gameObject == go;

    void Awake()
    {
        if (buyButton != null)
            buyButton.onClick.AddListener(HandleBuyClicked);

        EnsurePadAffordances();
    }

    /// <summary>
    /// 行は実行時に複製されるので、「今ここ」の枠とスクロール追従はコードから付ける。
    /// プレハブ側に付け忘れると**選ばれている行が画面外に出たまま**になる。
    /// </summary>
    void EnsurePadAffordances()
    {
        if (buyButton == null)
            return;

        if (buyButton.GetComponent<UiGamepadSelectionFeedback>() == null)
            buyButton.gameObject.AddComponent<UiGamepadSelectionFeedback>();

        if (buyButton.GetComponent<UiScrollIntoViewOnSelect>() == null)
            buyButton.gameObject.AddComponent<UiScrollIntoViewOnSelect>();
    }

    public void Bind(
        ItemData item,
        int price,
        string stockLabel,
        bool canBuy,
        string buyLabel,
        Action onBuyRequested,
        string shownName = null)
    {
        onBuy = onBuyRequested;

        if (nameText != null)
            nameText.text = !string.IsNullOrEmpty(shownName)
                ? shownName
                : item != null ? item.ResolveDisplayName() : string.Empty;

        if (priceText != null)
            priceText.text = price > 0 ? price + " G" : "—";

        if (stockText != null)
            stockText.text = stockLabel ?? string.Empty;

        if (buyButtonLabel != null)
            buyButtonLabel.text = string.IsNullOrEmpty(buyLabel) ? GameStrings.Get("economy.buy_action") : buyLabel;

        if (buyButton != null)
            buyButton.interactable = canBuy;

        if (iconImage == null)
            return;

        Sprite sprite = item != null ? item.ResolveRuntimeIconSprite(item.itemId) : null;
        iconImage.sprite = sprite;
        iconImage.enabled = sprite != null;
        iconImage.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0.25f);
    }

    public void BindSlotExpansion(
        int clearPointCost,
        bool maxed,
        bool canBuy,
        string buyLabel,
        Action onBuyRequested)
    {
        onBuy = onBuyRequested;

        if (nameText != null)
            nameText.text = GameStrings.Get("economy.buy_slot");

        if (priceText != null)
            priceText.text = GameStrings.Format("economy.buy_slot_line", clearPointCost);

        if (stockText != null)
            stockText.text = maxed ? GameStrings.Get("error.inventory_slots_maxed") : string.Empty;

        if (buyButtonLabel != null)
            buyButtonLabel.text = string.IsNullOrEmpty(buyLabel) ? GameStrings.Get("economy.buy_action") : buyLabel;

        if (buyButton != null)
            buyButton.interactable = canBuy;

        if (iconImage != null)
            iconImage.enabled = false;
    }

    void HandleBuyClicked() => onBuy?.Invoke();
}
