using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Upgrade カテゴリ「ポーチ」。配置は Prefab の Transform で調整。枠ボタンだけ実行時にテンプレから複製する。</summary>
[DisallowMultipleComponent]
public sealed class GuildUpgradePouchPageUI : GuildUpgradePageBase
{
    const float SlotBumpRaiseY = 18f;

    [Header("Catalog")]
    [SerializeField] SlotExpansionCatalog slotCatalog;

    [Header("手動配置 UI")]
    [SerializeField] TMP_Text pageTitleLabel;
    [SerializeField] TMP_Text hotbarHeaderLabel;
    [SerializeField] TMP_Text backpackHeaderLabel;
    [SerializeField] TMP_Text missingCatalogText;
    [SerializeField] RectTransform hotbarSlotGrid;
    [SerializeField] RectTransform backpackSlotGrid;
    [Tooltip("旧レイアウトの受け皿。HotbarPurchaseHost / BackpackPurchaseHost が無いときだけ使う")]
    [SerializeField] RectTransform purchaseButtonGrid;
    [Tooltip("「アイテムバー拡張」の見出しと同じ行に置く購入ボタンの親")]
    [SerializeField] RectTransform hotbarPurchaseHost;
    [Tooltip("「バックパック拡張」の見出しと同じ行に置く購入ボタンの親")]
    [SerializeField] RectTransform backpackPurchaseHost;
    [SerializeField] Button slotButtonPrefab;
    [SerializeField] Button purchaseButtonPrefab;

    readonly List<Button> _buttons = new();

    Button _hotbarPurchaseButton;
    Button _backpackPurchaseButton;

    /// <summary>買った列のボタンへ焦点を戻す。無いとバックパックを買うたびに上の列へ飛ばされる。</summary>
    bool _preferBackpackFocus;

    public SlotExpansionCatalog SlotCatalog => slotCatalog;

    void Awake() => ResolveRefsFromHierarchy();

    public void SetCatalog(SlotExpansionCatalog catalog)
    {
        if (catalog != null)
            slotCatalog = catalog;
    }

    public override void RefreshPage()
    {
        ResolveRefsFromHierarchy();
        ResolveSlotCatalog();
        RefreshHeaderLabels();
        RebuildPage();
    }

    void ResolveSlotCatalog()
    {
        if (slotCatalog != null)
            return;

        slotCatalog = Owner?.FindSlotExpansionCatalog(UpgradeId);
        if (slotCatalog == null)
            Debug.LogWarning("[GuildUpgrade] SlotExpansionCatalog が未設定です。ポーチ購入 UI を表示できません。", this);
    }

    void ResolveRefsFromHierarchy()
    {
        if (pageTitleLabel == null)
            pageTitleLabel = FindText("TitleText");

        if (hotbarHeaderLabel == null)
            hotbarHeaderLabel = FindText("HotbarHeader");

        if (backpackHeaderLabel == null)
            backpackHeaderLabel = FindText("BackpackHeader");

        if (missingCatalogText == null)
            missingCatalogText = FindText("MissingCatalogText");

        if (hotbarSlotGrid == null)
            hotbarSlotGrid = transform.Find("HotbarSlotGrid") as RectTransform;

        if (backpackSlotGrid == null)
            backpackSlotGrid = transform.Find("BackpackSlotGrid") as RectTransform;

        if (purchaseButtonGrid == null)
            purchaseButtonGrid = transform.Find("PurchaseButtonGrid") as RectTransform;

        if (hotbarPurchaseHost == null)
            hotbarPurchaseHost = transform.Find("HotbarPurchaseHost") as RectTransform;

        if (backpackPurchaseHost == null)
            backpackPurchaseHost = transform.Find("BackpackPurchaseHost") as RectTransform;

        if (slotButtonPrefab == null)
        {
            Transform template = transform.Find("SlotButtonTemplate");
            if (template != null)
                slotButtonPrefab = template.GetComponent<Button>();
        }

        if (purchaseButtonPrefab == null)
        {
            Transform template = transform.Find("PurchaseButtonTemplate");
            if (template != null)
                purchaseButtonPrefab = template.GetComponent<Button>();
        }
    }

