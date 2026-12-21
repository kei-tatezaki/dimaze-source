using UnityEngine;

/// <summary>
/// ゲーム内ガイド（contextual hint）中の時間停止。ネスト可能。
/// </summary>
public static class GameplayGuidePause
{
    static float savedTimeScale = 1f;
    static int pauseDepth;

    public static bool IsPaused => pauseDepth > 0;

    public static void Begin()
    {
        if (pauseDepth == 0)
        {
            savedTimeScale = Time.timeScale;
            if (savedTimeScale <= 0f)
                savedTimeScale = 1f;
            Time.timeScale = 0f;
        }

        pauseDepth++;
    }

    public static void End()
    {
        if (pauseDepth <= 0)
            return;

        pauseDepth--;
        if (pauseDepth > 0)
            return;

        if (GameplayMenuPause.IsPaused)
        {
            Time.timeScale = 0f;
            return;
        }

        Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        savedTimeScale = 1f;
    }

    /// <summary>
    /// ネストの深さを無視して停止を解除する。シーン遷移でコルーチンごと消えたとき用。
    /// これが無いと、演出の途中でタイトルへ戻したときに timeScale が 0 のまま固まる。
    /// </summary>
    public static void ForceClear()
    {
        pauseDepth = 0;

        if (GameplayMenuPause.IsPaused)
        {
            Time.timeScale = 0f;
            savedTimeScale = 1f;
            return;
        }

        Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        savedTimeScale = 1f;
    }
}
