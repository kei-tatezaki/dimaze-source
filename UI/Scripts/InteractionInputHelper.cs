using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// GameSettings のインタラクション入力モードに応じた押下判定・リスト選択。
/// </summary>
public static class InteractionInputHelper
{
    const float StickThreshold = 0.55f;
    static float prevStickY;

    public static bool WasInteractPressedThisFrame()
    {
        // 入れ替え UI のガイドは B で閉じる → 同じ押しで扉・宝箱まで開いていた（2026-11-13 見回り）
        if (MinimalSkillSwapPrompt.IsOpen)
            return false;
        InputAction interact = ProjectInputActions.Interact;
        return interact != null && interact.WasPressedThisFrame();
    }

    public static int ReadListSelectionDelta(bool allowScrollWheel)
    {
        if (InputDevicePreference.UsesGamepadInput())
            return ReadGamepadSelectionDelta();

        int scrollDelta = ReadScrollWheelSelectionDelta(allowScrollWheel);
        if (scrollDelta != 0)
            return scrollDelta;

        if (Keyboard.current != null)
        {
            if (Keyboard.current.upArrowKey.wasPressedThisFrame)
                return -1;
            if (Keyboard.current.downArrowKey.wasPressedThisFrame)
                return 1;
        }

        return 0;
    }

    static int ReadScrollWheelSelectionDelta(bool allowScrollWheel)
    {
        if (!allowScrollWheel)
            return 0;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return 0;

        float scrollY = mouse.scroll.y.ReadValue();
        if (scrollY > 0.05f)
            return -1;
        if (scrollY < -0.05f)
            return 1;

        return 0;
    }

    static int ReadGamepadSelectionDelta()
    {
        Gamepad gamepad = Gamepad.current;
        if (gamepad == null)
            return 0;

        if (gamepad.dpad.up.wasPressedThisFrame)
            return -1;
        if (gamepad.dpad.down.wasPressedThisFrame)
            return 1;

        float stickY = gamepad.leftStick.y.ReadValue();
        int delta = 0;
        if (prevStickY <= StickThreshold && stickY > StickThreshold)
            delta = -1;
        else if (prevStickY >= -StickThreshold && stickY < -StickThreshold)
            delta = 1;

        prevStickY = stickY;
        return delta;
    }
}
