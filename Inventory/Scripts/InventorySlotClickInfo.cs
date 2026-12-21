using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Slot0〜 のクリック／パッド選択／キーマウホバーで ItemBoxUI に情報表示を要求する。
/// </summary>
public class InventorySlotClickInfo : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerEnterHandler, ISelectHandler, ISubmitHandler
{
    const float DoubleClickWindowSeconds = 0.35f;

    public int slotIndex = -1;

    float _lastClickUnscaledTime = -10f;

    void Awake()
    {
        var slotUi = GetComponent<ItemSlotUI>();
        if (slotUi != null)
            slotIndex = slotUi.ResolvedSlotIndex;

        // 左右クリックの判定を IPointerClickHandler に集約する。
    }

    public void Setup(ItemBoxUI owner, int index)
    {
        slotIndex = index;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData == null || eventData.dragging)
            return;

        if (eventData.button != PointerEventData.InputButton.Right)
            return;

        // 売却中の右クリックは何もしない。売る品を選ぶのは左クリック。
        // ここでコンテキストメニュー（使う・捨てる）を開かせると、取引の最中に
        // 売ろうとしている品を捨てられてしまう。ShowInventorySlotContextMenu 側でも
        // 取引レイアウト中は弾いているが、押した感触を返さないほうが紛れが無い。
        if (IsGuildShopSellOpen())
        {
            eventData.Use();
            return;
        }

        if (!TryRightClickHold())
            ItemBoxUI.instance?.ShowInventorySlotContextMenu(slotIndex, eventData.position);

