#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

/// <summary>
/// ミキサーを経由しない音を洗い出す検査。
///
/// 出力先グループの無い AudioSource は、音量設定にもスロー中のダッキングにも従わない。
/// 鳴ってはいるので気づきにくく、たいていは「なぜか設定が効かない」と言われてから気づく。
///
/// 実行時なら <see cref="GameAudioRouter"/> が拾うので、直置きの未設定は致命傷ではない。
/// ただし拾われるのは早くて次のフレーム、掃除頼みなら最大 <see cref="GameAudioRouter.SweepIntervalSeconds"/> 秒後で、
/// Instantiate 直後に playOnAwake で鳴り出す短い音はその間ずっと素通りする。
/// だからアセット側に焼いておくのが確実で、ここはそのための一覧を出す。
/// </summary>
public static class GameAudioRoutingValidator
{
    const string PrefabSearchRoot = "Assets/_Project";

    [MenuItem("RogueAI/Audio/未ルーティングの音を検出")]
    public static void Validate()
    {
        GameAudioMixerService.InvalidateCache();

        var errors = new StringBuilder();
        int errorCount = CheckMixer(errors);

        var scenes = new List<string>();
        var prefabs = new List<string>();
        CollectOpenScenes(scenes);
        CollectPrefabs(prefabs);

        var report = new StringBuilder();

        if (errorCount > 0)
        {
            report.AppendLine($"■ ミキサーの異常（{errorCount} 件）— これは直す必要がある");
            report.Append(errors);
        }

        if (scenes.Count > 0)
        {
            report.AppendLine($"■ シーン内の未設定 AudioSource（{scenes.Count} 件）");
            report.AppendLine("  実行時に SFX へ自動で流れるが、鳴り出しの一瞬は素通りする。");
            AppendCapped(report, scenes);
        }

        if (prefabs.Count > 0)
        {
            report.AppendLine($"■ プレハブ内の未設定 AudioSource（{prefabs.Count} 件）");
            report.AppendLine("  Instantiate 直後に playOnAwake で鳴る音はダッキングを素通りする。");
            report.AppendLine("  「RogueAI/Audio/未ルーティングのプレハブを SFX へ流す」で一括設定できる。");
            AppendCapped(report, prefabs);
        }

        if (errorCount == 0 && scenes.Count == 0 && prefabs.Count == 0)
        {
            Debug.Log("[GameAudioRoutingValidator] すべての AudioSource に出力先グループが設定されています。");
            return;
        }

        if (errorCount > 0)
            Debug.LogError($"[GameAudioRoutingValidator]\n{report}");
        else
            Debug.LogWarning($"[GameAudioRoutingValidator]\n{report}");
    }

    static void AppendCapped(StringBuilder report, List<string> lines, int cap = 40)
    {
        for (int i = 0; i < lines.Count && i < cap; i++)
            report.AppendLine("  ・" + lines[i]);

        if (lines.Count > cap)
            report.AppendLine($"  …ほか {lines.Count - cap} 件");
    }

    static int CheckMixer(StringBuilder report)
    {
        if (GameAudioMixerService.Mixer == null)
        {
            report.AppendLine($"  ・ミキサーが読めない: Resources/{GameAudioMixerService.ResourcePath}");
            return 1;
        }

        int problems = 0;

        if (GameAudioMixerService.BgmGroup == null)
        {
            report.AppendLine("  ・BGM グループが無い");
            problems++;
        }

        if (GameAudioMixerService.SfxGroup == null)
        {
            report.AppendLine("  ・SFX グループが無い");
            problems++;
        }

        if (!GameAudioMixerService.HasSfxNoDuckGroup)
        {
            report.AppendLine(
                "  ・SfxNoDuck グループが無い。奪取音と吸収成立音（Justavoid）もダッキング対象に落ちる");
            problems++;
        }

        // ローパスは露出パラメータが無いと黙って効かないだけなので、ここで気づけるようにする。
        // 判定に GetFloat を使わないのは、再生していないエディタでの戻り値が当てにならないため。
        // アセットの m_ExposedParameters を直接読むほうが確実。
        HashSet<string> exposed = ReadExposedParameterNames(GameAudioMixerService.Mixer);

        problems += RequireExposed(report, exposed, GameAudioMixerService.BgmLowpassParam, "BGM");
        problems += RequireExposed(report, exposed, GameAudioMixerService.SfxLowpassParam, "SFX");

        return problems;
    }

