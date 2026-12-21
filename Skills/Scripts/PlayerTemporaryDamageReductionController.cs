using UnityEngine;

/// <summary>
/// 一定時間、被ダメージを割合で軽減する汎用コンポーネント。
/// もとは Banjaシールド（被ダメ 50% カット）用だったが、そちらは
/// バーサーク（被ダメ<b>増加</b>／<see cref="BerserkState"/>）へ作り替えられたため、
/// 現在は軽減側を必要とする効果のための共通部品として残っている。
/// </summary>
[DisallowMultipleComponent]
public class PlayerTemporaryDamageReductionController : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)] float activeReductionFraction;
    float endsAtUnscaled;

    public bool IsActive => activeReductionFraction > 0f && Time.unscaledTime < endsAtUnscaled;

    /// <summary>1.0 = 軽減なし、0.5 = 50% カット後の倍率。</summary>
    public float GetIncomingDamageMultiplier()
    {
        if (!IsActive)
        {
            activeReductionFraction = 0f;
            return 1f;
        }

        return 1f - Mathf.Clamp01(activeReductionFraction);
    }

    /// <summary>fraction=0.5 で被ダメージ 50% 軽減。既存より長い場合のみ延長する。</summary>
    public void GrantDamageReduction(float fraction, float seconds)
    {
        if (seconds <= 0f)
            return;

        activeReductionFraction = Mathf.Max(activeReductionFraction, Mathf.Clamp01(fraction));
        float until = Time.unscaledTime + seconds;
        if (until > endsAtUnscaled)
            endsAtUnscaled = until;
    }

    public void Clear()
    {
        activeReductionFraction = 0f;
        endsAtUnscaled = 0f;
    }
}
