using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スキルアイコンの左上に属性の印を出す（2026-10-22 本人「属性をスキルアイコンの左上とかに書いたほうがいい。
/// 水と風以外は既存の鉱石の属性のアイコンに合わせて」）。
/// 炎・雷・氷は鉱石の HUD アイコン（<see cref="ElementCatalog.Entry.hudIcon"/>）、水は水の鉱石（旧・毒）のアイコン、風は <see cref="ElementCatalog.windIcon"/>。
/// 暗い丸の上に属性の色で塗った印を重ねる。属性の無い技は隠す。
/// </summary>
public static class SkillElementBadge
{
    const string BadgeName = "ElementBadge";
    static Sprite s_disc;

    /// <summary>icon の子に印を作って（無ければ）、skill の属性に合わせる。</summary>
    public static void Apply(Image icon, PlayerSkillDefinition skill, float sizeRatio = 0.5f)
    {
        if (icon == null) return;
        Transform t = icon.transform.Find(BadgeName);
        Sprite glyph = null;
        Color tint = Color.white;
        if (skill != null && icon.enabled)
            Resolve(skill.element, out glyph, out tint);

        if (glyph == null)
        {
            if (t != null) t.gameObject.SetActive(false);
            return;
        }

        Image disc, mark;
        if (t == null)
        {
            var go = new GameObject(BadgeName, typeof(RectTransform));
            go.transform.SetParent(icon.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            disc = go.AddComponent<Image>();
            disc.sprite = Disc();
            disc.raycastTarget = false;
            var mg = new GameObject("Glyph", typeof(RectTransform));
            mg.transform.SetParent(go.transform, false);
            var mrt = (RectTransform)mg.transform;
            mrt.anchorMin = new Vector2(0.16f, 0.16f);
            mrt.anchorMax = new Vector2(0.84f, 0.84f);
            mrt.offsetMin = mrt.offsetMax = Vector2.zero;
            mark = mg.AddComponent<Image>();
            mark.preserveAspect = true;
            mark.raycastTarget = false;
            t = go.transform;
        }
        else
        {
            disc = t.GetComponent<Image>();
            mark = t.Find("Glyph").GetComponent<Image>();
        }

        t.gameObject.SetActive(true);
        var r = (RectTransform)t;
        Rect ir = ((RectTransform)icon.transform).rect;
        float size = Mathf.Max(10f, Mathf.Min(ir.width, ir.height) * sizeRatio);
        r.sizeDelta = new Vector2(size, size);
        r.anchoredPosition = new Vector2(-size * 0.12f, size * 0.12f);
        float a = icon.color.a;
        disc.color = new Color(1f, 1f, 1f, a);
        mark.sprite = glyph;
        mark.color = new Color(tint.r, tint.g, tint.b, a);
    }

    /// <summary>属性 → 印と色。複数あるときは 炎 → 水 → 風 → 雷 → 氷 の順で 1 つ。</summary>
    public static bool Resolve(ElementMask m, out Sprite glyph, out Color tint)
    {
        glyph = null;
        tint = Color.white;
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || m == ElementMask.None) return false;
        // 2026-10-28 水 → 氷（古い技の「水」は氷の印）
        if ((m & ElementMask.Water) != 0) m = (m & ~ElementMask.Water) | ElementMask.Ice;
        if ((m & ElementMask.Fire) != 0) { glyph = Icon(cat, ElementKind.Fire); tint = new Color(1f, 0.55f, 0.2f); }
        else if ((m & ElementMask.Poison) != 0) { glyph = Icon(cat, ElementKind.Poison); tint = new Color(0.45f, 0.75f, 1f); }
        else if ((m & ElementMask.Wind) != 0) { glyph = cat.windIcon; tint = new Color(0.5f, 1f, 0.78f); }
        else if ((m & ElementMask.Thunder) != 0) { glyph = Icon(cat, ElementKind.Thunder); tint = new Color(1f, 0.92f, 0.4f); }
        else if ((m & ElementMask.Ice) != 0) { glyph = Icon(cat, ElementKind.Ice); tint = new Color(0.7f, 0.95f, 1f); }
        else if ((m & ElementMask.Grass) != 0) { glyph = Icon(cat, ElementKind.Grass); tint = new Color(0.55f, 0.95f, 0.4f); }   // 2026-11-16 草
        return glyph != null;
    }

    static Sprite Icon(ElementCatalog cat, ElementKind k)
    {
        ElementCatalog.Entry e = cat.Get(k);
        return e != null ? e.hudIcon : null;
    }

    static Sprite Disc()
    {
        if (s_disc != null) return s_disc;
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ElementBadgeDisc" };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01((1f - d) * N * 0.5f);
                // 暗い丸＋縁に細い明るい輪（アイコンの上でも読めるように）
                float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.88f) * 14f);
                Color fill = new Color(0.05f, 0.05f, 0.07f, 0.85f);
                Color rim = new Color(0.85f, 0.85f, 0.85f, 1f);
                Color c = Color.Lerp(fill, rim, ring);
                c.a *= a;
                px[y * N + x] = c;
            }
        tex.SetPixels(px);
        tex.Apply();
        s_disc = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return s_disc;
    }
}
