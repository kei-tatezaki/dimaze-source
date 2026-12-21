using System.Collections.Generic;
using DungeonGen;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// 常時表示のコンパクトミニマップ + M キーで開く拡大地図。
/// Main Canvas の DungeonRunHudPanel を Inspector で配線する。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonRunHud : MonoBehaviour
{
    const int MinimapTextureSize = 256;
    // ミニマップの地図テクスチャは、画面に映る 1m あたりのピクセル数に合わせて作る（2026-10-26）。
    // 256 固定だと標準でも約 1.5 倍、拡大 200% では約 3 倍に引き伸ばされ、線がガタついていた。
    // 上限 640 で作り直し 1 回あたり約 20ms（実測: 256=7ms / 512=14ms / 768=29ms / 1024=47ms）。
    const int MinimapTextureSizeMax = 640;
    float lastMinimapWorldLongSide;
    int builtMinimapTextureSize;
    const int OverlayTextureSize = 512;
    // 部屋が大きくなったので、24m だと1部屋も収まらず「どこにいるか」が読めなくなっていた。
    // 半径を広げる＝映る範囲が広がり、相対的に部屋は小さく描かれる。
    [Header("ミニマップ")]
    [Tooltip("ミニマップに映すワールド半径(m)。大きくすると広く映り、部屋は小さく描かれる。")]
    [SerializeField, Range(12f, 160f)] float minimapViewRadiusMeters = 56f;
    // 設定の「ミニマップの拡大」で割る。200% なら半径が半分＝部屋が 2 倍の大きさで描かれる（2026-10-26）。
    float MinimapViewRadiusMeters => minimapViewRadiusMeters / Mathf.Max(0.1f, GameSettings.MinimapZoom);
    // 地図全体のうち最低これだけは映す。0.16 だと狭い層で拡大 160% 以上が効かなかったので下げた（2026-10-26）。
    // 拡大の上限は設定（最大 200% ＝半径 28m）で決まる。
    const float MinimapMaxZoomFraction = 0.05f;
    static Color BossMarkerColor => UiTheme.HpLight;
    static Color EnemyMarkerColor => UiTheme.Enemy;

    [SerializeField] TextMeshProUGUI depthLabel;
    [SerializeField] RawImage minimapImage;
    [SerializeField] RectTransform minimapViewport;
    [SerializeField] RectTransform minimapPlayerDot;
    [SerializeField] TextMeshProUGUI minimapCompassNorthLabel;
    [SerializeField] GameObject mapOverlayRoot;
    [SerializeField] TextMeshProUGUI mapOverlayTitle;
    [SerializeField] Image mapOverlayImage;
    [SerializeField] RectTransform mapOverlayPlayerDot;
    [Header("階段部屋の進行ゲート")]
    [Tooltip("空なら Resources/MinimapGate → コード生成の順で解決する。")]
    [FormerlySerializedAs("gateReturnToGuildIcon")]
    [SerializeField] Sprite floorAscendGateIcon;
    [Header("鍵持ち")]
    [Tooltip("空なら Resources/MinimapKeyholder → コード生成の順で解決する。")]
    [SerializeField] Sprite keyholderMapIcon;
    [SerializeField] Vector2 minimapGateIconSize = new(18f, 18f);
    [SerializeField] Vector2 overlayGateIconSize = new(28f, 28f);
    [SerializeField] Vector2 minimapEnemyDotSize = new(10f, 10f);
    [SerializeField] Vector2 overlayEnemyDotSize = new(14f, 14f);
    [Header("プレイヤー向き")]
    [SerializeField] Vector2 minimapPlayerArrowSize = new(28f, 32f);
    [SerializeField] Vector2 overlayPlayerArrowSize = new(44f, 52f);
    // 自分の矢印は真鍮・明。地図の中で唯一いちばん明るい物にする。
    static Color playerArrowColor => UiTheme.BrassLight;
    [SerializeField] string compassNorthLabel = "N";
    [SerializeField] float compassNorthLabelFontSize = 13f;
    [Header("未探索部屋")]
    [SerializeField] string unexploredRoomLabel = "?";
    [SerializeField] float minimapUnexploredLabelFontSize = 14f;
    [SerializeField] float overlayUnexploredLabelFontSize = 22f;
    static Color unexploredRoomLabelColor => new(0.60f, 0.55f, 0.48f, 0.95f);

    string lastDepthText = string.Empty;
    bool mapExpanded;
    // 表示／非表示の切り替え中は子の並び替えや付け替えが Unity に禁止されるので、地図の再構築は次の Update に回す。
    bool pendingEnableRebuild;
    DungeonRunController runController;
    Transform playerTransform;
    DungeonMinimapTextureBuilder.MapSnapshot minimapLayout;
    DungeonMinimapTextureBuilder.MapSnapshot overlayLayout;
    Sprite overlaySprite;
    int cachedLayoutDepth = int.MinValue;
    int cachedLayoutRevision = int.MinValue;
    int cachedExplorationToken = int.MinValue;
    IReadOnlyList<DungeonModule> cachedModules;
    readonly DungeonMapExplorationState explorationState = DungeonRunExplorationService.State;
    static Sprite sharedDotSprite;
    static Sprite sharedArrowSprite;
    readonly List<DungeonMinimapTextureBuilder.MapMarker> mapMarkers = new();
    readonly List<DungeonMapGateMarker> gateMarkers = new();
    readonly List<Image> minimapGateImages = new();
    readonly List<Image> overlayGateImages = new();
    readonly List<Vector3> enemyWorldPositions = new();
    readonly List<Image> minimapEnemyImages = new();
    readonly List<Image> overlayEnemyImages = new();
    readonly List<Vector3> unexploredRoomCenters = new();
    readonly List<TextMeshProUGUI> minimapUnexploredLabels = new();
    readonly List<TextMeshProUGUI> overlayUnexploredLabels = new();
    RectTransform minimapContentRect;
    RectTransform minimapMapLayer;
    CombatCrosshairUI combatCrosshair;
    bool mapOverlayCursorApplied;
    Canvas mapOverlayCanvas;
    bool mapOverlayCanvasSortingApplied;
    Rect minimapUvRect = new Rect(0f, 0f, 1f, 1f);
    Vector2 minimapLayerDisplaySize;
    bool hubMapActive;
    string cachedHubSceneName = string.Empty;
    int cachedHubRevision = -1;
    readonly List<HubMapPoi> hubPois = new();
    RectTransform minimapMarkerRoot;

    void Awake()
    {
        ResolveRefsIfMissing();
        EnsurePlayerMarkerSprites();
        ConfigurePlayerMarkerUi();
        HideLegacySoulPointHud();
        SetMapExpanded(false, force: true);
    }

    void HideLegacySoulPointHud()
    {
        Transform hud = transform.Find("SoulPointHud");
        if (hud != null)
            hud.gameObject.SetActive(false);
    }

    void OnEnable()
    {
        PlayerInputModeState.ModeChanged += OnInputModeChanged;
        DungeonRunController.LayoutChanged += OnDungeonLayoutChanged;
        GameSettings.LanguageChanged += OnLanguageChanged;
        pendingEnableRebuild = true;
    }

    void OnDisable()
    {
        PlayerInputModeState.ModeChanged -= OnInputModeChanged;
        DungeonRunController.LayoutChanged -= OnDungeonLayoutChanged;
        GameSettings.LanguageChanged -= OnLanguageChanged;
        // ここで SetMapExpanded を呼ぶと地図 UI の並び替えまで走り、パネル非表示中なのでエラーで止まる。
        // カーソルと照準だけ戻し、オーバーレイの片付けは次に表示した時の SetMapExpanded(false, force) に任せる。
        if (mapExpanded || mapOverlayCursorApplied)
            ApplyMapOverlayCursor(false);
        mapExpanded = false;
        ConfigureMapOverlayRaycast(false);
        if (mapOverlayRoot != null && !mapOverlayRoot.transform.IsChildOf(transform) && mapOverlayRoot.activeInHierarchy)
            mapOverlayRoot.SetActive(false);
        pendingEnableRebuild = false;
        ReleaseMapResources();
        hubMapActive = false;
        cachedHubSceneName = string.Empty;
    }

    void OnLanguageChanged(GameLanguage _)
    {
        lastDepthText = string.Empty;
        RefreshDepthLabel();
        RefreshMapOverlayTitle();
        RefreshMapOverlayHint();
    }

    void Update()
    {
        if (pendingEnableRebuild)
        {
            pendingEnableRebuild = false;
            SetMapExpanded(false, force: true);
            TryRebuildMap(force: true);
        }

        if (TryReadMapTogglePressed())
            SetMapExpanded(!mapExpanded);

        if (runController == null)
            runController = FindFirstObjectByType<DungeonRunController>(FindObjectsInactive.Exclude);

        if (TryGetActiveHubSceneName(out string hubScene))
            TryRebuildHubMap(hubScene, force: false);
        else if (runController != null && runController.IsDungeonReady)
        {
            bool depthChanged = cachedLayoutDepth != int.MinValue
                && runController.CurrentDepth != cachedLayoutDepth;
            TryRebuildMap(force: depthChanged);
        }

        RefreshDepthLabel();
        RefreshMapOverlayTitle();
    }

    void LateUpdate()
    {
        TryUpdateExploration();
        RebuildMinimapIfResolutionChanged();
        RefreshMinimapViewport();
        RefreshPlayerDot();
        RefreshOverlayPlayerDot();
        RefreshGateMarkerUi();
        RefreshEnemyMarkerUi();
        RefreshUnexploredRoomMarkerUi();
    }

    void TryUpdateExploration()
    {
        if (hubMapActive)
            return;

        if (runController == null || !runController.IsDungeonReady || cachedModules == null)
            return;

        Transform player = ResolvePlayerTransform();
        if (player == null)
            return;

        if (!explorationState.TryRevealAt(player.position, runController.CurrentDepth, cachedModules))
            return;

        RebuildMapTextures(cachedModules);
    }

    void OnDungeonLayoutChanged() => TryRebuildMap(force: true);

    void OnInputModeChanged(PlayerInputModeState.Mode mode)
    {
        if (mode != PlayerInputModeState.Mode.Gameplay
            && mode != PlayerInputModeState.Mode.GuildSettlement)
        {
            SetMapExpanded(false);
        }
    }

    void TryRebuildMap(bool force)
    {
        if (TryGetActiveHubSceneName(out string hubScene))
        {
            TryRebuildHubMap(hubScene, force);
            return;
        }

        hubMapActive = false;
        cachedHubSceneName = string.Empty;

        if (runController == null || !runController.IsDungeonReady)
        {
            if (cachedLayoutDepth != int.MinValue || minimapLayout != null)
            {
                ReleaseMapResources();
                cachedLayoutDepth = int.MinValue;
                cachedLayoutRevision = int.MinValue;
                cachedExplorationToken = int.MinValue;
                cachedModules = null;
            }
            return;
        }

        int depth = runController.CurrentDepth;
        int revision = runController.LayoutRevision;
        if (!force && depth == cachedLayoutDepth && revision == cachedLayoutRevision
            && explorationState.ChangeToken == cachedExplorationToken)
            return;

        if (!runController.TryGetActiveLayerModules(out IReadOnlyList<DungeonModule> modules))
            return;

        cachedModules = modules;
        explorationState.ResetForLayer(depth, revision, modules);

        Transform player = ResolvePlayerTransform();
        if (player != null)
            explorationState.TryRevealAt(player.position, depth, modules);

        RebuildMapTextures(modules);

        cachedLayoutDepth = depth;
        cachedLayoutRevision = revision;
        cachedExplorationToken = explorationState.ChangeToken;

        if (minimapPlayerDot != null)
        {
            EnsureMinimapPlayerArrowOnPanel();
            ConfigurePlayerMarkerRect(minimapPlayerDot, minimapPlayerArrowSize);
            minimapPlayerDot.SetAsLastSibling();
        }

        for (int i = 0; i < minimapGateImages.Count; i++)
        {
            if (minimapGateImages[i] != null)
                minimapGateImages[i].transform.SetAsLastSibling();
        }

        RefreshMinimapViewport();
        RefreshGateMarkerUi();
        RefreshOverlayPlayerDot();
    }

    void TryRebuildHubMap(string sceneName, bool force)
    {
        hubMapActive = true;
        if (!force && sceneName == cachedHubSceneName && minimapLayout != null
            && cachedHubRevision == HubAreaMapCollector.Revision)
            return;

        HubAreaMapCollector.Collect(hubPois);
        Transform player = ResolvePlayerTransform();
        Vector3? focus = player != null ? player.position : null;

        ReleaseMapResources();
        cachedModules = null;
        cachedLayoutDepth = int.MinValue;
        cachedLayoutRevision = int.MinValue;
        cachedExplorationToken = int.MinValue;
        cachedHubSceneName = sceneName;
        cachedHubRevision = HubAreaMapCollector.Revision;

        minimapLayout = HubAreaMinimapBuilder.Build(hubPois, MinimapTextureSize, focus);
        overlayLayout = HubAreaMinimapBuilder.Build(hubPois, OverlayTextureSize, focus);
        ApplyMapTexturesToUi();
        RefreshMinimapViewport();
    }

    bool overlayDirty;

    /// <summary>地図を開いた瞬間に、まだ作っていない大きい地図を作る。</summary>
    void BuildOverlayIfDirty()
    {
        if (!overlayDirty || hubMapActive || cachedModules == null)
            return;
        overlayDirty = false;
        int mapDepth = runController != null ? runController.CurrentDepth : 0;
        if (overlaySprite != null)
            Destroy(overlaySprite);
        overlaySprite = null;
        if (overlayLayout?.Texture != null)
            Destroy(overlayLayout.Texture);
        overlayLayout = DungeonMinimapTextureBuilder.Build(
            cachedModules,
            OverlayTextureSize,
            mapMarkers,
            mapDepth,
            explorationState.ExploredKeysForRendering,
            DungeonFloorGridService.Get(mapDepth));
        ApplyMapTexturesToUi();
    }

    void ApplyMapTexturesToUi()
    {
        if (minimapLayout?.Texture != null)
        {
            EnsureMinimapDisplay();
            if (minimapImage != null)
            {
                minimapImage.texture = minimapLayout.Texture;
                minimapImage.color = Color.white;
                minimapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
        }

        if (overlayLayout?.Texture != null)
        {
            overlaySprite = CreateSprite(overlayLayout.Texture, "OverlayMapSprite");
            if (mapOverlayImage != null)
            {
                mapOverlayImage.type = Image.Type.Simple;
                mapOverlayImage.preserveAspect = true;
                mapOverlayImage.sprite = overlaySprite;
                mapOverlayImage.color = Color.white;
            }
        }
    }

    static bool TryGetActiveHubSceneName(out string sceneName)
    {
        sceneName = SceneManager.GetActiveScene().name;
        return sceneName == GameSessionState.ShopSceneName;
    }

    void RebuildMapTextures(IReadOnlyList<DungeonModule> modules)
    {
        ReleaseMapResources();
        CollectMapMarkers(modules, runController != null ? runController.CurrentDepth : 0, mapMarkers, explorationState);

        int mapDepth = runController != null ? runController.CurrentDepth : 0;
        ICollection<string> exploredKeys = explorationState.ExploredKeysForRendering;

        // 床占有グリッド。あれば部屋の形をそのまま描ける（無ければ従来の AABB 描画に落ちる）。
        DungeonFloorGrid floorGrid = DungeonFloorGridService.Get(mapDepth);

        int minimapSize = ResolveMinimapTextureSize();
        minimapLayout = DungeonMinimapTextureBuilder.Build(
            modules,
            minimapSize,
            mapMarkers,
            mapDepth,
            exploredKeys,
            floorGrid);
        // 大きい地図（512）は開いている時だけ作る。閉じている間に部屋を見つけるたびに両方作ると、そのたびに 30ms 前後止まっていた（2026-10-17 軽量化）
        overlayDirty = !mapExpanded;
        if (!overlayDirty)
        {
            overlayLayout = DungeonMinimapTextureBuilder.Build(
                modules,
                OverlayTextureSize,
                mapMarkers,
                mapDepth,
                exploredKeys,
                floorGrid);
        }

        builtMinimapTextureSize = minimapSize;
        if (minimapLayout != null)
        {
            lastMinimapWorldLongSide = Mathf.Max(minimapLayout.SizeX, minimapLayout.SizeZ);
            // 上限まで上げても足りない（大きく拡大している）ときだけ、ガタつきより滑らかさを取る
            if (minimapLayout.Texture != null)
                minimapLayout.Texture.filterMode = ResolveMinimapNeededPixels() > minimapSize * 1.15f
                    ? FilterMode.Bilinear
                    : FilterMode.Point;
        }

        ApplyMapTexturesToUi();
        cachedExplorationToken = explorationState.ChangeToken;
    }

    /// <summary>今の枠の大きさと拡大率で、地図の長辺に要るピクセル数。</summary>
    float ResolveMinimapNeededPixels()
    {
        if (lastMinimapWorldLongSide <= 1f)
            return 0f;

        RectTransform viewport = ResolveMinimapViewportRect();
        float viewportHeight = viewport != null ? viewport.rect.height : 0f;
        if (viewportHeight < 8f)
            return 0f;

        float pixelsPerMeter = viewportHeight / Mathf.Max(1f, 2f * MinimapViewRadiusMeters);
        return pixelsPerMeter * lastMinimapWorldLongSide;
    }

    int ResolveMinimapTextureSize()
    {
        float need = ResolveMinimapNeededPixels();
        if (need <= 0f)
            return MinimapTextureSize;

        int size = Mathf.CeilToInt(need / 64f) * 64;
        return Mathf.Clamp(size, MinimapTextureSize, MinimapTextureSizeMax);
    }

    /// <summary>拡大率を変えた・最初の層を作った直後など、要る大きさが変わったら作り直す。</summary>
    void RebuildMinimapIfResolutionChanged()
    {
        if (hubMapActive || cachedModules == null || minimapLayout == null)
            return;

        if (ResolveMinimapTextureSize() == builtMinimapTextureSize)
        {
            // 大きさは上限のまま、拡大率だけ変わったときもフィルタは合わせる
            Texture2D tex = minimapLayout.Texture;
            if (tex != null)
            {
                FilterMode want = ResolveMinimapNeededPixels() > builtMinimapTextureSize * 1.15f
                    ? FilterMode.Bilinear
                    : FilterMode.Point;
                if (tex.filterMode != want)
                    tex.filterMode = want;
            }
            return;
        }

        RebuildMapTextures(cachedModules);
    }

    RectTransform lastForcedViewport;
    float nextForcedLayoutAt;

    void RefreshMinimapViewport()
    {
        if (minimapLayout == null)
            return;

        EnsureMinimapDisplay();
        if (minimapImage == null || minimapMapLayer == null)
            return;

        RectTransform viewport = ResolveMinimapViewportRect();
        if (viewport == null)
            return;

        // 枠の大きさを確定させるための強制レイアウトは重い（全 Canvas の再構築）。最初と、0.5 秒ごとだけにする（2026-10-17 軽量化）
        float nowLayout = Time.unscaledTime;
        if (viewport != lastForcedViewport || nowLayout >= nextForcedLayoutAt || nowLayout < nextForcedLayoutAt - 1f)
        {
            lastForcedViewport = viewport;
            nextForcedLayoutAt = nowLayout + 0.5f;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(viewport);
        }

        Transform player = ResolvePlayerTransform();
        if (player == null)
        {
            minimapUvRect = new Rect(0f, 0f, 1f, 1f);
            minimapLayerDisplaySize = viewport.rect.size;
            minimapMapLayer.sizeDelta = minimapLayerDisplaySize;
            minimapMapLayer.anchoredPosition = Vector2.zero;
            minimapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            return;
        }

        Rect viewportRect = viewport.rect;

        // 表示枠は正方形ではない（実測 371.8 x 320.9）。
        // その縦横比を渡さないと、正方形の UV を非正方形の枠へ貼ることになり、
        // 地図が横に約 1.16 倍伸びて部屋の形が合わなくなる。
        float viewportAspect = viewportRect.height > 1e-4f
            ? viewportRect.width / viewportRect.height
            : 1f;

        minimapUvRect = minimapLayout.ComputeViewportRect(
            player.position,
            MinimapViewRadiusMeters,
            viewportAspect,
            MinimapMaxZoomFraction);

        float layerWidth = viewportRect.width / Mathf.Max(minimapUvRect.width, 1e-6f);
        float layerHeight = viewportRect.height / Mathf.Max(minimapUvRect.height, 1e-6f);
        minimapLayerDisplaySize = new Vector2(layerWidth, layerHeight);
        minimapMapLayer.sizeDelta = minimapLayerDisplaySize;

        Vector2 playerNorm = minimapLayout.WorldToNormalizedUnclamped(player.position);
        minimapMapLayer.anchoredPosition = new Vector2(
            -(playerNorm.x - 0.5f) * layerWidth,
            -(playerNorm.y - 0.5f) * layerHeight);
        LayoutRebuilder.ForceRebuildLayoutImmediate(minimapMapLayer);
        minimapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
        RefreshPlayerDot();
    }

    Vector2 WorldToMinimapLayerLocalPosition(Vector3 worldPosition)
    {
        if (minimapLayout == null || minimapLayerDisplaySize.sqrMagnitude <= 1e-6f)
            return Vector2.zero;

        Vector2 normalized = minimapLayout.WorldToNormalizedUnclamped(worldPosition);
        return new Vector2(
            (normalized.x - 0.5f) * minimapLayerDisplaySize.x,
            (normalized.y - 0.5f) * minimapLayerDisplaySize.y);
    }

    Vector2 WorldToMinimapAnchoredPosition(Vector3 worldPosition) =>
        WorldToMinimapLayerLocalPosition(worldPosition);

    RectTransform ResolveMinimapMarkerRoot()
    {
        if (minimapMapLayer != null)
            return minimapMapLayer;

        EnsureMinimapDisplay();
        return minimapMapLayer != null ? minimapMapLayer : ResolveMinimapViewportRect();
    }

    void EnsureMinimapPlayerArrowOnPanel()
    {
        if (minimapPlayerDot == null)
            return;

        RectTransform panel = ResolveMinimapViewportRect();
        if (panel == null)
            return;

        if (minimapPlayerDot.parent != panel)
            minimapPlayerDot.SetParent(panel, false);
    }

    void EnsureMinimapMarkerParent(RectTransform marker)
    {
        if (marker == null || minimapMapLayer == null)
            return;

        if (marker.parent != minimapMapLayer)
            marker.SetParent(minimapMapLayer, false);
    }

    RectTransform ResolveMinimapViewportRect()
    {
        if (minimapViewport != null)
            return minimapViewport;

        Transform panel = transform.Find("MinimapPanel");
        return panel as RectTransform;
    }

    void RefreshPlayerDot()
    {
        if (minimapPlayerDot == null)
            return;

        Transform player = ResolvePlayerTransform();
        if (player == null)
        {
            minimapPlayerDot.gameObject.SetActive(false);
            return;
        }

        EnsureMinimapPlayerArrowOnPanel();
        ApplyPlayerMarkerPose(minimapPlayerDot, Vector2.zero, player.eulerAngles.y, minimapPlayerArrowSize);
        minimapPlayerDot.SetAsLastSibling();
    }

    void RefreshOverlayPlayerDot()
    {
        if (!mapExpanded || overlayLayout == null || mapOverlayImage == null)
            return;

        RectTransform arrow = EnsureOverlayPlayerDot();
        if (arrow == null)
            return;

        Transform player = ResolvePlayerTransform();
        if (player == null)
        {
            arrow.gameObject.SetActive(false);
            return;
        }

        Vector2 normalized = overlayLayout.WorldToNormalized(player.position);
        Rect rect = ResolveOverlayContentRect();
        Vector2 anchored = new Vector2(
            (normalized.x - 0.5f) * rect.width + rect.center.x,
            (normalized.y - 0.5f) * rect.height + rect.center.y);

        ApplyPlayerMarkerPose(arrow, anchored, player.eulerAngles.y, overlayPlayerArrowSize);
        arrow.SetAsLastSibling();
    }

    void ApplyPlayerMarkerPose(
        RectTransform arrow,
        Vector2 anchoredPosition,
        float worldYawDegrees,
        Vector2 arrowSize)
    {
        if (arrow == null)
            return;

        float zRotation = -worldYawDegrees;
        var rotation = Quaternion.Euler(0f, 0f, zRotation);

        arrow.gameObject.SetActive(true);
        ConfigurePlayerMarkerRect(arrow, arrowSize);
        arrow.anchoredPosition = anchoredPosition;
        arrow.localRotation = rotation;

        Image arrowImage = arrow.GetComponent<Image>();
        if (arrowImage != null)
        {
            EnsurePlayerMarkerSprites();
            arrowImage.enabled = true;
            arrowImage.sprite = sharedArrowSprite;
            arrowImage.color = playerArrowColor;
            arrowImage.preserveAspect = true;
        }
    }

    static void ConfigurePlayerMarkerRect(RectTransform rect, Vector2 size)
    {
        if (rect == null)
            return;

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
    }

    void RefreshUnexploredRoomMarkerUi()
    {
        if (hubMapActive)
        {
            SetUnexploredLabelsActive(minimapUnexploredLabels, 0);
            SetUnexploredLabelsActive(overlayUnexploredLabels, 0);
            return;
        }

        if (cachedModules == null || minimapLayout == null)
        {
            SetUnexploredLabelsActive(minimapUnexploredLabels, 0);
            SetUnexploredLabelsActive(overlayUnexploredLabels, 0);
            return;
        }

        CollectUnexploredRoomCenters(
            cachedModules,
            runController != null ? runController.CurrentDepth : 0,
            explorationState,
            unexploredRoomCenters);
        if (unexploredRoomCenters.Count == 0)
        {
            SetUnexploredLabelsActive(minimapUnexploredLabels, 0);
            SetUnexploredLabelsActive(overlayUnexploredLabels, 0);
            return;
        }

        EnsureMinimapDisplay();
        RectTransform markerRoot = ResolveMinimapMarkerRoot();
        if (markerRoot != null)
            SyncUnexploredLabels(
                minimapUnexploredLabels,
                markerRoot,
                unexploredRoomCenters.Count,
                minimapUnexploredLabelFontSize,
                minimapCompassNorthLabel);

        if (mapOverlayImage != null)
        {
            SyncUnexploredLabels(
                overlayUnexploredLabels,
                mapOverlayImage.rectTransform,
                unexploredRoomCenters.Count,
                overlayUnexploredLabelFontSize,
                mapOverlayTitle != null ? mapOverlayTitle : minimapCompassNorthLabel);
        }

        for (int i = 0; i < unexploredRoomCenters.Count; i++)
        {
            Vector3 worldPosition = unexploredRoomCenters[i];

            if (i < minimapUnexploredLabels.Count && markerRoot != null)
            {
                TextMeshProUGUI label = minimapUnexploredLabels[i];
                label.rectTransform.anchoredPosition = WorldToMinimapAnchoredPosition(worldPosition);
            }

            if (mapExpanded && i < overlayUnexploredLabels.Count && overlayLayout != null && mapOverlayImage != null)
            {
                TextMeshProUGUI label = overlayUnexploredLabels[i];
                Vector2 normalized = overlayLayout.WorldToNormalized(worldPosition);
                Rect overlayRect = ResolveOverlayContentRect();
                label.rectTransform.anchoredPosition = NormalizedToAnchoredPosition(normalized, overlayRect);
            }
        }

        SetUnexploredLabelsActive(overlayUnexploredLabels, mapExpanded ? unexploredRoomCenters.Count : 0);
    }

    static void CollectUnexploredRoomCenters(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration,
        List<Vector3> outCenters)
    {
        outCenters.Clear();
        if (modules == null || exploration == null)
            return;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible() || !module.IsMinimapRoomKind())
                continue;
            if (exploration.IsExplored(module, depth, modules))
                continue;

            outCenters.Add(module.GetMinimapCenter());
        }
    }

    void SyncUnexploredLabels(
        List<TextMeshProUGUI> labels,
        RectTransform parent,
        int requiredCount,
        float fontSize,
        TextMeshProUGUI template)
    {
        while (labels.Count < requiredCount)
        {
            TextMeshProUGUI label = CreateUnexploredRoomLabel(parent, template, fontSize);
            if (label == null)
                break;

            labels.Add(label);
        }

        for (int i = 0; i < labels.Count; i++)
        {
            TextMeshProUGUI label = labels[i];
            if (label == null)
                continue;

            bool active = i < requiredCount;
            if (label.gameObject.activeSelf != active)
                label.gameObject.SetActive(active);

            if (!active)
                continue;

            label.text = unexploredRoomLabel;
            label.fontSize = fontSize;
            UiTheme.StyleNumeric(label, unexploredRoomLabelColor);
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
        }
    }

    TextMeshProUGUI CreateUnexploredRoomLabel(RectTransform parent, TextMeshProUGUI template, float fontSize)
    {
        if (template == null || parent == null)
            return null;

        TextMeshProUGUI label = Instantiate(template, parent);
        label.gameObject.name = "UnexploredRoomLabel";
        label.gameObject.SetActive(true);
        label.raycastTarget = false;

        RectTransform rect = label.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(fontSize + 8f, fontSize + 8f);
        rect.anchoredPosition = Vector2.zero;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;
        return label;
    }

    static void SetUnexploredLabelsActive(List<TextMeshProUGUI> labels, int activeCount)
    {
        for (int i = 0; i < labels.Count; i++)
        {
            TextMeshProUGUI label = labels[i];
            if (label == null)
                continue;

            bool active = i < activeCount;
            if (label.gameObject.activeSelf != active)
                label.gameObject.SetActive(active);
        }
    }

    static void CollectMapMarkers(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        List<DungeonMinimapTextureBuilder.MapMarker> outMarkers,
        DungeonMapExplorationState exploration)
    {
        outMarkers.Clear();
        if (modules == null)
            return;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;
            if (exploration != null && !exploration.IsExplored(module, depth, modules))
                continue;

            Bounds bounds = module.WorldBounds();
            var floorBounds = new List<Bounds>(4);
            if (module.CollectFloorFootprints(floorBounds) > 0)
            {
                bounds = floorBounds[0];
                for (int f = 1; f < floorBounds.Count; f++)
                    bounds.Encapsulate(floorBounds[f]);
            }

            if (module.GetComponentInChildren<DungeonForcedCombatRoom>(true) == null)
                continue;

            Vector3 center = bounds.center;
            center.y = bounds.min.y;
            outMarkers.Add(new DungeonMinimapTextureBuilder.MapMarker
            {
                worldPosition = center,
                color = BossMarkerColor,
                radiusMeters = 1.5f,
            });
        }
    }

    void RefreshGateMarkerUi()
    {
        if (hubMapActive)
        {
            RefreshHubPoiMarkerUi();
            return;
        }

        if (cachedModules == null || minimapLayout == null)
        {
            SetGateImagesActive(minimapGateImages, 0);
            SetGateImagesActive(overlayGateImages, 0);
            return;
        }

        DungeonMapGateCollector.Collect(
            cachedModules,
            runController != null ? runController.CurrentDepth : 0,
            explorationState,
            gateMarkers);
        if (gateMarkers.Count == 0)
        {
            SetGateImagesActive(minimapGateImages, 0);
            SetGateImagesActive(overlayGateImages, 0);
            return;
        }

        EnsureMinimapDisplay();
        RectTransform markerRoot = ResolveMinimapMarkerRoot();
        if (markerRoot != null)
            SyncGateImages(minimapGateImages, markerRoot, gateMarkers.Count, minimapGateIconSize);

        if (mapOverlayImage != null)
            SyncGateImages(overlayGateImages, mapOverlayImage.rectTransform, gateMarkers.Count, overlayGateIconSize);

        for (int i = 0; i < gateMarkers.Count; i++)
        {
            DungeonMapGateMarker marker = gateMarkers[i];
            Sprite icon = ResolveMapMarkerIcon(marker.kind);
            if (icon == null)
                continue;

            Color markerColor = ResolveMapMarkerColor(marker.kind);

            if (i < minimapGateImages.Count && markerRoot != null)
            {
                Image image = minimapGateImages[i];
                image.sprite = icon;
                image.color = markerColor;
                image.rectTransform.anchoredPosition = WorldToMinimapAnchoredPosition(marker.worldPosition);
            }

            if (mapExpanded && i < overlayGateImages.Count && overlayLayout != null && mapOverlayImage != null)
            {
                Image image = overlayGateImages[i];
                image.sprite = icon;
                image.color = markerColor;
                Vector2 normalized = overlayLayout.WorldToNormalized(marker.worldPosition);
                Rect overlayRect = ResolveOverlayContentRect();
                image.rectTransform.anchoredPosition = NormalizedToAnchoredPosition(normalized, overlayRect);
            }
        }

        SetGateImagesActive(overlayGateImages, mapExpanded ? gateMarkers.Count : 0);
    }

    void RefreshEnemyMarkerUi()
    {
        if (hubMapActive)
        {
            SetGateImagesActive(minimapEnemyImages, 0);
            SetGateImagesActive(overlayEnemyImages, 0);
            return;
        }

        if (cachedModules == null || minimapLayout == null)
        {
            SetGateImagesActive(minimapEnemyImages, 0);
            SetGateImagesActive(overlayEnemyImages, 0);
            return;
        }

        DungeonMapEnemyCollector.Collect(
            cachedModules,
            runController != null ? runController.CurrentDepth : 0,
            explorationState,
            enemyWorldPositions);
        if (enemyWorldPositions.Count == 0)
        {
            SetGateImagesActive(minimapEnemyImages, 0);
            SetGateImagesActive(overlayEnemyImages, 0);
            return;
        }

        EnsureMinimapDisplay();
        EnsurePlayerMarkerSprites();
        RectTransform markerRoot = ResolveMinimapMarkerRoot();
        if (markerRoot != null)
            SyncGateImages(minimapEnemyImages, markerRoot, enemyWorldPositions.Count, minimapEnemyDotSize);

        if (mapOverlayImage != null)
            SyncGateImages(overlayEnemyImages, mapOverlayImage.rectTransform, enemyWorldPositions.Count, overlayEnemyDotSize);

        for (int i = 0; i < enemyWorldPositions.Count; i++)
        {
            Vector3 worldPosition = enemyWorldPositions[i];

            if (i < minimapEnemyImages.Count && markerRoot != null)
            {
                Image image = minimapEnemyImages[i];
                image.sprite = sharedDotSprite;
                image.color = EnemyMarkerColor;
                image.rectTransform.anchoredPosition = WorldToMinimapAnchoredPosition(worldPosition);
            }

            if (mapExpanded && i < overlayEnemyImages.Count && overlayLayout != null && mapOverlayImage != null)
            {
                Image image = overlayEnemyImages[i];
                image.sprite = sharedDotSprite;
                image.color = EnemyMarkerColor;
                Vector2 normalized = overlayLayout.WorldToNormalized(worldPosition);
                Rect overlayRect = ResolveOverlayContentRect();
                image.rectTransform.anchoredPosition = NormalizedToAnchoredPosition(normalized, overlayRect);
            }
        }

        SetGateImagesActive(overlayEnemyImages, mapExpanded ? enemyWorldPositions.Count : 0);

        if (minimapPlayerDot != null)
            minimapPlayerDot.SetAsLastSibling();
    }

    void RefreshHubPoiMarkerUi()
    {
        if (minimapLayout == null || hubPois.Count == 0)
        {
            SetGateImagesActive(minimapGateImages, 0);
            SetGateImagesActive(overlayGateImages, 0);
            return;
        }

        EnsureMinimapDisplay();
        EnsurePlayerMarkerSprites();
        RectTransform markerRoot = ResolveMinimapMarkerRoot();
        if (markerRoot != null)
            SyncGateImages(minimapGateImages, markerRoot, hubPois.Count, minimapGateIconSize);

        if (mapOverlayImage != null)
            SyncGateImages(overlayGateImages, mapOverlayImage.rectTransform, hubPois.Count, overlayGateIconSize);

        for (int i = 0; i < hubPois.Count; i++)
        {
            HubMapPoi poi = hubPois[i];
            Color color = HubAreaMinimapBuilder.ResolveColor(poi.kind);

            if (i < minimapGateImages.Count && markerRoot != null)
            {
                Image image = minimapGateImages[i];
                image.sprite = sharedDotSprite;
                image.color = color;
                image.rectTransform.anchoredPosition = WorldToMinimapAnchoredPosition(poi.worldPosition);
            }

            if (mapExpanded && i < overlayGateImages.Count && overlayLayout != null && mapOverlayImage != null)
            {
                Image image = overlayGateImages[i];
                image.sprite = sharedDotSprite;
                image.color = color;
                Vector2 normalized = overlayLayout.WorldToNormalized(poi.worldPosition);
                Rect overlayRect = ResolveOverlayContentRect();
                image.rectTransform.anchoredPosition = NormalizedToAnchoredPosition(normalized, overlayRect);
            }
        }

        SetGateImagesActive(overlayGateImages, mapExpanded ? hubPois.Count : 0);
    }

    Sprite ResolveMapMarkerIcon(DungeonMapGateKind kind) => kind switch
    {
        DungeonMapGateKind.FloorAscend => DungeonMapGateIcons.ResolveFloorAscendGateIcon(floorAscendGateIcon),
        // 鍵持ちは鍵の形。ゲートと同じ形を色違いで出すと、どちらもゲートに読まれる。
        DungeonMapGateKind.Keyholder => DungeonMapKeyIcon.Resolve(keyholderMapIcon),
        DungeonMapGateKind.VaultStatue or DungeonMapGateKind.VaultStatueLit => DungeonMapVaultIcons.Statue,
        DungeonMapGateKind.SealedVault => DungeonMapVaultIcons.Vault,
        _ => null,
    };

    /// <summary>マーカーの色。鍵持ちだけ金色にして、ゲート類と見分けられるようにする。</summary>
    static Color ResolveMapMarkerColor(DungeonMapGateKind kind) => kind switch
    {
        DungeonMapGateKind.Keyholder => UiTheme.KeyGold,
        // 点いた石像は役目を終えたので暗く
        DungeonMapGateKind.VaultStatueLit => new Color(0.5f, 0.5f, 0.5f, 0.75f),
        _ => Color.white,
    };

    /// <summary>
    /// 拡大地図の「実際に絵が描かれている矩形」を返す。
    ///
    /// mapOverlayImage は 520x520 の正方形だが preserveAspect = true なので、
    /// 地図テクスチャが正方形でないときは中央にレターボックス表示される。
    /// マーカーやプレイヤー矢印を RectTransform の矩形（520x520）基準で置くと、
    /// 余白のぶんだけ地図の外側へずれる。描画されている範囲そのものを基準にする。
    /// </summary>
    Rect ResolveOverlayContentRect()
    {
        Rect rect = mapOverlayImage.rectTransform.rect;
        Sprite sprite = mapOverlayImage.sprite;
        if (!mapOverlayImage.preserveAspect || sprite == null)
            return rect;

        float spriteAspect = sprite.rect.height > 1e-4f ? sprite.rect.width / sprite.rect.height : 1f;
        float rectAspect = rect.height > 1e-4f ? rect.width / rect.height : 1f;
        if (spriteAspect <= 1e-4f || rectAspect <= 1e-4f)
            return rect;

        if (spriteAspect > rectAspect)
        {
            // 横に合わせて上下に余白ができる。
            float height = rect.width / spriteAspect;
            return new Rect(rect.x, rect.center.y - height * 0.5f, rect.width, height);
        }

        // 縦に合わせて左右に余白ができる。
        float width = rect.height * spriteAspect;
        return new Rect(rect.center.x - width * 0.5f, rect.y, width, rect.height);
    }

    static Vector2 NormalizedToAnchoredPosition(Vector2 normalized, Rect rect) =>
        new Vector2(
            (normalized.x - 0.5f) * rect.width + rect.center.x,
            (normalized.y - 0.5f) * rect.height + rect.center.y);

    static void SyncGateImages(List<Image> images, RectTransform parent, int requiredCount, Vector2 iconSize)
    {
        while (images.Count < requiredCount)
        {
            var go = new GameObject("GateMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = iconSize;

            Image image = go.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = true;
            images.Add(image);
        }

        for (int i = 0; i < images.Count; i++)
        {
            Image image = images[i];
            if (image == null)
                continue;

            bool active = i < requiredCount;
            image.gameObject.SetActive(active);
            if (active)
            {
                if (image.rectTransform.parent != parent)
                    image.rectTransform.SetParent(parent, false);
                image.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                image.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                image.rectTransform.sizeDelta = iconSize;
            }
        }
    }

    static void SetGateImagesActive(List<Image> images, int activeCount)
    {
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i] != null)
                images[i].gameObject.SetActive(i < activeCount);
        }
    }

    void RefreshDepthLabel()
    {
        if (depthLabel == null)
            return;

        if (hubMapActive)
        {
            depthLabel.gameObject.SetActive(true);
            string text = GameStrings.Get("dungeon.map_guild_title");
            if (text != lastDepthText)
            {
                lastDepthText = text;
                depthLabel.text = text;
            }

            return;
        }

        if (runController != null && runController.IsDungeonReady)
        {
            depthLabel.gameObject.SetActive(true);
            string text = GameStrings.Format("dungeon.depth_label", runController.CurrentDepth + 1);
            if (text != lastDepthText)
            {
                lastDepthText = text;
                depthLabel.text = text;
            }
            return;
        }

        lastDepthText = string.Empty;
        depthLabel.gameObject.SetActive(false);
    }

    void RefreshMapOverlayTitle()
    {
        if (mapOverlayTitle == null || !mapExpanded)
            return;

        if (runController != null && runController.IsDungeonReady)
        {
            mapOverlayTitle.text = GameStrings.Format(
                "dungeon.map_title",
                runController.CurrentDepth + 1);
            return;
        }

        if (hubMapActive)
        {
            mapOverlayTitle.text = GameStrings.Get("dungeon.map_guild_title");
            return;
        }

        mapOverlayTitle.text = GameStrings.Get("dungeon.map_guild_title");
    }

    void RefreshMapOverlayHint()
    {
        GameObject hint = FindOverlayHintLabel();
        if (hint == null)
            return;

        TextMeshProUGUI label = hint.GetComponent<TextMeshProUGUI>();
        if (label == null)
            return;

        label.text = mapExpanded
            ? GameStrings.Format("dungeon.map_close_hint", ResolveMapToggleKeyText())
            : string.Empty;
    }

    /// <summary>「マップを開閉」に今割り当たっているキー／ボタンの表記。</summary>
    static string ResolveMapToggleKeyText()
    {
        bool pad = ActionGlyph.IsPad;
        // パッドのマップボタンは 2026-09-24 に武器持ち替えへ回した（セレクト）。
        // パッドに割り当てが無いときは、閉じるのに使えるキーボード側の表記を出す。
        string key = pad ? ActionGlyph.ResolveGlyphKey("Player/ToggleMap", true, null) : null;
        if (string.IsNullOrEmpty(key))
        {
            pad = false;
            key = ActionGlyph.ResolveGlyphKey("Player/ToggleMap", false, "M");
        }
        return InputGlyphVisuals.ResolveDisplayText(key, pad);
    }

    bool TryReadMapTogglePressed()
    {
        if (!PlayerInputModeState.IsGameplay && PlayerInputModeState.Current != PlayerInputModeState.Mode.GuildSettlement)
            return false;

        InputAction action = ProjectInputActions.ToggleMap;
        return action != null && action.WasPressedThisFrame();
    }

    void SetMapExpanded(bool expanded, bool force = false)
    {
        if (!force && mapExpanded == expanded)
            return;

        mapExpanded = expanded;
        if (expanded)
            BuildOverlayIfDirty();

        if (mapOverlayRoot != null)
        {
            mapOverlayRoot.SetActive(expanded);
            if (expanded)
            {
                mapOverlayRoot.transform.SetAsLastSibling();
                SetOverlayChildActive(mapOverlayTitle != null ? mapOverlayTitle.gameObject : null, true);
                SetOverlayChildActive(mapOverlayImage != null ? mapOverlayImage.gameObject : null, true);
                SetOverlayChildActive(FindOverlayHintLabel(), true);
            }
        }

        ConfigureMapOverlayRaycast(expanded);
        ApplyMapOverlayCursor(expanded);

        RefreshMapOverlayTitle();
        RefreshMapOverlayHint();
        RefreshOverlayPlayerDot();
        // OnDisable から呼ばれた時（親パネルの非表示処理中）は子の並び替えが禁止されるので、マーカー再構築は次に表示した時に任せる。
        if (isActiveAndEnabled)
            RefreshGateMarkerUi();
    }

    void ConfigureMapOverlayRaycast(bool expanded)
    {
        if (mapOverlayRoot != null)
        {
            Image overlayBg = mapOverlayRoot.GetComponent<Image>();
            if (overlayBg != null)
                overlayBg.raycastTarget = expanded;
        }

        if (mapOverlayImage != null)
            mapOverlayImage.raycastTarget = expanded;

        if (mapOverlayTitle != null)
            mapOverlayTitle.raycastTarget = expanded;

        GameObject hint = FindOverlayHintLabel();
        if (hint != null)
        {
            TextMeshProUGUI hintLabel = hint.GetComponent<TextMeshProUGUI>();
            if (hintLabel != null)
                hintLabel.raycastTarget = expanded;
        }
    }

    void ApplyMapOverlayCursor(bool expanded)
    {
        if (expanded)
        {
            if (combatCrosshair == null)
                combatCrosshair = FindFirstObjectByType<CombatCrosshairUI>(FindObjectsInactive.Include);
            combatCrosshair?.SetSuppressedByMapOverlay(true);

            CustomUiCursor cursor = CustomUiCursor.EnsureInstance();
            if (cursor != null)
            {
                cursor.SetActiveForKeyboardMouse(false, false);
                mapOverlayCursorApplied = true;
            }

            EnsureMapOverlayCanvasOnTop();
            return;
        }

        RestoreMapOverlayCanvasSorting();

        combatCrosshair?.SetSuppressedByMapOverlay(false);
        if (mapOverlayCursorApplied)
        {
            UiCursorPolicy.ApplyForCurrentMode();
            mapOverlayCursorApplied = false;
        }
    }

    void EnsureMapOverlayCanvasOnTop()
    {
        if (mapOverlayRoot == null)
            return;

        mapOverlayCanvas = mapOverlayRoot.GetComponent<Canvas>();
        if (mapOverlayCanvas == null)
            mapOverlayCanvas = mapOverlayRoot.AddComponent<Canvas>();

        mapOverlayCanvas.overrideSorting = true;
        mapOverlayCanvas.sortingOrder = 32760;
        mapOverlayCanvasSortingApplied = true;

        if (mapOverlayRoot.GetComponent<GraphicRaycaster>() == null)
            mapOverlayRoot.AddComponent<GraphicRaycaster>();
    }

    void RestoreMapOverlayCanvasSorting()
    {
        if (!mapOverlayCanvasSortingApplied || mapOverlayCanvas == null)
            return;

        mapOverlayCanvas.overrideSorting = false;
        mapOverlayCanvas.sortingOrder = 0;
        mapOverlayCanvasSortingApplied = false;
    }

    static void SetOverlayChildActive(GameObject go, bool active)
    {
        if (go != null)
            go.SetActive(active);
    }

    GameObject FindOverlayHintLabel()
    {
        if (mapOverlayRoot == null)
            return null;

        Transform hint = mapOverlayRoot.transform.Find("HintLabel");
        return hint != null ? hint.gameObject : null;
    }

    Transform ResolvePlayerTransform()
    {
        if (playerTransform != null)
            return playerTransform;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
            playerTransform = player.transform;

        return playerTransform;
    }

    static Sprite CreateSprite(Texture2D texture, string name)
    {
        var sprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            100f);
        sprite.name = name;
        return sprite;
    }

    static void EnsurePlayerMarkerSprites()
    {
        EnsurePlayerDotSprite();
        EnsurePlayerArrowSprite();
    }

    static void EnsurePlayerArrowSprite()
    {
        if (sharedArrowSprite != null)
            return;

        const int width = 32;
        const int height = 32;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "MinimapPlayerArrow",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        var clear = new Color32(0, 0, 0, 0);
        var pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = clear;

        Vector2 tip = new Vector2(width * 0.5f, height * 0.84f);
        Vector2 left = new Vector2(width * 0.22f, height * 0.18f);
        Vector2 right = new Vector2(width * 0.78f, height * 0.18f);
        var white = new Color32(255, 255, 255, 255);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (IsInsideTriangle(new Vector2(x + 0.5f, y + 0.5f), tip, left, right))
                    pixels[y * width + x] = white;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        sharedArrowSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, width, height),
            new Vector2(0.5f, 0.5f),
            100f);
    }

    static bool IsInsideTriangle(Vector2 point, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Sign(point, a, b);
        float d2 = Sign(point, b, c);
        float d3 = Sign(point, c, a);
        bool hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
        bool hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
        return !(hasNegative && hasPositive);
    }

    static float Sign(Vector2 p1, Vector2 p2, Vector2 p3) =>
        (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);

    static void EnsurePlayerDotSprite()
    {
        if (sharedDotSprite != null)
            return;

        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = "MinimapPlayerDot",
            filterMode = FilterMode.Bilinear,
        };
        Color32 white = Color.white;
        tex.SetPixels32(new[] { white, white, white, white });
        tex.Apply(false, false);
        sharedDotSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), 100f);
    }

    void ConfigurePlayerMarkerUi()
    {
        ConfigureCompassNorthLabel();
        ConfigurePlayerMarkerImage(minimapPlayerDot, minimapPlayerArrowSize);
        ConfigurePlayerMarkerImage(mapOverlayPlayerDot, overlayPlayerArrowSize);
    }

    void ConfigureCompassNorthLabel()
    {
        if (minimapCompassNorthLabel == null)
            return;

        minimapCompassNorthLabel.text = compassNorthLabel;
        minimapCompassNorthLabel.fontSize = compassNorthLabelFontSize;
        UiTheme.StyleNumeric(minimapCompassNorthLabel, UiTheme.Brass);
        minimapCompassNorthLabel.outlineWidth = 0.18f;
        minimapCompassNorthLabel.outlineColor = UiTheme.Ink;
        minimapCompassNorthLabel.raycastTarget = false;
    }

    void ConfigurePlayerMarkerImage(RectTransform markerRect, Vector2 size)
    {
        if (markerRect == null)
            return;

        ConfigurePlayerMarkerRect(markerRect, size);
        Image image = markerRect.GetComponent<Image>();
        if (image == null)
            return;

        EnsurePlayerMarkerSprites();
        image.enabled = true;
        image.sprite = sharedArrowSprite;
        image.color = playerArrowColor;
        image.raycastTarget = false;
        image.preserveAspect = true;
    }

    void EnsureMinimapDisplay()
    {
        Transform panelTransform = transform.Find("MinimapPanel");
        if (panelTransform == null)
            return;

        var panelRect = panelTransform as RectTransform;
        if (panelRect == null)
            return;

        if (minimapViewport == null)
            minimapViewport = panelRect;

        RectMask2D panelMask = panelRect.GetComponent<RectMask2D>();
        if (panelMask == null)
            panelMask = panelRect.gameObject.AddComponent<RectMask2D>();
        // 地図は真鍮の二重枠の内側だけに出す。枠そのものは兄弟に置いた縁取りが上から覆う。
        panelMask.padding = new Vector4(MinimapFrameInset, MinimapFrameInset, MinimapFrameInset, MinimapFrameInset);
        EnsureMinimapFrameOverlay(panelRect);

        RawImage legacyPanelRawImage = panelRect.GetComponent<RawImage>();
        if (legacyPanelRawImage != null)
            Destroy(legacyPanelRawImage);

        Transform staleMap = panelRect.Find("MinimapMap");
        if (staleMap != null && staleMap.parent == panelRect)
            Destroy(staleMap.gameObject);

        Transform staleOverlay = panelRect.Find("MinimapOverlay");
        if (staleOverlay != null && staleOverlay.parent == panelRect)
            Destroy(staleOverlay.gameObject);

        Image panelBackground = panelRect.GetComponent<Image>();
        if (panelBackground == null)
            panelBackground = panelRect.gameObject.AddComponent<Image>();

        // 真鍮の二重枠（UiTheme.PanelBrass）。絵が無いときだけ素の墨で塗る。
        Sprite panelSprite = UiTheme.PanelBrass;
        panelBackground.sprite = panelSprite;
        panelBackground.type = panelSprite != null ? Image.Type.Sliced : Image.Type.Simple;
        panelBackground.color = panelSprite != null ? Color.white : UiTheme.HudPanel;
        panelBackground.raycastTarget = true;
        panelBackground.maskable = true;

        Transform layerTransform = panelRect.Find("MinimapMapLayer");
        if (layerTransform == null)
        {
            var layerGo = new GameObject("MinimapMapLayer", typeof(RectTransform));
            layerTransform = layerGo.transform;
            layerTransform.SetParent(panelRect, false);
            layerTransform.SetAsFirstSibling();
            var layerRect = layerTransform as RectTransform;
            if (layerRect != null)
                layerRect.anchoredPosition = Vector2.zero;
        }

        minimapMapLayer = layerTransform as RectTransform;
        if (minimapMapLayer == null)
            return;

        minimapMapLayer.anchorMin = new Vector2(0.5f, 0.5f);
        minimapMapLayer.anchorMax = new Vector2(0.5f, 0.5f);
        minimapMapLayer.pivot = new Vector2(0.5f, 0.5f);

        Transform mapTransform = layerTransform.Find("MinimapMap");
        if (mapTransform == null)
        {
            var mapGo = new GameObject(
                "MinimapMap",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(RawImage));
            mapTransform = mapGo.transform;
            mapTransform.SetParent(layerTransform, false);
            mapTransform.SetAsFirstSibling();
        }

        minimapContentRect = mapTransform as RectTransform;
        if (minimapContentRect == null)
            return;

        StretchRectToParent(minimapContentRect);

        minimapImage = mapTransform.GetComponent<RawImage>();
        if (minimapImage == null)
            minimapImage = mapTransform.gameObject.AddComponent<RawImage>();

        minimapImage.raycastTarget = false;
        minimapImage.maskable = true;
        minimapImage.color = Color.white;
        minimapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
        if (minimapImage.texture != null)
            minimapImage.texture.filterMode = FilterMode.Point;

        minimapMarkerRoot = minimapMapLayer;

        if (minimapPlayerDot != null)
            EnsureMinimapPlayerArrowOnPanel();

        if (minimapCompassNorthLabel != null && minimapCompassNorthLabel.transform.parent != panelRect)
            minimapCompassNorthLabel.transform.SetParent(panelRect, false);

        Transform staleLayerOverlay = layerTransform.Find("MinimapOverlay");
        if (staleLayerOverlay != null)
            Destroy(staleLayerOverlay.gameObject);
    }

    /// <summary>地図を枠の内側へ収める余白（px）。<see cref="UiTheme.PanelBrassFrame"/> の縁幅に合わせる。</summary>
    const float MinimapFrameInset = 9f;

    /// <summary>
    /// 地図パネルの上に重ねる真鍮の縁。パネルの子に置くと RectMask2D に縁ごと切られるので、
    /// パネルの直後の兄弟として同じ矩形に置く。
    /// </summary>
    static void EnsureMinimapFrameOverlay(RectTransform panelRect)
    {
        Sprite frameSprite = UiTheme.PanelBrassFrame;
        Transform parent = panelRect.parent;
        if (frameSprite == null || parent == null)
            return;

        const string OverlayName = "MinimapFrameOverlay";
        Transform existing = parent.Find(OverlayName);
        RectTransform overlayRect;
        if (existing != null)
        {
            overlayRect = existing as RectTransform;
        }
        else
        {
            var go = new GameObject(OverlayName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = panelRect.gameObject.layer;
            overlayRect = go.GetComponent<RectTransform>();
            overlayRect.SetParent(parent, false);
        }

        if (overlayRect == null)
            return;

        overlayRect.anchorMin = panelRect.anchorMin;
        overlayRect.anchorMax = panelRect.anchorMax;
        overlayRect.pivot = panelRect.pivot;
        overlayRect.anchoredPosition = panelRect.anchoredPosition;
        overlayRect.sizeDelta = panelRect.sizeDelta;
        overlayRect.localScale = Vector3.one;
        // 親が有効化／無効化の途中だと SetSiblingIndex は例外になる。並びが既に正しければ触らない。
        int wantIndex = panelRect.GetSiblingIndex() + 1;
        if (parent.gameObject.activeInHierarchy && overlayRect.GetSiblingIndex() != wantIndex)
            overlayRect.SetSiblingIndex(wantIndex);

        Image image = overlayRect.GetComponent<Image>();
        image.sprite = frameSprite;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
        image.raycastTarget = false;
    }

    static void StretchRectToParent(RectTransform rect)
    {
        if (rect == null)
            return;

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
    }

    void ReleaseMapResources()
    {
        if (overlaySprite != null)
            Destroy(overlaySprite);
        if (minimapLayout?.Texture != null)
            Destroy(minimapLayout.Texture);
        if (overlayLayout?.Texture != null)
            Destroy(overlayLayout.Texture);

        overlaySprite = null;
        minimapLayout = null;
        overlayLayout = null;

        if (mapOverlayImage != null)
            mapOverlayImage.sprite = null;
        if (minimapImage != null)
            minimapImage.texture = null;
    }

    void ResolveRefsIfMissing()
    {
        if (depthLabel == null)
            depthLabel = transform.Find("DepthLabel")?.GetComponent<TextMeshProUGUI>();
        if (minimapViewport == null)
            minimapViewport = transform.Find("MinimapPanel") as RectTransform;
        if (minimapImage == null)
            minimapImage = transform.Find("MinimapPanel/MinimapMapLayer/MinimapMap")?.GetComponentOrNull<RawImage>()
                ?? transform.Find("MinimapPanel/MinimapMap")?.GetComponent<RawImage>();
        if (minimapPlayerDot == null)
            minimapPlayerDot = transform.Find("MinimapPanel/PlayerDot") as RectTransform;
        if (minimapCompassNorthLabel == null)
            minimapCompassNorthLabel = transform.Find("MinimapPanel/CompassNorth")?.GetComponent<TextMeshProUGUI>();

        if (mapOverlayRoot == null)
        {
            GameObject canvas = MainCanvasUtility.Find(includeInactive: true);
            Transform overlay = canvas != null
                ? MainCanvasUtility.FindChild(canvas.transform, "MapOverlay")
                : null;
            if (overlay != null)
                mapOverlayRoot = overlay.gameObject;
        }

        if (mapOverlayTitle == null)
            mapOverlayTitle = mapOverlayRoot != null
                ? mapOverlayRoot.transform.Find("TitleLabel")?.GetComponent<TextMeshProUGUI>()
                : null;
        if (mapOverlayImage == null)
            mapOverlayImage = mapOverlayRoot != null
                ? mapOverlayRoot.transform.Find("MapImage")?.GetComponent<Image>()
                : null;
        if (mapOverlayPlayerDot == null && mapOverlayImage != null)
            mapOverlayPlayerDot = mapOverlayImage.transform.Find("PlayerDot") as RectTransform;

        EnsureMinimapDisplay();
        ConfigurePlayerMarkerUi();
        HideLegacySoulPointHud();
    }

    RectTransform EnsureOverlayPlayerDot()
    {
        return mapOverlayPlayerDot;
    }
}