    static int RequireExposed(
        StringBuilder report, HashSet<string> exposed, string parameterName, string groupName)
    {
        if (exposed.Contains(parameterName))
            return 0;

        report.AppendLine(
            $"  ・露出パラメータ {parameterName} が無い。"
            + $"{groupName} グループの Lowpass の Cutoff freq を露出してこの名前を付ける");
        return 1;
    }

    static HashSet<string> ReadExposedParameterNames(AudioMixer mixer)
    {
        var names = new HashSet<string>();
        if (mixer == null)
            return names;

        var so = new SerializedObject(mixer);
        SerializedProperty list = so.FindProperty("m_ExposedParameters");
        if (list == null || !list.isArray)
            return names;

        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty name = list.GetArrayElementAtIndex(i).FindPropertyRelative("name");
            if (name != null && !string.IsNullOrEmpty(name.stringValue))
                names.Add(name.stringValue);
        }

        return names;
    }

    static void CollectOpenScenes(List<string> into)
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (AudioSource source in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source.outputAudioMixerGroup == null)
                        into.Add($"{scene.name}: {GetPath(source.transform)}");
                }
            }
        }
    }

    static void CollectPrefabs(List<string> into)
    {
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabSearchRoot });

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            foreach (AudioSource source in prefab.GetComponentsInChildren<AudioSource>(true))
            {
                if (source.outputAudioMixerGroup == null)
                    into.Add($"{path} : {GetPath(source.transform)}");
            }
        }
    }

    /// <summary>
    /// 未設定のプレハブ AudioSource を SFX グループへ一括で焼く。
    /// BGM 扱いにしたいものが混ざりうるので、実行後に差分は必ず目で確認すること。
    /// </summary>
    [MenuItem("RogueAI/Audio/未ルーティングのプレハブを SFX へ流す")]
    public static void FixPrefabs()
    {
        GameAudioMixerService.InvalidateCache();
        AudioMixerGroup sfx = GameAudioMixerService.SfxGroup;
        if (sfx == null)
        {
            Debug.LogWarning("[GameAudioRoutingValidator] SFX グループが読めないため中止しました。");
            return;
        }

        var pending = new List<string>();
        CollectPrefabs(pending);
        if (pending.Count == 0)
        {
            Debug.Log("[GameAudioRoutingValidator] 差し込む対象はありませんでした。");
            return;
        }

        bool go = EditorUtility.DisplayDialog(
            "未ルーティングのプレハブを SFX へ流す",
            $"{PrefabSearchRoot} 配下のプレハブにある未設定の AudioSource を\n"
            + $"すべて SFX グループへ設定します（{pending.Count} 件）。\n\n"
            + "BGM 扱いにしたいものが混ざっている場合は手で戻す必要があります。\n"
            + "取り消しはバージョン管理の差分からになります。実行しますか？",
            "実行する",
            "やめる");

        if (!go)
            return;

        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabSearchRoot });
        var touched = new List<string>();

        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                EditorUtility.DisplayProgressBar(
                    "未ルーティングのプレハブを SFX へ流す", path, (float)i / guids.Length);

                // プレハブ資産の書き換えは LoadPrefabContents / SaveAsPrefabAsset が正規手順。
                // LoadAssetAtPath のインスタンスへ直接書くと、バリアントや入れ子で保存が落ちる。
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                if (contents == null)
                    continue;

                bool dirty = false;
                foreach (AudioSource source in contents.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source.outputAudioMixerGroup != null)
                        continue;

                    source.outputAudioMixerGroup = sfx;
                    dirty = true;
                }

                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    touched.Add(path);
                }

                PrefabUtility.UnloadPrefabContents(contents);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[GameAudioRoutingValidator] {touched.Count} 個のプレハブを SFX へ流しました。\n"
                  + string.Join("\n", touched));
    }

    static string GetPath(Transform target)
    {
        var stack = new Stack<string>();
        for (Transform t = target; t != null; t = t.parent)
            stack.Push(t.name);

        return string.Join("/", stack);
    }
}
#endif
