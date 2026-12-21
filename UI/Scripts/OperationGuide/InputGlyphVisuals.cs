using UnityEngine;

/// <summary>
/// InputGlyphTable の Sprite を優先し、未登録なら <see cref="InputGlyphVisualFactory"/> を使う。
/// </summary>
public static class InputGlyphVisuals
{
    const string DefaultTableResourcePath = "InputGlyphTable_Default";

    static InputGlyphTable tableOverride;
    static InputGlyphTable cachedDefaultTable;

    public static InputGlyphTable ActiveTable => tableOverride != null ? tableOverride : EnsureDefaultTable();

    public static void SetTable(InputGlyphTable table) => tableOverride = table;

    public static InputGlyphTable EnsureDefaultTable()
    {
        if (tableOverride != null)
            return tableOverride;

        if (cachedDefaultTable != null)
            return cachedDefaultTable;

        cachedDefaultTable = Resources.Load<InputGlyphTable>(DefaultTableResourcePath);
        return cachedDefaultTable;
    }

    public static Sprite ResolveSprite(string glyphKey, Sprite factoryFallback = null)
    {
        if (TryResolveSprite(glyphKey, out Sprite sprite))
            return sprite;

        return factoryFallback;
    }

    public static bool TryResolveSprite(string glyphKey, out Sprite sprite)
    {
        sprite = null;
        if (string.IsNullOrWhiteSpace(glyphKey))
            return false;

        InputGlyphTable table = ActiveTable;
        if (table != null)
        {
            table.Resolve(glyphKey, out sprite, out _);
            if (sprite != null)
                return true;
        }

        return false;
    }

    public static Sprite ResolveNeutralMouseSprite() =>
        ResolveSprite("MouseLook", InputGlyphVisualFactory.MouseBody);

    public static Sprite ResolveMotionArcSprite() =>
        ResolveSprite("MotionArc", InputGlyphVisualFactory.MotionArc);

    public static bool UsesNeutralMouseMotion(GameplayGuideHintLayout layout) =>
        layout == GameplayGuideHintLayout.MouseLook;

    public static Sprite ResolveLayoutSprite(GameplayGuideHintLayout layout)
    {
        return layout switch
        {
            GameplayGuideHintLayout.MouseLook =>
                ResolveNeutralMouseSprite(),
            GameplayGuideHintLayout.MouseLeft =>
                ResolveSprite("MouseLeft", InputGlyphVisualFactory.MouseButtonLeft),
            GameplayGuideHintLayout.MouseMiddle =>
                ResolveSprite("MMB", InputGlyphVisualFactory.MouseButtonMiddle),
            GameplayGuideHintLayout.LeftStick =>
                ResolveSprite("LeftStick", InputGlyphVisualFactory.StickBase),
            GameplayGuideHintLayout.RightStick =>
                ResolveSprite("RightStick", InputGlyphVisualFactory.StickBase),
            _ => null,
        };
    }

    public static Sprite ResolveMotionArrowSprite(bool rotate)
    {
        return rotate
            ? ResolveSprite("ArrowRotate", InputGlyphVisualFactory.ArrowRotate)
            : ResolveSprite("ArrowRight", InputGlyphVisualFactory.ArrowRight);
    }

    public static Sprite ResolveKeyCapBackground(bool wide = false)
    {
        string key = wide ? "KeyCapWide" : "KeyCap";
        Sprite factory = wide
            ? InputGlyphVisualFactory.KeyCapWideBackground
            : InputGlyphVisualFactory.KeyCapBackground;
        return ResolveSprite(key, factory);
    }

    public static Sprite ResolveFaceButtonBackground() =>
        ResolveSprite("FaceButton", InputGlyphVisualFactory.FaceButtonBackground);

    public static Sprite ResolveShoulderButtonBackground() =>
        ResolveSprite("ShoulderButton", InputGlyphVisualFactory.ShoulderButtonBackground);

    public static Sprite ResolveSeparatorSlash() =>
        ResolveSprite("SeparatorSlash", InputGlyphVisualFactory.SeparatorSlash);

