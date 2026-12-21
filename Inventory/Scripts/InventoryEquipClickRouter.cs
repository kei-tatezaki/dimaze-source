using UnityEngine;

/// <summary>
/// 移動モード（InventoryMoveMode）中のクリック確定処理を一元化する。
/// インベントリ ⇔ 装備枠、装備枠 ⇔ 装備枠 のすべてをここで解決する。
///
/// 2026-10-08 マイクラ風:
/// - 入れ替えた物は手に残る（持ち物から掴んでいたとき。移動元の枠に入ったまま手に付いて見える）
/// - 同じ重なる品に置くと合流。入りきらない分は手に残る
/// - 置けない枠では赤く光るだけで、手の物はそのまま
/// - 右クリック（パッド Y）: 何も持っていなければ重なりの半分を掴む／持っていれば 1 つ置く
/// </summary>
public static class InventoryEquipClickRouter
{
    public enum Result
    {
        /// <summary>移動モードでない等、呼び出し側が従来処理を続けてよい。</summary>
        NotHandled,

        /// <summary>移動が成立した（移動モードは解除済み）。</summary>
        Success,

        /// <summary>移動モードは解除された（ソース再クリックによるキャンセル）。</summary>
        Cancelled,

        /// <summary>
        /// 移動不可。赤フラッシュを出すだけで、手の物はそのまま（2026-10-08 マイクラ風。
        /// 以前は選択を「今クリックした枠」へ付け替えていた。今は元の枠を押せば戻せるので詰まない）。
        /// <para>
        /// 以前はここで元の選択を維持していた。ホットバーへ武器を置こうとした時のように
        /// 「どこを押しても弾かれる」組み合わせだと、選択が外れず他の枠も選べない状態で
        /// 詰んでしまう。選択は常に最後にクリックした枠へ移る、という一本の規則に寄せる。
        /// </para>
        /// </summary>
        Rejected,
    }

    // ───────────────────────────────────────────────
    //  クリック先: インベントリスロット
    // ───────────────────────────────────────────────

    public static Result CommitToInventorySlot(int uiSlotIndex, RectTransform slotRect)
    {
        if (!TryBegin(out ItemBox box))
            return Result.NotHandled;

        switch (InventoryMoveMode.Kind)
        {
            case InventoryMoveMode.SourceKind.Inventory:
            {
                int source = InventoryMoveMode.SourceSlot;
                if (source == uiSlotIndex)
                    return Cancel();

                // 半分だけ持っている: 空き枠か同じ品へ、持っている数だけ置く
                if (InventoryMoveMode.HeldCount > 0)
                {
                    int held = InventoryMoveMode.HeldCount;
                    int moved = box.MovePartialStack(source, uiSlotIndex, held);
                    if (moved <= 0)
                        return RejectAtInventory(box, uiSlotIndex, slotRect);

                    ItemBoxUI.instance?.RefreshAllSlotsUI();
                    InventoryMoveMode.SetHeldCount(held - moved);   // 0 なら手が空になる
                    return Result.Success;
                }

                // 同じ重なる品: 合流（入りきらない分は手に残る）
                if (box.IsSamePlainStack(source, uiSlotIndex))
                {
                    int moved = box.MovePartialStack(source, uiSlotIndex, int.MaxValue);
                    if (moved <= 0)
                        return RejectAtInventory(box, uiSlotIndex, slotRect);
                    return Success();
                }

                return box.MoveUiSlotItem(source, uiSlotIndex)
                    ? Success()
                    : RejectAtInventory(box, uiSlotIndex, slotRect);
            }

            case InventoryMoveMode.SourceKind.Weapon:
                return box.UnequipWeaponToUiSlot(uiSlotIndex)
                    ? Success()
                    : RejectAtInventory(box, uiSlotIndex, slotRect);

            case InventoryMoveMode.SourceKind.ReserveWeapon:
                return box.UnequipReserveWeaponToUiSlot(uiSlotIndex)
                    ? Success()
                    : RejectAtInventory(box, uiSlotIndex, slotRect);

            case InventoryMoveMode.SourceKind.LeftHand:
                return box.UnequipLeftHandToUiSlot(uiSlotIndex)
                    ? Success()
                    : RejectAtInventory(box, uiSlotIndex, slotRect);

            case InventoryMoveMode.SourceKind.Body:
                return box.UnequipBodyToUiSlot(InventoryMoveMode.SourceBodySlot, uiSlotIndex)
                    ? Success()
                    : RejectAtInventory(box, uiSlotIndex, slotRect);

            default:
                return Result.NotHandled;
        }
    }