    void RefreshHeaderLabels()
    {
        if (pageTitleLabel != null)
            pageTitleLabel.text = GameStrings.Get("upgrade.pouch");

        if (hotbarHeaderLabel != null)
            hotbarHeaderLabel.text = GameStrings.Get("upgrade.pouch_hotbar");

        if (backpackHeaderLabel != null)
            backpackHeaderLabel.text = GameStrings.Get("upgrade.pouch_backpack");
    }

    TMP_Text FindText(string name) => transform.Find(name)?.GetComponent<TMP_Text>();

    void RebuildPage()
    {
        ClearButtons();
        HideMissingCatalogText();

        if (slotCatalog == null || slotButtonPrefab == null || purchaseButtonPrefab == null)
        {
            ShowMissingCatalogText();
            return;
        }

        if (hotbarSlotGrid == null || backpackSlotGrid == null || ResolvePurchaseHost(true) == null)
        {
            ShowMissingCatalogText();
            return;
        }

        RebuildHotbarSlots();
        RebuildBackpackSlots();
        RebuildPurchaseButtons();

        LayoutRebuilder.ForceRebuildLayoutImmediate(hotbarSlotGrid);
        LayoutRebuilder.ForceRebuildLayoutImmediate(backpackSlotGrid);
        if (purchaseButtonGrid != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(purchaseButtonGrid);
    }

    /// <summary>
    /// 購入ボタンの置き場所。
    /// 以前はページ下端の 1 つのグリッドに 2 個まとめて置いていたので、
    /// 「どっちのボタンがどっちの列を増やすのか」がスロット群から 400px 離れていて読めなかった（§7-1h）。
    /// 今は見出しと同じ行、増える対象のすぐ上に置く。
    /// </summary>
    RectTransform ResolvePurchaseHost(bool isHotbar)
    {
        RectTransform host = isHotbar ? hotbarPurchaseHost : backpackPurchaseHost;
        return host != null ? host : purchaseButtonGrid;
    }

    void ShowMissingCatalogText()
    {
        if (missingCatalogText == null)
            return;

        missingCatalogText.text = GameStrings.Get("error.upgrade_catalog_missing");
        missingCatalogText.gameObject.SetActive(true);
    }

    void HideMissingCatalogText()
    {
        if (missingCatalogText != null)
            missingCatalogText.gameObject.SetActive(false);
    }

    void RebuildHotbarSlots()
    {
        ItemBox box = ItemBox.instance;
        int unlocked = box != null ? box.GetUnlockedHotbarSlotCount() : slotCatalog.defaultHotbarSlots;
        for (int i = 0; i < unlocked; i++)
            CreateSlotButton(hotbarSlotGrid, i, true);
    }

    void RebuildBackpackSlots()
    {
        ItemBox box = ItemBox.instance;
        int unlocked = box != null ? box.GetUnlockedInventorySlotCount() : slotCatalog.defaultBackpackSlots;
        for (int i = 0; i < unlocked; i++)
            CreateSlotButton(backpackSlotGrid, i, false);
    }

    void RebuildPurchaseButtons()
    {
        AddPurchaseButton(true);
        AddPurchaseButton(false);
    }

    Button CreateSlotButton(RectTransform grid, int index, bool isHotbar)
    {
        Button button = Instantiate(slotButtonPrefab, grid);
        button.gameObject.SetActive(true);
        button.interactable = false;
        button.transition = Selectable.Transition.None;
        if (button.targetGraphic != null)
            button.targetGraphic.raycastTarget = false;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            label.text = isHotbar ? FormatHotbarKeyLabel(index) : (index + 1).ToString();

        Image icon = button.transform.Find("Icon")?.GetComponent<Image>();
        if (icon != null)
            ApplySlotIcon(icon, isHotbar, index);

        _buttons.Add(button);
        return button;
    }

    static string FormatHotbarKeyLabel(int index) => index < 9 ? (index + 1).ToString() : "0";

    void ApplySlotIcon(Image icon, bool isHotbar, int index)
    {
        if (icon == null || ItemBox.instance == null)
            return;

        string itemId = isHotbar
            ? ItemBox.instance.GetHotbarItemId(index)
            : ItemBox.instance.GetInventoryItemId(index);

        Sprite sprite = string.IsNullOrEmpty(itemId) ? null : ItemBox.instance.GetItemIconSprite(itemId);
        bool hasItem = sprite != null;
        icon.enabled = hasItem;
        icon.sprite = sprite;
        icon.color = hasItem ? Color.white : new Color(1f, 1f, 1f, 0.1f);
        icon.preserveAspect = true;
    }

    void AddPurchaseButton(bool isHotbar)
    {
        ItemBox box = ItemBox.instance;
        int unlocked = isHotbar
            ? box != null ? box.GetUnlockedHotbarSlotCount() : slotCatalog.defaultHotbarSlots
            : box != null ? box.GetPurchasedInventorySlotCount() : slotCatalog.defaultBackpackSlots; // 購入の段階は聖域の加算を含めない

        SlotExpansionTierEntry tier = null;
        int nextCost = 0;
        if (isHotbar)
        {
            if (slotCatalog.TryGetNextHotbarPurchase(unlocked, out int nextCount, out nextCost))
                tier = new SlotExpansionTierEntry { slotCount = nextCount, clearPointCost = nextCost };
        }
        else if (slotCatalog.TryGetNextBackpackPurchase(unlocked, out int nextCount, out nextCost))
        {
            tier = new SlotExpansionTierEntry { slotCount = nextCount, clearPointCost = nextCost };
        }

        Button button = Instantiate(purchaseButtonPrefab, ResolvePurchaseHost(isHotbar));
        button.gameObject.SetActive(true);
        var buttonRect = (RectTransform)button.transform;
        buttonRect.anchorMin = new Vector2(1f, 0.5f);
        buttonRect.anchorMax = new Vector2(1f, 0.5f);
        buttonRect.pivot = new Vector2(1f, 0.5f);
        buttonRect.anchoredPosition = Vector2.zero;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);

        if (tier == null)
        {
            if (label != null)
            {
                label.text = isHotbar
                    ? GameStrings.Get("upgrade.pouch_hotbar_max")
                    : GameStrings.Get("upgrade.pouch_backpack_max");
            }

            button.interactable = false;
            _buttons.Add(button);
            RememberPurchaseButton(isHotbar, button);
            return;
        }

        if (label != null)
            label.text = GameStrings.Format("upgrade.pouch_expand_button", tier.clearPointCost);

        button.interactable = true;
        if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
            button.gameObject.AddComponent<UiGamepadSelectionFeedback>();
        // 実行時生成のため Installer の一括付与から漏れる。音は HubAudio 側で鳴らす。
        UiButtonFeedbackInstaller.ApplyToRuntimeButton(button, includeSound: false);
        bool capturedHotbar = isHotbar;
        RememberPurchaseButton(isHotbar, button);
        int nextHotbarIndex = isHotbar ? tier.slotCount - 1 : -1;
        button.onClick.AddListener(() =>
        {
            if (!TryPurchase(capturedHotbar, out string failReason, out int purchasedSlotCount))
            {
                if (!string.IsNullOrEmpty(failReason))
                    GameplayGuideDirector.TryShowTransientMessage(failReason, force: true);
                HubAudio.PlayDenied();
                return;
            }

            HubAudio.PlayUpgradeConfirm();
            _preferBackpackFocus = !capturedHotbar;

            // 成功の通知は出さない。出すとパッドの選択が外れ、購入後に何も選べなくなっていた。
            // 買えたことは音と、ボタンの跳ね・枠が増えることで伝わる。

            StartCoroutine(CoBumpThenRefresh(button.transform as RectTransform, capturedHotbar, nextHotbarIndex));
        });
        _buttons.Add(button);
    }

