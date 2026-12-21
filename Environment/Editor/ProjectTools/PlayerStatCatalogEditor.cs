#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlayerStatCatalog))]
public class PlayerStatCatalogEditor : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox(
            "Entries に行を追加すると、アイテムボックスの割り振り UI に自動で出ます。\n" +
            "statId … 内部名（power / speed / defense など）\n" +
            "applyTarget … UnitStats のどの能力に効くか",
            MessageType.Info);
        DrawDefaultInspector();
    }
}
#endif
