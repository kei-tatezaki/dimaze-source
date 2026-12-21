using System.Collections;
using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// ゲート通過演出。デモ再読込、およびダンジョン上り→ShopScene でも使う。
/// E → 歩行 → 波紋 → （デモはシーン再読込 / ダンジョンは呼び出し側が Shop 遷移）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class GatePassageDemo : MonoBehaviour, IWorldInteractable
{
    [Header("参照")]
    [SerializeField] Transform gateRoot;
    [SerializeField] Transform standPoint;
    [SerializeField] Transform gateEntrance;
    [SerializeField] Transform gateDeep;
    [SerializeField] BoxCollider interactVolume;
    [SerializeField] string loadSceneName = "";
    [SerializeField] string displayLabel = "ゲートをくぐる";
    [Tooltip("OFF なら IWorldInteractable に登録しない（ダンジョン用ランナー）")]
    [SerializeField] bool registerAsWorldInteractable = true;

    [Header("歩行")]
    [Tooltip("歩きモーションに合わせた速度（m/s）。速すぎると足滑り、遅すぎると足踏みに見える")]
    [SerializeField, Min(0.2f)] float walkSpeed = 1.55f;
    [SerializeField, Range(0.05f, 0.95f)] float rippleProgress = 0.4f;
    [SerializeField, Range(0.2f, 1f)] float stopProgress = 0.78f;
    [SerializeField, Min(0.5f)] float maxWalkSeconds = 8f;
    [Tooltip("手置きポイントが無いとき、ゲート方向へ歩く距離（m）")]
    [SerializeField, Min(1f)] float autoWalkDistance = 3.6f;

    [Header("ダンジョン→Shop")]
    [Tooltip("上りゲート通過の歩行速度。")]
    [SerializeField, Min(0.2f)] float dungeonTravelWalkSpeed = 0.92f;
    [SerializeField, Range(0.2f, 1f)] float dungeonTravelStopProgress = 0.96f;
    [SerializeField, Range(0.05f, 0.95f)] float dungeonTravelRippleProgress = 0.68f;
    [Tooltip("Shop 遷移前の波紋。短いほどショップへ早く入る。")]
    [SerializeField, Min(0.3f)] float dungeonTravelRippleDuration = 1.8f;

    [Header("シーン遷移タイミング（ダンジョン↔ショップ）")]
    [Tooltip("歩き始めてから波紋を出すまで（秒）")]
    [SerializeField, Min(0f)] float travelRippleDelayAfterWalkStart = 0.35f;
    [Tooltip("波紋開始から暗転開始まで（秒）")]
    [SerializeField, Min(0f)] float travelFadeDelayAfterRippleStart = 1.1f;
    [SerializeField, Min(0.05f)] float travelFadeToBlackDuration = 0.35f;
    [Tooltip("ショップ等：その場からゲートへ歩く距離（m）")]
    [SerializeField, Min(1f)] float worldGatewayWalkDistance = 3.6f;

    [Header("波紋（広がる円＋リング）")]
    [SerializeField] Shader gateWaterRippleShader;
    [SerializeField, Min(0.8f)] float rippleDuration = 3.4f;
    [Tooltip("円の中の波紋リング密度")]
    [SerializeField, Range(4f, 20f)] float rippleFrequency = 9f;
    [SerializeField, Min(0.1f)] float rippleTravelSpeed = 0.9f;
    [Tooltip("広がる円の中身")]
    [SerializeField] Color rippleFillColor = new(0.32f, 0.1f, 0.58f, 0.8f);
    [SerializeField] Color rippleCrestColor = new(0.92f, 0.78f, 1f, 1f);
    [SerializeField] Color rippleRingColor = new(0.02f, 0.01f, 0.04f, 0.95f);
    [SerializeField] Color rippleTroughColor = new(0.12f, 0.02f, 0.28f, 0.95f);
    [SerializeField, Range(1.1f, 1.6f)] float rippleScreenScale = 1.35f;

    [Header("暗転")]
    [Tooltip("波紋開始から暗転開始までの待ち（秒）")]
    [SerializeField, Min(0f)] float fadeDelayAfterRippleStart = 0.5f;
    [SerializeField, Min(0.05f)] float fadeToBlackDuration = 0.35f;

    [Header("音")]
    [Tooltip("波紋が広がる瞬間＝ゲートをくぐる音。空なら無音。\n" +
             "波紋が始まってから暗転までは 1.1 秒しかないので、\n" +
             "尾の長いクリップを入れて次のシーンへ余韻を持ち込むのが狙い。")]
    [SerializeField] AudioClip gateEnterClip;
    [SerializeField, Range(0f, 1f)] float gateEnterVolume = 0.85f;

    bool _busy;
    bool _runnerOnly;
    readonly List<Collider> _disabledGateColliders = new();
    GameObject _fallbackPrompt;
    PassagePlayerPhysicsSnapshot _passagePhysicsSnapshot;
    Coroutine _fadeScheduleRoutine;
    string _travelFadeStatusKey;
    bool _walkFromCurrentPosition;

    /// <summary>
    /// ダンジョン上り：共有 prefab をゲート位置に生成して通過演出。
    /// TestScene で編集した GatePassageSetup prefab と同じ設定が使われる。
    /// </summary>
    public static IEnumerator CoPlayAtDungeonGate(
        Transform player,
        Transform gateModule,
        GameObject setupPrefab,
        bool leaveForSceneTravel = true)
    {
        if (player == null || gateModule == null)
            yield break;

        DungeonRunController runController = gateModule.GetComponentInParent<DungeonRunController>();
        if (runController == null)
            runController = Object.FindFirstObjectByType<DungeonRunController>();

        GatePassageDemo demo = EnsureRunner(runController);
        if (demo == null)
            yield break;

        GatePassageDemo template = FindSharedSetupTemplate(setupPrefab);
        if (template != null)
            demo.CopyPassageSettingsFrom(template);

        demo.ConfigureAsEphemeralDungeonRunner();
        yield return demo.CoPlayPassageAt(player, gateModule, leaveForSceneTravel);
    }

    /// <summary>prefab 未設定時のフォールバックランナー。</summary>
    public static GatePassageDemo EnsureRunner(MonoBehaviour host)
    {
        if (host == null)
            return null;

        GatePassageDemo[] all = FindObjectsByType<GatePassageDemo>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i]._runnerOnly)
                return all[i];
        }

        GameObject go = new GameObject("GatePassageRunner");
        go.transform.SetParent(host.transform, false);
        GatePassageDemo runner = go.AddComponent<GatePassageDemo>();
        runner._runnerOnly = true;
        runner.registerAsWorldInteractable = false;
        BoxCollider box = go.GetComponent<BoxCollider>();
        if (box != null)
            box.enabled = false;
        return runner;
    }

    public void ConfigureAsEphemeralDungeonRunner()
    {
        _runnerOnly = true;
        registerAsWorldInteractable = false;
        if (interactVolume != null)
            interactVolume.enabled = false;
    }

    public void ConfigureTravelFadeStatus(string gameStringsKey) =>
        _travelFadeStatusKey = gameStringsKey;

    /// <summary>StandPoint へワープせず、現在位置から歩き始める（ショップ既存ゲート向け）。</summary>
    public void ConfigureWalkFromCurrentPosition() =>
        _walkFromCurrentPosition = true;

    /// <summary>ショップ等：既存ゲートからその場で歩行＋波紋。dungeonGate メッシュは出さない。</summary>
    public static IEnumerator CoPlayAtGateway(
        Transform player,
        Transform gatewayAnchor,
        GameObject setupPrefab,
        string travelFadeStatusKey)
    {
        if (player == null || gatewayAnchor == null)
            yield break;

        GatePassageDemo demo = null;
        GameObject instance = null;

        if (setupPrefab != null)
        {
            instance = Object.Instantiate(setupPrefab);
            demo = instance.GetComponent<GatePassageDemo>();
            if (demo == null)
            {
                Object.Destroy(instance);
                Debug.LogWarning("[GatePassageDemo] GatePassageSetup prefab に GatePassageDemo がありません。", setupPrefab);
                yield break;
            }

            HidePassageSetupVisuals(instance.transform);
        }
        else
        {
            GameObject host = new GameObject("GatePassageRunner");
            Object.DontDestroyOnLoad(host);
            demo = host.AddComponent<GatePassageDemo>();
            instance = host;
        }

        try
        {
            demo.ConfigureAsEphemeralDungeonRunner();
            demo.ConfigureTravelFadeStatus(travelFadeStatusKey);
            demo.ConfigureWalkFromCurrentPosition();
            yield return demo.CoPlayPassageAt(player, gatewayAnchor, leaveForSceneTravel: true);
        }
        finally
        {
            if (instance != null)
                Object.Destroy(instance);
        }
    }

    static void HidePassageSetupVisuals(Transform root)
    {
        if (root == null)
            return;

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child == root)
                continue;

            string name = child.name;
            if (name.StartsWith("dungeonGate") || name == "GateVisual" || name == "FloorAscendGateVisual")
                child.gameObject.SetActive(false);
        }
    }

    static void AlignPassageSetupToGateModule(GameObject instance, Transform gateModule)
    {
        if (instance == null || gateModule == null)
            return;

        Transform anchor = ResolveGateWalkAnchor(gateModule);
        if (anchor == null)
        {
            instance.transform.SetParent(gateModule, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            return;
        }

        if (!TryResolveGateEntryDirection(null, gateModule, anchor, out Vector3 entryDir))
        {
            entryDir = anchor.forward;
            entryDir.y = 0f;
            if (entryDir.sqrMagnitude < 1e-6f)
                entryDir = Vector3.forward;
            entryDir.Normalize();
        }

        instance.transform.SetParent(gateModule, false);
        instance.transform.rotation = Quaternion.LookRotation(entryDir, Vector3.up);

        Transform entrance = FindGatePathTransform(instance.transform, "GateEntrance");
        if (entrance != null)
        {
            instance.transform.position = anchor.position;
            Vector3 offset = entrance.position - instance.transform.position;
            offset.y = 0f;
            instance.transform.position -= offset;
        }
        else
        {
            instance.transform.position = anchor.position;
        }

        Vector3 pos = instance.transform.position;
        pos.y = anchor.position.y;
        instance.transform.position = pos;
    }

    /// <summary>prefab 上の GatePassageDemo（調整用）。</summary>
    public static GatePassageDemo FindSharedSetupTemplate(GameObject setupPrefab)
    {
        if (setupPrefab == null)
            return null;

        return setupPrefab.GetComponent<GatePassageDemo>();
    }

    /// <summary>GatePassageSetup prefab の演出パラメータをランナーへコピー（prefab は生成しない）。</summary>
    public void CopyPassageSettingsFrom(GatePassageDemo template)
    {
        if (template == null || template == this)
            return;

        walkSpeed = template.walkSpeed;
        rippleProgress = template.rippleProgress;
        stopProgress = template.stopProgress;
        maxWalkSeconds = template.maxWalkSeconds;
        autoWalkDistance = template.autoWalkDistance;
        dungeonTravelWalkSpeed = template.dungeonTravelWalkSpeed;
        dungeonTravelStopProgress = template.dungeonTravelStopProgress;
        dungeonTravelRippleProgress = template.dungeonTravelRippleProgress;
        dungeonTravelRippleDuration = template.dungeonTravelRippleDuration;
        travelRippleDelayAfterWalkStart = template.travelRippleDelayAfterWalkStart;
        travelFadeDelayAfterRippleStart = template.travelFadeDelayAfterRippleStart;
        travelFadeToBlackDuration = template.travelFadeToBlackDuration;
        worldGatewayWalkDistance = template.worldGatewayWalkDistance;
        rippleDuration = template.rippleDuration;
        rippleFrequency = template.rippleFrequency;
        rippleTravelSpeed = template.rippleTravelSpeed;
        rippleFillColor = template.rippleFillColor;
        rippleCrestColor = template.rippleCrestColor;
        rippleRingColor = template.rippleRingColor;
        rippleTroughColor = template.rippleTroughColor;
        rippleScreenScale = template.rippleScreenScale;
        fadeDelayAfterRippleStart = template.fadeDelayAfterRippleStart;
        fadeToBlackDuration = template.fadeToBlackDuration;

        // ダンジョンの上りゲートは実行時 AddComponent のランナーが演じるため、
        // ここでコピーしないと prefab に入れた音が一切鳴らない。
        gateEnterClip = template.gateEnterClip;
        gateEnterVolume = template.gateEnterVolume;
    }

    /// <summary>
    /// 通過演出のみ再生（シーン遷移はしない）。ダンジョン→Shop の直前に使う。
    /// leaveForSceneTravel=true のとき入力ブロック等は遷移側に任せて戻さない。
    /// </summary>
    public IEnumerator CoPlayPassageAt(Transform player, Transform gateRootOverride, bool leaveForSceneTravel = true)
    {
        yield return CoRunPassageCore(player, gateRootOverride, leaveForSceneTravel);
    }

    void Reset()
    {
        interactVolume = GetComponent<BoxCollider>();
        if (interactVolume != null)
            interactVolume.isTrigger = true;
    }

    void Awake()
    {
        if (interactVolume == null)
            interactVolume = GetComponent<BoxCollider>();
        if (interactVolume != null)
            interactVolume.isTrigger = true;
    }

    void OnEnable()
    {
        if (!_runnerOnly && registerAsWorldInteractable)
            WorldInteractableRegistry.Register(this);
    }

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        SetFallbackPromptVisible(false);
    }

    void Update()
    {
        // PersistentBootstrap 経由なら InteractionListUI が出る。TestScene 単体再生時だけ簡易表示。
        if (HasUnifiedInteractionList())
        {
            SetFallbackPromptVisible(false);
            return;
        }

        Transform player = ResolvePlayer();
        bool show = player != null && IsAvailable(player);
        SetFallbackPromptVisible(show);
        if (show && _fallbackPrompt != null && Camera.main != null)
        {
            Transform cam = Camera.main.transform;
            _fallbackPrompt.transform.rotation =
                Quaternion.LookRotation(_fallbackPrompt.transform.position - cam.position, Vector3.up);
        }
    }

    static bool HasUnifiedInteractionList()
    {
        InteractionListUI ui = InteractionListUI.Instance;
        return ui != null && ui.IsConfigured;
    }

    static Transform ResolvePlayer()
    {
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        return go != null ? go.transform : null;
    }

    void SetFallbackPromptVisible(bool visible)
    {
        if (!visible)
        {
            if (_fallbackPrompt != null)
                _fallbackPrompt.SetActive(false);
            return;
        }

        if (_fallbackPrompt == null)
            _fallbackPrompt = CreateFallbackPrompt();
        _fallbackPrompt.SetActive(true);
    }

    GameObject CreateFallbackPrompt()
    {
        GameObject canvasGo = new GameObject("GatePassageEPrompt");
        canvasGo.transform.SetParent(transform, false);
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        canvasGo.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 10f;

        RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
        canvasRt.sizeDelta = new Vector2(160f, 48f);
        canvasRt.localScale = Vector3.one * 0.01f;
        Vector3 anchor = standPoint != null ? standPoint.position : transform.position;
        canvasGo.transform.position = anchor + Vector3.up * 2.1f;

        GameObject textGo = new GameObject("Label");
        textGo.transform.SetParent(canvasGo.transform, false);
        Text label = textGo.AddComponent<Text>();
        label.text = "E  " + GetDisplayLabel();
        label.alignment = TextAnchor.MiddleCenter;
        label.fontSize = 28;
        label.color = Color.white;
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (label.font == null)
            label.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        RectTransform textRt = label.rectTransform;
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;

        return canvasGo;
    }

    public bool IsAvailable(Transform player)
    {
        if (_busy || !isActiveAndEnabled || player == null)
            return false;

        return WorldInteractableVolume.IsInside(interactVolume, player);
    }

    public string GetDisplayLabel() =>
        string.IsNullOrWhiteSpace(displayLabel)
            ? GameStrings.Get("interact.gate.pass")
            : GameStrings.ResolveLabel(displayLabel);

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(interactVolume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        StartCoroutine(CoRunPassageDemo(player));
        return true;
    }

    IEnumerator CoRunPassageDemo(Transform player)
    {
        yield return CoRunPassageCore(player, null, leaveForSceneTravel: false);
        RestoreAfterPassage();
    }

    IEnumerator CoRunPassageCore(Transform player, Transform gateRootOverride, bool leaveForSceneTravel)
    {
        if (player == null)
            yield break;

        _busy = true;
        PlayerInputModeState.SetCinematicBlock(true);
        SetFallbackPromptVisible(false);
        BeginPassagePlayerPhysics(player);
        CinematicCameraDirector.SuppressCinematicCamerasForExternalPassage();

        if (gateRootOverride != null)
            gateRoot = gateRootOverride;

        CharacterController cc = player.GetComponent<CharacterController>();
        SimplePlayerController mover = player.GetComponentOrNull<SimplePlayerController>()
            ?? player.GetComponentInChildren<SimplePlayerController>();
        ThirdPersonFollowCamera follow = FindFirstObjectByType<ThirdPersonFollowCamera>();
        if (follow != null)
        {
            follow.SetFreezePoseWhileControlDisabled(true);
            follow.SetControlEnabled(false);
            // 俯瞰も含め LateUpdate 追従を止める（固定視点で歩行＋波紋を見せる）。
            follow.enabled = false;
        }

        ResolveWalkPath(
            player,
            gateRootOverride,
            out Vector3 start,
            out Vector3 end,
            out Vector3 pathDir,
            out bool snapPlayer,
            out Vector3 snapPosition,
            out Quaternion snapRotation);
        if (snapPlayer)
        {
            if (cc != null)
                cc.enabled = false;
            player.SetPositionAndRotation(snapPosition, snapRotation);
            if (cc != null)
                cc.enabled = true;
            start = player.position;
            start.y = player.position.y;
            end.y = player.position.y;
        }

        DisableGateColliders();

        float activeWalkSpeed = leaveForSceneTravel ? dungeonTravelWalkSpeed : walkSpeed;
        float activeStopProgress = leaveForSceneTravel ? dungeonTravelStopProgress : stopProgress;
        float activeRippleProgress = leaveForSceneTravel ? dungeonTravelRippleProgress : rippleProgress;
        float activeRippleDuration = leaveForSceneTravel ? dungeonTravelRippleDuration : rippleDuration;

        float pathLen = Mathf.Max(0.01f, Vector3.Distance(start, end));

        if (mover != null)
            mover.BeginScriptedWalk(pathDir, activeWalkSpeed);
        else
            Debug.LogWarning("[GatePassageDemo] SimplePlayerController が無いため歩きモーションなしで移動します。", this);

        float progress = 0f;
        bool rippleStarted = false;
        Coroutine rippleRoutine = null;
        float elapsed = 0f;

        while (progress < activeStopProgress && elapsed < maxWalkSeconds)
        {
            elapsed += Time.deltaTime;

            // シーン遷移などでプレイヤーが破棄されるとここで MissingReferenceException になり、
            // コルーチンが途中終了して _busy が立ちっぱなしになる。破棄を検知したら安全に抜ける。
            if (player == null)
                break;

            Vector3 flat = player.position - start;
            flat.y = 0f;
            progress = Mathf.Clamp01(Vector3.Dot(flat, pathDir) / pathLen);

            if (mover == null)
            {
                progress = Mathf.Min(activeStopProgress, progress + (activeWalkSpeed * Time.deltaTime) / pathLen);
                Vector3 pos = Vector3.Lerp(start, end, progress);
                if (cc != null)
                    cc.Move(pos - player.position);
                else
                    player.position = pos;
                player.rotation = Quaternion.LookRotation(pathDir, Vector3.up);
            }

            yield return new WaitForEndOfFrame();

            if (!rippleStarted)
            {
                if (leaveForSceneTravel && elapsed >= travelRippleDelayAfterWalkStart)
                    BeginRippleAndFadeSchedule(activeRippleDuration, leaveForSceneTravel, ref rippleStarted, ref rippleRoutine);
                else if (!leaveForSceneTravel && progress >= activeRippleProgress)
                    BeginRippleAndFadeSchedule(activeRippleDuration, leaveForSceneTravel, ref rippleStarted, ref rippleRoutine);
            }
        }

        // Unity の «破棄済みオブジェクト» は ?. では弾けないので明示的に != null で判定する。
        if (mover != null)
            mover.EndScriptedWalk();

        if (!rippleStarted)
            BeginRippleAndFadeSchedule(activeRippleDuration, leaveForSceneTravel, ref rippleStarted, ref rippleRoutine);

        if (_fadeScheduleRoutine != null)
            yield return _fadeScheduleRoutine;

        if (rippleRoutine != null)
            yield return rippleRoutine;

        if (leaveForSceneTravel)
        {
            _busy = false;
            yield break;
        }

        yield return CoShowLoadAndReload();
    }

    void BeginRippleAndFadeSchedule(
        float rippleDuration,
        bool leaveForSceneTravel,
        ref bool rippleStarted,
        ref Coroutine rippleRoutine)
    {
        if (rippleStarted)
            return;

        rippleStarted = true;
        PlayGateEnterSfx();
        rippleRoutine = StartCoroutine(CoPlayRipple(rippleDuration));
        _fadeScheduleRoutine = StartCoroutine(CoScheduleFadeAfterRipple(leaveForSceneTravel));
    }

    /// <summary>
    /// ゲート通過音。シーンロードを跨いで鳴らす。
    ///
    /// 波紋開始から約 1.5 秒でシーンロードに入るため、この GameObject 上の AudioSource で
    /// 鳴らすとロードの瞬間にブツッと切れる。TitleCameraRig の突入音と同じく、
    /// DontDestroyOnLoad の使い捨てオブジェクトへ逃がして次のシーンまで余韻を残す。
    /// </summary>
    void PlayGateEnterSfx()
    {
        if (gateEnterClip == null || gateEnterVolume <= 0.0001f)
            return;

        var go = new GameObject("GatePassageEnterSfx");
        DontDestroyOnLoad(go);

        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = gateEnterClip;
        src.volume = Mathf.Clamp01(gateEnterVolume);
        src.spatialBlend = 0f; // 演出音。カメラ位置に関係なく一定で聞かせる
        src.loop = false;
        // 遷移中は timeScale が触られることがある。実時間で鳴らし切る。
        src.ignoreListenerPause = true;
        src.Play();

        Destroy(go, gateEnterClip.length + 0.25f);
    }

    IEnumerator CoScheduleFadeAfterRipple(bool forTravel)
    {
        float delay = forTravel ? travelFadeDelayAfterRippleStart : fadeDelayAfterRippleStart;
        float fadeDuration = forTravel ? travelFadeToBlackDuration : fadeToBlackDuration;
        yield return new WaitForSecondsRealtime(delay);
        string status = forTravel
            ? GameStrings.Get(string.IsNullOrEmpty(_travelFadeStatusKey) ? "dungeon.loading.ascend" : _travelFadeStatusKey)
            : "読み込み中…";
        yield return CoFadeToBlack(status, fadeDuration);
    }

    IEnumerator CoFadeToBlack(string status, float fadeDuration = -1f)
    {
        float duration = fadeDuration > 0f ? fadeDuration : fadeToBlackDuration;
        SceneLoadOverlay overlay = SceneLoadOverlay.EnsureExists(transform);
        if (overlay != null)
        {
            yield return overlay.CoShowFade(status, duration);
            yield break;
        }

        CreateFallbackLoadOverlay();
    }

    void ResolveWalkPath(
        Transform player,
        Transform gateRootOverride,
        out Vector3 start,
        out Vector3 end,
        out Vector3 pathDir,
        out bool snapPlayer,
        out Vector3 snapPosition,
        out Quaternion snapRotation)
    {
        snapPlayer = false;
        snapPosition = default;
        snapRotation = Quaternion.identity;

        bool useHandPlacedStand = gateRootOverride == null && standPoint != null && !_walkFromCurrentPosition;
        Transform deep = gateDeep != null ? gateDeep : gateEntrance;

        if (gateRootOverride == null && deep != null && !_walkFromCurrentPosition)
        {
            start = useHandPlacedStand ? standPoint.position : player.position;
            end = deep.position;
            start.y = player.position.y;
            end.y = player.position.y;
            pathDir = end - start;
            pathDir.y = 0f;
            if (pathDir.sqrMagnitude < 1e-6f)
                pathDir = player.forward;
            pathDir.Normalize();

            if (useHandPlacedStand)
            {
                snapPlayer = true;
                snapPosition = standPoint.position;
                snapRotation = standPoint.rotation;
            }

            return;
        }

        // ダンジョン生成ゲート：ゲート錨点と部屋レイアウトから進入方向を決める
        Transform moduleRoot = gateRootOverride != null ? gateRootOverride : gateRoot;

        if (_walkFromCurrentPosition)
        {
            ResolveWalkFromCurrentPosition(player, moduleRoot, worldGatewayWalkDistance, out start, out end, out pathDir);
            snapPlayer = false;
            snapPosition = default;
            snapRotation = Quaternion.identity;
            return;
        }

        if (TryResolveProceduralGateWalk(
                player,
                moduleRoot,
                autoWalkDistance,
                out start,
                out end,
                out pathDir,
                out snapPlayer,
                out snapPosition,
                out snapRotation))
        {
            return;
        }

        Vector3 toward;
        if (moduleRoot != null)
        {
            toward = moduleRoot.position - player.position;
            toward.y = 0f;
            if (toward.sqrMagnitude < 0.05f)
            {
                toward = moduleRoot.forward;
                toward.y = 0f;
            }
        }
        else
        {
            toward = player.forward;
        }

        pathDir = toward.sqrMagnitude > 1e-6f ? toward.normalized : player.forward;
        pathDir.y = 0f;
        pathDir.Normalize();
        start = player.position;
        end = start + pathDir * autoWalkDistance;
    }

    void ResolveWalkFromCurrentPosition(
        Transform player,
        Transform gateway,
        float walkDistance,
        out Vector3 start,
        out Vector3 end,
        out Vector3 pathDir)
    {
        start = player != null ? player.position : Vector3.zero;
        start.y = player != null ? player.position.y : start.y;

        if (gateway != null
            && TryResolveGateEntryDirection(player, gateway, ResolveGateWalkAnchor(gateway), out pathDir))
        {
            // dungeonGate がある場合は TryResolveGateEntryDirection に任せる
        }
        else if (gateway != null && TryGetFlatDirection(-gateway.forward, out pathDir))
        {
            // ワールドゲート：Prefab 同様、進入は Transform の -forward 側
        }
        else if (player != null && TryGetFlatDirection(player.forward, out pathDir))
        {
        }
        else
        {
            pathDir = Vector3.forward;
        }

        end = start + pathDir * walkDistance;
        end.y = start.y;
    }

    static bool TryResolveProceduralGateWalk(
        Transform player,
        Transform moduleRoot,
        float walkDistance,
        out Vector3 start,
        out Vector3 end,
        out Vector3 pathDir,
        out bool snapPlayer,
        out Vector3 snapPosition,
        out Quaternion snapRotation)
    {
        start = default;
        end = default;
        pathDir = default;
        snapPlayer = false;
        snapPosition = default;
        snapRotation = Quaternion.identity;
        if (player == null || moduleRoot == null)
            return false;

        Transform entrance = FindGatePathTransform(moduleRoot, "GateEntrance");
        Transform deep = FindGatePathTransform(moduleRoot, "GateDeep");
        if (entrance != null && deep != null)
        {
            pathDir = deep.position - entrance.position;
            pathDir.y = 0f;
            if (pathDir.sqrMagnitude < 1e-6f)
            {
                pathDir = deep.position - entrance.position;
                pathDir.y = 0f;
            }

            if (pathDir.sqrMagnitude < 1e-6f)
                return false;

            pathDir.Normalize();
            snapPlayer = true;
            snapPosition = entrance.position;
            snapPosition.y = player.position.y;
            snapRotation = Quaternion.LookRotation(pathDir, Vector3.up);
            start = snapPosition;
            end = deep.position;
            end.y = snapPosition.y;
            return true;
        }

        Transform gateAnchor = ResolveGateWalkAnchor(moduleRoot);
        if (!TryResolveGateEntryDirection(player, moduleRoot, gateAnchor, out pathDir))
            return false;

        if (gateAnchor != null)
        {
            const float standOffset = 1.4f;
            snapPlayer = true;
            snapPosition = gateAnchor.position - pathDir * standOffset;
            snapPosition.y = player.position.y;
            snapRotation = Quaternion.LookRotation(pathDir, Vector3.up);
            start = snapPosition;
        }
        else
        {
            start = player.position;
            start.y = player.position.y;
        }

        end = start + pathDir * walkDistance;
        end.y = start.y;
        return true;
    }

    static Transform ResolveGateWalkAnchor(Transform moduleRoot)
    {
        if (moduleRoot == null)
            return null;

        FloorAscendGateInteractable ascend = moduleRoot.GetComponentInChildren<FloorAscendGateInteractable>(true);
        if (ascend != null)
            return ascend.transform;

        foreach (Transform child in moduleRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child != moduleRoot && child.name.StartsWith("dungeonGate"))
                return child;
        }

        return null;
    }

    static Transform FindGatePathTransform(Transform moduleRoot, string objectName)
    {
        if (moduleRoot == null || string.IsNullOrEmpty(objectName))
            return null;

        foreach (Transform child in moduleRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == objectName)
                return child;
        }

        return null;
    }

    static bool TryResolveGateEntryDirection(
        Transform player,
        Transform moduleRoot,
        Transform gateAnchor,
        out Vector3 entryDir)
    {
        entryDir = default;
        if (moduleRoot == null)
            return false;

        if (gateAnchor != null
            && TryGetFlatDirection(gateAnchor.position - ResolveModuleSpawnPosition(moduleRoot), out entryDir))
        {
            return true;
        }

        if (player != null
            && gateAnchor != null
            && TryGetFlatDirection(gateAnchor.position - player.position, out entryDir))
            return true;

        Transform gateVisual = FindGatePathTransform(moduleRoot, "dungeonGate");
        if (gateVisual == null)
        {
            foreach (Transform child in moduleRoot.GetComponentsInChildren<Transform>(true))
            {
                if (child.name.StartsWith("dungeonGate"))
                {
                    gateVisual = child;
                    break;
                }
            }
        }

        if (gateVisual != null)
        {
            if (TryGetFlatDirection(-gateVisual.forward, out entryDir))
                return true;
            if (TryGetFlatDirection(gateVisual.forward, out entryDir))
                return true;
        }

        return TryGetFlatDirection(-moduleRoot.forward, out entryDir)
               || TryGetFlatDirection(moduleRoot.forward, out entryDir);
    }

    static Vector3 ResolveModuleSpawnPosition(Transform moduleRoot)
    {
        if (moduleRoot == null)
            return Vector3.zero;

        DungeonStairSpawnMarker spawn = moduleRoot.GetComponentInChildren<DungeonStairSpawnMarker>(true);
        if (spawn != null)
            return spawn.WorldSpawnPosition;

        return moduleRoot.position;
    }

    static bool TryGetFlatDirection(Vector3 delta, out Vector3 flatDir)
    {
        flatDir = delta;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 1e-6f)
            return false;

        flatDir.Normalize();
        return true;
    }

    void RestoreAfterPassage()
    {
        EndPassagePlayerPhysics();

        SimplePlayerController mover = FindFirstObjectByType<SimplePlayerController>();
        mover?.EndScriptedWalk();

        ThirdPersonFollowCamera follow = FindFirstObjectByType<ThirdPersonFollowCamera>();
        if (follow != null)
        {
            follow.enabled = true;
            follow.SyncOrientationFromCurrentTransform();
            follow.SetFreezePoseWhileControlDisabled(false);
            follow.SetControlEnabled(true);
        }

        RestoreGateColliders();
        PlayerInputModeState.SetCinematicBlock(false);
        _busy = false;
    }

    IEnumerator CoShowLoadAndReload()
    {
        SceneLoadOverlay overlay = SceneLoadOverlay.EnsureExists(transform);
        GameObject fallback = null;
        if (overlay != null)
        {
            if (!overlay.IsVisible)
                overlay.Show("読み込み中…");
            else
                overlay.SetStatus("読み込み中…");
        }
        else
        {
            fallback = CreateFallbackLoadOverlay();
        }

        yield return null;

        string scene = string.IsNullOrWhiteSpace(loadSceneName)
            ? SceneManager.GetActiveScene().name
            : loadSceneName;
        AsyncOperation op = SceneManager.LoadSceneAsync(scene);
        if (op == null)
        {
            if (fallback != null)
                Destroy(fallback);
            yield break;
        }

        while (!op.isDone)
            yield return null;
    }

    static GameObject CreateFallbackLoadOverlay()
    {
        GameObject canvasGo = new GameObject("GatePassageLoadOverlay");
        DontDestroyOnLoad(canvasGo);
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;
        canvasGo.AddComponent<CanvasScaler>();
        Image bg = new GameObject("Bg").AddComponent<Image>();
        bg.transform.SetParent(canvasGo.transform, false);
        RectTransform rt = bg.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        bg.color = new Color(0.05f, 0.07f, 0.1f, 1f);
        bg.raycastTarget = true;
        return canvasGo;
    }

    void DisableGateColliders()
    {
        _disabledGateColliders.Clear();
        if (gateRoot == null)
            return;

        Collider[] cols = gateRoot.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            Collider col = cols[i];
            if (col == null || !col.enabled || col.isTrigger)
                continue;
            if (!IsGateVisualCollider(col))
                continue;
            col.enabled = false;
            _disabledGateColliders.Add(col);
        }
    }

    static bool IsGateVisualCollider(Collider col)
    {
        if (col == null)
            return false;

        Transform t = col.transform;
        while (t != null)
        {
            string name = t.name;
            if (name.StartsWith("dungeonGate")
                || name == "GateVisual"
                || name == "FloorAscendGateVisual")
                return true;
            t = t.parent;
        }

        return false;
    }

    void BeginPassagePlayerPhysics(Transform player)
    {
        EndPassagePlayerPhysics();
        if (player == null)
            return;

        _passagePhysicsSnapshot = PassagePlayerPhysicsSnapshot.Capture(player);
    }

    void EndPassagePlayerPhysics()
    {
        _passagePhysicsSnapshot.Restore();
        _passagePhysicsSnapshot = default;
    }

    struct PassagePlayerPhysicsSnapshot
    {
        Rigidbody body;
        bool hadBody;
        bool bodyKinematic;
        bool bodyDetectCollisions;
        Vector3 linearVelocity;
        Vector3 angularVelocity;

        public static PassagePlayerPhysicsSnapshot Capture(Transform player)
        {
            var snap = new PassagePlayerPhysicsSnapshot();
            if (player == null)
                return snap;

            snap.body = player.GetComponentOrNull<Rigidbody>() ?? player.GetComponentInChildren<Rigidbody>();
            if (snap.body == null)
                return snap;

            snap.hadBody = true;
            snap.bodyKinematic = snap.body.isKinematic;
            snap.bodyDetectCollisions = snap.body.detectCollisions;
            snap.linearVelocity = snap.body.linearVelocity;
            snap.angularVelocity = snap.body.angularVelocity;
            snap.body.linearVelocity = Vector3.zero;
            snap.body.angularVelocity = Vector3.zero;
            snap.body.isKinematic = true;
            snap.body.detectCollisions = false;
            return snap;
        }

        public void Restore()
        {
            if (!hadBody || body == null)
                return;

            body.isKinematic = bodyKinematic;
            body.detectCollisions = bodyDetectCollisions;
            body.linearVelocity = linearVelocity;
            body.angularVelocity = angularVelocity;
        }
    }

    void RestoreGateColliders()
    {
        for (int i = 0; i < _disabledGateColliders.Count; i++)
        {
            if (_disabledGateColliders[i] != null)
                _disabledGateColliders[i].enabled = true;
        }

        _disabledGateColliders.Clear();
    }

    IEnumerator CoPlayRipple(float durationOverride = -1f)
    {
        Shader shader = ResolveGateWaterRippleShader();
        if (shader == null)
        {
            Debug.LogWarning("[GatePassageDemo] RogueAI/UI/GateWaterRipple シェーダーが見つかりません。", this);
            yield break;
        }

        GameObject canvasGo = new GameObject("GateRippleCanvas");
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32770;
        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Material mat = new Material(shader)
        {
            name = "GateWaterRippleMat",
            hideFlags = HideFlags.HideAndDontSave
        };
        mat.SetColor("_FillColor", rippleFillColor);
        mat.SetColor("_CrestColor", rippleCrestColor);
        mat.SetColor("_RingColor", rippleRingColor);
        mat.SetColor("_TroughColor", rippleTroughColor);
        mat.SetFloat("_Frequency", rippleFrequency);
        mat.SetFloat("_RingWidth", 0.03f);
        mat.SetFloat("_RimWidth", 0.07f);

        GameObject imageGo = new GameObject("WaterSurface");
        imageGo.transform.SetParent(canvasGo.transform, false);
        RawImage raw = imageGo.AddComponent<RawImage>();
        raw.texture = Texture2D.whiteTexture;
        raw.raycastTarget = false;
        raw.material = mat;
        raw.color = Color.white;

        RectTransform rect = raw.rectTransform;
        // 画面より大きく覆う（正方形 UV で円を保つ）
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        float side = Mathf.Max(scaler.referenceResolution.x, scaler.referenceResolution.y) * rippleScreenScale;
        rect.sizeDelta = new Vector2(side, side);

        float t = 0f;
        float dur = durationOverride > 0f ? durationOverride : rippleDuration;
        dur = Mathf.Max(0.35f, dur);
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / dur);
            float front = Mathf.Lerp(0.12f, 1.2f, 1f - Mathf.Pow(1f - u, 1.55f));
            float phase = t * rippleTravelSpeed;
            float globalFade = u < 0.7f ? 1f : 1f - Mathf.InverseLerp(0.7f, 1f, u);
            globalFade *= globalFade;

            mat.SetFloat("_WaveFront", front);
            mat.SetFloat("_Phase", phase);
            mat.SetFloat("_GlobalAlpha", globalFade);

            float grow = Mathf.Lerp(0.9f, rippleScreenScale, 1f - Mathf.Pow(1f - u, 1.8f));
            float cover = Mathf.Max(scaler.referenceResolution.x, scaler.referenceResolution.y) * grow;
            rect.sizeDelta = new Vector2(cover, cover);

            yield return null;
        }

        Destroy(mat);
        Destroy(canvasGo);
    }

    Shader ResolveGateWaterRippleShader()
    {
        if (gateWaterRippleShader != null)
            return gateWaterRippleShader;

        return Shader.Find("RogueAI/UI/GateWaterRipple");
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (standPoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(standPoint.position, 0.25f);
        }

        if (gateEntrance != null && gateDeep != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(gateEntrance.position, gateDeep.position);
            Gizmos.DrawWireSphere(Vector3.Lerp(gateEntrance.position, gateDeep.position, rippleProgress), 0.2f);
        }
    }
#endif
}
