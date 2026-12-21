using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 複数のシーンを順に開いて <see cref="SurfaceType"/> を自動推定で付けていく一括ツール。
/// 作業前のシーン構成は最後に復元する。
///
/// メニュー: Tools → RogueAI → 材質を全シーンに自動割り当て
/// </summary>
public static class SurfaceTypeBatchSceneAssigner
{
    /// <summary>対象にするシーンが入っているフォルダ。デモシーンやアセット付属シーンは触らない。</summary>
    static readonly string[] TargetFolders =
    {
        "Assets/_Project/RogueAI/Scenes/Gameplay",
        "Assets/_Project/RogueAI/Scenes/Boot",
        "Assets/_Project/RogueAI/NPC/Scenes",
    };

    [MenuItem("Tools/RogueAI/材質を全シーンに自動割り当て", false, 202)]
    public static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string[] guids = AssetDatabase.FindAssets("t:Scene", TargetFolders);
        var scenePaths = new List<string>();
        foreach (string guid in guids)
            scenePaths.Add(AssetDatabase.GUIDToAssetPath(guid));
        scenePaths.Sort();

        bool proceed = EditorUtility.DisplayDialog(
            "材質の一括割り当て",
            $"{scenePaths.Count} 個のシーンを順に開いて SurfaceType を付けます。\n"
            + "各シーンは自動で保存されます。よろしいですか？",
            "実行する",
            "やめる");
        if (!proceed)
            return;

        SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
        var report = new StringBuilder();
        int grandTotal = 0;

        try
        {
            for (int i = 0; i < scenePaths.Count; i++)
            {
                string path = scenePaths[i];
                EditorUtility.DisplayProgressBar(
                    "材質の一括割り当て",
                    $"{System.IO.Path.GetFileName(path)} ({i + 1}/{scenePaths.Count})",
                    (float)i / Mathf.Max(1, scenePaths.Count));

                UnityEngine.SceneManagement.Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int added = AssignInOpenScene(out Dictionary<SurfaceKind, int> tally);
                grandTotal += added;

                if (added > 0)
                    EditorSceneManager.SaveScene(scene);

                report.Append(System.IO.Path.GetFileNameWithoutExtension(path)).Append(": ");
                if (added == 0)
                {
                    report.AppendLine("対象なし");
                }
                else
                {
                    var parts = new List<string>();
                    foreach (KeyValuePair<SurfaceKind, int> pair in tally)
                        parts.Add($"{pair.Key} {pair.Value}");
                    report.AppendLine($"{added} 個 ({string.Join(", ", parts)})");
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            if (originalSetup != null && originalSetup.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
        }

        Debug.Log($"[SurfaceTypeBatch] 合計 {grandTotal} 個に SurfaceType を付けました。\n{report}");
    }

    /// <summary>
    /// 開いているシーンの非トリガーコライダーに、推測できた材質だけ付けていく。
    /// すでに <see cref="SurfaceType"/> が付いているものは触らない。
    /// </summary>
    public static int AssignInOpenScene(out Dictionary<SurfaceKind, int> tally)
    {
        tally = new Dictionary<SurfaceKind, int>();
        int added = 0;

        Collider[] colliders = Object.FindObjectsByType<Collider>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        foreach (Collider col in colliders)
        {
            if (col == null || col.isTrigger)
                continue;

            // キャラクターは血エフェクト側の担当なので対象外
            if (col.GetComponentInParent<Health>() != null
                || col.GetComponentInParent<BodyPart>() != null
                || col.GetComponentInParent<CharacterController>() != null)
                continue;

            // 手で付けたものを上書きしない
            if (col.GetComponentInParent<SurfaceType>() != null)
                continue;

            GameObject go = col.gameObject;
            if (!SurfaceTypeAssignWindow.TryGuessKind(go, out SurfaceKind kind))
                continue;

            SurfaceType surface = Undo.AddComponent<SurfaceType>(go);
            surface.SetKind(kind);
            EditorUtility.SetDirty(surface);

            tally.TryGetValue(kind, out int c);
            tally[kind] = c + 1;
            added++;
        }

        return added;
    }
}
