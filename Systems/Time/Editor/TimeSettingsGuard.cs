using UnityEditor;
using UnityEngine;

/// <summary>
/// エディタで再生中に Time.fixedDeltaTime を変えると、プロジェクト設定（TimeManager）にそのまま残り、
/// 保存されるとビルドにも入る（2026-10-16 に 0.0003125 秒で保存されていた）。
/// 再生を止めたとき・始めるとき・コンパイル後に、物理の刻みを既定（<see cref="TimeScaleGuard.BaseFixedDelta"/>）へ戻して保存する。
/// </summary>
[InitializeOnLoad]
static class TimeSettingsGuard
{
    static TimeSettingsGuard()
    {
        EditorApplication.playModeStateChanged += s =>
        {
            if (s == PlayModeStateChange.EnteredEditMode || s == PlayModeStateChange.ExitingEditMode)
                Fix();
        };
        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                Fix();
        };
    }

    [MenuItem("DIMAZE/時間/物理の刻みを既定に戻す")]
    static void Fix()
    {
        bool changed = false;
        if (Mathf.Abs(Time.fixedDeltaTime - TimeScaleGuard.BaseFixedDelta) > 0.00001f)
        {
            Debug.LogWarning($"[TimeSettingsGuard] 物理の刻みが {Time.fixedDeltaTime:0.######} 秒になっていたので {TimeScaleGuard.BaseFixedDelta} 秒に戻した");
            Time.fixedDeltaTime = TimeScaleGuard.BaseFixedDelta;
            changed = true;
        }
        if (!Mathf.Approximately(Time.timeScale, 1f))
        {
            Time.timeScale = 1f;
            changed = true;
        }
        if (!changed)
            return;
        // プロジェクト設定は SaveAssetIfDirty では書かれない。SaveAssets で TimeManager.asset へ書く。
        Object[] tm = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset");
        if (tm != null && tm.Length > 0)
            EditorUtility.SetDirty(tm[0]);
        AssetDatabase.SaveAssets();
    }
}
