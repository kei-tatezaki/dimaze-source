using Tageto;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// コンテンツシーン内のプレイヤー出現点を検索（優先スポーン → <see cref="PlayerSpawnBindings"/> の入口 → PlayerSpawnPoint → 名前フォールバック）。
/// </summary>
public static class PlayerSpawnUtility
{
    public static readonly string[] SpawnNameFallbacks =
    {
        "Hub_PlayerSpawn",
        "GateFacility_PlayerSpawn",
        "Dungeon_PlayerSpawn",
        "PlayerSpawn",
    };

    /// <summary>
    /// ボス部屋入室で登録。シーン名＋Transform 名で再検索する。
    /// <b>static のためシーンを抜けても残る。</b>別マップへ出るときは <see cref="SceneFlowCoordinator"/> のシーン遷移で必ずクリアされる。エディタでドメインリロード無しの連続再生では残り得る。
    /// </summary>
    static string preferredSpawnSceneName;
    static string preferredSpawnTransformName;

    /// <summary>ボス部屋用スポーンを「このシーン名では最優先」にする（Transform 名はシーン内で一意にすること）。</summary>
    public static void RegisterPreferredSpawn(Transform spawnPoint)
    {
        if (spawnPoint == null)
            return;
        preferredSpawnSceneName = spawnPoint.gameObject.scene.name;
        preferredSpawnTransformName = spawnPoint.name;
    }

    /// <summary>ダンジョン入口スポーン等の通常解決に戻す（ボス撃破後のシーン再読み込み前に呼ぶ）。</summary>
    public static void ClearPreferredSpawn()
    {
        preferredSpawnSceneName = null;
        preferredSpawnTransformName = null;
    }

    public static bool HasPreferredSpawnRegistered =>
        !string.IsNullOrEmpty(preferredSpawnSceneName) && !string.IsNullOrEmpty(preferredSpawnTransformName);

    public static Transform FindSpawnTransform(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;
        var roots = scene.GetRootGameObjects();

        if (!string.IsNullOrEmpty(preferredSpawnTransformName)
            && !string.IsNullOrEmpty(preferredSpawnSceneName)
            && scene.name == preferredSpawnSceneName)
        {
            foreach (var root in roots)
            {
                if (root == null) continue;
                Transform found = FindDeepChildByName(root.transform, preferredSpawnTransformName);
                if (found != null)
                    return found;
            }
        }

        Transform sessionSpawn = ResolveSessionSpawn(scene);
        if (sessionSpawn != null)
            return sessionSpawn;

        PlayerSpawnBindings bindings = FindSpawnBindingsInScene(scene);
        if (bindings != null && bindings.DungeonEntrySpawn != null)
            return bindings.DungeonEntrySpawn;

        PlayerSpawnPoint best = null;
        var bestP = int.MinValue;
        foreach (var root in roots)
        {
            foreach (var sp in root.GetComponentsInChildren<PlayerSpawnPoint>(true))
            {
                if (sp == null || sp.gameObject.scene != scene) continue;
                if (sp.priority >= bestP)
                {
                    bestP = sp.priority;
                    best = sp;
                }
            }
        }
        if (best != null) return best.transform;

        foreach (var name in SpawnNameFallbacks)
        {
            foreach (var root in roots)
            {
                var t = FindDeepChildByName(root.transform, name);
                if (t != null) return t;
            }
        }
        return null;
    }

    public static Transform FindSpawnById(Scene scene, string spawnId)
    {
        if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrWhiteSpace(spawnId))
            return null;

