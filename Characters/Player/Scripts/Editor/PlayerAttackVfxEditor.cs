using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="PlayerAttackVfx"/> を**Play モードに入らずに**調整するためのインスペクタ。
///
/// 本体の <c>previewEntryIndex</c> は Play 中しか効かない（LateUpdate 駆動）。
/// ここでは EditorApplication.update から <c>ParticleSystem.Simulate()</c> を回すので、
/// Scene ビューで VFX を掴んで動かしながら、その場で見た目を確認できる。
///
/// 使い方:
///   1. Player プレハブを開く（またはシーンの Player を選ぶ）
///   2. PlayerAttackVfx の「▶ プレビュー」を押す
///   3. Scene ビューで対象の VFX オブジェクトを掴んで位置・向き・大きさを合わせる
///   4. 「■ 停止」で止める
/// </summary>
[CustomEditor(typeof(PlayerAttackVfx))]
public sealed class PlayerAttackVfxEditor : Editor
{
    const string PrefsKeySpeed = "PlayerAttackVfxEditor.previewSpeed";

    static PlayerAttackVfx s_previewTarget;
    static int s_previewIndex = -1;
    static double s_lastTime;
    static float s_elapsed;
    static bool s_looping = true;

    SerializedProperty _melee;
    SerializedProperty _entries;
    SerializedProperty _previewEntryIndex;

    void OnEnable()
    {
        _melee = serializedObject.FindProperty("melee");
        _entries = serializedObject.FindProperty("entries");
        _previewEntryIndex = serializedObject.FindProperty("previewEntryIndex");
    }

    void OnDisable()
    {
        StopPreview();
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        var self = (PlayerAttackVfx)target;

        DrawStatusBox(self);

        EditorGUILayout.PropertyField(_melee);
        EditorGUILayout.Space(4);

        DrawPreviewToolbar(self);

        EditorGUILayout.Space(6);
        EditorGUILayout.PropertyField(_entries, true);
        EditorGUILayout.Space(4);
        EditorGUILayout.PropertyField(_previewEntryIndex);
        EditorGUILayout.HelpBox(
            "previewEntryIndex は Play 中のみ有効。エディタ上で見るときは上の「▶ プレビュー」を使う。",
            MessageType.None);

        serializedObject.ApplyModifiedProperties();
    }

    void DrawStatusBox(PlayerAttackVfx self)
    {
        if (!self.enabled)
        {
            EditorGUILayout.HelpBox(
                "このコンポーネントは無効（m_Enabled = 0）です。有効にしないと攻撃VFXは一切出ません。",
                MessageType.Error);
        }

        int total = _entries != null ? _entries.arraySize : 0;
        int missing = 0;
        for (int i = 0; i < total; i++)
        {
            SerializedProperty e = _entries.GetArrayElementAtIndex(i);
            if (e.FindPropertyRelative("vfxObject").objectReferenceValue == null)
            {
                missing++;
            }
        }

        if (total == 0)
        {
            EditorGUILayout.HelpBox("エントリがありません。", MessageType.Warning);
        }
        else if (missing > 0)
        {
            EditorGUILayout.HelpBox(
                $"{total} 件中 {missing} 件で vfxObject が未設定です。未設定のエントリは何も出ません。",
                MessageType.Warning);
        }
        else
        {
            EditorGUILayout.HelpBox($"エントリ {total} 件、すべて設定済み。", MessageType.Info);
        }
    }

    void DrawPreviewToolbar(PlayerAttackVfx self)
    {
        EditorGUILayout.LabelField("エディタ上でのプレビュー（Play 不要）", EditorStyles.boldLabel);

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            int total = _entries != null ? _entries.arraySize : 0;

            for (int i = 0; i < total; i++)
            {
                SerializedProperty e = _entries.GetArrayElementAtIndex(i);
                string label = e.FindPropertyRelative("label").stringValue;
                Object vfx = e.FindPropertyRelative("vfxObject").objectReferenceValue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    bool isPlaying = s_previewTarget == self && s_previewIndex == i;

                    using (new EditorGUI.DisabledScope(vfx == null))
                    {
                        if (GUILayout.Button(isPlaying ? "■ 停止" : "▶ プレビュー", GUILayout.Width(96)))
                        {
                            if (isPlaying)
                            {
                                StopPreview();
                            }
                            else
                            {
                                StartPreview(self, i);
                            }
                        }
                    }

                    EditorGUILayout.LabelField(
                        string.IsNullOrEmpty(label) ? $"エントリ {i}" : label,
                        vfx == null ? EditorStyles.miniLabel : EditorStyles.label);

                    using (new EditorGUI.DisabledScope(vfx == null))
                    {
                        if (GUILayout.Button("選択", GUILayout.Width(48)) && vfx is Transform t)
                        {
                            Selection.activeGameObject = t.gameObject;
                            SceneView.FrameLastActiveSceneView();
                        }
                    }
                }
            }

