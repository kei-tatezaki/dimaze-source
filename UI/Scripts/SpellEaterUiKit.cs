using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>スペルイーターまわりの UI（成長の HUD・入れ替え・図鑑）を実行時に組むための小道具（2026-11-12）。色は UiTheme。</summary>
public static class SpellEaterUiKit
{
    static TMP_FontAsset s_font;
    static Sprite s_circle, s_ring, s_thickRing;

    public static TMP_FontAsset Font
    {
        get
        {
            if (s_font != null) return s_font;
            TMP_FontAsset any = null;
            foreach (var t in Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t.font == null) continue;
                if (any == null) any = t.font;
                string n = t.font.name.ToLowerInvariant();
                if (n.Contains("jp") || n.Contains("noto") || n.Contains("japan") || n.Contains("gothic") || n.Contains("mplus") || n.Contains("zen")) { s_font = t.font; break; }
            }
            if (s_font == null) s_font = any != null ? any : TMP_Settings.defaultFontAsset;
            return s_font;
        }
    }

    public static Sprite Circle => s_circle != null ? s_circle : (s_circle = MakeCircle(64, 0f));
    public static Sprite Ring => s_ring != null ? s_ring : (s_ring = MakeCircle(128, 0.16f));
    /// <summary>太い輪（照準まわりの生え直しの輪など、小さくても見える太さ）。</summary>
    public static Sprite ThickRing => s_thickRing != null ? s_thickRing : (s_thickRing = MakeCircle(128, 0.26f));

    static Sprite MakeCircle(int size, float ring)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.Clamp01((1f - d) * size * 0.5f);
                if (ring > 0f) a *= Mathf.Clamp01((d - (1f - ring)) * size * 0.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    public static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    public static Image Img(string name, Transform parent, Color c, Sprite sprite = null)
    {
        var rt = Rect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite; img.color = c; img.raycastTarget = false;
        return img;
    }

    public static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color c, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        var rt = Rect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (Font != null) t.font = Font;
        t.text = text; t.fontSize = size; t.color = c; t.alignment = align; t.raycastTarget = false;
        t.enableWordWrapping = false;
        return t;
    }

    public static void Stretch(RectTransform rt, float pad = 0f)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(pad, pad); rt.offsetMax = new Vector2(-pad, -pad);
    }

    public static Canvas OverlayCanvas(string name, int order)
    {
        var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler));
        Object.DontDestroyOnLoad(go);
        var c = go.GetComponent<Canvas>(); c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = order;
        var s = go.GetComponent<CanvasScaler>(); s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; s.referenceResolution = new Vector2(1920, 1080); s.matchWidthOrHeight = 0.5f;
        return c;
    }

    /// <summary>魔法の色（つぼみの色）。属性の色、無ければ予兆の色。</summary>
    /// <summary>
    /// 魔法の名前・説明（2026-11-13 夜は画面が日本語だけだったので日本語に固定していた）。
    /// 2026-11-14 スペルイーターまわりの画面も 3 言語にしたので、設定の言語で引く。名前は互換のため JpName のまま。
    /// </summary>
    public static string JpName(PlayerSkillDefinition s)
    {
        if (s == null) return string.Empty;
        string v = GameStrings.GetIn(GameSettings.CurrentLanguage, GameStrings.SkillNameKey(s.skillId));
        return string.IsNullOrEmpty(v) ? s.ResolveDisplayName() : v;
    }

    public static string JpDesc(PlayerSkillDefinition s)
    {
        if (s == null) return string.Empty;
        string v = GameStrings.GetIn(GameSettings.CurrentLanguage, GameStrings.SkillDescriptionKey(s.skillId));
        return string.IsNullOrEmpty(v) ? s.ResolveDescription() : v;
    }

    public static Color SpellColor(PlayerSkillDefinition s)
    {
        if (s == null) return new Color(0.55f, 0.45f, 0.7f, 1f);
        switch (s.element)
        {
            case ElementMask.Fire: return new Color(1f, 0.45f, 0.25f, 1f);
            case ElementMask.Ice: return new Color(0.45f, 0.85f, 1f, 1f);
            case ElementMask.Thunder: return new Color(1f, 0.9f, 0.35f, 1f);
            case ElementMask.Poison: return new Color(0.55f, 0.9f, 0.35f, 1f);
        }
        // 属性なし（突進・魔法壁など）は名前から色を決める（同じ魔法はいつも同じ色）
        float h = (Mathf.Abs((s.skillId ?? "").GetHashCode()) % 1000) / 1000f;
        return Color.HSVToRGB(Mathf.Lerp(0.70f, 0.95f, h), 0.45f, 1f);
    }

    /// <summary>
    /// 細い縁（4 本の線）。Outline だと半透明の板の裏に縁の色の板がまるごと写って全体がその色に染まる（2026-11-12 図鑑で金色になった）ので、線で描く。
    /// </summary>
    public static void Border(RectTransform rt, Color c, float w = 2f)
    {
        void Edge(string n, Vector2 aMin, Vector2 aMax, Vector2 size)
        {
            var e = Img("Border" + n, rt, c);
            e.rectTransform.anchorMin = aMin; e.rectTransform.anchorMax = aMax; e.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            e.rectTransform.anchoredPosition = Vector2.zero; e.rectTransform.sizeDelta = size;
            e.rectTransform.SetAsLastSibling();
            e.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        }
        Edge("T", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, w));
        Edge("B", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, w));
        Edge("L", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(w, 0f));
        Edge("R", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(w, 0f));
    }
}
