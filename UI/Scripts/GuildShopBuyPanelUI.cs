using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ギルドショップ購買パネル。Catalog の商品を ScrollRect で表示する。</summary>
[DisallowMultipleComponent]
public class GuildShopBuyPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    public static GuildShopBuyPanelUI Instance { get; private set; }

    [Header("Catalog")]
    [SerializeField] GuildShopCatalog catalog;

    [Header("UI")]
    [SerializeField] GameObject panelRoot;
    [SerializeField] TMP_Text walletText;
    [SerializeField] ScrollRect scrollRect;
    [SerializeField] Transform rowContainer;
    [SerializeField] GuildShopBuyListRowUI rowPrefab;
    [SerializeField] Button closeButton;

    readonly List<GuildShopBuyListRowUI> spawnedRows = new();
    /// <summary>spawnedRows[i] が棚のどの品（ShownCatalog の何番目）を出しているか。</summary>
    readonly List<int> _rowEntryIndices = new();

    bool _wired;
    Transform _originalParent;
    int _originalSiblingIndex;
    bool _hasOriginalRect;
    Vector2 _originalAnchorMin;
    Vector2 _originalAnchorMax;
    Vector2 _originalPivot;
    Vector2 _originalAnchoredPosition;
    Vector2 _originalSizeDelta;

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

    public GuildShopCatalog Catalog => catalog;

    public void SetCatalog(GuildShopCatalog value) => catalog = value;

    /// <summary>
    /// いま棚に並んでいる品。catalog が抽選つき（lineupSize &gt; 0）なら、拠点に入るたびに選び直した品。
    /// 同じ滞在中は同じものを返す（<see cref="ShopLineupService"/>）。
    /// </summary>
    GuildShopCatalog ShownCatalog => ShopLineupService.Resolve(catalog);

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveReferences();
        WireButtons();
    }

    void OnEnable()
    {
        GameSettings.LanguageChanged += HandleLanguageChanged;
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= HandleLanguageChanged;
    }

    void HandleLanguageChanged(GameLanguage _)
    {
        if (IsOpen)
            RefreshShopList();
    }

    void OnDestroy()
    {
        UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
        if (Instance == this)
            Instance = null;
    }

    void ResolveReferences()
    {
        if (panelRoot == null)
        {
            Transform tr = transform;
            if (tr.name != "GuildShopBuyPanel")
                tr = transform.Find("GuildShopBuyPanel");
            panelRoot = tr != null ? tr.gameObject : gameObject;
        }

        if (panelRoot == null)
            return;

        Transform root = panelRoot.transform;

        if (walletText == null)
        {
            Transform walletTr = root.Find("GuildShopBuyWalletText");
            if (walletTr == null)
                walletTr = root.Find("BodyText");
            if (walletTr != null)
                walletText = walletTr.GetComponent<TMP_Text>();
        }

        if (scrollRect == null)
        {
            Transform scrollTr = root.Find("GuildShopBuyScrollView");
            if (scrollTr != null)
                scrollRect = scrollTr.GetComponent<ScrollRect>();
        }

        if (rowContainer == null)
        {
            Transform contentTr = root.Find("GuildShopBuyScrollView/Viewport/Content");
            if (contentTr != null)
                rowContainer = contentTr;
        }

        if (closeButton == null)
            closeButton = FindButton(root, "GuildShopBuyCloseButton", "CloseButton", "BackButton");

        EnsureButtonLabel(closeButton, GameStrings.Get("interact.back"));
    }

    void WireButtons()
    {
        if (_wired || closeButton == null)
            return;

        closeButton.onClick.RemoveListener(OnCloseClicked);
        closeButton.onClick.AddListener(OnCloseClicked);
        _wired = true;
    }

    public void OpenPanel() => OpenPanel(GuildShopKind.Upgrade);

    public void OpenPanel(GuildShopKind kind)
    {
        if (kind == GuildShopKind.Upgrade)
        {
            GuildUpgradeShopPanelUI upgrade = GuildUpgradeShopPanelUI.Instance;
            if (upgrade == null)
                upgrade = FindFirstObjectByType<GuildUpgradeShopPanelUI>(FindObjectsInactive.Include);
            upgrade?.OpenPanel();
            return;
        }

        if (!GameSessionState.CanTradeAtGuild())
        {
            Debug.LogWarning("[GuildShop] ギルドにいるときだけ購買できます。"
                + " phase=" + (GameSessionState.Instance?.ActiveSave?.run.phase.ToString() ?? "?"));
            return;
        }

        ResolveReferences();
        WireButtons();

        if (IsOpen)
        {
            RefreshShopList();
            return;
        }

        EnsureBackpackClosed();

        if (!UiPanelStack.TryPush(UiPanelStack.Layer.GuildOverlay))
            return;

        if (panelRoot == null)
        {
            Debug.LogError("[GuildShop] GuildShopBuyPanel (panelRoot) が未設定です。");
            UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
            return;
        }

        MountPanelOnCanvasOverlay();
        panelRoot.SetActive(true);
        UiPanelStack.BringPanelToFront(panelRoot);
        RefreshShopList();
        ResetScrollPosition();
        ApplyOpenPresentation();
        Debug.Log("[GuildShop] 商品購買を表示しました。", this);
    }

    void ApplyOpenPresentation()
    {
        UiEventSystemUtility.EnsureSingleEventSystem();
        UiCursorPolicy.ApplyMenuCursor();

        // 以前は閉じるボタンだけを掴ませていた。押せる物は棚に並んでいるのに、
        // **パッドで開くと「閉じる」しか触れない**＝買えない画面になっていた。
        WirePadNavigation();
        UiPadFocus.FocusPanel(panelRoot, closeButton);
    }

    /// <summary>買える行を縦一列に繋ぎ、先頭の上は閉じるボタンへ返す。</summary>
    void WirePadNavigation()
    {
        var chain = new List<Selectable>(spawnedRows.Count);
        for (int i = 0; i < spawnedRows.Count; i++)
        {
            Selectable target = spawnedRows[i] != null ? spawnedRows[i].PadFocusTarget : null;
            if (target != null)
                chain.Add(target);
        }

        UiPadFocus.WireVerticalChain(closeButton, chain.ToArray());

        if (closeButton != null && closeButton.GetComponent<UiGamepadSelectionFeedback>() == null)
            closeButton.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    /// <summary>買える行があればその先頭、無ければ閉じるボタン。</summary>
    public Selectable GetDefaultFocusSelectable()
    {
        for (int i = 0; i < spawnedRows.Count; i++)
        {
            Selectable target = spawnedRows[i] != null ? spawnedRows[i].PadFocusTarget : null;
            if (target != null)
                return target;
        }

        return closeButton;
    }

    public void ClosePanel()
    {
        ClosePanel(restoreInventoryLayout: false);
    }

    void ClosePanel(bool restoreInventoryLayout)
    {
        ClearRows();

        if (UiPanelStack.IsLayerOpen(UiPanelStack.Layer.GuildOverlay))
            UiPanelStack.Pop(UiPanelStack.Layer.GuildOverlay);

        if (panelRoot != null)
            panelRoot.SetActive(false);

        RestorePanelParent();
        EnsureBackpackClosed();

        if (restoreInventoryLayout)
            ItemBoxUI.ResolveInstance()?.SetGuildShopTradeLayoutActive(false);

        UiCursorPolicy.ApplyGameplayCursorIfAllowed();
    }

    void OnCloseClicked() => ClosePanel();

    static void EnsureBackpackClosed()
    {
        ItemBoxUI ui = ItemBoxUI.ResolveInstance();
        if (ui == null)
            return;

        ui.SetGuildShopTradeLayoutActive(false);
        if (ItemBoxUI.IsInventoryOpen)
            ui.CloseInventory();
    }

    void MountPanelOnCanvasOverlay()
    {
        if (panelRoot == null)
            return;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        RectTransform rect = panelRoot.transform as RectTransform;
        if (rect == null)
            return;

        if (_originalParent == null)
        {
            _originalParent = rect.parent;
            _originalSiblingIndex = rect.GetSiblingIndex();
            _hasOriginalRect = true;
            _originalAnchorMin = rect.anchorMin;
            _originalAnchorMax = rect.anchorMax;
            _originalPivot = rect.pivot;
            _originalAnchoredPosition = rect.anchoredPosition;
            _originalSizeDelta = rect.sizeDelta;
        }

        rect.SetParent(canvasRoot.transform, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;

        // 520x400 では 92px の行が 3 行しか入らず、ヘッダと所持金で潰れていた。
        // 強化パネル（設計 §7-1h）と同じ語彙・近い寸法にそろえる。
        rect.sizeDelta = new Vector2(920f, 560f);
    }

    void RestorePanelParent()
    {
        if (panelRoot == null || _originalParent == null)
            return;

        RectTransform rect = panelRoot.transform as RectTransform;
        if (rect == null)
            return;

        rect.SetParent(_originalParent, false);
        rect.SetSiblingIndex(_originalSiblingIndex);
        if (!_hasOriginalRect)
            return;

        rect.anchorMin = _originalAnchorMin;
        rect.anchorMax = _originalAnchorMax;
        rect.pivot = _originalPivot;
        rect.anchoredPosition = _originalAnchoredPosition;
        rect.sizeDelta = _originalSizeDelta;
    }

    /// <summary>
    /// 一覧を今の状態に合わせる。
    ///
    /// <para>
    /// 並んでいる品が前回と同じなら、**行は作り直さずに中身だけ書き換える**（買った・お金が減った・言語を変えた）。
    /// 行の数も高さも変わらないので、スクロール位置も、パッドで掴んでいるボタンもそのまま残る。
    /// 作り直すのは、品ぞろえそのものが変わったとき（開いたとき・棚の入れ替え）だけ。
    /// </para>
    /// <para>
    /// 以前は買うたびに全部の行を壊して作り直していた。Destroy がフレームの終わりまで待つ間に
    /// 古い行と新しい行が並び、一覧の高さが一瞬 2 倍になってスクロールがずれていた（2026-10-16）。
    /// </para>
    /// </summary>
    void RefreshShopList()
    {
        RefreshWalletText();
        if (!TryUpdateRowsInPlace())
            RebuildRows();
    }

    /// <summary>売り物として並べる品の番号（ShownCatalog の何番目か）を、並べる順に集める。</summary>
    static List<int> CollectSaleIndices(GuildShopCatalog shown)
    {
        var indices = new List<int>();
        if (shown == null)
            return indices;

        for (int i = 0; i < shown.EntryCount; i++)
        {
            GuildShopCatalogEntry entry = shown.GetEntry(i);
            if (entry != null && entry.IsValidForSale())
                indices.Add(i);
        }
        return indices;
    }

    bool TryUpdateRowsInPlace()
    {
        GuildShopCatalog shown = ShownCatalog;
        if (shown == null || spawnedRows.Count == 0 || spawnedRows.Count != _rowEntryIndices.Count)
            return false;

        List<int> indices = CollectSaleIndices(shown);
        if (indices.Count != _rowEntryIndices.Count)
            return false;

        for (int i = 0; i < indices.Count; i++)
        {
            if (indices[i] != _rowEntryIndices[i] || spawnedRows[i] == null)
                return false;
        }

        for (int i = 0; i < indices.Count; i++)
            BindRow(spawnedRows[i], shown, indices[i]);

        WirePadNavigation();
        KeepFocusOnBuyableRow();
        return true;
    }

    /// <summary>1 行に、棚の 1 品の今の状態（値段・在庫・買えるか）を書く。作り直しと書き換えの両方で使う。</summary>
    void BindRow(GuildShopBuyListRowUI row, GuildShopCatalog shown, int entryIndex)
    {
        GuildShopCatalogEntry entry = shown.GetEntry(entryIndex);
        if (row == null || entry == null)
            return;

        GameSessionState session = GameSessionState.Instance;
        RunSaveData run = session != null && session.HasActiveSlot ? session.ActiveSave.run : null;
        float wallet = session != null && session.HasActiveSlot ? session.ActiveSave.walletGold : 0f;

        int price = entry.ResolvePrice();
        string stockLabel = GuildShopStockRules.FormatStockLabel(run, entry);
        bool hasStock = GuildShopStockRules.HasStock(run, entry);
        bool canAfford = wallet + 0.001f >= price;
        bool canBuy = hasStock && canAfford;

        int capturedIndex = entryIndex;
        row.Bind(
            entry.item,
            price,
            stockLabel,
            canBuy,
            canBuy ? GameStrings.Get("economy.buy_action")
                : !hasStock ? GameStrings.Get("economy.out_of_stock")
                : GameStrings.Get("economy.insufficient"),
            () => OnBuyEntryClicked(capturedIndex),
            entry.ResolveShownName());   // 武器はレア度込みの名前（2026-10-12）
    }

    /// <summary>
    /// パッドで掴んでいた行が、買ったせいで押せなくなった（売り切れ・お金不足）ときだけ、近い行へ移す。
    /// 押せないボタンに焦点が残ると、パッドでは何も押せなくなる。
    /// </summary>
    void KeepFocusOnBuyableRow()
    {
        if (!UiInputMode.IsSelectionMode)
            return;

        GameObject selected = UiPadFocus.CurrentSelection;
        if (selected == null)
            return;

        for (int i = 0; i < spawnedRows.Count; i++)
        {
            GuildShopBuyListRowUI row = spawnedRows[i];
            if (row == null || !row.OwnsButton(selected))
                continue;
            if (row.PadFocusTarget == null)
                RestoreRowFocus(i);
            return;
        }
    }

    void RefreshWalletText()
    {
        if (walletText == null)
            return;

        GameSessionState session = GameSessionState.Instance;
        GameSlotSaveData save = session != null && session.HasActiveSlot ? session.ActiveSave : null;

        // **見出しを繰り返さない。** ここに "購買" を足していたので、
        // ヘッダ左の見出しと合わせて画面に「購買」が2つ出ていた。
        // ヘッダの右端に置く数字なので、所持金だけでよい。
        float wallet = save != null ? save.walletGold : 0f;
        walletText.text = GameStrings.Format("economy.wallet_short", GameStrings.FormatCompactGold(wallet));
    }

    void RebuildRows()
    {
        // 買うたびに行を作り直すので、そのままだと**焦点が消えて次が押せない。**
        // 何番目を触っていたかだけ控えて、作り直したあと同じ位置へ戻す。
        int focusedRow = IndexOfFocusedRow();
        float keptScrollY = scrollRect != null && scrollRect.content != null
            ? scrollRect.content.anchoredPosition.y
            : 0f;

        ClearRows();

        GuildShopCatalog shown = ShownCatalog;
        if (shown == null)
        {
            Debug.LogWarning("[GuildShop] GuildShopCatalog が未設定です。", this);
            return;
        }

        if (rowContainer == null || rowPrefab == null)
        {
            Debug.LogError("[GuildShop] Row Container または Row Prefab が未設定です。", this);
            return;
        }

        foreach (int entryIndex in CollectSaleIndices(shown))
        {
            GuildShopBuyListRowUI row = Instantiate(rowPrefab, rowContainer);
            BindRow(row, shown, entryIndex);
            spawnedRows.Add(row);
            _rowEntryIndices.Add(entryIndex);
        }

        if (rowContainer is RectTransform contentRect)
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);

        // 作り直しても、見ていた位置はそのまま（中身が短くなった分だけ端で止める）。
        // 開いたときに先頭へ戻すのは、呼ぶ側の ResetScrollPosition の役目。
        RestoreScrollY(keptScrollY);

        WirePadNavigation();
        RestoreRowFocus(focusedRow);
    }

    int IndexOfFocusedRow()
    {
        GameObject selected = UiPadFocus.CurrentSelection;
        if (selected == null)
            return -1;

        for (int i = 0; i < spawnedRows.Count; i++)
        {
            if (spawnedRows[i] != null && spawnedRows[i].PadFocusTarget != null
                && spawnedRows[i].PadFocusTarget.gameObject == selected)
                return i;
        }

        return -1;
    }

    /// <summary>
    /// 元の位置へ戻す。売り切れて押せなくなっていたら近い行へ寄せる ――
    /// 「さっきまで居た場所」に居られないとき、閉じるボタンまで飛ばされるのが一番迷う。
    /// </summary>
    void RestoreRowFocus(int index)
    {
        if (index < 0 || !UiInputMode.IsSelectionMode)
            return;

        for (int offset = 0; offset < spawnedRows.Count; offset++)
        {
            int forward = index + offset;
            if (forward < spawnedRows.Count && spawnedRows[forward] != null
                && spawnedRows[forward].PadFocusTarget != null)
            {
                UiEventSystemUtility.FocusSelectable(spawnedRows[forward].PadFocusTarget);
                return;
            }

            int back = index - offset;
            if (back >= 0 && back < spawnedRows.Count && spawnedRows[back] != null
                && spawnedRows[back].PadFocusTarget != null)
            {
                UiEventSystemUtility.FocusSelectable(spawnedRows[back].PadFocusTarget);
                return;
            }
        }

        if (closeButton != null)
            UiEventSystemUtility.FocusSelectable(closeButton);
    }

    void OnBuyEntryClicked(int entryIndex)
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null)
            return;

        if (!session.TryBuyCatalogEntry(ShownCatalog, entryIndex, out string failReason))
        {
            if (!string.IsNullOrEmpty(failReason))
                Debug.LogWarning("[GuildShop] 購入失敗: " + failReason);
            RefreshShopList();
            return;
        }

        RefreshShopList();
    }

    void RestoreScrollY(float y)
    {
        if (scrollRect == null || scrollRect.content == null)
            return;

        RectTransform content = scrollRect.content;
        RectTransform viewport = scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform;
        float viewportHeight = viewport != null ? viewport.rect.height : 0f;
        float scrollable = Mathf.Max(0f, content.rect.height - viewportHeight);
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, Mathf.Clamp(y, 0f, scrollable));
        scrollRect.velocity = Vector2.zero;
    }

    void ResetScrollPosition()
    {
        if (scrollRect == null)
            return;

        scrollRect.verticalNormalizedPosition = 1f;
    }

    void ClearRows()
    {
        for (int i = 0; i < spawnedRows.Count; i++)
        {
            if (spawnedRows[i] == null)
                continue;
            // Destroy はフレームの終わりまで待つので、そのままだと同じフレームで作った新しい行と
            // 古い行が並んだまま並べ直され、一覧の高さが一瞬 2 倍になる（買うたびにスクロールがずれる原因）。
            // 先に外して並びから抜いておく。
            GameObject old = spawnedRows[i].gameObject;
            old.SetActive(false);
            old.transform.SetParent(null, false);
            Destroy(old);
        }

        spawnedRows.Clear();
        _rowEntryIndices.Clear();
    }

    static TMP_Text EnsureButtonLabel(Button button, string defaultText)
    {
        if (button == null)
            return null;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            return label;

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(button.transform, false);
        RectTransform rect = labelGo.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        label = labelGo.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 22;
        label.color = Color.white;
        label.text = defaultText;
        label.raycastTarget = false;
        return label;
    }

    static Button FindButton(Transform root, params string[] names)
    {
        if (root == null)
            return null;

        for (int i = 0; i < names.Length; i++)
        {
            Transform tr = root.Find(names[i]);
            if (tr != null)
            {
                Button button = tr.GetComponent<Button>();
                if (button != null)
                    return button;
            }
        }

        return null;
    }
}