    /// <summary>
    /// UI/Art/Key Mouse/MouseNeutral.png 上での各ボタンの位置（正規化・左下原点）。
    ///
    /// ボタンごとの差分画像を用意せず、1枚の絵にこの矩形で色を乗せて押す場所を示す。
    /// どれも輪郭線より内側に余裕を取ってあるので、多少ずれても線を踏み消さない。
    /// 絵を差し替えたらここも measure し直すこと。
    /// </summary>
    static readonly Rect MouseLeftButtonRegion = new(0.29f, 0.56f, 0.17f, 0.31f);
    static readonly Rect MouseRightButtonRegion = new(0.54f, 0.56f, 0.17f, 0.31f);
    static readonly Rect MouseWheelRegion = new(0.465f, 0.64f, 0.07f, 0.125f);

    /// <summary>手続き生成マウス（CreateMouseBody）の縦横比。差し替え時のフォールバック用。</summary>
    const float ProceduralMouseAspect = 128f / 168f;

    /// <summary>
    /// キーキャップに文字を書くのではなく、デバイスの絵で見せるべきグリフか。
    ///
    /// 「LMB」「RMB」のような略号は通じない。マウスの形を出して、押すボタンだけを
    /// 塗るほうが、読まなくても分かる。
    /// </summary>
    /// <param name="body">デバイスの絵。</param>
    /// <param name="highlightRegion">
    /// <paramref name="body"/> の矩形を 0〜1 で見たときの、色を乗せる領域（左下原点）。
    /// 光らせる部位が無いもの（スティック等）は <see cref="Rect.zero"/>。
    /// </param>
    /// <param name="aspect">幅 ÷ 高さ。呼び出し側が高さを決めて幅を出すのに使う。</param>
    public static bool TryResolveDeviceIcon(
        string glyphKey,
        out Sprite body,
        out Rect highlightRegion,
        out float aspect)
    {
        body = null;
        highlightRegion = Rect.zero;
        aspect = 1f;

        if (string.IsNullOrWhiteSpace(glyphKey))
            return false;

        switch (glyphKey.Trim().ToUpperInvariant())
        {
            // カタログは MouseLeft、InputGlyphTable の fallbackText は LMB。両方拾う。
            case "MOUSELEFT":
            case "LMB":
                return TryResolveMouse(MouseLeftButtonRegion, out body, out highlightRegion, out aspect);

            case "MOUSERIGHT":
            case "RMB":
                return TryResolveMouse(MouseRightButtonRegion, out body, out highlightRegion, out aspect);

            case "MMB":
                return TryResolveMouse(MouseWheelRegion, out body, out highlightRegion, out aspect);

            // 視点操作。押すボタンが無いので塗りは無し、マウスの形だけ。
            // これが無いと 38px のキーキャップに「MouseLook」という文字列が出る
            // （InputGlyphTable の MouseLook は fallbackText が空 → key をそのまま返す）。
            case "MOUSELOOK":
                return TryResolveMouse(Rect.zero, out body, out highlightRegion, out aspect);

            case "LEFTSTICK":
                body = ResolveLayoutSprite(GameplayGuideHintLayout.LeftStick);
                return body != null;

            case "RIGHTSTICK":
                body = ResolveLayoutSprite(GameplayGuideHintLayout.RightStick);
                return body != null;

            default:
                return false;
        }
    }

    static bool TryResolveMouse(Rect region, out Sprite body, out Rect highlightRegion, out float aspect)
    {
        highlightRegion = Rect.zero;
        aspect = ProceduralMouseAspect;

        // MouseLook が InputGlyphTable で MouseNeutral.png に割り当てられている前提。
        bool authored = TryResolveSprite("MouseLook", out body);
        if (!authored)
        {
            // 表が空。上の矩形は MouseNeutral.png を measure した値なので、
            // 別proportionの手続き生成マウスに乗せるとボタンからずれる。
            // 塗りは諦めて形だけ出す。キーキャップに「LMB」と書くよりはまし。
            body = InputGlyphVisualFactory.MouseBody;
            return body != null;
        }

        highlightRegion = region;
        aspect = body.rect.height > 0f ? body.rect.width / body.rect.height : 1f;
        return true;
    }

