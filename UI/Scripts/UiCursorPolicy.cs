using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Moveモード（自由移動）: Cursor0 を画面中央に固定。
/// UI 操作時: Cursor0 がマウスに追従。
/// ゲームパッド: メニュー時のみ CustomUiCursor（Moveモードでは中央固定）。
/// </summary>
public static class UiCursorPolicy
{
    static bool gameplayGuidePresentationSuppress;

    public static bool IsGameplayGuidePresentationActive => gameplayGuidePresentationSuppress;

    /// <summary>
    /// カーソルを隠す時間。ゲーム案内演出と、演出カメラ中（起き上がり・ポータル到着・ボス登場など）。
    /// 演出中は移動モードではないので、以前はキーマウだと「UI 操作モード」扱いになり、
    /// 照準の◇がマウスの位置（画面の端など）に出ていた（2026-10-26）。
    /// メニュー・ゲームオーバー等のパネルが開いていれば出す。
    /// </summary>
    public static bool IsCursorSuppressed =>
        (gameplayGuidePresentationSuppress || PlayerInputModeState.IsCinematicBlockActive)
        && !ShouldUseMenuCursor();

    public static bool IsTitleSceneActive()
    {
        Scene scene = SceneManager.GetActiveScene();
        return scene.IsValid() && scene.name == TitleSceneIntent.TitleScene;
    }

    public static bool ShouldUseMenuCursor()
    {
        if (IsTitleSceneActive())
            return true;

        if (UiPanelStack.RequiresMenuCursor)
            return true;

        return false;
    }

    /// <summary>Moveモード: 自由に動ける状態。カーソル（Cursor0）は画面中央に固定。</summary>
    public static bool IsMoveMode =>
        !IsCursorSuppressed
        && !ShouldUseMenuCursor()
        && PlayerInputModeState.AllowsCharacterMove;

    public static void ApplyForCurrentMode()
    {
        ApplyKeyboardMouseCursor(ShouldUseMenuCursor());
    }

    public static void ApplyMenuCursor() =>
        ApplyForCurrentMode();

    public static void ApplyGameplayCursorIfAllowed() =>
        ApplyForCurrentMode();

    /// <summary>ゲーム案内演出中は CustomUiCursor / OS カーソルを隠す（システムメニュー中は除く）。</summary>
    public static void SetGameplayGuidePresentationSuppressed(bool suppressed)
    {
        if (gameplayGuidePresentationSuppress == suppressed)
            return;

        gameplayGuidePresentationSuppress = suppressed;
        ApplyForCurrentMode();
    }

    /// <summary>ロード画面など、明示的に UI 操作モードへ。</summary>
    public static void ApplyKeyboardMouseCursor(bool menuMode)
    {
        ApplyKeyboardMouseCursorInternal(menuMode);
        UiInputMode.ApplyForCurrentContext();
    }

    static void ApplyKeyboardMouseCursorInternal(bool menuMode)
    {
        if (IsCursorSuppressed)
        {
            CustomUiCursor.Instance?.SetActiveForKeyboardMouse(false, false);
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
            return;
        }

        bool moveMode = IsMoveMode;
        CustomUiCursor cursor = CustomUiCursor.EnsureInstance();
        if (cursor == null)
        {
            CustomUiCursor.Instance?.SetActiveForKeyboardMouse(false, false);
            Cursor.visible = !moveMode;
            Cursor.lockState = moveMode ? CursorLockMode.Locked : CursorLockMode.None;
            return;
        }

        if (InputDevicePreference.UsesGamepadInput())
        {
            if (moveMode || menuMode)
            {
                cursor.SetActiveForKeyboardMouse(true, uiInteractionMode: !moveMode);
                Cursor.visible = false;
                Cursor.lockState = moveMode ? CursorLockMode.Locked : CursorLockMode.None;
                return;
            }

            cursor.SetActiveForKeyboardMouse(false, false);
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
            return;
        }

        // キーボード＋マウス: Moveモードは中央固定、UI 操作時はマウス追従
        cursor.SetActiveForKeyboardMouse(true, uiInteractionMode: !moveMode);
        Cursor.visible = false;
        Cursor.lockState = moveMode ? CursorLockMode.Locked : CursorLockMode.None;
    }
}
