using System;

/// <summary>
/// UI パネルの優先度スタック。数値が大きいほど上位。
/// 上位パネル表示中は下位パネルを開けない。空のときだけワールドインタラクト（E）が有効。
/// </summary>
public static class UiPanelStack
{
    public enum Layer
    {
        None = 0,
        /// <summary>InteractionList はスタックに載せない。Gameplay 時のみ表示。</summary>
        Interaction = 1,
        Inventory = 10,
        GuildOverlay = 20,
        Dialogue = 30,
        SystemMenu = 40,
        /// <summary>奪取スキルの入れ替え選択中。ESC メニューより上位で割り込み不可。</summary>
        SkillSwap = 45,
        /// <summary>ゲームオーバー演出中。最上位で、他のパネルを一切開かせない。</summary>
        GameOver = 50,
    }

    static int inventoryDepth;
    static int guildOverlayDepth;
    static int dialogueDepth;
    static int systemMenuDepth;
    static int skillSwapDepth;
    static int gameOverDepth;

    public static event Action Changed;

    public static Layer TopOpenLayer
    {
        get
        {
            if (gameOverDepth > 0)
                return Layer.GameOver;
            if (skillSwapDepth > 0)
                return Layer.SkillSwap;
            if (systemMenuDepth > 0)
                return Layer.SystemMenu;
            if (dialogueDepth > 0)
                return Layer.Dialogue;
            if (guildOverlayDepth > 0)
                return Layer.GuildOverlay;
            if (inventoryDepth > 0)
                return Layer.Inventory;
            return Layer.None;
        }
    }

    public static bool IsEmpty => TopOpenLayer == Layer.None;

    public static bool AllowsWorldInteraction => IsEmpty;

    public static bool RequiresMenuCursor =>
        inventoryDepth > 0 || dialogueDepth > 0 || systemMenuDepth > 0 || guildOverlayDepth > 0
        || skillSwapDepth > 0 || gameOverDepth > 0;

    /// <summary>同一 Canvas 内でパネルを描画・クリック判定の最前面へ。</summary>
    public static void BringPanelToFront(UnityEngine.GameObject panelRoot)
    {
        if (panelRoot == null)
            return;

        panelRoot.transform.SetAsLastSibling();
    }

    public static bool IsLayerOpen(Layer layer) => GetDepth(layer) > 0;

    public static bool CanOpen(Layer layer)
    {
        if (layer == Layer.None || layer == Layer.Interaction)
            return false;

        // 演出中・ロード中は開かせない。例外（GameOver / SkillSwap）は UiPanelBlockState 側で判断する。
        if (UiPanelBlockState.Blocks(layer))
            return false;

        if (GetDepth(layer) > 0)
            return true;

        return (int)layer > (int)TopOpenLayer;
    }

    public static bool TryPush(Layer layer)
    {
        if (layer == Layer.None || layer == Layer.Interaction)
            return false;

        if (GetDepth(layer) > 0)
            return true;

        if (!CanOpen(layer))
            return false;

        SetDepth(layer, GetDepth(layer) + 1);
        NotifyChanged();
        return true;
    }

    public static void Pop(Layer layer)
    {
        if (layer == Layer.None || layer == Layer.Interaction)
            return;

        int depth = GetDepth(layer);
        if (depth <= 0)
            return;

        SetDepth(layer, depth - 1);
        NotifyChanged();
    }

    /// <summary>パネル破棄時など。Pop と同じだが意図を明示する。</summary>
    public static void ReleaseLayer(Layer layer) => Pop(layer);

    public static void ForceClearAll()
    {
        inventoryDepth = 0;
        guildOverlayDepth = 0;
        dialogueDepth = 0;
        systemMenuDepth = 0;
        skillSwapDepth = 0;
        gameOverDepth = 0;
        NotifyChanged();
    }

    /// <summary>Additive シーン切替時。Persistent Canvas 上の UI を閉じてスタックを空にする。</summary>
    public static void ResetForSceneTransition()
    {
        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        shop?.CloseAllPanels();

        if (ItemBoxUI.IsInventoryOpen && ItemBoxUI.instance != null)
            ItemBoxUI.instance.CloseInventory();

        SystemMenuOverlay.CloseIfOpen();
        PlayerInputModeState.SetDialogueOpen(false);
        ForceClearAll();
    }

    public static PlayerInputModeState.Mode GetInputMode()
    {
        switch (TopOpenLayer)
        {
            // ゲームオーバー・スキル入れ替え中はゲームプレイ入力を止めたいだけなので SystemMenu と同じ扱いでよい。
            case Layer.GameOver:
            case Layer.SkillSwap:
            case Layer.SystemMenu:
                return PlayerInputModeState.Mode.SystemMenu;
            case Layer.Dialogue:
                return PlayerInputModeState.Mode.Dialogue;
            case Layer.GuildOverlay:
                return PlayerInputModeState.Mode.GuildSettlement;
            case Layer.Inventory:
                return PlayerInputModeState.Mode.Inventory;
            default:
                return PlayerInputModeState.Mode.Gameplay;
        }
    }

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        inventoryDepth = 0;
        guildOverlayDepth = 0;
        dialogueDepth = 0;
        systemMenuDepth = 0;
        skillSwapDepth = 0;
        gameOverDepth = 0;
    }

    static int GetDepth(Layer layer)
    {
        switch (layer)
        {
            case Layer.Inventory:
                return inventoryDepth;
            case Layer.GuildOverlay:
                return guildOverlayDepth;
            case Layer.Dialogue:
                return dialogueDepth;
            case Layer.SystemMenu:
                return systemMenuDepth;
            case Layer.SkillSwap:
                return skillSwapDepth;
            case Layer.GameOver:
                return gameOverDepth;
            default:
                return 0;
        }
    }

    static void SetDepth(Layer layer, int value)
    {
        switch (layer)
        {
            case Layer.Inventory:
                inventoryDepth = value;
                break;
            case Layer.GuildOverlay:
                guildOverlayDepth = value;
                break;
            case Layer.Dialogue:
                dialogueDepth = value;
                break;
            case Layer.SystemMenu:
                systemMenuDepth = value;
                break;
            case Layer.SkillSwap:
                skillSwapDepth = value;
                break;
            case Layer.GameOver:
                gameOverDepth = value;
                break;
        }
    }

    static void NotifyChanged() => Changed?.Invoke();
}
