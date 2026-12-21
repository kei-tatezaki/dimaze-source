using UnityEngine;

/// <summary>
/// 手続き生成のリング系スプライト（1回作って使い回す）。
///
/// <see cref="Vortex"/> … 同心の細い輪を3本。ホイールの空き枠に薄く敷く
///   「ドレインホールで吸えばここが埋まる」の印。
/// <see cref="Ring"/> … 太めの輪1本。中央プロンプトの照準の輪に使う。
/// </summary>
public static class UiRingSprite
{
    static Sprite s_vortex;
    static Sprite s_ring;

    public static Sprite Vortex()
    {
        if (s_vortex != null)
            return s_vortex;

        s_vortex = Build("UiVortexRings", 128, new[]
        {
            // 半径（0..1）, 太さ（px）, 濃さ
            new Vector3(0.92f, 3.0f, 0.55f),
            new Vector3(0.64f, 3.0f, 0.80f),
            new Vector3(0.36f, 3.0f, 1.00f),
        }, fillCenter: 0.18f);
        return s_vortex;
    }

    public static Sprite Ring()
    {
        if (s_ring != null)
            return s_ring;

        s_ring = Build("UiRingThick", 128, new[] { new Vector3(0.9f, 6f, 1f) }, fillCenter: 0f);
        return s_ring;
    }

    static Sprite Build(string name, int size, Vector3[] rings, float fillCenter)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        float half = size * 0.5f;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float a = 0f;
                for (int i = 0; i < rings.Length; i++)
                {
                    float r = rings[i].x * (half - 2f);
                    float w = rings[i].y * 0.5f;
                    float edge = Mathf.Clamp01(w + 0.75f - Mathf.Abs(dist - r));
                    a = Mathf.Max(a, edge * rings[i].z);
                }

                // 中心は少しだけ暗く沈める（渦の「口」）。
                if (fillCenter > 0f)
                {
                    float inner = rings[rings.Length - 1].x * (half - 2f);
                    if (dist < inner)
                        a = Mathf.Max(a, fillCenter * (1f - dist / inner));
                }

                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
