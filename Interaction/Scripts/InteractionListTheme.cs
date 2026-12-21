using UnityEngine;

/// <summary>
/// インタラクションリスト UI の配色とスプライトを一元管理する。
/// 角丸スプライトはコード生成（9-slice）なのでテクスチャアセットは不要。
/// </summary>
[System.Serializable]
public class InteractionListTheme
{
    // 既定値は UiTheme（真鍮と墨）。行の地と選択枠は色を焼いた絵なので、ここの色は「掛け色」。
    [Header("テキスト")]
    public Color normalTextColor = UiTheme.TextSub;
    public Color selectedTextColor = UiTheme.TextStrong;

    [Header("行背景（UiTheme.Row への掛け色）")]
    public Color rowBackgroundColor = new Color(1f, 1f, 1f, 0.9f);
    public Color selectedRowBackgroundColor = Color.white;

    [Header("選択枠（UiTheme.RowSelected への掛け色）")]
    public Color accentColor = Color.white;
    [Tooltip("非選択行の不透明度")]
    [Range(0.2f, 1f)] public float unselectedAlpha = 0.82f;

    [Header("キーキャップ")]
    public Color keyCapBackgroundColor = Color.white;
    public Color keyCapTextColor = UiTheme.TextOnBrass;

    [Header("パネル")]
    public Color panelBackgroundColor = new Color(0f, 0f, 0f, 0f);

    [Header("モーション")]
    [Tooltip("選択行が右にずれる量（px）")]
    public float selectedSlideX = 14f;
    [Tooltip("選択行の拡大率")]
    public float selectedScale = 1.03f;
    [Tooltip("行の状態補間の速さ（大きいほど速い）")]
    public float rowLerpSpeed = 16f;
    [Tooltip("パネルの表示/非表示フェード秒数")]
    public float panelFadeDuration = 0.12f;
    [Tooltip("パネルが下から立ち上がる量（px）")]
    public float panelRiseY = 10f;

    [Header("使用時の退場演出")]
    [Tooltip("実行した瞬間に右へ流れる距離（px）")]
    public float useSlideOutX = 110f;
    [Tooltip("右へ流れきるまでの秒数")]
    public float useDismissDuration = 0.18f;
    [Tooltip("退場後に再表示を抑える秒数。連続で出入りしてチラつくのを防ぐ")]
    public float useDismissLockout = 0.2f;

    [Header("形状")]
    [Tooltip("行背景の角丸半径（px）")]
    public float rowCornerRadius = 8f;
    [Tooltip("アクセントバーの幅（px）")]
    public float accentBarWidth = 4f;
    [Tooltip("アクセントバーの上下マージン（px）")]
    public float accentBarInsetY = 8f;
    [Tooltip("キーキャップの幅（px）")]
    public float keyCapWidth = 30f;
    [Tooltip("キーキャップの高さ（px）")]
    public float keyCapHeight = 30f;
}

/// <summary>
/// 角丸矩形スプライトのランタイム生成とキャッシュ。
/// </summary>
public static class InteractionListSprites
{
    const int TextureSize = 64;

    static Sprite s_rounded;
    static Sprite s_pill;

    /// <summary>汎用の角丸パネル用スプライト（9-slice）。</summary>
    public static Sprite Rounded
    {
        get
        {
            if (s_rounded == null)
                s_rounded = Build(TextureSize, TextureSize * 0.25f, "InteractionList_Rounded");
            return s_rounded;
        }
    }

    /// <summary>完全な丸端のバー用スプライト（9-slice）。</summary>
    public static Sprite Pill
    {
        get
        {
            if (s_pill == null)
                s_pill = Build(TextureSize, TextureSize * 0.5f, "InteractionList_Pill");
            return s_pill;
        }
    }

    static Sprite Build(int size, float radius, string name)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

        var pixels = new Color32[size * size];
        float r = Mathf.Clamp(radius, 1f, size * 0.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;

                // 角丸矩形の符号付き距離（内側が負）
                float dx = Mathf.Max(Mathf.Abs(px - size * 0.5f) - (size * 0.5f - r), 0f);
                float dy = Mathf.Max(Mathf.Abs(py - size * 0.5f) - (size * 0.5f - r), 0f);
                float dist = Mathf.Sqrt(dx * dx + dy * dy) - r;

                // 1px 幅でアンチエイリアス
                float alpha = Mathf.Clamp01(0.5f - dist);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        float border = Mathf.Ceil(r) + 1f;
        var sprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(border, border, border, border));
        sprite.name = name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