        string trimmed = spawnId.Trim();
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            foreach (var sp in root.GetComponentsInChildren<PlayerSpawnPoint>(true))
            {
                if (sp == null || sp.gameObject.scene != scene)
                    continue;
                if (sp.MatchesSpawnId(trimmed))
                    return sp.transform;
            }
        }

        foreach (var root in scene.GetRootGameObjects())
        {
            Transform byName = FindDeepChildByName(root.transform, trimmed);
            if (byName != null)
                return byName;
        }

        return null;
    }

    public static string GetSpawnId(Transform spawnTf)
    {
        if (spawnTf == null)
            return string.Empty;

        PlayerSpawnPoint spawnPoint = spawnTf.GetComponent<PlayerSpawnPoint>();
        return spawnPoint != null ? spawnPoint.SpawnId : string.Empty;
    }

    static Transform ResolveSessionSpawn(Scene scene)
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return null;

        string spawnId = session.ActiveSave?.run?.lastSpawnId;
        if (string.IsNullOrWhiteSpace(spawnId))
            return null;

        return FindSpawnById(scene, spawnId);
    }

    /// <summary>同一アディティブシーン内の <see cref="PlayerSpawnBindings"/>（先頭の1つ）。</summary>
    public static PlayerSpawnBindings FindSpawnBindingsInScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return null;
        PlayerSpawnBindings[] all = UnityEngine.Object.FindObjectsByType<PlayerSpawnBindings>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            PlayerSpawnBindings b = all[i];
            if (b != null && b.gameObject.scene == scene)
                return b;
        }

        return null;
    }

    static Transform FindDeepChildByName(Transform root, string exact)
    {
        if (root.name == exact) return root;
        for (var i = 0; i < root.childCount; i++)
        {
            var f = FindDeepChildByName(root.GetChild(i), exact);
            if (f != null) return f;
        }
        return null;
    }

    public static ThirdPersonFollowCamera FindThirdPersonFollowCameraInScene(Scene scene)
    {
        // 遷移先を先に探す。旧シーンがまだアクティブのとき Camera.main は旧カメラを指し、unload 後に消える。
        if (scene.IsValid())
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var c = root.GetComponentInChildren<ThirdPersonFollowCamera>(true);
                if (c != null)
                    return c;
            }
        }

        if (Camera.main != null)
        {
            var mainCamFollow = Camera.main.GetComponent<ThirdPersonFollowCamera>();
            if (mainCamFollow != null)
                return mainCamFollow;
            mainCamFollow = Camera.main.GetComponentInParent<ThirdPersonFollowCamera>();
            if (mainCamFollow != null)
                return mainCamFollow;
        }

        // コンテンツシーンにカメラが無い（ダンジョンのみ等）とき、常駐ブートストラップ側を拾う。
        int n = SceneManager.sceneCount;
        for (int i = 0; i < n; i++)
        {
            Scene s = SceneManager.GetSceneAt(i);
            if (!s.isLoaded || !s.IsValid())
                continue;
            foreach (var root in s.GetRootGameObjects())
            {
                var c = root.GetComponentInChildren<ThirdPersonFollowCamera>(true);
                if (c != null)
                    return c;
            }
        }

        ThirdPersonFollowCamera[] fallback =
            UnityEngine.Object.FindObjectsByType<ThirdPersonFollowCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        return fallback != null && fallback.Length > 0 ? fallback[0] : null;
    }

    /// <summary>追従カメラをターゲット真後ろへ即時移動（テレポート直後用）。</summary>
    public static void SnapFollowCameraImmediate()
    {
        ThirdPersonFollowCamera follow = FindThirdPersonFollowCameraInScene(default);
        follow?.SnapBehindTargetImmediate();
    }

    /// <summary>
    /// ThirdPersonFollowCamera へプレイヤーを接続する。
    /// </summary>
    public static void BindPlayerToCameraInScene(Scene scene, Transform player)
    {
        if (player == null)
            return;

        ThirdPersonFollowCamera follow = FindThirdPersonFollowCameraInScene(scene);
        if (follow == null)
        {
            Debug.LogWarning(
                "PlayerSpawnUtility: ThirdPersonFollowCamera が見つかりません。"
                + " コンテンツシーンに Main Camera（MainCamera タグ）+ ThirdPersonFollowCamera を置くか、"
                + " PersistentBootstrap のカメラを有効にしてください。",
                player);
            return;
        }

        if (!follow.gameObject.activeInHierarchy)
            follow.gameObject.SetActive(true);

        Camera cam = follow.GetComponent<Camera>();
        if (cam != null && !cam.enabled)
            cam.enabled = true;

        follow.SetTarget(player);
        follow.SnapBehindTargetImmediate();
        EnsurePlayerFocusTargetDriver(player);
        EnsureEnemyViewResetSystem(player, follow);
        BindViewResetCamera(follow, player);
        ApplyContentSceneCameraOwnership(scene, follow);

        SimplePlayerController locomotion = player.GetComponent<SimplePlayerController>();
        if (locomotion != null && cam != null)
            locomotion.BindMovementReferenceCamera(cam);
    }

    /// <summary>
    /// コンテンツシーンのゲームビューカメラを確実に有効化する（New Game 直後の黒画面対策）。
    /// </summary>
    public static void EnsureContentSceneGameCameraReady(Scene contentScene)
    {
        if (!contentScene.IsValid() || !contentScene.isLoaded)
            return;

        ThirdPersonFollowCamera follow = FindThirdPersonFollowCameraInScene(contentScene);
        if (follow == null)
        {
            Debug.LogWarning(
                "PlayerSpawnUtility: コンテンツシーンに ThirdPersonFollowCamera がありません scene="
                + contentScene.name);
            return;
        }

        if (!follow.gameObject.activeInHierarchy)
            follow.gameObject.SetActive(true);
        if (!follow.enabled)
            follow.enabled = true;

        Camera cam = follow.GetComponent<Camera>();
        if (cam != null)
        {
            if (!cam.enabled)
                cam.enabled = true;

            if (!cam.CompareTag("MainCamera"))
                cam.tag = "MainCamera";
        }

        ApplyContentSceneCameraOwnership(contentScene, follow);
    }

    /// <summary>
    /// コンテンツシーンの追従カメラだけをゲームビュー用に有効化する。
    /// PersistentBootstrap 側の Main Camera など、Additive 共存時の二重描画・AudioListener 警告を防ぐ。
    /// </summary>
    public static void ApplyContentSceneCameraOwnership(Scene contentScene, ThirdPersonFollowCamera activeFollow)
    {
        if (!contentScene.IsValid() || activeFollow == null)
            return;

        Camera activeCamera = activeFollow.GetComponent<Camera>();
        if (!activeFollow.gameObject.activeInHierarchy)
            activeFollow.gameObject.SetActive(true);
        if (!activeFollow.enabled)
            activeFollow.enabled = true;

        if (activeCamera != null && !activeCamera.CompareTag("MainCamera"))
            activeCamera.tag = "MainCamera";

        ThirdPersonFollowCamera[] allFollows = UnityEngine.Object.FindObjectsByType<ThirdPersonFollowCamera>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < allFollows.Length; i++)
        {
            ThirdPersonFollowCamera follow = allFollows[i];
            if (follow == null || follow == activeFollow)
                continue;

            Camera cam = follow.GetComponent<Camera>();
            if (cam == null || IsPortraitOrOffscreenCamera(cam))
                continue;

            if (follow.gameObject.scene != contentScene)
                DisableNonContentFollowCamera(follow);
        }

        Camera[] allCameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        // 主人公側に聞き手を置く構成（PlayerAudioListenerRig）ではそちらを残す。
        AudioListener activeListener = AudioListenerUtility.Preferred;
        if (activeListener == null || !activeListener.gameObject.activeInHierarchy)
        {
            activeListener = activeCamera != null
                ? activeCamera.GetComponent<AudioListener>()
                : null;
        }

        for (int i = 0; i < allCameras.Length; i++)
        {
            Camera cam = allCameras[i];
            if (cam == null || cam == activeCamera || IsPortraitOrOffscreenCamera(cam))
                continue;

            if (cam.gameObject.scene == contentScene)
                continue;

            DisableNonContentCamera(cam);
        }

        AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            if (listener == null)
                continue;

            listener.enabled = listener == activeListener;
        }

        AudioListenerUtility.EnforceSingleListener();
        GameViewFallbackCamera.Refresh();
    }

    static void BindViewResetCamera(ThirdPersonFollowCamera follow, Transform player)
    {
        if (follow == null)
            return;

        EnemyViewResetSystem viewReset = ResolvePlayerViewReset(player);
        if (viewReset == null)
            return;

        Camera cam = follow.GetComponent<Camera>();
        if (cam != null)
            viewReset.BindTargetingCamera(cam);
    }

    static EnemyViewResetSystem ResolvePlayerViewReset(Transform player)
    {
        if (player == null)
            return null;

        return player.GetComponentOrNull<EnemyViewResetSystem>()
            ?? player.GetComponentInChildren<EnemyViewResetSystem>(true);
    }

    static void EnsureEnemyViewResetSystem(Transform player, ThirdPersonFollowCamera follow)
    {
        if (player == null)
            return;

        EnemyViewResetSystem viewReset = ResolvePlayerViewReset(player);
        if (viewReset == null)
        {
            EnemyViewResetSystem[] existing = player.GetComponentsInChildren<EnemyViewResetSystem>(true);
            if (existing.Length > 0)
                viewReset = existing[0];
            else
                viewReset = player.gameObject.AddComponent<EnemyViewResetSystem>();
        }

        viewReset.SetInputEnabled(true);

        Camera cam = follow != null ? follow.GetComponent<Camera>() : null;
        if (cam != null)
            viewReset.BindTargetingCamera(cam);
    }

    static void EnsurePlayerFocusTargetDriver(Transform player)
    {
        if (player == null)
            return;

        if (player.GetComponent<PlayerFocusTargetDriver>() == null)
            player.gameObject.AddComponent<PlayerFocusTargetDriver>();
    }

    static void DisableNonContentFollowCamera(ThirdPersonFollowCamera follow)
    {
        if (follow == null)
            return;

        follow.enabled = false;
        Camera cam = follow.GetComponent<Camera>();
        if (cam != null)
            cam.enabled = false;

        if (follow.gameObject.activeInHierarchy && !SharesPersistentGameplayRoot(follow.gameObject))
            follow.gameObject.SetActive(false);
    }

    static void DisableNonContentCamera(Camera cam)
    {
        if (cam == null || cam.GetComponent<GameViewFallbackCamera>() != null)
            return;

        cam.tag = "Untagged";
        cam.enabled = false;

        if (cam.gameObject.activeInHierarchy && !SharesPersistentGameplayRoot(cam.gameObject))
            cam.gameObject.SetActive(false);
    }

    /// <summary>
    /// PersistentAppRoot など常駐ホストは SetActive(false) しない（Main Canvas / HUD ごと消えるため）。
    /// </summary>
    static bool SharesPersistentGameplayRoot(GameObject cameraObject)
    {
        if (cameraObject == null)
            return false;

        for (Transform t = cameraObject.transform; t != null; t = t.parent)
        {
            if (t.GetComponent<PersistentSceneLoadFlow>() != null)
                return true;
            if (t.GetComponent<SceneFlowCoordinator>() != null)
                return true;
        }

        return false;
    }

    static bool IsPortraitOrOffscreenCamera(Camera cam)
    {
        if (cam == null)
            return true;

        if (cam.targetTexture != null || cam.targetDisplay != 0)
            return true;

        string name = cam.gameObject.name ?? string.Empty;
        return name.IndexOf("Portrait", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>スポーン直後の微小落下・着地硬直を防ぐため、CharacterController の足元を床へ合わせる。</summary>
    public static void SnapCharacterControllerToGround(Transform player, float clearanceAboveGround = 0.03f)
    {
        if (player == null)
            return;

        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc == null)
            return;

        Bounds bounds = cc.bounds;
        float feetY = bounds.min.y;
        Vector3 rayOrigin = new Vector3(bounds.center.x, bounds.max.y + 0.15f, bounds.center.z);

        // 自身のカプセルにレイが当たると deltaY がカプセル高さ分になり空中へ持ち上がる。
        // cc を無効化している間はコライダーも無効になるため、床だけを拾える。
        cc.enabled = false;
        bool hitGround = Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore);
        if (!hitGround)
        {
            cc.enabled = true;
            return;
        }

        float deltaY = hit.point.y + clearanceAboveGround - feetY;
        if (Mathf.Abs(deltaY) >= 0.002f)
            player.position += new Vector3(0f, deltaY, 0f);

        cc.enabled = true;
        Physics.SyncTransforms();
    }
}
