using System.Collections.Generic;
using UnityEngine.InputSystem;

/// <summary>
/// キーボード／マウスのコントロールを、キーコンフィグのセルに出す短い名前へ変換する。
///
/// <para>
/// 表記は VALORANT に合わせる。マウスは Mouse 1/2/3、修飾キーは Shift / Ctrl / Alt、
/// 方向キーは言葉ではなく矢印そのもの（↑ ↓ ← →）。
/// Unity 既定の "Up Arrow" / "Left Button" は語で書かれているぶん、
/// 日本語 UI で見たときに**そこだけ英文になって浮く。**
/// </para>
///
/// <para>
/// 表に無いものは <see cref="InputAction.GetBindingDisplayString(int, InputBinding.DisplayStringOptions)"/>
/// へ落とす。文字キーを表に入れないのはそのためで、AZERTY などでは
/// 同じ &lt;Keyboard&gt;/w が別の刻印になる。**ここで固定すると配列違いのキーボードで嘘になる。**
/// </para>
/// </summary>
public static class KeyboardMouseButtonNames
{
    static readonly Dictionary<string, string> Names = new Dictionary<string, string>
    {
        // 方向キー。ここが今回いちばん効く。
        ["upArrow"] = "↑",
        ["downArrow"] = "↓",
        ["leftArrow"] = "←",
        ["rightArrow"] = "→",

        // 修飾キー。左右を区別するが、既定側は素の名前で出す。
        ["leftShift"] = "Shift",
        ["rightShift"] = "R Shift",
        ["leftCtrl"] = "Ctrl",
        ["rightCtrl"] = "R Ctrl",
        ["leftAlt"] = "Alt",
        ["rightAlt"] = "R Alt",
        ["leftMeta"] = "Win",
        ["rightMeta"] = "R Win",

        // 記号だけでは通じないキー。短い綴りに揃える。
        ["space"] = "Space",
        ["tab"] = "Tab",
        ["escape"] = "Esc",
        ["enter"] = "Enter",
        ["backspace"] = "Backspace",
        ["capsLock"] = "Caps",
        ["insert"] = "Ins",
        ["delete"] = "Del",
        ["home"] = "Home",
        ["end"] = "End",
        ["pageUp"] = "Page ↑",
        ["pageDown"] = "Page ↓",

        // テンキー。数字段と見分けが付かないと誤解される。
        ["numpad0"] = "Num 0",
        ["numpad1"] = "Num 1",
        ["numpad2"] = "Num 2",
        ["numpad3"] = "Num 3",
        ["numpad4"] = "Num 4",
        ["numpad5"] = "Num 5",
        ["numpad6"] = "Num 6",
        ["numpad7"] = "Num 7",
        ["numpad8"] = "Num 8",
        ["numpad9"] = "Num 9",
        ["numpadEnter"] = "Num Enter",
        ["numpadPlus"] = "Num +",
        ["numpadMinus"] = "Num −",
        ["numpadMultiply"] = "Num ×",
        ["numpadDivide"] = "Num ÷",
        ["numpadPeriod"] = "Num .",

        // マウス。
        ["leftButton"] = "Mouse 1",
        ["rightButton"] = "Mouse 2",
        ["middleButton"] = "Mouse 3",
        ["forwardButton"] = "Mouse 4",
        ["backButton"] = "Mouse 5",
        ["scroll/up"] = "Wheel ↑",
        ["scroll/down"] = "Wheel ↓",
        ["scroll/left"] = "Wheel ←",
        ["scroll/right"] = "Wheel →",
    };

    /// <summary>"&lt;Keyboard&gt;/upArrow" を "↑" に変える。表に無ければ null。</summary>
    public static string FromPath(string effectivePath)
    {
        if (string.IsNullOrEmpty(effectivePath))
            return null;

        int slash = effectivePath.IndexOf('/');
        if (slash < 0 || slash + 1 >= effectivePath.Length)
            return null;

        string control = effectivePath.Substring(slash + 1);
        return Names.TryGetValue(control, out string label) ? label : null;
    }

    /// <summary>
    /// キーコンフィグ 1 行ぶんの表示名。表に載っていれば置き換え、
    /// それ以外は Input System の既定（キーボード配列を見た表記）に任せる。
    /// </summary>
    public static string ForBinding(InputAction action, int bindingIndex)
    {
        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return null;

        string label = FromPath(action.bindings[bindingIndex].effectivePath);
        return !string.IsNullOrEmpty(label) ? label : action.GetBindingDisplayString(bindingIndex);
    }
}
