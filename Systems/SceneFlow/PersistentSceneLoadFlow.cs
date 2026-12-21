using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Persistent 起動時: ロード画面表示 → Additive 読み込み → キー入力待ち →
/// プレイヤーを Persistent シーンに生成し、スポーン座標だけコンテンツシーンに合わせる。
/// </summary>
[DefaultExecutionOrder(-450)]
public class PersistentSceneLoadFlow : MonoBehaviour
{
    [SerializeField] string initialAdditiveSceneName = "DungeonScene";

    /// <summary>次に PersistentBootstrap を読んだとき、セーブに関係なく最初に読むシーン（1 回きり）。</summary>
    public static string NextSceneOverride;

#if UNITY_EDITOR
    [Tooltip("Editor: PersistentBootstrap と TestScene 等を同時に開いて Play したとき、GuildScene 等の Additive 読み込みをせず既存シーンを使う")]
    [SerializeField] bool editorPreferAlreadyOpenContentScene = true;
#endif

    [Tooltip("GameManager が無効/未設定のときのフォールバック。PersistentBootstrap の Inspector で Player プレハブを割り当て推奨。")]
    [SerializeField] GameObject playerSpawnPrefab;

    /// <summary>DontDestroyOnLoad 前の Bootstrap シーン名（Editor 複数シーン Play の解決用）。</summary>
    string bootstrapSourceSceneName;

    SceneLoadOverlay Overlay => SceneLoadOverlay.Instance;

