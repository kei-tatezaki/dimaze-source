using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 持ち物スロット／装備枠の操作メニュー（使う・装備する・捨てる）。
///
/// <para>
/// <b>見た目はここで組む。</b> シーンにあるのは <c>ConsumeButton</c> /
/// <c>EquipButton</c> / <c>DropButton</c> の三つだけで、中身は Unity 既定の
/// <c>UISprite</c> ―― 灰色の丸ボタンだった。持ち物パネル本体は真鍮と焦げ茶で
/// 組んであるので、同じ画面に既定 UI がひとつ混ざるだけで「作りかけ」に見える。
/// プレハブ側を触ると参照が切れるため、<b>子は残したまま実行時に塗り替える</b>。
/// 見出し（アイコン＋名前）と縁と足元のヒントは、ここで生成して足す。
/// </para>
///
/// <para>
/// <b>どの枠の話なのかを見出しで示す。</b> 以前は操作ボタンが縦に並ぶだけで、
/// 手がかりは「右クリックした場所」しか無かった。パッドでは押した瞬間に
/// 焦点がメニューへ移るので、直前にどの枠を触っていたか分からなくなる。
/// </para>
///
/// <para>
/// <b>パッドは「開く」だけでは足りない。</b> Y で開けても、閉じる手立ては
/// 「メニューの外で決定を押す」しか無く、上下ナビは自動なので裏のスロットへ
/// 抜けていた。B で閉じ、上下は明示で繋いで端で止め、閉じたら元の枠へ焦点を戻す。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class ItemBoxContextMenuUI : MonoBehaviour
{
    [Tooltip("ON: バックパックの操作メニューに「使う」を出す（前のまま）。OFF: 出さない。使うのはホットバーからだけ（2026-10-19）。")]
    [SerializeField] bool allowUseFromBackpack = false;

    [SerializeField] Button useButton;
    [SerializeField] Button equipButton;
    [SerializeField] Button dropButton;
    [SerializeField] TMP_Text useLabel;
    [SerializeField] TMP_Text equipLabel;
    [SerializeField] TMP_Text dropLabel;
    [SerializeField] Image backgroundImage;

    RectTransform _rect;
    Canvas _canvas;
    int _slotIndex = -1;

    /// <summary>装備枠から開いたときの装備スロット index（0=武器, 1〜4=体, 5=左手）。-1 ならバックパック。</summary>
    int _equipIndex = -1;
    bool _chromeBuilt;
    int _enableButtonsAfterFrame = -1;
    Button _pendingFocusButton;

    /// <summary>開く直前に選ばれていた物。閉じたらここへ焦点を戻す。</summary>
    GameObject _focusToRestore;

    // 実行時に足す部品
    RectTransform _border;
    RectTransform _header;
    Image _headerIcon;
    TMP_Text _headerName;
    TMP_Text _headerSub;
    RectTransform _headerRule;
    RectTransform _footer;
    TMP_Text _footerLabel;

    void Awake()
    {
        ResolveReferences();
        BuildChrome();
        WireButtons();
        // 非アクティブはシーン／プレハブ側で設定する。ここで SetActive(false) すると
        // 初回 Open() の SetActive(true) と同フレームで Awake が走り、1回目の右クリックだけメニューが即閉じる。
    }

    void OnEnable()
    {
        ResolveReferences();
        BuildChrome();
        WireButtons();
    }

    void Update()
    {
        if (_enableButtonsAfterFrame >= 0 && Time.frameCount >= _enableButtonsAfterFrame)
        {
            _enableButtonsAfterFrame = -1;
            SetMenuButtonsInteractable(true);
            if (_pendingFocusButton != null)
            {
                UiInputMode.FocusOrClear(null, _pendingFocusButton);
                _pendingFocusButton = null;
            }
        }

        // ボタン有効化後のフレームからのみ判定する（メニューを開いた入力で即閉じるのを防ぐ）。
        if (_enableButtonsAfterFrame >= 0)
            return;

        if (WasCancelPressedThisFrame())
        {
            Close();
            return;
        }

        // パッド（選択式）では「外をクリック」という概念が無い。
        // ここで Submit を見ていると、行を決定した同じフレームでメニューを閉じる判定にも入る。
        if (!UiInputMode.IsSelectionMode)
            CloseIfPointerClickedOutside();
    }

    /// <summary>
    /// 取り消しは生のボタンで読まない。
    /// このプロジェクトの UI マップは Submit / Cancel の割り当てが機種の見取り図と
    /// 逆のことがあるので、割り当てを持っているアクション側から読む。
    /// </summary>
    static bool WasCancelPressedThisFrame()
    {
        InputAction cancel = ProjectInputActions.UiCancel;
        if (cancel != null && cancel.WasPerformedThisFrame())
            return true;

        Keyboard keyboard = Keyboard.current;
        return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
    }

    /// <summary>メニュー矩形の外でクリックされたら閉じる（キーマウ用）。</summary>
    void CloseIfPointerClickedOutside()
    {
        bool pressed = Mouse.current != null &&
            (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame);
        if (!pressed || _rect == null)
            return;

        Camera cam = (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            ? _canvas.worldCamera
            : null;

        if (RectTransformUtility.RectangleContainsScreenPoint(_rect, ResolvePointerScreenPosition(), cam))
            return;

        Close();
    }

    static Vector2 ResolvePointerScreenPosition()
    {
        if (CustomUiCursor.Instance != null)
            return CustomUiCursor.Instance.ScreenPosition;
        if (Mouse.current != null)
            return Mouse.current.position.ReadValue();
        return Vector2.zero;
    }

    /// <summary>
    /// 装備枠のメニューを開く。バックパックと違い「外す」「捨てる」の 2 択。
    /// </summary>
    public void OpenForEquipment(int equipIndex, Vector2 screenPosition)
    {
        if (ItemBox.instance == null || equipIndex < 0)
            return;

        string itemId = ItemBox.instance.GetEquippedItemIdForEquipIndex(equipIndex);
        if (string.IsNullOrEmpty(itemId))
        {
            Close();
            return;
        }

        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null)
        {
            Close();
            return;
        }

        bool canUnequip = ItemBox.instance.FindFirstEmptyInventorySlotIndex() >= 0;
        bool canDrop = InventoryDropService.CanDropEquipSlot(equipIndex);

        if (!canUnequip && !canDrop)
        {
            Close();
            return;
        }

        CaptureFocusToRestore();
        _slotIndex = -1;
        _equipIndex = equipIndex;

        PrepareForShow();

        if (useButton != null)
            useButton.gameObject.SetActive(false);
        if (equipButton != null)
            equipButton.gameObject.SetActive(canUnequip);
        if (dropButton != null)
            dropButton.gameObject.SetActive(canDrop);

        if (equipLabel != null)
            equipLabel.text = GameStrings.Get("inventory.unequip");
        if (dropLabel != null)
            dropLabel.text = GameStrings.Get("inventory.drop");

        ApplyHeader(data, GameStrings.Get("inventory.equipped_slot_sub"), 0);
        ApplyLayout(false, canUnequip, canDrop);
        MoveTo(screenPosition);

        WirePadNavigation(false, canUnequip, canDrop);
        BlockMenuButtonsUntilNextFrame();
        QueueFocusFirstVisibleMenuButton(false, canUnequip, canDrop);
    }

    public void Open(int slotIndex, Vector2 screenPosition)
    {
        if (ItemBox.instance == null)
            return;

        int resolved = ItemBox.instance.ResolveUiContextSlot(slotIndex);
        if (resolved < 0)
        {
            Close();
            return;
        }

        string itemId = ItemBox.instance.GetUiSlotItemId(resolved);
        if (string.IsNullOrEmpty(itemId))
        {
            Close();
            return;
        }

        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null)
        {
            Close();
            return;
        }

        ItemBoxContextAction action = data.ResolvedContextAction;
        bool canDrop = InventoryDropService.CanDropFromSlot(resolved);
        if ((action == ItemBoxContextAction.None || (action == ItemBoxContextAction.Use && !allowUseFromBackpack)) && !canDrop)
        {
            Close();
            return;
        }

        CaptureFocusToRestore();
        _equipIndex = -1;
        _slotIndex = resolved;

        PrepareForShow();

        // バックパックからは使えない。使うのはホットバーからだけ（2026-10-19 本人「バックパックからアイテム使用はできなくしよう」）。
        // 乗り物の呼び出し（Summon）は残す。allowUseFromBackpack を ON にすれば前のまま。
        bool showUse = (action == ItemBoxContextAction.Use && allowUseFromBackpack) || action == ItemBoxContextAction.Summon;
        bool showEquip = action == ItemBoxContextAction.Equip;
        bool showDrop = canDrop;

        if (useButton != null)
            useButton.gameObject.SetActive(showUse);
        if (equipButton != null)
            equipButton.gameObject.SetActive(showEquip);
        if (dropButton != null)
            dropButton.gameObject.SetActive(showDrop);

        if (useLabel != null)
        {
            if (data.IsVehicle)
                useLabel.text = GameStrings.Get("inventory.summon");
            else if (data.IsVehicleFuelItem)
                useLabel.text = GameStrings.Get("inventory.refuel");
            else if (data.IsReturnScroll)
                useLabel.text = GameStrings.Get("inventory.return_home");
            else
                useLabel.text = GameStrings.Get("inventory.use");
        }

        if (equipLabel != null)
            equipLabel.text = GameStrings.Get("inventory.equip");
        if (dropLabel != null)
            dropLabel.text = GameStrings.Get("inventory.drop");

        ApplyHeader(data, null, ItemBox.instance.GetUiSlotStackCount(_slotIndex));
        ApplyLayout(showUse, showEquip, showDrop);
        MoveTo(ResolveMenuScreenPosition(_slotIndex, screenPosition));

        WirePadNavigation(showUse, showEquip, showDrop);
        BlockMenuButtonsUntilNextFrame();
        QueueFocusFirstVisibleMenuButton(showUse, showEquip, showDrop);
    }

    /// <summary>開く前に毎回そろえる（参照・見た目・親・最前面）。</summary>
    void PrepareForShow()
    {
        ResolveReferences();
        BuildChrome();
        WireButtons();
        ApplyButtonSkin();

        ReparentToCanvasIfNeeded();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        Canvas.ForceUpdateCanvases();
    }

    /// <summary>
    /// 閉じたあとに焦点を戻す先を控える。
    /// 控えないと、パッドでは閉じた瞬間に選択が消えて<b>持ち物ごと操作不能</b>になる。
    /// </summary>
    void CaptureFocusToRestore()
    {
        EventSystem es = EventSystem.current;
        GameObject selected = es != null ? es.currentSelectedGameObject : null;

        // 自分の行を控えても意味が無い（閉じたら消える）。
        if (selected != null && selected.transform.IsChildOf(transform))
            return;

        _focusToRestore = selected;
    }

    void QueueFocusFirstVisibleMenuButton(bool showUse, bool showEquip, bool showDrop)
    {
        Button focus = null;
        if (showUse && useButton != null && useButton.gameObject.activeSelf)
            focus = useButton;
        else if (showEquip && equipButton != null && equipButton.gameObject.activeSelf)
            focus = equipButton;
        else if (showDrop && dropButton != null && dropButton.gameObject.activeSelf)
            focus = dropButton;

        _pendingFocusButton = focus;
    }

    /// <summary>
    /// 上下を明示で繋ぎ、端で止める。
    /// 自動ナビは幾何で近い物を拾うので、行が 1〜2 個しか無いこのメニューでは
    /// すぐ裏のスロットへ抜けてしまい、「メニューを開いたはずが枠を選んでいる」状態になる。
    /// </summary>
    void WirePadNavigation(bool showUse, bool showEquip, bool showDrop)
    {
        var chain = new System.Collections.Generic.List<Selectable>(3);
        if (showUse && useButton != null)
            chain.Add(useButton);
        if (showEquip && equipButton != null)
            chain.Add(equipButton);
        if (showDrop && dropButton != null)
            chain.Add(dropButton);

        for (int i = 0; i < chain.Count; i++)
        {
            Navigation nav = chain[i].navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = i > 0 ? chain[i - 1] : null;
            nav.selectOnDown = i < chain.Count - 1 ? chain[i + 1] : null;
            nav.selectOnLeft = null;
            nav.selectOnRight = null;
            chain[i].navigation = nav;
        }
    }

    void BlockMenuButtonsUntilNextFrame()
    {
        SetMenuButtonsInteractable(false);
        _enableButtonsAfterFrame = Time.frameCount + 1;
    }

    void SetMenuButtonsInteractable(bool interactable)
    {
        if (useButton != null)
            useButton.interactable = interactable;
        if (equipButton != null)
            equipButton.interactable = interactable;
        if (dropButton != null)
            dropButton.interactable = interactable;
    }

    public void Close()
    {
        bool wasOpen = gameObject.activeSelf;

        _slotIndex = -1;
        _equipIndex = -1;
        _enableButtonsAfterFrame = -1;
        _pendingFocusButton = null;
        gameObject.SetActive(false);

        if (wasOpen)
            RestoreFocus();
    }

    /// <summary>元いた枠へ焦点を戻す。キーマウでは選択を消す（枠が残ると押した物が二つに見える）。</summary>
    void RestoreFocus()
    {
        GameObject target = _focusToRestore;
        _focusToRestore = null;

        if (!UiInputMode.IsSelectionMode)
            return;

        if (target == null || !target.activeInHierarchy)
            return;

        Selectable selectable = target.GetComponent<Selectable>();
        if (selectable == null || !selectable.IsInteractable())
            return;

        UiInputMode.FocusOrClear(null, selectable);
    }

    void OnUseClicked()
    {
        if (_slotIndex < 0 || ItemBox.instance == null)
            return;

        string itemId = ItemBox.instance.GetUiSlotItemId(_slotIndex);
        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null)
        {
            Close();
            return;
        }

        if (data.IsVehicle)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            Transform playerTransform = player != null ? player.transform : null;
            if (VehicleSummonService.TrySummonFromInventorySlot(_slotIndex, playerTransform, out _, out string failReason))
                ItemBoxUI.instance?.RefreshAllSlotsUI();
            else if (!string.IsNullOrEmpty(failReason))
                Debug.LogWarning($"[ItemBoxContextMenu] 召喚できません: {failReason}");

            Close();
            return;
        }

        if (data.IsVehicleFuelItem)
        {
            if (VehicleFuelService.TryUseFuelItemFromSlot(_slotIndex))
                ItemBoxUI.instance?.RefreshAllSlotsUI();
            Close();
            return;
        }

        if (ItemUseService.HasUsePipeline(data))
        {
            // 使えなかった理由は文字で出さない（プレイを遮る大きな通知になっていたため 2026-09-24 撤去）。
            // 持ち物からの使用はホットバーの枠が無いので、失敗音だけで返す。
            if (!ItemUseService.TryUseFromInventorySlot(_slotIndex, out _))
                HubAudio.PlayDenied();

            Close();
            return;
        }

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        PlayerSkillRegistry registry = playerObject != null ? playerObject.GetComponent<PlayerSkillRegistry>() : null;
        if (registry != null && registry.TryLearnFromInventorySlot(_slotIndex))
            ItemBoxUI.instance?.RefreshAllSlotsUI();
        else if (data.IsSkillBook)
            Debug.LogWarning("[ItemBoxContextMenu] スキルブックを使用できませんでした（習得済み、または PlayerSkillRegistry 未設定）。");

        Close();
    }

    void OnDropClicked()
    {
        if (ItemBox.instance == null)
            return;

        // 装備枠から開いた場合は装備を直接ワールドへ捨てる。
        if (_equipIndex >= 0)
        {
            if (!InventoryDropService.TryDropEquipSlot(_equipIndex, out string equipFailReason)
                && !string.IsNullOrEmpty(equipFailReason))
            {
                GameLoopObjectiveController.FlashBlockReason(equipFailReason);
            }

            Close();
            return;
        }

        if (_slotIndex < 0)
            return;

        if (InventoryDropService.TryDropOneFromSlot(_slotIndex, out string failReason))
        {
            Close();
            return;
        }

        if (!string.IsNullOrEmpty(failReason))
            GameLoopObjectiveController.FlashBlockReason(failReason);

        Close();
    }

    void OnEquipClicked()
    {
        if (ItemBox.instance == null)
            return;

        // 装備枠から開いた場合は「外す」として振る舞う。
        if (_equipIndex >= 0)
        {
            TryUnequipToInventory(_equipIndex);
            Close();
            return;
        }

        if (_slotIndex < 0)
            return;

        string itemId = ItemBox.instance.GetUiSlotItemId(_slotIndex);
        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null)
            return;

        bool equipped = false;
        if (data.IsWeapon)
            equipped = ItemBox.instance.EquipWeaponFromInventory(_slotIndex);
        else if (data.IsLeftHandEquippable)
            equipped = ItemBox.instance.EquipLeftHandFromInventory(_slotIndex);
        else if (data.IsArmor)
            equipped = TryEquipArmor(data, _slotIndex);

        if (!equipped)
            return;

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        Close();
    }

    /// <summary>装備枠の中身を最初の空きバックパック枠へ外す。</summary>
    static bool TryUnequipToInventory(int equipIndex)
    {
        ItemBox box = ItemBox.instance;
        if (box == null || equipIndex < 0)
            return false;

        int backpackSlot = box.FindFirstEmptyInventorySlotIndex();
        if (backpackSlot < 0)
            return false;

        int uiSlot = ItemBoxUiSlots.BackpackToUiIndex(backpackSlot);

        bool unequipped;
        if (equipIndex == ItemBox.EquipSlotWeapon)
            unequipped = box.UnequipWeaponToUiSlot(uiSlot);
        else if (equipIndex == ItemBox.EquipSlotWeaponReserve)
            unequipped = box.UnequipReserveWeaponToUiSlot(uiSlot);
        else if (equipIndex == ItemBox.EquipSlotLeftHand)
            unequipped = box.UnequipLeftHandToUiSlot(uiSlot);
        else
            unequipped = box.UnequipBodyToUiSlot(equipIndex - 1, uiSlot);

        if (unequipped)
            ItemBoxUI.instance?.RefreshAllSlotsUI();

        return unequipped;
    }

    static bool TryEquipArmor(ItemData data, int slotIndex)
    {
        int bodySlot = data.itemCategory switch
        {
            ItemCategory.Head => ItemBox.BodySlotHead,
            ItemCategory.Chest => ItemBox.BodySlotChest,
            ItemCategory.Legs => ItemBox.BodySlotLegs,
            ItemCategory.Boots => ItemBox.BodySlotBoots,
            _ => -1,
        };

        return bodySlot >= 0 && ItemBox.instance.EquipBodyFromInventory(slotIndex, bodySlot);
    }

    // ── 見出し ──────────────────────────────────────

    /// <summary>見出しに「どの品の話か」を出す。アイコンが無い品でも枠だけは詰めて名前を左へ寄せる。</summary>
    void ApplyHeader(ItemData data, string subOverride, int stackCount)
    {
        if (_headerName == null)
            return;

        Sprite icon = data != null ? data.ResolveRuntimeIconSprite(data.itemId) : null;
        bool hasIcon = icon != null;

        if (_headerIcon != null)
        {
            _headerIcon.gameObject.SetActive(hasIcon);
            if (hasIcon)
                _headerIcon.sprite = icon;
        }

        float textLeft = BackpackUiTheme.PopupPaddingH
            + (hasIcon ? BackpackUiTheme.HeaderIconSize + 8f : 0f);
        float textRight = BackpackUiTheme.PopupPaddingH;

        _headerName.text = data != null ? data.ResolveDisplayName() : string.Empty;

        string sub = subOverride;
        if (string.IsNullOrEmpty(sub) && stackCount > 1)
            sub = "×" + stackCount;

        bool showSub = _headerSub != null && !string.IsNullOrEmpty(sub);
        if (_headerSub != null)
            _headerSub.gameObject.SetActive(showSub);

        if (!showSub)
        {
            // 添え字が無いときに名前を上半分へ置くと、見出しの下半分が空いて見える。
            // 一行だけのときは高さいっぱいを使って中央に据える。
            SetStretchedRow(_headerName.rectTransform, textLeft, textRight, 0f, 0f);
            _headerName.alignment = TextAlignmentOptions.Left;
            return;
        }

        // 二行のときは中央線で分け、名前を上、添え字を下に置いて行間を詰める。
        SetStretchedRow(_headerName.rectTransform, textLeft, textRight, 0.5f, 0f);
        _headerName.alignment = TextAlignmentOptions.BottomLeft;

        SetStretchedRow(_headerSub.rectTransform, textLeft, textRight, 0f, 0.5f);
        _headerSub.alignment = TextAlignmentOptions.TopLeft;
        _headerSub.text = sub;
    }

    // ── 組み立て ────────────────────────────────────

    /// <summary>
    /// 実行時に足す部品（縁・見出し・罫線・足元のヒント）を一度だけ作る。
    /// プレハブの三つのボタンには手を触れず、<see cref="ApplyButtonSkin"/> で塗り替える。
    /// </summary>
    void BuildChrome()
    {
        if (_chromeBuilt || _rect == null)
            return;

        _chromeBuilt = true;

        if (backgroundImage != null)
        {
            backgroundImage.sprite = UiSolidSprite.Get();
            backgroundImage.type = Image.Type.Simple;
            backgroundImage.color = BackpackUiTheme.PopupBackground;
            // 後ろのスロットを誤爆させない。素通しにすると、メニューを押したつもりで
            // 裏の枠を掴んでしまう。
            backgroundImage.raycastTarget = true;
        }

        // 縁は 4 本の棒で引く。
        // 一枚の四角を敷いて背景を重ねる手もあるが、地はルート自身の Image なので
        // 子で覆うと必ず地より前に来る ―― 真鍮で塗り潰されて中身が消える。
        _border = CreateChild("Border", _rect);
        _border.anchorMin = Vector2.zero;
        _border.anchorMax = Vector2.one;
        float t = BackpackUiTheme.PopupBorderThickness;
        _border.offsetMin = new Vector2(-t, -t);
        _border.offsetMax = new Vector2(t, t);
        CreateBorderBar("Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -t), Vector2.zero);
        CreateBorderBar("Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, t));
        CreateBorderBar("Left", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(t, 0f));
        CreateBorderBar("Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-t, 0f), Vector2.zero);

        _header = CreateChild("Header", _rect);
        _headerIcon = CreateChild("Icon", _header).gameObject.AddComponent<Image>();
        _headerIcon.raycastTarget = false;
        _headerIcon.preserveAspect = true;
        SetAnchored(_headerIcon.rectTransform,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(BackpackUiTheme.PopupPaddingH, 0f),
            new Vector2(BackpackUiTheme.HeaderIconSize, BackpackUiTheme.HeaderIconSize));

        _headerName = CreateLabel(_header, "Name", BackpackUiTheme.HeaderNameFontSize, BackpackUiTheme.Brass);
        // アイテム名は長さが読めない。英語だと伸びるので、入らないぶんは縮めて収める。
        _headerName.enableAutoSizing = true;
        _headerName.fontSizeMin = 12f;
        _headerName.fontSizeMax = BackpackUiTheme.HeaderNameFontSize;
        _headerName.textWrappingMode = TextWrappingModes.NoWrap;
        _headerName.overflowMode = TextOverflowModes.Ellipsis;
        _headerName.alignment = TextAlignmentOptions.BottomLeft;

        _headerSub = CreateLabel(_header, "Sub", BackpackUiTheme.HeaderSubFontSize, BackpackUiTheme.SubText);
        _headerSub.alignment = TextAlignmentOptions.TopLeft;

        _headerRule = CreateChild("HeaderRule", _rect);
        Image ruleImage = _headerRule.gameObject.AddComponent<Image>();
        ruleImage.sprite = UiSolidSprite.Get();
        ruleImage.color = BackpackUiTheme.BrassDim;
        ruleImage.raycastTarget = false;

        _footer = CreateChild("Footer", _rect);
        _footerLabel = CreateLabel(_footer, "Hint", BackpackUiTheme.FooterFontSize, BackpackUiTheme.SubText);
        _footerLabel.alignment = TextAlignmentOptions.Center;
        SetStretchedRow(_footerLabel.rectTransform, BackpackUiTheme.PopupPaddingH, BackpackUiTheme.PopupPaddingH);
    }

    /// <summary>
    /// プレハブのボタン（既定の <c>UISprite</c>）を、行として読める見た目に塗り替える。
    /// 地は普段は透明で、触れている行だけ真鍮が差す ―― 三つとも塗ると、どれが「今ここ」か消える。
    /// </summary>
    void ApplyButtonSkin()
    {
        StyleActionButton(useButton, useLabel, BackpackUiTheme.BodyText);
        StyleActionButton(equipButton, equipLabel, BackpackUiTheme.BodyText);
        StyleActionButton(dropButton, dropLabel, BackpackUiTheme.DangerText);
    }

    static void StyleActionButton(Button button, TMP_Text label, Color textColor)
    {
        if (button == null)
            return;

        var image = button.GetComponent<Image>();
        if (image != null)
        {
            image.sprite = UiSolidSprite.Get();
            image.type = Image.Type.Simple;
            image.color = Color.white;   // 実際の色は ColorBlock 側で決める
            button.targetGraphic = image;
        }

        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = BackpackUiTheme.RowIdle;
        colors.highlightedColor = BackpackUiTheme.RowHighlight;
        colors.selectedColor = BackpackUiTheme.RowHighlight;
        colors.pressedColor = BackpackUiTheme.RowPressed;
        colors.disabledColor = BackpackUiTheme.RowIdle;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.06f;
        button.colors = colors;

        if (label == null)
            return;

        label.color = textColor;
        label.fontSize = BackpackUiTheme.RowFontSize;
        label.alignment = TextAlignmentOptions.Left;
        label.raycastTarget = false;
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(14f, 0f);
        label.rectTransform.offsetMax = new Vector2(-14f, 0f);
    }

    /// <summary>
    /// 上から順に積む。高さは中身から出す ―― 直値で持つと、行が 1 個のときに
    /// 下半分が空いたまま出る（以前の 220×100 固定がそれだった）。
    /// </summary>
    void ApplyLayout(bool showUse, bool showEquip, bool showDrop)
    {
        if (_rect == null)
            return;

        _rect.anchorMin = new Vector2(0f, 1f);
        _rect.anchorMax = new Vector2(0f, 1f);
        _rect.pivot = new Vector2(0f, 1f);

        bool showFooter = InputDevicePreference.UsesGamepadInput();
        if (_footer != null)
            _footer.gameObject.SetActive(showFooter);

        float y = BackpackUiTheme.VerticalPadding;

        if (_header != null)
        {
            PlaceRow(_header, y, BackpackUiTheme.HeaderHeight);
            y += BackpackUiTheme.HeaderHeight + 6f;
        }

        if (_headerRule != null)
        {
            PlaceRow(_headerRule, y, BackpackUiTheme.RuleHeight, BackpackUiTheme.PopupPaddingH);
            y += BackpackUiTheme.RuleHeight + 6f;
        }

        bool first = true;
        if (showUse && useButton != null)
        {
            y += PlaceActionRow(useButton, y, ref first);
        }

        if (showEquip && equipButton != null)
        {
            y += PlaceActionRow(equipButton, y, ref first);
        }

        if (showDrop && dropButton != null)
        {
            y += PlaceActionRow(dropButton, y, ref first);
        }

        if (showFooter && _footer != null)
        {
            y += 4f;
            PlaceRow(_footer, y, BackpackUiTheme.FooterHeight);
            y += BackpackUiTheme.FooterHeight;
            ApplyFooterHint();
        }

        y += BackpackUiTheme.VerticalPadding;

        _rect.sizeDelta = new Vector2(BackpackUiTheme.PopupWidth, y);
    }

    float PlaceActionRow(Button button, float y, ref bool first)
    {
        float top = first ? y : y + BackpackUiTheme.RowSpacing;
        PlaceRow((RectTransform)button.transform, top, BackpackUiTheme.RowHeight, 4f);
        first = false;
        return (top - y) + BackpackUiTheme.RowHeight;
    }

    /// <summary>足元のヒントはパッドの手のものだけ出す。マウスの人に ⒶⒷ を読ませても意味が無い。</summary>
    void ApplyFooterHint()
    {
        if (_footerLabel == null)
            return;

        string submit = GamepadButtonNames.ForAction(ProjectInputActions.UiSubmit, "A");
        string cancel = GamepadButtonNames.ForAction(ProjectInputActions.UiCancel, "B");

        _footerLabel.text =
            $"<color={BackpackUiTheme.BrassHex}>{submit}</color> {GameStrings.Get("backpack.guide.confirm")}" +
            $"   <color={BackpackUiTheme.BrassHex}>{cancel}</color> {GameStrings.Get("backpack.guide.close")}";
    }

    static void PlaceRow(RectTransform rect, float yFromTop, float height, float sideInset = 0f)
    {
        if (rect == null)
            return;

        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(sideInset, 0f);
        rect.offsetMax = new Vector2(-sideInset, 0f);
        rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
        rect.anchoredPosition = new Vector2(0f, -yFromTop);
    }

    /// <summary>
    /// 親の高さのうち <paramref name="anchorBottom"/>〜1−<paramref name="anchorTopCut"/> を占める帯にする。
    /// 上下の割合で持つので、見出しの高さを変えても行の分け目がずれない。
    /// </summary>
    static void SetStretchedRow(
        RectTransform rect, float left, float right, float anchorBottom = 0f, float anchorTopCut = 0f)
    {
        rect.anchorMin = new Vector2(0f, anchorBottom);
        rect.anchorMax = new Vector2(1f, 1f - anchorTopCut);
        rect.offsetMin = new Vector2(left, 0f);
        rect.offsetMax = new Vector2(-right, 0f);
    }

    static void SetAnchored(
        RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
        Vector2 anchoredPosition, Vector2 size)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.sizeDelta = size;
        rect.anchoredPosition = anchoredPosition;
    }

    void CreateBorderBar(string barName, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        RectTransform bar = CreateChild(barName, _border);
        bar.anchorMin = anchorMin;
        bar.anchorMax = anchorMax;
        bar.offsetMin = offsetMin;
        bar.offsetMax = offsetMax;

        Image image = bar.gameObject.AddComponent<Image>();
        image.sprite = UiSolidSprite.Get();
        image.type = Image.Type.Simple;
        image.color = BackpackUiTheme.PopupBorder;
        image.raycastTarget = false;
    }

    static RectTransform CreateChild(string childName, RectTransform parent)
    {
        var go = new GameObject(childName, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    static TMP_Text CreateLabel(RectTransform parent, string labelName, float fontSize, Color color)
    {
        var go = new GameObject(labelName, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);

        var label = go.GetComponent<TextMeshProUGUI>();
        label.fontSize = fontSize;
        label.color = color;
        label.raycastTarget = false;
        label.richText = true;
        return label;
    }

    void ReparentToCanvasIfNeeded()
    {
        if (_rect == null || _canvas == null)
            return;

        RectTransform canvasRect = _canvas.transform as RectTransform;
        if (canvasRect == null || _rect.parent == canvasRect)
            return;

        _rect.SetParent(canvasRect, false);
    }

    void ResolveReferences()
    {
        if (_rect == null)
            _rect = transform as RectTransform;
        if (_canvas == null)
            _canvas = GetComponentInParent<Canvas>(true);

        if (backgroundImage == null)
            backgroundImage = GetComponent<Image>();

        if (useButton == null)
            useButton = FindChildComponent<Button>(transform, "ConsumeButton")
                ?? FindChildComponent<Button>(transform, "UseButton");
        if (equipButton == null)
            equipButton = FindChildComponent<Button>(transform, "EquipButton");
        if (dropButton == null)
            dropButton = FindChildComponent<Button>(transform, "DropButton");

        if (useLabel == null && useButton != null)
            useLabel = useButton.GetComponentInChildren<TMP_Text>(true);
        if (equipLabel == null && equipButton != null)
            equipLabel = equipButton.GetComponentInChildren<TMP_Text>(true);
        if (dropLabel == null && dropButton != null)
            dropLabel = dropButton.GetComponentInChildren<TMP_Text>(true);
    }

    void WireButtons()
    {
        if (useButton != null)
        {
            useButton.onClick.RemoveListener(OnUseClicked);
            useButton.onClick.AddListener(OnUseClicked);
        }

        if (dropButton != null)
        {
            dropButton.onClick.RemoveListener(OnDropClicked);
            dropButton.onClick.AddListener(OnDropClicked);
        }

        if (equipButton != null)
        {
            equipButton.onClick.RemoveListener(OnEquipClicked);
            equipButton.onClick.AddListener(OnEquipClicked);
        }
    }

    static Vector2 ResolveMenuScreenPosition(int slotIndex, Vector2 fallbackScreenPosition)
    {
        if (ItemBoxUI.instance == null)
            return fallbackScreenPosition;

        RectTransform slot = ItemBoxUI.instance.GetInventorySlotRectTransform(slotIndex);
        if (slot == null)
            return fallbackScreenPosition;

        Vector3[] corners = new Vector3[4];
        slot.GetWorldCorners(corners);
        // スロット右上をメニュー左上の基準にする（クリック座標は Canvas の pivot 差でずれやすい）
        return RectTransformUtility.WorldToScreenPoint(null, corners[2]);
    }

    void MoveTo(Vector2 screenPosition)
    {
        if (_rect == null || _canvas == null)
            return;

        ReparentToCanvasIfNeeded();

        RectTransform canvasRect = _canvas.transform as RectTransform;
        if (canvasRect == null)
            return;

        Camera cam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, screenPosition, cam, out Vector2 localPoint))
            return;

        Vector2 clamped = ClampInsideCanvas(canvasRect, localPoint);

        // アンカーは左上（anchorMin = anchorMax = (0,1)）なので、anchoredPosition は
        // **Canvas の左上を原点にした値**になる。ScreenPointToLocalPointInRectangle が
        // 返すのは Canvas 中心を原点にした座標なので、そのまま入れると
        // 常に画面の右下 4 分の 1 あたりへずれる。原点を移してから渡す。
        Rect area = canvasRect.rect;
        _rect.anchoredPosition = new Vector2(clamped.x - area.xMin, clamped.y - area.yMax);
    }

    /// <summary>
    /// 画面の外へはみ出さないように寄せる（Canvas 中心を原点にした座標で扱う）。
    /// 右端・下端の枠から開くと、以前はメニューの一部が画面外に出て押せなかった。
    /// 右にはみ出すなら左へ回し、下にはみ出すなら上へ持ち上げる。
    /// </summary>
    Vector2 ClampInsideCanvas(RectTransform canvasRect, Vector2 desired)
    {
        Rect area = canvasRect.rect;
        float width = _rect.sizeDelta.x;
        float height = _rect.sizeDelta.y;
        const float margin = 8f;

        float minX = area.xMin + margin;
        float maxX = Mathf.Max(minX, area.xMax - margin - width);
        float maxY = area.yMax - margin;
        float minY = Mathf.Min(maxY, area.yMin + margin + height);

        return new Vector2(Mathf.Clamp(desired.x, minX, maxX), Mathf.Clamp(desired.y, minY, maxY));
    }

    static T FindChildComponent<T>(Transform root, string childName) where T : Component
    {
        Transform t = FindChildRecursive(root, childName);
        return t != null ? t.GetComponent<T>() : null;
    }

    static Transform FindChildRecursive(Transform parent, string objectName)
    {
        if (parent == null || string.IsNullOrEmpty(objectName))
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
}