    void RememberPurchaseButton(bool isHotbar, Button button)
    {
        if (isHotbar)
            _hotbarPurchaseButton = button;
        else
            _backpackPurchaseButton = button;
    }

    public override Selectable GetDefaultFocusSelectable()
    {
        Button preferred = _preferBackpackFocus ? _backpackPurchaseButton : _hotbarPurchaseButton;
        if (preferred != null && preferred.isActiveAndEnabled && preferred.IsInteractable())
            return preferred;

        return base.GetDefaultFocusSelectable();
    }

    public override void OnPageClosed()
    {
        base.OnPageClosed();
        _preferBackpackFocus = false;
    }

    bool TryPurchase(bool isHotbar, out string failReason, out int purchasedSlotCount)
    {
        failReason = null;
        purchasedSlotCount = 0;
        GameSessionState session = GameSessionState.Instance;
        if (session == null || slotCatalog == null)
        {
            failReason = GameStrings.Get("error.no_session");
            return false;
        }

        int before = isHotbar
            ? session.ActiveSave.unlockedHotbarSlots
            : session.ActiveSave.unlockedInventorySlots;

        bool ok = isHotbar
            ? session.TryPurchaseHotbarSlotExpansion(slotCatalog, out failReason)
            : session.TryPurchaseBackpackSlotExpansion(slotCatalog, out failReason);

        if (!ok)
            return false;

        purchasedSlotCount = isHotbar
            ? session.ActiveSave.unlockedHotbarSlots
            : session.ActiveSave.unlockedInventorySlots;

        if (purchasedSlotCount <= before)
            purchasedSlotCount = before + 1;

        return true;
    }

