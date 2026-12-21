using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Text.RegularExpressions;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Tab でインベントリを開閉し、ItemBox の内容を UI に反映する。
/// スロットの見た目は Hierarchy / Inspector のまま。クリックは既存 Button にリスナーだけ接続する。
/// </summary>
public class ItemBoxUI : MonoBehaviour
{
    const float DoubleClickWindowSeconds = 0.35f;

    public static ItemBoxUI instance;
    public static bool IsInventoryOpen { get; private set; }

    /// <summary>チュートリアル等で Tab による閉じ操作を抑止する。</summary>
    static bool _preventClose;
    public static bool PreventClose
    {
        get => _preventClose;
        set
        {
            _preventClose = value;
            instance?.SyncCloseButtonInteractable();
        }
    }

    public static event Action InventoryOpened;
    public static event Action InventoryClosed;
    public static event Action SkillTabOpened;

    /// <summary>持ち物／スキル／スペルイーターのタブが切り替わったとき（true = スキルかスペルイーター＝skillPanel を使う側）。フッターの操作説明が聞く。</summary>
    public static event Action<bool> TabChanged;

    /// <summary>今「スキル」タブ（魔法図鑑）を出しているか（持ち物が開いていて、スペルイーターのタブでない時だけ true）。</summary>
    public static bool IsSkillTabShowing => instance != null && instance._showingSkillTab && !instance._showingEaterTab && IsInventoryOpen;

    /// <summary>今「スペルイーター」タブ（枝の画面）を出しているか。</summary>
    public static bool IsEaterTabShowing => instance != null && instance._showingEaterTab && IsInventoryOpen;

    /// <summary>チュートリアル用: 「スペルイーター」タブのボタンの矩形（無い・出ていなければ null）。</summary>
    public static RectTransform EaterTabButtonRectForTutorial
        => instance != null && instance._eaterButton != null && instance._eaterButton.gameObject.activeInHierarchy ? instance._eaterButton.transform as RectTransform : null;

    /// <summary>チュートリアル用: 「スキル」タブのボタンの矩形（無ければ名前で探す。見つからなければ null）。</summary>
    public static RectTransform SkillTabButtonRectForTutorial
    {
        get
        {
            if (instance == null) return null;
            if (instance.skillButton != null) return instance.skillButton.transform as RectTransform;
            Transform root = instance.backPackPanel != null ? instance.backPackPanel.transform : instance.transform;
            Transform t = FindChildRecursive(root, "SkillButton");
            return t as RectTransform;
        }
    }

    /// <summary>チュートリアル用: バックパックの Canvas（重なり順の基準）。無ければ null。</summary>
    public static Canvas BackpackCanvasForTutorial
    {
        get
        {
            if (instance == null) return null;
            Canvas c = instance._panelCanvas != null ? instance._panelCanvas : instance.ResolvePanelCanvas();
            return c != null ? c.rootCanvas : null;
        }
    }

    [Tooltip("レガシー: 旧Input用トグルキー（InputAction優先）")]
    [HideInInspector] public KeyCode toggleKey = KeyCode.Tab;

    [Header("シーン内の参照（Inspector で割り当て）")]
    [Tooltip("ItemBoxPanel / SkillPanel / タブボタンをまとめる親。例: BackPackPanel")]
    public GameObject backPackPanel;

    public GameObject inventoryPanel;

    [Tooltip("Tab で開いた時だけ表示する装備枠")]
    public GameObject equipmentPanel;

    [Tooltip("SkillButton で表示するスキル一覧・割当パネル")]
    public GameObject skillPanel;

    [Header("ItemBox 内タブ")]
    [Tooltip("SkillPanel から ItemBoxPanel に戻るボタン")]
    public Button itemBoxButton;

    [Tooltip("ItemBoxPanel から SkillPanel に切り替えるボタン")]
    public Button skillButton;

    [Tooltip("BackPackPanel 左上の閉じるボタン")]
    public Button closeButton;

    [Tooltip("BackPack 下部のすべて閉じるボタン")]
    public Button closeAllButton;

    [Header("インベントリスロット枠色")]
    [Tooltip("スロット内側のレア度塗りの濃さ。0 で無効。")]
    [SerializeField, Range(0f, 1f)] float raritySlotFillAlpha = 0.45f;
    // 既定値は BackpackUiTheme から採る。スロットの枠絵は茶なので、以前の青系を掛けると
    // くすんだ灰色になり、「拡張済み」と「素」の差が色として読めないまま濁っていた。
    [SerializeField] Color baseSlotFrameColor = BackpackUiTheme.SlotFrameBase;
    [SerializeField] Color expandedSlotFrameColor = BackpackUiTheme.SlotFrameExpanded;
    [SerializeField] Color lockedSlotFrameColor = BackpackUiTheme.SlotFrameLocked;
    [SerializeField] Color hotbarSlotFrameColor = BackpackUiTheme.SlotFrameHotbar;
    [SerializeField] Color hotbarExpandedSlotFrameColor = BackpackUiTheme.SlotFrameHotbarExpanded;
    [SerializeField] Color hotbarLockedSlotFrameColor = BackpackUiTheme.SlotFrameHotbarLocked;

    public Color BaseSlotFrameColor => baseSlotFrameColor;
    public Color ExpandedSlotFrameColor => expandedSlotFrameColor;
    public Color LockedSlotFrameColor => lockedSlotFrameColor;
    public Color HotbarSlotFrameColor => hotbarSlotFrameColor;
    public Color HotbarExpandedSlotFrameColor => hotbarExpandedSlotFrameColor;
    public Color HotbarLockedSlotFrameColor => hotbarLockedSlotFrameColor;
    public Sprite InventoryEmptySlotSprite => _inventoryEmptySlotSprite;

    [Header("タブボタン見た目")]
    [Tooltip("旧：板のタブの色。2026-10-05 から文字のタブになり使っていない。")]
    [SerializeField] Color activeTabButtonColor = BackpackUiTheme.TabActive;
    [Tooltip("旧：板のタブの色。2026-10-05 から文字のタブになり使っていない。")]
    [SerializeField] Color inactiveTabButtonColor = BackpackUiTheme.TabInactive;
    [Tooltip("いま出しているタブの板の色（真鍮で塗りつぶし）。")]
    [SerializeField] Color activeTabPlateColor = UiTheme.Brass;
    [Tooltip("出していないタブの板の色（暗い板＋真鍮の縁）。")]
    [SerializeField] Color inactiveTabPlateColor = UiTheme.SurfaceLight;
    [Tooltip("出していないタブにカーソル／パッドの焦点が乗ったときの板の色。")]
    [SerializeField] Color hoverTabPlateColor = UiTheme.BrassDeep;

    [Tooltip("スロットクリック時の説明テキスト")]
    public TMP_Text itemInfoText;

    [Tooltip("任意。装備パネルのステータス表示")]
    public ItemBoxPlayerStatsUI playerStatsUi;

    [Tooltip("任意。スロット右クリック用メニュー")]
    public ItemBoxContextMenuUI contextMenu;

    [Header("開いている間・画面ディマー")]
    [Tooltip("バックパック表示中にゲーム画面を薄くするオーバーレイ色。")]
    [SerializeField] Color inventoryWorldDimColor = new Color(0f, 0f, 0f, 0.48f);

    Canvas _panelCanvas;
    Image _inventoryWorldDimmer;
    bool _cursorUnlockedByThisUI;
    bool _inventorySlotClicksWired;
    float _lastSlotClickUnscaledTime = -10f;
    int _lastSlotClickIndex = -1;
    RectTransform _dragIconRect;
    Image _dragIconImage;
    Sprite _inventoryEmptySlotSprite;
    bool _showingSkillTab;
    bool _showingEaterTab;          // スペルイーターのタブ（skillPanel を使い回すので、出している間は _showingSkillTab も true）
    Button _eaterButton;            // 実行時に「スキル」タブのボタンを複製して作る
    bool _eaterGlyphShifted;
    bool _guildShopTradeLayoutActive;
    bool _tabButtonsWired;
    bool _closeButtonWired;
    bool _closeAllButtonWired;
    bool _deferredSlotRefreshDone;
    int _padFocusLostFrames;
    static readonly Regex SlotNameRegex = new(@"^Slot(\d+)$", RegexOptions.Compiled);

    void Awake()
    {
        instance = this;
    }

    void OnEnable()
    {
        ItemBox.InventoryChanged += OnItemBoxInventoryChanged;
        ItemBox.EquipmentChanged += OnItemBoxEquipmentChanged;
        GameSettings.LanguageChanged += HandleLanguageChangedForEaterTab;
    }

