using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 画面ふち用の放射グラデーションスプライトを生成・キャッシュする。
/// 被弾フラッシュと瀕死の鼓動で同じ形状を使い回すため、テクスチャを二重に持たない。
/// </summary>
public static class ScreenVignetteSpriteFactory
{
    const int TextureSize = 256;

    static readonly Dictionary<int, Sprite> s_cache = new();

    /// <summary>
    /// 中央が透明、ふちが不透明になる白スプライトを返す。着色は Image.color 側で行う。
    /// </summary>
    /// <param name="innerRadius">透明を保つ半径（0-1）。小さいほどふちが広く侵食する。</param>
    /// <param name="outerRadius">完全に不透明になる半径（0-1）。</param>
    public static Sprite Get(float innerRadius = 0.55f, float outerRadius = 1f)
    {
        innerRadius = Mathf.Clamp(innerRadius, 0f, 0.98f);
        outerRadius = Mathf.Clamp(outerRadius, innerRadius + 0.02f, 2f);

        int key = Mathf.RoundToInt(innerRadius * 1000f) * 10000 + Mathf.RoundToInt(outerRadius * 1000f);
        if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;

        Sprite created = Build(innerRadius, outerRadius);
        s_cache[key] = created;
        return created;
    }

    static Sprite Build(float innerRadius, float outerRadius)
    {
        var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
        {
            name = $"ScreenVignette_{innerRadius:F2}_{outerRadius:F2}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };

        var colors = new Color[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++)
        {
            float ny = (y / (TextureSize - 1f) - 0.5f) * 2f;
            for (int x = 0; x < TextureSize; x++)
            {
                float nx = (x / (TextureSize - 1f) - 0.5f) * 2f;
                float r = Mathf.Sqrt(nx * nx + ny * ny);

                // 注意: Unity の Mathf.SmoothStep(from, to, t) は GLSL の smoothstep とは別物で、
                // t を 0-1 の補間係数として from〜to の間の値を返す。
                // Mathf.SmoothStep(inner, outer, r) と書くと戻り値が inner を下回らず、
                // 画面中央まで inner 相当の濃さで塗り潰されてしまう（＝ふちではなく全面が曇る）。
                // 半径を先に 0-1 へ正規化してから滑らかにする。
                float t = Mathf.InverseLerp(innerRadius, outerRadius, r);
                float a = t * t * (3f - 2f * t);

                colors[y * TextureSize + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels(colors);
        tex.Apply(false, false);

        var sprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, TextureSize, TextureSize),
            new Vector2(0.5f, 0.5f),
            100f);
        sprite.name = tex.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
