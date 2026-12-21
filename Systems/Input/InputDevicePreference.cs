/// <summary>
/// 操作デバイス判定。<see cref="GameSettings.CurrentInteractionInputDevice"/> を参照する。
/// 接続の有無による自動切替は <see cref="GameSettings"/> 側が行う。
/// </summary>
public static class InputDevicePreference
{
    public static bool UsesGamepadInput() =>
        GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
}
