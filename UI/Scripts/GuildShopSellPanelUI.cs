using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// ショップ売却パネル。ItemBoxPanel 内の装備パネル位置に表示し、クリックで売却チェック →「売却」で確定。
///
/// <para>
/// <b>選ぶのは左クリック。</b> もとは右クリックだったが、このゲームでは右クリックを
/// 他の操作に使っていないので、ここだけ右で選ばせると覚え直しになる。
/// 持ち物の枠は普段から左クリックで触る場所なので、売る品を選ぶのも同じ手に寄せた。
/// 経路は <see cref="InventorySlotClickInfo.TryHandleGuildShopSellClick"/>。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class GuildShopSellPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    public static GuildShopSellPanelUI Instance { get; private set; }

    // 拠点のパレット（設計 Docs/Hub_ShopScene_Design.md §4-3）。
    // 真鍮＝触れる・取引の色／石の副次色＝説明。**紫は異空間専用なので UI では使わない。**
    const string BrassHex = "#D3A85C";
    const string SubHex = "#B9AE9C";

    /// <summary>売る印。以前は緑だったが、拠点の語彙に無い色なので真鍮に寄せた。</summary>
    static readonly Color CheckedOverlayColor = new Color(0.83f, 0.66f, 0.36f, 0.72f);

    const string SellCheckOverlayName = "GuildShopSellOverlay";
    const string SellQuantityBadgeName = "GuildShopSellQuantity";

    /// <summary>プレハブ側の固定ヒント。デバイスに合わせて文言を差し替える。</summary>
    const string SellHintName = "GuildShopSellHint";

    /// <summary>
    /// 個数の小窓を売却バーの上端から下げる量。
    /// タイトル・ヒント・要約（〜400）とボタン（最下段）の間の空きに収まる値。
    /// </summary>
    const float QuantityPopupTopOffset = 420f;

    [SerializeField] GameObject panelRoot;
    [SerializeField] TMP_Text summaryText;
    [SerializeField] Button sellButton;
    [SerializeField] Button cancelButton;

    /// <summary>売る枠 → その枠から売る個数。個数を持たないと「積んである物は丸ごと」しか選べない。</summary>
    readonly Dictionary<int, int> checkedSlots = new();

    readonly List<int> scratchSlots = new();

    TMP_Text _sellButtonLabel;
    TMP_Text _cancelButtonLabel;
    TMP_Text _hintText;

    /// <summary>売却バーから上を押したときに戻る枠（最後に選んでいた持ち物の枠）。</summary>
    Selectable _barUpTarget;

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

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

        // かつてここで ApplyEquipmentSlotChildLayout() を呼び、要約とボタンの矩形を
        // コードから上書きしていた。§7-1g でプレハブ側を作り直したあとも上書きが残っていたため、
        // **要約が見出しとヒントの上に伸びて重なっていた。**
        // 配置はプレハブが持つ。コードからは触らない。
    }

    void OnEnable()
    {
        ItemBoxUI.InventoryClosed += HandleInventoryClosed;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged += HandleInputDeviceChanged;
    }

    void OnDisable()
    {
        ItemBoxUI.InventoryClosed -= HandleInventoryClosed;
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged -= HandleInputDeviceChanged;
    }

    void HandleInputDeviceChanged(GameSettings.InteractionInputDevice _) => RefreshHintForDevice();

    /// <summary>
    /// ヒントは触っている手のものだけ出す。
    /// パッドで開いた人に「クリックで選ぶ」と書いてあると、押す物を探して詰まる。
    /// </summary>
    void RefreshHintForDevice()
    {
        if (_hintText == null && panelRoot != null)
        {
            Transform hint = FindDeep(panelRoot.transform, SellHintName);
            _hintText = hint != null ? hint.GetComponent<TMP_Text>() : null;
        }

        if (_hintText == null)
            return;

        if (!InputDevicePreference.UsesGamepadInput())
        {
            _hintText.text = GameStrings.Get("economy.sell_hint");
            return;
        }

        // ボタン名は割り当てから引く。直書きすると、キーコンフィグで変えた人に嘘をつく。
        _hintText.text = GameStrings.Format(
            "economy.sell_hint_pad",
            GamepadButtonNames.ForAction(ProjectInputActions.UiSubmit, "A"),
            GamepadButtonNames.ForControl("buttonWest"));
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root == null)
            return null;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child.name == name)
                return child;

            Transform found = FindDeep(child, name);
            if (found != null)
                return found;
        }

        return null;
    }

    void HandleLanguageChanged(GameLanguage _)
    {
        if (!IsOpen)
            return;

        RefreshHintForDevice();
        RefreshSummary();
    }

    void OnDestroy()
    {
        UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
        if (Instance == this)
            Instance = null;
    }

    void HandleInventoryClosed()
    {
        if (!IsOpen)
            return;

        ClosePanel(restoreInventoryLayout: true);
    }

    void ResolveReferences()
    {
        if (panelRoot == null)
        {
            Transform tr = transform;
            if (tr.name != "GuildShopSellBar")
                tr = transform.Find("GuildShopSellBar");
            panelRoot = tr != null ? tr.gameObject : gameObject;
        }

        if (summaryText == null && panelRoot != null)
            summaryText = panelRoot.GetComponentInChildren<TMP_Text>(true);

        if (sellButton == null && panelRoot != null)
            sellButton = FindButton(panelRoot.transform, "GuildShopSellConfirmButton", "SellButton", "売却");
        if (cancelButton == null && panelRoot != null)
            cancelButton = FindButton(panelRoot.transform, "GuildShopSellCancelButton", "CancelButton", "戻る");

        _sellButtonLabel = EnsureButtonLabel(sellButton, GameStrings.Get("economy.sell"));
        _cancelButtonLabel = EnsureButtonLabel(cancelButton, GameStrings.Get("interact.back"));

        WirePadNavigation();
    }

    /// <summary>下部の操作バーと売却バーの間に空ける量。</summary>
    const float FooterClearance = 16f;

    /// <summary>
    /// 売却バーの下端を、持ち物の下部バー（BackpackFooter）より上へ逃がす。
    ///
    /// <para>
    /// 売却バーは ItemBoxPanel の子で上下 60 ずつ空けるだけの指定なので、下端が
    /// 画面下から 47px の位置に来る。ところが BackpackFooter は BackPackPanel 直下の
    /// **あとの兄弟**で、画面下から 84px までをほぼ不透明で塗る ―― 「売る」「戻る」の
    /// 下 3 分の 2 が footer に覆われて、押せるのに切れて見えていた。
    /// </para>
    ///
    /// <para>
    /// footer の高さを直値で引くと、footer を触ったときに同じことが再発する。
    /// 実際の上端を測って、そこから逃がす。
    /// </para>
    /// </summary>
    void KeepClearOfBackpackFooter()
    {
        if (panelRoot == null)
            return;

        var barRect = panelRoot.transform as RectTransform;
        var parentRect = barRect != null ? barRect.parent as RectTransform : null;
        if (barRect == null || parentRect == null)
            return;

        RectTransform footer = FindBackpackFooter(barRect);
        if (footer == null || !footer.gameObject.activeInHierarchy)
            return;

        // 持ち物側はこの直前に売却用のレイアウトへ切り替わっている。
        // 反映を待たずに測ると、切り替え前の寸法で逃がしてしまう。
        Canvas.ForceUpdateCanvases();

        var corners = new Vector3[4];
        footer.GetWorldCorners(corners);
        // corners[1] = 左上。売却バーの親（ItemBoxPanel）の座標系へ移す。
        float footerTopLocalY = parentRect.InverseTransformPoint(corners[1]).y;

        float needed = footerTopLocalY - parentRect.rect.yMin + FooterClearance;
        if (barRect.offsetMin.y >= needed)
            return;

        barRect.offsetMin = new Vector2(barRect.offsetMin.x, needed);
    }

    /// <summary>祖先を辿って BackpackFooter を探す（売却バーからは親の兄弟にあたる）。</summary>
    static RectTransform FindBackpackFooter(Transform from)
    {
        for (Transform t = from; t != null; t = t.parent)
        {
            Transform found = t.Find("BackpackFooter");
            if (found != null)
                return found as RectTransform;
        }

        return null;
    }

    /// <summary>
    /// 売却バーをパッドから触れるようにする。
    ///
    /// <para>
    /// 売る品を選ぶのは持ち物側（<c>InventorySlotClickInfo.OnSubmit</c>）で通っていたが、
    /// **確定と取り消しに辿り着けなかった。** 枠は 4×10 並んでいるので、自動ナビで
    /// 端まで漕いでバーへ渡らせるのは操作として長い。X ボタンの近道を用意し、
    /// そのうえで枠から下へ降りたときにも受け止められるよう繋いでおく。
    /// </para>
    /// </summary>
    void WirePadNavigation()
    {
        if (sellButton == null && cancelButton == null)
            return;

        UiPadFocus.WireHorizontalChain(sellButton, cancelButton);

        if (sellButton != null && sellButton.GetComponent<UiGamepadSelectionFeedback>() == null)
            sellButton.gameObject.AddComponent<UiGamepadSelectionFeedback>();
        if (cancelButton != null && cancelButton.GetComponent<UiGamepadSelectionFeedback>() == null)
            cancelButton.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    /// <summary>パッドで開いたときに掴ませる先。選んだ物があるなら確定、無ければ取り消し。</summary>
    public Selectable GetDefaultFocusSelectable() =>
        sellButton != null && sellButton.interactable ? sellButton : cancelButton;

    void Update()
    {
        if (!IsOpen || !InputDevicePreference.UsesGamepadInput())
            return;

        TrackBarUpNavigation();

        // 個数を聞いている最中は小窓が入力を持つ。ここで横取りすると、
        // 「何個売る？」に答える前に売れてしまう。
        if (GuildShopSellQuantityPopup.IsOpen)
            return;

        Gamepad pad = Gamepad.current;
        if (pad == null)
            return;

        // X = 売却確定。枠を選ぶ A、やめる B とぶつからず、持ち物の Y（右クリック相当）とも別。
        if (pad.buttonWest.wasPressedThisFrame)
            OnSellClicked();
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

    void WireButtons()
    {
        if (sellButton != null)
        {
            sellButton.onClick.RemoveListener(OnSellClicked);
            sellButton.onClick.AddListener(OnSellClicked);
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveListener(OnCancelClicked);
            cancelButton.onClick.AddListener(OnCancelClicked);
        }

        ApplyButtonLabels();
    }

    /// <summary>
    /// ボタンの文字を入れる。**以前は誰も入れていなかったので、色の付いた四角のままだった。**
    /// 言語切替でも呼ぶ必要があるので RefreshSummary からも叩く。
    /// </summary>
    void ApplyButtonLabels()
    {
        if (_sellButtonLabel == null && sellButton != null)
            _sellButtonLabel = sellButton.GetComponentInChildren<TMP_Text>(true);
        if (_cancelButtonLabel == null && cancelButton != null)
            _cancelButtonLabel = cancelButton.GetComponentInChildren<TMP_Text>(true);

        if (_sellButtonLabel != null)
            _sellButtonLabel.text = GameStrings.Get("economy.sell_confirm");
        if (_cancelButtonLabel != null)
            _cancelButtonLabel.text = GameStrings.Get("economy.sell_cancel");
    }

    public void OpenPanel()
    {
        if (!GameSessionState.CanTradeAtGuild())
        {
            Debug.LogWarning("[GuildShop] ギルドにいるときだけ売却できます。"
                + " phase=" + (GameSessionState.Instance?.ActiveSave?.run.phase.ToString() ?? "?"));
            return;
        }

        ResolveReferences();
        checkedSlots.Clear();

        if (!ItemBoxUI.TryOpenInventoryForGuildShop(out string failReason))
        {
            Debug.LogError("[GuildShop] 売却 UI を開けません: " + failReason);
            return;
        }

        if (!UiPanelStack.TryPush(UiPanelStack.Layer.GuildOverlay))
        {
            ItemBoxUI.instance?.CloseInventory();
            return;
        }

        if (panelRoot == null)
        {
            Debug.LogError("[GuildShop] GuildShopSellBar (panelRoot) が未設定です。");
            UiPanelStack.ReleaseLayer(UiPanelStack.Layer.GuildOverlay);
            ItemBoxUI.instance?.CloseInventory();
            return;
        }

        panelRoot.SetActive(true);
        KeepClearOfBackpackFooter();
        HubAudio.PlayPanelOpen();
        UiPanelStack.BringPanelToFront(panelRoot);
        Debug.Log("[GuildShop] GuildShopSellBar を表示しました。", this);
        RefreshHintForDevice();
        RefreshSummary();
        RefreshSlotHighlights();
    }

    public void ClosePanel()
    {
        ClosePanel(restoreInventoryLayout: true);
    }

    void ClosePanel(bool restoreInventoryLayout)
    {
        ClearChecks();
        if (UiPanelStack.IsLayerOpen(UiPanelStack.Layer.GuildOverlay))
            UiPanelStack.Pop(UiPanelStack.Layer.GuildOverlay);

        if (restoreInventoryLayout)
            ItemBoxUI.ResolveInstance()?.SetGuildShopTradeLayoutActive(false);
        if (panelRoot != null)
        {
            bool wasOpen = panelRoot.activeSelf;
            panelRoot.SetActive(false);
            if (wasOpen)
                HubAudio.PlayPanelClose();
        }
    }

    /// <summary>
    /// 売れる枠かどうか。**アイテムバー（0〜9）もバックパック（10〜39）も売れる。**
    ///
    /// <para>
    /// 以前はバックパックだけを対象にしていた。バックエンドに UI 枠を丸ごと空にする経路が無く
    /// （<c>ClearInventorySlot</c> はバックパック専用）、アイテムバーを右クリックしても
    /// 拒否音が鳴るだけで理由も出なかったため、**「売却が壊れている」ようにしか見えなかった。**
    /// いまは <c>ItemBox.ClearUiSlot</c> がホットバー側の始末を持つので、両方から売れる。
    /// </para>
    ///
    /// <para>
    /// 乗り物だけは対象外。連結枠の始末はバックパック側の <c>ClearInventorySlot</c> にあり、
    /// そちらは今も通るので、除くのはアイテムバーに紛れ込んだ場合の保険。
    /// </para>
    /// </summary>
    static bool IsSellableUiSlot(int uiSlotIndex)
    {
        ItemBox box = ItemBox.instance;
        if (box == null || uiSlotIndex < 0)
            return false;

        bool isHotbar = ItemBoxUiSlots.IsHotbarUiSlot(uiSlotIndex);
        if (!isHotbar && !ItemBoxUiSlots.IsBackpackUiSlot(uiSlotIndex))
            return false;

        if (!box.IsUiSlotUnlocked(uiSlotIndex))
            return false;

        if (isHotbar)
        {
            string raw = box.GetUiSlotRaw(uiSlotIndex);
            if (VehicleSlotCodec.IsContinuationSlot(raw)
                || VehicleSlotCodec.TryParseInstanceId(raw, out _))
                return false;
        }

        return true;
    }

    public void ToggleSlotCheck(int slotIndex)
    {
        if (!IsOpen || ItemBox.instance == null)
            return;

        // 個数を聞いている最中に別の枠を掴ませない。
        // 聞かれたことに答える前に次へ進めると、どちらの枠の話だったのか分からなくなる。
        if (GuildShopSellQuantityPopup.IsOpen)
            return;

        string itemId = ItemBox.instance.GetUiSlotItemId(slotIndex);
        if (string.IsNullOrEmpty(itemId))
            return;

        if (!IsSellableUiSlot(slotIndex))
        {
            Debug.Log("[GuildShop] この枠は売却対象外: " + itemId);
            HubAudio.PlayDenied();
            return;
        }

        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (!ItemEconomyRules.CanSell(data))
        {
            Debug.Log("[GuildShop] 売却不可: " + data.ResolveDisplayName());
            HubAudio.PlayDenied();
            return;
        }

        // 既に選んである枠をもう一度押したら外す。個数を選び直したいときは
        // 外してからもう一度 ―― 押すたびに小窓が出ると、選択の取り消しができなくなる。
        if (checkedSlots.ContainsKey(slotIndex))
        {
            checkedSlots.Remove(slotIndex);
            HubAudio.PlaySlotToggle(false);
            RefreshSummary();
            RefreshSlotHighlights();
            return;
        }

        int stackCount = Mathf.Max(1, ItemBox.instance.GetUiSlotStackCount(slotIndex));

        // 1 個しか無い枠で小窓を出しても、選べることが 1 通りしか無い。クリックが増えるだけ。
        if (stackCount <= 1)
        {
            SelectSlot(slotIndex, 1);
            return;
        }

        OpenQuantityPopup(slotIndex, data, stackCount);
    }

    void SelectSlot(int slotIndex, int quantity)
    {
        checkedSlots[slotIndex] = Mathf.Max(1, quantity);

        // 選ぶ／外すはピッチの上下で示す（設計 Docs/Hub_Audio_Design.md §4-5）
        HubAudio.PlaySlotToggle(true);

        RefreshSummary();
        RefreshSlotHighlights();
    }

    void OpenQuantityPopup(int slotIndex, ItemData data, int stackCount)
    {
        RectTransform parent = ResolvePopupParent();
        if (parent == null)
        {
            // 小窓を出す場所が無いなら、丸ごと選ぶ従来どおりの動きに落とす。
            // ここで黙って何も起きないのが一番悪い。
            SelectSlot(slotIndex, stackCount);
            return;
        }

        int unitPrice = ItemEconomyRules.GetUnitSellPriceForUiSlot(ItemBox.instance, slotIndex);

        SetBarButtonsInteractable(false);

        GuildShopSellQuantityPopup.Open(
            parent,
            QuantityPopupTopOffset,
            data.ResolveDisplayName(),
            stackCount,
            // 既定は全部。今までの動きがこれなので、ただ売りたいだけの人の手数を増やさない。
            stackCount,
            unitPrice,
            quantity =>
            {
                SetBarButtonsInteractable(true);
                SelectSlot(slotIndex, quantity);
                RefocusSlotForPad(slotIndex);
            },
            () =>
            {
                SetBarButtonsInteractable(true);
                HubAudio.PlaySlotToggle(false);
                RefocusSlotForPad(slotIndex);
            });
    }

    /// <summary>
    /// 小窓の親は売却バーそのもの。要約（上）とボタン（下）の間が空いているので、そこに収める。
    /// Canvas 直下に出してスロットの横へ置くと、持ち物の枠を必ず覆ってしまう。
    /// </summary>
    RectTransform ResolvePopupParent() =>
        panelRoot != null ? panelRoot.transform as RectTransform : null;

    /// <summary>
    /// 個数を聞いている間は確定・戻るを押させない。
    /// 半端な選択のまま売れてしまうのが一番まずい。
    /// </summary>
    void SetBarButtonsInteractable(bool value)
    {
        if (cancelButton != null)
            cancelButton.interactable = value;

        // 確定は「1件以上選んでいるか」でも制御しているので、戻すときは RefreshSummary に任せる。
        if (sellButton != null)
            sellButton.interactable = value && checkedSlots.Count > 0;
    }

    void OnSellClicked()
    {
        if (checkedSlots.Count == 0)
        {
            Debug.Log("[GuildShop] 売却するアイテムを選んでください（クリック）。");
            HubAudio.PlayDenied();
            return;
        }

        GameSessionState session = GameSessionState.Instance;
        if (session == null)
            return;

        // 売却は UI 番号（0〜9 アイテムバー／10〜 バックパック）で動く。
        scratchSlots.Clear();
        foreach (KeyValuePair<int, int> pair in checkedSlots)
        {
            if (IsSellableUiSlot(pair.Key))
                scratchSlots.Add(pair.Key);
        }

        if (scratchSlots.Count == 0)
        {
            Debug.LogWarning("[GuildShop] 売れる枠が選ばれていません。");
            HubAudio.PlayDenied();
            return;
        }

        // 後ろから消す（前から消すと以降の番号がずれる）
        scratchSlots.Sort((a, b) => b.CompareTo(a));

        var orders = new List<GameSessionState.SellOrder>(scratchSlots.Count);
        for (int i = 0; i < scratchSlots.Count; i++)
        {
            int uiSlot = scratchSlots[i];
            orders.Add(new GameSessionState.SellOrder(uiSlot, checkedSlots[uiSlot]));
        }

        if (!session.TrySellUiSlotOrders(orders, out int soldCount, out int totalGold, out string failReason))
        {
            if (!string.IsNullOrEmpty(failReason))
                Debug.LogWarning("[GuildShop] 売却失敗: " + failReason);
            HubAudio.PlayDenied();
            return;
        }

        Debug.Log("[GuildShop] 売却完了 count=" + soldCount + " +" + totalGold + " G");
        HubAudio.PlaySellConfirm();
        checkedSlots.Clear();
        ItemBoxUI.instance?.RefreshAllSlotsUI();
        RefreshSummary();

        // 部分売却だと枠が残る。印を消さないと、もう売った物が選ばれたままに見える。
        RefreshSlotHighlights();

        // 0 件になって「売却する」が押せなくなると、Unity はその選択を黙って外す。
        // パッドで確定した人はそこで何も選べなくなっていたので、次の品を選べるよう枠へ戻す。
        RestorePadFocusAfterSell();
    }

    void RestorePadFocusAfterSell()
    {
        if (!UiInputMode.IsSelectionMode || UnityEngine.EventSystems.EventSystem.current == null)
            return;

        if (UiPadFocus.IsSelectionUsable(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject))
            return;

        ItemBoxUI.instance?.FocusInventoryForPad();
    }

    /// <summary>
    /// 個数の小窓を閉じたあと、選んでいた枠へ焦点を戻す。
    /// 戻さないと選択が小窓の（もう見えない）ボタンに残り、パッドが効かなくなる。
    /// </summary>
    void RefocusSlotForPad(int slotIndex)
    {
        if (!UiInputMode.IsSelectionMode || ItemBoxUI.instance == null)
            return;

        RectTransform slotRect = ItemBoxUI.instance.GetInventorySlotRectTransform(slotIndex);
        Selectable slot = slotRect != null ? slotRect.GetComponent<Selectable>() : null;
        if (slot != null && slot.isActiveAndEnabled && slot.IsInteractable())
        {
            UiInputMode.FocusOrClear(null, slot);
            return;
        }

        ItemBoxUI.instance.FocusInventoryForPad();
    }

    /// <summary>
    /// 売却バーのボタンは左右だけを明示で繋いでいたので、上下が行き止まりだった。
    /// 一度バーへ降りると持ち物へ戻れず、次の品を選べなかった。
    /// 最後に選んでいた枠を「上」の行き先にしておく。
    /// </summary>
    void TrackBarUpNavigation()
    {
        GameObject current = UiPadFocus.CurrentSelection;
        if (current == null || (_barUpTarget != null && current == _barUpTarget.gameObject))
            return;

        if (current.GetComponent<InventorySlotClickInfo>() == null)
            return;

        Selectable slot = current.GetComponent<Selectable>();
        if (slot == null)
            return;

        _barUpTarget = slot;
        SetSelectOnUp(sellButton, slot);
        SetSelectOnUp(cancelButton, slot);
    }

    static void SetSelectOnUp(Selectable button, Selectable up)
    {
        if (button == null)
            return;

        Navigation nav = button.navigation;
        if (nav.mode != Navigation.Mode.Explicit)
            return;

        nav.selectOnUp = up;
        button.navigation = nav;
    }

    void OnCancelClicked()
    {
        if (ItemBoxUI.IsInventoryOpen)
            ItemBoxUI.instance?.CloseInventory();
        else
            ClosePanel();
    }

    void RefreshSummary()
    {
        int payout = 0;
        int unitTotal = 0;
        if (ItemBox.instance != null)
        {
            foreach (KeyValuePair<int, int> pair in checkedSlots)
            {
                int uiSlot = pair.Key;
                string itemId = ItemBox.instance.GetUiSlotItemId(uiSlot);
                ItemData data = ItemBox.instance.GetItemData(itemId);
                if (!ItemEconomyRules.CanSell(data) || !IsSellableUiSlot(uiSlot))
                    continue;

                // 単価 × 選んだ個数。枠の合計から割り戻すと、レア度の丸めで 1 個あたりがずれる。
                int quantity = ResolveSellQuantity(uiSlot, pair.Value);
                payout += ItemEconomyRules.GetUnitSellPriceForUiSlot(ItemBox.instance, uiSlot) * quantity;
                unitTotal += quantity;
            }
        }

        float wallet = GameSessionState.Instance != null && GameSessionState.Instance.HasActiveSlot
            ? GameSessionState.Instance.ActiveSave.walletGold
            : 0f;

        int count = checkedSlots.Count;

        if (summaryText != null)
        {
            // 見出しとヒントはパネル側の固定テキストが持つ。ここは**変わる数字だけ**を書く。
            // 以前は 見出し+ヒント+金額+所持金 を 1 つの中央寄せテキストに詰めていて、
            // 何が今の状態で何が説明なのかが読み分けられなかった（設計 §7-1g）。
            summaryText.alignment = TextAlignmentOptions.Top;
            summaryText.fontSize = 20;
            // 枠の数だけでは足りない。ポーション 5 個から 2 個選んだとき、
            // 「1 件」としか出ないと何個売るのか分からない。個数が枠数と違うときだけ添える。
            string selection = GameStrings.Format("economy.sell_selected_count", count);
            if (unitTotal != count)
                selection += "  " + GameStrings.Format("economy.sell_selected_units", unitTotal);

            summaryText.text =
                "<color=" + SubHex + ">" + selection + "</color>\n\n"
                + "<size=17><color=" + SubHex + ">"
                + GameStrings.Get("economy.sell_payout_label") + "</color></size>\n"
                // 獲得予定は**これで決める数字**なので圧縮しない（桁区切りだけ）
                + "<size=48><color=" + (count == 0 ? SubHex : BrassHex) + ">"
                + GameStrings.FormatExactGold(payout) + " G</color></size>\n\n"
                // 所持金は量として眺める数字なので k / M に圧縮する
                + "<size=17><color=" + SubHex + ">"
                + GameStrings.Format("economy.wallet_short", GameStrings.FormatCompactGold(wallet))
                + (count == 0
                    ? string.Empty
                    : GameStrings.Get("economy.wallet_arrow") + GameStrings.FormatCompactGold(wallet + payout) + " G")
                + "</color></size>";
        }

        // 0 件では確定できない。**押せないことで**それを示す（文章で断らない）。
        if (sellButton != null)
            sellButton.interactable = count > 0;

        if (_sellButtonLabel == null && sellButton != null)
            _sellButtonLabel = sellButton.GetComponentInChildren<TMP_Text>(true);
        if (_cancelButtonLabel == null && cancelButton != null)
            _cancelButtonLabel = cancelButton.GetComponentInChildren<TMP_Text>(true);

        if (_sellButtonLabel != null)
            _sellButtonLabel.text = count > 0
                ? GameStrings.Format("economy.sell_confirm_with_price", GameStrings.FormatExactGold(payout))
                : GameStrings.Get("economy.sell_confirm");

        if (_cancelButtonLabel != null)
            _cancelButtonLabel.text = GameStrings.Get("economy.sell_cancel");
    }

    /// <summary>
    /// 実際に売れる個数。選んだ後に持ち物が減っている場合（使った・捨てた）に備えて、
    /// 毎回いまのスタック数で頭打ちにする。持っていない数を売る画面を出さない。
    /// </summary>
    static int ResolveSellQuantity(int uiSlot, int requested)
    {
        int stackCount = ItemBox.instance != null
            ? Mathf.Max(1, ItemBox.instance.GetUiSlotStackCount(uiSlot))
            : 1;
        return Mathf.Clamp(requested, 1, stackCount);
    }

    public void ReapplySlotHighlights()
    {
        if (!IsOpen)
            return;

        RefreshSlotHighlights();
    }

    void RefreshSlotHighlights()
    {
        if (ItemBoxUI.instance == null)
            return;

        int slotCount = ItemBox.instance != null ? ItemBox.instance.UiSlotCount : ItemBoxUiSlots.UiCount;
        for (int slot = 0; slot < slotCount; slot++)
        {
            RectTransform slotRect = ItemBoxUI.instance.GetInventorySlotRectTransform(slot);
            if (slotRect == null)
                continue;

            bool isChecked = checkedSlots.TryGetValue(slot, out int quantity);
            Image overlay = GetOrCreateSellOverlay(slotRect);
            overlay.enabled = isChecked;
            if (isChecked)
                overlay.color = CheckedOverlayColor;

            ApplyQuantityBadge(slotRect, isChecked ? ResolveSellQuantity(slot, quantity) : 0, slot);
        }
    }

    /// <summary>
    /// 一部だけ売る枠に「×2」を出す。
    ///
    /// <para>
    /// 印だけだと丸ごと売るのか一部なのか区別がつかない。**確定を押すまで気づけない差**は
    /// 出しておく。丸ごとのときは数を出さない ―― 全部が既定なので、書くと逆にうるさい。
    /// </para>
    /// </summary>
    void ApplyQuantityBadge(RectTransform slotRect, int quantity, int uiSlot)
    {
        Transform existing = slotRect.Find(SellQuantityBadgeName);

        int stackCount = ItemBox.instance != null
            ? Mathf.Max(1, ItemBox.instance.GetUiSlotStackCount(uiSlot))
            : 1;
        bool show = quantity > 0 && quantity < stackCount;

        if (!show)
        {
            if (existing != null)
                existing.gameObject.SetActive(false);
            return;
        }

        TMP_Text label;
        if (existing != null)
        {
            existing.gameObject.SetActive(true);
            label = existing.GetComponent<TMP_Text>();
        }
        else
        {
            var go = new GameObject(SellQuantityBadgeName, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(slotRect, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(2f, -22f);
            rect.offsetMax = new Vector2(-2f, -2f);
            rect.SetAsLastSibling();

            label = go.GetComponent<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.TopLeft;
            label.fontSize = 16f;
            label.raycastTarget = false;
        }

        if (label == null)
            return;

        label.text = "<color=" + BrassHex + ">×" + quantity + "</color>";
    }

    static Image GetOrCreateSellOverlay(RectTransform slotRect)
    {
        Transform existing = slotRect.Find(SellCheckOverlayName);
        if (existing != null)
            return existing.GetComponent<Image>();

        Image frame = slotRect.GetComponent<Image>();
        var go = new GameObject(SellCheckOverlayName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(slotRect, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        go.transform.SetAsLastSibling();

        Image overlay = go.GetComponent<Image>();
        overlay.raycastTarget = false;
        overlay.sprite = frame != null && frame.sprite != null ? frame.sprite : CreateWhiteSprite();
        overlay.type = frame != null ? frame.type : Image.Type.Simple;
        overlay.preserveAspect = frame != null && frame.preserveAspect;
        overlay.enabled = false;
        return overlay;
    }

    static Sprite CreateWhiteSprite()
    {
        Texture2D tex = Texture2D.whiteTexture;
        return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
    }

    void ClearChecks()
    {
        checkedSlots.Clear();
        GuildShopSellQuantityPopup.CloseIfOpen();

        if (ItemBoxUI.instance == null)
            return;

        int slotCount = ItemBox.instance != null ? ItemBox.instance.UiSlotCount : ItemBoxUiSlots.UiCount;
        for (int slot = 0; slot < slotCount; slot++)
        {
            RectTransform slotRect = ItemBoxUI.instance.GetInventorySlotRectTransform(slot);
            if (slotRect == null)
                continue;

            Transform overlayTr = slotRect.Find(SellCheckOverlayName);
            if (overlayTr != null)
            {
                Image overlay = overlayTr.GetComponent<Image>();
                if (overlay != null)
                    overlay.enabled = false;
            }

            Transform badgeTr = slotRect.Find(SellQuantityBadgeName);
            if (badgeTr != null)
                badgeTr.gameObject.SetActive(false);
        }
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
