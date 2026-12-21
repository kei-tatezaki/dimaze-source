using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 操作ガイド／チュートリアル用の glyph 背景・デバイスアイコンを実行時生成する。
/// 文字は TMP で重ねる（KeyCap 系）。
/// </summary>
public static class InputGlyphVisualFactory
{
    enum SpriteKind
    {
        KeyCap,
        KeyCapWide,
        MouseBody,
        MouseButtonLeft,
        MouseButtonMiddle,
        MouseButtonRight,
        StickBase,
        StickTilt,
        FaceButton,
        ShoulderButton,
        ArrowUp,
        ArrowRight,
        ArrowRotate,
        SeparatorSlash,
        MotionArc,
    }

    static readonly Dictionary<SpriteKind, Sprite> Cache = new();

    public static Sprite KeyCapBackground => Get(SpriteKind.KeyCap);
    public static Sprite KeyCapWideBackground => Get(SpriteKind.KeyCapWide);
    public static Sprite MouseBody => Get(SpriteKind.MouseBody);
    public static Sprite MouseButtonLeft => Get(SpriteKind.MouseButtonLeft);
    public static Sprite MouseButtonMiddle => Get(SpriteKind.MouseButtonMiddle);
    public static Sprite MouseButtonRight => Get(SpriteKind.MouseButtonRight);
    public static Sprite StickBase => Get(SpriteKind.StickBase);
    public static Sprite StickTilt => Get(SpriteKind.StickTilt);
    public static Sprite FaceButtonBackground => Get(SpriteKind.FaceButton);
    public static Sprite ShoulderButtonBackground => Get(SpriteKind.ShoulderButton);
    public static Sprite ArrowUp => Get(SpriteKind.ArrowUp);
    public static Sprite ArrowRight => Get(SpriteKind.ArrowRight);
    public static Sprite ArrowRotate => Get(SpriteKind.ArrowRotate);
    public static Sprite SeparatorSlash => Get(SpriteKind.SeparatorSlash);
    public static Sprite MotionArc => Get(SpriteKind.MotionArc);

    static Sprite Get(SpriteKind kind)
    {
        if (Cache.TryGetValue(kind, out Sprite cached) && cached != null)
            return cached;

        Sprite created = kind switch
        {
            // キーキャップは UiTheme の真鍮キャップ（面取り・9 スライス）。読めないときだけ作る。
            SpriteKind.KeyCap => UiTheme.KeyCap != null ? UiTheme.KeyCap : CreateRoundedRect(72, 72, new Color(0.93f, 0.95f, 0.98f, 1f), new Color(0.55f, 0.62f, 0.72f, 1f), 0.22f),
            SpriteKind.KeyCapWide => UiTheme.KeyCapWide != null ? UiTheme.KeyCapWide : CreateRoundedRect(160, 72, new Color(0.93f, 0.95f, 0.98f, 1f), new Color(0.55f, 0.62f, 0.72f, 1f), 0.18f),
            SpriteKind.MouseBody => CreateMouseBody(false, false, false),
            SpriteKind.MouseButtonLeft => CreateMouseBody(true, false, false),
            SpriteKind.MouseButtonMiddle => CreateMouseBody(false, true, false),
            SpriteKind.MouseButtonRight => CreateMouseBody(false, false, true),
            SpriteKind.StickBase => CreateStickBase(),
            SpriteKind.StickTilt => CreateStickTilt(),
            SpriteKind.FaceButton => CreateCircle(72, new Color(0.22f, 0.58f, 0.95f, 1f), new Color(0.12f, 0.34f, 0.62f, 1f)),
            SpriteKind.ShoulderButton => CreateRoundedRect(96, 56, new Color(0.32f, 0.36f, 0.42f, 1f), new Color(0.12f, 0.14f, 0.18f, 1f), 0.28f),
            SpriteKind.ArrowUp => CreateArrow(new Vector2(0f, 1f)),
            SpriteKind.ArrowRight => CreateArrow(new Vector2(1f, 0f)),
            SpriteKind.ArrowRotate => CreateRotateArrow(),
            SpriteKind.SeparatorSlash => CreateSlash(),
            SpriteKind.MotionArc => CreateMotionArc(),
            _ => CreateRoundedRect(72, 72, Color.white, Color.gray, 0.2f),
        };

        Cache[kind] = created;
        return created;
    }