    /// <summary>
    /// タイトルへ戻る／Bootstrap を Single 再読み込みする直前に呼ぶ。
    /// PersistentAppRoot と DontDestroyOnLoad に残った Player 等を消す。
    /// </summary>
    public static void TearDownAllGameplayHosts()
    {
        if (!Application.isPlaying)
            return;

        DestroyPersistentPlayerIfAny();

        PersistentSceneLoadFlow[] hosts = Object.FindObjectsByType<PersistentSceneLoadFlow>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < hosts.Length; i++)
        {
            PersistentSceneLoadFlow flow = hosts[i];
            if (flow != null)
                Object.Destroy(flow.gameObject);
        }
    }

    /// <summary>
    /// Persistent 側へ移した Player と追従ルートを破棄する（タイトル残留対策）。
    /// </summary>
    public static void DestroyPersistentPlayerIfAny()
    {
        if (!Application.isPlaying)
            return;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        DestroyPlayerFollowerRoots(player.transform);
        DisablePlayerRuntime(player);
        Object.Destroy(player);
    }

    static void DestroyPlayerFollowerRoots(Transform playerTransform)
    {
        if (playerTransform == null)
            return;

        Follower[] followers = Object.FindObjectsByType<Follower>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        var destroyedRoots = new HashSet<GameObject>();
        for (int i = 0; i < followers.Length; i++)
        {
            Follower follower = followers[i];
            if (follower == null || follower.followTarget != playerTransform)
                continue;

            GameObject root = follower.transform.root.gameObject;
            if (root == null || root == playerTransform.gameObject || destroyedRoots.Contains(root))
                continue;

            destroyedRoots.Add(root);
            Object.Destroy(root);
        }
    }

    static void DisablePlayerRuntime(GameObject player)
    {
        if (player == null)
            return;

        foreach (SimplePlayerController locomotion in player.GetComponentsInChildren<SimplePlayerController>(true))
            locomotion.enabled = false;

        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc != null)
            cc.enabled = false;

        Rigidbody rb = player.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
    }

    /// <summary>
    /// Bootstrap 起動時に DontDestroyOnLoad 済みの旧 PersistentAppRoot が残っていれば破棄する。
    /// </summary>
    static void ReconcileDuplicateHosts(GameObject keepRoot)
    {
        if (keepRoot == null)
            return;

        if (!keepRoot.activeSelf)
            keepRoot.SetActive(true);

        PersistentSceneLoadFlow[] hosts = Object.FindObjectsByType<PersistentSceneLoadFlow>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < hosts.Length; i++)
        {
            PersistentSceneLoadFlow flow = hosts[i];
            if (flow == null)
                continue;

            GameObject root = flow.gameObject;
            if (root == keepRoot)
                continue;

            Debug.LogWarning(
                "[PersistentSceneLoadFlow] DontDestroyOnLoad 済みの旧 PersistentAppRoot が残っていました。"
                + " Bootstrap の Single 再読み込みで複製されたため破棄します。",
                root);
            Object.Destroy(root);
        }
    }

    void Awake()
    {
        bootstrapSourceSceneName = gameObject.scene.IsValid() ? gameObject.scene.name : string.Empty;

        ReconcileDuplicateHosts(gameObject);
        DontDestroyOnLoad(gameObject);

        if (!string.IsNullOrEmpty(TitleSceneIntent.ContentScene))
        {
            initialAdditiveSceneName = TitleSceneIntent.ContentScene;
            TitleSceneIntent.Clear();
        }

        if (string.IsNullOrEmpty(initialAdditiveSceneName))
            Debug.LogError(
                "[PersistentSceneLoadFlow] initialAdditiveSceneName が空です。Inspector で設定するか、タイトルから TitleSceneIntent で起動してください。",
                this);

        UiEventSystemUtility.EnsureSingleEventSystem();
        MainCanvasUtility.EnsureActiveAndVisible();
        // 起動直後は HUD の値が未バインドなので、準備が整うまで隠しておく（RunFlow の末尾で出す）。
        GameplayHudRevealController.EnsureExists()?.HideImmediate();
        GameViewFallbackCamera.EnsureExists(transform);
        SceneManager.sceneLoaded += OnAnySceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnAnySceneLoaded;
    }

    static void OnAnySceneLoaded(Scene scene, LoadSceneMode mode) =>
        AudioListenerUtility.EnforceSingleListener();

    void LateUpdate() =>
        AudioListenerUtility.EnforceSingleListenerIfNeeded();

    void OnDisable()
    {
        if (!Application.isPlaying || Time.frameCount <= 1)
            return;

        Debug.LogWarning(
            "[PersistentSceneLoadFlow] PersistentAppRoot が非アクティブになりました。"
            + " scene=" + gameObject.scene.name
            + " activeSelf=" + gameObject.activeSelf
            + " frame=" + Time.frameCount
            + "\n" + System.Environment.StackTrace,
            this);
    }

    void Start()
    {
        // デバッグ用のキー入力は製品/体験版ビルドに含めない。
        // Enter=+10000G, K/L=被弾/即死, B/P/O=状態異常 が製品ビルドで生きていると
        // プレイヤーが誤爆する（特に Enter）。Editor と Development Build のみで動かす。
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (GetComponent<HpDebugKeyInputRuntime>() == null)
            gameObject.AddComponent<HpDebugKeyInputRuntime>();

        if (GetComponent<PlayerStatusAilmentDebugInput>() == null)
            gameObject.AddComponent<PlayerStatusAilmentDebugInput>();
#endif

        if (GetComponent<GameSessionBootstrap>() == null)
            gameObject.AddComponent<GameSessionBootstrap>();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (GetComponent<GameFlowDebugKeyInputRuntime>() == null)
            gameObject.AddComponent<GameFlowDebugKeyInputRuntime>();
#endif

        GameSessionState session = GameSessionState.EnsureExists();
        session.ApplyBootIntentIfAny();

        string resolvedScene = ResolveInitialContentScene(session);
        if (!string.IsNullOrEmpty(resolvedScene))
            initialAdditiveSceneName = resolvedScene;

        // タイトルの「アスレテスト」などから、最初に読むシーンを指定（2026-11-10 テスター用）
        if (!string.IsNullOrEmpty(NextSceneOverride))
        {
            initialAdditiveSceneName = NextSceneOverride;
            NextSceneOverride = null;
        }

#if UNITY_EDITOR
        TryApplyEditorOpenContentSceneOverride();
        EditorSceneDebugMode.TryApplyMinimalSession(session, initialAdditiveSceneName);
#endif

        if (string.IsNullOrEmpty(initialAdditiveSceneName))
        {
            // RunFlow が走らない＝HUD を出す側が居ないので、Awake で隠した分をここで戻す。
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            return;
        }

        StartCoroutine(RunFlow());
    }

    static string ResolveInitialContentScene(GameSessionState session)
    {
        if (session == null || !session.HasActiveSlot)
            return null;

        GameSlotSaveData save = session.ActiveSave;
        if (save == null)
            return "DungeonScene";

        if (!save.HasActiveRun)
            return "DungeonScene";

        if (!string.IsNullOrEmpty(save.run.lastSceneName))
        {
            string savedScene = save.run.lastSceneName.Trim();
            // 旧セーブに残っている廃止シーンは拠点へ読み替える
            if (savedScene == "GateFacilityScene" || savedScene == GameSessionState.LegacyGuildSceneName)
                return GameSessionState.ShopSceneName;
            return savedScene;
        }

        return "DungeonScene";
    }

    IEnumerator RunFlow()
    {
        // Bootstrap の Overlay は非アクティブで置かれているので Instance がまだ無い。
        // 見つけて起こさないと、ここからダンジョンの生成が終わるまでロード画面が出ない。
        SceneLoadOverlay overlay = Overlay ?? SceneLoadOverlay.EnsureExists(transform);
        overlay?.Show("読み込み中…");
        overlay?.SetStats(SceneLoadStatsFormatter.FormatFromActiveSession());
        ForceMenuCursor();
        yield return null;

        // Title → Bootstrap 直後は旧シーンの Fallback / Overlay が消える。Persistent 側を再確保する。
        GameViewFallbackCamera.EnsureExists(transform);
        overlay = Overlay ?? SceneLoadOverlay.EnsureExists(transform) ?? overlay;
        if (overlay != null && !overlay.IsVisible)
            overlay.Show("読み込み中…");

        Scene loaded;

        if (TryResolveLoadedContentScene(bootstrapSourceSceneName, initialAdditiveSceneName, out loaded))
        {
            SceneManager.SetActiveScene(loaded);
            yield return null;
        }
        else
        {
            var op = SceneManager.LoadSceneAsync(initialAdditiveSceneName, LoadSceneMode.Additive);
            if (op == null)
            {
                Debug.LogError(
                    "PersistentSceneLoadFlow: シーン \"" + initialAdditiveSceneName + "\" を読み込めません。Build Settings を確認してください。",
                    this);
                SetStatus("読み込みに失敗しました");
                overlay?.Hide();
                GameplayHudRevealController.EnsureExists()?.ShowImmediate();
                yield break;
            }

            op.allowSceneActivation = false;
            while (op.progress < 0.9f)
            {
                ForceMenuCursor();
                SetProgress(Mathf.Clamp01(op.progress / 0.9f));
                yield return null;
            }

            SetStatus("読み込み中…");
            Scene pending = SceneManager.GetSceneByName(initialAdditiveSceneName);
            if (pending.IsValid())
                UiEventSystemUtility.SuppressDuplicateEventSystemsInSceneBeforeActivation(pending);
            op.allowSceneActivation = true;
            yield return op;

            loaded = SceneManager.GetSceneByName(initialAdditiveSceneName);
            if (!loaded.IsValid())
            {
                SetStatus("読み込みに失敗しました");
                overlay?.Hide();
                GameplayHudRevealController.EnsureExists()?.ShowImmediate();
                yield break;
            }

            SceneManager.SetActiveScene(loaded);
            yield return null;
        }

        overlay?.SetStatus("準備中…");
        yield return null;

        if (IsDungeonContentScene(loaded))
            yield return DungeonRunController.CoWaitForBootstrapInScene(loaded);

        SpawnAndWirePlayer(loaded);
        DungeonRunController.NotifyAllContentSceneReady(loaded);
        GameBgmController.NotifyContentSceneReady(loaded.name);
        CompanionPartyRuntimeManager.EnsureExists();
        RunSaveRuntimeBridge.TryApplyActiveSlotToRuntime();

        // ここが「セーブの中身が実際に ItemBox へ渡った」最初の地点。
        // EASY の巻き戻し先はこれ以降でないと信用できない。
        GameSessionState.Instance?.EnsureFloorEntrySnapshotFromRuntime();

        CompanionBoardHireApplier.TryRestorePartyFromSave();
        CinematicCameraDirector.NotifyTransitionComplete();
        PlayerSpawnUtility.EnsureContentSceneGameCameraReady(loaded);

        GameViewFallbackCamera.ResetLoadHold();
        UiEventSystemUtility.EnsureSingleEventSystem();
        UiCursorPolicy.ApplyForCurrentMode();
        GameViewFallbackCamera.Refresh();

        // 起動経路の起床演出。
        // SceneFlowCoordinator.CoTransition() にしか発火が無く、ショップからの遷移でしか
        // 再生されなかった。ニューゲーム直後とエディタの Play 直起動はこちらを通る。
        // 条件を満たさないシーン・深度では即座に返るので、他の起動に影響しない。
        //
        // ロード画面はここより前で閉じないこと。この経路には遷移フェードの暗幕が無いので、
        // 先に閉じると演出カメラが構えるまでの数フレーム、素のゲームプレイカメラが丸見えになる。
        // 閉じるのは演出側（Wide の絵が出来上がった同フレーム）。
        // 演出が走らない起動では下の Hide() がそのまま効くので、体感は従来どおり。
        yield return DungeonWakeUpSequence.CoPlayIfPending();

        // 同じ理由でポータル登場演出もここに置く。
        // エディタから2層目以降を直接 Play したときも登場が見えるようにするため。
        yield return DungeonPortalArrivalSequence.CoPlayIfPending();

        // 演出が走らなかった／演出側が閉じなかった場合の保険。
        overlay?.Hide();

        // 起床演出まで終わってから HUD を寄せて出す。
        GameplayHudRevealController.EnsureExists()?.RequestRevealWhenReady();
    }

    static bool IsDungeonContentScene(Scene scene) =>
        scene.IsValid() && scene.name == "DungeonScene";

    /// <summary>
    /// 既に開いているコンテンツシーンを解決する。
    /// エディタで PersistentBootstrap + tutorialScene を同時に開いて Play した場合も拾う。
    /// </summary>
    static bool TryResolveLoadedContentScene(string bootstrapSourceSceneName, string preferredSceneName, out Scene contentScene)
    {
        contentScene = default;

        if (!string.IsNullOrEmpty(preferredSceneName))
        {
            Scene preferred = SceneManager.GetSceneByName(preferredSceneName);
            if (preferred.IsValid() && preferred.isLoaded
                && !EditorSceneDebugMode.IsInfrastructureScene(preferred))
            {
                contentScene = preferred;
                return true;
            }

#if UNITY_EDITOR
            if (Application.isPlaying
                && TryFindEditorOpenContentScene(bootstrapSourceSceneName, out contentScene))
                return true;
#endif

            // 指定シーンが未ロードのとき、別シーン（例: エディタで DungeonScene も開いている）を誤って拾わない。
            return false;
        }

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene candidate = SceneManager.GetSceneAt(i);
            if (!candidate.IsValid() || !candidate.isLoaded)
                continue;
            if (IsSameBootstrapSourceScene(candidate, bootstrapSourceSceneName))
                continue;
            if (EditorSceneDebugMode.IsInfrastructureScene(candidate))
                continue;

            contentScene = candidate;
            return true;
        }

        return false;
    }

    static bool IsSameBootstrapSourceScene(Scene candidate, string bootstrapSourceSceneName) =>
        !string.IsNullOrEmpty(bootstrapSourceSceneName) && candidate.name == bootstrapSourceSceneName;

    static void ForceMenuCursor() =>
        UiCursorPolicy.ApplyKeyboardMouseCursor(menuMode: true);

    void SpawnAndWirePlayer(Scene contentScene)
    {
        if (!contentScene.IsValid())
        {
            Debug.LogError("PersistentSceneLoadFlow: アクティブなコンテンツシーンが無効です。");
            return;
        }

        GameObject placed = GameObject.FindGameObjectWithTag("Player");
        if (placed != null)
        {
            WireSpawnedPlayer(placed, contentScene);
            return;
        }

        Transform spawnTf = PlayerSpawnUtility.FindSpawnTransform(contentScene);
        Vector3 spawnPos = spawnTf != null ? spawnTf.position : Vector3.up * 0.1f;
        Quaternion spawnRot = spawnTf != null ? spawnTf.rotation : Quaternion.identity;
        float? pendingYaw = null;

        foreach (DungeonRunController controller in FindDungeonControllersInScene(contentScene))
        {
            if (controller != null && controller.TryGetPendingPlayerSpawn(out Vector3 pendingPos, out pendingYaw))
            {
                spawnPos = pendingPos;
                spawnRot = pendingYaw.HasValue
                    ? Quaternion.Euler(0f, pendingYaw.Value, 0f)
                    : spawnRot;
                break;
            }
        }

#if UNITY_EDITOR
        if (spawnTf == null && EditorSceneDebugMode.IsActive)
        {
            Transform debugSpawn = TryCreateEditorDebugSpawn(contentScene);
            if (debugSpawn != null)
            {
                spawnTf = debugSpawn;
                if (pendingYaw == null)
                {
                    spawnPos = debugSpawn.position;
                    spawnRot = debugSpawn.rotation;
                }
            }
        }
#endif

        if (spawnTf == null && pendingYaw == null)
        {
            Debug.LogWarning(
                "PersistentSceneLoadFlow: スポーン点がありません。PlayerSpawnPoint コンポーネント、または Hub_PlayerSpawn 等の名前のオブジェクトをコンテンツシーンに置いてください。",
                this);
            return;
        }

        GameObject prefab = ResolvePlayerSpawnPrefab();
        if (prefab == null)
        {
            Debug.LogError(
                "PersistentSceneLoadFlow: Player プレハブが未設定です。"
                + " PersistentSceneLoadFlow.playerSpawnPrefab または Global_Systems の GameManager.playerPrefab を設定し、"
                + " GameManager オブジェクトが Active にしてください。",
                this);
            return;
        }

        GameObject player = Instantiate(prefab, spawnPos, spawnRot);
        player.name = prefab.name;
        EnsurePlayerColliderExists(player);
        EnsurePlayerDeathAnimationReceiver(player);

        Scene persistentScene = gameObject.scene;
        if (persistentScene.IsValid())
            SceneManager.MoveGameObjectToScene(player, persistentScene);

        WireSpawnedPlayer(player, contentScene);
        string spawnLabel = spawnTf != null ? spawnTf.name : "pending dungeon spawn";
        Debug.Log("[PersistentSceneLoadFlow] Player spawned at " + spawnLabel + " in " + contentScene.name, this);
    }

    static IEnumerable<DungeonRunController> FindDungeonControllersInScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            yield break;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null)
                continue;

            DungeonRunController[] controllers = roots[i].GetComponentsInChildren<DungeonRunController>(true);
            for (int j = 0; j < controllers.Length; j++)
            {
                if (controllers[j] != null)
                    yield return controllers[j];
            }
        }
    }

    void WireSpawnedPlayer(GameObject player, Scene contentScene)
    {
        if (player == null)
            return;

        EnsurePlayerDeathAnimationReceiver(player);
        WarmupPlayerLocomotion(player);
        PlayerSpawnUtility.BindPlayerToCameraInScene(contentScene, player.transform);
        RebindPlayerUi(player);

        if (NPCInterview.instance != null)
            NPCInterview.instance.playerToHide = player;

        if (PlayerDeathDungeonReturn.Instance != null)
            PlayerDeathDungeonReturn.Instance.BindPlayer(player);
    }

    static void RebindPlayerUi(GameObject player)
    {
        foreach (PlayerInteractionController interaction in player.GetComponentsInChildren<PlayerInteractionController>(true))
            interaction.EnsureListUiBound(logWarnings: false);

        foreach (CombatCrosshairUI crosshair in player.GetComponentsInChildren<CombatCrosshairUI>(true))
        {
            crosshair.EnsureHud();
            if (crosshair.enabled)
                crosshair.RefreshLayoutAfterResolve();
        }
    }

    GameObject ResolvePlayerSpawnPrefab()
    {
        if (playerSpawnPrefab != null)
            return playerSpawnPrefab;

        GameManager gm = ResolveGameManager();
        if (gm != null && gm.playerPrefab != null)
            return gm.playerPrefab;

        return null;
    }

    static GameManager ResolveGameManager()
    {
        if (GameManager.instance != null)
            return GameManager.instance;

        GameManager[] managers = Object.FindObjectsByType<GameManager>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < managers.Length; i++)
        {
            GameManager gm = managers[i];
            if (gm == null)
                continue;

            if (!gm.gameObject.activeInHierarchy)
                gm.gameObject.SetActive(true);

            return gm;
        }

        return null;
    }

    static void EnsurePlayerColliderExists(GameObject player)
    {
        if (player == null)
            return;

        if (player.GetComponentInChildren<CharacterController>(true) != null)
            return;

        if (player.GetComponentInChildren<Collider>(true) != null)
            return;

        var capsule = player.AddComponent<CapsuleCollider>();
        capsule.height = 1.8f;
        capsule.radius = 0.3f;
        capsule.center = new Vector3(0f, 0.9f, 0f);
        Debug.LogWarning("PersistentSceneLoadFlow: プレイヤーにColliderが無かったため CapsuleCollider を自動追加しました。");
    }

    static void WarmupPlayerLocomotion(GameObject player)
    {
        if (player == null)
            return;

        PlayerSpawnUtility.SnapCharacterControllerToGround(player.transform);

        PlayerKnockbackController knockback = player.GetComponent<PlayerKnockbackController>();
        if (knockback != null)
            knockback.ResetForSpawn();

        SimplePlayerController locomotion = player.GetComponent<SimplePlayerController>();
        if (locomotion != null)
            locomotion.ResetGroundContactStateForSpawn();
    }

    static void EnsurePlayerDeathAnimationReceiver(GameObject player)
    {
        if (player == null)
            return;

        Health health = player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
        GameObject host = health != null ? health.gameObject : player;
        if (host.GetComponent<PlayerDeathAnimationOnHealthZero>() != null)
            return;

        host.AddComponent<PlayerDeathAnimationOnHealthZero>();
    }

    void SetStatus(string msg) => Overlay?.SetStatus(msg);

    void SetProgress(float normalized) => Overlay?.SetProgress(normalized);

