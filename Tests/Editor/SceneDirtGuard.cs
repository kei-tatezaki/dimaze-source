using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 「変更あり（*）」になっているのに、中身はディスクと 1 バイトも違わないシーンの印を外す（2026-10-16）。
///
/// PersistentBootstrap はスクリプトを読み直すたびに中身が変わらないまま「変更あり」になる。
/// そのままテストを回すと、保存するか聞かれる（MCP から回すと聞かれずに保存される）。
/// 本当に変更があるシーンには触らない（その場合はいつもどおり Unity が聞く）。
/// </summary>
public static class SceneDirtGuard
{
    public static string ClearIfUnchanged()
    {
        var report = new System.Text.StringBuilder();
        string tmpDir = Path.GetFullPath("Temp/SceneDirtGuard");
        Directory.CreateDirectory(tmpDir);
        MethodInfo clear = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isDirty || string.IsNullOrEmpty(scene.path) || !scene.isLoaded)
                continue;

            // Assets の外には書けないので、Assets 内の無視される場所（~ 付き）に写しを書いて比べる
            string copyAsset = "Assets/ClaudeTmp~/scene_dirt_check.unity";
            Directory.CreateDirectory(Path.GetFullPath("Assets/ClaudeTmp~"));
            if (!EditorSceneManager.SaveScene(scene, copyAsset, true))
            {
                report.AppendLine(scene.name + ": 写しが作れなかったのでそのまま");
                continue;
            }
            bool same = BytesEqual(File.ReadAllBytes(Path.GetFullPath(copyAsset)),
                File.ReadAllBytes(Path.GetFullPath(scene.path)));
            if (same && clear != null)
            {
                clear.Invoke(null, new object[] { scene });
                report.AppendLine(scene.name + ": 中身は同じだったので印を外した");
            }
            else
            {
                report.AppendLine(scene.name + ": 本当に変更がある（そのまま）");
            }
        }
        return report.ToString();
    }

    static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }
}
