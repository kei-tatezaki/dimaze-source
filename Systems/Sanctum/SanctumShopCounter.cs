using UnityEngine;

/// <summary>
/// 聖域の売り台（2026-11-09。本人「下っ端＋売り台。下っ端は仮の見た目でいい、いなくてもいい」）。
/// 買う・売る・修繕を 1 か所にまとめる。E → 小さなメニューで選ぶ。区域から出たら店の画面を閉じる。
/// 今の画面（GuildShopPanelController）をそのまま開く。修繕の画面ができるまでは「強化」（今の永続強化）を出しておく。
/// 設計: design/拠点_塔の聖域_直して広げる_設計.md §9
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class SanctumShopCounter : MonoBehaviour, IWorldInteractableSubMenu
{
    [SerializeField] Sprite displayIcon;

    BoxCollider volume;
    bool playerInside;

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        volume.isTrigger = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        if (playerInside) GuildShopPanelController.ResolveInstance()?.CloseAllPanels();
        playerInside = false;
    }

    void Update()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        bool inside = p != null && Inside(p.transform);
        if (playerInside && !inside) GuildShopPanelController.ResolveInstance()?.CloseAllPanels();
        playerInside = inside;
    }

    bool Inside(Transform player) =>
        isActiveAndEnabled && player != null && volume != null && GameSessionState.CanTradeAtGuild()
        && WorldInteractableVolume.IsInside(volume, player);

    public bool IsAvailable(Transform player) => Inside(player);
    public string GetDisplayLabel() => GameStrings.Get("sanctum.shop.label");
    public Sprite GetDisplayIcon() => displayIcon;
    public float GetDistanceSqr(Transform player) => WorldInteractableVolume.GetDistanceSqr(volume, player);
    public bool TryExecute(Transform player) => false;

    // 「買う」は台に並んだ品に触って買う（SanctumShopDisplay。2026-11-17）。ここは売る・鍛えるだけ
    public int SubActionCount => 3;
    public string GetSubActionLabel(int index) => index switch
    {
        0 => GameStrings.Get("interact.shop.sell"),
        1 => GameStrings.Get("interact.shop.upgrade"),
        _ => GameStrings.Get("interact.back"),
    };
    public bool IsSubActionBack(int index) => index == 2;

    public bool TryExecuteSubAction(Transform player, int index)
    {
        if (index == 2 || !IsAvailable(player)) return false;
        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        if (shop == null)
        {
            Debug.LogWarning("[SanctumShopCounter] GuildShopPanelController がありません。", this);
            return false;
        }
        GuildShopKind kind = index == 0 ? GuildShopKind.Sell : GuildShopKind.Upgrade;
        HubAudio.PlayStationOperate(kind, transform.position);
        return kind == GuildShopKind.Sell ? shop.OpenSellPanel() : shop.OpenBuyPanel(kind);
    }
}
