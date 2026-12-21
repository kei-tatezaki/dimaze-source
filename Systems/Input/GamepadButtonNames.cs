using System.Collections.Generic;
using UnityEngine.InputSystem;

/// <summary>
/// ゲームパッドのコントロールを読みやすい名前へ変換する。
///
/// <para>
/// 表記は VALORANT に合わせ、**実機に刻印されている呼び名だけ**を使う。
/// Xbox なら A/B/X/Y・LB/RB・LT/RT・LS/RS、PS なら ✕/○/□/△・L1/R1・L2/R2・L3/R3。
/// 方向は言葉ではなく矢印（D-Pad ↑）で出すので、UI 言語を切り替えても読み替えが要らない。
/// </para>
///
/// <para>
/// ここに日本語を入れないこと。この文字列はキーコンフィグのセルにそのまま出るが、
/// GameStrings を通らないので**言語設定を変えても切り替わらない。**
/// </para>
/// </summary>
public static class GamepadButtonNames
{
    public enum LabelStyle
    {
        Xbox = 0,
        PlayStation = 1,
    }

    /// <summary>今の表記。<see cref="GamepadGlyphStyle"/> がつないでいるパッドに合わせて書き換える。</summary>
    public static LabelStyle Style { get; set; } = LabelStyle.Xbox;

    static readonly Dictionary<string, string> Xbox = new Dictionary<string, string>
    {
        ["buttonSouth"] = "A",
        ["buttonEast"] = "B",
        ["buttonWest"] = "X",
        ["buttonNorth"] = "Y",
        ["leftShoulder"] = "LB",
        ["rightShoulder"] = "RB",
        ["leftTrigger"] = "LT",
        ["rightTrigger"] = "RT",
        ["leftStickPress"] = "LS",
        ["rightStickPress"] = "RS",
        ["leftStick"] = "L Stick",
        ["rightStick"] = "R Stick",
        ["leftStick/up"] = "L Stick ↑",
        ["leftStick/down"] = "L Stick ↓",
        ["leftStick/left"] = "L Stick ←",
        ["leftStick/right"] = "L Stick →",
        ["rightStick/up"] = "R Stick ↑",
        ["rightStick/down"] = "R Stick ↓",
        ["rightStick/left"] = "R Stick ←",
        ["rightStick/right"] = "R Stick →",
        ["start"] = "Menu",
        ["select"] = "View",
        ["dpad/up"] = "D-Pad ↑",
        ["dpad/down"] = "D-Pad ↓",
        ["dpad/left"] = "D-Pad ←",
        ["dpad/right"] = "D-Pad →",
        ["dpad"] = "D-Pad",
    };

    static readonly Dictionary<string, string> PlayStation = new Dictionary<string, string>
    {
        ["buttonSouth"] = "✕",
        ["buttonEast"] = "○",
        ["buttonWest"] = "□",
        ["buttonNorth"] = "△",
        ["leftShoulder"] = "L1",
        ["rightShoulder"] = "R1",
        ["leftTrigger"] = "L2",
        ["rightTrigger"] = "R2",
        ["leftStickPress"] = "L3",
        ["rightStickPress"] = "R3",
        ["leftStick"] = "L Stick",
        ["rightStick"] = "R Stick",
        ["leftStick/up"] = "L Stick ↑",
        ["leftStick/down"] = "L Stick ↓",
        ["leftStick/left"] = "L Stick ←",
        ["leftStick/right"] = "L Stick →",
        ["rightStick/up"] = "R Stick ↑",
        ["rightStick/down"] = "R Stick ↓",
        ["rightStick/left"] = "R Stick ←",
        ["rightStick/right"] = "R Stick →",
        ["start"] = "Options",
        ["select"] = "Create",
        ["dpad/up"] = "D-Pad ↑",
        ["dpad/down"] = "D-Pad ↓",
        ["dpad/left"] = "D-Pad ←",
        ["dpad/right"] = "D-Pad →",
        ["dpad"] = "D-Pad",
    };

    /// <summary>
    /// "&lt;Gamepad&gt;/buttonSouth" のようなパスを "A" に変える。
    /// 対応表に無いものは Input System の既定表記へ落とす。
    /// </summary>
    public static string FromPath(string effectivePath)
    {
        if (string.IsNullOrEmpty(effectivePath))
            return null;

        int slash = effectivePath.IndexOf('/');
        if (slash < 0 || slash + 1 >= effectivePath.Length)
            return null;

        string control = effectivePath.Substring(slash + 1);
        Dictionary<string, string> table = Style == LabelStyle.PlayStation ? PlayStation : Xbox;

        if (table.TryGetValue(control, out string label))
            return label;

        return InputControlPath.ToHumanReadableString(
            effectivePath, InputControlPath.HumanReadableStringOptions.OmitDevice);
    }

    /// <summary>
    /// アクションにいま割り当たっているゲームパッドのボタン名。
    ///
    /// <para>
    /// 案内文にボタン名を直書きすると、割り当てを変えたときに**画面の説明だけが嘘になる。**
    /// 決定・キャンセルは配置によって東西が入れ替わる（このプロジェクトは Submit=B）ので、
    /// なおさら現物から引く。取れなければ <paramref name="fallback"/>。
    /// </para>
    /// </summary>
    public static string ForAction(InputAction action, string fallback = "?")
    {
        if (action == null)
            return fallback;

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.isComposite || binding.isPartOfComposite)
                continue;

            string path = binding.effectivePath;
            if (string.IsNullOrEmpty(path) || path.IndexOf("Gamepad", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            string label = FromPath(path);
            if (!string.IsNullOrEmpty(label))
                return label;
        }

        return fallback;
    }

    /// <summary>"buttonWest" のような生のコントロール名から表記を引く。</summary>
    public static string ForControl(string controlName)
    {
        Dictionary<string, string> table = Style == LabelStyle.PlayStation ? PlayStation : Xbox;
        return table.TryGetValue(controlName, out string label) ? label : controlName;
    }
}
