using System;
using TMPro;
using UnityEngine;

/// <summary>
/// バックパック下辺の使い方。開いているあいだ常に出しておく。
///
/// 以前はここでカードを出して教えようとしたが、ガイドのカードはバックパックを閉じてしまうし、
/// 開いたまま重ねると触りたい枠が隠れる。読ませる場所は、触っている画面の中にあるのが一番早い。
///
/// 中身は実装から起こしてある（<see cref="InventorySlotClickInfo"/>）。
///   ・押して選び、置きたい枠を押す（<see cref="InventoryMoveMode"/>）
///   ・続けて 2 回押すと装備・使用（0.35 秒以内）
///   ・右クリックで使う・捨てるのメニュー（キーマウのみ。パッドには経路が無いので出さない）
/// </summary>
[DisallowMultipleComponent]
public sealed class BackpackOperationGuideUI : MonoBehaviour
{
    /// <summary>ボタンの絵の高さ。フッター（72px）に収まり、文字と釣り合う大きさ。</summary>
    const float ChipHeight = 30f;

    /// <summary>絵と文字の間。</summary>
    const float ChipLabelGap = 10f;

    /// <summary>項目どうしの間。詰めすぎると 1 本の文に見える。</summary>
    const float ItemGap = 40f;

    const float LabelFontSize = 19f;

    static readonly Color LabelColor = new(0.86f, 0.84f, 0.78f, 0.85f);

    [Serializable]
    struct Entry
    {
        public string keyboardGlyphKey;
        /// <summary>空ならパッドのときは出さない（相当する操作が無い項目）。</summary>
        public string gamepadGlyphKey;
        public string labelKey;
        /// <summary>パッドのときだけ文言を変えたいとき（空なら labelKey）。</summary>
        public string padLabelKey;
    }

    static readonly Entry[] Entries =
    {
        new() { keyboardGlyphKey = "MouseLeft", gamepadGlyphKey = "B", labelKey = "backpack.usage.move", padLabelKey = "backpack.usage.move_pad" },
        new() { keyboardGlyphKey = "MouseLeft", gamepadGlyphKey = "B", labelKey = "backpack.usage.equip" },
        new() { keyboardGlyphKey = "MouseRight", gamepadGlyphKey = "Y", labelKey = "backpack.usage.half" },
        new() { keyboardGlyphKey = "MMB", gamepadGlyphKey = "X", labelKey = "backpack.usage.menu" },
    };

    /// <summary>スキルタブを出しているとき（2026-10-05）。</summary>
    static readonly Entry[] SkillEntries =
    {
        new() { keyboardGlyphKey = "MouseLeft", gamepadGlyphKey = "B", labelKey = "skills.usage.pick" },
        new() { keyboardGlyphKey = "MouseLeft", gamepadGlyphKey = "", labelKey = "skills.usage.use_dbl" },
        new() { keyboardGlyphKey = "Q", gamepadGlyphKey = "LB", labelKey = "skills.usage.tab" },
    };

    [Tooltip("並べる場所。旧 GuideLabel をそのまま器として使う。")]
    [SerializeField] TextMeshProUGUI bodyLabel;

    RectTransform host;

    void Awake()
    {
        ResolveHost();
        enabled = true;
    }

    void OnEnable()
    {
        GameSettings.InteractionInputDeviceChanged += HandleDeviceChanged;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        ItemBoxUI.TabChanged += HandleTabChanged;
        Rebuild();
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= HandleDeviceChanged;
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        ItemBoxUI.TabChanged -= HandleTabChanged;
    }

    void HandleTabChanged(bool _) => Rebuild();

    void HandleDeviceChanged(GameSettings.InteractionInputDevice _) => Rebuild();

    void HandleLanguageChanged(GameLanguage _) => Rebuild();

    void ResolveHost()
    {
        if (bodyLabel == null)
        {
            Transform found = transform.Find("GuideLabel");
            if (found != null)
                bodyLabel = found.GetComponent<TextMeshProUGUI>();
        }

        if (bodyLabel == null)
            return;

        // 器としてだけ使う。文字は自前で並べるので消しておく。
        bodyLabel.text = string.Empty;
        bodyLabel.gameObject.SetActive(true);
        host = bodyLabel.rectTransform;
    }

    /// <summary>
    /// 並べ直す。デバイスと言語で中身が変わるので、そのたびに作り直す。
    /// 項目数はたかだか 3 つなので、差分更新は割に合わない。
    /// </summary>
    void Rebuild()
    {
        ResolveHost();
        if (host == null)
            return;

        ClearChildren(host);

        bool pad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        TMP_FontAsset font = ResolveFont();
        float cursor = 0f;

        Entry[] entries = ItemBoxUI.IsSkillTabShowing || ItemBoxUI.IsEaterTabShowing ? SkillEntries : Entries;
        for (int i = 0; i < entries.Length; i++)
        {
            Entry entry = entries[i];
            string glyphKey = pad ? entry.gamepadGlyphKey : entry.keyboardGlyphKey;
            if (string.IsNullOrEmpty(glyphKey))
                continue;

            string labelKey = pad && !string.IsNullOrEmpty(entry.padLabelKey) ? entry.padLabelKey : entry.labelKey;
            cursor = AppendItem(cursor, glyphKey, pad, GameStrings.Get(labelKey), font, i);
        }
    }

    /// <summary>絵と文字を 1 組置いて、次に置ける x を返す。</summary>
    float AppendItem(float cursor, string glyphKey, bool pad, string text, TMP_FontAsset font, int index)
    {
        var chipHost = new GameObject("UsageGlyph" + index, typeof(RectTransform));
        chipHost.transform.SetParent(host, false);
        var chipRt = chipHost.GetComponent<RectTransform>();
        AnchorLeft(chipRt);

        InputGlyphChip.Build(chipRt, glyphKey, pad, ChipHeight, font, out float chipWidth);

        // チップは親の右端から左へ伸びる。左端を cursor に合わせたいので幅ぶん右へ置く。
        chipRt.anchoredPosition = new Vector2(cursor + chipWidth, 0f);

        var labelGo = new GameObject("UsageLabel" + index, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(host, false);
        var labelRt = labelGo.GetComponent<RectTransform>();
        AnchorLeft(labelRt);

        var label = labelGo.GetComponent<TextMeshProUGUI>();
        if (font != null)
            label.font = font;
        label.text = text;
        label.fontSize = LabelFontSize;
        label.color = LabelColor;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        label.enableWordWrapping = false;

        float labelWidth = label.GetPreferredValues(text).x;
        labelRt.sizeDelta = new Vector2(labelWidth, ChipHeight);
        labelRt.anchoredPosition = new Vector2(cursor + chipWidth + ChipLabelGap, 0f);

        return cursor + chipWidth + ChipLabelGap + labelWidth + ItemGap;
    }

    /// <summary>器の左端を原点にする。フッターの幅が変わっても左詰めのまま。</summary>
    static void AnchorLeft(RectTransform rt)
    {
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(0f, ChipHeight);
    }

    TMP_FontAsset ResolveFont()
    {
        if (bodyLabel != null && bodyLabel.font != null)
            return bodyLabel.font;

        return TMP_Settings.defaultFontAsset;
    }

    static void ClearChildren(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            GameObject child = parent.GetChild(i).gameObject;
            // エディタでは Destroy が遅延して二重に積まれる。
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }
}
