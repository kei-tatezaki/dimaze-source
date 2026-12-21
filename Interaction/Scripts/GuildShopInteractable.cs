using UnityEngine;

/// <summary>
/// ショップ区域。**E（調べる）で開き、区域から出ると閉じる。**
/// </summary>
/// <remarks>
/// 設計: Docs/Hub_ShopScene_Design.md §5-1
///
/// 以前は「枠内に入った瞬間に自動で開く」だった。これをやめた理由:
///   拠点は §4-6 で「西回りの帯を歩いて全部やる道」と「中央を直進して飛ばす道」の
///   両方を選べるように作ってある。ところが台の脇を通るだけで UI が開くと、
///   **通り過ぎることができない**。歩くこと自体が邪魔になり、選べるはずの道が潰れる。
///   開くのは意思表示（E）に任せ、閉じるだけを自動にする。
///
/// 閉じるほうを自動のままにしているのは §5-1 の「閉じるボタンを探させない」を守るため。
/// 歩いて区域を出れば閉じる。
/// </remarks>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class GuildShopInteractable : MonoBehaviour, IWorldInteractable
{
    [SerializeField] GuildShopKind shopKind = GuildShopKind.Upgrade;
    [SerializeField] Sprite displayIcon;

    BoxCollider volume;
    WorldInteractableFloorFrame floorFrame;
    bool playerInside;

    public GuildShopKind ShopKind => shopKind;

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        // 区域の見せ方は床に敷いた真鍮の縁（以前の黄色い線の箱はやめた。2026-09-11）。
        // シーンに置いてあればその設定（真鍮マテリアル）を使う。無ければここで付ける
        floorFrame = GetComponent<WorldInteractableFloorFrame>();
        if (floorFrame == null)
            floorFrame = gameObject.AddComponent<WorldInteractableFloorFrame>();
    }

    void OnEnable()
    {
        WorldInteractableRegistry.Register(this);
    }

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        if (playerInside)
            TryCloseShopPanels();
        playerInside = false;
    }

    void Update()
    {
        // 開くのは TryExecute（E）。ここは**出たら閉じる**だけを見張る。
        Transform player = ResolvePlayer();
        bool inside = player != null && IsPlayerInside(player);

        if (playerInside && !inside)
            TryCloseShopPanels();

        playerInside = inside;

        if (floorFrame != null)
        {
            float distance = player != null && GameSessionState.CanTradeAtGuild()
                ? Mathf.Sqrt(WorldInteractableVolume.GetDistanceSqr(volume, player))
                : float.PositiveInfinity;
            floorFrame.SetPlayerState(inside, distance);
        }
    }

    // ------------------------------------------------------------ IWorldInteractable

    public bool IsAvailable(Transform player)
    {
        return isActiveAndEnabled && IsPlayerInside(player);
    }

    public string GetDisplayLabel()
    {
        switch (shopKind)
        {
            case GuildShopKind.Sell:
                return GameStrings.Get("interact.shop.sell");
            case GuildShopKind.Upgrade:
                return GameStrings.Get("interact.shop.upgrade");
            default:
                return GameStrings.Get("interact.shop.buy");
        }
    }

    public Sprite GetDisplayIcon() => displayIcon;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        if (shop == null)
        {
            Debug.LogWarning("[GuildShop] GuildShopPanelController がありません。Main Canvas に置いてください。", this);
            return false;
        }

        // 台に触った手応え。パネルが開く音（UI）とは別で、こちらは 3D の機械音。
        // 設計 Docs/Hub_Audio_Design.md §1「機械＝触ると鳴る」
        HubAudio.PlayStationOperate(shopKind, transform.position);

        // 売却台は売却パネル、それ以外は購買／強化パネル（設計 §4-7 / §5-2）
        if (shopKind == GuildShopKind.Sell)
            return shop.OpenSellPanel();

        return shop.OpenBuyPanel(shopKind);
    }

    // ------------------------------------------------------------ 内部

    static Transform ResolvePlayer()
    {
        GameObject tagged = GameObject.FindGameObjectWithTag("Player");
        return tagged != null ? tagged.transform : null;
    }

    bool IsPlayerInside(Transform player)
    {
        if (!isActiveAndEnabled || player == null || volume == null)
            return false;

        if (!GameSessionState.CanTradeAtGuild())
            return false;

        return WorldInteractableVolume.IsInside(volume, player);
    }

    void TryCloseShopPanels()
    {
        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        shop?.CloseAllPanels();
    }
}
