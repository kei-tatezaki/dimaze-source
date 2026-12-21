using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Upgrade カテゴリ「スタミナ」。左に説明、右に購入ボタン。配置は Prefab の Transform で調整する。</summary>
[DisallowMultipleComponent]
public sealed class GuildUpgradeStaminaPageUI : GuildUpgradePageBase
{
    [Serializable]
    sealed class StaminaUpgradeRowUI
    {
        public StaminaUpgradeCatalog.Track track = StaminaUpgradeCatalog.Track.MaxStamina;

        [Tooltip("行全体。位置・サイズはここを動かして調整")]
        public RectTransform rowRoot;

        [Tooltip("例: 最大スタミナ / 回復速度")]
        public TMP_Text titleLabel;

        [Tooltip("現在値")]
        public TMP_Text valueLabel;

        [Tooltip("次の強化内容")]
        public TMP_Text nextLabel;

        public Button purchaseButton;

        [Tooltip("丸ボタン内の表示（例: 25G）")]
        public TMP_Text purchaseButtonLabel;
    }

    [Header("Catalog")]
    [SerializeField] StaminaUpgradeCatalog staminaCatalog;

    [Header("手動配置 UI")]
    [SerializeField] TMP_Text pageTitleLabel;
    [SerializeField] TMP_Text missingCatalogText;
    [SerializeField] StaminaUpgradeRowUI maxStaminaRow;
    [SerializeField] StaminaUpgradeRowUI regenRow;

    bool _buttonsWired;

    public StaminaUpgradeCatalog Catalog => staminaCatalog;

    void Awake()
    {
        ResolveRefsFromHierarchy();
        WireRowButtons();
    }

    public void SetCatalog(StaminaUpgradeCatalog catalog)
    {
        if (catalog != null)
            staminaCatalog = catalog;
    }

    public override void RefreshPage()
    {
        ResolveRefsFromHierarchy();
        WireRowButtons();
        ResolveCatalog();
        RebuildPage();
    }

    void ResolveCatalog()
    {
        if (staminaCatalog != null)
            return;

        staminaCatalog = Owner?.FindStaminaUpgradeCatalog(UpgradeId);
        if (staminaCatalog == null)
            Debug.LogWarning("[GuildUpgrade] StaminaUpgradeCatalog が未設定です。", this);
    }

    void ResolveRefsFromHierarchy()
    {
        if (pageTitleLabel == null)
            pageTitleLabel = FindText("TitleText");

        if (missingCatalogText == null)
            missingCatalogText = FindText("MissingCatalogText");

        ResolveRowRefs(ref maxStaminaRow, "Row_MaxStamina", StaminaUpgradeCatalog.Track.MaxStamina);
        ResolveRowRefs(ref regenRow, "Row_Regen", StaminaUpgradeCatalog.Track.Regen);
    }

    void ResolveRowRefs(ref StaminaUpgradeRowUI row, string rowName, StaminaUpgradeCatalog.Track track)
    {
        if (row == null)
            row = new StaminaUpgradeRowUI();

        row.track = track;

        Transform rowTr = row.rowRoot != null ? row.rowRoot : transform.Find(rowName);
        if (rowTr == null)
            return;

        if (row.rowRoot == null)
            row.rowRoot = rowTr as RectTransform;

        if (row.titleLabel == null)
            row.titleLabel = FindText(rowTr, "TitleLabel");
        if (row.valueLabel == null)
            row.valueLabel = FindText(rowTr, "ValueLabel");
        if (row.nextLabel == null)
            row.nextLabel = FindText(rowTr, "NextLabel");
        if (row.purchaseButton == null)
            row.purchaseButton = rowTr.Find("PurchaseButton")?.GetComponent<Button>();
        if (row.purchaseButtonLabel == null)
            row.purchaseButtonLabel = FindText(rowTr, "PurchaseButton/Label");
    }

    static TMP_Text FindText(Transform root, string path) =>
        root.Find(path)?.GetComponent<TMP_Text>();

    TMP_Text FindText(string name) => transform.Find(name)?.GetComponent<TMP_Text>();

    void WireRowButtons()
    {
        if (_buttonsWired)
            return;

        WireRowButton(maxStaminaRow);
        WireRowButton(regenRow);
        _buttonsWired = true;
    }

