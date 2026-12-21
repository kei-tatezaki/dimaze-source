using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

/// <summary>
/// メニューからテストを回す。結果はコンソールと Temp/DimazeTestResults.txt に出る。
///   DIMAZE/テスト/すばやいテスト（再生しない・数秒）… [Category("Quick")] の付いたテスト
///   DIMAZE/テスト/全部（再生する通しテストも含む・数分。セーブは退避して戻す）
/// </summary>
public static class DimazeTestMenu
{
    [MenuItem("DIMAZE/テスト/すばやいテスト（再生しない）")]
    static void RunQuick()
    {
        Run(new Filter { testMode = TestMode.EditMode, categoryNames = new[] { "Quick" } });
    }

    [MenuItem("DIMAZE/テスト/全部（通しテストも・数分）")]
    static void RunAll()
    {
        Run(new Filter { testMode = TestMode.EditMode });
    }

    static void Run(Filter filter)
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[テスト] 再生を止めてから回してください。");
            return;
        }
        string dirt = SceneDirtGuard.ClearIfUnchanged();
        if (dirt.Length > 0)
            Debug.Log("[テスト] シーンの確認: " + dirt);
        var api = ScriptableObject.CreateInstance<TestRunnerApi>();
        api.Execute(new ExecutionSettings(filter));
        Debug.Log("[テスト] 開始しました。結果はコンソールと Temp/DimazeTestResults.txt に出ます。");
    }
}