    // ───────────────────────────────────────────────
    //  クリック先: 武器枠
    // ───────────────────────────────────────────────

    public static Result CommitToWeaponSlot(RectTransform slotRect)
    {
        if (!TryBegin(out ItemBox box))
            return Result.NotHandled;

        if (InventoryMoveMode.IsPartialHold)
        {
            InventoryMoveMode.FlashInvalid(slotRect);
            return Result.Rejected;
        }

        switch (InventoryMoveMode.Kind)
        {
            case InventoryMoveMode.SourceKind.Inventory:
                return box.EquipWeaponFromUiSlotSwap(InventoryMoveMode.SourceSlot)
                    ? Success()
                    : RejectAtWeapon(box, slotRect);

            case InventoryMoveMode.SourceKind.Weapon:
                return Cancel();

            case InventoryMoveMode.SourceKind.ReserveWeapon:
                return box.SwapActiveAndReserveWeapon() ? Success() : RejectAtWeapon(box, slotRect);

            case InventoryMoveMode.SourceKind.LeftHand:
                return box.SwapWeaponAndLeftHand() ? Success() : RejectAtWeapon(box, slotRect);

            default:
                return RejectAtWeapon(box, slotRect);
        }
    }

    // ───────────────────────────────────────────────
    //  クリック先: 控え武器枠
    // ───────────────────────────────────────────────

    public static Result CommitToReserveWeaponSlot(RectTransform slotRect)
    {
        if (!TryBegin(out ItemBox box))
            return Result.NotHandled;

        if (InventoryMoveMode.IsPartialHold)
        {
            InventoryMoveMode.FlashInvalid(slotRect);
            return Result.Rejected;
        }

        switch (InventoryMoveMode.Kind)
        {
            case InventoryMoveMode.SourceKind.Inventory:
                return box.EquipReserveWeaponFromUiSlotSwap(InventoryMoveMode.SourceSlot)
                    ? Success()
                    : RejectAtReserveWeapon(box, slotRect);

            case InventoryMoveMode.SourceKind.ReserveWeapon:
                return Cancel();

            case InventoryMoveMode.SourceKind.Weapon:
                return box.SwapActiveAndReserveWeapon() ? Success() : RejectAtReserveWeapon(box, slotRect);

            default:
                return RejectAtReserveWeapon(box, slotRect);
        }
    }

    // ───────────────────────────────────────────────
    //  クリック先: 左手枠
    // ───────────────────────────────────────────────

    public static Result CommitToLeftHandSlot(RectTransform slotRect)
    {
        if (!TryBegin(out ItemBox box))
            return Result.NotHandled;

        if (InventoryMoveMode.IsPartialHold)
        {
            InventoryMoveMode.FlashInvalid(slotRect);
            return Result.Rejected;
        }

        switch (InventoryMoveMode.Kind)
        {
            case InventoryMoveMode.SourceKind.Inventory:
                return box.EquipLeftHandFromUiSlotSwap(InventoryMoveMode.SourceSlot)
                    ? Success()
                    : RejectAtLeftHand(box, slotRect);

            case InventoryMoveMode.SourceKind.LeftHand:
                return Cancel();

            case InventoryMoveMode.SourceKind.Weapon:
                return box.SwapWeaponAndLeftHand() ? Success() : RejectAtLeftHand(box, slotRect);

            default:
                return RejectAtLeftHand(box, slotRect);
        }
    }

    // ───────────────────────────────────────────────
    //  クリック先: 体装備枠
    // ───────────────────────────────────────────────

