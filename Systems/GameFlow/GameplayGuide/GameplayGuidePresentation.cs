using System.Collections;
using UnityEngine;

/// <summary>
/// ゲーム案内演出中の操作ロック（PlayerOperationPanel 非表示・移動/視点/バックパック不可・カーソル非表示）。
/// ESC システムメニュー中だけカーソル表示。
/// </summary>
public static class GameplayGuidePresentation
{
    static GameObject playerOperationPanel;
    /// <summary>開き直しを諦めるまでの秒数。演出が長引いても永久に待たない。</summary>
    const float RestoreTimeoutSeconds = 2f;

    static bool inventoryWasOpen;
    static bool playerOperationPanelWasActive;
    static bool playerOperationPanelCaptured;

    public static bool IsLocked { get; private set; }

    public static void BeginLock()
    {
        if (IsLocked)
            return;

        IsLocked = true;
        CaptureAndHidePlayerOperationPanel();
        CloseBlockingPanels();
        PlayerInputModeState.SetGameplayGuideBlock(true);
        UiCursorPolicy.SetGameplayGuidePresentationSuppressed(true);
        UiCursorPolicy.ApplyForCurrentMode();
    }

    public static void EndLock()
    {
        if (!IsLocked)
            return;

        IsLocked = false;
        RestorePlayerOperationPanel();
        PlayerInputModeState.SetGameplayGuideBlock(false);
        UiCursorPolicy.SetGameplayGuidePresentationSuppressed(false);
        UiCursorPolicy.ApplyForCurrentMode();
    }

    static void CaptureAndHidePlayerOperationPanel()
    {
        if (!TryResolvePlayerOperationPanel())
            return;

        playerOperationPanelWasActive = playerOperationPanel.activeSelf;
        playerOperationPanelCaptured = true;
        playerOperationPanel.SetActive(false);
    }

    static void RestorePlayerOperationPanel()
    {
        if (!playerOperationPanelCaptured || playerOperationPanel == null)
            return;

        playerOperationPanel.SetActive(playerOperationPanelWasActive);
        playerOperationPanelCaptured = false;
        playerOperationPanel = null;
    }

    static bool TryResolvePlayerOperationPanel()
    {
        if (playerOperationPanel != null)
            return true;

        Transform mainCanvas = MainCanvasUtility.Find(includeInactive: true)?.transform;
        if (mainCanvas == null)
            return false;

        Transform panel = MainCanvasUtility.FindChild(mainCanvas, "PlayerOperationPanel");
        if (panel == null)
            return false;

        playerOperationPanel = panel.gameObject;
        return true;
    }

    /// <summary>
    /// 閉じたバックパックを開き直す。カードを全部読み終えたあとに <see cref="GameplayGuideDirector"/> が呼ぶ。
    ///
    /// 持ち替えの案内は「バックパックを開いた瞬間」に出る。カードを出すために一度閉じるので、
    /// 読み終えて何も戻さないと、開いたはずの持ち物が消えたように見える。
    ///
    /// <see cref="EndLock"/> の中では開けない。<see cref="UiPanelBlockState"/> は
    /// <see cref="GameplayGuideDirector.IsPlaying"/> の間パネルを開かせず、EndLock は
    /// カード 1 枚ごとに再生ループの内側で呼ばれるため、その場で開こうとすると黙って弾かれる。
    /// </summary>
    public static void RequestInventoryRestore(MonoBehaviour host)
    {
        if (!inventoryWasOpen)
            return;

        inventoryWasOpen = false;
        if (host != null && host.isActiveAndEnabled)
        {
            host.StartCoroutine(CoRestoreInventory());
            return;
        }

        OpenInventoryIfClosed();
    }

    static IEnumerator CoRestoreInventory()
    {
        // 開けるようになるまで待つ。待ちきれないときは諦める
        // （閉じたままより、意図せず開くほうが厄介なので）。
        float deadline = Time.unscaledTime + RestoreTimeoutSeconds;
        while (UiPanelBlockState.IsBlocked && Time.unscaledTime < deadline)
            yield return null;

        if (!UiPanelBlockState.IsBlocked)
            OpenInventoryIfClosed();
    }

    static void OpenInventoryIfClosed()
    {
        ItemBoxUI ui = ItemBoxUI.ResolveInstance();
        if (ui != null && !ItemBoxUI.IsInventoryOpen)
            ui.OpenInventory();
    }

    static void CloseBlockingPanels()
    {
        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        shop?.CloseAllPanels();

        GuildCompanionBoardPanelUI boardUi =
            UnityEngine.Object.FindFirstObjectByType<GuildCompanionBoardPanelUI>(FindObjectsInactive.Include);
        if (boardUi != null && boardUi.IsOpen)
            boardUi.ClosePanel();

        // 開いていたことを覚えてから閉じる。カードが 2 枚続くと BeginLock も 2 回来るので、
        // 2 枚目で「もう閉じている」を書き込んで記憶を消さないよう、立てるだけにする。
        if (ItemBoxUI.IsInventoryOpen)
        {
            inventoryWasOpen = true;
            if (ItemBoxUI.instance != null)
                ItemBoxUI.instance.CloseInventory();
        }
    }
}
