using UnityEngine;

/// <summary>
/// 敵のプレイヤー追跡 ON/OFF（PlayerPrefs フォールバック）。
/// </summary>
public static class EnemyChasePolicy
{
    const string PrefsKey = "GameSettings.AllowEnemyChaseAgainstPlayer";

    public static bool AllowAgainstPlayer => PlayerPrefs.GetInt(PrefsKey, 1) != 0;

    public static void SetAllowAgainstPlayer(bool allow)
    {
        PlayerPrefs.SetInt(PrefsKey, allow ? 1 : 0);
        PlayerPrefs.Save();
    }
}