            EditorGUILayout.Space(2);
            using (new EditorGUILayout.HorizontalScope())
            {
                s_looping = EditorGUILayout.ToggleLeft("ループ再生", s_looping, GUILayout.Width(100));
                if (GUILayout.Button("すべて停止"))
                {
                    StopPreview();
                }
            }

            if (s_previewTarget == self && s_previewIndex >= 0)
            {
                EditorGUILayout.LabelField($"再生中: {s_elapsed:F2} 秒", EditorStyles.miniLabel);
            }
        }
    }

    // ------------------------------------------------------------------ プレビュー

    static void StartPreview(PlayerAttackVfx self, int index)
    {
        StopPreview();

        s_previewTarget = self;
        s_previewIndex = index;
        s_elapsed = 0f;
        s_lastTime = EditorApplication.timeSinceStartup;

        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void StopPreview()
    {
        EditorApplication.update -= Tick;

        ParticleSystem[] systems = ResolveSystems(s_previewTarget, s_previewIndex);
        if (systems != null)
        {
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i] != null)
                {
                    systems[i].Simulate(0f, true, true);
                    systems[i].Clear(true);
                }
            }
        }

        s_previewTarget = null;
        s_previewIndex = -1;
        s_elapsed = 0f;
        SceneView.RepaintAll();
    }

    static void Tick()
    {
        if (s_previewTarget == null || s_previewIndex < 0)
        {
            StopPreview();
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        float dt = Mathf.Clamp((float)(now - s_lastTime), 0f, 0.1f);
        s_lastTime = now;

        ParticleSystem[] systems = ResolveSystems(s_previewTarget, s_previewIndex);
        if (systems == null || systems.Length == 0)
        {
            StopPreview();
            return;
        }

        s_elapsed += dt;

        float longest = 0f;
        for (int i = 0; i < systems.Length; i++)
        {
            if (systems[i] == null)
            {
                continue;
            }

            longest = Mathf.Max(longest, systems[i].main.duration + systems[i].main.startLifetime.constantMax);
        }

        if (s_looping && longest > 0.05f && s_elapsed > longest)
        {
            s_elapsed = 0f;
        }

        for (int i = 0; i < systems.Length; i++)
        {
            if (systems[i] == null)
            {
                continue;
            }

            // restart=true で毎フレーム頭から回し直す。編集中に位置を動かしても破綻しない。
            systems[i].Simulate(s_elapsed, true, true, false);
        }

        SceneView.RepaintAll();
    }

    static ParticleSystem[] ResolveSystems(PlayerAttackVfx self, int index)
    {
        if (self == null || index < 0)
        {
            return null;
        }

        var so = new SerializedObject(self);
        SerializedProperty entries = so.FindProperty("entries");
        if (entries == null || index >= entries.arraySize)
        {
            return null;
        }

        var t = entries.GetArrayElementAtIndex(index).FindPropertyRelative("vfxObject").objectReferenceValue as Transform;
        return t == null ? null : t.GetComponentsInChildren<ParticleSystem>(true);
    }

    // ------------------------------------------------------------------ Scene ギズモ

    void OnSceneGUI()
    {
        var self = (PlayerAttackVfx)target;
        if (_entries == null)
        {
            return;
        }

        for (int i = 0; i < _entries.arraySize; i++)
        {
            SerializedProperty e = _entries.GetArrayElementAtIndex(i);
            if (e.FindPropertyRelative("vfxObject").objectReferenceValue is not Transform t)
            {
                continue;
            }

            bool isPlaying = s_previewTarget == self && s_previewIndex == i;
            Handles.color = isPlaying ? new Color(1f, 0.85f, 0.2f, 1f) : new Color(0.4f, 0.8f, 1f, 0.7f);
            Handles.DrawWireDisc(t.position, t.forward, 0.12f);
            Handles.DrawLine(t.position, t.position + t.forward * 0.25f);

            var style = new GUIStyle(EditorStyles.miniBoldLabel);
            style.normal.textColor = isPlaying ? Color.yellow : Color.white;
            Handles.Label(t.position + Vector3.up * 0.16f, e.FindPropertyRelative("label").stringValue, style);
        }
    }
}
