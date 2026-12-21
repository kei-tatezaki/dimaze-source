using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Persistent ルートで動かす。コンテンツシーンを Additive 入れ替えし、
/// プレイヤー本体は Persistent に残したままスポーン点へ移す。
/// </summary>
[DefaultExecutionOrder(-430)]
public class SceneFlowCoordinator : MonoBehaviour
{
    public static SceneFlowCoordinator Instance { get; private set; }

    /// <summary>
    /// 実行時だけ存在するワールドUIの親。コンテンツシーンの子にするとエディタの保存まわりでアサートが出ることがあるため Persistent 配下に置く。
    /// </summary>
    public static Transform RuntimeWorldUiParent => Instance != null ? Instance.transform : null;

    bool _busy;
    float _busySince;

    /// <summary>この秒数を超えて遷移中のままなら、コルーチンが死んだとみなす。</summary>
    const float BusyWatchdogSeconds = 180f;

    [Header("遷移演出")]
    [SerializeField] bool useScreenFadeOnTransition = true;
    [SerializeField] SceneTransitionScreenFade screenFade;

    [Header("シーンの後始末")]
    [Tooltip("ON: 遷移が終わったら旧コンテンツシーンをアンロードする（既定）。"
        + " OFF: ルートを非アクティブにするだけで読み込んだまま残す。"
        + " 残すと訪れたシーンが積み上がり、FindObjectsInactive.Include 系が向こうのシーンの"
        + " オブジェクトを拾うようになる。")]
    [SerializeField] bool unloadPreviousContentScene = true;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            GameObject staleRoot = Instance.gameObject;
            if (staleRoot != gameObject)
            {
                Debug.LogWarning(
                    "[SceneFlowCoordinator] 旧 SceneFlowCoordinator の PersistentAppRoot を破棄します。"
                    + " staleScene=" + staleRoot.scene.name
                    + " staleActive=" + staleRoot.activeSelf
                    + " keepScene=" + gameObject.scene.name
                    + " keepActive=" + gameObject.activeSelf,
                    staleRoot);
                Destroy(staleRoot);
            }
        }

        if (!gameObject.activeSelf)
            gameObject.SetActive(true);

        Instance = this;
        EnsureScreenFade();
        SceneLoadOverlay.EnsureExists(transform);
        GameViewFallbackCamera.EnsureExists(transform);
    }

    /// <summary>
    /// 非アクティブな複製を避け、コルーチンを開始できる SceneFlowCoordinator を返す。
    /// </summary>
    public static SceneFlowCoordinator ResolveActive()
    {
        if (Instance != null && Instance.isActiveAndEnabled)
            return Instance;

        SceneFlowCoordinator[] coordinators = Object.FindObjectsByType<SceneFlowCoordinator>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        SceneFlowCoordinator best = null;
        int bestScore = int.MinValue;
        for (int i = 0; i < coordinators.Length; i++)
        {
            SceneFlowCoordinator coordinator = coordinators[i];
            if (coordinator == null)
                continue;

            int score = 0;
            if (coordinator.isActiveAndEnabled)
                score += 200;
            else if (coordinator.gameObject.activeSelf)
                score += 80;

            GameObject root = coordinator.transform.root.gameObject;
            if (root.activeInHierarchy)
                score += 120;
            else if (root.activeSelf)
                score += 40;

            if (coordinator.GetComponent<PersistentSceneLoadFlow>() != null)
                score += 30;

            if (score <= bestScore)
                continue;

            bestScore = score;
            best = coordinator;
        }

        if (best != null)
        {
            GameObject root = best.transform.root.gameObject;
            if (!root.activeSelf)
                root.SetActive(true);
            Instance = best;
        }

        return best != null && best.isActiveAndEnabled ? best : null;
    }

    public static bool IsTransitionActive => Instance != null && Instance._busy;

    /// <summary>
    /// 遷移中フラグ。切り替わりを <see cref="UiPanelBlockState"/> に流すため、代入は必ずこれ経由で行う。
    /// （メニューポーズがロード中に timeScale=0 を掛けたままにならないようにするため）
    /// </summary>
    bool Busy
    {
        get => _busy;
        set
        {
            if (_busy == value)
                return;

            _busy = value;
            if (value)
                _busySince = Time.unscaledTime;
            UiPanelBlockState.NotifyLoadingChanged();
        }
    }

    void EnsureScreenFade()
    {
        if (screenFade == null)
            screenFade = GetComponent<SceneTransitionScreenFade>();

        if (screenFade == null)
            screenFade = gameObject.AddComponent<SceneTransitionScreenFade>();
    }

    IEnumerator CoRevealScreen(bool includePlannedFadeIn)
    {
        EnsureScreenFade();
        if (screenFade == null)
            yield break;

        if (includePlannedFadeIn)
            yield return screenFade.CoFadeIn();
        else
            yield return screenFade.CoFadeInIfOpaque();
    }

    SceneLoadOverlay ResolveLoadOverlay() =>
        SceneLoadOverlay.Instance != null
            ? SceneLoadOverlay.Instance
            : SceneLoadOverlay.EnsureExists(transform);

    void ShowLoadOverlay(string status = "読み込み中…")
    {
        SceneLoadOverlay overlay = ResolveLoadOverlay();
        overlay?.Show(status);
        overlay?.SetStats(SceneLoadStatsFormatter.FormatFromActiveSession());
    }

    void HideLoadOverlay()
    {
        SceneLoadOverlay overlay = ResolveLoadOverlay();
        overlay?.Hide();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        ReleaseBusyGuard("破棄");
    }

    /// <summary>
    /// 遷移コルーチンの途中でこのオブジェクトが無効化・破棄されると
    /// <see cref="Busy"/> = false に到達しない。立ちっぱなしになると
    /// <see cref="RequestGoToScene"/> / <see cref="CoGoToScene"/> が以後すべて
    /// 黙って無視され、拠点へも次の層へも二度と移動できなくなる。
    /// </summary>
    void OnDisable()
    {
        ReleaseBusyGuard("無効化");
    }

    void ReleaseBusyGuard(string cause)
    {
        if (!_busy)
            return;

        Debug.LogWarning(
            $"[{nameof(SceneFlowCoordinator)}] 遷移中に{cause}されました。"
            + " Busy を解除して次の遷移を通せるようにします。",
            this);
        Busy = false;
    }

    /// <summary>
    /// 例外などでコルーチンが死んだ場合の最後の保険。
    /// Busy が異常に長く立ち続けているなら、遷移そのものが破綻しているので解除する。
    /// 解除しないと以後どこへも行けず、タイトルへ戻る以外に手が無くなる。
    /// </summary>
    void Update()
    {
        if (!_busy)
            return;

        if (Time.unscaledTime - _busySince < BusyWatchdogSeconds)
            return;

        Debug.LogError(
            $"[{nameof(SceneFlowCoordinator)}] シーン遷移が {BusyWatchdogSeconds:F0} 秒を超えました。"
            + " 遷移コルーチンが死んだものとみなして Busy を解除します。",
            this);
        Busy = false;
    }

    /// <summary> Build Settings のシーン名（拡張子なし） </summary>
    public void RequestGoToScene(string targetSceneName, bool useScreenFade = true)
    {
        if (_busy || string.IsNullOrEmpty(targetSceneName)) return;
        StartCoroutine(CoTransition(targetSceneName, useScreenFade));
    }

    /// <summary> コルーチンからyieldで待てるシーン遷移（死亡フェード後のダンジョン戻りなど） </summary>
    public IEnumerator CoGoToScene(string targetSceneName, bool useScreenFade = true)
    {
        if (_busy || string.IsNullOrEmpty(targetSceneName))
            yield break;
        yield return CoTransition(targetSceneName, useScreenFade);
    }

    IEnumerator CoTransition(string targetSceneName, bool useScreenFade = true)
    {
        Busy = true;
        var fromScene = SceneManager.GetActiveScene();
        // Scene 構造体はアンロードすると name が空になる。遷移元の判定は後段（層上昇演出など）で
        // 必要になるので、まだ生きているこの時点で文字列に控える。
        string fromSceneName = fromScene.IsValid() ? fromScene.name : string.Empty;
        // 同一シーン名への「遷移」（実体は何もしない）の前に Clear すると、F でボス入室した直後に
        // PlayerDeathDungeonReturn が同シーンへ戻すだけのときに RegisterPreferredSpawn が消えて入口スポーンに落ちる。
        if (fromScene.IsValid() && fromScene.name == targetSceneName)
        {
            Busy = false;
            yield break;
        }

        // シーンを畳む前に必ず保存する。
        //
        // ここが最後のチャンス。この先でコンテンツシーンをアンロードすると、
        // インベントリや仲間などランタイム側にしか無い状態が消え、
        // RunSaveRuntimeBridge が拾えるものが無くなる。
        // 遷移は「取り返しのつかない節目」なので flush 込みで書く。
        GameSessionState.Instance?.FlushActiveSlot();

        UiPanelStack.ResetForSceneTransition();
        BloodSplatManager.TryClearAll();

        EnsureScreenFade();
        bool shouldFade = useScreenFade && useScreenFadeOnTransition && screenFade != null;
        if (shouldFade)
            yield return screenFade.CoFadeOut();
        else if (screenFade != null && screenFade.IsOpaque)
            yield return null;

        // 遷移先の準備が整うまで HUD を隠す。整い次第、末尾で横（＋上下）から寄せてフェードインする。
        // 暗転しきってから隠すこと。明るい画面で消すと HUD だけ先に消えたように見える。
        GameplayHudRevealController.EnsureExists()?.HideImmediate();

        SceneLoadOverlay existingOverlay = ResolveLoadOverlay();
        if (existingOverlay != null && existingOverlay.IsVisible)
            existingOverlay.SetStatus("読み込み中…");
        else
            ShowLoadOverlay("読み込み中…");
        yield return null;

        // ドア入室で Register した優先スポーンは static のまま残る。実際に別シーンへ切り替えるときだけ消す。
        PlayerSpawnUtility.ClearPreferredSpawn();

        var player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            Debug.LogError("SceneFlowCoordinator: Tag「Player」のオブジェクトがありません。");
            HideLoadOverlay();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            yield return CoRevealScreen(shouldFade);
            Busy = false;
            yield break;
        }

        Scene toScene;
        if (SceneManager.GetSceneByName(targetSceneName).isLoaded)
        {
            toScene = SceneManager.GetSceneByName(targetSceneName);
            SetContentSceneRootsActive(toScene, true);
        }
        else
        {
            var op = SceneManager.LoadSceneAsync(targetSceneName, LoadSceneMode.Additive);
            if (op == null)
            {
                Debug.LogError("SceneFlowCoordinator: シーン \"" + targetSceneName + "\" を読み込めません。Build Settings を確認してください。");
                HideLoadOverlay();
                GameplayHudRevealController.EnsureExists()?.ShowImmediate();
                yield return CoRevealScreen(shouldFade);
                Busy = false;
                yield break;
            }

            op.allowSceneActivation = false;
            while (op.progress < 0.9f)
            {
                ResolveLoadOverlay()?.SetProgress(Mathf.Clamp01(op.progress / 0.9f));
                yield return null;
            }

            ResolveLoadOverlay()?.SetStatus("読み込み中…");
            Scene pending = SceneManager.GetSceneByName(targetSceneName);
            if (pending.IsValid())
                UiEventSystemUtility.SuppressDuplicateEventSystemsInSceneBeforeActivation(pending);

            op.allowSceneActivation = true;
            yield return op;
            toScene = SceneManager.GetSceneByName(targetSceneName);
        }

        if (!toScene.IsValid() || !toScene.isLoaded)
        {
            HideLoadOverlay();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            yield return CoRevealScreen(shouldFade);
            Busy = false;
            yield break;
        }

        ResolveLoadOverlay()?.SetStatus("準備中…");
        yield return null;

        var spawnTf = PlayerSpawnUtility.FindSpawnTransform(toScene);
        if (spawnTf == null)
            Debug.LogWarning("SceneFlowCoordinator: 移動先にスポーン点がありません。原点のまま移動します。");

        bool deferDungeonSpawn = DungeonRunController.AnyDeferringPlayerSpawn(toScene);
        if (spawnTf != null && !deferDungeonSpawn)
            player.transform.SetPositionAndRotation(spawnTf.position, spawnTf.rotation);
        else if (spawnTf == null && !deferDungeonSpawn)
            player.transform.position = Vector3.up * 0.1f;

        PlayerSpawnUtility.SnapCharacterControllerToGround(player.transform);
        PlayerKnockbackController knockback = player.GetComponent<PlayerKnockbackController>();
        if (knockback != null)
            knockback.ResetForSpawn();
        SimplePlayerController locomotion = player.GetComponent<SimplePlayerController>();
        if (locomotion != null)
            locomotion.ResetGroundContactStateForSpawn();

        // プレイヤーを followTarget にしている NPC は元シーンアンロードで消えるため先に移す（未採用 NPC は followTarget がプレイヤーでないので動かない）
        MoveFollowersRootFromSceneToScene(player.transform, fromScene, toScene);

        // Additive でギルド等を再読みするとシーン配置の同名 NPC が再度生成される。Persistent に載せた採用モデルと二重になるので除去する。
        RemoveDuplicateScenePlacedBuddyIfNeeded(toScene);
        DedupeFollowerBuddyRootsFollowingPlayer(toScene, player.transform);
        CullDuplicateHiredBuddyRootsGlobally(player.transform);
        CullDuplicateCompanionRootsByBondVitality();
        if (PersistentCompanionManager.Instance != null)
            PersistentCompanionManager.Instance.EnsureSingleRuntimeCompanionChild();

        Physics.SyncTransforms();

        PlayerSpawnUtility.BindPlayerToCameraInScene(toScene, player.transform);

        if (NPCInterview.instance != null)
            NPCInterview.instance.playerToHide = player;

        if (PlayerDeathDungeonReturn.Instance != null)
            PlayerDeathDungeonReturn.Instance.BindPlayer(player);

        PersistContinueLocation(toScene.name, spawnTf);

        SceneManager.SetActiveScene(toScene);

        if (PersistentCompanionManager.Instance != null)
            PersistentCompanionManager.Instance.ApplyCompanionFollowPolicy(toScene);

        // 旧コンテンツシーンの後始末。既定はアンロード。
        // 残したままだと訪れたシーンが積み上がり、非アクティブなだけで存在はしているので
        // FindObjectsInactive.Include 系が向こうのシーンのオブジェクトを拾ってしまう。
        if (fromScene.IsValid() && fromScene.isLoaded && fromScene.name != targetSceneName)
        {
            if (unloadPreviousContentScene && CanUnloadContentScene(fromScene, player))
            {
                AsyncOperation unloadFrom = SceneManager.UnloadSceneAsync(fromScene);
                if (unloadFrom != null)
                    yield return unloadFrom;

                // アンロードしただけではアセットは解放されない。フェード中にまとめて回収する。
                yield return Resources.UnloadUnusedAssets();
            }
            else
            {
                SetContentSceneRootsActive(fromScene, false);
            }
        }

        DungeonRunController.TryRegeneratePendingDungeonScene(toScene);

        // 旧シーンを非表示にしたあと再バインド（Camera.main が遷移先を指す状態で確実に接続）
        yield return DungeonRunController.CoWaitForBootstrapInScene(toScene);
        DungeonRunController.NotifyAllContentSceneReady(toScene);
        GameBgmController.NotifyContentSceneReady(toScene.name);

        GameObject playerAfterBootstrap = GameObject.FindGameObjectWithTag("Player");
        if (playerAfterBootstrap != null)
        {
            PlayerSpawnUtility.SnapCharacterControllerToGround(playerAfterBootstrap.transform);
            PlayerSpawnUtility.BindPlayerToCameraInScene(toScene, playerAfterBootstrap.transform);
        }

        RunSaveRuntimeBridge.TryApplyActiveSlotToRuntime();

        // ここが「セーブの中身が実際に ItemBox へ渡った」最初の地点。
        // EASY の巻き戻し先はこれ以降でないと信用できない。
        GameSessionState.Instance?.EnsureFloorEntrySnapshotFromRuntime();

        CinematicCameraDirector.NotifyTransitionComplete();

        bool freezeForPresentation = SceneLoadOverlay.Instance != null && SceneLoadOverlay.Instance.IsVisible;
        if (freezeForPresentation)
            WorldSimulationPause.EnterTimeFreeze();

        try
        {
            // 層上昇演出。ロード画面はこの中で（演出の絵が出来上がった同フレームに）閉じられる。
            // ここで先に HideLoadOverlay() すると、演出キャンバスが組み上がるまでの数フレーム
            // 素の画面が見えてしまうので閉じない。
            // fromScene はここまでにアンロード済みのことがあり .name が空になる。控えた文字列を使う。
            yield return ShopToDungeonLayerAscentTransition.CoPlayIfPending(this, fromSceneName, toScene.name);
        }
        finally
        {
            if (freezeForPresentation)
                WorldSimulationPause.ExitTimeFreeze();
        }

        // 1層に降り立ったときの起床演出。
        // 画面が暗いうちに姿勢とカメラを作り、演出側が自前で明転する。
        // 条件を満たさないシーン・深度では即座に返るので、ここに置いても他の遷移に影響しない。
        //
        // ロード画面はここより前で閉じないこと。閉じてしまうと、演出カメラが
        // Wide の姿勢を取るまでの数フレーム、まだ準備できていないゲームプレイカメラの絵が見える。
        // 閉じるのは演出側（絵が出来上がった同フレーム）。
        yield return DungeonWakeUpSequence.CoPlayIfPending();

        // 2層目以降に降り立ったときのポータル登場演出。
        // 起床演出と住み分けているので（あちらは1層のみ）、両方が走ることはない。
        // ロード画面を閉じるタイミングの事情も起床演出と同じ＝演出側が自分で閉じて明転する。
        yield return DungeonPortalArrivalSequence.CoPlayIfPending();

        // 演出が走らなかった／演出側が閉じなかった場合の保険。
        HideLoadOverlay();

        yield return CoRevealScreen(shouldFade);

        // 明転しきってから HUD を寄せて出す（内部でも準備完了をもう一度確認する）。
        GameplayHudRevealController.EnsureExists()?.RequestRevealWhenReady();
        Busy = false;
    }

    /// <summary>
    /// 現在アクティブな Additive コンテンツシーンをアンロード→同名で再読み込みし、
    /// <see cref="PlayerSpawnUtility.FindSpawnTransform"/> でプレイヤーを置き直す（ボス撃破後のダンジョンやり直し用）。
    /// </summary>
    public void RequestReloadActiveContentScene()
    {
        if (_busy)
            return;
        StartCoroutine(CoReloadActiveContentScene());
    }

    /// <summary>
    /// ビルド設定の指定インデックスのシーンを <see cref="LoadSceneMode.Single"/> で読み直す。
    /// Persistent ブートストラップと Additive コンテンツをまとめて破棄し、起動直後と同じ初期化に戻す。
    /// </summary>
    public void RequestFullGameRestartFromBuildIndex(int buildIndex = 0)
    {
        PersistentSceneLoadFlow.TearDownAllGameplayHosts();
        PlayerSpawnUtility.ClearPreferredSpawn();
        BloodSplatManager.TryClearAll();
        if (buildIndex < 0 || buildIndex >= SceneManager.sceneCountInBuildSettings)
        {
            Debug.LogError($"SceneFlowCoordinator: 無効な buildIndex={buildIndex}（sceneCountInBuildSettings={SceneManager.sceneCountInBuildSettings}）", this);
            return;
        }

        SceneManager.LoadScene(buildIndex, LoadSceneMode.Single);
    }

    /// <summary>
    /// ビルド設定に登録されたシーン名（拡張子なし）を <see cref="LoadSceneMode.Single"/> で読み直す。
    /// インデックスより順序に依存しない（TGS_PersistentBootstrap 等の指定に向く）。
    /// </summary>
    public void RequestFullGameRestartFromSceneName(string sceneName)
    {
        GameSessionState.Instance?.FlushActiveSlot();
        PersistentSceneLoadFlow.TearDownAllGameplayHosts();
        PlayerSpawnUtility.ClearPreferredSpawn();
        BloodSplatManager.TryClearAll();
        if (string.IsNullOrEmpty(sceneName))
        {
            Debug.LogError("SceneFlowCoordinator: sceneName が空です。", this);
            return;
        }

        SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
    }

    /// <summary><see cref="RequestReloadActiveContentScene"/> のコルーチン版。</summary>
    public IEnumerator CoReloadActiveContentScene()
    {
        if (_busy)
            yield break;
        Busy = true;

        EnsureScreenFade();
        bool shouldFade = useScreenFadeOnTransition && screenFade != null;
        if (shouldFade)
            yield return screenFade.CoFadeOut();

        GameplayHudRevealController.EnsureExists()?.HideImmediate();

        Scene content = SceneManager.GetActiveScene();
        // ボス撃破ハンドラ以外から CoReload が呼ばれた場合の保険（二重クリアは無害）
        PlayerSpawnUtility.ClearPreferredSpawn();
        if (!content.IsValid() || !content.isLoaded)
        {
            if (shouldFade)
                yield return screenFade.CoFadeIn();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            Busy = false;
            yield break;
        }

        if (content == gameObject.scene)
        {
            Debug.LogWarning(
                "SceneFlowCoordinator: アクティブシーンが Persistent のままです。ダンジョン等のコンテンツをアクティブにしてから再読み込みしてください。",
                this);
            if (shouldFade)
                yield return screenFade.CoFadeIn();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            Busy = false;
            yield break;
        }

        string sceneName = content.name;
        GameObject player = GameObject.FindGameObjectWithTag("Player");

        AsyncOperation unload = SceneManager.UnloadSceneAsync(content);
        if (unload != null)
            yield return unload;

        AsyncOperation load = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
        if (load == null)
        {
            Debug.LogError($"SceneFlowCoordinator: シーンの再読み込みに失敗しました: \"{sceneName}\"", this);
            if (shouldFade)
                yield return screenFade.CoFadeIn();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            Busy = false;
            yield break;
        }

        yield return load;

        Scene newScene = SceneManager.GetSceneByName(sceneName);
        if (!newScene.IsValid() || !newScene.isLoaded)
        {
            Debug.LogError($"SceneFlowCoordinator: 再読み込み後にシーンが無効です: \"{sceneName}\"", this);
            if (shouldFade)
                yield return screenFade.CoFadeIn();
            GameplayHudRevealController.EnsureExists()?.ShowImmediate();
            Busy = false;
            yield break;
        }

        SceneManager.SetActiveScene(newScene);
        RemoveDuplicateScenePlacedBuddyIfNeeded(newScene);
        if (player != null)
        {
            DedupeFollowerBuddyRootsFollowingPlayer(newScene, player.transform);
            CullDuplicateHiredBuddyRootsGlobally(player.transform);
            CullDuplicateCompanionRootsByBondVitality();
            if (PersistentCompanionManager.Instance != null)
                PersistentCompanionManager.Instance.EnsureSingleRuntimeCompanionChild();

            Transform spawnTf = PlayerSpawnUtility.FindSpawnTransform(newScene);
            bool deferDungeonSpawn = DungeonRunController.AnyDeferringPlayerSpawn(newScene);
            if (spawnTf != null && !deferDungeonSpawn)
                player.transform.SetPositionAndRotation(spawnTf.position, spawnTf.rotation);
            else if (spawnTf == null && !deferDungeonSpawn)
                Debug.LogWarning($"SceneFlowCoordinator: 再読込先にスポーン点がありません（{sceneName}）。位置は維持します。", this);

            Physics.SyncTransforms();
            PlayerSpawnUtility.BindPlayerToCameraInScene(newScene, player.transform);
            DungeonRunController.NotifyAllContentSceneReady(newScene);
            if (NPCInterview.instance != null)
                NPCInterview.instance.playerToHide = player;
            if (PlayerDeathDungeonReturn.Instance != null)
                PlayerDeathDungeonReturn.Instance.BindPlayer(player);
        }

        GameBgmController.NotifyContentSceneReady(newScene.name);

        if (PersistentCompanionManager.Instance != null)
            PersistentCompanionManager.Instance.ApplyCompanionFollowPolicy(newScene);

        if (shouldFade)
            yield return screenFade.CoFadeIn();

        GameplayHudRevealController.EnsureExists()?.RequestRevealWhenReady();

        Busy = false;
    }

    /// <summary>
    /// コンテンツシーンとして安全にアンロードできるか。
    /// Persistent（この Coordinator が乗っているシーン）と、プレイヤー本体が居るシーンは落とさない。
    /// </summary>
    bool CanUnloadContentScene(Scene scene, GameObject player)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return false;

        if (scene == gameObject.scene)
        {
            Debug.LogWarning(
                "SceneFlowCoordinator: 遷移元が Persistent シーンだったためアンロードを見送りました。",
                this);
            return false;
        }

        if (player != null && player.scene == scene)
        {
            Debug.LogWarning(
                "SceneFlowCoordinator: プレイヤーが遷移元シーン \"" + scene.name + "\" に居るためアンロードを見送りました。"
                + " プレイヤーは Persistent 側に置いてください。",
                this);
            return false;
        }

        return true;
    }

    static void SetContentSceneRootsActive(Scene scene, bool active)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] != null)
                roots[i].SetActive(active);
        }
    }

    static void PersistContinueLocation(string sceneName, Transform spawnTf)
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null)
            return;

        session.SyncContinueLocation(sceneName, PlayerSpawnUtility.GetSpawnId(spawnTf));
        session.FlushActiveSlot();
    }

    /// <summary> followTarget がプレイヤーの Follower ルートを from から to へ（採用時に付いた追従のみ想定） </summary>
    static void MoveFollowersRootFromSceneToScene(Transform playerTf, Scene fromScene, Scene toScene)
    {
        if (playerTf == null || !fromScene.IsValid() || !toScene.IsValid()) return;
        var followers = Object.FindObjectsByType<Follower>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var f in followers)
        {
            if (f == null || f.followTarget != playerTf) continue;
            var root = f.transform.root.gameObject;
            if (root != null && root.CompareTag("Player")) continue;
            if (!root.scene.IsValid() || root.scene != fromScene) continue;
            SceneManager.MoveGameObjectToScene(root, toScene);
        }
    }

    /// <summary>
    /// buddyWorldPrefab で生成した仲間が Persistent にあるとき、コンテンツシーンを再ロードすると同名のシーン NPC がもう一度増えるので削除する。
    /// </summary>
    public static void RemoveDuplicateScenePlacedBuddyIfNeeded(Scene contentScene)
    {
        var pcm = PersistentCompanionManager.Instance;
        var gm = GameManager.instance;
        if (pcm == null || gm == null || !gm.HasHiredBuddies)
            return;

        GameObject keeper = pcm.CompanionInstance;
        string nameKey;

        if (keeper != null && keeper.transform.IsChildOf(pcm.transform))
        {
            nameKey = NormalizeBuddyRootName(keeper.name);
        }
        else
        {
            GameObject prefab = gm.GetWorldPrefabForLastHire();
            if (prefab == null)
                return;
            nameKey = NormalizeBuddyRootName(prefab.name);
        }

        if (string.IsNullOrEmpty(nameKey))
            return;

        foreach (GameObject rootGo in contentScene.GetRootGameObjects())
            DestroyMatchingBuddyNameUnder(rootGo.transform, keeper, nameKey, contentScene);
    }

    static void DestroyMatchingBuddyNameUnder(Transform t, GameObject keeper, string nameKey, Scene scene)
    {
        for (int i = t.childCount - 1; i >= 0; i--)
            DestroyMatchingBuddyNameUnder(t.GetChild(i), keeper, nameKey, scene);

        GameObject go = t.gameObject;
        if (!go.scene.IsValid() || go.scene != scene)
            return;
        if (keeper != null && (go == keeper || go.transform.IsChildOf(keeper.transform)))
            return;

        if (NormalizeBuddyRootName(go.name) != nameKey)
            return;

        Object.Destroy(go);
    }

    /// <summary>
    /// 同一シーン内でプレイヤー追従のルートが同名で複数いるとき、古いインスタンスを残して余りを破棄（再読込直後の二重化用）。
    /// </summary>
    static void DedupeFollowerBuddyRootsFollowingPlayer(Scene scene, Transform playerTf)
    {
        if (!scene.IsValid() || playerTf == null)
            return;

        Follower[] followers = Object.FindObjectsByType<Follower>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var groups = new Dictionary<string, List<GameObject>>(System.StringComparer.Ordinal);

        foreach (Follower f in followers)
        {
            if (f == null || f.followTarget != playerTf)
                continue;
            GameObject rootGo = f.transform.root.gameObject;
            if (rootGo.CompareTag("Player"))
                continue;
            if (!rootGo.scene.IsValid() || rootGo.scene != scene)
                continue;

            string key = NormalizeBuddyRootName(rootGo.name);
            if (string.IsNullOrEmpty(key))
                continue;

            if (!groups.TryGetValue(key, out List<GameObject> list))
            {
                list = new List<GameObject>();
                groups[key] = list;
            }

            if (!list.Contains(rootGo))
                list.Add(rootGo);
        }

        foreach (KeyValuePair<string, List<GameObject>> kv in groups)
        {
            List<GameObject> dupes = kv.Value;
            if (dupes.Count <= 1)
                continue;

            dupes.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));
            for (int i = 1; i < dupes.Count; i++)
            {
                if (dupes[i] != null)
                    Object.Destroy(dupes[i]);
            }
        }
    }

    public static string NormalizeBuddyRootName(string objectName)
    {
        if (string.IsNullOrEmpty(objectName))
            return "";
        return objectName.Replace("(Clone)", "").Trim();
    }

    /// <summary>
    /// Persistent（PCM）の仲間とギルド等コンテンツシーンの複製は別シーンにいるため、従来の Dedupe では同居しない。
    /// 全シーンをまたいで「プレイヤー追従＋採用プレハブ名一致」のルートを1体に絞る（正規は PCM.CompanionInstance を優先）。
    /// </summary>
    public static void CullDuplicateHiredBuddyRootsGlobally(Transform playerTf)
    {
        if (playerTf == null)
            return;

        GameManager gm = GameManager.instance;
        PersistentCompanionManager pcm = PersistentCompanionManager.Instance;
        if (gm == null || !gm.HasHiredBuddies)
            return;

        GameObject prefab = gm.GetWorldPrefabForLastHire();
        if (prefab == null)
            return;

        string nameKey = NormalizeBuddyRootName(prefab.name);
        if (string.IsNullOrEmpty(nameKey))
            return;

        GameObject canonical = null;
        if (pcm != null && pcm.CompanionInstance != null
            && NormalizeBuddyRootName(pcm.CompanionInstance.name) == nameKey)
            canonical = pcm.CompanionInstance;

        Follower[] followers = Object.FindObjectsByType<Follower>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var roots = new List<GameObject>();
        foreach (Follower f in followers)
        {
            if (f == null || f.followTarget != playerTf)
                continue;
            GameObject rootGo = f.transform.root.gameObject;
            if (rootGo.CompareTag("Player"))
                continue;
            if (NormalizeBuddyRootName(rootGo.name) != nameKey)
                continue;
            if (!roots.Contains(rootGo))
                roots.Add(rootGo);
        }

        if (roots.Count <= 1)
            return;

        GameObject keep = null;
        if (canonical != null)
        {
            foreach (GameObject r in roots)
            {
                if (r == canonical)
                {
                    keep = canonical;
                    break;
                }
            }
        }

        if (keep == null)
        {
            roots.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));
            keep = roots[0];
        }

        foreach (GameObject r in roots)
        {
            if (r == null || r == keep)
                continue;
            if (canonical != null && r == canonical)
                continue;
            Object.Destroy(r);
        }
    }

    /// <summary>
    /// Follower が無い／名前がずれた複製でも、プレハブ同梱の CompanionBondVitality でルートを特定して 1 体に絞る。
    /// </summary>
    public static void CullDuplicateCompanionRootsByBondVitality()
    {
        GameManager gm = GameManager.instance;
        PersistentCompanionManager pcm = PersistentCompanionManager.Instance;
        if (gm == null || !gm.HasHiredBuddies)
            return;

        GameObject prefab = gm.GetWorldPrefabForLastHire();
        if (prefab == null)
            return;

        string nameKey = NormalizeBuddyRootName(prefab.name);
        if (string.IsNullOrEmpty(nameKey))
            return;

        CompanionBondVitality[] bonds = Object.FindObjectsByType<CompanionBondVitality>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        var roots = new List<GameObject>();
        foreach (CompanionBondVitality b in bonds)
        {
            if (b == null)
                continue;
            GameObject root = b.transform.root.gameObject;
            if (NormalizeBuddyRootName(root.name) != nameKey)
                continue;
            if (!roots.Contains(root))
                roots.Add(root);
        }

        if (roots.Count <= 1)
            return;

        GameObject canonical = pcm != null ? pcm.CompanionInstance : null;
        GameObject keep = null;

        if (canonical != null)
        {
            foreach (GameObject r in roots)
            {
                if (r == canonical)
                {
                    keep = canonical;
                    break;
                }
            }
        }

        if (keep == null)
        {
            roots.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));
            keep = roots[0];
        }

        foreach (GameObject r in roots)
        {
            if (r != null && r != keep)
                Object.Destroy(r);
        }
    }
}
