using System.Collections;
using UnityEngine;

/// <summary>
/// E キー一覧（<see cref="IWorldInteractable"/>）からシーン遷移するゲート。
/// ダンジョン側の帰還ゲートは廃止済みで、現在の用途はショップ→ダンジョンの出撃ゲート。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class WorldGatewayInteractable : MonoBehaviour, IWorldInteractable
{
    [SerializeField] Sprite displayIcon;
    [SerializeField] string targetSceneName = "DungeonScene";
    [SerializeField] bool disableAfterUse = true;

    [Header("ゲームループ")]
    [Tooltip("ON のとき実行前に GameSessionState.BeginDungeonRun を呼ぶ（拠点→ダンジョン出撃）。")]
    [SerializeField] bool beginDungeonRunOnExecute = false;

    [Header("ゲート通過演出（ショップ→ダンジョン）")]
    [SerializeField] GameObject gatePassageSetupPrefab;
    [SerializeField] bool useGatePassageForDepart = true;

    BoxCollider volume;
    bool consumed;
    bool _departPassageBusy;

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
    }

    void OnEnable()
    {
        WorldInteractableRegistry.Register(this);
    }

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
    }

    public bool IsAvailable(Transform player)
    {
        if (consumed || !isActiveAndEnabled || _departPassageBusy)
            return false;

        if (!WorldInteractableVolume.IsInside(volume, player))
            return false;

        if (IsShopClearGateway() && !DungeonGen.DungeonFloorClearService.CanOpenShopGate(out _))
            return false;

        return true;
    }

    public string GetDisplayLabel() => GameStrings.Get("interact.gateway.depart_dungeon");

    public Sprite GetDisplayIcon() => displayIcon;

    /// <summary>ショップからダンジョンへ向かう出撃ゲートか。</summary>
    public bool IsDungeonDepartureGateway => beginDungeonRunOnExecute;

    /// <summary>クエストマーカーを浮かべる位置（子オブジェクト＝扉モデルがあればそちら）。</summary>
    public Transform ObjectiveMarkerAnchor
    {
        get
        {
            if (transform.childCount > 0)
                return transform.GetChild(0);
            return transform;
        }
    }

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public void ResetConsumable() => consumed = false;

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        if (SceneFlowCoordinator.ResolveActive() == null)
        {
            Debug.LogError("[WorldGatewayInteractable] SceneFlowCoordinator がありません。", this);
            return false;
        }

        if (beginDungeonRunOnExecute && useGatePassageForDepart)
        {
            StartCoroutine(CoExecuteDepartWithGatePassage(player));
            return true;
        }

        if (!TryApplyGameFlowBeforeTravel())
            return false;

        return RequestSceneTravel(useScreenFade: true);
    }

    bool RequestSceneTravel(bool useScreenFade)
    {
        SceneFlowCoordinator coord = SceneFlowCoordinator.ResolveActive();
        if (coord == null)
            return false;

        if (useScreenFade)
            coord.RequestGoToScene(targetSceneName);
        else
            coord.StartCoroutine(coord.CoGoToScene(targetSceneName, useScreenFade: false));

        if (disableAfterUse)
            consumed = true;
        return true;
    }

    IEnumerator CoExecuteDepartWithGatePassage(Transform player)
    {
        _departPassageBusy = true;
        try
        {
            ShopToDungeonLayerAscentTransition.MarkPendingFromShop();

            if (!TryApplyGameFlowBeforeTravel())
            {
                ShopToDungeonLayerAscentTransition.CancelPending();
                yield break;
            }

            yield return GatePassageDemo.CoPlayAtGateway(
                player,
                transform,
                gatePassageSetupPrefab,
                "dungeon.loading.generate");

            if (!RequestSceneTravel(useScreenFade: false))
            {
                ShopToDungeonLayerAscentTransition.CancelPending();
                yield break;
            }

            if (disableAfterUse)
                consumed = true;
        }
        finally
        {
            _departPassageBusy = false;
        }
    }

    bool TryApplyGameFlowBeforeTravel()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return true;

        string blockReason = null;

        if (beginDungeonRunOnExecute)
        {
            if (!session.CanDepartToDungeon(out blockReason))
            {
                GameLoopObjectiveController.FlashBlockReason(blockReason);
                return false;
            }

            if (!session.BeginDungeonRun(targetSceneName))
            {
                Debug.LogWarning(
                    "[WorldGatewayInteractable] BeginDungeonRun に失敗しました: " + targetSceneName,
                    this);
                return false;
            }
        }
        else if (IsShopClearGateway() && session.ActiveSave.run.phase == RunPhase.InDungeon)
        {
            if (!session.TryCompleteDungeonFloorToShop(out blockReason))
            {
                GameLoopObjectiveController.FlashBlockReason(blockReason);
                return false;
            }

            if (!session.TryEnterShopFromStair(targetSceneName, out blockReason, skipFloorClear: true))
            {
                if (!string.IsNullOrEmpty(blockReason))
                    GameLoopObjectiveController.FlashBlockReason(blockReason);
                return false;
            }
        }

        return true;
    }

    bool IsShopClearGateway() =>
        !beginDungeonRunOnExecute
        && string.Equals(targetSceneName?.Trim(), GameSessionState.ShopSceneName, System.StringComparison.Ordinal);
}