    static Sprite CreateRoundedRect(int width, int height, Color fill, Color border, float radiusRatio)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        float radius = Mathf.Min(width, height) * radiusRatio;
        var pixels = new Color[width * height];
        Vector2 center = new Vector2(width * 0.5f, height * 0.5f);
        Vector2 half = new Vector2(width * 0.5f - 1f, height * 0.5f - 1f);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = Mathf.Abs(x - center.x + 0.5f) - half.x + radius;
                float dy = Mathf.Abs(y - center.y + 0.5f) - half.y + radius;
                float outside = Mathf.Max(dx, dy);
                float alpha = outside <= 0f ? 1f : Mathf.Clamp01(1f - outside);

                bool edge = alpha > 0.05f && alpha < 0.98f;
                pixels[y * width + x] = edge ? border : fill;
                pixels[y * width + x].a = alpha;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
    }

    static Sprite CreateCircle(int size, Color fill, Color border)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        float radius = size * 0.42f;
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float alpha = Mathf.Clamp01(radius + 1.5f - dist);
                bool edge = dist > radius - 2f && dist <= radius + 1f;
                pixels[y * size + x] = edge ? border : fill;
                pixels[y * size + x].a = alpha;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    static Sprite CreateMouseBody(bool left, bool middle, bool right)
    {
        const int width = 128;
        const int height = 168;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        // 生成りの本体に真鍮の押し位置（UiTheme）。かつての白×水色はキーキャップの真鍮と並ぶと浮いていた。
        Color bodyTop = new Color(0.93f, 0.89f, 0.82f, 1f);
        Color bodyBottom = new Color(0.73f, 0.68f, 0.60f, 1f);
        Color border = new Color(0.36f, 0.29f, 0.19f, 1f);
        Color shadow = new Color(0.05f, 0.04f, 0.03f, 0.35f);
        Color highlight = UiTheme.Brass;
        Color highlightGlow = UiTheme.WithAlpha(UiTheme.Brass, 0.45f);
        Color wheel = new Color(0.55f, 0.49f, 0.40f, 1f);
        var pixels = new Color[width * height];

        Vector2 center = new Vector2(width * 0.5f, height * 0.46f);
        float halfW = width * 0.36f;
        float halfH = height * 0.42f;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float nx = (x + 0.5f - center.x) / halfW;
                float ny = (y + 0.5f - center.y) / halfH;
                float dome = 1f - nx * nx - Mathf.Max(0f, ny) * ny * 0.72f;
                float alpha = dome > 0f ? Mathf.Clamp01(dome * 2.8f) : 0f;

                Color color = Color.clear;
                if (alpha > 0f)
                {
                    float gradient = Mathf.Clamp01((y / (float)(height - 1)) * 1.1f);
                    color = Color.Lerp(bodyTop, bodyBottom, gradient);

                    bool topHalf = ny > -0.05f;
                    if (topHalf)
                    {
                        if (left && nx < -0.04f)
                            color = Color.Lerp(color, highlight, 0.82f);
                        else if (middle && Mathf.Abs(nx) <= 0.11f)
                            color = Color.Lerp(color, highlight, 0.82f);
                        else if (right && nx > 0.04f)
                            color = Color.Lerp(color, highlight, 0.82f);
                    }

                    if (topHalf && Mathf.Abs(nx) < 0.025f && ny > 0.08f && ny < 0.55f)
                        color = wheel;

                    bool edge = alpha > 0.12f && alpha < 0.92f;
                    if (edge)
                        color = border;
                }

                float shadowDist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center + new Vector2(0f, -height * 0.08f));
                if (alpha <= 0f && shadowDist < halfW * 1.05f && y < center.y)
                {
                    float shadowAlpha = Mathf.Clamp01(1f - shadowDist / (halfW * 1.05f)) * shadow.a;
                    color = shadow;
                    alpha = shadowAlpha;
                }

                if (left && nx < -0.04f && ny > -0.05f && alpha > 0.5f)
                {
                    float glow = Mathf.Clamp01(1.2f - Vector2.Distance(new Vector2(nx, ny), new Vector2(-0.28f, 0.22f)));
                    color = Color.Lerp(color, highlightGlow, glow * 0.55f);
                }
                else if (middle && Mathf.Abs(nx) <= 0.11f && ny > -0.05f && alpha > 0.5f)
                {
                    float glow = Mathf.Clamp01(1.2f - Vector2.Distance(new Vector2(nx, ny), new Vector2(0f, 0.24f)));
                    color = Color.Lerp(color, highlightGlow, glow * 0.55f);
                }
                else if (right && nx > 0.04f && ny > -0.05f && alpha > 0.5f)
                {
                    float glow = Mathf.Clamp01(1.2f - Vector2.Distance(new Vector2(nx, ny), new Vector2(0.28f, 0.22f)));
                    color = Color.Lerp(color, highlightGlow, glow * 0.55f);
                }

                if (topHalfDivider(nx, ny))
                    color = border;

                pixels[y * width + x] = color;
                pixels[y * width + x].a = alpha;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.42f), 100f);

        static bool topHalfDivider(float nx, float ny)
        {
            if (ny < 0.02f || ny > 0.58f)
                return false;

            return Mathf.Abs(nx) < 0.018f || Mathf.Abs(nx - 0.22f) < 0.012f || Mathf.Abs(nx + 0.22f) < 0.012f;
        }
    }

    static Sprite CreateStickBase()
    {
        const int size = 96;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float outer = size * 0.42f;
        float inner = size * 0.16f;
        var pixels = new Color[size * size];
        Color ring = new Color(0.35f, 0.4f, 0.48f, 1f);
        Color fill = new Color(0.18f, 0.2f, 0.26f, 1f);
        Color dot = new Color(0.45f, 0.85f, 1f, 1f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                Color color = Color.clear;
                if (dist <= outer && dist >= inner)
                    color = ring;
                else if (dist < inner)
                    color = fill;
                else if (Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center + new Vector2(10f, 8f)) <= size * 0.11f)
                    color = dot;

                pixels[y * size + x] = color;
                pixels[y * size + x].a = color.a > 0f ? 1f : 0f;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    static Sprite CreateStickTilt() => CreateStickBase();

    static Sprite CreateArrow(Vector2 direction)
    {
        const int size = 96;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        Vector2 dir = direction.normalized;
        Vector2 perp = new Vector2(-dir.y, dir.x);
        var pixels = new Color[size * size];
        Color color = new Color(0.45f, 0.88f, 1f, 1f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) - center;
                float along = Vector2.Dot(p, dir);
                float side = Mathf.Abs(Vector2.Dot(p, perp));
                float head = size * 0.34f;
                float shaft = size * 0.12f;
                bool inside = along > -head * 0.35f && along < head && side <= shaft * (1f - along / head * 0.35f);
                pixels[y * size + x] = inside ? color : Color.clear;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    static Sprite CreateRotateArrow()
    {
        const int size = 96;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        var pixels = new Color[size * size];
        Color color = new Color(0.45f, 0.88f, 1f, 1f);
        float radius = size * 0.28f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) - center;
                float dist = p.magnitude;
                float angle = Mathf.Atan2(p.y, p.x);
                bool arc = dist >= radius - 5f && dist <= radius + 5f && angle > -2.4f && angle < 0.8f;
                bool head = Vector2.Distance(p, new Vector2(radius * 0.65f, radius * 0.75f)) < 10f;
                pixels[y * size + x] = arc || head ? color : Color.clear;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    static Sprite CreateMotionArc()
    {
        const int width = 280;
        const int height = 140;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        var pixels = new Color[width * height];
        Color stroke = new Color(0.96f, 0.98f, 1f, 0.95f);
        const float thickness = 4.5f;

        Vector2 p0 = new Vector2(width * 0.1f, height * 0.22f);
        Vector2 p1 = new Vector2(width * 0.5f, height * 0.92f);
        Vector2 p2 = new Vector2(width * 0.9f, height * 0.22f);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float minDist = float.MaxValue;
                const int samples = 48;
                for (int i = 0; i <= samples; i++)
                {
                    float t = i / (float)samples;
                    Vector2 point = EvaluateQuadraticBezier(p0, p1, p2, t);
                    minDist = Mathf.Min(minDist, Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), point));
                }

                pixels[y * width + x] = minDist <= thickness ? stroke : Color.clear;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
    }

    static Vector2 EvaluateQuadraticBezier(Vector2 a, Vector2 b, Vector2 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }

    static Sprite CreateSlash()
    {
        const int width = 32;
        const int height = 72;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        var pixels = new Color[width * height];
        Color color = new Color(0.75f, 0.82f, 0.92f, 0.95f);
        for (int y = 0; y < height; y++)
        {
            int cx = Mathf.RoundToInt((1f - y / (float)(height - 1)) * (width - 8) + 4f);
            for (int x = cx - 2; x <= cx + 2; x++)
            {
                if (x < 0 || x >= width)
                    continue;
                pixels[y * width + x] = color;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
    }
}