        eventData.Use();
    }

    /// <summary>
    /// マイクラ風の右クリック（パッド Y も同じ）: 半分掴む／1 つ置く。
    /// どちらにも当たらなかったら false（呼び出し側が「使う・捨てる」のメニューを出す）。
    /// </summary>
    public bool TryRightClickHold()
    {
        if (slotIndex < 0 || ItemBox.instance == null || !ItemBox.instance.IsUiSlotUnlocked(slotIndex))
            return false;

        if (!InventoryEquipClickRouter.RightClickInventorySlot(slotIndex, transform as RectTransform))
        {
            // 重ならない品を持って右クリック → 左クリックと同じ（置く・入れ替える）
            if (InventoryMoveMode.IsActive)
            {
                OnClick();
                return true;
            }
            return false;
        }

        ItemBoxUI.instance?.ShowInventorySlotInfo(slotIndex);
        return true;
    }

    static bool IsGuildShopSellOpen()
    {
        GuildShopSellPanelUI sellPanel = GuildShopSellPanelUI.Instance;
        return sellPanel != null && sellPanel.IsOpen;
    }

    /// <summary>
    /// 売却中のスロット選択。**左クリック（とパッドの決定）で選ぶ。**
    ///
    /// <para>
    /// もとは右クリックだった。ゲーム中の他の場面で右クリックを操作に使っていないので、
    /// ここだけ右で選ばせるのは覚え直しになる。持ち物の枠は普段から左クリックで触る場所なので、
    /// 「売る品を選ぶ」も同じ手に寄せる。
    /// </para>
    ///
    /// <para>
    /// 売却パネルが開いている間は<b>掴んだ時点で true を返して以降の処理を止める</b>。
    /// 選ぶのと同時に移動モードが始まると、売る操作と並べ替え操作が同じクリックに乗ってしまう。
    /// （取引中は <see cref="ItemBoxUI.AllowsInventoryItemManipulation"/> が false なので
    /// 実際には移動へ進まないが、ここで止めるほうが意図がはっきりする。）
    /// </para>
    /// </summary>
    public static bool TryHandleGuildShopSellClick(int slotIndex)
    {
        if (slotIndex < 0 || !IsGuildShopSellOpen())
            return false;

        // 何を売ろうとしているのかは情報欄で確かめる。選んでから見るのでは遅い。
        ItemBoxUI.instance?.ShowInventorySlotInfo(slotIndex);
        GuildShopSellPanelUI.Instance.ToggleSlotCheck(slotIndex);
        return true;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData != null && eventData.dragging)
            return;
        if (eventData != null && eventData.button == PointerEventData.InputButton.Right)
            return;

        if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
            return;

        OnClick();
    }

    public void OnClick()
    {
        if (slotIndex < 0)
            return;

        var box = ItemBox.instance;
        if (box != null && !box.IsUiSlotUnlocked(slotIndex))
            return;

        var owner = ItemBoxUI.instance;
        if (owner == null)
            return;

        // 売却中は左クリックが「売る品を選ぶ」になる。移動・装備より先に見る。
        if (TryHandleGuildShopSellClick(slotIndex))
            return;

        float now = Time.unscaledTime;
        bool allowManip = ItemBoxUI.AllowsInventoryItemManipulation;
        var slotRect = transform as RectTransform;

        // ===== 移動モード中 =====
        if (allowManip && box != null && InventoryMoveMode.IsActive)
        {
            // インベントリのソースを再クリック：ダブルクリックなら装備/習得
            if (InventoryMoveMode.IsFromInventory
                && InventoryMoveMode.SourceSlot == slotIndex
                && now - _lastClickUnscaledTime <= DoubleClickWindowSeconds
                && (TryEquipWeapon() || TryUseSkillBook()))
            {
                InventoryMoveMode.Cancel();
                return;
            }

            _lastClickUnscaledTime = now;

            // インベントリ間の移動も、装備枠からの解除もルーターに委譲する。
            // Rejected のときもルーター側で選択を「今クリックした枠」へ付け替えている
            // （中身が無ければ解除）ので、ここでは常に情報欄を今の枠に合わせる。
            InventoryEquipClickRouter.CommitToInventorySlot(slotIndex, slotRect);

            owner.ShowInventorySlotInfo(slotIndex);
            return;
        }

        // ===== 移動モードでない =====
        // 既存のダブルクリック装備/スキル習得（空スロットや操作不可時のフォールバック）
        if (allowManip && now - _lastClickUnscaledTime <= DoubleClickWindowSeconds)
        {
            if (TryEquipWeapon() || TryUseSkillBook())
                return;
        }

        _lastClickUnscaledTime = now;

        // アイテムが入っていれば移動モードを開始（ソースをハイライト）
        if (allowManip && box != null && !string.IsNullOrEmpty(box.GetUiSlotItemId(slotIndex)))
        {
            InventoryMoveMode.BeginFromInventory(slotIndex, slotRect);
            owner.ShowInventorySlotInfo(slotIndex);
            return;
        }

        owner.ShowInventorySlotInfo(slotIndex);
    }

    /// <summary>パッドの決定ボタン。マウス左クリックと同じ経路に流す。</summary>
    public void OnSubmit(BaseEventData eventData) => OnClick();

    public void OnSelect(BaseEventData eventData) => ShowSlotInfoIfAllowed();

    public void OnPointerEnter(PointerEventData eventData)
    {
        // キーマウはカーソル位置で「今ここ」を更新。パッド Selection は EventSystem 側に任せる。
        if (InputDevicePreference.UsesGamepadInput() && UiInputMode.IsSelectionMode)
            return;

        ShowSlotInfoIfAllowed();
    }

    void ShowSlotInfoIfAllowed()
    {
        if (slotIndex < 0)
            return;

        if (ItemBox.instance != null && !ItemBox.instance.IsUiSlotUnlocked(slotIndex))
            return;

        ItemBoxUI.instance?.ShowInventorySlotInfo(slotIndex);
    }

    bool TryEquipWeapon()
    {
        if (ItemBox.instance == null || slotIndex < 0)
            return false;

        string id = ItemBox.instance.GetUiSlotItemId(slotIndex);
        if (string.IsNullOrEmpty(id))
            return false;

        ItemData data = ItemBox.instance.GetItemData(id);
        if (data == null || !data.IsWeapon)
            return false;

        if (!ItemBox.instance.EquipWeaponFromInventory(slotIndex))
            return false;

        if (ItemBoxUI.instance != null)
            ItemBoxUI.instance.RefreshAllSlotsUI();

        return true;
    }

    bool TryUseSkillBook()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return false;

        PlayerSkillRegistry registry = player.GetComponent<PlayerSkillRegistry>();
        if (registry == null)
            return false;

        if (!registry.TryLearnFromInventorySlot(slotIndex))
            return false;

        if (ItemBoxUI.instance != null)
            ItemBoxUI.instance.RefreshAllSlotsUI();

        return true;
    }
}

