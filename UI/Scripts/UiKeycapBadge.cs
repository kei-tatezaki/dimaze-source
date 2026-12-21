using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 操作キーの刻印を「キーキャップ」（白地の角丸＋黒文字）にする。
///
/// <b>なぜ文字だけではだめなのか。</b>
/// 枠の隅に細い白文字で <c>R</c> と置いただけだと、アイコンの一部か装飾に見えて
/// 「このボタンで出る」と読まれない。ゲームの操作表示は、ほぼ例外なく
/// <b>押せる物の形</b>（キーやボタンの外形）で描かれている ―― 形が付いて初めて
/// 文字が「押すもの」になる。
///
/// 使い方: 既存の TextMeshProUGUI を渡すと、その親の直下に角丸の地を作り、
/// 文字をその中へ移す。参照（Inspector の keyLabel など）はそのまま使える。
/// 文字が変わったら <see cref="Refresh"/> で幅を合わせ直す（R → R2 など）。
/// </summary>
public static class UiKeycapBadge
{
    public const string BackgroundName = "KeycapBg";

    static Sprite s_rounded;

    /// <summary>キーキャップの見た目。</summary>
    [System.Serializable]
    public struct Style
    {
        [Tooltip("置く角（0..1）。(1,0) なら右下。")]
        public Vector2 anchor;

        [Tooltip("角からのずらし（親の単位）。角に中心を置き、少し内側へ寄せる。")]
        public Vector2 offset;

        [Tooltip("キャップの高さ。幅は文字に合わせて伸びる（最小は高さと同じ＝正方形）。")]
        public float height;

        [Tooltip("文字の大きさ。")]
        public float fontSize;

        public Color background;
        public Color text;

        public static Style Default(Vector2 anchor, Vector2 offset, float height) => new()
        {
            anchor = anchor,
            offset = offset,
            height = height,
            fontSize = height * 0.66f,
            // 真鍮キャップ（UiTheme.KeyCap）へは白を掛ける。文字は墨。
            background = Color.white,
            text = UiTheme.TextOnBrass,
        };
    }

    /// <summary>
    /// <paramref name="label"/> をキーキャップにする。何度呼んでもよい（2回目以降は整えるだけ）。
    /// </summary>
    public static Image Apply(TextMeshProUGUI label, Style style)
    {
        if (label == null)
            return null;

        Image bg = ResolveBackground(label);
        if (bg == null)
        {
            Transform parent = label.transform.parent;
            if (parent == null)
                return null;

            var go = new GameObject(BackgroundName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, false);
            bg = go.GetComponent<Image>();
            label.transform.SetParent(go.transform, false);
        }

        Sprite brassCap = UiTheme.KeyCap;
        bg.sprite = brassCap != null ? brassCap : GetRoundedSprite();
        bg.type = Image.Type.Sliced;
        bg.pixelsPerUnitMultiplier = (brassCap != null ? 72f : 64f) / Mathf.Max(8f, style.height);
        bg.color = style.background;
        bg.raycastTarget = false;

        RectTransform bgRect = bg.rectTransform;
        bgRect.anchorMin = bgRect.anchorMax = style.anchor;
        bgRect.pivot = new Vector2(0.5f, 0.5f);
        bgRect.anchoredPosition = style.offset;
        bgRect.localScale = Vector3.one;
        bgRect.localRotation = Quaternion.identity;

        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.localScale = Vector3.one;
        labelRect.localRotation = Quaternion.identity;

        label.enableAutoSizing = false;
        label.font = UiTheme.FontNumeric;
        label.fontSize = style.fontSize;
        label.fontStyle = FontStyles.Normal;
        label.alignment = TextAlignmentOptions.Center;
        label.color = style.text;
        label.margin = Vector4.zero;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        Thicken(label, 0.32f);

        bgRect.sizeDelta = new Vector2(style.height, style.height);
        Refresh(label);
        return bg;
    }

    /// <summary>
    /// 文字に合わせて幅を直し、空なら地ごと消す。
    /// 選ばれていない枠は刻印が空になるので、そのとき白い角丸だけが残らないようにする。
    /// </summary>
    public static void Refresh(TextMeshProUGUI label)
    {
        Image bg = ResolveBackground(label);
        if (bg == null)
            return;

        bool hasText = !string.IsNullOrEmpty(label.text);
        if (bg.enabled != hasText)
            bg.enabled = hasText;

        if (!hasText)
            return;

        RectTransform bgRect = bg.rectTransform;
        float height = bgRect.sizeDelta.y;
        float wanted = Mathf.Max(height, label.GetPreferredValues(label.text).x + height * 0.5f);
        if (!Mathf.Approximately(bgRect.sizeDelta.x, wanted))
            bgRect.sizeDelta = new Vector2(wanted, height);
    }

    /// <summary>地を一番手前へ。クールダウンの覆いより上に出したいときに呼ぶ。</summary>
    public static void BringToFront(TextMeshProUGUI label)
    {
        Image bg = ResolveBackground(label);
        if (bg != null)
            bg.transform.SetAsLastSibling();
    }

    /// <summary>
    /// 文字を太らせる（SDF の Face Dilate）。
    /// 使っている可変フォントの既定ウェイトは細く、小さいキャップの中だと
    /// 黒のはずの字がにじんで灰色に見える。fontMaterial はこのラベル専用の複製なので、
    /// ほかの文字には影響しない。
    /// </summary>
    public static void Thicken(TextMeshProUGUI label, float dilate)
    {
        if (label == null || !Application.isPlaying)
            return;

        Material mat = label.fontMaterial;
        if (mat != null && mat.HasProperty(ShaderUtilities.ID_FaceDilate))
            mat.SetFloat(ShaderUtilities.ID_FaceDilate, dilate);
    }

    static Image ResolveBackground(TextMeshProUGUI label)
    {
        if (label == null)
            return null;

        Transform parent = label.transform.parent;
        if (parent != null && parent.name == BackgroundName)
            return parent.GetComponent<Image>();

        return null;
    }

    /// <summary>
    /// 角丸（外周に濃い縁取り）を1枚だけ作って使い回す。9スライスで伸ばす。
    /// 縁取りが無いと、明るい床の上で白い地が背景に溶ける。
    /// </summary>
    public static Sprite GetRoundedSprite()
    {
        if (s_rounded != null)
            return s_rounded;

        const int Size = 64;
        const float Radius = 16f;
        const float Outline = 3.5f;

        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = "UiKeycapRounded",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                // 角丸矩形までの符号付き距離（内側が負）。
                float px = x + 0.5f, py = y + 0.5f;
                float qx = Mathf.Abs(px - Size * 0.5f) - (Size * 0.5f - Radius);
                float qy = Mathf.Abs(py - Size * 0.5f) - (Size * 0.5f - Radius);
                float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                float d = outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - Radius;

                float alpha = Mathf.Clamp01(0.5f - d);
                float fill = Mathf.Clamp01(-(d + Outline) + 0.5f);
                byte v = (byte)Mathf.RoundToInt(Mathf.Lerp(18f, 255f, fill));
                pixels[y * Size + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        s_rounded = Sprite.Create(
            tex,
            new Rect(0f, 0f, Size, Size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(Radius + 2f, Radius + 2f, Radius + 2f, Radius + 2f));
        s_rounded.name = "UiKeycapRounded";
        s_rounded.hideFlags = HideFlags.HideAndDontSave;
        return s_rounded;
    }
}
