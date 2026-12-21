using System;
using UnityEngine;

/// <summary>
/// 操作ガイド 1 行分の定義一覧。
/// </summary>
[CreateAssetMenu(fileName = "OperationGuide", menuName = "RogueAI/UI/Operation Guide Definition")]
public class OperationGuideDefinition : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        [Tooltip("GameStrings のキー（例: guide.attack）。空なら label を表示。")]
        public string labelKey;
        [Tooltip("右側に表示する説明（labelKey 未設定時のフォールバック）")]
        public string label;
        [Tooltip("InputGlyphTable の key（キーボード／マウス）")]
        public string keyboardGlyphKey;
        [Tooltip("InputGlyphTable の key（ゲームパッド）")]
        public string gamepadGlyphKey;
        [Tooltip("InputSystem_Actions の Player マップのアクション名（例: Attack）。\n" +
                 "入れておくと、実際の割り当てからボタンを引く（上の glyphKey は取れなかったときの予備）。\n" +
                 "空だと上の glyphKey をそのまま出すので、割り当てを変えると表示だけが古いまま残る。")]
        public string inputActionName;
    }

    [SerializeField] Entry[] entries;

    public int EntryCount => entries != null ? entries.Length : 0;

    public Entry GetEntry(int index)
    {
        if (entries == null || index < 0 || index >= entries.Length)
            return default;
        return entries[index];
    }
}
