using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="MajarkBossAudio"/> のリグを組み立てるエディタ拡張。
///
/// <para>
/// クリップの割り当ては手作業でもできるが、本数があるうえに
/// 「地響きは L1/L2/L3 の順」といった間違えやすい対応が多い。ここで固定してしまう。
/// </para>
///
/// <para>
/// 既にシーンにリグがある場合は作り直さず、クリップの差し直しだけを行う。
/// Inspector で詰めた音量やタイミングを壊さないため。
/// </para>
/// </summary>
static class MajarkBossAudioSetup
{
    const string ClipFolder = "Assets/_Project/RogueAI/Audio/Sound/Majark";

    /// <summary>
    /// ボス本体。ここに直接付けるのは、音がボスの位置から鳴ってほしいのと、
    /// どのシーンに湧いても付いて回ってほしいため。
    /// （シーンに置いた単独のリグだと、湧く場所が変わるたびに置き直しになる）
    /// </summary>
    const string BossPrefabPath = "Assets/_Project/RogueAI/Characters/Enemies/Boss/Majak.prefab";

    /// <summary>フィールド名 → クリップのファイル名。ここが唯一の対応表。</summary>
    static readonly (string field, string clip)[] Bindings =
    {
        ("rumbleFarClip",      "SFX_Majark_Rumble_L1"),
        ("rumbleMidClip",      "SFX_Majark_Rumble_L2"),
        ("rumbleNearClip",     "SFX_Majark_Rumble_L3"),
        // 咆哮は前振り＋叫びの2本立てだったが、いまは録り下ろしの1本で丸ごと賄う。
        // telegraphClip は空のままで正しい（<see cref="MajarkBossAudio"/> 側で null を許容している）。
        ("screamPipeClip",     "SFX_Majark_Bark"),
        ("screamMadnessClip",  "SFX_Majark_Bark"),
        ("stepLightClip",      "SFX_Majark_Step_Light"),
        ("stompHeavyClip",     "SFX_Majark_Stomp_Heavy"),
        ("landImpactClip",     "SFX_Majark_Land_Impact"),
        ("landSubClip",        "SFX_Majark_Land_Sub"),
    };

    [MenuItem("RogueAI/Audio/マジャークの音を組み立てる")]
    static void Build()
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(BossPrefabPath);
        if (contents == null)
        {
            Debug.LogError($"[マジャーク音響] ボスのプレハブが見つかりません: {BossPrefabPath}");
            return;
        }

        try
        {
            MajarkBossAudio rig = contents.GetComponent<MajarkBossAudio>();
            bool created = rig == null;
            if (created)
                rig = contents.AddComponent<MajarkBossAudio>();

            int assigned = AssignClips(rig, out string missing);
            PrefabUtility.SaveAsPrefabAsset(contents, BossPrefabPath);

            string head = created
                ? $"{contents.name} に MajarkBossAudio を追加しました。"
                : "既存の MajarkBossAudio にクリップを差し直しました。";

            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath);
            if (string.IsNullOrEmpty(missing))
                Debug.Log($"[マジャーク音響] {head} クリップ {assigned}/{Bindings.Length} 本を割り当て。", prefabAsset);
            else
                Debug.LogWarning($"[マジャーク音響] {head} クリップ {assigned}/{Bindings.Length} 本を割り当て。"
                                 + $"\n見つからなかった音: {missing}\n{ClipFolder} を確認してください。", prefabAsset);

            EditorGUIUtility.PingObject(prefabAsset);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    [MenuItem("RogueAI/Audio/マジャークの音を点検する")]
    static void Validate()
    {
        var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath);
        MajarkBossAudio rig = prefabAsset != null ? prefabAsset.GetComponent<MajarkBossAudio>() : null;

        // プレハブに無ければ、シーンに単独で置かれたリグも見に行く。
        if (rig == null)
            rig = Object.FindFirstObjectByType<MajarkBossAudio>(FindObjectsInactive.Include);

        if (rig == null)
        {
            Debug.LogWarning("[マジャーク音響] MajarkBossAudio が見つかりません。"
                             + "「RogueAI/Audio/マジャークの音を組み立てる」を先に実行してください。");
            return;
        }

        var so = new SerializedObject(rig);
        var empty = new System.Collections.Generic.List<string>();

        foreach ((string field, string _) in Bindings)
        {
            SerializedProperty prop = so.FindProperty(field);
            if (prop == null || prop.objectReferenceValue == null)
                empty.Add(field);
        }

        if (empty.Count == 0)
            Debug.Log($"[マジャーク音響] クリップ {Bindings.Length} 本すべて割り当て済みです。({rig.name})", rig);
        else
            Debug.LogWarning($"[マジャーク音響] 未割り当て: {string.Join(", ", empty)}", rig);
    }

    /// <summary>
    /// クリップを差し込む。既に同じものが入っていれば結果は変わらないので、
    /// 何度実行しても Inspector の他の設定は動かない。
    /// </summary>
    static int AssignClips(MajarkBossAudio rig, out string missing)
    {
        var so = new SerializedObject(rig);
        var notFound = new System.Collections.Generic.List<string>();
        int assigned = 0;

        foreach ((string field, string clipName) in Bindings)
        {
            SerializedProperty prop = so.FindProperty(field);
            if (prop == null)
            {
                notFound.Add($"{field}(フィールド無し)");
                continue;
            }

            AudioClip clip = LoadClip(clipName);
            if (clip == null)
            {
                notFound.Add(clipName);
                continue;
            }

            prop.objectReferenceValue = clip;
            assigned++;
        }

        so.ApplyModifiedProperties();
        missing = string.Join(", ", notFound);
        return assigned;
    }

    static AudioClip LoadClip(string clipName)
    {
        // 名前で検索してからパスを確定させる。拡張子が wav 以外に差し替わっても拾えるようにするため。
        string[] guids = AssetDatabase.FindAssets($"{clipName} t:AudioClip", new[] { ClipFolder });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path) != clipName)
                continue;

            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        return null;
    }
}
