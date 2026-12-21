using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;

/// <summary>
/// パッドのボタン表記を「今つないでいるパッドの刻印」に合わせる。
///
/// <para>
/// 以前は PS 表記（×○□△・L2 / R2）に固定していたので、Xbox パッドで遊ぶと
/// 画面は R2 なのに手元のボタンは RT、とずれていた。さらにキー設定などは
/// <see cref="GamepadButtonNames"/> が Xbox 表記のままで、画面ごとに PS と Xbox が混ざっていた。
/// ここで 1 つに決めて、両方の表記の仕組みに配る。
/// </para>
///
/// <para>
/// 判定は <see cref="Gamepad.current"/>（最後に触ったパッド）。
/// DualShock 4 / DualSense は PlayStation、それ以外（Xbox・汎用 XInput）は Xbox 表記。
/// ただし今は <see cref="FollowConnectedPad"/> = false で、どのパッドでも Xbox 表記に統一している。
/// パッドが無いあいだは直前の表記を保つ（キーマウ表示なのでどちらでも見えない）。
/// </para>
///
/// <para>
/// 表記が変わったら <see cref="GameSettings.NotifyInputGlyphsChanged"/> で
/// <see cref="GameSettings.InteractionInputDeviceChanged"/> を流し、
/// 既にその通知で作り直している HUD・ガイド・操作一覧をそのまま追従させる。
/// </para>
///
/// <para>
/// 将来 Steam Input でパッドの種類を Steam から受け取るときは <see cref="SetForced"/> で上書きする。
/// </para>
/// </summary>
public static class GamepadGlyphStyle
{
    public enum Family
    {
        Xbox = 0,
        PlayStation = 1,
    }

    static Family current = Family.Xbox;
    static Family? forced;
    static Gamepad lastPad;

    /// <summary>
    /// true: つないでいるパッドに合わせて PS / Xbox を切り替える。
    /// false: どのパッドでも Xbox 表記（エルデンリング PC 版と同じ）。
    /// 2026-09-15 自分の判断で Xbox に統一。PS の絵を用意して切り替えたくなったら true にする。
    /// </summary>
    public static bool FollowConnectedPad = false;

    public static Family Current => current;

    public static bool IsPlayStation => current == Family.PlayStation;

    /// <summary>表記が変わった瞬間に 1 回だけ流れる。</summary>
    public static event Action<Family> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        current = Family.Xbox;
        forced = null;
        lastPad = null;
        Changed = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        // ドメインリロード無しでも二重登録にならないよう、外してから付ける。
        InputSystem.onAfterUpdate -= OnAfterUpdate;
        InputSystem.onAfterUpdate += OnAfterUpdate;
        InputSystem.onDeviceChange -= OnDeviceChange;
        InputSystem.onDeviceChange += OnDeviceChange;

        lastPad = Gamepad.current;
        Refresh();
        Debug.Log($"[GamepadGlyphStyle] 表記={current} pad={(lastPad != null ? lastPad.layout + " / " + lastPad.displayName : "なし")}");
    }

    /// <summary>
    /// 判定を上書きする（Steam Input から種類をもらったとき等）。null で自動判定へ戻す。
    /// </summary>
    public static void SetForced(Family? family)
    {
        forced = family;
        Refresh();
    }

    /// <summary>このパッドの刻印はどちらの表記か。</summary>
    public static Family Detect(Gamepad pad)
    {
        if (pad == null)
            return current;

        // DualShock4GamepadHID / DualSenseGamepadHID / DualShock3 はすべてこの型。
        if (pad is DualShockGamepad)
            return Family.PlayStation;

        // 専用レイアウトに当たらなかった PS パッド（ドライバ経由など）も名前で拾う。
        string name = pad.description.manufacturer + " " + pad.description.product + " " + pad.layout;
        if (Contains(name, "Sony") || Contains(name, "DualSense") || Contains(name, "DualShock") || Contains(name, "PlayStation"))
            return Family.PlayStation;

        return Family.Xbox;
    }

    static bool Contains(string text, string word) =>
        text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    static void OnAfterUpdate()
    {
        // Gamepad.current は「最後に触ったパッド」に切り替わる。参照が変わったときだけ判定し直す。
        Gamepad pad = Gamepad.current;
        if (ReferenceEquals(pad, lastPad))
            return;

        lastPad = pad;
        Refresh();
    }

    static void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (device is Gamepad)
            Refresh();
    }

    static void Refresh()
    {
        Family next = forced ?? (FollowConnectedPad ? Detect(Gamepad.current) : Family.Xbox);

        GamepadButtonNames.Style = next == Family.PlayStation
            ? GamepadButtonNames.LabelStyle.PlayStation
            : GamepadButtonNames.LabelStyle.Xbox;

        if (next == current)
            return;

        current = next;
        Debug.Log($"[GamepadGlyphStyle] 表記を {next} に切り替えました。");
        Changed?.Invoke(next);
        GameSettings.NotifyInputGlyphsChanged();
    }
}
