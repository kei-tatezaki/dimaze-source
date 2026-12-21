using UnityEngine;

/// <summary>
/// 最低限の TimeManager（死に戻り用API）実装。
/// 本来の実装が復旧できたら置き換えてOK。
/// </summary>
public class TimeManager : MonoBehaviour
{
    public static TimeManager instance;

    [Header("日付（会話・採用ログ用）")]
    public int currentDay = 1;

    void Awake()
    {
        instance = this;
    }

    public void ResetToFixedPoint()
    {
        // ここでは何もしない（コンパイル通す用）
        Debug.Log("[TimeManager] ResetToFixedPoint (stub)");
    }
}

