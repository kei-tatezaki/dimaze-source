using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// プレイヤー死亡時：暗転 →（任意で別シーンへ）→ そのシーンのスポーンへ移動し HP 全快。
/// 既定は「死んだときのアクティブシーン」のみ（ギルドで死ねばギルドのスポーン、ダンジョンならダンジョンのスポーン）。
/// </summary>
[DefaultExecutionOrder(-425)]
public class PlayerDeathDungeonReturn : MonoBehaviour
{
    public static PlayerDeathDungeonReturn Instance { get; private set; }

    /// <summary>
    /// EASY の死亡復活（暗転 → 階層の作り直し → 入口から再開）の最中なら true。
    /// 1層ゲート到着演出（<see cref="DungeonWakeUpSequence"/>）はこれを見て、復活のときはゲートを出さない。
    /// </summary>
    public static bool IsRestartingAfterDeath { get; private set; }

    [Tooltip("空なら死亡したそのシーンのスポーンへだけ戻す（別シーン読み込みなし）。")]
    [SerializeField] string respawnSceneAfterDeath = "";
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.85f;
    [SerializeField, Min(0.05f)] float fadeInSeconds = 0.65f;
    [Tooltip("TimeManager があれば死亡時にチェックポイントへ巻き戻す（CombatSceneController と同様）")]
    [SerializeField] bool resetTimeManagerOnDeath = true;
    [Tooltip("ON: 難易度（EASY / HARD）をセーブから読んで分岐する。OFF: 難易度を無視して常に Revive（デバッグ用）。")]
    [SerializeField] bool useGameOverOnActiveRunDeath = true;
    [Tooltip("ゲームオーバー後に読み込むタイトルシーン名。")]
    [SerializeField] string gameOverTitleSceneName = TitleSceneIntent.TitleScene;

    CanvasGroup _fadeGroup;
    Canvas _fadeCanvas;
    Health _boundHealth;
    bool _transitioning;

    void Awake()
    {
        Instance = this;
        if (!string.IsNullOrEmpty(respawnSceneAfterDeath))
            respawnSceneAfterDeath = respawnSceneAfterDeath.Trim();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        Unsubscribe();
        IsRestartingAfterDeath = false;
    }

    // 無効化されるとコルーチンは止まり、finally は走らない。フラグを立てたままにしない。
    void OnDisable()
    {
        IsRestartingAfterDeath = false;
    }

    void Start()
    {
        TryBindPlayerFromScene();
    }

