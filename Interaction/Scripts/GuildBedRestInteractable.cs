using UnityEngine;

/// <summary>ギルド拠点の仮ベッド（E → 就寝サブメニュー）。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class GuildBedRestInteractable : MonoBehaviour, IWorldInteractableSubMenu
{
    BoxCollider volume;

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        if (volume != null)
            volume.isTrigger = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    public bool IsAvailable(Transform player)
    {
        if (!isActiveAndEnabled || player == null)
            return false;

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || !session.ActiveSave.HasActiveRun)
            return false;

        if (session.ActiveSave.run.phase != RunPhase.AtGuildHub)
            return false;

        return WorldInteractableVolume.IsInside(volume, player);
    }

    public string GetDisplayLabel() => GameStrings.Get("interact.bed.label");

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player) => false;

    public int SubActionCount => 2;

    public string GetSubActionLabel(int index) => index switch
    {
        0 => ResolveSleepLabel(),
        1 => GameStrings.Get("interact.back"),
        _ => string.Empty,
    };

    public bool IsSubActionBack(int index) => index == 1;

    public bool TryExecuteSubAction(Transform player, int index)
    {
        if (index == 1)
            return false;

        if (!IsAvailable(player))
            return false;

        GameSessionState session = GameSessionState.Instance;
        if (session == null)
            return false;

        if (!session.CanSleepAtGuild(out string reason))
        {
            if (!string.IsNullOrEmpty(reason))
                GameLoopObjectiveController.FlashBlockReason(reason);
            return false;
        }

        return GuildSleepSequencePlayer.Ensure().TryBeginSleep();
    }

    static string ResolveSleepLabel()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.NeedsSleepBeforeDepart)
            return GameStrings.Get("interact.bed.sleep_advance_day");

        return GameStrings.Get("interact.bed.sleep");
    }
}