    void OnDisable()
    {
        ItemBox.InventoryChanged -= OnItemBoxInventoryChanged;
        ItemBox.EquipmentChanged -= OnItemBoxEquipmentChanged;
        GameSettings.LanguageChanged -= HandleLanguageChangedForEaterTab;
        if (IsInventoryOpen)
        {
            IsInventoryOpen = false;
            UiPanelStack.ReleaseLayer(UiPanelStack.Layer.Inventory);
        }
        ApplyCursorVisibility(false);
        EndDragVisual();
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    public static ItemBoxUI ResolveInstance()
    {
        if (instance != null)
            return instance;

        instance = FindFirstObjectByType<ItemBoxUI>(FindObjectsInactive.Include);
        return instance;
    }

    /// <summary>ギルドショップ用。BackPack を開き、装備パネルの代わりに売却/購買 UI を出す。</summary>
    public static bool TryOpenInventoryForGuildShop(out string failReason)
    {
        failReason = null;
        ItemBoxUI ui = ResolveInstance();
        if (ui == null)
        {
            failReason = "ItemBoxUI が見つかりません。";
            return false;
        }

        ui.EnsureInitialized();
        if (ui.inventoryPanel == null)
        {
            failReason = "ItemBoxPanel が未設定です。PersistentBootstrap の ItemBox 参照を確認してください。";
            return false;
        }

        ui.SetGuildShopTradeLayoutActive(true);

        if (!IsInventoryOpen)
            ui.OpenInventoryCore(forGuildShop: true);
        else
        {
            ui._showingSkillTab = false;
            ui._showingEaterTab = false;
            ui.ApplyInventoryPanelsOpenState(true);
            ui.RefreshAllSlotsUI();
            ui.RefreshPlayerStatsUi();
        }

        return true;
    }

    public void EnsureInitialized()
    {
        ResolvePanelReferencesIfMissing();
        if (inventoryPanel == null)
            return;

        if (!_inventorySlotClicksWired)
        {
            WireInventorySlotClicks();
            WireInventoryTabButtons();
            WireCloseButton();
            WireCloseAllButton();
            CacheInventoryEmptySlotSpriteFromPrefab();
        }

        if (_panelCanvas == null)
            _panelCanvas = ResolvePanelCanvas();
    }

    void OnItemBoxInventoryChanged() => RefreshAllSlotsUI();
    void OnItemBoxEquipmentChanged() => RefreshEquipmentSlotIcons();

    void Start()
    {
        instance = this;
        EnsureInitialized();
        if (inventoryPanel == null)
            return;

        bool show = IsInventoryOpen;
        if (_panelCanvas != null && show)
            _panelCanvas.gameObject.SetActive(true);
        ApplyInventoryPanelsOpenState(show);
        ApplyCursorVisibility(show);
        RefreshAllSlotsUI();
    }

    void LateUpdate()
    {
        if (_deferredSlotRefreshDone || ItemBox.instance == null)
            return;

        _deferredSlotRefreshDone = true;
        RefreshAllSlotsUI();
    }

    void Update()
    {
        if (inventoryPanel == null)
            return;

        // 手に持っている物の表示（閉じたら移動モードが外れて自動で消える）
        UpdateHeldItemCursor();

        if (PlayerInputModeState.IsGameplayGuideLocked
            && PlayerInputModeState.Current != PlayerInputModeState.Mode.SystemMenu)
            return;

        if (IsInventoryOpen && !_preventClose && WasInventoryCancelPressedThisFrame())
        {
            CloseInventory();
            return;
        }

        if (IsInventoryOpen)
        {
            RecoverPadFocusIfLost();
            TryOpenContextMenuFromGamepadY();
            TryOpenContextMenuFromMiddleOrPadX();
            TrySwitchTabFromShoulders();
        }

        if (!WasInventoryTogglePressedThisFrame())
            return;

        if (PlayerInputModeState.Current == PlayerInputModeState.Mode.SystemMenu)
            return;

        // 閉じるのを止めているあいだは Tab / L1 も効かせない。
        // キャンセル（Esc / B）だけを止めていたので、**個数の小窓を出した状態で
        // L1 を押すと持ち物ごと閉じていた** ―― 小窓のショルダー操作と衝突する。
        if (IsInventoryOpen && _preventClose)
            return;

        if (IsInventoryOpen)
            CloseInventory();
        else if (UiPanelStack.CanOpen(UiPanelStack.Layer.Inventory))
            OpenInventoryCore(forGuildShop: false);
    }

    static bool WasInventoryCancelPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        InputAction cancel = ProjectInputActions.UiCancel;
        if (cancel != null && cancel.WasPerformedThisFrame())
            return true;
#endif
        return false;
    }

