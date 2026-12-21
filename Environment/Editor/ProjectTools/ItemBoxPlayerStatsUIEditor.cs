#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ItemBoxPlayerStatsUI))]
public class ItemBoxPlayerStatsUIEditor : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox(
            "手作り UI 用です。\n" +
            "1) PlayerStatsPanel 下に Row_Power 等を作る（TMP + Button +）\n" +
            "2) Stat Rows に statId（power/speed/defense）と参照をドラッグ\n" +
            "3) Plus Button は On Click 空で OK（スクリプトが接続）\n" +
            "自動でパネルや行は作りません。",
            MessageType.Info);

        DrawDefaultInspector();
    }
}
#endif
