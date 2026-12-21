using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 戦闘 HUD（Main Canvas.prefab）を「真鍮と墨」（<see cref="UiTheme"/>）へ張り替える。
///
/// <para>
/// 実行時に作られる部品（取得フィード・状態異常・インタラクション行など）は各スクリプトが
/// UiTheme を直接読むので、ここで触るのは prefab に保存されている絵・色・書体・寸法だけ。
/// 何度実行しても同じ結果になる（冪等）。元に戻すときはプロジェクト直下の
/// _UIBackup_20260910 から prefab を戻す。
/// </para>
/// </summary>
public static class BrassHudSkinSetup
{
    const string PrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string SpriteDir = "Assets/_Project/RogueAI/UI/Resources/UiTheme/Sprites/";
    const string FontDir = "Assets/_Project/RogueAI/UI/Resources/UiTheme/Fonts/";
    const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

    /// <summary>アイテムホットバーのスロット寸法。114px だと 10 枠で画面下を占めすぎる。</summary>
    const float HotbarSlotSize = 96f;
    const float HotbarSlotStep = 106f;

    [MenuItem("DIMAZE/UI/Apply Brass HUD Skin")]
    public static void Apply()
    {
        var log = new System.Text.StringBuilder();
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            ApplyStatus(root.transform, log);
            ApplyItemHotbar(root.transform, log);
            ApplySkillWheel(root.transform, log);
            ApplyDimDecoy(root.transform, log);
            ApplyKeySlot(root.transform, log);
            ApplyBackpack(root.transform, log);
            ApplyWallet(root.transform, log);
            ApplyMinimap(root.transform, log);
            ApplyInteractionList(root.transform, log);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        ApplyTmpDefaultFont(log);
        AssetDatabase.SaveAssets();
        Debug.Log("[BrassHudSkinSetup] 適用しました\n" + log);
    }

    // ── 部品ごと ─────────────────────────────────────

    static void ApplyStatus(Transform root, System.Text.StringBuilder log)
    {
        Transform panel = root.Find("PlayerPanel");
        if (panel == null)
            return;

        SetSprite(panel.Find("PlayerStatusFrame"), LoadSprite("PlayerStatusFrame_Brass"), Color.white, Image.Type.Simple);
        SetColor(panel.Find("HpSlider/HpGaugeBg"), UiTheme.GaugeTrack);
        SetColor(panel.Find("StaminaSlider/StaminaBarScaleRoot/StaminaGaugeBg"), UiTheme.WithAlpha(UiTheme.Ink, 0.85f));
        SetSprite(panel.Find("StaminaSlider/StaminaBarScaleRoot/StaminaFrameOutline"),
            LoadSprite("StaminaFrameOutline_Brass"), Color.white, Image.Type.Simple);
        log.AppendLine("・HP/スタミナ枠");
    }

