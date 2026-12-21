using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum HubMapPoiKind
{
    Shop,
    Bed,
    ToDungeon,
    CompanionBoard,
}

public readonly struct HubMapPoi
{
    public HubMapPoi(Vector3 worldPosition, HubMapPoiKind kind)
    {
        this.worldPosition = worldPosition;
        this.kind = kind;
    }

    public Vector3 worldPosition { get; }
    public HubMapPoiKind kind { get; }
}

/// <summary>ギルド／出撃施設のワールド POI をミニマップ用に収集する。</summary>
public static class HubAreaMapCollector
{
    /// <summary>拠点の設備の場所が変わった時に増やす（2026-11-17。塔の聖域へ移った時に地図を作り直す）。</summary>
    public static int Revision { get; private set; }
    public static void MarkDirty() => Revision++;

    public static void Collect(List<HubMapPoi> outPois)
    {
        outPois.Clear();

        Scene activeScene = SceneManager.GetActiveScene();
        string sceneName = activeScene.name;
        bool isShopHub = sceneName == GameSessionState.ShopSceneName;

        // 塔の聖域（売り台・寝床）が出ている時はそちらだけを描く。
        // 元の拠点の設備は遠く離れた所に残っているので、混ぜると地図が引き伸ばされて何も見えなくなる。
        CollectInteractables<SanctumShopCounter>(HubMapPoiKind.Shop, activeScene, outPois);
        CollectInteractables<SanctumBed>(HubMapPoiKind.Bed, activeScene, outPois);
        bool sanctum = outPois.Count > 0;

        if (!sanctum)
            CollectInteractables<GuildShopInteractable>(HubMapPoiKind.Shop, activeScene, outPois);
        if (!isShopHub && !sanctum)
            CollectInteractables<GuildBedRestInteractable>(HubMapPoiKind.Bed, activeScene, outPois);
        CollectInteractables<GuildCompanionBoardInteractable>(HubMapPoiKind.CompanionBoard, activeScene, outPois);

        WorldGatewayInteractable[] gateways = Object.FindObjectsByType<WorldGatewayInteractable>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        for (int i = 0; i < gateways.Length; i++)
        {
            WorldGatewayInteractable gateway = gateways[i];
            if (gateway == null
                || !gateway.isActiveAndEnabled
                || gateway.gameObject.scene != activeScene)
                continue;

            if (!gateway.IsDungeonDepartureGateway)
                continue;

            Vector3 position = gateway.ObjectiveMarkerAnchor != null
                ? gateway.ObjectiveMarkerAnchor.position
                : gateway.transform.position;
            outPois.Add(new HubMapPoi(position, HubMapPoiKind.ToDungeon));
        }
    }

    static void CollectInteractables<T>(HubMapPoiKind kind, Scene activeScene, List<HubMapPoi> outPois)
        where T : MonoBehaviour
    {
        T[] items = Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < items.Length; i++)
        {
            T item = items[i];
            if (item == null
                || !item.isActiveAndEnabled
                || item.gameObject.scene != activeScene)
                continue;

            outPois.Add(new HubMapPoi(item.transform.position, kind));
        }
    }
}

public static class HubAreaMinimapBuilder
{
    static readonly Color ShopColor = new(0.45f, 0.85f, 1f, 1f);
    static readonly Color BedColor = new(0.72f, 0.55f, 1f, 1f);
    static readonly Color DepartureGateColor = new(0.35f, 0.92f, 1f, 1f);
    static readonly Color GateColor = new(0.35f, 0.95f, 0.55f, 1f);
    static readonly Color BoardColor = new(0.95f, 0.65f, 0.35f, 1f);

    public static DungeonMinimapTextureBuilder.MapSnapshot Build(
        IReadOnlyList<HubMapPoi> pois,
        int textureSize,
        Vector3? focusPosition = null)
    {
        if (textureSize < 8)
            return null;

        var markers = new List<DungeonMinimapTextureBuilder.MapMarker>();
        if (pois != null)
        {
            for (int i = 0; i < pois.Count; i++)
            {
                HubMapPoi poi = pois[i];
                markers.Add(new DungeonMinimapTextureBuilder.MapMarker
                {
                    worldPosition = poi.worldPosition,
                    color = ResolveColor(poi.kind),
                    radiusMeters = ResolveRadius(poi.kind),
                });
            }
        }

        if (markers.Count == 0 && !focusPosition.HasValue)
            return null;

        if (focusPosition.HasValue)
        {
            markers.Add(new DungeonMinimapTextureBuilder.MapMarker
            {
                worldPosition = focusPosition.Value,
                color = new Color(0.95f, 0.95f, 0.95f, 0.35f),
                radiusMeters = 0.8f,
            });
        }

        return DungeonMinimapTextureBuilder.BuildFromMarkers(markers, textureSize);
    }

    public static Color ResolveColor(HubMapPoiKind kind) => kind switch
    {
        HubMapPoiKind.Shop => ShopColor,
        HubMapPoiKind.Bed => BedColor,
        HubMapPoiKind.CompanionBoard => BoardColor,
        HubMapPoiKind.ToDungeon => DepartureGateColor,
        _ => GateColor,
    };

    static float ResolveRadius(HubMapPoiKind kind) => kind switch
    {
        HubMapPoiKind.ToDungeon => 2.4f,
        _ => 1.8f,
    };
}
