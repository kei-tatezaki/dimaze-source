using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Upgrade ショップ。カテゴリボタンは Catalog、詳細ページは Main Canvas 上に手置きする。
///
/// **2026-09-06 改修（設計 Docs/Hub_ShopScene_Design.md §7-1h）**
/// 以前は「カテゴリ一覧の画面」→「ページの画面」の**二階建て**だった。
/// 一覧側は 1280x900 の箱にボタンが2つ浮くだけの空白画面で、目的に着くのに2クリック、
/// 戻るのに「戻る」ボタンという往復が必要だった。
/// 今は**左のタブ列を常時出したまま**中身だけ差し替える一階建て。開いた瞬間に先頭カテゴリが出る。
/// そのため「戻る」ボタンは使わない（Esc は常に閉じる）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GuildUpgradeShopPanelUI : MonoBehaviour
{
    const float OverlayPanelWidth = 1120f;
    const float OverlayPanelHeight = 600f;

    /// <summary>タブ（カテゴリボタン）の配色。選択中＝真鍮寄り、非選択＝石。設計 §4-3。</summary>
    static readonly Color TabIdleColor = new(0.16f, 0.14f, 0.12f, 0.94f);
    static readonly Color TabSelectedColor = new(0.32f, 0.25f, 0.15f, 1f);
    static readonly Color TabIdleTextColor = new(0.73f, 0.68f, 0.61f, 1f);
    static readonly Color TabSelectedTextColor = new(0.83f, 0.66f, 0.36f, 1f);

    public static GuildUpgradeShopPanelUI Instance { get; private set; }

    [Header("Catalog")]
    [SerializeField] GuildUpgradeCatalog upgradeCatalog;

    [Header("UI")]
    [SerializeField] GameObject panelRoot;
    [SerializeField] Transform categoryButtonContainer;
    [SerializeField] Button categoryButtonPrefab;
    [Tooltip("PouchUpgradePage / StaminaUpgradePage などを手置きする親")]
    [SerializeField] Transform pageHost;
    [SerializeField] Button closeButton;
    [SerializeField] Button backButton;

    readonly List<Button> _categoryButtons = new();
    readonly List<string> _categoryButtonIds = new();
    readonly Dictionary<string, GuildUpgradePageBase> _pagesById = new();
    GuildUpgradePageBase _activePage;
    string _activeCategoryId;
    TMP_Text _hubTitleText;
    TMP_Text _hubHintText;

    bool _wired;
    int _padFocusLostFrames;
    Transform _originalParent;
    int _originalSiblingIndex;
    bool _hasOriginalRect;
    Vector2 _originalAnchorMin;
    Vector2 _originalAnchorMax;
    Vector2 _originalPivot;
    Vector2 _originalAnchoredPosition;
    Vector2 _originalSizeDelta;

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

    public void SetCatalog(GuildUpgradeCatalog catalog) => upgradeCatalog = catalog;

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
        RegisterPlacedPages();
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
        RefreshHubHeaderText();
        // タブ列は常時出ているので、開いている間は言語が変わるたびにラベルを作り直す。
        if (IsOpen)
            RebuildCategoryButtons();
        RefreshWalletAndPages();
    }

    void OnDestroy()
    {
        UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
        if (Instance == this)
            Instance = null;
    }

    void Update()
    {
        if (!IsOpen)
            return;

        // 購入でボタンが押せなくなる／作り直されると、パッドの選択が消えて何も選べなくなっていた。
        // 消えていたら既定の焦点へ戻す（上に ESC メニュー等が乗っている間はそちらの担当）。
        if (UiPanelStack.TopOpenLayer <= UiPanelStack.Layer.GuildOverlay
            && UiPadFocus.TickFocusLost(ref _padFocusLostFrames))
            FocusDefaultSelectable();

        if (!WasUiCancelPressedThisFrame())
            return;

        // タブ列が常時出ているので「一覧に戻る」という段が無い。Esc は常に閉じる。
        ClosePanel();
    }

    static bool WasUiCancelPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        UnityEngine.InputSystem.InputAction cancel = ProjectInputActions.UiCancel;
        return cancel != null && cancel.WasPerformedThisFrame();
#else
        return false;
