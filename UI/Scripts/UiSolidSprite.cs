using UnityEngine;

/// <summary>
/// 塗り用の白1色スプライト。
///
/// Unity の <see cref="UnityEngine.UI.Image"/> は sprite が null だと
/// <c>Image.Type.Filled</c> を無視して単純な四角を描くため、
/// クールダウンの扇形やワイプが一切動かない。
/// Inspector でスプライトを割り当てていない Image に、これを噛ませる。
/// </summary>
public static class UiSolidSprite
{
    static Sprite s_sprite;

    public static Sprite Get()
    {
        if (s_sprite != null)
            return s_sprite;

        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false)
        {
            name = "UiSolidWhite",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };

        var pixels = new Color32[16];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(255, 255, 255, 255);

        texture.SetPixels32(pixels);
        texture.Apply(false, false);

        s_sprite = Sprite.Create(texture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
        s_sprite.name = "UiSolidWhite";
        s_sprite.hideFlags = HideFlags.HideAndDontSave;
        return s_sprite;
    }
}