    void WireRowButton(StaminaUpgradeRowUI row)
    {
        if (row?.purchaseButton == null)
            return;

        row.purchaseButton.onClick.RemoveAllListeners();
        StaminaUpgradeCatalog.Track captured = row.track;
        row.purchaseButton.onClick.AddListener(() => OnPurchaseClicked(captured));
        if (row.purchaseButton.GetComponent<UiGamepadSelectionFeedback>() == null)
            row.purchaseButton.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    void RebuildPage()
    {
        HideMissingCatalogText();

        if (pageTitleLabel != null)
            pageTitleLabel.text = GameStrings.Get("upgrade.stamina");

        if (staminaCatalog == null)
        {
            ShowMissingCatalogText();
            RefreshRow(maxStaminaRow, 0, 0f, 0f, unavailable: true);
            RefreshRow(regenRow, 0, 0f, 0f, unavailable: true);
            return;
        }

        GameSessionState session = GameSessionState.Instance;
        GameSlotSaveData save = session?.ActiveSave;
        save?.MigrateLegacyStaminaPurchases();

        int maxPurchases = save?.staminaMaxUpgradePurchases ?? 0;
        int regenPurchases = save?.staminaRegenUpgradePurchases ?? 0;
        staminaCatalog.ComputeBonuses(maxPurchases, regenPurchases, out float maxBonus, out float regenBonus);

        PlayerLocomotionStamina live = PlayerLocomotionStamina.FindPlayerInstance();
        float baseMax = live != null ? live.BaseMaxStamina : 100f;
        float baseRegen = live != null ? live.BaseRegenPerSecond : 2.4f;
        float baseIdleRegen = live != null ? live.BaseIdleRegenPerSecond : 6f;

        RefreshRow(
            maxStaminaRow,
            maxPurchases,
            baseMax + maxBonus,
            0f,
            unavailable: false);

        RefreshRow(
            regenRow,
            regenPurchases,
            baseRegen + regenBonus,
            baseIdleRegen + regenBonus * 2.5f,
            unavailable: false);
    }

    void RefreshRow(
        StaminaUpgradeRowUI row,
        int purchases,
        float primaryValue,
        float secondaryValue,
        bool unavailable)
    {
        if (row == null)
            return;

        bool isMaxTrack = row.track == StaminaUpgradeCatalog.Track.MaxStamina;

        if (row.titleLabel != null)
        {
            row.titleLabel.text = GameStrings.Get(isMaxTrack
                ? "upgrade.stamina_row_max_title"
                : "upgrade.stamina_row_regen_title");
        }

        if (row.valueLabel != null)
        {
            row.valueLabel.text = unavailable
                ? string.Empty
                : isMaxTrack
                    ? GameStrings.Format("upgrade.stamina_row_max_value", primaryValue)
                    : GameStrings.Format("upgrade.stamina_row_regen_value", primaryValue, secondaryValue);
        }

        int nextCost = 0;
        bool canPurchase = !unavailable
            && staminaCatalog != null
            && staminaCatalog.TryGetNextPurchase(row.track, purchases, out nextCost);

        if (row.nextLabel != null)
        {
            if (unavailable)
            {
                row.nextLabel.text = string.Empty;
            }
            else if (!canPurchase)
            {
                row.nextLabel.text = GameStrings.Get("upgrade.stamina_row_maxed");
            }
            else
            {
                float bonus = staminaCatalog.BonusPerPurchase(row.track);
                row.nextLabel.text = GameStrings.Format("upgrade.stamina_row_next", bonus, nextCost);
            }
        }

        if (row.purchaseButton != null)
            row.purchaseButton.interactable = canPurchase;

        if (row.purchaseButtonLabel != null)
        {
            row.purchaseButtonLabel.text = unavailable || !canPurchase
                ? string.Empty
                : GameStrings.Format("upgrade.stamina_row_button_cost", nextCost);
        }
    }

    void OnPurchaseClicked(StaminaUpgradeCatalog.Track track)
    {
        if (!TryPurchase(track, out string failReason))
        {
            if (!string.IsNullOrEmpty(failReason))
                GameplayGuideDirector.TryShowTransientMessage(failReason, force: true);
            HubAudio.PlayDenied();
            return;
        }

        HubAudio.PlayUpgradeConfirm();

        // 成功の通知は出さない。出すとパッドの選択が外れ、購入後に何も選べなくなっていた。
        // 買えたことは音と、行の数字が変わることで伝わる。
        RefreshPage();
        NotifyShopRefresh();
        Owner?.RefocusAfterContentChange();
    }

    bool TryPurchase(StaminaUpgradeCatalog.Track track, out string failReason)
    {
        failReason = null;
        GameSessionState session = GameSessionState.Instance;
        if (session == null || staminaCatalog == null)
        {
            failReason = GameStrings.Get("error.no_session");
            return false;
        }

        return session.TryPurchaseStaminaUpgrade(staminaCatalog, track, out failReason);
    }

    void ShowMissingCatalogText()
    {
        if (missingCatalogText == null)
            return;

        missingCatalogText.text = GameStrings.Get("error.stamina_upgrade_catalog_missing");
        missingCatalogText.gameObject.SetActive(true);
    }

    void HideMissingCatalogText()
    {
        if (missingCatalogText != null)
            missingCatalogText.gameObject.SetActive(false);
    }
}