#endif
    }

    void ResolveReferences()
    {
        if (panelRoot == null)
        {
            Transform tr = transform;
            if (tr.name != "GuildUpgradeShopPanel")
                tr = transform.Find("GuildUpgradeShopPanel");
            panelRoot = tr != null ? tr.gameObject : gameObject;
        }

        if (panelRoot == null)
            return;

        Transform root = panelRoot.transform;

        if (categoryButtonContainer == null)
        {
            categoryButtonContainer = root.Find("CategoryButtonGrid");
            if (categoryButtonContainer == null)
                categoryButtonContainer = root.Find("CategoryButtonRow");
        }

        if (pageHost == null)
            pageHost = root.Find("CategoryPageHost");

        if (closeButton == null)
            closeButton = FindButton(root, "GuildUpgradeCloseButton", "CloseButton");

        if (backButton == null)
            backButton = FindButton(root, "GuildUpgradeBackButton", "BackButton");

        EnsureRuntimeShell(root);
    }

    void EnsureRuntimeShell(Transform root)
    {
        if (categoryButtonContainer == null)
        {
            Transform row = root.Find("CategoryButtonGrid");
            if (row == null)
            {
                var rowGo = new GameObject("CategoryButtonGrid", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                rowGo.transform.SetParent(root, false);
                var rowRect = rowGo.GetComponent<RectTransform>();
                rowRect.anchorMin = new Vector2(0.025f, 0.04f);
                rowRect.anchorMax = new Vector2(0.235f, 0.855f);
                rowRect.offsetMin = Vector2.zero;
                rowRect.offsetMax = Vector2.zero;
                row = rowGo.transform;
            }

            categoryButtonContainer = row;
        }

        ConfigureCategoryButtonLayout(categoryButtonContainer);

        if (pageHost == null)
        {
            Transform host = root.Find("CategoryPageHost");
            if (host == null)
            {
                var hostGo = new GameObject("CategoryPageHost", typeof(RectTransform));
                hostGo.transform.SetParent(root, false);
                var hostRect = hostGo.GetComponent<RectTransform>();
                hostRect.anchorMin = new Vector2(0.26f, 0.04f);
                hostRect.anchorMax = new Vector2(0.975f, 0.855f);
                hostRect.offsetMin = Vector2.zero;
                hostRect.offsetMax = Vector2.zero;
                host = hostGo.transform;
            }

            pageHost = host;
        }

        if (categoryButtonPrefab == null)
            categoryButtonPrefab = CreateRuntimeCategoryButtonTemplate(root);

        if (closeButton == null)
        {
            closeButton = CreateRuntimeButton(root, "GuildUpgradeCloseButton", new Vector2(1f, 1f), "×");
            closeButton.onClick.AddListener(OnCloseClicked);
            // 「×」は 253x70 の板ではなく正方形。ヘッダ右上に収める（§7-1h）。
            var closeRect = (RectTransform)closeButton.transform;
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(44f, 44f);
            closeRect.anchoredPosition = new Vector2(-20f, -20f);
        }

        if (backButton == null)
        {
            backButton = CreateRuntimeButton(root, "GuildUpgradeBackButton", new Vector2(0.15f, 0.92f), GameStrings.Get("interact.back"));
            backButton.onClick.AddListener(OnBackClicked);
            backButton.gameObject.SetActive(false);
        }

        EnsureHubHeader(root);
    }

    void EnsureHubHeader(Transform root)
    {
        if (_hubTitleText == null)
        {
            Transform titleTr = root.Find("GuildUpgradeHubTitle");
            _hubTitleText = titleTr != null ? titleTr.GetComponent<TMP_Text>() : null;
        }

        if (_hubTitleText == null)
        {
            var titleGo = new GameObject("GuildUpgradeHubTitle", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(root, false);
            var rect = titleGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(420f, 40f);
            rect.anchoredPosition = new Vector2(28f, -18f);
            _hubTitleText = titleGo.GetComponent<TextMeshProUGUI>();
            _hubTitleText.alignment = TextAlignmentOptions.Left;
            _hubTitleText.fontSize = 30f;
            _hubTitleText.fontStyle = FontStyles.Bold;
            _hubTitleText.color = new Color(0.83f, 0.66f, 0.36f, 1f);
            _hubTitleText.raycastTarget = false;
            ApplyDefaultFont(_hubTitleText);
        }

        if (_hubHintText == null)
        {
            Transform hintTr = root.Find("GuildUpgradeHubHint");
            _hubHintText = hintTr != null ? hintTr.GetComponent<TMP_Text>() : null;
        }

        if (_hubHintText == null)
        {
            var hintGo = new GameObject("GuildUpgradeHubHint", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            hintGo.transform.SetParent(root, false);
            var rect = hintGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(620f, 26f);
            rect.anchoredPosition = new Vector2(30f, -58f);
            _hubHintText = hintGo.GetComponent<TextMeshProUGUI>();
            _hubHintText.alignment = TextAlignmentOptions.Left;
            _hubHintText.fontSize = 17f;
            _hubHintText.color = new Color(0.72f, 0.68f, 0.61f, 1f);
            _hubHintText.raycastTarget = false;
            ApplyDefaultFont(_hubHintText);
        }

        RefreshHubHeaderText();
    }

    void RefreshHubHeaderText()
    {
        if (_hubTitleText != null)
            _hubTitleText.text = GameStrings.Get("upgrade.shop_title");

        if (_hubHintText != null)
            _hubHintText.text = GameStrings.Get("upgrade.hub_hint");
    }

    void SetHubHeaderVisible(bool visible)
    {
        if (_hubTitleText != null)
            _hubTitleText.gameObject.SetActive(visible);

        if (_hubHintText != null)
            _hubHintText.gameObject.SetActive(visible);
    }

    static Button CreateRuntimeButton(Transform root, string name, Vector2 anchor, string labelText)
    {
        Transform existing = root.Find(name);
        if (existing != null)
            return existing.GetComponent<Button>();

        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(root, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(120f, 40f);
        go.GetComponent<Image>().color = new Color(0.22f, 0.28f, 0.36f, 0.95f);

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(go.transform, false);
        var labelRect = labelGo.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        var label = labelGo.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 18f;
        label.text = labelText ?? string.Empty;
        label.raycastTarget = false;
        ApplyDefaultFont(label);
        return go.GetComponent<Button>();
    }

    static Button CreateRuntimeCategoryButtonTemplate(Transform root)
    {
        Transform existing = root.Find("CategoryButtonTemplate");
        if (existing != null)
        {
            existing.gameObject.SetActive(false);
            return existing.GetComponent<Button>();
        }

        var go = new GameObject(
            "CategoryButtonTemplate",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button),
            typeof(LayoutElement));
        go.transform.SetParent(root, false);
        go.SetActive(false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(240f, 54f);
        go.GetComponent<Image>().color = TabIdleColor;
        var layout = go.GetComponent<LayoutElement>();
        layout.preferredHeight = 54f;
        layout.flexibleWidth = 1f;
        layout.flexibleHeight = 0f;

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(go.transform, false);
        var labelRect = labelGo.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        var label = labelGo.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 20f;
        label.raycastTarget = false;
        ApplyDefaultFont(label);
        return go.GetComponent<Button>();
    }

    static void ApplyDefaultFont(TMP_Text label)
    {
        if (label != null && TMP_Settings.defaultFontAsset != null)
            label.font = TMP_Settings.defaultFontAsset;
    }

    void WireButtons()
    {
        if (_wired)
            return;

        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(OnCloseClicked);
            closeButton.onClick.AddListener(OnCloseClicked);
            EnsureSelectionFeedback(closeButton);
        }

        if (backButton != null)
        {
            backButton.onClick.RemoveListener(OnBackClicked);
            backButton.onClick.AddListener(OnBackClicked);
            EnsureSelectionFeedback(backButton);
        }

        _wired = true;
    }

    static void EnsureSelectionFeedback(Selectable selectable)
    {
        if (selectable == null)
            return;
        if (selectable.GetComponent<UiGamepadSelectionFeedback>() == null)
            selectable.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    void RegisterPlacedPages()
    {
        if (pageHost == null)
            return;

        GuildUpgradePageBase[] pages = pageHost.GetComponentsInChildren<GuildUpgradePageBase>(true);
        for (int i = 0; i < pages.Length; i++)
        {
            GuildUpgradePageBase page = pages[i];
            if (page == null || string.IsNullOrEmpty(page.PageUpgradeId))
            {
                Debug.LogWarning("[GuildUpgrade] upgradeId 未設定のページがあります。", page);
                continue;
            }

            if (_pagesById.ContainsKey(page.PageUpgradeId))
            {
                Debug.LogWarning("[GuildUpgrade] upgradeId が重複しています: " + page.PageUpgradeId, page);
                continue;
            }

            page.BindOwner(this);
            page.gameObject.SetActive(false);
            _pagesById[page.PageUpgradeId] = page;
            ApplyCatalogDataToPage(page);
        }
    }

    void ApplyCatalogDataToPage(GuildUpgradePageBase page)
    {
        GuildUpgradeCatalogEntry entry = FindCatalogEntry(page.PageUpgradeId);
        if (entry == null)
            return;

        if (page is GuildUpgradePouchPageUI pouchPage)
            pouchPage.SetCatalog(ResolveSlotExpansionCatalog(entry));

        if (page is GuildUpgradeStaminaPageUI staminaPage)
            staminaPage.SetCatalog(ResolveStaminaUpgradeCatalog(entry));
    }

    GuildUpgradeCatalogEntry FindCatalogEntry(string upgradeId)
    {
        if (upgradeCatalog == null || string.IsNullOrEmpty(upgradeId))
            return null;

        for (int i = 0; i < upgradeCatalog.EntryCount; i++)
        {
            GuildUpgradeCatalogEntry entry = upgradeCatalog.GetEntry(i);
            if (entry != null && entry.upgradeId == upgradeId)
                return entry;
        }

        return null;
    }

    StaminaUpgradeCatalog ResolveStaminaUpgradeCatalog(GuildUpgradeCatalogEntry entry)
    {
        if (entry == null)
            return null;

        if (entry.staminaUpgradeCatalog != null)
            return entry.staminaUpgradeCatalog;

        if (entry.pagePrefab is GuildUpgradeStaminaPageUI prefabPage)
            return prefabPage.Catalog;

        return null;
    }

    internal StaminaUpgradeCatalog FindStaminaUpgradeCatalog(string upgradeId)
    {
        GuildUpgradeCatalogEntry entry = FindCatalogEntry(upgradeId);
        return entry != null ? ResolveStaminaUpgradeCatalog(entry) : null;
    }

    SlotExpansionCatalog ResolveSlotExpansionCatalog(GuildUpgradeCatalogEntry entry)
    {
        if (entry == null)
            return null;

        if (entry.slotExpansionCatalog != null)
            return entry.slotExpansionCatalog;

        if (entry.pagePrefab is GuildUpgradePouchPageUI prefabPage)
            return prefabPage.SlotCatalog;

        return null;
    }

    internal SlotExpansionCatalog FindSlotExpansionCatalog(string upgradeId)
    {
        GuildUpgradeCatalogEntry entry = FindCatalogEntry(upgradeId);
        return entry != null ? ResolveSlotExpansionCatalog(entry) : null;
    }

    public void OpenPanel()
    {
        if (!GameSessionState.CanTradeAtGuild())
        {
            string reason = GameStrings.Get("error.guild_only_buy");
            Debug.LogWarning("[GuildUpgrade] ギルドにいるときだけ Upgrade を開けます。");
            GameplayGuideDirector.TryShowTransientMessage(reason, force: true);
            return;
        }

        ResolveReferences();
        WireButtons();
        if (_pagesById.Count == 0)
            RegisterPlacedPages();

        ReleaseOrphanedStackEntry();

        if (IsOpen)
        {
            RefreshWalletAndPages();
            ApplyOpenPresentation();
            return;
        }

        EnsureBackpackClosed();
        if (!UiPanelStack.TryPush(UiPanelStack.Layer.GuildOverlay))
        {
            Debug.LogWarning("[GuildUpgrade] UiPanelStack へ登録できませんでした。");
            return;
        }

        if (panelRoot == null)
        {
            UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
            return;
        }

        MountPanelOnCanvasOverlay();
        panelRoot.SetActive(true);
        HubAudio.PlayPanelOpen();
        UiPanelStack.BringPanelToFront(panelRoot);
        ShowCategoryHub();
        RefreshWalletAndPages();
        ApplyOpenPresentation();
    }

    public void ClosePanel()
    {
        CloseActivePage();
        ClearCategoryButtons();

        if (UiPanelStack.IsLayerOpen(UiPanelStack.Layer.GuildOverlay))
            UiPanelStack.Pop(UiPanelStack.Layer.GuildOverlay);

        if (panelRoot != null)
        {
            bool wasOpen = panelRoot.activeSelf;
            panelRoot.SetActive(false);
            if (wasOpen)
                HubAudio.PlayPanelClose();
        }

        RestorePanelParent();
        EnsureBackpackClosed();
        UiCursorPolicy.ApplyGameplayCursorIfAllowed();
    }

    void ApplyOpenPresentation()
    {
        UiEventSystemUtility.EnsureSingleEventSystem();
        UiCursorPolicy.ApplyMenuCursor();
        FocusDefaultSelectable();
    }

    void FocusDefaultSelectable()
    {
        if (_activePage != null)
        {
            Selectable pageFocus = _activePage.GetDefaultFocusSelectable();
            if (pageFocus != null)
            {
                UiInputMode.FocusOrClear(null, pageFocus);
                return;
            }

            if (backButton != null && backButton.gameObject.activeInHierarchy)
            {
                UiInputMode.FocusOrClear(null, backButton);
                return;
            }
        }
        else if (_categoryButtons.Count > 0 && _categoryButtons[0] != null)
        {
            UiInputMode.FocusOrClear(null, _categoryButtons[0]);
            return;
        }

        if (closeButton != null)
            UiInputMode.FocusOrClear(null, closeButton);
    }

    void ReleaseOrphanedStackEntry()
    {
        if (!IsOpen && UiPanelStack.IsLayerOpen(UiPanelStack.Layer.GuildOverlay))
            UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
    }

    /// <summary>
    /// タブ列は**縦**。横一列だと HorizontalLayoutGroup が 2 個のボタンを 1 個 420px まで引き伸ばして
    /// 「タブ」ではなく「巨大なリスト行」に見えていた（§7-1h）。
    /// 縦なら幅がタブ列の幅で決まり、項目が増えても形が崩れない。
    /// </summary>
    static void ConfigureCategoryButtonLayout(Transform container)
    {
        if (container == null)
            return;

        GridLayoutGroup grid = container.GetComponent<GridLayoutGroup>();
        if (grid != null)
        {
            if (Application.isPlaying)
                Destroy(grid);
            else
                DestroyImmediate(grid);
        }

        HorizontalLayoutGroup horizontal = container.GetComponent<HorizontalLayoutGroup>();
        if (horizontal != null)
        {
            if (Application.isPlaying)
                Destroy(horizontal);
            else
                DestroyImmediate(horizontal);
        }

        VerticalLayoutGroup vertical = container.GetComponent<VerticalLayoutGroup>();
        if (vertical == null)
            vertical = container.gameObject.AddComponent<VerticalLayoutGroup>();

        if (vertical == null)
            return;

        vertical.spacing = 8f;
        vertical.padding = new RectOffset(0, 0, 0, 0);
        vertical.childAlignment = TextAnchor.UpperCenter;
        vertical.childControlWidth = true;
        vertical.childControlHeight = true;
        vertical.childForceExpandWidth = true;
        // 縦に伸びきらせない。上から詰めて、余りは空けておく。
        vertical.childForceExpandHeight = false;
    }

    public void RefreshWalletAndPages()
    {
        PlayerWalletGoldHud.RefreshIfActive();
        _activePage?.RefreshPage();
    }

    /// <summary>ページ内容再生成後にパッドフォーカスを付け直す。</summary>
    public void RefocusAfterContentChange() => FocusDefaultSelectable();

    /// <summary>タブ列を作り直し、先頭カテゴリをそのまま開く。空の一覧画面は出さない（§7-1h）。</summary>
    void ShowCategoryHub()
    {
        RefreshHubHeaderText();
        SetHubHeaderVisible(true);
        RebuildCategoryButtons();
        SetHubNavigationVisible(showBack: false);
        if (categoryButtonContainer != null)
        {
            categoryButtonContainer.gameObject.SetActive(true);
            BringCategoryHubToFront();
        }

        // 前回開いていたカテゴリを覚えていればそこへ、無ければ先頭へ。
        string target = _activeCategoryId;
        if (string.IsNullOrEmpty(target) || !_categoryButtonIds.Contains(target))
            target = _categoryButtonIds.Count > 0 ? _categoryButtonIds[0] : null;

        if (!string.IsNullOrEmpty(target))
            OpenCategory(target);
        else
            CloseActivePage();

        FocusDefaultSelectable();
    }

    /// <summary>選択中のタブだけ真鍮で塗る。今どこにいるかはタブが唯一の手掛かりになるので必須。</summary>
    void ApplyTabSelection()
    {
        for (int i = 0; i < _categoryButtons.Count; i++)
        {
            Button button = _categoryButtons[i];
            if (button == null)
                continue;

            bool selected = i < _categoryButtonIds.Count && _categoryButtonIds[i] == _activeCategoryId;

            // UiTheme のボタンは自分で色を持つ。「いま開いている」だけ渡す（2026-10-13）。
            UiThemeButton theme = button.GetComponent<UiThemeButton>();
            if (theme != null)
            {
                theme.SetCurrent(selected);
                continue;
            }

            var image = button.GetComponent<Image>();
            if (image != null)
                image.color = selected ? TabSelectedColor : TabIdleColor;

            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.color = selected ? TabSelectedTextColor : TabIdleTextColor;
                label.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            }
        }
    }

    void BringCategoryHubToFront()
    {
        if (categoryButtonContainer == null)
            return;

        int insertBeforeNav = closeButton != null
            ? closeButton.transform.GetSiblingIndex()
            : panelRoot.transform.childCount;
        categoryButtonContainer.SetSiblingIndex(insertBeforeNav);
    }

    void RebuildCategoryButtons()
    {
        ClearCategoryButtons();
        if (upgradeCatalog == null || categoryButtonContainer == null || categoryButtonPrefab == null)
            return;

        var sorted = new List<GuildUpgradeCatalogEntry>();
        for (int i = 0; i < upgradeCatalog.EntryCount; i++)
        {
            GuildUpgradeCatalogEntry entry = upgradeCatalog.GetEntry(i);
            if (entry == null || string.IsNullOrEmpty(entry.upgradeId))
                continue;
            sorted.Add(entry);
        }

        sorted.Sort((a, b) => a.sortOrder.CompareTo(b.sortOrder));

        for (int i = 0; i < sorted.Count; i++)
        {
            GuildUpgradeCatalogEntry entry = sorted[i];
            if (!_pagesById.TryGetValue(entry.upgradeId, out GuildUpgradePageBase page) || !page.CanShow())
                continue;

            Button button = Instantiate(categoryButtonPrefab, categoryButtonContainer);
            button.gameObject.SetActive(true);
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = string.IsNullOrEmpty(entry.displayNameKey)
                    ? entry.upgradeId
                    : GameStrings.Get(entry.displayNameKey);
                // UiTheme のボタン（見本に焼き込み済み）は書体と色をそのまま使う。
                if (button.GetComponent<UiThemeButton>() == null)
                {
                    label.color = Color.white;
                    ApplyDefaultFont(label);
                }
            }

            string capturedId = entry.upgradeId;
            button.onClick.AddListener(() => OpenCategory(capturedId));
            if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
                button.gameObject.AddComponent<UiGamepadSelectionFeedback>();
            // 実行時生成なので Installer の Awake 一括付与から漏れる。押した反応を自分で付ける。
            // 音は HubAudio.PlayTabSwitch() が鳴らすので、汎用クリック音は付けない。
            UiButtonFeedbackInstaller.ApplyToRuntimeButton(button, includeSound: false);
            _categoryButtons.Add(button);
            _categoryButtonIds.Add(capturedId);
        }

        if (categoryButtonContainer is RectTransform rect)
            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);

        ApplyTabSelection();
    }

    /// <summary>タブ列は出したまま、右側の中身だけ差し替える。</summary>
    void OpenCategory(string upgradeId)
    {
        if (!_pagesById.TryGetValue(upgradeId, out GuildUpgradePageBase page) || page == null)
            return;

        // 同じタブを押し直したときは鳴らさない（連打でうるさくなる）
        if (_activeCategoryId != upgradeId && _activePage != null)
            HubAudio.PlayTabSwitch();

        CloseActivePage();

        _activeCategoryId = upgradeId;
        _activePage = page;
        _activePage.gameObject.SetActive(true);
        _activePage.transform.SetAsLastSibling();
        _activePage.OnPageOpened();
        ApplyTabSelection();
        RefreshWalletAndPages();
    }

    void CloseActivePage()
    {
        if (_activePage == null)
            return;

        _activePage.OnPageClosed();
        _activePage.gameObject.SetActive(false);
        _activePage = null;
    }

    /// <summary>一階建てになったので「戻る」は常に出さない。引数は互換のため残す。</summary>
    void SetHubNavigationVisible(bool showBack)
    {
        if (backButton != null)
            backButton.gameObject.SetActive(false);
    }

    void ClearCategoryButtons()
    {
        for (int i = 0; i < _categoryButtons.Count; i++)
        {
            if (_categoryButtons[i] != null)
                Destroy(_categoryButtons[i].gameObject);
        }

        _categoryButtons.Clear();
        _categoryButtonIds.Clear();
    }

    void OnCloseClicked() => ClosePanel();

    void OnBackClicked() => ShowCategoryHub();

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
        rect.sizeDelta = new Vector2(OverlayPanelWidth, OverlayPanelHeight);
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