    static void ApplyItemHotbar(Transform root, System.Text.StringBuilder log)
    {
        Transform bar = root.Find("PlayerItemHotbarHud");
        if (bar == null)
            return;

        var barRect = (RectTransform)bar;
        barRect.sizeDelta = new Vector2(HotbarSlotStep * 9f + HotbarSlotSize + 32f, barRect.sizeDelta.y);

        int count = 0;
        for (int i = 0; i < bar.childCount; i++)
        {
            var slot = bar.GetChild(i) as RectTransform;
            if (slot == null || !slot.name.StartsWith("HotbarSlot"))
                continue;

            slot.sizeDelta = new Vector2(HotbarSlotSize, HotbarSlotSize);
            slot.anchoredPosition = new Vector2((count - 4.5f) * HotbarSlotStep, slot.anchoredPosition.y);
            count++;

            SetSprite(slot.Find("Frame"), LoadSprite("UiSlotEmpty"), Color.white, Image.Type.Sliced);
            if (slot.Find("Icon") is RectTransform icon)
                icon.sizeDelta = new Vector2(HotbarSlotSize * 0.72f, HotbarSlotSize * 0.72f);

            if (slot.Find("KeyLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI key)
            {
                StyleText(key, LoadFont("Cinzel-Bold SDF"), UiTheme.TextSub, 15f);
                key.alignment = TextAlignmentOptions.TopLeft;
                key.margin = new Vector4(9f, 5f, 9f, 5f);
            }
        }

        var hud = bar.GetComponent<PlayerItemHotbarHud>();
        if (hud != null)
        {
            var so = new SerializedObject(hud);
            SetFloat(so, "selectedRaiseY", 18f);
            SetFloat(so, "bumpRaiseY", 30f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        log.AppendLine($"・アイテムホットバー {count} 枠（{HotbarSlotSize}px）");
    }

    static void ApplySkillWheel(Transform root, System.Text.StringBuilder log)
    {
        Transform wheel = root.Find("PlayerPanel/PlayerSkillHotbarHud/WheelRoot");
        if (wheel == null)
            return;

        foreach (Transform slot in wheel)
        {
            SetSprite(slot.Find("Frame"), LoadSprite("UiSlot"), Color.white, Image.Type.Sliced);
            SetSprite(slot.Find("CooldownOverlay"), LoadSprite("UiPlateCham"), UiTheme.WithAlpha(UiTheme.Ink, 0.78f), Image.Type.Filled);
            if (slot.Find("KeyLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI key)
                StyleText(key, LoadFont("Cinzel-Bold SDF"), UiTheme.TextStrong, key.fontSize);
        }

        log.AppendLine("・スキルホイール");
    }

    static void ApplyDimDecoy(Transform root, System.Text.StringBuilder log)
    {
        Transform hud = root.Find("PlayerPanel/PlayerSkillHotbarHud/DrainHoleHub/DimDecoyCooldownHud");
        if (hud == null)
            return;

        Sprite plate = LoadSprite("UiPlateCham");
        SetSprite(hud.Find("Border"), plate, UiTheme.VoidLight, Image.Type.Sliced, 0.45f);
        SetSprite(hud.Find("Frame"), plate, UiTheme.WithAlpha(UiTheme.Ink, 0.92f), Image.Type.Sliced, 0.45f);
        SetSprite(hud.Find("CooldownOverlay"), plate, UiTheme.WithAlpha(UiTheme.Ink, 0.72f), Image.Type.Filled);
        SetSprite(hud.Find("ReadyFlash"), plate, new Color(1f, 1f, 1f, 0f), Image.Type.Sliced, 0.45f);
        if (hud.Find("SecondsLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI sec)
        {
            StyleText(sec, LoadFont("Cinzel-Bold SDF"), UiTheme.TextStrong, sec.fontSize);
            sec.outlineWidth = 0.18f;
            sec.outlineColor = UiTheme.Ink;
        }
        if (hud.Find("KeyLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI key)
            StyleText(key, LoadFont("Cinzel-Bold SDF"), UiTheme.TextStrong, key.fontSize);

        log.AppendLine("・R（次元デコイ）");
    }

    static void ApplyKeySlot(Transform root, System.Text.StringBuilder log)
    {
        Transform slot = root.Find("PlayerPanel/DungeonKeySlot");
        if (slot == null)
            return;

        SetSprite(slot.Find("Plate"), LoadSprite("KeySlotPlate_Brass"), Color.white, Image.Type.Simple);
        SetColor(slot.Find("KeySocket"), UiTheme.WithAlpha(UiTheme.BrassDim, 0.9f));
        SetColor(slot.Find("KeyFilled"), UiTheme.KeyGold);
        log.AppendLine("・鍵スロット");
    }

    static void ApplyBackpack(Transform root, System.Text.StringBuilder log)
    {
        SetSprite(root.Find("PlayerPanel/backpack"), LoadSprite("BackpackBadge_Brass"), Color.white, Image.Type.Simple);
        log.AppendLine("・持ち物リング");
    }

    static void ApplyWallet(Transform root, System.Text.StringBuilder log)
    {
        Transform wallet = root.Find("PlayerWalletGoldHud");
        if (wallet == null)
            return;

        SetSprite(wallet.Find("Plate"), LoadSprite("UiPlateCham"), UiTheme.HudPanel, Image.Type.Sliced, 2f);
        if (wallet.Find("WalletGoldLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI label)
            StyleText(label, LoadFont("Cinzel-Bold SDF"), UiTheme.Brass, 26f);

        log.AppendLine("・所持金");
    }

    static void ApplyMinimap(Transform root, System.Text.StringBuilder log)
    {
        Transform run = root.Find("DungeonRunHudPanel");
        if (run != null)
        {
            if (run.Find("DepthLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI depth)
            {
                StyleText(depth, LoadFont("ShipporiMinchoB1-Bold SDF"), UiTheme.Brass, 26f);
                depth.outlineWidth = 0.15f;
                depth.outlineColor = UiTheme.Ink;
            }

            SetSprite(run.Find("MinimapPanel"), LoadSprite("UiPanelBrass"), Color.white, Image.Type.Sliced);
            if (run.Find("MinimapPanel/CompassNorth")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI north)
                StyleText(north, LoadFont("Cinzel-Bold SDF"), UiTheme.Brass, north.fontSize);
            SetColor(run.Find("MinimapPanel/PlayerDot"), UiTheme.BrassLight);
        }

        Transform overlay = root.Find("MapOverlay");
        if (overlay != null)
        {
            if (overlay.Find("TitleLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI title)
                StyleText(title, LoadFont("ShipporiMinchoB1-Bold SDF"), UiTheme.Brass, title.fontSize);
            if (overlay.Find("HintLabel")?.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI hint)
                StyleText(hint, LoadFont("ZenKakuGothicNew-Medium SDF"), UiTheme.TextSub, hint.fontSize);
        }

        log.AppendLine("・階層名とミニマップ");
    }

    static void ApplyInteractionList(Transform root, System.Text.StringBuilder log)
    {
        Transform panel = root.Find("PlayerPanel/InteractionListPanel");
        if (panel == null)
            return;

        var ui = panel.GetComponent<InteractionListUI>();
        if (ui != null)
        {
            // theme は prefab に保存されているので、コードの既定値を変えただけでは反映されない。
            var fresh = new InteractionListTheme();
            var so = new SerializedObject(ui);
            SetColor(so, "theme.normalTextColor", fresh.normalTextColor);
            SetColor(so, "theme.selectedTextColor", fresh.selectedTextColor);
            SetColor(so, "theme.rowBackgroundColor", fresh.rowBackgroundColor);
            SetColor(so, "theme.selectedRowBackgroundColor", fresh.selectedRowBackgroundColor);
            SetColor(so, "theme.accentColor", fresh.accentColor);
            SetColor(so, "theme.keyCapBackgroundColor", fresh.keyCapBackgroundColor);
            SetColor(so, "theme.keyCapTextColor", fresh.keyCapTextColor);
            SetColor(so, "theme.panelBackgroundColor", fresh.panelBackgroundColor);
            SetFloat(so, "theme.keyCapHeight", fresh.keyCapHeight);
            // 選択行の左端に菱形が入るので、文字はそのぶん右へ逃がす。
            SetFloat(so, "theme.selectedSlideX", fresh.selectedSlideX);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        foreach (var label in panel.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (label.name == "KeyHint")
                StyleText(label, LoadFont("Cinzel-Bold SDF"), UiTheme.TextOnBrass, 18f);
            else
                StyleText(label, LoadFont("ZenKakuGothicNew-Medium SDF"), UiTheme.TextSub, 22f);
        }

        log.AppendLine("・インタラクション一覧");
    }

    static void ApplyTmpDefaultFont(System.Text.StringBuilder log)
    {
        // コードで作る TMP ラベルの多くは TMP_Settings.defaultFontAsset を使う。
        // ここを Zen Kaku Gothic New にしておくと、張り替え漏れの文字も書体だけは揃う。
        var settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath);
        TMP_FontAsset body = LoadFont("ZenKakuGothicNew-Medium SDF");
        if (settings == null || body == null)
            return;

        var so = new SerializedObject(settings);
        SerializedProperty prop = so.FindProperty("m_defaultFontAsset");
        if (prop != null)
        {
            prop.objectReferenceValue = body;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            log.AppendLine("・TMP の既定書体 → Zen Kaku Gothic New");
        }
    }

    // ── 補助 ────────────────────────────────────────

    static Sprite LoadSprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + name + ".png");

    static TMP_FontAsset LoadFont(string name) => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontDir + name + ".asset");

    static void SetSprite(Transform t, Sprite sprite, Color color, Image.Type type, float pixelsPerUnitMultiplier = 1f)
    {
        if (t == null || sprite == null)
            return;
        var image = t.GetComponent<Image>();
        if (image == null)
            return;

        Image.Type prevType = image.type;
        image.sprite = sprite;
        image.color = color;
        image.type = type;
        image.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier;
        if (type == Image.Type.Filled && prevType == Image.Type.Filled)
            return; // 塗りの向き・原点は元の設定を残す
    }

    static void SetColor(Transform t, Color color)
    {
        if (t == null)
            return;
        var graphic = t.GetComponent<Graphic>();
        if (graphic != null)
            graphic.color = color;
    }

    static void StyleText(TextMeshProUGUI label, TMP_FontAsset font, Color color, float size)
    {
        if (label == null)
            return;
        if (font != null)
        {
            label.font = font;
            label.fontSharedMaterial = font.material;
        }
        label.color = color;
        label.fontSize = size;
        label.fontStyle = FontStyles.Normal;
    }

    static void SetFloat(SerializedObject so, string path, float value)
    {
        SerializedProperty p = so.FindProperty(path);
        if (p != null)
            p.floatValue = value;
    }

    static void SetColor(SerializedObject so, string path, Color value)
    {
        SerializedProperty p = so.FindProperty(path);
        if (p != null)
            p.colorValue = value;
    }
}
