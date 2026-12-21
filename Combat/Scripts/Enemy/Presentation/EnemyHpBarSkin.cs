using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 敵の頭上バー（HPSlider / DownSlider）の見た目を、実行時にプレイヤー HUD と同じ「インク × 真鍮」へ組み直す。
///
/// <para>
/// 元のプレハブは「白い背景の上に原色の赤（1,0,0）、左右 5px の隙間」で、安っぽく見えていた。
/// プレハブは Banja / Beholder / Spider / TrainingDummy などにバラバラに埋め込まれているので、
/// 1 つずつ直す代わりに、ここで同じ形に組み直す（プレハブ側の変更は不要）。
/// </para>
///
/// <para>
/// 層（奥 → 手前）：落ち影 → 真鍮の縁（HP のみ）→ インクのトラック → 帯（濃淡グラデ＋ツヤ）。
/// 帯の素材は<b>濃淡だけ</b>のグラデで、色は Image.color で乗せる。
/// HP の割合で色を変える敵（Health.useHpBarColorByRatio）も、その色のまま陰影が付く。
/// 素材はすべて手続き生成で、初回に 1 度だけ作ってキャッシュする（アセット追加なし）。
/// </para>
/// </summary>
public static class EnemyHpBarSkin
{
    public const string ShadowName = "SkinShadow";
    public const string RimName = "SkinRim";
    public const string GlossName = "SkinGloss";

    // UiTheme と同じ値（Ink / GaugeTrack / BrassDim / Hp / Amber）
    public static readonly Color Track = Hex(0x0E0B09, 0.94f);
    public static readonly Color Rim = Hex(0x8A6B36, 0.95f);
    public static readonly Color Shadow = new Color(0f, 0f, 0f, 0.55f);
    /// <summary>HP 帯の既定色。濃淡グラデ（上 1.0 → 下 0.5）を掛けるので、UiTheme.Hp より少し明るくしておく。</summary>
    public static readonly Color HpFill = Hex(0xE34A36);
    public static readonly Color DownFill = Hex(0xE8A14A);
    /// <summary>ダウンゲージのトラック。空のことが多いので HP より薄く。</summary>
    public static readonly Color DownTrack = Hex(0x0E0B09, 0.6f);
    public static readonly Color TickColor = Hex(0x0E0B09, 0.55f);
    public static readonly Color EdgeColor = new Color(1f, 0.9f, 0.8f, 0.85f);

    static Sprite s_round;
    static Sprite s_shade;
    static Sprite s_gloss;

    /// <summary>角丸の 9 スライス（白）。縁・トラック・影に使う。</summary>
    public static Sprite RoundedSprite => s_round != null ? s_round : (s_round = BuildRounded());

    /// <summary>帯用の縦グラデ（白 → 灰、濃淡のみ）。Image.color で色を乗せる。</summary>
    public static Sprite ShadeSprite => s_shade != null ? s_shade : (s_shade = BuildShade());

    /// <summary>上半分にだけ白が乗るツヤ。</summary>
    public static Sprite GlossSprite => s_gloss != null ? s_gloss : (s_gloss = BuildGloss());

    public static bool IsSkinned(Slider slider) =>
        slider != null && slider.transform.Find(ShadowName) != null;

    /// <summary>HP バーを組み直す。2 回呼んでも 1 回分しか作らない。</summary>
    public static void ApplyHp(Slider slider)
    {
        if (!Apply(slider, true))
            return;

        Image fill = slider.fillRect != null ? slider.fillRect.GetComponent<Image>() : null;
        if (fill != null)
            fill.color = HpFill;
    }

    /// <summary>
    /// ダウンゲージを組み直す。HP の副バーとして、真鍮の縁は付けない（縁が 2 本並ぶと箱が二段に見えて重い）。
    /// 色は <see cref="EnemyDownGaugeWorldBar"/> が毎フレーム塗るので、そちらへ渡す。
    /// </summary>
    public static void ApplyDown(Slider slider, EnemyDownGaugeWorldBar bar)
    {
        Apply(slider, false);
        if (bar != null)
            bar.SetPalette(DownFill, DownTrack);
    }

