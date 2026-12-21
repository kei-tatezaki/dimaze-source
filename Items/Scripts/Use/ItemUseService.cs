using UnityEngine;

/// <summary>インベントリ右クリック「使用」の入口。</summary>
public static class ItemUseService
{
    public static bool TryUseFromHotbarSlot(int hotbarIndex, out string failReason) =>
        TryUseFromUiSlot(ItemBoxUiSlots.HotbarToUiIndex(hotbarIndex), out failReason);

    public static bool TryUseFromInventorySlot(int uiSlotIndex, out string failReason) =>
        TryUseFromUiSlot(uiSlotIndex, out failReason);

    public static bool TryUseFromUiSlot(int uiSlotIndex, out string failReason)
    {
        failReason = null;

        if (ItemUsePresentationRunner.IsPlaying)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        // 攻撃中・ダウン中・演出中などは使わせない（ホットバー・持ち物の右クリックの両方がここを通る）。
        PlayerGameplayGates.BodyActionBlock block = PlayerGameplayGates.GetBodyActionBlock();
        if (block != PlayerGameplayGates.BodyActionBlock.None)
        {
            string reasonKey = PlayerGameplayGates.GetBodyActionBlockReasonKey(block);
            failReason = reasonKey != null ? GameStrings.Get(reasonKey) : null;
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            failReason = GameStrings.Get("error.no_itembox");
            return false;
        }

        uiSlotIndex = box.ResolveUiContextSlot(uiSlotIndex);
        if (uiSlotIndex < 0)
        {
            failReason = GameStrings.Get("error.empty_slot");
            return false;
        }

        string itemId = box.GetUiSlotItemId(uiSlotIndex);
        ItemData data = box.GetItemData(itemId);
        if (data == null || !HasUsePipeline(data))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        ItemUseContext context = new(data, player.transform, uiSlotIndex, box);
        if (!CanExecuteAll(data, in context, out failReason))
            return false;

        if (data.useCastKind == ItemUseCastKind.ChanneledPlayer)
            return TryBeginChanneledUse(data, in context, out failReason);

        if (data.usePresentation != null && data.usePresentation.Steps.Length > 0)
        {
            ItemUsePresentationPlayer.Play(
                data.usePresentation,
                player.transform,
                () => CompleteUse(data, in context));
            return true;
        }

        return CompleteUse(data, in context, out failReason);
    }

    public static bool HasUsePipeline(ItemData data)
    {
        if (data == null)
            return false;

        if (data.useEffects != null && data.useEffects.Length > 0)
            return true;

        return data.IsReturnScroll;
    }

    static bool TryBeginChanneledUse(ItemData data, in ItemUseContext context, out string failReason)
    {
        failReason = null;

        if (!TryConsumeOne(in context))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        if (data.usePresentation == null || data.usePresentation.Steps.Length == 0)
        {
            ExecuteEffectsOnly(data, context);
            return true;
        }

        ItemUseContext effectContext = context;
        ItemUsePresentationPlayer.PlayChanneled(
            data.usePresentation,
            context.User,
            interruptOnKnockback: true,
            onComplete: () => ExecuteEffectsOnly(data, effectContext),
            onCancelled: null);
        return true;
    }

    static bool TryConsumeOne(in ItemUseContext context)
    {
        if (!context.ItemBox.TryRemoveOneFromUiSlot(context.InventorySlotIndex))
            return false;

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        return true;
    }

    /// <summary>魔法の杭（MagicStakeSettings.infiniteStakes）なら、投げても減らさない。</summary>
    static bool IsInfiniteMagicStake(ItemData data)
    {
        if (data == null || data != MagicStakeBootstrap.StakeItem)
            return false;
        var set = MagicStakeSettings.Get();
        return set != null && set.infiniteStakes;
    }

    static void ExecuteEffectsOnly(ItemData data, ItemUseContext context)
    {
        // 使えなかった理由は画面に出さない（プレイを遮る大きな通知になっていたため 2026-09-24 撤去）。
        ExecuteAll(data, in context, out _);
    }

    static bool CompleteUse(ItemData data, in ItemUseContext context, out string failReason)
    {
        failReason = null;
        if (!ExecuteAll(data, in context, out failReason))
            return false;

        if (IsInfiniteMagicStake(data))
            return true;   // 魔法の杭は減らない（2026-11-10）
        if (!TryConsumeOne(in context))
            Debug.LogWarning("[ItemUseService] 効果成功後の消費に失敗しました。", context.ItemBox);

        return true;
    }

    static void CompleteUse(ItemData data, in ItemUseContext context)
    {
        // 使えなかった理由は画面に出さない（2026-09-24 撤去）。
        CompleteUse(data, in context, out _);
    }

    static bool CanExecuteAll(ItemData data, in ItemUseContext context, out string failReason)
    {
        if (data.useEffects != null && data.useEffects.Length > 0)
        {
            for (int i = 0; i < data.useEffects.Length; i++)
            {
                ItemUseEffect effect = data.useEffects[i];
                if (effect == null)
                    continue;

                if (!effect.CanExecute(in context, out failReason))
                    return false;
            }

            failReason = null;
            return true;
        }

        if (data.IsReturnScroll)
            return ReturnHomeItemUseLogic.CanExecute(data, out failReason);

        failReason = GameStrings.Get("error.cannot_use_item");
        return false;
    }

    /// <summary>
    /// 効果を実行し、成立したときだけ使用音を鳴らす。
    ///
    /// 音は「効果が通った」ことの返事なので、ここ一箇所に置く。
    /// 各 Effect が自前で鳴らすと、効果を 2 つ刺したアイテムで音が二重になる。
    /// </summary>
    static bool ExecuteAll(ItemData data, in ItemUseContext context, out string failReason)
    {
        Transform user = context.User;
        if (!ExecuteAllCore(data, in context, out failReason))
            return false;

        ItemUseSfx.Play(data, user);
        return true;
    }

    static bool ExecuteAllCore(ItemData data, in ItemUseContext context, out string failReason)
    {
        if (data.useEffects != null && data.useEffects.Length > 0)
        {
            for (int i = 0; i < data.useEffects.Length; i++)
            {
                ItemUseEffect effect = data.useEffects[i];
                if (effect == null)
                    continue;

                if (!effect.Execute(in context, out failReason))
                    return false;
            }

            failReason = null;
            return true;
        }

        if (data.IsReturnScroll)
            return ReturnHomeItemUseLogic.Execute(data, out failReason);

        failReason = GameStrings.Get("error.cannot_use_item");
        return false;
    }
}
