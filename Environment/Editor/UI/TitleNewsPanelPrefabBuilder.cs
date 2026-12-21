#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトル画面右側（お知らせ・フィードバック・アイコン列・版数）のプレハブを組み立てて TitleScene に置く。
/// メニュー: RogueAI / Title / Rebuild News Panel Prefab
///
/// 普段はプレハブを直接いじって調整する。これを実行すると作り直すので、手で直したぶんは消える。
/// 押せる部品はピボットを中央にしてある（ホバーの拡大が真ん中から効く。左上だと右下へ膨らんで隣に被る）。
/// 2026-10-13: 実行時に組み立てていた TitleNewsPanel.BuildAll から移した。
/// </summary>
public static class TitleNewsPanelPrefabBuilder
{
    const string MenuPath = "RogueAI/Title/Rebuild News Panel Prefab";
    public const string PrefabPath = "Assets/_Project/RogueAI/Scenes/Title/Prefabs/TitleNewsPanel.prefab";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";
    const string ResDir = "TitleNews/";

    // 1920x1080 基準
    const float RightMargin = 116f;   // 右端のアイコン列のぶん空ける
    const float TopMargin = 88f;
    const float ContentWidth = 640f;
    const float Pad = 16f;
    const float IconSize = 60f;
    const float IconStep = 76f;
    const float IconRight = 26f;
    const float IconTop = 150f;

