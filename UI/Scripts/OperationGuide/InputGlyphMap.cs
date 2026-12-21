using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 入力機器の「どこを押すか」を示す小さな位置図。文字の刻印では通じないものだけを受け持つ。
///
/// 受け持つのは 2 種類。
///
///   1. パッドのフェイスボタン … 4 つの丸をひし形に並べ、押すものだけ塗る。
///      Xbox の A と PlayStation の × は名前が違うだけで同じ「下」なので、
///      位置で描けば 1 枚の絵がどちらのパッドでも正しい。十字キーも同じ考えで角のある形にする。
///   2. マウス … 本体の形を描き、左ボタン／右ボタン／ホイールのうち押す場所だけ塗る。
///      "LMB" "MMB" は読めても、どこを押すのかは絵でないと伝わらない。
///
/// 逆に L2 / R3 / OPTION は、名前がほぼ機種共通で通じるので図にしない（キーキャップに文字で出す）。
/// 図を増やすほど読む手間が増えるので、名前で足りるものは名前で済ませる。
///
/// 絵は実行時に手続き生成する。png を持たないので解像度を変えても破綻せず、
/// 色を 1 か所変えれば全部そろって変わる。
/// </summary>
public static class InputGlyphMap
{
    public enum Part
    {
        None,
        FaceUp, FaceRight, FaceDown, FaceLeft,
        DpadUp, DpadRight, DpadDown, DpadLeft,
        MouseLeft, MouseRight, MouseWheel, MouseMove,
    }

    /// <summary>押す場所の色。チュートリアルカードの押下ハイライトと同じ青。</summary>
    static readonly Color Lit = new(0.34f, 0.72f, 0.95f, 1f);

    /// <summary>押さない場所。位置関係を示すための下地なので、うんと控えめ。</summary>
    static readonly Color Dim = new(0.82f, 0.86f, 0.92f, 0.42f);

    static readonly Dictionary<Part, Sprite> Cache = new();

    /// <summary>
    /// glyphKey に対応する位置図があれば返す。
    /// </summary>
    /// <param name="pad">
    /// パッド表記か。キーボードの A キーとパッドの A ボタンは同じ glyphKey "A" なので、
    /// どちらの話かは呼ぶ側にしか分からない。マウスはこの指定に関係なく引ける。
    /// </param>
    public static bool TryResolve(string glyphKey, bool pad, out Part part)
    {
        part = Part.None;
        if (string.IsNullOrWhiteSpace(glyphKey))
            return false;

        switch (glyphKey.Trim().ToUpperInvariant())
        {
            // カタログは MouseLeft、InputGlyphTable の fallbackText は LMB。両方拾う。
            case "MOUSELEFT": case "LMB": part = Part.MouseLeft; return true;
            case "MOUSERIGHT": case "RMB": part = Part.MouseRight; return true;
            case "MMB": case "MOUSEMIDDLE": part = Part.MouseWheel; return true;
            case "MOUSELOOK": part = Part.MouseMove; return true;
        }

        if (!pad)
            return false;

        switch (glyphKey.Trim().ToUpperInvariant())
        {
            // Xbox 表記でも PS 表記でも同じ位置に落とす。
            case "A": case "CROSS": part = Part.FaceDown; break;
            case "B": case "CIRCLE": part = Part.FaceRight; break;
            case "X": case "SQUARE": part = Part.FaceLeft; break;
            case "Y": case "TRIANGLE": part = Part.FaceUp; break;

            case "DPADUP": part = Part.DpadUp; break;
            case "DPADRIGHT": part = Part.DpadRight; break;
            case "DPADDOWN": part = Part.DpadDown; break;
            case "DPADLEFT": part = Part.DpadLeft; break;

            default: return false;
        }

        return true;
    }

    public static Sprite Get(Part part)
    {
        if (part == Part.None)
            return null;

        if (Cache.TryGetValue(part, out Sprite cached) && cached != null)
            return cached;

        Sprite created = Create(part);
        Cache[part] = created;
        return created;
    }

    static Sprite Create(Part part)
    {
        switch (part)
        {
            case Part.FaceUp: return FaceCluster(0);
            case Part.FaceRight: return FaceCluster(1);
            case Part.FaceDown: return FaceCluster(2);
            case Part.FaceLeft: return FaceCluster(3);

            case Part.DpadUp: return Dpad(0);
            case Part.DpadRight: return Dpad(1);
            case Part.DpadDown: return Dpad(2);
            case Part.DpadLeft: return Dpad(3);

            case Part.MouseLeft: return Mouse(1);
            case Part.MouseRight: return Mouse(2);
            case Part.MouseWheel: return Mouse(3);
            case Part.MouseMove: return Mouse(0);

            default: return null;
        }
    }