    void TryBindPlayerFromScene()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null)
            BindPlayer(p);
    }

    /// <summary> Persistent 側でプレイヤー生成直後に呼ぶと確実に OnDeath を購読できる。 </summary>
    public void BindPlayer(GameObject player)
    {
        if (player == null)
            return;

        Health h = player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
        if (h == null)
            return;

        // 同一 Health でも購読だけ失われていることがある（シーン再読込・UnityEvent の順序など）。必ず付け直す。
        if (_boundHealth == h)
        {
            _boundHealth.OnDeath.RemoveListener(OnPlayerDeath);
            _boundHealth.OnDeath.AddListener(OnPlayerDeath);
            return;
        }

        Unsubscribe();
        _boundHealth = h;
        _boundHealth.OnDeath.AddListener(OnPlayerDeath);
    }

    void Unsubscribe()
    {
        if (_boundHealth != null)
        {
            _boundHealth.OnDeath.RemoveListener(OnPlayerDeath);
            _boundHealth = null;
        }
    }

    void OnPlayerDeath()
    {
        if (_transitioning)
            return;

        // 復活アイテムを持っていれば 1 つ消費してその場復活。ゲームオーバーにはさせない。
        if (ReviveOnDeathItemService.TryReviveOnDeath(_boundHealth))
            return;

        BloodSplatManager.TryClearAll();

        // 石板は持ち物と同じ扱い。死んだら未開封のぶんは失う。
        // 層の修飾（LayerRunState）も死んだら消える（2026-10-12 自分の指示。以前は同じ層に入り直すと残していた）。
        // 消えたものは控えておき、やり直して操作が戻った直後に DimglyphLossNotice が知らせる。
        DimglyphLossNotice.CaptureOnDeath();

        // 難易度はスロット作成時に決まっている。ここでは読むだけで、書き換えない。
        //
        //   HARD … 死亡画面 → セーブごと消えてタイトルへ
        //   EASY … 死亡画面 →「やり直す」で、最後に層・拠点に入ったときの保存を読み直して再開
        //           （持ち物・スキル・所持金もその時点に戻る。2026-09-16 自分の決定）
        //
        // どちらも死亡画面を通す（ウィッシュリストの導線を死亡画面に置いているため）。
        // 以前の EASY はその場で入口から再開し、所持金だけ残していた（CoDeathSequence）。
        // 今それを通るのは、スロットが無いデバッグ起動と useGameOverOnActiveRunDeath=OFF のときだけ。
        if (useGameOverOnActiveRunDeath && GameSessionState.Instance != null && GameSessionState.Instance.HasActiveSlot)
        {
            // 暗転〜タイトル遷移の間に途中の状態が書き戻らないよう、死んだ瞬間に保存を禁止する。
            GameSessionState.BlockSavingAfterDeath();
            StartGameOverSequence();
        }
        else
        {
            StartCoroutine(CoDeathSequence());
        }
    }

    /// <summary>
    /// ゲームオーバー演出（YOU DIED → リザルト）を <see cref="GameOverSequenceController"/> に委譲する。
    /// 暗転・画面表示・Wipe・シーン遷移はすべて向こう側の責務。
    /// </summary>
    void StartGameOverSequence()
    {
        _transitioning = true;

        if (resetTimeManagerOnDeath && TimeManager.instance != null)
            TimeManager.instance.ResetToFixedPoint();

        // WipeActiveSlot はラン情報を破棄する。リザルトに出す階層などは必ずこの時点で確定させる。
        RunResultSnapshot snapshot = RunResultCollector.Capture(_boundHealth);

        GameOverSequenceController controller = GameOverSequenceController.EnsureExists(transform);
        controller.Play(snapshot, gameOverTitleSceneName);
    }

    IEnumerator CoDeathSequenceAfterFade()
    {
        SceneFlowCoordinator coord = SceneFlowCoordinator.Instance;

        if (!string.IsNullOrEmpty(respawnSceneAfterDeath))
        {
            if (coord != null)
                yield return coord.CoGoToScene(respawnSceneAfterDeath, useScreenFade: false);
            else
                Debug.LogError("PlayerDeathDungeonReturn: シーン遷移に SceneFlowCoordinator が必要です。");
        }

        Scene respawnScene = SceneManager.GetActiveScene();
        bool dungeonRegenerated = false;
        yield return CoRestartAtCurrentFloor(respawnScene, r => dungeonRegenerated = r);
        if (dungeonRegenerated)
            BindPlayerCameraInScene(respawnScene);
        else
            TeleportPlayerToSpawnAndBindCamera(respawnScene);

        GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
        Health health = playerGo != null ? playerGo.GetComponentOrNull<Health>() ?? playerGo.GetComponentInChildren<Health>(true) : null;
        if (health != null)
            health.Revive();

        float t = 0f;
        while (t < fadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            _fadeGroup.alpha = 1f - Mathf.Clamp01(t / fadeInSeconds);
            yield return null;
        }

        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        if (_fadeCanvas != null)
            _fadeCanvas.gameObject.SetActive(false);

        UiCursorPolicy.ApplyForCurrentMode();
    }

    /// <summary>
    /// EASY の死亡 Revive: 今いる階層をそのまま作り直し、入口から再開させる。
    ///
    /// depth は下げない。「その階層を上がったときからスタート」がこの難易度の約束なので、
    /// 積み上げた到達階層を死亡のたびに没収してはいけない。
    /// 一方でマップは作り直す。同じ形のまま復活させると覚えた配置をなぞる作業になる。
    /// </summary>
    static IEnumerator CoRestartAtCurrentFloor(Scene scene, System.Action<bool> onComplete)
    {
        bool regenerated = false;

        if (scene.IsValid() && scene.isLoaded)
        {
            DungeonRunController controller = FindDungeonControllerInScene(scene);
            if (controller != null)
            {
                int depth = GameSessionState.Instance?.RestartActiveRunAtCurrentFloor() ?? -1;

                // ダンジョン内でなければ（拠点で死んだ等）再生成しない。
                // その場合は従来どおりシーンのスポーン点へ戻すだけ。
                if (depth >= 0)
                {
                    regenerated = true;
                    controller.ResetForShopDepartAndRegenerate();

                    const float timeoutSeconds = 90f;
                    float elapsed = 0f;
                    while (!controller.IsDungeonReady && elapsed < timeoutSeconds)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }

                    if (!controller.IsDungeonReady)
                    {
                        Debug.LogWarning(
                            "[PlayerDeathDungeonReturn] 死亡後の第 " + (depth + 1) + " 層 再生成がタイムアウトしました。",
                            controller);
                    }
                    else
                    {
                        // deferPlayerTeleport が有効なコントローラは、生成しただけでは
                        // プレイヤーを動かさない（入口座標を保留するだけ）。ここで明示的に
                        // 適用させないと、新しい階層の上に死んだ位置のまま立つことになる。
                        // 保留が無ければ何もしないので、非 defer 設定でも呼んで安全。
                        controller.NotifyContentSceneReady();

                        Debug.Log("[PlayerDeathDungeonReturn] EASY: 第 " + (depth + 1) + " 層 の入口から再開します。");
                    }
                }
            }
        }

        onComplete?.Invoke(regenerated);
    }

    static DungeonRunController FindDungeonControllerInScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            DungeonRunController[] controllers = root.GetComponentsInChildren<DungeonRunController>(true);
            for (int i = 0; i < controllers.Length; i++)
            {
                if (controllers[i] != null)
                    return controllers[i];
            }
        }

        return null;
    }

    IEnumerator CoDeathSequence()
    {
        _transitioning = true;
        IsRestartingAfterDeath = true;
        try
        {
            yield return CoDeathSequenceBody();
        }
        finally
        {
            // 例外で抜けても立ちっぱなしにしない。立ちっぱなしだと以後ゲート到着が一度も出なくなる。
            IsRestartingAfterDeath = false;
        }
    }

    IEnumerator CoDeathSequenceBody()
    {
        // 巻き戻しは階層入場時のスナップショットが受け持つ。
        // 仲間の HP を削る旧ペナルティは、そこに乗らない取り返しのつかない損失なので廃止した。
        if (resetTimeManagerOnDeath && TimeManager.instance != null)
            TimeManager.instance.ResetToFixedPoint();

        EnsureFadeCanvas();
        _fadeCanvas.gameObject.SetActive(true);
        _fadeGroup.blocksRaycasts = true;

        float t = 0f;
        while (t < fadeOutSeconds)
        {
            t += Time.unscaledDeltaTime;
            _fadeGroup.alpha = Mathf.Clamp01(t / fadeOutSeconds);
            yield return null;
        }

        _fadeGroup.alpha = 1f;

        yield return CoDeathSequenceAfterFade();

        _transitioning = false;
    }

    static void BindPlayerCameraInScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
        if (playerGo == null)
            return;

        Physics.SyncTransforms();
        PlayerSpawnUtility.BindPlayerToCameraInScene(scene, playerGo.transform);
    }

    static void TeleportPlayerToSpawnAndBindCamera(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
        if (playerGo == null)
            return;

        Transform spawnTf = PlayerSpawnUtility.FindSpawnTransform(scene);
        if (spawnTf != null)
            playerGo.transform.SetPositionAndRotation(spawnTf.position, spawnTf.rotation);
        else
            Debug.LogWarning("PlayerDeathDungeonReturn: スポーン点が無いため位置を維持します。シーンに PlayerSpawnPoint 等を置いてください。");

        Physics.SyncTransforms();
        PlayerSpawnUtility.BindPlayerToCameraInScene(scene, playerGo.transform);
    }

    void EnsureFadeCanvas()
    {
        if (_fadeGroup != null)
            return;

        var go = new GameObject("DeathFadeCanvas");
        go.transform.SetParent(transform, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60000;
        go.AddComponent<GraphicRaycaster>();
        UiCanvasScalerUtility.Apply(go);
        _fadeCanvas = canvas;

        var bgGo = new GameObject("Fade");
        bgGo.transform.SetParent(go.transform, false);
        var rt = bgGo.AddComponent<RectTransform>();
        StretchFull(rt);
        var img = bgGo.AddComponent<Image>();
        img.color = Color.black;

        _fadeGroup = go.AddComponent<CanvasGroup>();
        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        _fadeGroup.interactable = false;
        go.SetActive(false);
    }

    static void StretchFull(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }
}
