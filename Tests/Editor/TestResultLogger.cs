using System;
using System.IO;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

/// <summary>
/// テストの結果を 1 件ずつファイルに書き出す（Temp/DimazeTestResults.txt）。
/// 再生をまたぐテストはドメインの読み直しで外部から結果を追えなくなるため、ここで残す。
/// 新しい実行が始まるたびに書き直す。
/// </summary>
[InitializeOnLoad]
public static class TestResultLogger
{
    public static readonly string FilePath = Path.GetFullPath("Temp/DimazeTestResults.txt");

    static TestResultLogger()
    {
        var api = ScriptableObject.CreateInstance<TestRunnerApi>();
        api.RegisterCallbacks(new Callbacks());
    }

    sealed class Callbacks : ICallbacks
    {
        public void RunStarted(ITestAdaptor testsToRun)
        {
            File.WriteAllText(FilePath, $"# 開始 {DateTime.Now:HH:mm:ss}\n");
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            string summary = $"合格 {result.PassCount} / 失敗 {result.FailCount} / 飛ばし {result.SkipCount}";
            File.AppendAllText(FilePath, $"# 終了 {DateTime.Now:HH:mm:ss} {summary}\n");
            string body = File.ReadAllText(FilePath);
            if (result.FailCount > 0)
                Debug.LogWarning("[テスト] 失敗あり: " + summary + "\n" + body);
            else
                Debug.Log("[テスト] 全部合格: " + summary + "\n" + body);
        }

        public void TestStarted(ITestAdaptor test) { }

        public void TestFinished(ITestResultAdaptor result)
        {
            if (result.Test.IsSuite)
                return;
            string line = $"{result.TestStatus}\t{result.Test.FullName}\t{result.Duration:0.0}s";
            if (result.TestStatus == TestStatus.Failed)
                line += "\n    " + (result.Message ?? "").Replace("\n", "\n    ")
                    + "\n    " + (result.StackTrace ?? "").Replace("\n", "\n    ");
            File.AppendAllText(FilePath, line + "\n");
        }
    }
}
