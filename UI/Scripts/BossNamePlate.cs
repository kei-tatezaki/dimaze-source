using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ボス登場の名前の帯（2026-10-17）。咆哮の頂点で画面の左下に出す。
///
/// <para>
/// 表記は層の名前（<see cref="FloorTitleCard"/>）と同じ規則。
/// 日本語: 上に英語名を飾りで添え、大きく日本語名、下に二つ名。
/// 英語: 英語名と英語の二つ名だけ。
/// </para>
/// </summary>
public sealed class BossNamePlate : MonoBehaviour
{
    // 動画に撮るとき（Time.captureDeltaTime）は 1 コマ＝その秒数で進める（2026-11-05: 撮影中は名前が一瞬で消えて見えた）
    static float PlateDt => Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime;

    CanvasGroup group;
    RectTransform card;
    TextMeshProUGUI ornamentLabel, nameLabel, subLabel;
    Image lineLeft, lineRight, band;

    public static BossNamePlate Show(string epithetJa, string nameJa, string epithetEn, string nameEn, float seconds)
    {
        var go = new GameObject("[BossNamePlate]");
        var plate = go.AddComponent<BossNamePlate>();
        plate.Build();
        bool en = GameStrings.IsLatin;   // 英語・ポルトガル語は英語名（固有名は訳さない）
        plate.nameLabel.text = en ? (nameEn ?? "") : (nameJa ?? "");
        plate.subLabel.text = en ? (epithetEn ?? "") : (epithetJa ?? "");
        string orn = en ? "" : (nameEn ?? "");
        plate.ornamentLabel.text = orn.ToUpperInvariant();
        plate.ornamentLabel.gameObject.SetActive(!string.IsNullOrEmpty(orn));
        plate.StartCoroutine(plate.CoRun(Mathf.Max(0.5f, seconds)));
        return plate;
    }

    /// <summary>
    /// 位置と使い方の一行を指定して出す（ドレインホールの取得 2026-10-18: 画面の中央下に、名前と「V 吸い込む」）。
    /// </summary>
    public static BossNamePlate Show(string epithetJa, string nameJa, string epithetEn, string nameEn, float seconds, Vector2 cardPosition, string hint)
    {
        BossNamePlate plate = Show(epithetJa, nameJa, epithetEn, nameEn, seconds);
        plate.card.anchoredPosition = cardPosition;
        plate.slideFromLeft = false;
        if (!string.IsNullOrEmpty(hint))
        {
            var box = NewImage("HintBox", plate.card, new Vector2(0f, -122f), new Vector2(330f, 50f));
            box.sprite = BandSprite;
            box.color = UiTheme.WithAlpha(UiTheme.Ink, 0.55f);
            var label = NewLabel("Hint", plate.card, new Vector2(0f, -122f), new Vector2(600f, 44f));
            UiTheme.StyleBody(label, UiTheme.TextStrong);
            label.fontSize = 30f;
            label.characterSpacing = 4f;
            label.text = hint;
        }
        return plate;
    }

    bool slideFromLeft = true;

    IEnumerator CoRun(float seconds)
    {
        // 横に滑り込みながら出る → 留まる → 薄く消える。ヒットストップ中も進むよう実時間で数える。
        float inDur = 0.45f, outDur = 0.6f;
        float hold = Mathf.Max(0f, seconds - inDur - outDur);
        yield return null; // 呼び出し側が位置を変えるのを待つ（Show の直後に変える版がある）
        Vector2 home = card.anchoredPosition;
        float t = 0f;
        while (t < inDur)
        {
            t += PlateDt;
            float k = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / inDur), 3f);
            group.alpha = k;
            card.anchoredPosition = slideFromLeft ? home + new Vector2(-60f * (1f - k), 0f) : home + new Vector2(0f, -24f * (1f - k));
            nameLabel.characterSpacing = Mathf.Lerp(40f, 12f, k);
            float w = Mathf.Lerp(0f, 140f, k);
            lineLeft.rectTransform.sizeDelta = new Vector2(w, 2f);
            lineRight.rectTransform.sizeDelta = new Vector2(w, 2f);
            yield return null;
        }
        group.alpha = 1f;
        card.anchoredPosition = home;
        t = 0f;
        while (t < hold) { t += PlateDt; yield return null; }
        t = 0f;
        while (t < outDur)
        {
            t += PlateDt;
            group.alpha = 1f - Mathf.Clamp01(t / outDur);
            yield return null;
        }
        Destroy(gameObject);
    }

    void Build()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 440;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        group.alpha = 0f;

        card = NewRect("Card", (RectTransform)transform, new Vector2(-470f, -300f), new Vector2(900f, 260f));

        band = NewImage("Band", card, new Vector2(0f, -6f), new Vector2(980f, 220f));
        band.sprite = BandSprite;
        band.color = UiTheme.WithAlpha(UiTheme.Ink, 0.7f);

        ornamentLabel = NewLabel("Ornament", card, new Vector2(0f, 62f), new Vector2(900f, 34f));
        var display = Resources.Load<TMP_FontAsset>("UiTheme/Fonts/CinzelDecorative-Bold SDF");
        if (display != null)
            ornamentLabel.font = display;
        ornamentLabel.color = UiTheme.WithAlpha(UiTheme.BrassLight, 0.85f);
        ornamentLabel.fontSize = 24f;
        ornamentLabel.characterSpacing = 16f;

        nameLabel = NewLabel("Name", card, new Vector2(0f, 4f), new Vector2(900f, 96f));
        nameLabel.font = UiTheme.FontHeading != null ? UiTheme.FontHeading : nameLabel.font;
        nameLabel.color = UiTheme.TextStrong;
        nameLabel.fontSize = 76f;
        nameLabel.characterSpacing = 12f;

        subLabel = NewLabel("Sub", card, new Vector2(0f, -66f), new Vector2(800f, 44f));
        UiTheme.StyleBody(subLabel, UiTheme.BrassLight);
        subLabel.fontSize = 28f;
        subLabel.characterSpacing = 6f;

        lineLeft = NewImage("LineL", card, new Vector2(-250f, -66f), new Vector2(0f, 2f));
        lineRight = NewImage("LineR", card, new Vector2(250f, -66f), new Vector2(0f, 2f));
        lineLeft.color = lineRight.color = UiTheme.WithAlpha(UiTheme.Brass, 0.75f);
    }

    static Sprite s_band;

    static Sprite BandSprite
    {
        get
        {
            if (s_band != null)
                return s_band;
            const int w = 256, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                float ay = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(v, 1f - v) / 0.35f));
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    float ax = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.42f));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, ax * ay));
                }
            }
            tex.Apply();
            s_band = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            return s_band;
        }
    }

    static RectTransform NewRect(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    static Image NewImage(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var img = NewRect(name, parent, pos, size).gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    static TextMeshProUGUI NewLabel(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var label = NewRect(name, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        return label;
    }
}
