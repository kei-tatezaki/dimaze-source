using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 操作ガイド 1 行。Key スロットは Sprite 優先、未登録なら TMP 文字。
/// </summary>
[DisallowMultipleComponent]
public class OperationGuideRowUI : MonoBehaviour
{
    [SerializeField] TextMeshProUGUI label;
    [SerializeField] Image keyIcon;
    [SerializeField] TextMeshProUGUI keyText;

    /// <summary>キー欄に組んだ「絵」のチップ。Apply のたびに作り直す。</summary>
    GameObject spawnedChip;

    /// <summary>チップを出す前の Key 欄の幅。横長キーで広げたあと元に戻すために覚えておく。</summary>
    float baseKeyPreferredWidth = float.NaN;

    /// <summary>チップの高さ。Key 欄に収まり、行の高さを押し広げない大きさ。デバイスの絵だけこれより大きく出る。</summary>
    const float ChipHeight = 40f;

    public bool HasValidBindings => label != null && (keyIcon != null || keyText != null);

    void Awake() => ResolveReferencesIfNeeded();

    public void Apply(
        string displayLabel,
        string glyphKey,
        InputGlyphTable glyphTable,
        Color labelColor,
        Color keyColor) => Apply(displayLabel, glyphKey, glyphTable, labelColor, keyColor, false);

    /// <param name="pad">
    /// パッド表記か。パッドの A/B/X/Y を、キーボードの A キーの絵と取り違えないために要る
    /// （どちらも glyphKey は "A"）。
    /// </param>
    public void Apply(
        string displayLabel,
        string glyphKey,
        InputGlyphTable glyphTable,
        Color labelColor,
        Color keyColor,
        bool pad)
    {
        ResolveReferencesIfNeeded();

        if (label != null)
        {
            label.text = displayLabel ?? string.Empty;
            label.color = labelColor;
            TmpFit.Width(label);   // 「Swap Weapon」「Camera View」が枠（150）からはみ出していた（2026-11-15）
            label.ForceMeshUpdate();
        }

        ApplyKey(glyphKey, glyphTable, keyColor, pad);

        RectTransform rowRt = transform as RectTransform;
        if (rowRt != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(rowRt);
    }

    void ApplyKey(string glyphKey, InputGlyphTable glyphTable, Color keyColor, bool pad)
    {
        // まず「絵」で出せないか試す。出せたら Image / 文字の従来経路は畳む。
        if (TryBuildChip(glyphKey, pad))
            return;

        Sprite sprite = null;
        string displayText = string.Empty;
        if (glyphTable != null)
            glyphTable.Resolve(glyphKey, out sprite, out displayText);
        else if (!string.IsNullOrWhiteSpace(glyphKey))
            displayText = glyphKey;

        bool useSprite = sprite != null;

        if (keyIcon != null)
        {
            keyIcon.gameObject.SetActive(useSprite);
            if (useSprite)
            {
                keyIcon.enabled = true;
                keyIcon.sprite = sprite;
                keyIcon.color = Color.white;
                keyIcon.preserveAspect = true;
            }
            else
            {
                keyIcon.enabled = false;
                keyIcon.sprite = null;
            }
        }

        if (keyText != null)
        {
            bool showText = !useSprite && !string.IsNullOrEmpty(displayText);
            keyText.gameObject.SetActive(showText);
            keyText.text = showText ? displayText : string.Empty;
            keyText.color = keyColor;
            keyText.ForceMeshUpdate();
        }
    }

    /// <summary>
    /// キー欄に絵のチップを組む。組めたら true。
    ///
    /// 横長キー（Esc / Shift など）はチップが Key 欄の既定幅をはみ出すので、
    /// LayoutElement の幅も一緒に広げる。広げっぱなしにすると次の行で戻らないため、
    /// 既定値を <see cref="baseKeyPreferredWidth"/> に覚えておいて毎回そこから決め直す。
    /// </summary>
    bool TryBuildChip(string glyphKey, bool pad)
    {
        ClearChip();

        Transform slot = ResolveKeySlot();
        if (slot == null)
            return false;

        TMP_FontAsset font = keyText != null ? keyText.font : null;
        spawnedChip = InputGlyphChip.Build(slot, glyphKey, pad, ChipHeight, font, out float width);
        if (spawnedChip == null)
            return false;

        if (keyIcon != null)
            keyIcon.gameObject.SetActive(false);
        if (keyText != null)
            keyText.gameObject.SetActive(false);

        var slotLayout = slot.GetComponent<LayoutElement>();
        if (slotLayout != null)
        {
            if (float.IsNaN(baseKeyPreferredWidth))
                baseKeyPreferredWidth = slotLayout.preferredWidth;

            slotLayout.preferredWidth = Mathf.Max(baseKeyPreferredWidth, width);
        }

        RectTransform rowRt = transform as RectTransform;
        if (rowRt != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(rowRt);

        return true;
    }

    void ClearChip()
    {
        if (spawnedChip == null)
            return;

        // エディタ（プレビューやプレハブ編集）では Destroy が遅延するので、その場で消す。
        // 遅延させると同じ枠にチップが二重に積まる。
        if (Application.isPlaying)
            Destroy(spawnedChip);
        else
            DestroyImmediate(spawnedChip);

        spawnedChip = null;
    }

    Transform ResolveKeySlot()
    {
        if (keyIcon != null)
            return keyIcon.transform.parent;
        if (keyText != null)
            return keyText.transform.parent;
        return null;
    }

    public void SetActiveRow(bool active) => gameObject.SetActive(active);

    void ResolveReferencesIfNeeded()
    {
        if (label == null)
            label = FindComponentInChildren<TextMeshProUGUI>(transform, "Label");
        if (keyIcon == null)
            keyIcon = FindComponentInChildren<Image>(transform, "KeyIcon")
                      ?? FindComponentInChildren<Image>(transform, "Key");
        if (keyText == null)
            keyText = FindComponentInChildren<TextMeshProUGUI>(transform, "KeyText")
                      ?? FindComponentInChildren<TextMeshProUGUI>(transform, "KeyHint");
    }

    static T FindComponentInChildren<T>(Transform parent, string objectName) where T : Component
    {
        if (parent == null)
            return null;

        Transform found = FindDeepChild(parent, objectName);
        return found != null ? found.GetComponent<T>() : null;
    }

    static Transform FindDeepChild(Transform parent, string objectName)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindDeepChild(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }
}
