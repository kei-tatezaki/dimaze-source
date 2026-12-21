using UnityEngine;

/// <summary>
/// ミニマップ／拡大地図に出す「鍵持ち」専用アイコン。
///
/// 以前は帰還ゲートのアイコンを流用して色だけ金にしていたが、
/// 同じ形が別の意味で 2 つ並ぶと、プレイヤーはどちらもゲートだと読む。
/// 鍵持ちだけは<b>形で別物だと分かる</b>必要があるので、鍵の形を持たせる。
///
/// 解決順は既存の <see cref="DungeonMapGateIcons"/> に合わせて
/// 「インスペクタ指定 → Resources → コード生成」の 3 段。
/// アートが用意できていなくても必ず何かが出る。
/// </summary>
public static class DungeonMapKeyIcon
{
    const string ResourcePath = "MinimapKeyholder";

    static Sprite resourceIcon;
    static Sprite generatedIcon;
    static bool resourceLookedUp;

    public static Sprite Resolve(Sprite customIcon)
    {
        if (customIcon != null)
            return customIcon;

        if (!resourceLookedUp)
        {
            resourceLookedUp = true;
            resourceIcon = Resources.Load<Sprite>(ResourcePath);
        }

        if (resourceIcon != null)
            return resourceIcon;

        EnsureGenerated();
        return generatedIcon;
    }

    static void EnsureGenerated()
    {
        if (generatedIcon != null)
            return;

        generatedIcon = CreateKeySprite(
            new Color(1f, 0.86f, 0.34f, 1f),
            new Color(0.42f, 0.28f, 0.04f, 1f),
            "MinimapKeyholderGenerated");
    }

    /// <summary>
    /// 32px の鍵。輪（ドーナツ）＋軸＋刃 2 枚。
    /// ミニマップは 20px 前後で表示されるので、これ以上情報を足すと潰れる。
    /// </summary>
    static Sprite CreateKeySprite(Color fill, Color outline, string name)
    {
        const int size = 32;
        var pixels = new Color32[size * size];
        Color32 fill32 = fill;
        Color32 outline32 = outline;
        var clear = new Color32(0, 0, 0, 0);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size - 0.5f;
                float ny = (y + 0.5f) / size - 0.5f;

                bool inside = IsInsideKeyShape(nx, ny);
                bool border = inside && IsKeyBorder(nx, ny);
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

    /// <summary>
    /// 弓は上、軸は下へ。刃は右側。地図上で回転させないので向きは固定でよい。
    ///
    /// public なのは HUD の鍵スロット（DungeonKeySlotUI）と形を共有するため。
    /// 地図のマーカーと手持ち表示で鍵の形が違うと、同じ物だと結び付かない。
    /// 引数は中心を原点とした -0.5〜0.5 の正規化座標。
    /// </summary>
    public static bool IsInsideKeyShape(float nx, float ny)
    {
        // 弓（輪）: 中心 (0, 0.24) の環
        float bx = nx;
        float by = ny - 0.24f;
        float r = Mathf.Sqrt(bx * bx + by * by);
        if (r <= 0.21f)
            return r >= 0.09f;

        // 軸
        if (ny <= 0.10f && ny >= -0.44f && Mathf.Abs(nx) <= 0.055f)
            return true;

        // 刃 2 枚（右側）
        if (ny >= -0.16f && ny <= -0.06f && nx >= 0.0f && nx <= 0.22f)
            return true;
        if (ny >= -0.40f && ny <= -0.30f && nx >= 0.0f && nx <= 0.17f)
            return true;

        return false;
    }

    static bool IsKeyBorder(float nx, float ny)
    {
        const float epsilon = 0.045f;
        return !IsInsideKeyShape(nx - epsilon, ny)
            || !IsInsideKeyShape(nx + epsilon, ny)
            || !IsInsideKeyShape(nx, ny - epsilon)
            || !IsInsideKeyShape(nx, ny + epsilon);
    }
}
