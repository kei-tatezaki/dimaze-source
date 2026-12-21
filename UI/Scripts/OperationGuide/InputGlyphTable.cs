using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 操作ガイド用のキー／ボタン glyph 辞書。Sprite 未登録時は文字 fallback を返す。
/// </summary>
[CreateAssetMenu(fileName = "InputGlyphTable", menuName = "RogueAI/UI/Input Glyph Table")]
public class InputGlyphTable : ScriptableObject
{
    [Serializable]
    public struct GlyphEntry
    {
        [Tooltip("OperationGuideDefinition / チュートリアルから参照する ID（例: RT, MouseLeft, MouseLook, E）")]
        public string key;
        [Tooltip("未設定なら fallbackText または key を文字表示する")]
        public Sprite sprite;
        [Tooltip("Sprite が無いときの表示文字。空なら key を使う")]
        public string fallbackText;
    }

    [SerializeField] GlyphEntry[] entries;

    Dictionary<string, GlyphEntry> lookup;

    public void Resolve(string glyphKey, out Sprite sprite, out string displayText)
    {
        sprite = null;
        displayText = string.Empty;
        if (string.IsNullOrWhiteSpace(glyphKey))
            return;

        EnsureLookupBuilt();
        if (lookup.TryGetValue(glyphKey, out GlyphEntry entry))
        {
            sprite = entry.sprite;
            displayText = GetDisplayText(glyphKey, entry);
            return;
        }

        displayText = glyphKey;
    }

    static string GetDisplayText(string glyphKey, GlyphEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.fallbackText))
            return entry.fallbackText;
        return glyphKey;
    }

    void EnsureLookupBuilt()
    {
        if (lookup != null)
            return;

        lookup = new Dictionary<string, GlyphEntry>(StringComparer.OrdinalIgnoreCase);
        if (entries == null)
            return;

        for (int i = 0; i < entries.Length; i++)
        {
            GlyphEntry entry = entries[i];
            if (string.IsNullOrWhiteSpace(entry.key))
                continue;

            lookup[entry.key.Trim()] = entry;
        }
    }

    void OnEnable() => lookup = null;
}
