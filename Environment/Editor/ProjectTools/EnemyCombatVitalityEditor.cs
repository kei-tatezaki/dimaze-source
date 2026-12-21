#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(EnemyCombatVitality), true)]
[CanEditMultipleObjects]
public class EnemyCombatVitalityEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        SerializedProperty profileProp = serializedObject.FindProperty("profile");
        bool profileDriven = profileProp != null && profileProp.objectReferenceValue != null;

        if (profileDriven)
        {
            var vitality = (EnemyCombatVitality)target;
            EditorGUILayout.HelpBox(
                $"Max HP は Unit Stats Profile から適用されます（現在: {vitality.MaxHp:0}）。\n" +
                "プレハブ上の Max Health は使われません。",
                MessageType.Info);
        }

        EditorGUILayout.HelpBox(
            "レベル表示: EnemyHPBar 内の LvText を Level Label にドラッグ。\n" +
            "空のままなら Play 時に HP バーから LvText を自動参照（自動生成はしません）。",
            MessageType.None);

        SerializedProperty it = serializedObject.GetIterator();
        bool enterChildren = true;
        while (it.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (it.name == "m_Script")
                continue;
            if (profileDriven && it.name == "maxHealth")
                continue;
            EditorGUILayout.PropertyField(it, true);
        }

        serializedObject.ApplyModifiedProperties();
    }
}
#endif
