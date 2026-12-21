using UnityEngine;

/// <summary>
/// 「所持枠が足りなくて拾えなかった」ときのフィードバックをまとめる。
/// トースト表示・拒否 SE・バックパックリングの赤フラッシュを 1 か所で扱い、
/// 連打しても鬱陶しくならないようクールダウンを持つ。
/// </summary>
public static class ItemPickupBlockedFeedback
{
    /// <summary>この秒数以内の再通知はまとめて 1 回にする（unscaled）。</summary>
    public const float CooldownSeconds = 0.9f;

    static float s_lastNotifyUnscaledTime = -99f;

    /// <summary>インベントリ満杯で拾えなかったことをプレイヤーに伝える。</summary>
    public static void NotifyInventoryFull()
    {
        float now = Time.unscaledTime;
        if (now - s_lastNotifyUnscaledTime < CooldownSeconds)
            return;

        s_lastNotifyUnscaledTime = now;

        ItemPickupSfx.PlayBlockedIfAvailable();
        BackpackCapacityRingUI.FlashWarningIfAvailable();

        GameplayGuideDirector.TryShowTransientMessage(
            GameStrings.Get("error.inventory_full"), 1.8f, force: true);
    }

    /// <summary>
    /// インタラクトリストのラベルに付ける「拾えない」サフィックス。
    /// </summary>
    public static string GetBlockedLabelSuffix() =>
        GameStrings.Get("item.pickup.blocked_suffix");
}
