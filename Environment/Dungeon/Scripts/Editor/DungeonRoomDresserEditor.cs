using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonGen.EditorTools
{
    [CustomEditor(typeof(DungeonRoomDresser))]
    [CanEditMultipleObjects]
    public class DungeonRoomDresserEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var dresser = (DungeonRoomDresser)target;

            EditorGUILayout.Space();

            bool inPrefabStage = PrefabStageUtility.GetCurrentPrefabStage() != null;
            if (inPrefabStage)
            {
                EditorGUILayout.HelpBox(
                    "プレハブモードで開いています。\n" +
                    "ここでプレビューして保存すると、飾りがプレハブに焼き付いてしまい、\n" +
                    "ランタイムの生成と二重になります。確認したら必ず Clear してから保存してください。",
                    MessageType.Warning);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "見た目の確認用。実際の配置は Play 時の Start で走ります。\n" +
                    "確認が済んだら Clear で消してからシーンを保存してください。",
                    MessageType.Info);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("プレビュー生成", GUILayout.Height(28)))
                {
                    foreach (Object t in targets)
                    {
                        var d = t as DungeonRoomDresser;
                        if (d == null) continue;
                        Undo.RegisterFullObjectHierarchyUndo(d.gameObject, "Dress Room");
                        d.Dress();
                        EditorUtility.SetDirty(d.gameObject);
                    }
                }

                if (GUILayout.Button("Clear", GUILayout.Height(28)))
                {
                    foreach (Object t in targets)
                    {
                        var d = t as DungeonRoomDresser;
                        if (d == null) continue;
                        Undo.RegisterFullObjectHierarchyUndo(d.gameObject, "Clear Dressing");
                        d.Clear();
                        EditorUtility.SetDirty(d.gameObject);
                    }
                }
            }

            if (!Application.isPlaying && dresser.SpawnedPillarCount + dresser.SpawnedTorchCount + dresser.SpawnedPropCount > 0)
            {
                EditorGUILayout.LabelField(
                    $"直前のプレビュー: テーマ={dresser.PickedThemeName} / " +
                    $"柱{dresser.SpawnedPillarCount} 松明{dresser.SpawnedTorchCount} 小物{dresser.SpawnedPropCount}",
                    EditorStyles.miniLabel);
            }
        }
    }
}
