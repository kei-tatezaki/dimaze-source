using System;
using UnityEngine;

/// <summary>
/// TGS 版のリザルトに出す記録。設計: Docs/TGS2026_DemoBuild_Design.md §8-2 / §8-3
///
/// <para>
/// <b>稼いだゴールド</b> — 層1に入ってから <see cref="CoinGainEvents.GoldGained"/> で入った金の合計。
/// 拾った金も売った金も数える（どちらも「その走りで稼いだ」ことに変わりはない）。
/// 初期所持金は <see cref="TgsDemoMode.GrantStartingGold"/> が walletGold に直接書くので数えない。
/// </para>
///
/// <para>
/// <b>本日のベスト</b> — ボスに到達するまでのタイムの、その日の最速。PlayerPrefs に日付キーで持つ。
/// ブースの PC 1 台の中だけで完結すればよいので、サーバーもファイルも要らない。
/// 日付が変わると自動で別のキーになり、前日の記録は見えなくなる。
/// </para>
/// </summary>
public static class TgsRunRecord
{
    const string BestKeyPrefix = "tgs_best_arrival_";

    static bool _subscribed;

    /// <summary>今の走りで稼いだゴールド。</summary>
    public static int EarnedGold { get; private set; }

    // Domain Reload 無効でも Play のたびに 0 から始める。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        EarnedGold = 0;
        _subscribed = false;
    }

    /// <summary>層1に入るたびに呼ぶ。稼ぎを 0 に戻し、購読を張り直す。</summary>
    public static void ResetRun()
    {
        EarnedGold = 0;
        EnsureSubscribed();
    }

    static void EnsureSubscribed()
    {
        // 張りっぱなしの二重登録を避けるため、必ず外してから付ける。
        // CoinGainEvents 側が自分の購読者を掃除する作りに変わっても、ここで毎回張り直せば取りこぼさない。
        CoinGainEvents.GoldGained -= OnGoldGained;
        CoinGainEvents.GoldGained += OnGoldGained;
        _subscribed = true;
    }

    static void OnGoldGained(int amount)
    {
        if (amount > 0)
            EarnedGold += amount;
    }

    static string TodayKey => BestKeyPrefix + DateTime.Now.ToString("yyyyMMdd");

    /// <summary>本日のベスト（秒）。記録が無ければ 0。</summary>
    public static float ReadTodayBest()
    {
        try
        {
            return PlayerPrefs.GetFloat(TodayKey, 0f);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TgsRunRecord] 本日のベストを読めませんでした: {e.Message}");
            return 0f;
        }
    }

    /// <summary>
    /// 到達タイムを提出する。本日のベストを更新したら保存して true。
    /// <paramref name="previousBest"/> には提出前のベスト（無ければ 0）が入る。
    /// 0 以下のタイム（計測できていない）は記録しない。
    /// </summary>
    public static bool SubmitArrival(float seconds, out float previousBest)
    {
        previousBest = ReadTodayBest();

        if (!_subscribed)
            Debug.LogWarning("[TgsRunRecord] 稼ぎの購読が張られていません。層1を通らずに到達した可能性があります（デバッグ起動など）。");

        if (seconds <= 0f)
            return false;

        if (previousBest > 0f && seconds >= previousBest)
            return false;

        try
        {
            PlayerPrefs.SetFloat(TodayKey, seconds);
            PlayerPrefs.Save();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TgsRunRecord] 本日のベストを保存できませんでした: {e.Message}");
            return false;
        }

        Debug.Log($"[TgsRunRecord] 本日のベスト更新: {seconds:0.0} 秒（前回 {previousBest:0.0} 秒）");
        return true;
    }

    /// <summary>ブース開始前に係員が記録を消すための口。エディタのメニューなどから呼ぶ。</summary>
    public static void ClearTodayBest()
    {
        PlayerPrefs.DeleteKey(TodayKey);
        PlayerPrefs.Save();
    }
}
