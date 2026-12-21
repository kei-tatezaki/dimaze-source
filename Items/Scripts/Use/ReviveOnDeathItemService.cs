using System.Collections;
using UnityEngine;

/// <summary>
/// プレイヤー死亡時に、インベントリ内の復活アイテム（<see cref="ItemData.reviveOnDeath"/>）を
/// 1 つ自動で消費してその場で蘇生する。
/// 消費できるアイテムが無ければ false を返し、呼び出し側は通常のゲームオーバー処理へ進む。
/// </summary>
public static class ReviveOnDeathItemService
{
    const string DefaultBannerMessage = "復活！";
    const float BannerSeconds = 2.5f;

    /// <summary>復活アイテムを所持しているか（消費はしない）。UI のヒント表示などに使える。</summary>
    public static bool HasReviveItem()
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box != null && FindReviveUiSlot(box, out _) >= 0;
    }

    /// <summary>
    /// 復活アイテムを 1 つ消費して蘇生を試みる。成功したら true。
    /// </summary>
    public static bool TryReviveOnDeath(Health health)
    {
        if (health == null || !health.IsDead)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return false;

        int uiSlot = FindReviveUiSlot(box, out ItemData data);
        if (uiSlot < 0 || data == null)
            return false;

        if (!box.TryRemoveOneFromUiSlot(uiSlot))
        {
            Debug.LogWarning(
                $"[ReviveOnDeathItemService] {data.name} の消費に失敗しました。通常の死亡処理へ進みます。",
                health);
            return false;
        }

        ApplyRevive(health, data);
        return true;
    }

    /// <summary>UI スロット（ホットバー＋バックパック）を先頭から走査して最初の復活アイテムを返す。</summary>
    static int FindReviveUiSlot(ItemBox box, out ItemData data)
    {
        data = null;

        int count = box.UiSlotCount;
        for (int i = 0; i < count; i++)
        {
            string itemId = box.GetUiSlotItemId(i);
            if (string.IsNullOrEmpty(itemId))
                continue;

            ItemData candidate = box.GetItemData(itemId);
            if (candidate == null || !candidate.reviveOnDeath)
                continue;

            data = candidate;
            return i;
        }

        return -1;
    }

    static void ApplyRevive(Health health, ItemData data)
    {
        // 死亡モーションを最後まで見せてから起き上がりモーションへ繋ぐ。
        // 演出役がいない（プレイヤー以外など）場合は即時復活にフォールバック。
        PlayerDeathAnimationOnHealthZero presenter =
            health.GetComponentOrNull<PlayerDeathAnimationOnHealthZero>()
            ?? health.GetComponentInChildren<PlayerDeathAnimationOnHealthZero>(true);

        if (presenter != null
            && presenter.TryPlayReviveSequence(delegate (float getUpSeconds) { ApplyReviveEffects(health, data, getUpSeconds); }))
        {
            // 倒れている間に、バックパックからハートが飛び出して胸に吸い込まれる演出を重ねる。
            // 死亡ホールド内に収まるよう尺を合わせる。
            ReviveItemFlightPresentation.Play(
                health.transform,
                data,
                Mathf.Max(0.5f, presenter.DeathHoldBeforeReviveSeconds * 0.85f));
            return;
        }

        ApplyReviveEffects(health, data, 0f);
    }

    /// <summary>
    /// 実際の蘇生処理。起き上がりモーションの開始と同時に呼ばれる。
    /// 無敵時間は「起き上がり中＋設定した猶予時間」。無防備な起き上がりを殴られないようにする。
    /// </summary>
    static void ApplyReviveEffects(Health health, ItemData data, float getUpSeconds)
    {
        if (health == null)
            return;

        health.ReviveWithHealthRatio(data.reviveHealthRatio);

        Vector3 position = health.transform.position;

        if (data.reviveVfxPrefab != null)
        {
            GameObject vfx = Object.Instantiate(data.reviveVfxPrefab, position, Quaternion.identity);
            Object.Destroy(vfx, 5f);
        }

        if (data.reviveSfx != null)
            GameSfx.PlayAtPoint(data.reviveSfx, position, 1f, 1f, GameSfxBus.NoDuck);

        float invincibleSeconds = Mathf.Max(0f, getUpSeconds) + Mathf.Max(0f, data.reviveInvincibleSeconds);
        TemporaryInvincibility.Apply(health, invincibleSeconds);

        string message = string.IsNullOrEmpty(data.reviveBannerMessage)
            ? GameStrings.ResolveLabel(DefaultBannerMessage)
            : GameStrings.ResolveLabel(data.reviveBannerMessage);
        ShowBanner(health, data.ResolveDisplayName() + "  " + message);

        Debug.Log(
            "[ReviveOnDeathItemService] " + data.ResolveDisplayName() + " を消費して復活しました "
            + "(HP " + Mathf.RoundToInt(data.reviveHealthRatio * 100f) + "% / 無敵 "
            + invincibleSeconds.ToString("0.##") + "s = 起き上がり "
            + getUpSeconds.ToString("0.##") + "s + 猶予 "
            + data.reviveInvincibleSeconds.ToString("0.##") + "s)",
            health);
    }

    /// <summary>実際の蘇生処理。起き上がりモーションの開始と同時に呼ばれる。</summary>
    static void ApplyReviveEffects(Health health, ItemData data)
    {
        if (health == null)
            return;

        health.ReviveWithHealthRatio(data.reviveHealthRatio);

        Vector3 position = health.transform.position;

        if (data.reviveVfxPrefab != null)
        {
            GameObject vfx = Object.Instantiate(data.reviveVfxPrefab, position, Quaternion.identity);
            Object.Destroy(vfx, 5f);
        }

        if (data.reviveSfx != null)
            GameSfx.PlayAtPoint(data.reviveSfx, position, 1f, 1f, GameSfxBus.NoDuck);

        TemporaryInvincibility.Apply(health, data.reviveInvincibleSeconds);

        string message = string.IsNullOrEmpty(data.reviveBannerMessage)
            ? GameStrings.ResolveLabel(DefaultBannerMessage)
            : GameStrings.ResolveLabel(data.reviveBannerMessage);
        ShowBanner(health, data.ResolveDisplayName() + "  " + message);

        Debug.Log(
            "[ReviveOnDeathItemService] " + data.ResolveDisplayName() + " を消費して復活しました "
            + "(HP " + Mathf.RoundToInt(data.reviveHealthRatio * 100f) + "% / 無敵 "
            + data.reviveInvincibleSeconds.ToString("0.##") + "s)",
            health);
    }

    static void ShowBanner(Health health, string message)
    {
        ItemUseCastBannerUI.Show(message);

        if (health.isActiveAndEnabled)
            health.StartCoroutine(CoHideBannerAfterDelay());
        else
            ItemUseCastBannerUI.Hide();
    }

    static IEnumerator CoHideBannerAfterDelay()
    {
        yield return new WaitForSecondsRealtime(BannerSeconds);
        ItemUseCastBannerUI.Hide();
    }
}
