using System;
using System.IO;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

// Claude: measures script compile + domain reload time (2026-11-12, script cleanup).
// Results: Debug.Log "[CompileTimer]" and Library/ClaudeCompileTimes.log
[InitializeOnLoad]
static class ClaudeCompileTimer
{
    const string KeyStart = "ClaudeCompileTimer.start";
    const string KeyCompileEnd = "ClaudeCompileTimer.compileEnd";
    const string KeyReloadStart = "ClaudeCompileTimer.reloadStart";
    const string KeyAsm = "ClaudeCompileTimer.asm";

    static double Now => (DateTime.UtcNow - new DateTime(2026, 1, 1)).TotalSeconds;

    static ClaudeCompileTimer()
    {
        CompilationPipeline.compilationStarted += _ =>
        {
            SessionState.SetString(KeyStart, Now.ToString("R"));
            SessionState.SetString(KeyAsm, "");
        };
        CompilationPipeline.assemblyCompilationFinished += (path, msgs) =>
        {
            SessionState.SetString(KeyAsm, SessionState.GetString(KeyAsm, "") + Path.GetFileNameWithoutExtension(path) + " ");
        };
        CompilationPipeline.compilationFinished += _ =>
        {
            SessionState.SetString(KeyCompileEnd, Now.ToString("R"));
        };
        AssemblyReloadEvents.beforeAssemblyReload += () =>
        {
            SessionState.SetString(KeyReloadStart, Now.ToString("R"));
        };
        EditorApplication.delayCall += Report;
    }

    static void Report()
    {
        string s = SessionState.GetString(KeyStart, "");
        if (string.IsNullOrEmpty(s)) return;
        double start = double.Parse(s);
        double cEnd = double.Parse(SessionState.GetString(KeyCompileEnd, s));
        double rStart = double.Parse(SessionState.GetString(KeyReloadStart, SessionState.GetString(KeyCompileEnd, s)));
        double end = Now;
        string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} compile={1:F1}s wait={2:F1}s reload={3:F1}s total={4:F1}s asm=[{5}]",
            DateTime.Now, cEnd - start, rStart - cEnd, end - rStart, end - start, SessionState.GetString(KeyAsm, "").Trim());
        Debug.Log("[CompileTimer] " + line);
        try { File.AppendAllText(Path.Combine(Application.dataPath, "../Library/ClaudeCompileTimes.log"), line + "\n"); } catch { }
        SessionState.EraseString(KeyStart);
    }
}