    /// <summary>
    /// パッドのボタン表記を、今つないでいるパッドの刻印に読み替える（<see cref="GamepadGlyphStyle"/>）。
    ///
    /// 内部の glyphKey は Xbox 系（A / LT / RS / Start）のままにしてある。入力側の ID なので
    /// 触ると配線まで波及する。変えるのは「画面に何と印刷するか」だけ。
    ///
    /// 以前は日本での通りの良さから PS 表記に固定していたが、Xbox パッドで遊ぶと
    /// 画面は R2 なのに手元は RT、とずれる。刻印と画面が一致する方を優先する。
    /// 勝手な略号は作らず、パッドに実際に刻印されている名前を出す。
    /// glyphKey が PS 名（L1 / R3 など）で書かれていても、Xbox パッドなら LB / RS に直す。
    /// </summary>
    static string ResolvePadDisplayText(string glyphKey)
    {
        string key = glyphKey.Trim().ToUpperInvariant();
        return GamepadGlyphStyle.IsPlayStation
            ? ResolvePlayStationText(key)
            : ResolveXboxText(key);
    }

    static string ResolvePlayStationText(string key)
    {
        switch (key)
        {
            case "A": return "\u00D7";
            case "B": return "\u25CB";
            case "X": return "\u25A1";
            case "Y": return "\u25B3";
            case "LB":
            case "L1": return "L1";
            case "RB":
            case "R1": return "R1";
            case "LT":
            case "L2": return "L2";
            case "RT":
            case "R2": return "R2";
            case "LS":
            case "L3": return "L3";
            case "RS":
            case "R3": return "R3";
            case "START": return "OPTION";
            case "SELECT": return "SHARE";
            default: return null;
        }
    }

    static string ResolveXboxText(string key)
    {
        switch (key)
        {
            case "A": return "A";
            case "B": return "B";
            case "X": return "X";
            case "Y": return "Y";
            case "LB":
            case "L1": return "LB";
            case "RB":
            case "R1": return "RB";
            case "LT":
            case "L2": return "LT";
            case "RT":
            case "R2": return "RT";
            case "LS":
            case "L3": return "LS";
            case "RS":
            case "R3": return "RS";
            case "START": return "MENU";
            case "SELECT": return "VIEW";
            default: return null;
        }
    }

    /// <summary>
    /// 画面に出す文字。<paramref name="pad"/> が true ならパッドの刻印（PS 基準）を優先する。
    /// キーボードの A キーとパッドの A ボタンは同じ glyphKey "A" なので、
    /// どちらの話かは呼び出し側にしか分からない。
    /// </summary>
    public static string ResolveDisplayText(string glyphKey, bool pad)
    {
        if (pad && !string.IsNullOrWhiteSpace(glyphKey))
        {
            string padText = ResolvePadDisplayText(glyphKey);
            if (!string.IsNullOrEmpty(padText))
                return padText;
        }

        return ResolveDisplayText(glyphKey);
    }

    public static string ResolveDisplayText(string glyphKey)
    {
        if (string.IsNullOrWhiteSpace(glyphKey))
            return string.Empty;

        InputGlyphTable table = ActiveTable;
        if (table != null)
        {
            table.Resolve(glyphKey, out _, out string displayText);
            if (!string.IsNullOrWhiteSpace(displayText))
                return displayText;
        }

        return glyphKey switch
        {
            "MouseLeft" => "LMB",
            "MouseRight" => "RMB",
            "MMB" => "MMB",
            "LeftShift" => "Shift",
            "LeftStick" => "L",
            "RightStick" => "R",
            "R3" => "R3",
            "L1" => "L1",
            "R1" => "R1",
            "DpadUp" => "\u2191",
            "DpadDown" => "\u2193",
            "Select" => "Select",
            "L3" => "L3",
            "M" => "M",
            _ => glyphKey,
        };
    }
}
