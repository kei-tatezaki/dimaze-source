using UnityEngine;

/// <summary>
/// ギルドショップ UI の入口。Main Canvas 直下（常時 Active）に置き、売却・購買パネルを Inspector で接続する。
/// </summary>
[DisallowMultipleComponent]
public class GuildShopPanelController : MonoBehaviour
{
    public static GuildShopPanelController Instance { get; private set; }

    [SerializeField] GuildShopSellPanelUI sellPanel;
    [SerializeField] GuildShopBuyPanelUI buyPanel;
    [SerializeField] GuildUpgradeShopPanelUI upgradeShopPanel;
    [SerializeField] GuildShopCatalog shopCatalog;
    [SerializeField] GuildUpgradeCatalog upgradeCatalog;
    [SerializeField] bool sellEnabled;

    /// <summary>店の品の候補（売り台に並べる物を決めるのに使う。2026-11-17）。</summary>
    public GuildShopCatalog ShopCatalogPool => shopCatalog;

    public static GuildShopPanelController ResolveInstance()
    {
        if (Instance != null)
            return Instance;

        Instance = FindFirstObjectByType<GuildShopPanelController>(FindObjectsInactive.Include);
        if (Instance != null)
            Instance.ResolveReferences();

        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[GuildShop] GuildShopPanelController が重複しています。Main Canvas に1つだけ置いてください。", this);
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveReferences(logIfMissing: true);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void ResolveReferences(bool logIfMissing = false)
    {
        if (sellPanel == null)
            sellPanel = FindFirstObjectByType<GuildShopSellPanelUI>(FindObjectsInactive.Include);
        if (buyPanel == null)
            buyPanel = FindFirstObjectByType<GuildShopBuyPanelUI>(FindObjectsInactive.Include);
        if (upgradeShopPanel == null)
            upgradeShopPanel = FindFirstObjectByType<GuildUpgradeShopPanelUI>(FindObjectsInactive.Include);

        if (shopCatalog != null && buyPanel != null)
            buyPanel.SetCatalog(shopCatalog);

        if (upgradeCatalog != null && upgradeShopPanel != null)
            upgradeShopPanel.SetCatalog(upgradeCatalog);

        if (!logIfMissing)
            return;

        if (sellPanel == null)
            Debug.LogError("[GuildShop] GuildShopSellPanelUI 未設定。Main Canvas / BackPackPanel / GuildShopSellBar を確認してください。", this);
        if (buyPanel == null)
            Debug.LogError("[GuildShop] GuildShopBuyPanelUI 未設定。Main Canvas / BackPackPanel / GuildShopBuyPanel を確認してください。", this);
        if (upgradeShopPanel == null)
            Debug.LogError("[GuildShop] GuildUpgradeShopPanelUI 未設定。Main Canvas に GuildUpgradeShopPanel を置いてください。", this);
    }

    public bool OpenSellPanel()
    {
        if (!sellEnabled)
            return false;

        ResolveReferences();
        if (sellPanel == null)
        {
            Debug.LogError("[GuildShop] 売却パネルがありません。", this);
            return false;
        }

        buyPanel?.ClosePanel();
        upgradeShopPanel?.ClosePanel();
        Debug.Log("[GuildShop] 売却パネルを開きます。", this);
        sellPanel.OpenPanel();
        return true;
    }

    public bool OpenBuyPanel() => OpenBuyPanel(GuildShopKind.Upgrade);

    public bool OpenBuyPanel(GuildShopKind kind)
    {
        // 売却台から呼ばれた場合は売却パネルへ回す（設計 §4-7）
        if (kind == GuildShopKind.Sell)
            return OpenSellPanel();

        ResolveReferences();
        sellPanel?.ClosePanel();

        if (kind == GuildShopKind.Upgrade)
        {
            if (upgradeShopPanel == null)
            {
                Debug.LogError("[GuildShop] Upgrade パネルがありません。", this);
                return false;
            }

            buyPanel?.ClosePanel();
            Debug.Log("[GuildShop] Upgrade ショップを開きます。", this);
            upgradeShopPanel.OpenPanel();
            return true;
        }

        if (buyPanel == null)
        {
            Debug.LogError("[GuildShop] 購買パネルがありません。", this);
            return false;
        }

        upgradeShopPanel?.ClosePanel();
        Debug.Log($"[GuildShop] 商品購買を開きます。 kind={kind}", this);
        buyPanel.OpenPanel(kind);
        return true;
    }

    public void CloseAllPanels()
    {
        sellPanel?.ClosePanel();
        buyPanel?.ClosePanel();
        upgradeShopPanel?.ClosePanel();
        EnsureBackpackClosed();
    }

    static void EnsureBackpackClosed()
    {
        ItemBoxUI ui = ItemBoxUI.ResolveInstance();
        if (ui == null)
            return;

        ui.SetGuildShopTradeLayoutActive(false);
        if (ItemBoxUI.IsInventoryOpen)
            ui.CloseInventory();
    }

    public bool IsAnyPanelOpen =>
        (sellPanel != null && sellPanel.IsOpen)
        || (buyPanel != null && buyPanel.IsOpen)
        || (upgradeShopPanel != null && upgradeShopPanel.IsOpen);
}