    /// <summary>4 つの丸をひし形に。上=△/Y、右=○/B、下=×/A、左=□/X。</summary>
    static Sprite FaceCluster(int lit)
    {
        const int size = 128;
        var px = new Color[size * size];
        var center = new Vector2(size * 0.5f, size * 0.5f);
        float spread = size * 0.28f;
        float radius = size * 0.155f;

        Vector2[] offsets = { new(0f, spread), new(spread, 0f), new(0f, -spread), new(-spread, 0f) };
        for (int i = 0; i < offsets.Length; i++)
            Circle(px, size, size, center + offsets[i], radius, i == lit, i == lit ? Lit : Dim);

        return Bake(px, size, size);
    }

    /// <summary>十字キー。角のある形にして、フェイスボタンと一目で区別できるようにする。</summary>
    static Sprite Dpad(int lit)
    {
        const int size = 128;
        var px = new Color[size * size];
        var center = new Vector2(size * 0.5f, size * 0.5f);
        float spread = size * 0.27f;
        var arm = new Vector2(size * 0.15f, size * 0.15f);

        Vector2[] offsets = { new(0f, spread), new(spread, 0f), new(0f, -spread), new(-spread, 0f) };
        for (int i = 0; i < offsets.Length; i++)
            RoundedRect(px, size, size, center + offsets[i], arm, size * 0.04f, i == lit, i == lit ? Lit : Dim);

        return Bake(px, size, size);
    }

