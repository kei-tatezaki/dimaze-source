using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    [CustomEditor(typeof(ModularDungeonGenerator))]
    public class ModularDungeonGeneratorEditor : Editor
    {
        SerializedProperty layerProfile;

        void OnEnable()
        {
            layerProfile = serializedObject.FindProperty("layerProfile");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.LabelField("レイヤー", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(
                layerProfile,
                new GUIContent("Layer Profile", "プレハブ池・生成ルールの唯一の設定元。これを変えるとマップが変わります。"));

            if (layerProfile.objectReferenceValue == null)
            {
                EditorGUILayout.HelpBox(
                    "Layer Profile（例: DungeonLayerProfile_Grassland）を割り当ててから Generate を押してください。",
                    MessageType.Warning);
            }
            else if (layerProfile.objectReferenceValue is DungeonLayerProfile profile)
            {
                EditorGUILayout.HelpBox(
                    $"{profile.displayName} ({profile.profileId})  /  モード: {profile.generationMode}",
                    MessageType.None);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("ジェネレータ設定", EditorStyles.boldLabel);
            DrawPropertiesExcluding(serializedObject, "m_Script", "layerProfile");

            serializedObject.ApplyModifiedProperties();

            var gen = (ModularDungeonGenerator)target;
            EditorGUILayout.Space();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(layerProfile.objectReferenceValue == null))
                {
                    if (GUILayout.Button("Generate", GUILayout.Height(30)))
                    {
                        Undo.RegisterFullObjectHierarchyUndo(gen.gameObject, "Generate Dungeon");
                        gen.Generate();
                        MarkDirty(gen);
                    }
                }

                if (GUILayout.Button("Clear", GUILayout.Height(30)))
                {
                    Undo.RegisterFullObjectHierarchyUndo(gen.gameObject, "Clear Dungeon");
                    gen.ClearOutput();
                    MarkDirty(gen);
                }
            }
        }

        static void MarkDirty(ModularDungeonGenerator gen)
        {
            if (!Application.isPlaying)
            {
                EditorUtility.SetDirty(gen);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
            }
        }
    }
}
