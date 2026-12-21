using TMPro;
using UnityEngine;

/// <summary>
/// 持ち物の上の「持ち物 / スキル」タブの文字・ストック数・切り替えキーの絵。
/// 板の色（どちらが出ているか）は ItemBoxUI.ApplyTabButtonVisual が塗る。ここは中身の文字だけ。
///
/// <para>
/// スキルのタブに「×16」のようにストック合計を出すのは、開かなくても中に何か溜まっていると分かるようにするため
/// （タブが目立たないとスキル画面までたどり着かない、という自分の指摘・2026-10-05）。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class BackpackTabHeaderUI : MonoBehaviour
{
    [Header("部品（Build Skill Panel で接続）")]
    public TMP_Text itemsLabel;
    public TMP_Text skillsLabel;
    [Tooltip("スキルタブの右に出すストック合計。0 のときは隠す。")]
    public TMP_Text skillsCount;
    [Tooltip("左のタブの左に置く切り替えキー（パッド LB / キーボード Q）。右端から左へ伸びる。")]
    public RectTransform prevGlyphHost;
    [Tooltip("右のタブの右に置く切り替えキー（パッド RB / キーボード E）。")]
    public RectTransform nextGlyphHost;

    string _glyphCacheKey;

    void OnEnable()
    {
        PlayerSkillRegistry.SkillsChanged += Refresh;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged += HandleDeviceChanged;
        _glyphCacheKey = null;
        Refresh();
    }

    void OnDisable()
    {
        PlayerSkillRegistry.SkillsChanged -= Refresh;
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged -= HandleDeviceChanged;
    }

    void HandleLanguageChanged(GameLanguage _) => Refresh();

    void HandleDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        _glyphCacheKey = null;
        Refresh();
    }

    public void Refresh()
    {
        if (itemsLabel != null)
            itemsLabel.text = GameStrings.Get("backpack.title");
        if (skillsLabel != null)
            skillsLabel.text = GameStrings.Get("skills.tab.skills");
        TmpFit.Width(itemsLabel);    // ポルトガル語「Habilidades」が札（166）からはみ出していた（2026-11-15）
        TmpFit.Width(skillsLabel);

        if (skillsCount != null)
        {
            string count = ResolveStockText();
            skillsCount.text = count;
            skillsCount.gameObject.SetActive(!string.IsNullOrEmpty(count));
        }

        RebuildGlyphsIfNeeded();
    }

    static string ResolveStockText()
    {
        // 魔力制（2026-10-16）: ストックの合計は無くなった。新しく覚えた数は BackpackNewBadge が出す
        return string.Empty;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return string.Empty;

        int total = 0;
        for (int i = 0; i < 4; i++)
        {
            if (registry.GetWheelSkillAt(i) == null)
                continue;
            if (registry.IsSlotInfinite(i))
                return "×∞";
            total += registry.GetStockAt(i);
        }

        return total > 0 ? "×" + total : string.Empty;
    }

    void RebuildGlyphsIfNeeded()
    {
        bool pad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        string prevKey = pad ? "LB" : "Q";
        string nextKey = pad ? "RB" : "E";
        string cacheKey = (pad ? "pad:" : "kb:") + prevKey + nextKey;
        if (cacheKey == _glyphCacheKey)
            return;

        _glyphCacheKey = cacheKey;
        Build(prevGlyphHost, prevKey, pad);
        Build(nextGlyphHost, nextKey, pad);
    }

    static void Build(RectTransform host, string key, bool pad)
    {
        if (host == null)
            return;

        for (int c = host.childCount - 1; c >= 0; c--)
        {
            GameObject child = host.GetChild(c).gameObject;
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }

        float height = host.rect.height > 1f ? host.rect.height : 36f;
        InputGlyphChip.Build(host, key, pad, height, UiTheme.FontNumeric, out _);
    }
}