    /// <summary>
    /// マウス。輪郭の内側を左右のボタンとホイールに割り、押す場所だけ塗る。
    /// 塗りは輪郭に沿って切り取るので、四角い当て板が乗ったようには見えない。
    /// </summary>
    /// <param name="lit">0=どこも塗らない（視点移動）、1=左、2=右、3=ホイール。</param>
    static Sprite Mouse(int lit)
    {
        const int w = 168;
        const int h = 224;
        var px = new Color[w * h];

        var bodyCenter = new Vector2(w * 0.5f, h * 0.5f);
        var bodyHalf = new Vector2(w * 0.33f, h * 0.45f);
        float bodyRadius = w * 0.32f;
        float stroke = 5f;

        // ボタン区画の境目。横線から上が左右ボタン、下が手のひら側。
        float splitY = h * 0.62f;
        float gap = w * 0.035f;

        var wheelCenter = new Vector2(w * 0.5f, h * 0.755f);
        var wheelHalf = new Vector2(w * 0.062f, h * 0.088f);

        // 1) 押す場所を先に塗る。輪郭線はこのあと上から描くので、線が塗りに埋もれない。
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var pt = new Vector2(x + 0.5f, y + 0.5f);
                float inside = -RoundedRectDistance(pt, bodyCenter, bodyHalf, bodyRadius) - stroke * 0.5f;
                if (inside <= 0f)
                    continue;

                bool hit =
                    (lit == 1 && pt.y > splitY + stroke * 0.5f && pt.x < bodyCenter.x - gap) ||
                    (lit == 2 && pt.y > splitY + stroke * 0.5f && pt.x > bodyCenter.x + gap);

                if (hit)
                    Blend(px, w, x, y, Lit, Mathf.Clamp01(inside));
            }
        }

        if (lit == 3)
            RoundedRect(px, w, h, wheelCenter, wheelHalf, wheelHalf.x, true, Lit);

        // 2) 輪郭と区切り線。
        RoundedRect(px, w, h, bodyCenter, bodyHalf, bodyRadius, false, Dim);
        HorizontalRule(px, w, h, splitY, bodyCenter, bodyHalf, bodyRadius, stroke, Dim);
        VerticalRule(px, w, h, bodyCenter.x, splitY, bodyCenter, bodyHalf, bodyRadius, stroke, Dim);

        if (lit != 3)
            RoundedRect(px, w, h, wheelCenter, wheelHalf, wheelHalf.x, false, Dim);

        return Bake(px, w, h);
    }

    /// <summary>本体の内側だけに横線を引く。線が輪郭からはみ出さない。</summary>
    static void HorizontalRule(
        Color[] px, int w, int h, float y0, Vector2 center, Vector2 half, float radius, float stroke, Color color)
    {
        for (int y = Mathf.Max(0, (int)(y0 - stroke)); y <= Mathf.Min(h - 1, (int)(y0 + stroke)); y++)
        {
            for (int x = 0; x < w; x++)
            {
                var pt = new Vector2(x + 0.5f, y + 0.5f);
                float inside = -RoundedRectDistance(pt, center, half, radius);
                if (inside <= 0f)
                    continue;

                float a = Mathf.Clamp01(stroke * 0.5f - Mathf.Abs(pt.y - y0) + 0.5f);
                Blend(px, w, x, y, color, Mathf.Min(a, Mathf.Clamp01(inside)));
            }
        }
    }

    /// <summary>本体の内側かつ <paramref name="fromY"/> より上だけに縦線を引く。</summary>
    static void VerticalRule(
        Color[] px, int w, int h, float x0, float fromY, Vector2 center, Vector2 half, float radius, float stroke, Color color)
    {
        for (int y = Mathf.Max(0, (int)fromY); y < h; y++)
        {
            for (int x = Mathf.Max(0, (int)(x0 - stroke)); x <= Mathf.Min(w - 1, (int)(x0 + stroke)); x++)
            {
                var pt = new Vector2(x + 0.5f, y + 0.5f);
                float inside = -RoundedRectDistance(pt, center, half, radius);
                if (inside <= 0f)
                    continue;

                float a = Mathf.Clamp01(stroke * 0.5f - Mathf.Abs(pt.x - x0) + 0.5f);
                Blend(px, w, x, y, color, Mathf.Min(a, Mathf.Clamp01(inside)));
            }
        }
    }

    static Sprite Bake(Color[] px, int w, int h)
    {
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        texture.SetPixels(px);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>塗りつぶし、または線だけの円。</summary>
    static void Circle(Color[] px, int w, int h, Vector2 center, float radius, bool filled, Color color)
    {
        float stroke = Mathf.Max(2f, radius * 0.26f);
        int x0 = Mathf.Max(0, (int)(center.x - radius - 2f));
        int x1 = Mathf.Min(w - 1, (int)(center.x + radius + 2f));
        int y0 = Mathf.Max(0, (int)(center.y - radius - 2f));
        int y1 = Mathf.Min(h - 1, (int)(center.y + radius + 2f));

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float a = filled
                    ? Mathf.Clamp01(radius - dist + 1f)
                    : Mathf.Clamp01(Mathf.Min(radius - dist, dist - (radius - stroke)) + 1f);

                Blend(px, w, x, y, color, a);
            }
        }
    }

    /// <summary>塗りつぶし、または線だけの角丸長方形。</summary>
    static void RoundedRect(
        Color[] px, int w, int h, Vector2 center, Vector2 half, float radius, bool filled, Color color)
    {
        float stroke = Mathf.Max(2.5f, Mathf.Min(half.x, half.y) * 0.3f);
        int x0 = Mathf.Max(0, (int)(center.x - half.x - 2f));
        int x1 = Mathf.Min(w - 1, (int)(center.x + half.x + 2f));
        int y0 = Mathf.Max(0, (int)(center.y - half.y - 2f));
        int y1 = Mathf.Min(h - 1, (int)(center.y + half.y + 2f));

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                float d = RoundedRectDistance(new Vector2(x + 0.5f, y + 0.5f), center, half, radius);
                float a = filled
                    ? Mathf.Clamp01(-d + 1f)
                    : Mathf.Clamp01(Mathf.Min(-d, d + stroke) + 1f);

                Blend(px, w, x, y, color, a);
            }
        }
    }

    /// <summary>角丸長方形の符号付き距離。内側が負。</summary>
    static float RoundedRectDistance(Vector2 point, Vector2 center, Vector2 half, float radius)
    {
        float dx = Mathf.Abs(point.x - center.x) - (half.x - radius);
        float dy = Mathf.Abs(point.y - center.y) - (half.y - radius);
        return new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude
            + Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;
    }

    static void Blend(Color[] px, int w, int x, int y, Color color, float coverage)
    {
        if (coverage <= 0f)
            return;

        int i = y * w + x;
        float sa = color.a * Mathf.Clamp01(coverage);
        Color dst = px[i];
        float outA = sa + dst.a * (1f - sa);
        if (outA <= 0f)
        {
            px[i] = new Color(0f, 0f, 0f, 0f);
            return;
        }

        px[i] = new Color(
            (color.r * sa + dst.r * dst.a * (1f - sa)) / outA,
            (color.g * sa + dst.g * dst.a * (1f - sa)) / outA,
            (color.b * sa + dst.b * dst.a * (1f - sa)) / outA,
            outA);
    }
}
