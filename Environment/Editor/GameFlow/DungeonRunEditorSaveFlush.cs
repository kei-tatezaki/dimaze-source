#if UNITY_EDITOR
using UnityEditor;

/// <summary>
/// Editor の Stop では OnApplicationQuit が走らないことがあるため、Play 終了前にセーブする。
/// </summary>
[InitializeOnLoad]
static class DungeonRunEditorSaveFlush
{
    static DungeonRunEditorSaveFlush()
    {
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode)
            return;

        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.HasActiveSlot)
            session.FlushActiveSlot();
    }
}
#endif