    public static Result CommitToBodySlot(int bodySlotIndex, RectTransform slotRect)
    {
        if (!TryBegin(out ItemBox box))
            return Result.NotHandled;

        if (InventoryMoveMode.IsPartialHold)
        {
            InventoryMoveMode.FlashInvalid(slotRect);
            return Result.Rejected;
        }

        switch (InventoryMoveMode.Kind)
        {
            case InventoryMoveMode.SourceKind.Inventory:
                return box.EquipBodyFromUiSlotSwap(InventoryMoveMode.SourceSlot, bodySlotIndex)
                    ? Success()
                    : RejectAtBody(box, bodySlotIndex, slotRect);

            case InventoryMoveMode.SourceKind.Body:
                if (InventoryMoveMode.SourceBodySlot == bodySlotIndex)
                    return Cancel();

                return box.SwapBodySlotsPreservingRaw(InventoryMoveMode.SourceBodySlot, bodySlotIndex)
                    ? Success()
                    : RejectAtBody(box, bodySlotIndex, slotRect);

            default:
                return RejectAtBody(box, bodySlotIndex, slotRect);
        }
    }

    // ───────────────────────────────────────────────
    //  ハイライト判定（移動先候補の可視化用）
    // ───────────────────────────────────────────────

    /// <summary>移動モード中、その装備枠が有効な移動先かどうか。</summary>
    public static bool IsValidWeaponTarget()
    {
        if (!TryBegin(out ItemBox box))
            return false;

        return InventoryMoveMode.Kind switch
        {
            InventoryMoveMode.SourceKind.Inventory => box.CanEquipUiSlotToWeapon(InventoryMoveMode.SourceSlot),
            InventoryMoveMode.SourceKind.LeftHand => box.CanSwapWeaponAndLeftHand(),
            InventoryMoveMode.SourceKind.ReserveWeapon => box.CanSwapActiveAndReserveWeapon(),
            _ => false,
        };
    }

    public static bool IsValidReserveWeaponTarget()
    {
        if (!TryBegin(out ItemBox box))
            return false;

        return InventoryMoveMode.Kind switch
        {
            InventoryMoveMode.SourceKind.Inventory => box.CanEquipUiSlotToReserveWeapon(InventoryMoveMode.SourceSlot),
            InventoryMoveMode.SourceKind.Weapon => box.CanSwapActiveAndReserveWeapon(),
            _ => false,
        };
    }

    public static bool IsValidLeftHandTarget()
    {
        if (!TryBegin(out ItemBox box))
            return false;

        return InventoryMoveMode.Kind switch
        {
            InventoryMoveMode.SourceKind.Inventory => box.CanEquipUiSlotToLeftHand(InventoryMoveMode.SourceSlot),
            InventoryMoveMode.SourceKind.Weapon => box.CanSwapWeaponAndLeftHand(),
            _ => false,
        };
    }

    public static bool IsValidBodyTarget(int bodySlotIndex)
    {
        if (!TryBegin(out ItemBox box))
            return false;

        return InventoryMoveMode.Kind switch
        {
            InventoryMoveMode.SourceKind.Inventory =>
                box.CanEquipUiSlotToBody(InventoryMoveMode.SourceSlot, bodySlotIndex),
            InventoryMoveMode.SourceKind.Body =>
                InventoryMoveMode.SourceBodySlot != bodySlotIndex,
            _ => false,
        };
    }

    // ───────────────────────────────────────────────
    //  内部
    // ───────────────────────────────────────────────

    static bool TryBegin(out ItemBox box)
    {
        box = ItemBox.instance;
        return box != null
            && ItemBoxUI.AllowsInventoryItemManipulation
            && InventoryMoveMode.IsActive;
    }

    /// <summary>
    /// 移動が成立した。持ち物から丸ごと掴んでいて、移動元に何か残った（入れ替え・合流の残り）なら、
    /// それを手に持ったままにする（マイクラと同じ）。装備枠から掴んでいたときは手を空にする。
    /// </summary>
    static Result Success()
    {
        InventoryMoveMode.SourceKind kind = InventoryMoveMode.Kind;
        int source = InventoryMoveMode.SourceSlot;
        RectTransform sourceRect = InventoryMoveMode.SourceRect;

        InventoryMoveMode.Cancel();
        ItemBoxUI.instance?.RefreshAllSlotsUI();

        ItemBox box = ItemBox.instance;
        if (kind == InventoryMoveMode.SourceKind.Inventory && box != null && sourceRect != null
            && source >= 0 && !string.IsNullOrEmpty(box.GetUiSlotItemId(source)))
            InventoryMoveMode.BeginFromInventory(source, sourceRect);

        return Result.Success;
    }

