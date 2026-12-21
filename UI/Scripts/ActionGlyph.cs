using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 「このアクションは今どのボタンか」を、ゲーム共通のグリフ（<see cref="InputGlyphChip"/>）で描く。
///
/// <b>なぜ文字の "R" / "Y" を直書きしないのか。</b>
/// 1. パッドの刻印は、つないでいるパッドに合わせて出す（PS なら △ / R2、Xbox なら Y / RT。<see cref="GamepadGlyphStyle"/>）
///    （<see cref="InputGlyphVisuals.ResolvePadDisplayText"/>）。HUD だけ直書きだと食い違う。
/// 2. フェイスボタンは文字より位置図（4つのうち上が光る）の方が手が動く。
///    チュートリアルのカードと操作一覧は既にそう描いているので、HUD も同じ部品を通す。
/// 3. キー設定で割り当てを変えたとき、直書きだと画面の表示だけが嘘になる。
///    なので InputAction の実際の割り当てからグリフキーを引く。
///
/// デバイスは <see cref="GameSettings.CurrentInteractionInputDevice"/>（パッドが刺さっていればパッド）。
/// </summary>
public static class ActionGlyph
{
    public static bool IsPad =>
        GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;

    /// <summary>InputGlyphChip が期待する Xbox 系の内部キー。画面の表記は Chip 側で PS に読み替わる。</summary>
    static readonly Dictionary<string, string> PadControlToGlyph = new()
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
        ["start"] = "Start",
        ["select"] = "Select",
        ["dpad/up"] = "DpadUp",
        ["dpad/down"] = "DpadDown",
        ["dpad/left"] = "DpadLeft",
        ["dpad/right"] = "DpadRight",
    };

    static readonly Dictionary<string, string> MouseControlToGlyph = new()
    {
        ["leftButton"] = "MouseLeft",
        ["rightButton"] = "MouseRight",
        ["middleButton"] = "MMB",
    };

    /// <summary>
    /// アクションに今割り当たっているボタンのグリフキー。取れなければ <paramref name="fallback"/>。
    /// </summary>
    /// <param name="actionPath">"Player/Decoy" のような InputSystem_Actions のパス。</param>
    public static string ResolveGlyphKey(string actionPath, bool pad, string fallback)
    {
        InputActionAsset asset = InputSystem.actions;
        InputAction action = asset != null && !string.IsNullOrEmpty(actionPath)
            ? asset.FindAction(actionPath, false)
            : null;
        if (action == null)
            return fallback;

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.isComposite || binding.isPartOfComposite)
                continue;

            string path = binding.effectivePath;
            if (string.IsNullOrEmpty(path))
                continue;

            int slash = path.IndexOf('/');
            if (slash < 0 || slash + 1 >= path.Length)
                continue;

            string device = path.Substring(0, slash);
            string control = path.Substring(slash + 1);

            if (pad)
            {
                if (device.IndexOf("Gamepad", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (PadControlToGlyph.TryGetValue(control, out string padKey))
                    return padKey;
                continue;
            }

            if (device.IndexOf("Keyboard", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // InputGlyphTable は Esc で登録してある。
                if (string.Equals(control, "escape", System.StringComparison.OrdinalIgnoreCase))
                    return "Esc";
            }

            if (device.IndexOf("Keyboard", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string capital = control.Length == 1 ? control.ToUpperInvariant() : char.ToUpperInvariant(control[0]) + control.Substring(1);
                // InputGlyphTable に登録のあるキー（E / Space / LeftShift など）はそのまま。
                // 無いキー（upArrow / leftCtrl / numpad1 …）はキー設定画面と同じ呼び名にする（↑ / Ctrl / Num 1）。
                if (InputGlyphVisuals.ResolveDisplayText(capital) != capital)
                    return capital;
                string friendly = KeyboardMouseButtonNames.FromPath(path);
                return string.IsNullOrEmpty(friendly) ? capital : friendly;
            }

            if (device.IndexOf("Mouse", System.StringComparison.OrdinalIgnoreCase) >= 0
                && MouseControlToGlyph.TryGetValue(control, out string mouseKey))
            {
                return mouseKey;
            }

            // サイドボタンなど表に無いマウスのボタンは、キー設定画面と同じ呼び名（Mouse 4 など）。
            if (device.IndexOf("Mouse", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string friendlyMouse = KeyboardMouseButtonNames.FromPath(path);
                if (!string.IsNullOrEmpty(friendlyMouse))
                    return friendlyMouse;
            }
        }

        return fallback;
    }

    /// <summary>
    /// <paramref name="host"/> の中身を作り直し、中心に1個だけグリフを置く。占有幅を返す。
    /// host は大きさ 0 の点として扱う（そこがグリフの中心になる）。
    /// </summary>
    public static float Rebuild(RectTransform host, string glyphKey, bool pad, float height, TMP_FontAsset font)
    {
        if (host == null)
            return 0f;

        for (int i = host.childCount - 1; i >= 0; i--)
        {
            GameObject child = host.GetChild(i).gameObject;
            if (Application.isPlaying)
                Object.Destroy(child);
            else
                Object.DestroyImmediate(child);
        }

        GameObject chip = InputGlyphChip.Build(host, glyphKey, pad, height, font, out float width);
        if (chip == null)
            return 0f;

        chip.hideFlags = HideFlags.DontSave;

        // Chip は親の右端から左へ伸びる作り。幅の半分だけ右へずらして中心を host に合わせる。
        var rect = (RectTransform)chip.transform;
        rect.anchoredPosition = new Vector2(width * 0.5f, 0f);

        // 使っている可変フォントは既定ウェイトが細く、小さいキャップの中だと黒が灰色ににじむ。
        TextMeshProUGUI label = chip.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
            UiKeycapBadge.Thicken(label, 0.3f);

        return width;
    }

    /// <summary>グリフ置き場（大きさ 0 の点）を作る。既にあれば返す。</summary>
    public static RectTransform EnsureHost(Transform parent, string name, Vector2 anchor, Vector2 offset)
    {
        if (parent == null)
            return null;

        Transform found = parent.Find(name);
        RectTransform host = found as RectTransform;
        if (host == null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, false);
            host = (RectTransform)go.transform;
        }

        host.anchorMin = host.anchorMax = anchor;
        host.pivot = new Vector2(0.5f, 0.5f);
        host.sizeDelta = Vector2.zero;
        host.anchoredPosition = offset;
        host.localScale = Vector3.one;
        host.localRotation = Quaternion.identity;
        return host;
    }
}