#if UNITY_EDITOR
    void TryApplyEditorOpenContentSceneOverride()
    {
        if (!editorPreferAlreadyOpenContentScene && !EditorSceneDebugMode.IsEnabled)
            return;

        if (!TryFindEditorOpenContentScene(bootstrapSourceSceneName, out Scene openContent))
            return;

        if (openContent.name == initialAdditiveSceneName)
            return;

        Debug.Log(
            "[PersistentSceneLoadFlow] Editor: 既に開いている '" + openContent.name
            + "' を使用します（'" + initialAdditiveSceneName + "' の Additive 読み込みをスキップ）。",
            this);
        initialAdditiveSceneName = openContent.name;
    }

    /// <summary>
    /// エディタで Bootstrap + コンテンツを同時に開いて Play したときの解決。
    /// DontDestroyOnLoad 後も Bootstrap シーン名でインフラを除外する。
    /// </summary>
    static bool TryFindEditorOpenContentScene(string bootstrapSourceSceneName, out Scene contentScene)
    {
        contentScene = default;
        if (SceneManager.sceneCount <= 1)
            return false;

        Scene active = SceneManager.GetActiveScene();
        Scene firstCandidate = default;
        int contentCount = 0;

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene candidate = SceneManager.GetSceneAt(i);
            if (!candidate.IsValid() || !candidate.isLoaded)
                continue;
            if (IsSameBootstrapSourceScene(candidate, bootstrapSourceSceneName))
                continue;
            if (EditorSceneDebugMode.IsInfrastructureScene(candidate))
                continue;

            firstCandidate = candidate;
            contentCount++;
        }

        if (contentCount == 0)
            return false;

        if (contentCount == 1)
        {
            contentScene = firstCandidate;
            return true;
        }

        if (active.IsValid()
            && active.isLoaded
            && !IsSameBootstrapSourceScene(active, bootstrapSourceSceneName)
            && !EditorSceneDebugMode.IsInfrastructureScene(active))
        {
            contentScene = active;
            return true;
        }

        contentScene = firstCandidate;
        return true;
    }

    static Transform TryCreateEditorDebugSpawn(Scene contentScene)
    {
        if (!contentScene.IsValid() || !contentScene.isLoaded)
            return null;

        Vector3 position = Vector3.up;
        ThirdPersonFollowCamera follow = PlayerSpawnUtility.FindThirdPersonFollowCameraInScene(contentScene);
        if (follow != null)
        {
            Transform camTf = follow.transform;
            position = camTf.position + camTf.forward * -4f + Vector3.up * 0.5f;
        }
        else if (Physics.Raycast(Vector3.up * 50f, Vector3.down, out RaycastHit hit, 120f, ~0, QueryTriggerInteraction.Ignore))
        {
            position = hit.point + Vector3.up * 0.05f;
        }

        var spawnGo = new GameObject("EditorDebug_PlayerSpawn");
        spawnGo.transform.SetPositionAndRotation(position, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(spawnGo, contentScene);

        Debug.Log(
            "[EditorSceneDebugMode] スポーン点が無いため一時スポーン '" + spawnGo.name
            + "' を " + contentScene.name + " に配置しました。",
            spawnGo);
        return spawnGo.transform;
    }
#endif
}