    [MenuItem(MenuPath)]
    static void RebuildFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null
            && !EditorUtility.DisplayDialog("News Panel", "プレハブを作り直します。手で直した位置や大きさは消えます。", "作り直す", "やめる"))
            return;
        string msg = Rebuild();
        EditorUtility.DisplayDialog("News Panel", msg, "OK");
    }

    /// <summary>プレハブを作り直し、TitleScene に置き直して保存する。結果の説明を返す。</summary>
    public static string Rebuild()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != TitleScenePath)
            return "TitleScene を開いてから実行してください。";

        // ── プレハブを組み立てる ──
        var root = new GameObject("TitleNewsPanel", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var panel = root.AddComponent<TitleNewsPanel>();
        panel.bannerJa = Resources.Load<Sprite>(ResDir + "banner_v0100_ja");
        panel.bannerEn = Resources.Load<Sprite>(ResDir + "banner_v0100_en");
        panel.iconTop = IconTop;
        panel.iconStep = IconStep;
        panel.content = new List<Button>();
        panel.icons = new List<Button>();

        float newsHeight = BuildNewsCard(panel, rt);
        BuildFeedbackCard(panel, rt, TopMargin + newsHeight + 18f);
        BuildIconColumn(panel, rt);
        BuildVersionLabel(panel, rt);

        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefabPath));
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        if (prefab == null)
            return "プレハブの保存に失敗しました。";

        // ── シーンに置く ──
        var controller = Object.FindFirstObjectByType<TitleSceneController>(FindObjectsInactive.Include);
        if (controller == null)
            return "TitleSceneController が見つかりません。";
        var so = new SerializedObject(controller);
        var settingsButton = so.FindProperty("settingsButton").objectReferenceValue as Button;
        Canvas canvas = settingsButton != null ? settingsButton.GetComponentInParent<Canvas>() : null;
        if (canvas == null)
            return "タイトルの Canvas が見つかりません。";

        foreach (var old in Object.FindObjectsByType<TitleNewsPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Object.DestroyImmediate(old.gameObject);

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, canvas.rootCanvas.transform);
        instance.transform.SetAsLastSibling();

        so.FindProperty("newsPanel").objectReferenceValue = instance.GetComponent<TitleNewsPanel>();
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return "作り直しました: " + PrefabPath;
    }

    // ───────────────────────── 組み立て ─────────────────────────

    static float BuildNewsCard(TitleNewsPanel panel, Transform parent)
    {
        RectTransform card = NewRect("News", parent);
        AnchorTopRight(card, new Vector2(-RightMargin, -TopMargin));
        AddImage(card, null, UiTheme.WithAlpha(UiTheme.Ink, 0.93f)).raycastTarget = false;

        float y = -Pad;

        // 見出し: メガホン＋「お知らせ」、右に Next Fest の札
        RectTransform icon = NewRect("Icon", card);
        Place(icon, Pad, y - 4f, 30f, 30f);
        AddImage(icon, Load("icon_megaphone"), UiTheme.BrassLight).raycastTarget = false;

        RectTransform head = NewRect("Heading", card);
        Place(head, Pad + 40f, y, 300f, 40f);
        AddKeyText(head, UiTheme.FontHeading, 30f, UiTheme.BrassLight, TextAlignmentOptions.MidlineLeft, "title.news.heading");

        RectTransform pill = NewRect("NextFestBadge", card);
        pill.anchorMin = pill.anchorMax = new Vector2(1f, 1f);
        pill.pivot = new Vector2(1f, 1f);
        pill.anchoredPosition = new Vector2(-Pad, y - 4f);
        pill.sizeDelta = new Vector2(330f, 32f);
        AddImage(pill, null, UiTheme.WithAlpha(UiTheme.VoidDark, 0.95f)).raycastTarget = false;
        AddFrame(pill, UiTheme.VoidLight, 1.5f);
        RectTransform pt = NewRect("Text", pill);
        Fill(pt, 10f, 0f);
        AddKeyText(pt, UiTheme.FontBodyBold, 18f, UiTheme.TextStrong, TextAlignmentOptions.Center, "title.news.nextfest");
        panel.nextFestBadge = pill.gameObject;

        y -= 48f;

        // バナー（押すとお知らせ）
        float bannerH = ContentWidth * 9f / 16f;
        RectTransform bannerRect = NewRect("Banner", card);
        PlaceCentered(bannerRect, Pad, y, ContentWidth, bannerH);
        Image banner = AddImage(bannerRect, panel.bannerJa != null ? panel.bannerJa : panel.bannerEn, Color.white);
        banner.preserveAspect = false;
        panel.banner = banner;
        RectTransform bannerFrame = NewRect("Frame", bannerRect);
        Fill(bannerFrame, 0f, 0f);
        Image frameHot = AddFrame(bannerFrame, UiTheme.BrassDim, 2f);
        Button bannerButton = MakeButton(bannerRect.gameObject, banner, false, CommunityLinks.Kind.News);
        AddHover(bannerRect.gameObject, frameHot, UiTheme.BrassDim, UiTheme.BrassLight, null, bannerRect, 1.015f);
        panel.content.Add(bannerButton);
        y -= bannerH + 10f;

        // 3 行
        AddNewsRow(panel, card, ref y, "NEW", UiTheme.KeyGold, UiTheme.TextOnBrass, "title.news.row1", "11.16", CommunityLinks.Kind.News);
        AddNewsRow(panel, card, ref y, "EVENT", UiTheme.Void, UiTheme.TextStrong, "title.news.row2", "10.27", CommunityLinks.Kind.Store);
        AddNewsRow(panel, card, ref y, "INFO", UiTheme.Stamina, UiTheme.TextOnBrass, "title.news.row3", "10.18", CommunityLinks.Kind.Discord);

        float height = -y + Pad - 6f;
        card.sizeDelta = new Vector2(ContentWidth + Pad * 2f, height);
        AddFrame(card, UiTheme.WithAlpha(UiTheme.BrassDeep, 0.9f), 1.5f);
        return height;
    }

    static void AddNewsRow(TitleNewsPanel panel, RectTransform card, ref float y, string tag, Color tagColor, Color tagText, string textKey, string date, CommunityLinks.Kind kind)
    {
        const float h = 46f;
        RectTransform row = NewRect("Row " + tag, card);
        PlaceCentered(row, Pad, y, ContentWidth, h);
        Color normal = UiTheme.WithAlpha(UiTheme.Surface, 0.98f);
        Image bg = AddImage(row, null, normal);

        RectTransform pill = NewRect("Tag", row);
        Place(pill, 10f, -10f, 72f, 26f);
        AddImage(pill, null, tagColor).raycastTarget = false;
        RectTransform pt = NewRect("Text", pill);
        Fill(pt, 0f, 0f);
        AddPlainText(pt, UiTheme.FontBodyBold, 16f, tagText, TextAlignmentOptions.Center, tag);

        RectTransform label = NewRect("Label", row);
        Place(label, 96f, 0f, ContentWidth - 96f - 70f, h);
        TMP_Text t = AddKeyText(label, UiTheme.FontBody, 20f, UiTheme.TextBody, TextAlignmentOptions.MidlineLeft, textKey);
        t.overflowMode = TextOverflowModes.Ellipsis;

        RectTransform d = NewRect("Date", row);
        Place(d, ContentWidth - 66f, 0f, 56f, h);
        AddPlainText(d, UiTheme.FontNumeric, 17f, UiTheme.TextSub, TextAlignmentOptions.MidlineRight, date);

        Button b = MakeButton(row.gameObject, bg, false, kind);
        AddHover(row.gameObject, bg, normal, UiTheme.SurfaceLight, null, null, 1f);
        panel.content.Add(b);
        y -= h + 6f;
    }

    static void BuildFeedbackCard(TitleNewsPanel panel, Transform parent, float top)
    {
        const float h = 206f;
        RectTransform card = NewRect("Feedback", parent);
        AnchorTopRight(card, new Vector2(-RightMargin, -top));
        card.sizeDelta = new Vector2(ContentWidth + Pad * 2f, h);
        AddImage(card, null, UiTheme.WithAlpha(UiTheme.Ink, 0.95f)).raycastTarget = false;
        AddFrame(card, UiTheme.WithAlpha(UiTheme.BrassDeep, 0.9f), 1.5f);

        // 上の真鍮の帯
        RectTransform bar = NewRect("Accent", card);
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.anchoredPosition = Vector2.zero;
        bar.sizeDelta = new Vector2(0f, 4f);
        AddImage(bar, null, UiTheme.Brass).raycastTarget = false;

        RectTransform dia = NewRect("Diamond", card);
        Place(dia, Pad + 2f, -Pad - 12f, 18f, 18f);
        AddImage(dia, UiTheme.Diamond, UiTheme.Brass).raycastTarget = false;

        RectTransform head = NewRect("Heading", card);
        Place(head, Pad + 30f, -Pad, ContentWidth - 30f, 44f);
        AddKeyText(head, UiTheme.FontHeading, 32f, UiTheme.BrassLight, TextAlignmentOptions.MidlineLeft, "title.feedback.heading");

        RectTransform body = NewRect("Body", card);
        Place(body, Pad + 2f, -Pad - 50f, ContentWidth - 4f, 58f);
        TMP_Text bt = AddKeyText(body, UiTheme.FontBody, 19f, UiTheme.TextBody, TextAlignmentOptions.TopLeft, "title.feedback.body");
        bt.textWrappingMode = TextWrappingModes.Normal;

        float bw = (ContentWidth - 12f) * 0.5f;
        panel.feedbackSteam = AddFeedbackButton(card, Pad, -Pad - 118f, bw, "icon_bug", "title.feedback.steam",
            UiTheme.Brass, UiTheme.BrassLight, UiTheme.TextOnBrass, CommunityLinks.Kind.Feedback);
        panel.feedbackDiscord = AddFeedbackButton(card, Pad + bw + 12f, -Pad - 118f, bw, "icon_chat", "title.feedback.discord",
            UiTheme.VoidDark, UiTheme.Void, UiTheme.TextStrong, CommunityLinks.Kind.Discord);
    }

    static Button AddFeedbackButton(RectTransform card, float x, float y, float w, string iconName, string key,
        Color normal, Color hot, Color textColor, CommunityLinks.Kind kind)
    {
        const float h = 56f;
        RectTransform r = NewRect("Button " + key, card);
        PlaceCentered(r, x, y, w, h);
        Image bg = AddImage(r, null, normal);

        RectTransform ic = NewRect("Icon", r);
        Place(ic, 18f, -(h - 28f) * 0.5f, 28f, 28f);
        AddImage(ic, Load(iconName), textColor).raycastTarget = false;

        RectTransform lt = NewRect("Label", r);
        Place(lt, 56f, 0f, w - 66f, h);
        AddKeyText(lt, UiTheme.FontBodyBold, 21f, textColor, TextAlignmentOptions.MidlineLeft, key);

        Button b = MakeButton(r.gameObject, bg, false, kind);
        AddHover(r.gameObject, bg, normal, hot, null, r, 1.03f);
        return b;
    }

    static void BuildIconColumn(TitleNewsPanel panel, Transform parent)
    {
        var items = new List<(string icon, string key, bool wishlist, CommunityLinks.Kind kind)>
        {
            ("icon_star", "wishlist.button", true, CommunityLinks.Kind.Store),
            ("icon_chat", "community.discord", false, CommunityLinks.Kind.Discord),
            ("icon_x", "community.x", false, CommunityLinks.Kind.X),
            ("icon_play", "community.youtube", false, CommunityLinks.Kind.YouTube),
            ("icon_bug", "community.feedback", false, CommunityLinks.Kind.Feedback),
        };

        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            RectTransform r = NewRect("Icon " + it.key, parent);
            r.anchorMin = r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(IconSize, IconSize);
            r.anchoredPosition = new Vector2(-IconRight - IconSize * 0.5f, -IconTop - IconStep * i - IconSize * 0.5f);

            Image bg = AddImage(r, Load("circle"), UiTheme.WithAlpha(UiTheme.Ink, 0.9f));
            RectTransform ring = NewRect("Ring", r);
            Fill(ring, 0f, 0f);
            Image ringImg = AddImage(ring, Load("ring"), UiTheme.BrassDim);
            ringImg.raycastTarget = false;
            RectTransform glyph = NewRect("Glyph", r);
            Fill(glyph, 16f, 16f);
            AddImage(glyph, Load(it.icon), UiTheme.TextStrong).raycastTarget = false;

            // 名前（選んでいる間だけ左に出す）
            RectTransform tip = NewRect("Tip", r);
            tip.anchorMin = tip.anchorMax = new Vector2(0f, 0.5f);
            tip.pivot = new Vector2(1f, 0.5f);
            tip.anchoredPosition = new Vector2(-10f, 0f);
            tip.sizeDelta = new Vector2(10f, 36f);
            AddImage(tip, null, UiTheme.WithAlpha(UiTheme.Ink, 0.88f)).raycastTarget = false;
            AddFrame(tip, UiTheme.BrassDim, 1.5f);
            RectTransform tt = NewRect("Text", tip);
            Fill(tt, 14f, 0f);
            TMP_Text tipText = AddKeyText(tt, UiTheme.FontBodyBold, 19f, UiTheme.TextStrong, TextAlignmentOptions.Center, it.key);
            var fitter = tipText.GetComponent<TitleNewsText>();
            fitter.fitWidth = tip;
            fitter.fitPadding = 30f;
            fitter.Apply();
            tip.gameObject.SetActive(false);

            Button b = MakeButton(r.gameObject, bg, it.wishlist, it.kind);
            AddHover(r.gameObject, ringImg, UiTheme.BrassDim, UiTheme.BrassLight, tip.gameObject, r, 1.1f);
            panel.icons.Add(b);
        }
    }

    static void BuildVersionLabel(TitleNewsPanel panel, Transform parent)
    {
        RectTransform r = NewRect("Version", parent);
        r.anchorMin = r.anchorMax = new Vector2(1f, 0f);
        r.pivot = new Vector2(1f, 0f);
        r.anchoredPosition = new Vector2(-24f, 14f);
        r.sizeDelta = new Vector2(400f, 28f);
        string v = Application.version.Replace("-demo", "");
        panel.versionLabel = AddPlainText(r, UiTheme.FontNumeric, 17f, UiTheme.TextMuted, TextAlignmentOptions.BottomRight, "DEMO  v" + v);
    }

    // ───────────────────────── 部品 ─────────────────────────

    static Sprite Load(string name) => Resources.Load<Sprite>(ResDir + name);

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5; // UI
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    static void AnchorTopRight(RectTransform r, Vector2 pos)
    {
        r.anchorMin = r.anchorMax = new Vector2(1f, 1f);
        r.pivot = new Vector2(1f, 1f);
        r.anchoredPosition = pos;
    }

    /// <summary>親の左上から (x, y) に置く（y は下向きに負）。ピボットは左上。押さない部品用。</summary>
    static void Place(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
        r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = new Vector2(x, y);
        r.sizeDelta = new Vector2(w, h);
    }

    /// <summary><see cref="Place"/> と同じ場所に、ピボットを中央にして置く。ホバーで拡大する部品用。</summary>
    static void PlaceCentered(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = new Vector2(x + w * 0.5f, y - h * 0.5f);
        r.sizeDelta = new Vector2(w, h);
    }

    static void Fill(RectTransform r, float padX, float padY)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(padX, padY);
        r.offsetMax = new Vector2(-padX, -padY);
    }

    static Image AddImage(RectTransform r, Sprite sprite, Color color)
    {
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        return img;
    }

    /// <summary>細い枠（4 本の線）。戻り値は色を変えるための代表（上の線）。</summary>
    static Image AddFrame(RectTransform r, Color color, float width)
    {
        var holder = NewRect("FrameLines", r);
        Fill(holder, 0f, 0f);
        var tint = holder.gameObject.AddComponent<FrameTint>();
        tint.lines = new Image[4];
        for (int i = 0; i < 4; i++)
        {
            RectTransform l = NewRect("L" + i, holder);
            switch (i)
            {
                case 0: l.anchorMin = new Vector2(0f, 1f); l.anchorMax = new Vector2(1f, 1f); l.pivot = new Vector2(0.5f, 1f); l.sizeDelta = new Vector2(0f, width); break;
                case 1: l.anchorMin = new Vector2(0f, 0f); l.anchorMax = new Vector2(1f, 0f); l.pivot = new Vector2(0.5f, 0f); l.sizeDelta = new Vector2(0f, width); break;
                case 2: l.anchorMin = new Vector2(0f, 0f); l.anchorMax = new Vector2(0f, 1f); l.pivot = new Vector2(0f, 0.5f); l.sizeDelta = new Vector2(width, 0f); break;
                default: l.anchorMin = new Vector2(1f, 0f); l.anchorMax = new Vector2(1f, 1f); l.pivot = new Vector2(1f, 0.5f); l.sizeDelta = new Vector2(width, 0f); break;
            }
            l.anchoredPosition = Vector2.zero;
            Image img = AddImage(l, null, color);
            img.raycastTarget = false;
            tint.lines[i] = img;
        }
        tint.lines[0].gameObject.AddComponent<FrameTintRelay>().owner = tint;
        return tint.lines[0];
    }

    static TMP_Text AddPlainText(RectTransform r, TMP_FontAsset font, float size, Color color, TextAlignmentOptions align, string text)
    {
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null)
            t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        t.text = text;
        return t;
    }

    /// <summary>GameStrings のキーで出す文言（言語を切り替えると差し替わる）。</summary>
    static TMP_Text AddKeyText(RectTransform r, TMP_FontAsset font, float size, Color color, TextAlignmentOptions align, string key)
    {
        TMP_Text t = AddPlainText(r, font, size, color, align, GameStrings.Get(key));
        r.gameObject.AddComponent<TitleNewsText>().key = key;
        return t;
    }

    static Button MakeButton(GameObject go, Graphic target, bool wishlist, CommunityLinks.Kind kind)
    {
        var b = go.AddComponent<Button>();
        b.transition = Selectable.Transition.None;
        b.targetGraphic = target;
        var link = go.AddComponent<TitleNewsLink>();
        link.wishlist = wishlist;
        link.kind = kind;
        return b;
    }

    static void AddHover(GameObject go, Graphic target, Color normal, Color hot, GameObject showWhenHot, RectTransform scaleTarget, float scale)
    {
        var h = go.AddComponent<TitleNewsHover>();
        h.target = target;
        h.normal = normal;
        h.hot = hot;
        h.showWhenHot = showWhenHot;
        h.scaleTarget = scaleTarget;
        h.hotScale = scale;
    }
}
#endif
