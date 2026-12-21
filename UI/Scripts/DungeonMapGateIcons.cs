using UnityEngine;

/// <summary>
/// ミニマップ／拡大地図用の階段ゲート UI アイコン。未設定時は Resources → 簡易生成の順で解決する。
/// </summary>
public static class DungeonMapGateIcons
{
    const string GateResourcePath = "MinimapGate";

    static Sprite generatedGateIcon;
    static Sprite gateResourceIcon;

    /// <summary>階段部屋の進行ゲート（FloorAscendGateInteractable）用のポータル型アイコン。</summary>
    public static Sprite ResolveFloorAscendGateIcon(Sprite customIcon)
    {
        if (customIcon != null)
            return customIcon;

        if (gateResourceIcon == null)
            gateResourceIcon = Resources.Load<Sprite>(GateResourcePath);

        if (gateResourceIcon != null)
            return gateResourceIcon;

        if (generatedGateIcon == null)
        {
            generatedGateIcon = CreatePortalSprite(
                new Color(0.35f, 0.92f, 1f, 1f),
                new Color(0.08f, 0.38f, 0.62f, 1f),
                "MinimapFloorAscendGate");
        }

        return generatedGateIcon;
    }

    static Sprite CreatePortalSprite(Color fill, Color outline, string name)
    {
        const int size = 24;
        var pixels = new Color32[size * size];
        Color32 fill32 = fill;
        Color32 outline32 = outline;
        Color32 clear = new Color32(0, 0, 0, 0);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size - 0.5f;
                float ny = (y + 0.5f) / size - 0.5f;
                bool inside = IsInsidePortalShape(nx, ny);
                bool border = inside && IsPortalBorder(nx, ny);
                pixels[y * size + x] = inside ? (border ? outline32 : fill32) : clear;
            }
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, false);

        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    static bool IsInsidePortalShape(float nx, float ny)
    {
        float absX = Mathf.Abs(nx);
        if (ny > 0.36f)
            return absX <= 0.34f && ny <= 0.42f;

        if (ny >= -0.06f)
            return absX <= 0.36f;

        float t = Mathf.InverseLerp(-0.06f, -0.4f, ny);
        float halfWidth = Mathf.Lerp(0.36f, 0.1f, t);
        return absX <= halfWidth;
    }

    static bool IsPortalBorder(float nx, float ny)
    {
        const float epsilon = 0.055f;
        return !IsInsidePortalShape(nx - epsilon, ny)
            || !IsInsidePortalShape(nx + epsilon, ny)
            || !IsInsidePortalShape(nx, ny - epsilon)
            || !IsInsidePortalShape(nx, ny + epsilon);
    }
}