    void ApplyPurchaseRefresh()
    {
        RefreshPage();
        NotifyShopRefresh();
        ItemBoxUI.instance?.RefreshAllSlotsUI();
        PlayerItemHotbarHud.RefreshIfActive();
        Owner?.RefocusAfterContentChange();
    }

    IEnumerator CoBumpThenRefresh(RectTransform rect, bool isHotbar, int nextHotbarIndex)
    {
        yield return BumpButtonRoutine(rect);

        if (isHotbar && nextHotbarIndex >= 0)
            PlayerItemHotbarHud.PlaySlotPulseIfActive(nextHotbarIndex);

        ApplyPurchaseRefresh();
    }

    static IEnumerator BumpButtonRoutine(RectTransform rect)
    {
        if (rect == null)
            yield break;

        Vector2 basePos = rect.anchoredPosition;
        float elapsed = 0f;
        const float upDuration = 0.1f;
        while (elapsed < upDuration)
        {
            if (rect == null)
                yield break;

            elapsed += Time.unscaledDeltaTime;
            float y = Mathf.Lerp(0f, SlotBumpRaiseY, elapsed / upDuration);
            rect.anchoredPosition = basePos + new Vector2(0f, y);
            yield return null;
        }

        elapsed = 0f;
        const float downDuration = 0.14f;
        while (elapsed < downDuration)
        {
            if (rect == null)
                yield break;

            elapsed += Time.unscaledDeltaTime;
            float y = Mathf.Lerp(SlotBumpRaiseY, 0f, elapsed / downDuration);
            rect.anchoredPosition = basePos + new Vector2(0f, y);
            yield return null;
        }

        if (rect != null)
            rect.anchoredPosition = basePos;
    }

    void ClearButtons()
    {
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (_buttons[i] == null)
                continue;

            // Destroy はフレームの終わりまで遅れる。その間は古いボタンが階層に残るので、
            // 直後の焦点の付け直しが**消える側のボタン**を拾い、購入後に何も選べなくなっていた。
            // 先に隠しておけば、焦点は作り直した方にしか行かない。
            GameObject go = _buttons[i].gameObject;
            go.SetActive(false);
            Destroy(go);
        }

        _buttons.Clear();
        _hotbarPurchaseButton = null;
        _backpackPurchaseButton = null;
    }
}
