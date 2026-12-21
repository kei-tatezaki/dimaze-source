#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ThirdPersonFollowCamera))]
public sealed class ThirdPersonFollowCameraEditor : Editor
{
    SerializedProperty _target;
    SerializedProperty _pivotOffset;
    SerializedProperty _distance;
    SerializedProperty _defaultFollowPitch;
    SerializedProperty _gameplayFieldOfView;
    SerializedProperty _useDungeonTopDown;
    SerializedProperty _dungeonPitch;
    SerializedProperty _dungeonDistance;
    SerializedProperty _dungeonPivotHeight;
    SerializedProperty _dungeonYawSpeed;
    SerializedProperty _previewInEditor;
    SerializedProperty _enableWallCollision;
    SerializedProperty _enableCombatFocus;
    SerializedProperty _enableSprintBoost;
    SerializedProperty _enableVehicle;

    bool _showAdvanced;

    void OnEnable()
    {
        _target = serializedObject.FindProperty("target");
        _pivotOffset = serializedObject.FindProperty("pivotOffset");
        _distance = serializedObject.FindProperty("distance");
        _defaultFollowPitch = serializedObject.FindProperty("defaultFollowPitch");
        _gameplayFieldOfView = serializedObject.FindProperty("gameplayFieldOfView");
        _useDungeonTopDown = serializedObject.FindProperty("useDungeonTopDownCamera");
        _dungeonPitch = serializedObject.FindProperty("dungeonTopDownPitch");
        _dungeonDistance = serializedObject.FindProperty("dungeonTopDownDistance");
        _dungeonPivotHeight = serializedObject.FindProperty("dungeonTopDownPivotHeight");
        _dungeonYawSpeed = serializedObject.FindProperty("dungeonTopDownYawSpeed");
        _previewInEditor = serializedObject.FindProperty("previewPoseInEditor");
        _enableWallCollision = serializedObject.FindProperty("enableWallCollision");
        _enableCombatFocus = serializedObject.FindProperty("enableCombatFocusCamera");
        _enableSprintBoost = serializedObject.FindProperty("enableSprintBoostCameraPullBack");
        _enableVehicle = serializedObject.FindProperty("enableVehicleCameraFollow");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.HelpBox(
            "俯瞰 ON のときは Dungeon Top Down の4項目だけが効きます。\n"
            + "Distance / Default Follow Pitch は無視されます。\n"
            + "Preview In Editor を ON にすると Play 前に Scene ビューへ反映されます。",
            MessageType.Info);

        EditorGUILayout.PropertyField(_target);
        EditorGUILayout.PropertyField(_previewInEditor, new GUIContent("Preview In Editor"));
        EditorGUILayout.PropertyField(_gameplayFieldOfView);

        EditorGUILayout.Space(6);
        EditorGUILayout.PropertyField(_useDungeonTopDown, new GUIContent("Dungeon Top Down"));

        if (_useDungeonTopDown.boolValue)
        {
            EditorGUILayout.PropertyField(_dungeonPitch, new GUIContent("Pitch"));
            EditorGUILayout.PropertyField(_dungeonDistance, new GUIContent("Distance"));
            EditorGUILayout.PropertyField(_dungeonPivotHeight, new GUIContent("Pivot Height"));
            EditorGUILayout.PropertyField(_dungeonYawSpeed, new GUIContent("Yaw Speed"));
        }
        else
        {
            EditorGUILayout.PropertyField(_pivotOffset);
            EditorGUILayout.PropertyField(_distance);
            EditorGUILayout.PropertyField(_defaultFollowPitch, new GUIContent("Default Pitch"));
        }

        EditorGUILayout.Space(6);
        _showAdvanced = EditorGUILayout.Foldout(_showAdvanced, "Optional Features", true);
        if (_showAdvanced)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_enableWallCollision);
            EditorGUILayout.PropertyField(_enableCombatFocus);
            EditorGUILayout.PropertyField(_enableSprintBoost);
            EditorGUILayout.PropertyField(_enableVehicle);

            if (_enableCombatFocus.boolValue)
                EditorGUILayout.HelpBox("右クリックズーム。背後カメラ時のみ。", MessageType.None);

            EditorGUILayout.LabelField("敵方向への視点リセット", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "中クリック／R3 で敵の方へ一度だけ向き直る。追従はしない。\n"
                + "体感は Enemy View Reset Duration（既定 0.2 秒）で決まる。",
                MessageType.None);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enableEnemyViewReset"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enemyViewResetDuration"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enemyViewResetAlignsPitch"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enemyViewResetCancelLookDegrees"));
            EditorGUI.indentLevel--;
        }

        if (GUILayout.Button("Refresh Scene Preview"))
        {
            foreach (Object obj in targets)
            {
                if (obj is ThirdPersonFollowCamera cam)
                    cam.ApplyEditorPreviewPose();
            }
            SceneView.RepaintAll();
        }

        serializedObject.ApplyModifiedProperties();
    }
}
#endif
