using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 入力モード（Pointer / Selection）を中央で切り替える。
/// キーマウ（Pointer）: CustomUiCursor が位置・ホバー・クリックを担当。
/// パッド（Selection）: EventSystem のナビ＋Submit（選択式）。
/// </summary>
public static class UiInputMode
{
    public enum Mode
    {
        Hidden,
        Pointer,
        Selection,
    }

    static bool subscribed;

    public static Mode CurrentMode { get; private set; } = Mode.Hidden;

    public static bool IsSelectionMode => CurrentMode == Mode.Selection;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSubscription() => subscribed = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        EnsureSubscribed();
        ApplyForCurrentContext();
    }

    static void EnsureSubscribed()
    {
        if (subscribed)
            return;

        subscribed = true;
        GameSettings.InteractionInputDeviceChanged += HandleInteractionDeviceChanged;
    }

    static void HandleInteractionDeviceChanged(GameSettings.InteractionInputDevice _) =>
        ApplyForCurrentContext();

    public static void ApplyForCurrentContext()
    {
        EnsureSubscribed();
        Mode mode = ResolveMode();
        if (mode == CurrentMode)
        {
            ApplyMode(mode);
            return;
        }

        CurrentMode = mode;
        ApplyMode(mode);
    }

    static Mode ResolveMode()
    {
        if (UiCursorPolicy.IsCursorSuppressed && !UiCursorPolicy.ShouldUseMenuCursor())
            return Mode.Hidden;

        if (UiCursorPolicy.IsMoveMode)
            return Mode.Hidden;

        if (!UiCursorPolicy.ShouldUseMenuCursor())
            return Mode.Hidden;

        if (InputDevicePreference.UsesGamepadInput())
            return Mode.Selection;

        return Mode.Pointer;
    }

    static void ApplyMode(Mode mode)
    {
        bool selection = mode == Mode.Selection;
        // 先にカーソル側の担当を決め、EventSystem の leftClick 二重配線を避ける
        CustomUiCursor cursor = CustomUiCursor.EnsureInstance();
        cursor?.SetGamepadSelectionMode(selection);
        UiEventSystemUtility.SetUiNavigationEnabled(selection);
    }

    /// <summary>パッド選択式 UI 中は panel / fallback をフォーカス。キーマウは選択解除。</summary>
    public static void FocusOrClear(GameObject panelRoot, Selectable fallback)
    {
        if (!ShouldUseSelectionFocus())
        {
            UiEventSystemUtility.ClearSelected();
            return;
        }

        UiEventSystemUtility.EnsureSingleEventSystem();

        if (panelRoot != null)
        {
            UiEventSystemUtility.FocusFirstSelectable(panelRoot);
            return;
        }

        if (fallback != null)
            UiEventSystemUtility.FocusSelectable(fallback);
        else
            UiEventSystemUtility.ClearSelected();
    }

    static bool ShouldUseSelectionFocus() =>
        InputDevicePreference.UsesGamepadInput() && UiCursorPolicy.ShouldUseMenuCursor();
}