    static bool WasInventoryTogglePressedThisFrame()
    {
        InputAction action = ProjectInputActions.OpenInventory;
        if (action != null && action.enabled && action.WasPressedThisFrame())
            return true;

#if ENABLE_INPUT_SYSTEM
        // 表示中は Player マップ OFF のため、閉じる操作は生の Tab / LT も見る。
        // 開閉は同じボタンにしておく（以前は開くのが LT、閉じるのが LB でちぐはぐだった）。
        if (IsInventoryOpen)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
                return true;

            Gamepad gamepad = Gamepad.current;
            if (gamepad != null && gamepad.leftTrigger.wasPressedThisFrame)
                return true;
        }
#endif
        return false;
    }

    public void OpenInventory() => OpenInventoryCore(forGuildShop: false);

    void OpenInventoryCore(bool forGuildShop)
    {
        EnsureInitialized();
        if (inventoryPanel == null)
            return;

        if (!forGuildShop)
            EndGuildShopTradeSession();

        if (IsInventoryOpen)
            return;

        if (!UiPanelStack.TryPush(UiPanelStack.Layer.Inventory))
            return;

        IsInventoryOpen = true;
        if (_panelCanvas == null)
            _panelCanvas = ResolvePanelCanvas();
        if (_panelCanvas != null)
            _panelCanvas.gameObject.SetActive(true);
        _showingSkillTab = false;
        _showingEaterTab = false;
        TabChanged?.Invoke(false);
        ApplyInventoryPanelsOpenState(true);
        UiPanelStack.BringPanelToFront(backPackPanel != null ? backPackPanel : inventoryPanel);
        UiEventSystemUtility.EnsureSingleEventSystem();
        ApplyInventoryDragThreshold(true);
        ApplyCursorVisibility(true);
        RefreshAllSlotsUI();
        RefreshPlayerStatsUi();
        RefreshCloseAllButtonLabel();
        RefreshStaticLocalizedLabels();
        FocusInventoryUi();
        InventoryOpened?.Invoke();
    }

    public void CloseInventory()
    {
        EnsureInitialized();
        if (!IsInventoryOpen || inventoryPanel == null)
            return;

        if (PreventClose)
            return;

        // BackPack 非表示前に戻す。子 UI の OnDisable で InventoryClosed が届かなくなるため。
        EndGuildShopTradeSession();

        IsInventoryOpen = false;
        UiPanelStack.Pop(UiPanelStack.Layer.Inventory);
        ApplyInventoryPanelsOpenState(false);
        ApplyInventoryDragThreshold(false);
        ApplyCursorVisibility(false);
        InventoryClosed?.Invoke();
    }

    void SyncCloseButtonInteractable()
    {
        bool canClose = IsInventoryOpen && !PreventClose;
        if (closeButton != null)
            closeButton.interactable = canClose;
        if (closeAllButton != null)
            closeAllButton.interactable = canClose;
    }

    void ResolvePanelReferencesIfMissing()
    {
        if (backPackPanel == null)
            backPackPanel = FindMainCanvasChild("BackPackPanel");

        if (inventoryPanel == null)
            inventoryPanel = FindUiObject("ItemBoxPanel");

        if (equipmentPanel == null)
            equipmentPanel = FindUiObject("EquipmentPanel");

        if (skillPanel == null)
            skillPanel = FindUiObject("SkillPanel");

        if (itemBoxButton == null)
        {
            var itemBoxButtonGo = FindUiObject("ItemBoxButton");
            if (itemBoxButtonGo != null)
                itemBoxButton = itemBoxButtonGo.GetComponent<Button>();
        }

        if (skillButton == null)
        {
            var skillButtonGo = FindUiObject("SkillButton");
            if (skillButtonGo != null)
                skillButton = skillButtonGo.GetComponent<Button>();
        }

        if (closeButton == null)
        {
            var closeButtonGo = FindUiObject("BackPackCloseButton");
            if (closeButtonGo != null)
                closeButton = closeButtonGo.GetComponent<Button>();
        }

        if (closeAllButton == null)
        {
            var closeAllGo = FindUiObject("BackpackCloseAllButton");
            if (closeAllGo != null)
                closeAllButton = closeAllGo.GetComponent<Button>();
        }

        if (contextMenu == null)
        {
            GameObject contextMenuGo = FindItemBoxPanelObject("ItemBoxContextMenuUIPanel")
                ?? FindItemBoxPanelObject("ItemBoxContextMenu");
            if (contextMenuGo != null)
                contextMenu = contextMenuGo.GetComponent<ItemBoxContextMenuUI>();
        }

        if (itemInfoText == null && inventoryPanel != null)
        {
            var listText = inventoryPanel.transform.Find("ListText");
            if (listText != null)
                itemInfoText = listText.GetComponent<TMP_Text>();
        }
    }

    Canvas ResolvePanelCanvas()
    {
        if (backPackPanel != null)
            return backPackPanel.GetComponentInParent<Canvas>(true);
        return inventoryPanel != null ? inventoryPanel.GetComponentInParent<Canvas>(true) : null;
    }

    GameObject FindUiObject(string objectName)
    {
        if (backPackPanel != null)
        {
            Transform inRoot = FindChildRecursive(backPackPanel.transform, objectName);
            if (inRoot != null)
                return inRoot.gameObject;
        }

        return FindMainCanvasChild(objectName);
    }

    GameObject FindItemBoxPanelObject(string objectName)
    {
        if (inventoryPanel == null)
            return null;

        Transform found = FindChildRecursive(inventoryPanel.transform, objectName);
        return found != null ? found.gameObject : null;
    }

    static GameObject FindMainCanvasChild(string objectName)
    {
        if (string.IsNullOrEmpty(objectName))
            return null;

        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas c = canvases[i];
            if (c == null || c.name != "Main Canvas")
                continue;

            Transform found = FindChildRecursive(c.transform, objectName);
            if (found != null)
                return found.gameObject;
        }

        return null;
    }

    static Transform FindChildRecursive(Transform parent, string objectName)
    {
        if (parent == null)
            return null;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindChildRecursive(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    void WireInventoryTabButtons()
    {
        if (_tabButtonsWired)
            return;

        _tabButtonsWired = true;

        if (itemBoxButton != null)
        {
            itemBoxButton.onClick.RemoveListener(ShowItemBoxTab);
            itemBoxButton.onClick.AddListener(ShowItemBoxTab);
        }

        if (skillButton != null)
        {
            skillButton.onClick.RemoveListener(ShowSkillTab);
            skillButton.onClick.AddListener(ShowSkillTab);
        }

        EnsureEaterButton();
    }

    /// <summary>
    /// 「スペルイーター」タブのボタンを、「スキル」タブのボタンの複製で作る（プレハブは触らない）。
    /// 複製に付いてくる赤い丸（BackpackNewBadge）・個数・キーの絵は取り除く。
    /// </summary>
    void EnsureEaterButton()
    {
        if (_eaterButton != null || !SpellEaterMinimalRules.Enabled || skillButton == null || itemBoxButton == null)
            return;

        Transform parent = skillButton.transform.parent;
        GameObject go = Instantiate(skillButton.gameObject, parent);
        go.name = "SpellEaterButton";

        // 複製に付いてきた飾り（赤い丸・キーの絵）を消す。板と縁と文字だけ残す
        for (int i = go.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = go.transform.GetChild(i);
            if (child.name.Contains("Badge") || child.name.Contains("Glyph"))
                DestroyImmediate(child.gameObject);
            else if (child.name == "Count")
                child.gameObject.SetActive(false);
        }

        var button = go.GetComponent<Button>();
        if (button == null)
        {
            Destroy(go);
            return;
        }

        // 複製された呼び出し（保存されたもの）を止め、こちらの切り替えだけにする
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            button.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(ShowEaterTab);
        _eaterButton = button;

        // 位置: 「スキル」の右。持ち物→スキルの間隔（札の幅＋すき間）をそのまま使う
        var item = itemBoxButton.transform as RectTransform;
        var skill = skillButton.transform as RectTransform;
        var eater = go.transform as RectTransform;
        if (parent.GetComponent<LayoutGroup>() != null)
        {
            go.transform.SetSiblingIndex(skillButton.transform.GetSiblingIndex() + 1);
        }
        else if (item != null && skill != null && eater != null)
        {
            float gap = skill.anchoredPosition.x - item.anchoredPosition.x - item.rect.width;
            if (gap < 0f || gap > 60f) gap = 10f;
            Vector2 step = new Vector2(skill.rect.width + gap, 0f);
            eater.anchoredPosition = skill.anchoredPosition + step;

            // 右の「E / RB」のキーの絵も、新しい最後のタブの右へずらす（1 度だけ）
            var header = skillButton.GetComponentInParent<BackpackTabHeaderUI>(true);
            if (header != null && header.nextGlyphHost != null && !_eaterGlyphShifted)
            {
                header.nextGlyphHost.anchoredPosition += step;
                _eaterGlyphShifted = true;
            }
        }

        // ラベル: 個数用に右を空けてあるので、全幅に広げて文字を入れる
        TMP_Text label = FindEaterTabLabel();
        if (label != null)
        {
            RectTransform lrt = label.rectTransform;
            lrt.offsetMin = new Vector2(10f, lrt.offsetMin.y);
            lrt.offsetMax = new Vector2(-10f, lrt.offsetMax.y);
        }
        RefreshEaterTabLabel();
        go.SetActive(IsInventoryOpen && !_guildShopTradeLayoutActive);
    }

    TMP_Text FindEaterTabLabel()
    {
        if (_eaterButton == null)
            return null;
        foreach (TMP_Text text in _eaterButton.GetComponentsInChildren<TMP_Text>(true))
            if (text.name != "Count")
                return text;
        return null;
    }

    void RefreshEaterTabLabel()
    {
        TMP_Text label = FindEaterTabLabel();
        if (label == null)
            return;
        label.text = GameStrings.T("スペルイーター", "Spell Eater", "Spell Eater");
        TmpFit.Width(label);
    }

    void HandleLanguageChangedForEaterTab(GameLanguage _) => RefreshEaterTabLabel();

    void WireCloseButton()
    {
        if (_closeButtonWired)
            return;

        ResolvePanelReferencesIfMissing();
        if (closeButton == null)
            return;

        _closeButtonWired = true;
        closeButton.onClick.RemoveListener(CloseInventory);
        closeButton.onClick.AddListener(CloseInventory);
        EnsureSelectionFeedback(closeButton);
        SyncCloseButtonInteractable();
    }

    void WireCloseAllButton()
    {
        if (_closeAllButtonWired)
            return;

        ResolvePanelReferencesIfMissing();
        if (closeAllButton == null)
            return;

        _closeAllButtonWired = true;
        closeAllButton.onClick.RemoveListener(CloseInventory);
        closeAllButton.onClick.AddListener(CloseInventory);
        EnsureSelectionFeedback(closeAllButton);
        RefreshCloseAllButtonLabel();
        SyncCloseButtonInteractable();
    }

    /// <summary>
    /// パッドで選んだときの「今ここ」枠を付ける。
    /// 枠はスロットにしか付けていなかったので、右上の閉じる（×）はパッドで選べるのに
    /// どこにも印が出ず、選べていないように見えていた。
    /// </summary>
    static void EnsureSelectionFeedback(Selectable selectable)
    {
        if (selectable != null && selectable.GetComponent<UiGamepadSelectionFeedback>() == null)
            selectable.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    /// <summary>
    /// パッドの焦点が消えていたら戻す。
    ///
    /// <para>
    /// 売却の確定で「売却する」が押せなくなったとき（Unity は押せなくなった選択を外す）や、
    /// 個数の小窓が閉じて選択が非表示のボタンに残ったときに、**何も選ばれていない状態**になり
    /// パッドでは二度と操作できなくなっていた。持ち物が開いている間はここで拾い直す。
    /// </para>
    /// </summary>
    void RecoverPadFocusIfLost()
    {
        // 個数の小窓・強化パネル・ESC メニューなど、上に乗っている物が焦点を持つ間は触らない。
        if (GuildShopSellQuantityPopup.IsOpen
            || (GuildUpgradeShopPanelUI.Instance != null && GuildUpgradeShopPanelUI.Instance.IsOpen)
            || UiPanelStack.TopOpenLayer > UiPanelStack.Layer.GuildOverlay)
        {
            _padFocusLostFrames = 0;
            return;
        }

        if (!UiPadFocus.TickFocusLost(ref _padFocusLostFrames))
            return;

        if (contextMenu != null && contextMenu.gameObject.activeInHierarchy)
        {
            Selectable menuFocus = UiPadFocus.ResolveFocus(contextMenu.gameObject);
            if (menuFocus != null)
            {
                UiInputMode.FocusOrClear(null, menuFocus);
                return;
            }
        }

        GuildShopBuyPanelUI buyPanel = GuildShopBuyPanelUI.Instance;
        if (buyPanel != null && buyPanel.IsOpen)
        {
            Selectable buyFocus = buyPanel.GetDefaultFocusSelectable();
            if (buyFocus != null && buyFocus.isActiveAndEnabled && buyFocus.IsInteractable())
            {
                UiInputMode.FocusOrClear(null, buyFocus);
                return;
            }
        }

        if (_showingSkillTab && skillPanel != null && skillPanel.activeInHierarchy)
        {
            Selectable skillFocus = UiPadFocus.ResolveFocus(skillPanel);
            if (skillFocus != null)
            {
                UiInputMode.FocusOrClear(null, skillFocus);
                return;
            }
        }

        FocusInventoryUi();
    }

    /// <summary>パッドの焦点を持ち物の先頭の枠へ置く（無ければ閉じるボタン）。売却の確定後などに使う。</summary>
    public void FocusInventoryForPad()
    {
        if (!IsInventoryOpen || !UiInputMode.IsSelectionMode)
            return;

        FocusInventoryUi();
    }

    /// <summary>
    /// プレハブに日本語で置いてある固定の文言を、いまの言語に直す。
    /// 説明欄は開いた直後（まだ何も選んでいない）の文言、装備欄の「近日追加」。
    /// </summary>
    void RefreshStaticLocalizedLabels()
    {
        if (itemInfoText != null)
            itemInfoText.text = GameStrings.Get("inventory.no_selection");

        Transform root = backPackPanel != null ? backPackPanel.transform : transform;
        Transform comingSoon = FindDeepChild(root, "ArmorComingSoon");
        if (comingSoon != null && comingSoon.TryGetComponent(out TMP_Text soonLabel))
            soonLabel.text = GameStrings.Get("inventory.armor_coming_soon");
    }

    static Transform FindDeepChild(Transform parent, string childName)
    {
        if (parent == null)
            return null;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == childName)
                return child;
            Transform found = FindDeepChild(child, childName);
            if (found != null)
                return found;
        }
        return null;
    }

    void RefreshCloseAllButtonLabel()
    {
        if (closeAllButton == null)
            return;

        TMP_Text label = closeAllButton.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            label.text = GameStrings.Get("backpack.close_all");
    }

    public void ShowItemBoxTab()
    {
        if (_guildShopTradeLayoutActive)
            return;

        bool changed = _showingSkillTab || _showingEaterTab;
        _showingSkillTab = false;
        _showingEaterTab = false;
        ApplyInventoryPanelsOpenState(IsInventoryOpen);
        if (!IsInventoryOpen || !changed)
            return;

        FocusInventoryUi();
        TabChanged?.Invoke(false);
    }

    public void ShowSkillTab()
    {
        if (_guildShopTradeLayoutActive)
            return;

        bool changed = !_showingSkillTab || _showingEaterTab;   // スペルイーター → スキルも切り替わり
        _showingSkillTab = true;
        _showingEaterTab = false;
        ApplyInventoryPanelsOpenState(IsInventoryOpen);
        if (!IsInventoryOpen)
            return;

        SkillTabOpened?.Invoke();
        if (!changed)
            return;

        UiPadFocus.FocusPanel(skillPanel);
        TabChanged?.Invoke(true);
    }

    /// <summary>
    /// 「スペルイーター」タブ（枝の画面）。skillPanel を使い回し、中の魔法図鑑パネルが IsEaterTabShowing を見て枝を描く。
    /// TabChanged は true（skillPanel 側なので、フッターの操作説明はスキルと同じ）。SkillTabOpened は図鑑を開いた合図なので出さない。
    /// </summary>
    public void ShowEaterTab()
    {
        if (_guildShopTradeLayoutActive || !SpellEaterMinimalRules.Enabled)
            return;

        bool changed = !_showingSkillTab || !_showingEaterTab;
        _showingSkillTab = true;
        _showingEaterTab = true;
        ApplyInventoryPanelsOpenState(IsInventoryOpen);
        if (!IsInventoryOpen || !changed)
            return;

        UiPadFocus.FocusPanel(skillPanel);
        TabChanged?.Invoke(true);
    }

    /// <summary>
    /// LB / RB（キーボードは Q / E）でタブを切り替える。持ち物を開いている間は Player マップが切れているので生の入力を読む
    /// （PlayerItemHotbarHud も開いている間は LB / RB を見ない）。
    /// </summary>
    void TrySwitchTabFromShoulders()
    {
        if (_guildShopTradeLayoutActive || _preventClose)
            return;
        if (contextMenu != null && contextMenu.gameObject.activeInHierarchy)
            return;

#if ENABLE_INPUT_SYSTEM
        bool prev = false;
        bool next = false;
        Gamepad gamepad = Gamepad.current;
        if (gamepad != null)
        {
            prev |= gamepad.leftShoulder.wasPressedThisFrame;
            next |= gamepad.rightShoulder.wasPressedThisFrame;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            prev |= keyboard.qKey.wasPressedThisFrame;
            next |= keyboard.eKey.wasPressedThisFrame;
        }

        // 持ち物 → スキル → スペルイーター（端で止まる・戻らない）
        bool eaterAvailable = SpellEaterMinimalRules.Enabled;
        if (prev)
        {
            if (_showingEaterTab)
                ShowSkillTab();
            else if (_showingSkillTab)
                ShowItemBoxTab();
        }
        else if (next)
        {
            if (!_showingSkillTab)
                ShowSkillTab();
            else if (!_showingEaterTab && eaterAvailable)
                ShowEaterTab();
        }
#endif
    }

    public RectTransform GetItemBoxTabButtonRect() =>
        itemBoxButton != null ? itemBoxButton.transform as RectTransform : null;

    public RectTransform GetSkillTabButtonRect() =>
        skillButton != null ? skillButton.transform as RectTransform : null;

    public GameObject EquipmentPanel => equipmentPanel;

    public bool IsGuildShopTradeLayoutActive => _guildShopTradeLayoutActive;

    /// <summary>ギルドショップ中はスロット移動・装備変更を禁止する。</summary>
    public static bool AllowsInventoryItemManipulation =>
        instance == null || !instance.IsGuildShopTradeLayoutActive;

    public void CancelActiveItemDrag()
    {
        EndDragVisual();
        DragRuntimeState.Clear();
    }

    /// <summary>ギルド売却/購買中は装備パネルを隠し、Skill タブも無効化する。</summary>
    public void SetGuildShopTradeLayoutActive(bool active)
    {
        if (_guildShopTradeLayoutActive == active)
            return;

        _guildShopTradeLayoutActive = active;
        CancelActiveItemDrag();
        InventoryMoveMode.Cancel();
        if (_guildShopTradeLayoutActive)
        {
            _showingSkillTab = false;
            _showingEaterTab = false;
        }

        if (IsInventoryOpen)
            ApplyInventoryPanelsOpenState(true);
    }

    public void SetGuildShopSellLayoutActive(bool active) => SetGuildShopTradeLayoutActive(active);

    /// <summary>ショップ UI と装備パネル切替フラグを通常インベントリに戻す。</summary>
    void EndGuildShopTradeSession()
    {
        if (!_guildShopTradeLayoutActive
            && GuildShopPanelController.ResolveInstance()?.IsAnyPanelOpen != true)
            return;

        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        if (shop != null)
            shop.CloseAllPanels();
        else if (_guildShopTradeLayoutActive)
            SetGuildShopTradeLayoutActive(false);
    }

    void ApplyInventoryPanelsOpenState(bool open)
    {
        SetInventoryWorldDimmerVisible(open);

        // 開閉のたびにクリック移動の選択状態は破棄する（閉じた後に残るとハマる）。
        InventoryMoveMode.Cancel();

        if (backPackPanel != null)
            backPackPanel.SetActive(open);
        if (!open && contextMenu != null)
            contextMenu.Close();

        if (_guildShopTradeLayoutActive)
        {
            _showingSkillTab = false;
            _showingEaterTab = false;
        }
        if (_showingEaterTab && !SpellEaterMinimalRules.Enabled)
            _showingEaterTab = false;

        SetTabButtonsVisible(open);

        bool showItemBox = open && !_showingSkillTab;
        bool showSkill = open && _showingSkillTab && !_guildShopTradeLayoutActive;

        if (inventoryPanel != null)
            inventoryPanel.SetActive(showItemBox);

        ApplyEquipmentPanelVisibility(showItemBox);

        if (skillPanel != null)
            skillPanel.SetActive(showSkill);

        RefreshTabButtonVisuals(open);
        SyncCloseButtonInteractable();
    }

    void SetInventoryWorldDimmerVisible(bool visible)
    {
        EnsureInventoryWorldDimmer();
        if (_inventoryWorldDimmer == null)
            return;

        _inventoryWorldDimmer.color = inventoryWorldDimColor;
        _inventoryWorldDimmer.gameObject.SetActive(visible);
        if (!visible || backPackPanel == null)
            return;

        // BackPack の直前に置き、パネルより手前の UI（HUD 等）は薄くしない。
        int backpackIndex = backPackPanel.transform.GetSiblingIndex();
        _inventoryWorldDimmer.transform.SetSiblingIndex(Mathf.Max(0, backpackIndex));
    }

    void EnsureInventoryWorldDimmer()
    {
        if (_inventoryWorldDimmer != null)
            return;

        if (_panelCanvas == null)
            _panelCanvas = ResolvePanelCanvas();
        if (_panelCanvas == null)
            return;

        Transform parent = _panelCanvas.transform;
        if (backPackPanel != null && backPackPanel.transform.parent != null)
            parent = backPackPanel.transform.parent;

        Transform existing = parent.Find("InventoryWorldDimmer");
        if (existing != null)
        {
            _inventoryWorldDimmer = existing.GetComponent<Image>();
            if (_inventoryWorldDimmer != null)
                return;
        }

        var go = new GameObject("InventoryWorldDimmer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        go.transform.SetAsFirstSibling();

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);

        _inventoryWorldDimmer = go.GetComponent<Image>();
        _inventoryWorldDimmer.color = inventoryWorldDimColor;
        _inventoryWorldDimmer.raycastTarget = true;
        go.SetActive(false);
    }

    void RefreshTabButtonVisuals(bool inventoryOpen)
    {
        if (!inventoryOpen || _guildShopTradeLayoutActive)
            return;

        ApplyTabButtonVisual(itemBoxButton, !_showingSkillTab && !_showingEaterTab);
        ApplyTabButtonVisual(skillButton, _showingSkillTab && !_showingEaterTab);
        ApplyTabButtonVisual(_eaterButton, _showingEaterTab);
    }

    /// <summary>
    /// 板のタブ（2026-10-05）。いま出している方は真鍮で塗りつぶし、もう片方は暗い板＋真鍮の縁。
    /// 「タブが無いように見えてスキルまでたどり着かない」を避けるため、見出しより目立たせる。
    /// 部品（Plate＝Button の Image / Border / Label / Count）は RogueAI/UI/Build Skill Panel で焼いてある。
    /// </summary>
    void ApplyTabButtonVisual(Button button, bool isActiveTab)
    {
        if (button == null)
            return;

        Image plate = button.GetComponent<Image>();
        if (plate != null)
        {
            button.targetGraphic = plate;
            plate.color = Color.white;
        }

        button.transition = Selectable.Transition.ColorTint;

        Color baseColor = isActiveTab ? activeTabPlateColor : inactiveTabPlateColor;
        Color hoverColor = isActiveTab ? activeTabPlateColor : hoverTabPlateColor;
        ColorBlock colors = button.colors;
        colors.fadeDuration = 0.08f;
        colors.colorMultiplier = 1f;
        colors.normalColor = baseColor;
        colors.highlightedColor = hoverColor;
        colors.pressedColor = BrightenTabColor(hoverColor, 0.85f);
        colors.selectedColor = hoverColor;
        colors.disabledColor = new Color(baseColor.r, baseColor.g, baseColor.b, baseColor.a * 0.5f);
        button.colors = colors;

        foreach (TMP_Text text in button.GetComponentsInChildren<TMP_Text>(true))
        {
            bool count = text.name == "Count";
            text.color = isActiveTab
                ? UiTheme.TextOnBrass
                : count ? UiTheme.Brass : UiTheme.TextBody;
        }

        Transform border = button.transform.Find("Border");
        if (border != null && border.TryGetComponent(out Image borderImage))
            borderImage.color = isActiveTab ? UiTheme.BrassLight : UiTheme.Brass;
    }

    static Color BrightenTabColor(Color baseColor, float factor)
    {
        return new Color(
            Mathf.Clamp01(baseColor.r * factor),
            Mathf.Clamp01(baseColor.g * factor),
            Mathf.Clamp01(baseColor.b * factor),
            baseColor.a);
    }

    void SetTabButtonsVisible(bool visible)
    {
        // 持ち物 / スキルのタブ（2026-10-05 復活）。ギルドの売買中は出さない。
        bool show = visible && !_guildShopTradeLayoutActive;
        if (itemBoxButton != null)
            itemBoxButton.gameObject.SetActive(show);
        if (skillButton != null)
            skillButton.gameObject.SetActive(show);
        if (_eaterButton == null && show)
            EnsureEaterButton();   // 開くたびに、まだ無ければ作る（壊れていたら作り直す）
        if (_eaterButton != null)
        {
            _eaterButton.gameObject.SetActive(show && SpellEaterMinimalRules.Enabled);
            if (show)
                RefreshEaterTabLabel();
        }
    }

    /// <summary>プレハブ上の Button に、スロット情報表示とパッド選択ナビを接続する。</summary>
    void WireInventorySlotClicks()
    {
        if (_inventorySlotClicksWired || inventoryPanel == null)
            return;

        _inventorySlotClicksWired = true;
        foreach (var t in inventoryPanel.GetComponentsInChildren<Transform>(true))
        {
            if (t == null)
                continue;

            var match = SlotNameRegex.Match(t.name);
            if (!match.Success)
                continue;

            int slotIndex = ResolveSlotIndex(t, match);
            if (slotIndex < 0)
                continue;

            InventorySlotClickInfo clickInfo = t.GetComponent<InventorySlotClickInfo>();
            if (clickInfo == null)
                clickInfo = t.gameObject.AddComponent<InventorySlotClickInfo>();
            clickInfo.Setup(this, slotIndex);

            Button button = t.GetComponent<Button>();
            if (button == null)
                continue;

            if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
                button.gameObject.AddComponent<UiGamepadSelectionFeedback>();

            int capturedIndex = slotIndex;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                if (ItemBox.instance != null && !ItemBox.instance.IsUiSlotUnlocked(capturedIndex))
                    return;

                ShowInventorySlotInfo(capturedIndex);
            });
        }
    }

    public void ShowInventorySlotContextMenu(int slotIndex, Vector2 screenPosition)
    {
        if (slotIndex < 0 || ItemBox.instance == null)
            return;

        if (IsGuildShopTradeLayoutActive)
            return;

        if (contextMenu == null)
            ResolvePanelReferencesIfMissing();
        if (contextMenu == null)
            return;

        // メニュー操作とクリック移動の選択状態が食い違わないよう、開く前に解除する。
        InventoryMoveMode.Cancel();

        contextMenu.Open(slotIndex, screenPosition);
    }

    public RectTransform GetInventorySlotRectTransform(int slotIndex)
    {
        if (slotIndex < 0 || inventoryPanel == null)
            return null;

        foreach (Transform t in inventoryPanel.GetComponentsInChildren<Transform>(true))
        {
            if (t == null)
                continue;

            Match match = SlotNameRegex.Match(t.name);
            if (!match.Success)
                continue;

            if (ResolveSlotIndex(t, match) != slotIndex)
                continue;

            return t as RectTransform;
        }

        return null;
    }

    static int ResolveSlotIndex(Transform slot, Match match)
    {
        var slotUi = slot.GetComponent<ItemSlotUI>();
        if (slotUi != null)
            return slotUi.ResolvedSlotIndex;

        return int.TryParse(match.Groups[1].Value, out int index) ? index : -1;
    }

    void OnInventorySlotClicked(int slotIndex)
    {
        if (ItemBox.instance == null)
            return;

        float now = Time.unscaledTime;
        if (AllowsInventoryItemManipulation
            && slotIndex == _lastSlotClickIndex
            && now - _lastSlotClickUnscaledTime <= DoubleClickWindowSeconds)
        {
            if (TryEquipWeaponFromSlot(slotIndex)
                || TryEquipLeftHandFromSlot(slotIndex)
                || TryUseSkillBookFromSlot(slotIndex))
                return;
        }

        _lastSlotClickIndex = slotIndex;
        _lastSlotClickUnscaledTime = now;
        ShowInventorySlotInfo(slotIndex);
    }

    bool TryEquipWeaponFromSlot(int slotIndex)
    {
        string id = ItemBox.instance.GetUiSlotItemId(slotIndex);
        if (string.IsNullOrEmpty(id))
            return false;

        ItemData data = ItemBox.instance.GetItemData(id);
        if (data == null || !data.IsWeapon)
            return false;

        if (!ItemBox.instance.EquipWeaponFromInventory(slotIndex))
            return false;

        RefreshAllSlotsUI();
        return true;
    }

    bool TryEquipLeftHandFromSlot(int slotIndex)
    {
        string id = ItemBox.instance.GetUiSlotItemId(slotIndex);
        if (string.IsNullOrEmpty(id))
            return false;

        ItemData data = ItemBox.instance.GetItemData(id);
        if (!ItemBox.CanEquipToLeftHand(data))
            return false;

        if (!ItemBox.instance.EquipLeftHandFromInventory(slotIndex))
            return false;

        RefreshAllSlotsUI();
        return true;
    }

    bool TryUseSkillBookFromSlot(int slotIndex)
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return false;

        PlayerSkillRegistry registry = player.GetComponent<PlayerSkillRegistry>();
        if (registry == null)
            return false;

        return registry.TryLearnFromInventorySlot(slotIndex);
    }

    void ApplyEquipmentPanelVisibility(bool show)
    {
        bool showEquipment = show && !_guildShopTradeLayoutActive;
        if (equipmentPanel != null)
        {
            equipmentPanel.SetActive(showEquipment);
            return;
        }

        if (inventoryPanel == null)
            return;

        var markers = inventoryPanel.GetComponentsInChildren<ForceEnableOnInventoryOpen>(true);
        if (markers == null || markers.Length == 0)
            return;
        foreach (var m in markers)
            if (m != null)
                m.gameObject.SetActive(show);
    }

    void RefreshPlayerStatsUi()
    {
        if (playerStatsUi == null)
            return;
        playerStatsUi.BindPlayer();
        playerStatsUi.Refresh();
    }

    void ApplyInventoryDragThreshold(bool open)
    {
        var es = EventSystem.current;
        if (es == null)
            return;

        es.pixelDragThreshold = open ? 5 : 10;
    }

    void ApplyCursorVisibility(bool show)
    {
        if (show)
        {
            UiCursorPolicy.ApplyMenuCursor();
            _cursorUnlockedByThisUI = true;
        }
        else if (_cursorUnlockedByThisUI)
        {
            _cursorUnlockedByThisUI = false;
            UiCursorPolicy.ApplyGameplayCursorIfAllowed();
        }
    }

    void FocusInventoryUi()
    {
        Selectable firstSlot = FindFirstInventorySlotSelectable();
        if (firstSlot != null)
        {
            UiInputMode.FocusOrClear(null, firstSlot);
            SnapMenuCursorTo(firstSlot);
            return;
        }

        if (closeButton != null)
        {
            UiEventSystemUtility.FocusSelectable(closeButton);
            SnapMenuCursorTo(closeButton);
        }
        else if (backPackPanel != null)
        {
            UiEventSystemUtility.FocusFirstSelectable(backPackPanel);
            SnapMenuCursorToFirstSelectable(backPackPanel);
        }
    }

    Selectable FindFirstInventorySlotSelectable()
    {
        if (inventoryPanel == null)
            return null;

        Selectable best = null;
        int bestIndex = int.MaxValue;
        foreach (var t in inventoryPanel.GetComponentsInChildren<Transform>(true))
        {
            if (t == null || !t.gameObject.activeInHierarchy)
                continue;

            var match = SlotNameRegex.Match(t.name);
            if (!match.Success)
                continue;

            int slotIndex = ResolveSlotIndex(t, match);
            if (slotIndex < 0)
                continue;

            if (ItemBox.instance != null && !ItemBox.instance.IsUiSlotUnlocked(slotIndex))
                continue;

            Button button = t.GetComponent<Button>();
            if (button == null || !button.IsInteractable())
                continue;

            if (slotIndex < bestIndex)
            {
                bestIndex = slotIndex;
                best = button;
            }
        }

        return best;
    }

    static void SnapMenuCursorTo(Selectable selectable)
    {
        CustomUiCursor cursor = CustomUiCursor.EnsureInstance();
        if (cursor == null || selectable == null)
            return;

        cursor.SnapToRectTransform(selectable.transform as RectTransform);
    }

    static void SnapMenuCursorToFirstSelectable(GameObject root)
    {
        if (root == null)
            return;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
                continue;

            SnapMenuCursorTo(selectable);
            return;
        }
    }

    void RefreshEquipmentSlotIcons()
    {
        if (ItemBox.instance == null || equipmentPanel == null)
            return;

        foreach (var weaponSlot in equipmentPanel.GetComponentsInChildren<EquipmentSlotWeapon>(true))
            weaponSlot.RefreshVisual();
        foreach (var reserveSlot in equipmentPanel.GetComponentsInChildren<EquipmentSlotWeaponReserve>(true))
            reserveSlot.RefreshVisual();
        foreach (var bodySlot in equipmentPanel.GetComponentsInChildren<EquipmentSlotBody>(true))
            bodySlot.RefreshVisual();
        foreach (var leftHandSlot in equipmentPanel.GetComponentsInChildren<EquipmentSlotLeftHand>(true))
            leftHandSlot.RefreshVisual();
    }

    void CacheInventoryEmptySlotSpriteFromPrefab()
    {
        if (_inventoryEmptySlotSprite != null || inventoryPanel == null)
            return;

        foreach (var t in inventoryPanel.GetComponentsInChildren<Transform>(true))
        {
            if (t == null || !SlotNameRegex.IsMatch(t.name))
                continue;

            var img = t.GetComponent<Image>();
            if (img != null && img.sprite != null)
            {
                _inventoryEmptySlotSprite = img.sprite;
                return;
            }
        }
    }

    void RefreshInventorySlotIcons()
    {
        if (ItemBox.instance == null || inventoryPanel == null)
            return;

        CacheInventoryEmptySlotSpriteFromPrefab();

        foreach (var t in inventoryPanel.GetComponentsInChildren<Transform>(true))
        {
            if (t == null)
                continue;

            var match = SlotNameRegex.Match(t.name);
            if (!match.Success)
                continue;

            int slotIndex = ResolveSlotIndex(t, match);
            if (slotIndex < 0)
                continue;

            bool isHotbar = ItemBoxUiSlots.IsHotbarUiSlot(slotIndex);
            int unlockedHotbar = ItemBox.instance.GetUnlockedHotbarSlotCount();
            int unlockedBackpack = ItemBox.instance.GetUnlockedInventorySlotCount();
            bool shouldShow = isHotbar
                ? ItemBoxUiSlots.ToHotbarIndex(slotIndex) < unlockedHotbar
                : ItemBoxUiSlots.ToBackpackIndex(slotIndex) < unlockedBackpack;
            t.gameObject.SetActive(shouldShow);
            if (!shouldShow)
                continue;

            var id = ItemBox.instance.GetUiSlotItemId(slotIndex);
            var iconImage = GetSlotIconImage(t);
            var frameImage = t.GetComponent<Image>();
            bool unlocked = ItemBox.instance.IsUiSlotUnlocked(slotIndex);
            bool expanded = ItemBox.instance.IsExpandedUiSlot(slotIndex);
            ApplyInventorySlotFrameColor(frameImage, unlocked, expanded, isHotbar);

            Button slotButton = t.GetComponent<Button>();
            if (slotButton != null)
                slotButton.interactable = unlocked;

            if (!unlocked)
            {
                if (iconImage != null)
                {
                    iconImage.enabled = false;
                    iconImage.sprite = null;
                    iconImage.gameObject.SetActive(false);
                }

                ApplyRaritySlotFill(t, slotIndex, null);
                SetSlotStackCount(t, 0);
                continue;
            }

            if (string.IsNullOrEmpty(id))
            {
                if (iconImage != null && iconImage != frameImage)
                {
                    iconImage.enabled = false;
                    iconImage.sprite = null;
                    ConfigureIconImage(iconImage);
                    iconImage.gameObject.SetActive(false);
                }

                if (frameImage != null && _inventoryEmptySlotSprite != null)
                {
                    frameImage.sprite = _inventoryEmptySlotSprite;
                    frameImage.preserveAspect = false;
                    ApplyInventorySlotFrameColor(frameImage, true, expanded, isHotbar);
                }

                ApplyRaritySlotFill(t, slotIndex, null);
                SetSlotStackCount(t, 0);
                continue;
            }

            // 中身のあるスロットは内側をレア度色で塗る。
            ApplyRaritySlotFill(t, slotIndex, id);

            var icon = ItemBox.instance.GetItemIconSprite(id);
            if (icon == null)
            {
                Debug.LogWarning($"[IconDiag] slot={slotIndex} id='{id}' icon=NULL (GetItemIconSprite が null) iconImageFound={(iconImage != null)}");
                if (iconImage != null)
                {
                    iconImage.enabled = false;
                    iconImage.sprite = null;
                    ConfigureIconImage(iconImage);
                }
                SetSlotStackCount(t, 0);
                continue;
            }

            if (iconImage != null)
            {
                ConfigureIconImage(iconImage);
                iconImage.enabled = true;
                iconImage.sprite = icon;
                iconImage.gameObject.SetActive(true);
                Debug.Log($"[IconDiag] slot={slotIndex} id='{id}' sprite='{icon.name}' tex='{(icon.texture != null ? icon.texture.name : "NULL")}' iconGO='{iconImage.gameObject.name}' activeInHierarchy={iconImage.gameObject.activeInHierarchy}");
            }
            else
            {
                Debug.LogWarning($"[IconDiag] slot={slotIndex} id='{id}' sprite='{icon.name}' だが Icon 子 Image が見つかりません（slot='{t.name}'）");
            }

            SetSlotStackCount(t, ItemBox.instance.GetUiSlotStackCount(slotIndex));
        }

        FitSlotRowBackgrounds();
    }

    /// <summary>
    /// 段の背景板を、実際に出ている枠の数に合わせて詰める。
    ///
    /// <para>
    /// 背景板は 10 列 4 段ぶんの寸法で置いてある。ところが枠は解放数ぶんしか出ないので、
    /// 袋が小さいうちは<b>枠 3 つの右に、空の板が 7 つぶん伸びたまま</b>になる。
    /// 板は茶と黒の塗りなので、そこに何か入るように見えてしまう。
    /// </para>
    ///
    /// <para>
    /// 解放数は買い物で増える。寸法を直値で持つと増えたときに今度は足りなくなるので、
    /// GridLayoutGroup の升目と余白から毎回引き直す。
    /// </para>
    /// </summary>
    void FitSlotRowBackgrounds()
    {
        if (inventoryPanel == null)
            return;

        ItemSlotGrid grid = inventoryPanel.GetComponentInChildren<ItemSlotGrid>(true);
        if (grid == null)
            return;

        grid.ResolveSplitLayoutRefsIfMissing();

        // 親が幅を握っていると、段の幅をいくら詰めても親の幅まで引き伸ばされる。
        var vertical = grid.GetComponent<VerticalLayoutGroup>();
        if (vertical != null && (vertical.childControlWidth || vertical.childForceExpandWidth))
        {
            vertical.childControlWidth = false;
            vertical.childForceExpandWidth = false;
        }

        FitSlotRowBackground(grid.hotbarSlotRow);
        FitSlotRowBackground(grid.backpackSlotGrid);
    }

    static void FitSlotRowBackground(RectTransform row)
    {
        if (row == null)
            return;

        var layout = row.GetComponent<GridLayoutGroup>();
        if (layout == null)
            return;

        int visible = 0;
        for (int i = 0; i < row.childCount; i++)
        {
            if (row.GetChild(i).gameObject.activeSelf)
                visible++;
        }

        var background = row.GetComponent<Image>();

        // 1 枠も出ていない段は板ごと消す。GameObject は落とさない
        // （枠の探索は非アクティブ込みで回っているが、落とすと他の経路を巻き込みかねない）。
        if (visible <= 0)
        {
            if (background != null)
                background.enabled = false;
            row.sizeDelta = Vector2.zero;
            return;
        }

        if (background != null)
            background.enabled = true;

        int columns = layout.constraint == GridLayoutGroup.Constraint.FixedColumnCount
            ? Mathf.Max(1, layout.constraintCount)
            : Mathf.Max(1, visible);

        int usedColumns = Mathf.Min(visible, columns);
        int usedRows = Mathf.CeilToInt(visible / (float)columns);

        float width = layout.padding.left + layout.padding.right
            + usedColumns * layout.cellSize.x
            + Mathf.Max(0, usedColumns - 1) * layout.spacing.x;
        float height = layout.padding.top + layout.padding.bottom
            + usedRows * layout.cellSize.y
            + Mathf.Max(0, usedRows - 1) * layout.spacing.y;

        row.sizeDelta = new Vector2(width, height);
    }

    /// <summary>スロット右下に「×N」を表示（N&lt;=1 なら非表示）。ラベルは無ければ生成する。</summary>
    static void SetSlotStackCount(Transform slot, int count)
    {
        if (slot == null)
            return;

        Transform existing = slot.Find("StackCount");

        if (count <= 1)
        {
            if (existing != null)
                existing.gameObject.SetActive(false);
            return;
        }

        TMPro.TextMeshProUGUI label;
        if (existing == null)
        {
            var go = new GameObject("StackCount", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(slot, false);
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-3f, 2f);
            rt.sizeDelta = new Vector2(46f, 22f);
            rt.localScale = Vector3.one;

            label = go.AddComponent<TMPro.TextMeshProUGUI>();
            if (label.font == null && TMPro.TMP_Settings.defaultFontAsset != null)
                label.font = TMPro.TMP_Settings.defaultFontAsset;
            label.alignment = TMPro.TextAlignmentOptions.BottomRight;
            label.enableWordWrapping = false;
            label.fontSize = 18f;
            label.fontStyle = TMPro.FontStyles.Bold;
            label.color = Color.white;
            label.raycastTarget = false;

            // 黒フチで読みやすく（インスタンスマテリアルに対して設定）
            Material mat = label.fontMaterial;
            if (mat != null)
            {
                mat.EnableKeyword("OUTLINE_ON");
                mat.SetColor(TMPro.ShaderUtilities.ID_OutlineColor, Color.black);
                mat.SetFloat(TMPro.ShaderUtilities.ID_OutlineWidth, 0.25f);
            }
        }
        else
        {
            label = existing.GetComponent<TMPro.TextMeshProUGUI>();
            existing.gameObject.SetActive(true);
        }

        if (label != null)
        {
            label.transform.SetAsLastSibling(); // アイコンの上に出す
            label.text = "×" + count;
        }
    }

    /// <summary>
    /// スロットの内側をレア度色で塗る。
    /// スロット本体の Image は枠スプライトなので色が乗らない。
    /// アイコンの背面に専用の塗りつぶし子（RarityFill）を作って、そこへ色を入れる。
    /// </summary>
    void ApplyRaritySlotFill(Transform slot, int slotIndex, string itemId)
    {
        Image fill = ResolveRarityFillImage(slot);
        if (fill == null)
            return;

        if (string.IsNullOrEmpty(itemId) || ItemBox.instance == null)
        {
            fill.enabled = false;
            return;
        }

        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null)
        {
            fill.enabled = false;
            return;
        }

        ItemRarity rarity = WeaponRarityRules.SupportsRarity(data)
            ? ItemBox.instance.GetUiWeaponRarity(slotIndex)
            : MagicStoneRules.UsesRarityTiers(data)
                ? MagicStoneRules.RarityFromLevel(ItemBox.instance.GetUiMagicStoneLevel(slotIndex))
                : data.rarity;

        // 四角い色の塗り → 八角形の内側をなぞる色の輪（2026-10-26）
        InventorySlotSkin.ApplyRarityFill(fill, rarity);
        fill.enabled = true;
    }

    /// <summary>アイコンの背面に敷く塗りつぶし。無ければ作る。</summary>
    static Image ResolveRarityFillImage(Transform slot)
    {
        if (slot == null)
            return null;

        Transform found = slot.Find("RarityFill");
        if (found == null)
        {
            var go = new GameObject("RarityFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            found = go.transform;
            found.SetParent(slot, false);

            var rt = (RectTransform)found;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;

            var img = go.GetComponent<Image>();
            img.raycastTarget = false;   // クリックやドラッグを邪魔しない

            // Icon より後ろに置く。先頭に入れれば必ずアイコンの背面になる。
            found.SetAsFirstSibling();
        }

        return found.GetComponent<Image>();
    }

    void ApplyInventorySlotFrameColor(Image frameImage, bool unlocked, bool expanded, bool isHotbar)
    {
        if (frameImage == null)
            return;

        // 枠は真鍮の八角形に統一（2026-10-26）。画面下のアイテム欄と同じ絵。
        InventorySlotSkin.ApplyFrame(frameImage, unlocked);
        if (frameImage.sprite == UiTheme.SlotEmpty)
            return;

        if (!unlocked)
        {
            frameImage.color = isHotbar ? hotbarLockedSlotFrameColor : lockedSlotFrameColor;
            return;
        }

        if (isHotbar)
            frameImage.color = expanded ? hotbarExpandedSlotFrameColor : hotbarSlotFrameColor;
        else
            frameImage.color = expanded ? expandedSlotFrameColor : baseSlotFrameColor;
    }

    static Image GetSlotIconImage(Transform slot)
    {
        if (slot == null)
            return null;

        var iconChild = slot.Find("Icon");
        if (iconChild != null)
        {
            var childImage = iconChild.GetComponent<Image>();
            if (childImage != null)
                return childImage;
        }

        return null;
    }

    static void ConfigureIconImage(Image image)
    {
        if (image == null)
            return;

        image.material = null;
        image.type = Image.Type.Simple;
        image.color = Color.white;
        image.raycastTarget = false;
        image.preserveAspect = true;
    }

    public void RefreshAllSlotsUI()
    {
        // 自動整列は廃止（拾得時のスタックは ItemBox.TryAddStackableToInventory が処理する）。
        // ここで並べ替えると手動配置が毎回崩れてストレスになるため呼ばない。
        RefreshEquipmentSlotIcons();
        RefreshInventorySlotIcons();
        GuildShopSellPanelUI.Instance?.ReapplySlotHighlights();
    }

    public void BeginDragVisual(string itemId, Vector2 screenPosition)
    {
        if (string.IsNullOrEmpty(itemId) || ItemBox.instance == null)
            return;
        if (_panelCanvas == null && inventoryPanel != null)
            _panelCanvas = inventoryPanel.GetComponentInParent<Canvas>(true);
        if (_panelCanvas == null)
            return;

        if (_dragIconRect == null)
        {
            var go = new GameObject("DragIcon");
            go.transform.SetParent(_panelCanvas.transform, false);
            _dragIconRect = go.AddComponent<RectTransform>();
            _dragIconRect.sizeDelta = new Vector2(88f, 88f);
            _dragIconImage = go.AddComponent<Image>();
            _dragIconImage.raycastTarget = false;
            _dragIconImage.preserveAspect = true;
        }

        var sp = ItemBox.instance.GetItemIconSprite(itemId);
        if (sp == null)
            return;
        _dragIconImage.sprite = sp;
        _dragIconImage.enabled = true;
        _dragIconImage.color = new Color(1f, 1f, 1f, 0.9f);
        _dragIconRect.gameObject.SetActive(true);
        _dragIconRect.SetAsLastSibling();   // 持ち物の枠より手前に
        UpdateDragVisual(screenPosition);
    }

    public void UpdateDragVisual(Vector2 screenPosition)
    {
        if (_dragIconRect == null || _panelCanvas == null)
            return;
        var canvasRect = _panelCanvas.transform as RectTransform;
        if (canvasRect == null)
            return;
        Camera cam = _panelCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _panelCanvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPosition, cam, out var local))
            _dragIconRect.anchoredPosition = local;
    }

    public void EndDragVisual()
    {
        if (_dragIconRect != null)
            _dragIconRect.gameObject.SetActive(false);
    }

    public void ShowInventorySlotInfo(int slotIndex)
    {
        if (itemInfoText == null)
            ResolvePanelReferencesIfMissing();
        if (itemInfoText == null || ItemBox.instance == null)
            return;

        var id = ItemBox.instance.GetUiSlotItemId(slotIndex);
        if (string.IsNullOrEmpty(id))
        {
            itemInfoText.text = GameStrings.Get("inventory.slot_empty");
            return;
        }

        var data = ItemBox.instance.GetItemData(id);
        if (data == null)
        {
            itemInfoText.text = $"ID: {id}";
            return;
        }

        itemInfoText.text = ItemEconomyRules.BuildInventoryInfoText(
            data,
            ItemBox.instance.GetUiMagicStoneLevel(slotIndex),
            ItemBox.instance.GetUiWeaponRarity(slotIndex),
            ItemBox.instance.GetUiWeaponRoll(slotIndex),
            ItemBox.instance.GetUiWeaponAffixes(slotIndex));
    }

    /// <summary>
    /// 装備枠（0=武器, 1〜4=体, 5=左手）の説明を情報欄へ出す。
    /// バックパックのスロットと同じ文面を使う。
    /// </summary>
    public void ShowEquipmentSlotInfo(int equipIndex)
    {
        if (itemInfoText == null)
            ResolvePanelReferencesIfMissing();
        if (itemInfoText == null || ItemBox.instance == null)
            return;

        string id = ItemBox.instance.GetEquippedItemIdForEquipIndex(equipIndex);
        if (string.IsNullOrEmpty(id))
        {
            itemInfoText.text = GameStrings.Get("inventory.slot_empty");
            return;
        }

        ItemData data = ItemBox.instance.GetItemData(id);
        if (data == null)
        {
            itemInfoText.text = $"ID: {id}";
            return;
        }

        itemInfoText.text = ItemEconomyRules.BuildInventoryInfoText(
            data,
            0,
            ItemBox.instance.GetEquippedRarityForEquipIndex(equipIndex),
            ItemBox.instance.GetEquippedRollForEquipIndex(equipIndex),
            ItemBox.instance.GetEquippedAffixesForEquipIndex(equipIndex));
    }

    /// <summary>装備枠のコンテキストメニュー（外す／捨てる）を開く。</summary>
    public void ShowEquipmentSlotContextMenu(int equipIndex, Vector2 screenPosition)
    {
        if (ItemBox.instance == null)
            return;

        if (IsGuildShopTradeLayoutActive)
            return;

        if (contextMenu == null)
            ResolvePanelReferencesIfMissing();
        if (contextMenu == null)
            return;

        InventoryMoveMode.Cancel();
        contextMenu.OpenForEquipment(equipIndex, screenPosition);
    }

    void TryOpenContextMenuFromGamepadY()
    {
        if (!InputDevicePreference.UsesGamepadInput() || !UiInputMode.IsSelectionMode)
            return;

#if ENABLE_INPUT_SYSTEM
        Gamepad gamepad = Gamepad.current;
        if (gamepad == null || !gamepad.buttonNorth.wasPressedThisFrame)
            return;
#else
        return;
#endif

        if (IsGuildShopTradeLayoutActive)
            return;

        EventSystem es = EventSystem.current;
        if (es == null || es.currentSelectedGameObject == null)
            return;

        // 装備枠が選択中ならそちらのメニューを開く。
        EquipmentSlotInfoHover equipHover = es.currentSelectedGameObject.GetComponent<EquipmentSlotInfoHover>();
        if (equipHover != null && equipHover.equipIndex >= 0)
        {
            ShowEquipmentSlotContextMenu(equipHover.equipIndex, ResolveSelectedObjectScreenPosition(es));
            return;
        }

        InventorySlotClickInfo clickInfo = es.currentSelectedGameObject.GetComponent<InventorySlotClickInfo>();
        if (clickInfo == null || clickInfo.slotIndex < 0)
            return;

        // 2026-10-08 マイクラ風: Y はマウスの右クリックと同じ（半分掴む／1 つ置く）。
        // 当たらなかったときだけメニュー。メニューは X でも開ける
        if (clickInfo.TryRightClickHold())
            return;

        RectTransform slotRect = GetInventorySlotRectTransform(clickInfo.slotIndex);
        Vector2 screenPos = slotRect != null
            ? RectTransformUtility.WorldToScreenPoint(null, slotRect.TransformPoint(slotRect.rect.center))
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        ShowInventorySlotContextMenu(clickInfo.slotIndex, screenPos);
    }

    /// <summary>
    /// 「使う・捨てる」のメニューを、ホイール押し（マウス）／X（パッド）で開く（2026-10-08）。
    /// 右クリックと Y は重なる品の半分掴み・1 つ置きに使うようになったため、メニューはこちらでも開けるようにした。
    /// </summary>
    void TryOpenContextMenuFromMiddleOrPadX()
    {
        if (IsGuildShopTradeLayoutActive)
            return;

        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.middleButton.wasPressedThisFrame)
        {
            Vector2 pos = mouse.position.ReadValue();
            CustomUiCursor cursor = CustomUiCursor.Instance;
            if (cursor != null)
                pos = cursor.ScreenPosition;
            InventorySlotClickInfo hit = RaycastSlotAt(pos);
            if (hit != null && hit.slotIndex >= 0)
            {
                InventoryMoveMode.Cancel();
                ShowInventorySlotContextMenu(hit.slotIndex, pos);
            }
            return;
        }

        if (!InputDevicePreference.UsesGamepadInput() || !UiInputMode.IsSelectionMode)
            return;
        Gamepad gamepad = Gamepad.current;
        if (gamepad == null || !gamepad.buttonWest.wasPressedThisFrame)
            return;

        EventSystem es = EventSystem.current;
        InventorySlotClickInfo info = es != null && es.currentSelectedGameObject != null
            ? es.currentSelectedGameObject.GetComponent<InventorySlotClickInfo>()
            : null;
        if (info == null || info.slotIndex < 0)
            return;

        RectTransform slotRect = GetInventorySlotRectTransform(info.slotIndex);
        Vector2 screenPos = slotRect != null
            ? RectTransformUtility.WorldToScreenPoint(null, slotRect.TransformPoint(slotRect.rect.center))
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        InventoryMoveMode.Cancel();
        ShowInventorySlotContextMenu(info.slotIndex, screenPos);
    }

    static readonly System.Collections.Generic.List<RaycastResult> s_slotRaycast = new System.Collections.Generic.List<RaycastResult>();

    static InventorySlotClickInfo RaycastSlotAt(Vector2 screenPos)
    {
        EventSystem es = EventSystem.current;
        if (es == null)
            return null;
        var ped = new PointerEventData(es) { position = screenPos };
        s_slotRaycast.Clear();
        es.RaycastAll(ped, s_slotRaycast);
        for (int i = 0; i < s_slotRaycast.Count; i++)
        {
            GameObject go = s_slotRaycast[i].gameObject;
            InventorySlotClickInfo info = go != null ? go.GetComponentInParent<InventorySlotClickInfo>() : null;
            if (info != null)
                return info;
        }
        return null;
    }

    // ── 手に持っている物（マイクラ風、2026-10-08） ─────────────────
    // 掴んだ物はカーソル（パッドは選んでいる枠）に付いて見える。数が 2 以上なら右下に数字。

    RectTransform _heldRect;
    Image _heldImage;
    TMP_Text _heldCount;

    void UpdateHeldItemCursor()
    {
        string id = null;
        int count = 0;
        ItemBox box = ItemBox.instance;
        if (box != null && InventoryMoveMode.IsActive)
        {
            switch (InventoryMoveMode.Kind)
            {
                case InventoryMoveMode.SourceKind.Inventory:
                    id = box.GetUiSlotItemId(InventoryMoveMode.SourceSlot);
                    count = InventoryMoveMode.HeldCount > 0
                        ? InventoryMoveMode.HeldCount
                        : box.GetUiSlotStackCount(InventoryMoveMode.SourceSlot);
                    break;
                case InventoryMoveMode.SourceKind.Weapon:
                    id = box.GetEquippedWeaponItemId();
                    break;
                case InventoryMoveMode.SourceKind.ReserveWeapon:
                    id = box.GetEquippedReserveWeaponItemId();
                    break;
                case InventoryMoveMode.SourceKind.LeftHand:
                    id = box.GetEquippedLeftHandItemId();
                    break;
                case InventoryMoveMode.SourceKind.Body:
                    id = box.GetEquippedBodyItemId(InventoryMoveMode.SourceBodySlot);
                    break;
            }
        }

        Sprite sprite = !string.IsNullOrEmpty(id) && box != null ? box.GetItemIconSprite(id) : null;
        if (sprite == null)
        {
            if (_heldRect != null && _heldRect.gameObject.activeSelf)
                _heldRect.gameObject.SetActive(false);
            return;
        }

        if (_panelCanvas == null && inventoryPanel != null)
            _panelCanvas = inventoryPanel.GetComponentInParent<Canvas>(true);
        if (_panelCanvas == null)
            return;

        if (_heldRect == null)
        {
            var go = new GameObject("HeldItemCursor", typeof(RectTransform));
            go.transform.SetParent(_panelCanvas.transform, false);
            _heldRect = (RectTransform)go.transform;
            _heldRect.sizeDelta = new Vector2(84f, 84f);
            _heldImage = go.AddComponent<Image>();
            _heldImage.raycastTarget = false;
            _heldImage.preserveAspect = true;

            var countGo = new GameObject("Count", typeof(RectTransform));
            countGo.transform.SetParent(_heldRect, false);
            var crt = (RectTransform)countGo.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(1f, 0f);
            crt.anchoredPosition = new Vector2(6f, -4f);
            crt.sizeDelta = new Vector2(80f, 36f);
            var text = countGo.AddComponent<TextMeshProUGUI>();
            text.font = UiTheme.FontNumeric;
            text.fontSize = 30f;
            text.alignment = TextAlignmentOptions.BottomRight;
            text.color = UiTheme.TextStrong;
            text.raycastTarget = false;
            _heldCount = text;
        }

        _heldImage.sprite = sprite;
        _heldCount.text = count >= 2 ? count.ToString() : string.Empty;
        if (!_heldRect.gameObject.activeSelf)
            _heldRect.gameObject.SetActive(true);
        _heldRect.SetAsLastSibling();

        Vector2 screen;
        EventSystem es = EventSystem.current;
        bool pad = InputDevicePreference.UsesGamepadInput() && UiInputMode.IsSelectionMode;
        if (pad && es != null && es.currentSelectedGameObject != null
            && es.currentSelectedGameObject.transform is RectTransform sel)
        {
            // パッド: 選んでいる枠の右上に浮かせる
            screen = RectTransformUtility.WorldToScreenPoint(null, sel.TransformPoint(new Vector3(sel.rect.xMax, sel.rect.yMax, 0f)));
            screen += new Vector2(-14f, -14f);
        }
        else
        {
            CustomUiCursor cursor = CustomUiCursor.Instance;
            screen = cursor != null ? cursor.ScreenPosition
                : Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
            screen += new Vector2(18f, -18f);   // カーソルの先を隠さない
        }

        var canvasRect = _panelCanvas.transform as RectTransform;
        Camera cam = _panelCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _panelCanvas.worldCamera;
        if (canvasRect != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, cam, out Vector2 local))
            _heldRect.anchoredPosition = local;
    }

    static Vector2 ResolveSelectedObjectScreenPosition(EventSystem es)
    {
        var rect = es != null && es.currentSelectedGameObject != null
            ? es.currentSelectedGameObject.transform as RectTransform
            : null;

        if (rect == null)
            return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        // スロット右上をメニュー左上の基準にする（バックパック側と揃える）。
        return RectTransformUtility.WorldToScreenPoint(null, corners[2]);
    }
}
