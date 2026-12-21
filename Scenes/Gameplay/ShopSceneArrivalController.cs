using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 拠点（ShopScene）到着時のカメラ結線など。購買 UI は <see cref="GuildShopInteractable"/> の区域で自動表示。
/// ダンジョン再入場は <see cref="WorldGatewayInteractable"/> のゲート通過演出。
/// </summary>
[DefaultExecutionOrder(200)]
public class ShopSceneArrivalController : MonoBehaviour
{
    static bool _pendingOpenFromTravel;

    /// <summary>
    /// ゲートをくぐって拠点に着いた。
    /// <b>受け渡し演出（<see cref="HubPortalHandover"/>）もこのフラグを見る</b>ので、
    /// 消費者が 2 人いる。片方が消しても他方が読めるよう、専用のフラグを別に立てる。
    /// </summary>
    public static bool PendingOpenFromTravel
    {
        get => _pendingOpenFromTravel;
        set
        {
            _pendingOpenFromTravel = value;
            if (value)
                PendingPortalHandover = true;
        }
    }

    /// <summary>受け渡し演出をやるか。<see cref="ConsumeHandoverRequest"/> で 1 回だけ取り出す。</summary>
    public static bool PendingPortalHandover { get; private set; }

    /// <summary>受け渡し演出の要求を取り出して消す。二重再生を防ぐため必ずここを通す。</summary>
    public static bool ConsumeHandoverRequest()
    {
        bool v = PendingPortalHandover;
        PendingPortalHandover = false;
        return v;
    }

    [SerializeField] bool openBuyPanelOnArrival;
    [SerializeField] bool openSellPanelOnArrival;

    void Start()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.name != GameSessionState.ShopSceneName)
            return;

        // YAML破損などでカメラが無効でも、到着時に追従カメラを起こしてプレイヤーへ結線する
        EnsureShopCameraBound(scene);

        MainCanvasUtility.EnsureActiveAndVisible();
        PlayerWalletGoldHud.RefreshIfActive();

        // 上りゲート経由の到着。購買は GuildShopBox の枠内で自動表示。
        if (_pendingOpenFromTravel)
        {
            // 受け渡し演出用のフラグ（PendingPortalHandover）はここでは消さない。
            _pendingOpenFromTravel = false;
            return;
        }

        if (!openBuyPanelOnArrival && !openSellPanelOnArrival)
            return;

        if (!ShouldOpenForHubPhase())
            return;

        StartCoroutine(CoOpenShopNextFrame());
    }

    static void EnsureShopCameraBound(Scene scene)
    {
        PlayerSpawnUtility.EnsureContentSceneGameCameraReady(scene);

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        PlayerSpawnUtility.BindPlayerToCameraInScene(scene, player.transform);
    }

    static bool ShouldOpenForHubPhase()
    {
        GameSessionState session = GameSessionState.Instance;
        return session != null
            && session.HasActiveSlot
            && session.ActiveSave.run.phase == RunPhase.AtGuildHub;
    }

    IEnumerator CoOpenShopNextFrame()
    {
        yield return null;
        yield return null;

        GuildShopPanelController shop = GuildShopPanelController.ResolveInstance();
        if (shop == null)
            yield break;

        if (openSellPanelOnArrival)
            shop.OpenSellPanel();
        else if (openBuyPanelOnArrival)
            shop.OpenBuyPanel();
    }
}
