using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 持ち物の枠（バックパック・アイテム欄・装備枠・左下の武器枠）の見た目をそろえる（2026-10-26）。
///
/// <para>
/// 以前は枠ごとに出自が違った。画面下のアイテム欄は真鍮の八角形（UiSlotEmpty）、
/// バックパックは白線の四角（Mini_frame1）、左下の武器枠は灰色の四角。
/// さらにレア度は「四角い色の塗り」だったので、青や紫の四角が並んで別のゲームの部品に見えていた。
/// </para>
///
/// <para>
/// ここでは <b>枠＝真鍮の八角形</b>、<b>レア度＝枠の内側をなぞる色の輪＋ごく薄い色</b> に統一する。
/// 輪は八角形の形をコードで作った白いスプライトに色を掛けて出す（真鍮の絵に色を掛けると濁るため）。
/// </para>
/// </summary>
public static class InventorySlotSkin
{
    /// <summary>空き・中身ありの枠。真鍮の縁は絵に入っているので色は白のまま。</summary>
    public static readonly Color FrameTint = Color.white;
    /// <summary>まだ開いていない枠。触れないものは真鍮より目立たせない。</summary>
    public static readonly Color LockedFrameTint = new(0.45f, 0.42f, 0.38f, 0.45f);

    const float CommonRingAlpha = 0.35f;

    static Sprite s_rarityRing;

    /// <summary>枠を真鍮の八角形にする。</summary>
    public static void ApplyFrame(Image frame, bool unlocked)
    {
        if (frame == null)
            return;

        Sprite sprite = UiTheme.SlotEmpty;
        if (sprite == null)
            return;

        frame.sprite = sprite;
        frame.type = Image.Type.Simple;
        frame.preserveAspect = false;
        frame.color = unlocked ? FrameTint : LockedFrameTint;
    }

    /// <summary>レア度の輪。enabled は呼び出し側が決める（中身が無いときは消す）。</summary>
    public static void ApplyRarityFill(Image fill, ItemRarity rarity)
    {
        if (fill == null)
            return;

        fill.sprite = RarityRing;
        fill.type = Image.Type.Simple;
        fill.preserveAspect = false;
        fill.raycastTarget = false;

        Color c = ItemRarityPalette.GetAccentColor(rarity);
        c.a = rarity == ItemRarity.Common ? CommonRingAlpha : 1f;
        fill.color = c;
    }

    /// <summary>
    /// 八角形（UiSlotEmpty と同じ角の切り方）の内側をなぞる白い輪と、ごく薄い面。
    /// 128px、角の切り落とし 14px。
    /// </summary>
    public static Sprite RarityRing
    {
        get
        {
            if (s_rarityRing != null)
                return s_rarityRing;

            const int size = 128;
            const float chamfer = 14f;
            float h = (size - 1) * 0.5f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "InventorySlotSkin_RarityRing",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float ax = Mathf.Abs(x - h);
                    float ay = Mathf.Abs(y - h);
                    // 八角形の内側への距離（px）
                    float d = Mathf.Min(h - ax, h - ay, (2f * h - chamfer - ax - ay) * 0.70710678f);
                    if (d <= 0f)
                    {
                        px[y * size + x] = new Color32(255, 255, 255, 0);
                        continue;
                    }

                    // 縁の真鍮線（約 3px）のすぐ内側に輪を引く
                    float ring = Mathf.Exp(-Mathf.Pow((d - 6.5f) / 2.4f, 2f));
                    // 面はごく薄く、下ほど少し濃い（光が上から当たる見え方）
                    float body = Mathf.Lerp(0.20f, 0.10f, y / (float)(size - 1));
                    float edgeAa = Mathf.Clamp01(d / 1.5f);
                    float a = Mathf.Clamp01(Mathf.Max(ring, body)) * edgeAa;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, true);
            s_rarityRing = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            s_rarityRing.name = "InventorySlotSkin_RarityRing";
            s_rarityRing.hideFlags = HideFlags.HideAndDontSave;
            return s_rarityRing;
        }
    }
}
