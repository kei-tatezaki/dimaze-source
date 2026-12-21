#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ESC メニュー・アップグレードショップ・設定画面の見た目を UiTheme（墨の地・真鍮の枠・明朝の見出し）に揃える（2026-10-13）。
/// 配置（位置・大きさ）は変えない。ESC メニューのボタンだけは大きさと左端をそろえる（もとはばらばらだった）。
/// メニュー: RogueAI / UI / Restyle Menus (UiTheme)
///
/// 当てる先（同じ規則を全部に当てる。入れ子のプレハブに上書きが大量にあるので、元だけ直しても反映されない）:
///   PouchUpgradePage / StaminaUpgradePage / SettingsPanel の各プレハブ
///   Main Canvas（MenuPanel・GuildUpgradeShopPanel・中のページ・SettingsPanel）
///   TitleScene の SettingsPanel
/// 何度実行しても同じ結果になる。
/// </summary>
public static class UiThemeRestyle
{
    const string MenuPath = "RogueAI/UI/Restyle Menus (UiTheme)";
    const string Dir = "Assets/_Project/RogueAI/UI/Prefabs/";
    const string TitleScenePath = "Assets/_Project/RogueAI/Scenes/TitleScene.unity";

    // ESC メニューのボタン
    static readonly string[] MenuButtons = { "BackButton", "SettingButton", "TitleButton", "FinishButton" };
    static readonly Vector2 MenuButtonSize = new Vector2(420f, 76f);
    const float MenuButtonX = 290f;
    const float MenuButtonFont = 30f;

    [MenuItem(MenuPath)]
    static void RunFromMenu()
    {
        EditorUtility.DisplayDialog("Restyle", RunAll(), "OK");
    }

    public static string RunAll()
    {
        var log = new StringBuilder();

        EditPrefab(Dir + "PouchUpgradePage.prefab", root => RestylePouchPage(root.transform), log);
        EditPrefab(Dir + "StaminaUpgradePage.prefab", root => RestyleStaminaPage(root.transform), log);
        EditPrefab(Dir + "SettingsPanel.prefab", root => RestyleSettings(root.transform), log);
        EditPrefab(Dir + "GuildShopBuyListRow.prefab", root => RestyleBuyRow(root.transform), log);
        EditPrefab(Dir + "Main Canvas.prefab", root =>
        {
            Transform menu = root.transform.Find("MenuPanel");
            if (menu != null) RestyleMenu(menu);
            Transform shop = root.transform.Find("GuildUpgradeShopPanel");
            if (shop != null) RestyleUpgradeShop(shop);
            Transform settings = root.transform.Find("SettingsPanel");
            if (settings != null) RestyleSettings(settings);
            Transform backpack = root.transform.Find("BackPackPanel");
            if (backpack != null) RestyleBackpackAndShop(backpack);
        }, log);

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path == TitleScenePath)
        {
            int n = 0;
            foreach (SettingsMenuPanel panel in Object.FindObjectsByType<SettingsMenuPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                RestyleSettings(panel.transform);
                n++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            log.AppendLine("TitleScene の設定パネル: " + n);
        }
        else
        {
            log.AppendLine("TitleScene が開いていないので、タイトルの設定パネルは未処理");
        }

        return log.ToString();
    }

    static void EditPrefab(string path, System.Action<GameObject> edit, StringBuilder log)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            log.AppendLine("済: " + System.IO.Path.GetFileName(path));
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ───────────────────────── ESC メニュー ─────────────────────────

    public static void RestyleMenu(Transform menu)
    {
        foreach (string name in MenuButtons)
        {
            var rect = menu.Find(name) as RectTransform;
            if (rect == null)
                continue;

            rect.localScale = Vector3.one;
            rect.sizeDelta = MenuButtonSize;
            rect.anchoredPosition = new Vector2(MenuButtonX, rect.anchoredPosition.y);

            TMP_Text label = rect.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                RectTransform lr = label.rectTransform;
                lr.localScale = Vector3.one;
                lr.anchorMin = Vector2.zero;
                lr.anchorMax = Vector2.one;
                lr.offsetMin = new Vector2(16f, 0f);
                lr.offsetMax = new Vector2(-16f, 0f);
            }

            UiThemeStyler.StyleButton(rect.GetComponent<Button>(), UiThemeButton.Variant.Normal, MenuButtonFont, headingFont: true);
        }

