using System;
using System.Collections;
using UnityEngine;

/// <summary>ギルド就寝時の暗転演出。</summary>
[DisallowMultipleComponent]
public sealed class GuildSleepSequencePlayer : MonoBehaviour
{
    const float FadeInSeconds = 0.55f;
    const float HoldSeconds = 1.15f;
    const float FadeOutSeconds = 0.45f;

    static GuildSleepSequencePlayer instance;
    bool running;

    public static GuildSleepSequencePlayer Ensure()
    {
        if (instance != null)
            return instance;

        instance = FindFirstObjectByType<GuildSleepSequencePlayer>(FindObjectsInactive.Include);
        if (instance != null)
            return instance;

        var go = new GameObject(nameof(GuildSleepSequencePlayer));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GuildSleepSequencePlayer>();
        return instance;
    }

    public bool TryBeginSleep()
    {
        if (running)
            return false;

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.CanSleepAtGuild(out _))
            return false;

        StartCoroutine(CoSleep());
        return true;
    }

    IEnumerator CoSleep()
    {
        running = true;
        SceneLoadOverlay overlay = SceneLoadOverlay.Instance;
        if (overlay == null)
            overlay = SceneLoadOverlay.EnsureExists(null);

        if (overlay != null)
            overlay.Show(GameStrings.Get("flow.sleep.overlay"));

        float elapsed = 0f;
        while (elapsed < FadeInSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        GameSessionState session = GameSessionState.Instance;

        // 就寝前の契約状態（自動納金の判定・金額差分の演出用）。
        bool hasSlotBefore = session != null && session.HasActiveSlot && session.ActiveSave.HasActiveRun;
        float walletBefore = hasSlotBefore ? session.ActiveSave.walletGold : 0f;
        int settledBefore = hasSlotBefore ? session.GetContractProgress().DaysSettledThrough : 0;

        int dayAfter = session != null && session.TrySleepAtGuild(out int newDay)
            ? newDay
            : 0;

        // 就寝時の自動納金に失敗すると TrySleepAtGuild 内でスロット Wipe ＋タイトル遷移が走る。
        // その場合はシーンごと作り直されるため、ここで演出を続けると破棄済み overlay へ触れて例外になる。
        // ゲームオーバー化（アクティブスロット消失）を検知したら即座に打ち切る。
        if (hasSlotBefore && (session == null || !session.HasActiveSlot))
        {
            running = false;
            yield break;
        }

        if (dayAfter > 0)
            HealPlayerToFull();

        // 就寝後の契約状態。settledThrough が増えていれば自動納金が発生している。
        bool hasSlotAfter = session != null && session.HasActiveSlot && session.ActiveSave.HasActiveRun;
        float walletAfter = hasSlotAfter ? session.ActiveSave.walletGold : walletBefore;
        int settledAfter = hasSlotAfter ? session.GetContractProgress().DaysSettledThrough : settledBefore;
        bool settledNow = dayAfter > 0 && settledAfter > settledBefore;

        if (overlay != null)
        {
            overlay.SetStatus(dayAfter > 0
                ? string.Format(GameStrings.Get("flow.sleep.day_status"), dayAfter)
                : GameStrings.Get("flow.sleep.morning"));
        }

        // 自動納金が発生したときだけ、お金が減る演出を見せる（日数は上の Status 表示）。
        if (settledNow && overlay != null)
        {
            yield return CoPlaySettlementReveal(overlay, walletBefore, walletAfter);
        }
        else
        {
            elapsed = 0f;
            while (elapsed < HoldSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        elapsed = 0f;
        while (elapsed < FadeOutSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        overlay?.Hide();
        overlay?.SetStats(string.Empty);
        running = false;
    }

    static IEnumerator CoPlaySettlementReveal(SceneLoadOverlay overlay, float walletBefore, float walletAfter)
    {
        const float RevealDurationSeconds = 1.4f;
        const float LingerSeconds = 0.5f;

        float paid = Mathf.Max(0f, walletBefore - walletAfter);

        float elapsed = 0f;
        while (elapsed < RevealDurationSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / RevealDurationSeconds);
            float eased = 1f - Mathf.Pow(1f - t, 3f);
            float shown = Mathf.Lerp(walletBefore, walletAfter, eased);
            overlay.SetStats(string.Format(
                GameStrings.Get("flow.sleep.settled"),
                paid.ToString("F0"),
                shown.ToString("F0")));
            yield return null;
        }

        overlay.SetStats(string.Format(
            GameStrings.Get("flow.sleep.settled"),
            paid.ToString("F0"),
            walletAfter.ToString("F0")));

        elapsed = 0f;
        while (elapsed < LingerSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    static void HealPlayerToFull()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        Health health = player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
        if (health == null)
            return;

        health.SyncMaxHealthFromCombatStatsPublic();
        health.ResetHealthToMax();
    }
}