    static bool Apply(Slider slider, bool withRim)
    {
        if (slider == null || IsSkinned(slider))
            return false;

        Transform root = slider.transform;

        // 落ち影と縁は一番奥（Background より後ろ）
        if (withRim)
        {
            Image rim = CreateStretched(root, RimName, Rim, RoundedSprite, -1f, Vector2.zero, 6f);
            rim.transform.SetAsFirstSibling();
        }

        // 副バー（縁なし）の影はごく薄く。濃いと空のときに黒い帯が浮いて見える
        Color shadowColor = Shadow;
        if (!withRim)
            shadowColor.a *= 0.4f;
        Image shadow = CreateStretched(root, ShadowName, shadowColor, RoundedSprite,
            withRim ? -2.2f : -0.8f, new Vector2(0f, -0.6f), 4f);
        shadow.transform.SetAsFirstSibling();

        Transform bgT = root.Find("Background");
        Image bg = bgT != null ? bgT.GetComponent<Image>() : null;
        if (bg != null)
        {
            bg.sprite = RoundedSprite;
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 7f;
            bg.color = Track;
            bg.raycastTarget = false;
            RectTransform bgRect = (RectTransform)bgT;
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
        }

        if (slider.fillRect != null)
        {
            // 左右 5px の隙間をやめ、縁の内側 1px まで帯を詰める
            if (slider.fillRect.parent is RectTransform fillArea && fillArea != (RectTransform)root)
            {
                fillArea.anchorMin = Vector2.zero;
                fillArea.anchorMax = Vector2.one;
                fillArea.offsetMin = new Vector2(1f, 1f);
                fillArea.offsetMax = new Vector2(-1f, -1f);
            }

            slider.fillRect.offsetMin = Vector2.zero;
            slider.fillRect.offsetMax = Vector2.zero;

            Image fill = slider.fillRect.GetComponent<Image>();
            if (fill != null)
            {
                fill.sprite = ShadeSprite;
                fill.type = Image.Type.Simple;
                fill.raycastTarget = false;
            }

            // ツヤは帯の子にして、帯と一緒に伸び縮みさせる（空のトラックに乗ると灰色の線に見える）
            Image gloss = CreateStretched(slider.fillRect, GlossName, Color.white, GlossSprite, 0f, Vector2.zero, 1f);
            gloss.type = Image.Type.Simple;
        }

        return true;
    }

    static Image CreateStretched(Transform parent, string objectName, Color color, Sprite sprite,
        float inset, Vector2 offset, float ppuMultiplier)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset) + offset;
        rect.offsetMax = new Vector2(-inset, -inset) + offset;

        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = ppuMultiplier;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static Texture2D NewTexture(int w, int h, string name)
    {
        return new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
    }

    static Sprite BuildRounded()
    {
        const int size = 32;
        const float radius = 10f;
        Texture2D tex = NewTexture(size, size, "EnemyHpBarRounded");
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float fx = x + 0.5f, fy = y + 0.5f;
            float cx = Mathf.Clamp(fx, radius, size - radius);
            float cy = Mathf.Clamp(fy, radius, size - radius);
            float d = Vector2.Distance(new Vector2(fx, fy), new Vector2(cx, cy));
            byte a = (byte)(Mathf.Clamp01(radius - d + 0.5f) * 255f);
            px[y * size + x] = new Color32(255, 255, 255, a);
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(12, 12, 12, 12));
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    static Sprite BuildShade()
    {
        const int h = 32;
        Texture2D tex = NewTexture(4, h, "EnemyHpBarShade");
        var px = new Color32[4 * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h; // 0 = 下, 1 = 上
            float k = v > 0.55f
                ? Mathf.Lerp(0.86f, 1f, Mathf.SmoothStep(0f, 1f, (v - 0.55f) / 0.45f))
                : Mathf.Lerp(0.5f, 0.86f, Mathf.SmoothStep(0f, 1f, v / 0.55f));
            // 最上段 1 行だけ少し落として、縁に面取りの影を作る
            if (y == h - 1)
                k *= 0.9f;
            byte c = (byte)(k * 255f);
            for (int x = 0; x < 4; x++)
                px[y * 4 + x] = new Color32(c, c, c, 255);
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, 4, h), new Vector2(0.5f, 0.5f), 100f);
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    static Sprite BuildGloss()
    {
        const int h = 32;
        Texture2D tex = NewTexture(4, h, "EnemyHpBarGloss");
        var px = new Color32[4 * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            float a = v < 0.52f ? 0f : Mathf.SmoothStep(0f, 0.22f, (v - 0.52f) / 0.3f);
            if (v > 0.9f)
                a *= 0.6f;
            for (int x = 0; x < 4; x++)
                px[y * 4 + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, 4, h), new Vector2(0.5f, 0.5f), 100f);
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    static Color Hex(int rgb, float a = 1f) =>
        new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
}