        Transform guide = menu.Find("MenuOperationGuidePanel");
        if (guide != null)
        {
            UiThemeStyler.StylePanel(guide.GetComponent<Image>(), 0.95f);
            foreach (TMP_Text t in guide.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t.name == "Label")
                    UiThemeStyler.StyleBody(t, UiTheme.TextBody);
            }
        }
    }

    // ───────────────────────── アップグレードショップ ─────────────────────────

    public static void RestyleUpgradeShop(Transform shop)
    {
        UiThemeStyler.StylePanel(shop.GetComponent<Image>(), 0.97f);

        UiThemeStyler.StyleHeading(FindText(shop, "GuildUpgradeHubTitle"), 30f);
        UiThemeStyler.StyleBody(FindText(shop, "GuildUpgradeHubHint"), UiTheme.TextSub);

        StyleButtonAt(shop, "GuildUpgradeBackButton", UiThemeButton.Variant.Quiet, 18f, false);
        StyleButtonAt(shop, "GuildUpgradeCloseButton", UiThemeButton.Variant.Quiet, 28f, false);
        StyleButtonAt(shop, "CategoryButtonTemplate", UiThemeButton.Variant.Normal, 22f, true);

        Transform host = shop.Find("CategoryPageHost");
        if (host != null)
        {
            Transform pouch = host.Find("PouchUpgradePage");
            if (pouch != null) RestylePouchPage(pouch);
            Transform stamina = host.Find("StaminaUpgradePage");
            if (stamina != null) RestyleStaminaPage(stamina);
        }
    }

    public static void RestylePouchPage(Transform page)
    {
        UiThemeStyler.StyleHeading(FindText(page, "TitleText"), 32f);
        UiThemeStyler.StyleBody(FindText(page, "HotbarHeader"), UiTheme.TextStrong, bold: true);
        UiThemeStyler.StyleBody(FindText(page, "BackpackHeader"), UiTheme.TextStrong, bold: true);
        UiThemeStyler.StyleBody(FindText(page, "PurchaseHeader"), UiTheme.TextSub);
        UiThemeStyler.StyleBody(FindText(page, "MissingCatalogText"), UiTheme.TextSub);

        // 枠の見本。バックパックのスロットと同じ浮き彫りの枠にする。
        Transform slot = page.Find("SlotButtonTemplate");
        if (slot != null)
        {
            UiThemeStyler.StyleSlot(slot.GetComponent<Image>());
            TMP_Text number = slot.GetComponentInChildren<TMP_Text>(true);
            if (number != null)
            {
                if (UiTheme.FontNumeric != null)
                    number.font = UiTheme.FontNumeric;
                number.fontStyle = FontStyles.Normal;
                number.color = UiTheme.TextSub;
            }
        }

        StyleButtonAt(page, "PurchaseButtonTemplate", UiThemeButton.Variant.Accent, 18f, false);
    }

    public static void RestyleStaminaPage(Transform page)
    {
        UiThemeStyler.StyleHeading(FindText(page, "TitleText"), 32f);
        UiThemeStyler.StyleBody(FindText(page, "MissingCatalogText"), UiTheme.TextSub);

        foreach (Transform row in page)
        {
            if (!row.name.StartsWith("Row_"))
                continue;

            Transform info = row.Find("InfoPanel");
            if (info != null)
            {
                UiThemeStyler.StyleRow(info.GetComponent<Image>());
                UiThemeStyler.StyleBody(FindText(info, "TitleLabel"), UiTheme.TextStrong, bold: true);
                UiThemeStyler.StyleBody(FindText(info, "ValueLabel"), UiTheme.BrassLight);
                UiThemeStyler.StyleBody(FindText(info, "NextLabel"), UiTheme.TextSub);
            }

            StyleButtonAt(row, "PurchaseButton", UiThemeButton.Variant.Accent, 18f, false);
        }
    }

    // ───────────────────────── バックパック・売却・購買 ─────────────────────────

    public static void RestyleBackpackAndShop(Transform backpack)
    {
        StyleButtonAt(backpack, "BackPackCloseButton", UiThemeButton.Variant.Quiet, 32f, false);
        Transform footer = backpack.Find("BackpackFooter");
        if (footer != null)
            StyleButtonAt(footer, "BackpackCloseAllButton", UiThemeButton.Variant.Quiet, 20f, false);

        Transform box = backpack.Find("ItemBoxPanel");
        if (box == null)
            return;

        Transform sell = box.Find("GuildShopSellBar");
        if (sell != null)
        {
            UiThemeStyler.StylePanel(sell.GetComponent<Image>(), 0.97f);
            UiThemeStyler.StyleHeading(FindText(sell, "GuildShopSellTitle"), 30f);
            UiThemeStyler.StyleBody(FindText(sell, "GuildShopSellSummary"), UiTheme.TextStrong);
            UiThemeStyler.StyleBody(FindText(sell, "GuildShopSellHint"), UiTheme.TextSub);
            StyleButtonAt(sell, "GuildShopSellCancelButton", UiThemeButton.Variant.Normal, 20f, false);
            StyleButtonAt(sell, "GuildShopSellConfirmButton", UiThemeButton.Variant.Accent, 20f, false);
        }

        Transform buy = box.Find("GuildShopBuyPanel");
        if (buy != null)
        {
            UiThemeStyler.StylePanel(buy.GetComponent<Image>(), 0.97f);
            UiThemeStyler.StyleHeading(FindText(buy, "GuildShopBuyTitle"), 30f);
            UiThemeStyler.StyleBody(FindText(buy, "GuildShopBuyWalletText"), UiTheme.BrassLight, bold: true);
            StyleButtonAt(buy, "GuildShopBuyCloseButton", UiThemeButton.Variant.Quiet, 24f, false);
            // 配置済みの行（あれば）
            foreach (Transform t in buy.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("GuildShopBuyListRow"))
                    RestyleBuyRow(t);
        }
    }

    public static void RestyleBuyRow(Transform row)
    {
        UiThemeStyler.StyleRow(row.GetComponent<Image>());
        Transform info = row.Find("InfoColumn");
        if (info != null)
        {
            UiThemeStyler.StyleBody(FindText(info, "NameText"), UiTheme.TextStrong, bold: true);
            UiThemeStyler.StyleBody(FindText(info, "PriceText"), UiTheme.BrassLight, bold: true);
            UiThemeStyler.StyleBody(FindText(info, "StockText"), UiTheme.TextSub);
        }
        StyleButtonAt(row, "BuyButton", UiThemeButton.Variant.Accent, 20f, false);
    }

    // ───────────────────────── 設定 ─────────────────────────

    static readonly Color SegmentIdle = UiTheme.SurfaceLight;
    static readonly Color SegmentHover = new Color(0.29f, 0.25f, 0.21f, 1f);

    public static void RestyleSettings(Transform root)
    {
        Transform dialog = FindDeep(root, "SettingsDialog");
        if (dialog != null)
            UiThemeStyler.StylePanel(dialog.GetComponent<Image>(), 0.98f);

        Transform divider = FindDeep(root, "TabDivider");
        if (divider != null)
        {
            Image d = divider.GetComponent<Image>();
            if (d != null) d.color = SettingsPanelTheme.TabDivider;
        }

        // タブ（文字だけのタブ。選択中は明るい真鍮）
        foreach (SettingsTabButtonUI tab in root.GetComponentsInChildren<SettingsTabButtonUI>(true))
        {
            SetColor(tab, "inactiveColor", SettingsPanelTheme.TabInactive);
            SetColor(tab, "activeColor", SettingsPanelTheme.TabActive);
            SetColor(tab, "hoverColor", SettingsPanelTheme.TabHover);
            TMP_Text label = tab.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                if (UiTheme.FontHeading != null) label.font = UiTheme.FontHeading;
                label.fontStyle = FontStyles.Normal;
                label.color = SettingsPanelTheme.TabInactive;
            }
        }

        foreach (SettingsPanelCloseButtonUI close in root.GetComponentsInChildren<SettingsPanelCloseButtonUI>(true))
        {
            SetColor(close, "normalColor", SettingsPanelTheme.TabInactive);
            SetColor(close, "hoverColor", SettingsPanelTheme.TabHover);
            TMP_Text label = close.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                if (UiTheme.FontHeading != null) label.font = UiTheme.FontHeading;
                label.fontStyle = FontStyles.Normal;
                label.color = SettingsPanelTheme.TabInactive;
            }
        }

        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("SectionHeader_"))
                UiThemeStyler.StyleHeading(t.GetComponent<TMP_Text>(), 24f);
            else if (t.name.StartsWith("SettingRow_"))
                RestyleSettingRow(t);
            else if (t.name == "Footer")
                RestyleFooter(t);
        }

        // 2 択・3 択の切り替え（言語・操作デバイス など）。選択中は真鍮の板に墨の文字。
        foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null)
                continue;
            var so = new SerializedObject(mb);
            if (so.FindProperty("selectedModeColor") == null)
                continue;
            SetColor(mb, "selectedModeColor", UiTheme.Brass);
            SetColor(mb, "unselectedModeColor", SegmentIdle);
            SetColor(mb, "unselectedHoverColor", SegmentHover);
            SetColor(mb, "selectedLabelColor", UiTheme.TextOnBrass);
            SetColor(mb, "unselectedLabelColor", UiTheme.TextBody);
        }
    }

    static void RestyleSettingRow(Transform row)
    {
        Image bg = row.GetComponent<Image>();
        SettingsRowNav nav = row.GetComponent<SettingsRowNav>();
        if (bg != null)
        {
            bg.sprite = UiTheme.Row;
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 1f;
            bg.color = new Color(1f, 1f, 1f, 0.55f);
        }

        if (nav != null)
        {
            // 行の地は UiRow を薄く。乗せると濃く、パッドで選ぶと一番はっきり。
            SetColor(nav, "normalColor", new Color(1f, 1f, 1f, 0.55f));
            SetColor(nav, "hoverColor", new Color(1f, 1f, 1f, 0.8f));
            SetColor(nav, "selectedColor", new Color(1f, 1f, 1f, 1f));

            var so = new SerializedObject(nav);
            SerializedProperty hi = so.FindProperty("highlightImage");
            if (hi != null && hi.objectReferenceValue is Image highlight && highlight != bg)
            {
                highlight.sprite = UiTheme.RowSelected;
                highlight.type = Image.Type.Sliced;
                highlight.pixelsPerUnitMultiplier = 1f;
            }
        }

        foreach (Transform child in row)
        {
            TMP_Text text = child.GetComponent<TMP_Text>();
            if (text != null)
            {
                if (child.name == "ValueLabel")
                    UiThemeStyler.StyleBody(text, UiTheme.BrassLight);
                else
                    UiThemeStyler.StyleBody(text, UiTheme.TextBody);
            }

            if (child.name == "SegmentGroup")
            {
                foreach (Button b in child.GetComponentsInChildren<Button>(true))
                    RestyleSegment(b);
            }
            else if (child.name == "Slider")
            {
                RestyleSlider(child);
            }
            else if (child.name == "KeyCell")
            {
                RestyleKeyCell(child);
            }
        }
    }

    static void RestyleSegment(Button b)
    {
        Image img = b.GetComponent<Image>();
        if (img != null)
        {
            img.sprite = UiTheme.PlateCham;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            img.color = Color.white;
        }

        ColorBlock colors = b.colors;
        colors.normalColor = SegmentIdle;
        colors.highlightedColor = SegmentHover;
        colors.selectedColor = SegmentHover;
        colors.pressedColor = UiTheme.Ink;
        colors.disabledColor = UiTheme.WithAlpha(SegmentIdle, 0.5f);
        b.colors = colors;

        TMP_Text label = b.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            UiThemeStyler.StyleBody(label, UiTheme.TextBody, bold: true);
    }

    static void RestyleSlider(Transform slider)
    {
        Slider s = slider.GetComponent<Slider>();
        if (s != null)
        {
            ColorBlock colors = s.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            s.colors = colors;
        }

        Transform bgTf = slider.Find("Background");
        if (bgTf != null)
        {
            Image bg = bgTf.GetComponent<Image>();
            if (bg != null) bg.color = UiTheme.WithAlpha(UiTheme.Ink, 0.95f);
        }

        Transform fill = FindDeep(slider, "Fill");
        if (fill != null)
        {
            Image f = fill.GetComponent<Image>();
            if (f != null) f.color = UiTheme.Brass;
        }

        Transform handle = FindDeep(slider, "Handle");
        if (handle != null)
        {
            Image h = handle.GetComponent<Image>();
            if (h != null) h.color = UiTheme.BrassLight;
        }
    }

    static void RestyleKeyCell(Transform cell)
    {
        Image img = cell.GetComponent<Image>();
        if (img != null)
        {
            img.sprite = UiTheme.PlateCham;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            img.color = UiTheme.SurfaceLight;
        }

        TMP_Text label = cell.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            UiThemeStyler.StyleBody(label, UiTheme.TextStrong, bold: true);
    }

    static void RestyleFooter(Transform footer)
    {
        foreach (Transform child in footer)
        {
            if (child.name == "Hint")
                UiThemeStyler.StyleBody(child.GetComponent<TMP_Text>(), UiTheme.TextSub);

            Button b = child.GetComponent<Button>();
            if (b != null)
                UiThemeStyler.StyleButton(b, UiThemeButton.Variant.Quiet, 20f);
        }
    }

    // ───────────────────────── 部品 ─────────────────────────

    static void StyleButtonAt(Transform parent, string name, UiThemeButton.Variant variant, float fontSize, bool heading)
    {
        Transform t = parent.Find(name);
        if (t == null)
            return;
        UiThemeStyler.StyleButton(t.GetComponent<Button>(), variant, fontSize, heading);
    }

    static TMP_Text FindText(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        return t != null ? t.GetComponent<TMP_Text>() : null;
    }

    static void SetColor(Object target, string property, Color value)
    {
        var so = new SerializedObject(target);
        SerializedProperty p = so.FindProperty(property);
        if (p == null || p.propertyType != SerializedPropertyType.Color)
            return;
        p.colorValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static Transform FindDeep(Transform parent, string name)
    {
        if (parent.name == name)
            return parent;
        foreach (Transform c in parent)
        {
            Transform f = FindDeep(c, name);
            if (f != null)
                return f;
        }
        return null;
    }
}
#endif
