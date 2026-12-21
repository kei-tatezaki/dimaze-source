using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="EnemyDamageVoice"/> のクリップ欄をファイル名から自動で埋める。
///
/// 敵が増えるたびに軽3本・重2本・死亡3本を手でドラッグするのは、単純に事故る。
/// 1本入れ忘れても無音にならず「たまに鳴らない」になるので、気づくのが最悪のタイミングになる。
///
/// 命名規約（大小文字は問わない）:
///   *_hit_heavy_*  → 重い被弾
///   *_hit_*        → 軽い被弾（heavy を含むものは除く）
///   *_die_*        → 死亡
///
/// 探索先: Assets/_Project/RogueAI/Audio/Voice/&lt;プレハブのあるフォルダ名&gt;/
///   例) Characters/Enemies/Gorotsuki/ゴロツキ.prefab → Audio/Voice/Gorotsuki/
/// </summary>
public static class EnemyDamageVoiceAutoAssign
{
    const string VoiceRoot = "Assets/_Project/RogueAI/Audio/Voice";

    [MenuItem("Tools/RogueAI/敵ボイス/選択中のプレハブへ自動割り当て")]
    static void AssignToSelection()
    {
        GameObject[] targets = Selection.GetFiltered<GameObject>(SelectionMode.Assets);
        if (targets.Length == 0)
        {
            EditorUtility.DisplayDialog("敵ボイス自動割り当て",
                "Project ウィンドウで敵のプレハブを選んでから実行してください。", "OK");
            return;
        }

        int done = 0;
        foreach (GameObject target in targets)
            if (Assign(target))
                done++;

        AssetDatabase.SaveAssets();
        Debug.Log($"敵ボイス自動割り当て: {done} / {targets.Length} 件に適用しました。");
    }

    [MenuItem("Tools/RogueAI/敵ボイス/選択中のプレハブへ自動割り当て", true)]
    static bool AssignToSelectionValidate() =>
        Selection.GetFiltered<GameObject>(SelectionMode.Assets).Length > 0;

    /// <summary>1 プレハブぶんの割り当て。適用できたら true。</summary>
    public static bool Assign(GameObject prefabAsset)
    {
        string prefabPath = AssetDatabase.GetAssetPath(prefabAsset);
        if (string.IsNullOrEmpty(prefabPath))
            return false;

        string folderName = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(prefabPath));
        string voiceFolder = $"{VoiceRoot}/{folderName}";

        if (!AssetDatabase.IsValidFolder(voiceFolder))
        {
            Debug.LogWarning($"敵ボイス: フォルダが見つかりません → {voiceFolder} ({prefabAsset.name})", prefabAsset);
            return false;
        }

        var light = new List<AudioClip>();
        var heavy = new List<AudioClip>();
        var death = new List<AudioClip>();

        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { voiceFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null)
                continue;

            string n = clip.name.ToLowerInvariant();
            if (n.Contains("die") || n.Contains("death"))
                death.Add(clip);
            else if (n.Contains("heavy"))
                heavy.Add(clip);
            else if (n.Contains("hit"))
                light.Add(clip);
        }

        // 名前順にしておく。Inspector 上の並びが毎回変わると差分レビューが読めない。
        light.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        heavy.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        death.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var voice = root.GetComponent<EnemyDamageVoice>();
            if (voice == null)
                voice = root.AddComponent<EnemyDamageVoice>();

            var so = new SerializedObject(voice);
            Fill(so.FindProperty("lightHitClips"), light);
            Fill(so.FindProperty("heavyHitClips"), heavy);
            Fill(so.FindProperty("deathClips"), death);
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        Debug.Log($"敵ボイス割り当て [{prefabAsset.name}] 軽{light.Count} / 重{heavy.Count} / 死{death.Count}", prefabAsset);
        return true;
    }

    static void Fill(SerializedProperty array, List<AudioClip> clips)
    {
        if (array == null)
            return;

        array.ClearArray();
        array.arraySize = clips.Count;
        for (int i = 0; i < clips.Count; i++)
            array.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
    }
}