    // ───────────────────────────────────────────────
    //  右クリック（パッド Y）
    // ───────────────────────────────────────────────

    /// <summary>
    /// 持ち物の枠を右クリック。何も持っていなければ重なりの半分（多いほう）を掴む。
    /// 重なる品を持っていれば 1 つだけ置く。どちらにも当たらなければ false（呼び出し側がメニューを出す）。
    /// </summary>
    public static bool RightClickInventorySlot(int uiSlotIndex, RectTransform slotRect)
    {
        ItemBox box = ItemBox.instance;
        if (box == null || !ItemBoxUI.AllowsInventoryItemManipulation || uiSlotIndex < 0)
            return false;

        if (InventoryMoveMode.IsActive)
        {
            if (InventoryMoveMode.Kind != InventoryMoveMode.SourceKind.Inventory)
                return false;

            int source = InventoryMoveMode.SourceSlot;
            if (!box.TryGetPlainStack(source, out _, out int total, out _))
                return false;   // 重ならない品は左クリックと同じ扱いにさせる

            if (source == uiSlotIndex)
                return true;    // 元の枠では何もしない

            int held = InventoryMoveMode.HeldCount > 0 ? InventoryMoveMode.HeldCount : total;
            if (box.MovePartialStack(source, uiSlotIndex, 1) <= 0)
            {
                InventoryMoveMode.FlashInvalid(slotRect);
                return true;
            }

            ItemBoxUI.instance?.RefreshAllSlotsUI();
            int left = held - 1;
            if (left <= 0)
                InventoryMoveMode.Cancel();
            else if (InventoryMoveMode.HeldCount > 0 || left < total - 1)
                InventoryMoveMode.SetHeldCount(left);
            // 丸ごと持っていたなら、元の枠の残り＝手の物なので -1 のまま
            return true;
        }

        if (!box.TryGetPlainStack(uiSlotIndex, out _, out int count, out _) || count < 2)
            return false;

        InventoryMoveMode.BeginFromInventory(uiSlotIndex, slotRect, (count + 1) / 2);
        return true;
    }

    static Result Cancel()
    {
        InventoryMoveMode.Cancel();
        return Result.Cancelled;
    }

    /// <summary>
    /// 移動不可だったとき。赤フラッシュを出したあと、選択を「今クリックした枠」へ付け替える。
    /// 中身が無い枠なら選択は解除する。これで選択が外れず詰む状態が起きない。
    /// </summary>
    static Result RejectAtInventory(ItemBox box, int uiSlotIndex, RectTransform slotRect)
    {
        // マイクラと同じく、置けない枠では赤く光るだけ。手の物はそのまま（元の枠を押せば戻せる）
        InventoryMoveMode.FlashInvalid(slotRect);
        return Result.Rejected;
    }

    static Result RejectAtWeapon(ItemBox box, RectTransform slotRect)
    {
        // マイクラと同じく、置けない枠では赤く光るだけ。手の物はそのまま（元の枠を押せば戻せる）
        InventoryMoveMode.FlashInvalid(slotRect);
        return Result.Rejected;
    }

    static Result RejectAtReserveWeapon(ItemBox box, RectTransform slotRect)
    {
        // マイクラと同じく、置けない枠では赤く光るだけ。手の物はそのまま（元の枠を押せば戻せる）
        InventoryMoveMode.FlashInvalid(slotRect);
        return Result.Rejected;
    }

    static Result RejectAtLeftHand(ItemBox box, RectTransform slotRect)
    {
        // マイクラと同じく、置けない枠では赤く光るだけ。手の物はそのまま（元の枠を押せば戻せる）
        InventoryMoveMode.FlashInvalid(slotRect);
        return Result.Rejected;
    }

    static Result RejectAtBody(ItemBox box, int bodySlotIndex, RectTransform slotRect)
    {
        // マイクラと同じく、置けない枠では赤く光るだけ。手の物はそのまま（元の枠を押せば戻せる）
        InventoryMoveMode.FlashInvalid(slotRect);
        return Result.Rejected;
    }
}
