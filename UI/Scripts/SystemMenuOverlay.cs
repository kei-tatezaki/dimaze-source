using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// ESC でシステムメニューを開閉し、「ゲームを終了」で終了する。
/// Global_Systems 等に置く想定。menuRootOverride / settingsRootOverride を Inspector で配線する。
/// </summary>
[DefaultExecutionOrder(-400)]
[DisallowMultipleComponent]
public class SystemMenuOverlay : MonoBehaviour
{
    public static SystemMenuOverlay Instance { get; private set; }
    public static bool IsMenuOpen { get; private set; }

    [Tooltip("事前配置したメニューパネルRoot。未指定時は Main Canvas 配下の SystemMenuPanel または MenuPanel を自動検索")]
    [SerializeField] GameObject menuRootOverride;
    [Tooltip("事前配置した設定パネルRoot。未指定時は Main Canvas 配下の SettingsPanel / OptionPanel を自動検索")]
    [SerializeField] GameObject settingsRootOverride;
    [Tooltip("リスタートで Single 読み込みするブートストラップ名（空なら restartFallbackBuildIndex のみ使用）。")]
    [SerializeField] string restartBootstrapSceneName = "TGS_PersistentBootstrap";
    [SerializeField, Min(0)] int restartFallbackBuildIndex;
    [SerializeField] string titleSceneName = TitleSceneIntent.TitleScene;

    GameObject _menuRoot;
    GameObject _settingsRoot;
    GameObject _playerOperationPanel;
    bool _missingMenuRootWarned;
    bool _warnedSettingsRootMissingOnce;
    Selectable _menuDefaultFocus;    // Open() で自分が有効化したパネルだけを覚えておく。
    // タイトル側のメニューや設定パネルを巻き込んで閉じてしまわないため。
    GameObject _activatedMenuRoot;
    GameObject _activatedSettingsRoot;


    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        // Bootstrap で作ったルートだけ DontDestroyOnLoad 済み。シーン常駐の子オブジェクトは親に追従する。

        EnsureMenuRootResolved();
        if (_menuRoot != null)
        {
            EnsureMenuButtonsWired(_menuRoot.transform);
            _menuRoot.SetActive(false);
        }
        EnsureSettingsRootResolved();
        if (_settingsRoot != null)
            _settingsRoot.SetActive(false);
        // Awake 時点では Main Canvas 側がまだ初期化途中な場合があるため、
        // ここでは警告しない。実際に ESC で開こうとして見つからない場合のみ警告する。

        // sceneLoaded の購読は ResetStaticStateOnLoad（静的）に一本化した。インスタンスが消えても走らせたいため。
        GameSettings.InteractionInputDeviceChanged += HandleInteractionInputDeviceChanged;
    }

    void HandleInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        if (!IsMenuOpen)
            return;

        UiCursorPolicy.ApplyMenuCursor();
        RefreshMenuFocus();
    }

    void OnDestroy()
    {
        // sceneLoaded の購読解除は不要（静的購読のため）。
        GameSettings.InteractionInputDeviceChanged -= HandleInteractionInputDeviceChanged;

        if (Instance == this)
        {
            if (IsMenuOpen)
            {
                IsMenuOpen = false;
                PlayerInputModeState.SetSystemMenuOpen(false);
            }
            Instance = null;
        }
    }

    // ---- ウィンドウから離れたら止める（10/16） ----
    // Windows キー・Alt+Tab などでゲームの画面から離れたら、システムメニューを開いて時間を止める。
    // 戻ってきたときはメニュー画面から再開する（いきなり戦闘の続きにならない）。
    // 演出中・ロード中は開けないので、明けたら開く。
    static bool s_openMenuWhenPossible;
#if !UNITY_EDITOR
    static float s_focusedSince = -1f;
#endif

    // エディタでは使わない（シーンビューや Inspector を触るたびにメニューが開いてしまう。
    // 再生開始直後のフォーカスの揺れでも開いていた）。ビルドだけで動かす。
    // ビルドでも、起動直後のフォーカスの揺れでは開かないよう、1 秒以上つかんでいたときだけ反応する
    void OnApplicationFocus(bool hasFocus)
    {
#if UNITY_EDITOR
        return;
#else
        if (hasFocus)
        {
            s_focusedSince = Time.realtimeSinceStartup;
            return;
        }
        if (s_focusedSince < 0f || Time.realtimeSinceStartup - s_focusedSince < 1f)
            return;
        if (IsMenuOpen)
            return;
        if (IsTitleSceneName(SceneManager.GetActiveScene().name))
            return;
        if (!EnsureMenuRootResolved())
            return;
        Open();
        if (!IsMenuOpen)
            s_openMenuWhenPossible = true;
#endif
    }

    void OpenPendingFocusMenuIfPossible()
    {
        if (!s_openMenuWhenPossible)
            return;
        if (IsMenuOpen || IsTitleSceneName(SceneManager.GetActiveScene().name))
        {
            s_openMenuWhenPossible = false;
            return;
        }
        if (UiPanelBlockState.IsBlocked || !EnsureMenuRootResolved())
            return;
        Open();
        if (IsMenuOpen)
            s_openMenuWhenPossible = false;
    }

    void Update()
    {
        OpenPendingFocusMenuIfPossible();

        // 閉じているつもりなのに自分が開いたパネルが残っていたら畳む。
        // （演出中のシーン切替等で取り残されると、誰も閉じられなくなる。）
        if (!IsMenuOpen)
            HideOwnPanelsIfLeftOpen();

        // やめる確認を出している間は、キャンセル入力も ESC も確認側に任せる。
        if (QuitConfirmDialog.IsOpen)
            return;

        if (IsMenuOpen && WasUiCancelPressedThisFrame())
        {
            if (_settingsRoot != null && _settingsRoot.activeSelf)
                OnClickBackToMenu();
            else
                Close();
            return;
        }

        if (!WasSystemMenuTogglePressedThisFrame())
            return;

        if (!EnsureMenuRootResolved())
        {
            WarnMenuRootMissingOnce();
            return;
        }

        if (IsMenuOpen)
            Close();
        else
            Open(); // 開けるかの判定は Open() の TryPush に一本化してある。
    }

    /// <summary>自分が開いたパネルだけを強制的に非表示に戻す。</summary>
    void HideOwnPanelsIfLeftOpen()
    {
        if (_activatedSettingsRoot != null)
        {
            if (_activatedSettingsRoot.activeSelf)
                _activatedSettingsRoot.SetActive(false);
            _activatedSettingsRoot = null;
        }

        if (_activatedMenuRoot != null)
        {
            if (_activatedMenuRoot.activeSelf)
                _activatedMenuRoot.SetActive(false);
            _activatedMenuRoot = null;
        }
    }

    void LateUpdate()
    {
        if (!IsMenuOpen)
            return;

        RestoreMenuSelectionIfNeeded();
    }

    void RestoreMenuSelectionIfNeeded()
    {
        if (!UiInputMode.IsSelectionMode || QuitConfirmDialog.IsOpen)
            return;

        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        GameObject selected = es.currentSelectedGameObject;
        if (selected != null && selected.activeInHierarchy)
            return;

        GameObject focusRoot = GetActiveMenuFocusRoot();
        if (focusRoot == null)
            return;

        RefreshMenuFocus();
    }

    GameObject GetActiveMenuFocusRoot()
    {
        if (_settingsRoot != null && _settingsRoot.activeSelf)
            return _settingsRoot;

        if (_menuRoot != null && _menuRoot.activeSelf)
            return _menuRoot;

        return null;
    }

    static bool WasUiCancelPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        InputAction cancel = ProjectInputActions.UiCancel;
        if (cancel != null && cancel.WasPerformedThisFrame())
            return true;
#endif
        return false;
    }

    static bool WasSystemMenuTogglePressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        InputAction action = ProjectInputActions.OpenSystemMenu;
        if (action != null && action.WasPressedThisFrame())
            return true;
#endif
        return WasEscapePressedThisFrame();
    }

    static bool WasEscapePressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
            return kb.escapeKey.wasPressedThisFrame;
#endif
        return Input.GetKeyDown(KeyCode.Escape);
    }

    void Open()
    {
        // 演出中・ロード中はここで弾かれる。押しても開かないだけで、ログも副作用も出さない。
        // 先に Push して、失敗したらパネルを一切触らずに帰る（開いているのにポーズしていない状態を作らない）。
        if (!UiPanelStack.TryPush(UiPanelStack.Layer.SystemMenu))
            return;

        if (_menuRoot != null)
            _menuRoot.SetActive(true);
        _activatedMenuRoot = _menuRoot;
        _activatedSettingsRoot = null;
        EnsureSettingsRootResolved();
        if (_settingsRoot != null)
            _settingsRoot.SetActive(false);
        EnsureUIEventSystem();
        if (_menuRoot != null) EnsureMenuButtonsWired(_menuRoot.transform);
        if (_settingsRoot != null) EnsureSettingsButtonsWired(_settingsRoot.transform);
        if (_menuRoot != null && EvenMenuButtonSpacing) LayoutMenuButtonsEvenly(_menuRoot.transform);
        IsMenuOpen = true;
        UiPanelStack.BringPanelToFront(_menuRoot);
        if (_refitWishlistLabel != null)
        {
            Canvas.ForceUpdateCanvases();
            _refitWishlistLabel();
        }
        if (_menuRoot != null && FindMenuButton(_menuRoot.transform, WishlistMenuButtonName) != null)
            WishlistPrompt.NotifyShown(WishlistPrompt.PlacementPause);
        UiCursorPolicy.ApplyMenuCursor();
        RefreshMenuFocus();
        SnapMenuCursorToFirstSelectable(_menuRoot);
    }

    /// <summary>
    /// ON: 一時停止メニューのボタンを等間隔で縦の真ん中に並べ直す（2026-11-16）。
    /// 前は消したボタン（やり直し）の跡で間隔がばらばら（211・258・154・154px）で、いちばん上の「戻る」が左上の顔の絵に重なっていた。
    /// </summary>
    public static bool EvenMenuButtonSpacing = true;
    const float MenuButtonPitch = 138f;

    static void LayoutMenuButtonsEvenly(Transform menuRoot)
    {
        var list = new System.Collections.Generic.List<RectTransform>();
        foreach (Transform c in menuRoot)
        {
            if (!c.gameObject.activeSelf || c.GetComponent<Button>() == null) continue;
            var rt = c as RectTransform;
            if (rt == null || rt.anchorMin.x > 0.01f || rt.anchorMax.x > 0.01f) continue;   // 左の列のボタンだけ
            list.Add(rt);
        }
        if (list.Count < 2) return;
        list.Sort((a, b) => b.anchoredPosition.y.CompareTo(a.anchoredPosition.y));
        float top = (list.Count - 1) * MenuButtonPitch * 0.5f;
        for (int i = 0; i < list.Count; i++)
        {
            Vector2 p = list[i].anchoredPosition;
            list[i].anchoredPosition = new Vector2(p.x, top - i * MenuButtonPitch);
        }
    }

    void RefreshMenuFocus()
    {
        GameObject focusRoot = GetActiveMenuFocusRoot() ?? _menuRoot;
        if (focusRoot == null)
            return;

        if (focusRoot == _menuRoot && _menuRoot != null)
        {
            _menuDefaultFocus = ResolveDefaultMenuFocus(_menuRoot.transform);
            UiInputMode.FocusOrClear(focusRoot, _menuDefaultFocus);
        }
        else if (focusRoot == _settingsRoot && _settingsRoot != null)
        {
            Selectable defaultSettingsFocus = null;
            SettingsPanelController controller = _settingsRoot.GetComponent<SettingsPanelController>();
            if (controller != null)
                defaultSettingsFocus = controller.GetDefaultFocusSelectable();
            else
            {
                SettingsMenuPanel menu = _settingsRoot.GetComponentOrNull<SettingsMenuPanel>() ?? _settingsRoot.GetComponentInChildren<SettingsMenuPanel>(true);
                if (menu != null)
                    defaultSettingsFocus = menu.GetDefaultFocusSelectable();
            }

            if (defaultSettingsFocus != null)
                UiInputMode.FocusOrClear(null, defaultSettingsFocus);
            else
                UiInputMode.FocusOrClear(focusRoot, null);
        }
    }

    static Selectable ResolveDefaultMenuFocus(Transform menuRoot)
    {
        if (menuRoot == null)
            return null;

        Button setting = FindMenuButton(menuRoot, "SettingButton", "SettingsButton");
        if (setting != null && setting.isActiveAndEnabled && setting.interactable)
            return setting;

        Button back = FindMenuButton(menuRoot, "BackButton", "CloseButton", "ResumeButton");
        if (back != null && back.isActiveAndEnabled && back.interactable)
            return back;

        Selectable[] selectables = menuRoot.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
                continue;

            return selectable;
        }

        return null;
    }

    static void SnapMenuCursorToFirstSelectable(GameObject root)
    {
        if (root == null)
            return;

        CustomUiCursor cursor = CustomUiCursor.EnsureInstance();
        if (cursor == null)
            return;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
                continue;

            cursor.SnapToRectTransform(selectable.transform as RectTransform);
            return;
        }
    }

    static void EnsureUIEventSystem()
    {
        UiEventSystemUtility.EnsureSingleEventSystem();
    }

    void Close()
    {
        IsMenuOpen = false;
        PlayerInputModeState.SetSystemMenuOpen(false);
        if (_menuRoot != null)
            _menuRoot.SetActive(false);
        if (_settingsRoot != null)
            _settingsRoot.SetActive(false);
        _activatedMenuRoot = null;
        _activatedSettingsRoot = null;

        SetPlayerOperationPanelVisible(true);
        TryRestoreGameplayCursor();
    }

    void TryRestoreGameplayCursor()
    {
        UiCursorPolicy.ApplyGameplayCursorIfAllowed();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticStateOnLoad()
    {
        Instance = null;
        IsMenuOpen = false;
        SceneManager.sceneLoaded -= OnSceneLoadedTitleGuard;
        SceneManager.sceneLoaded += OnSceneLoadedTitleGuard;
    }

    /// <summary>
    /// タイトルへ戻ったら、経緯（演出中に ESC で開いた／シーンごと差し替わった 等）に関係なく
    /// システムメニューを必ず畳む。ここで開いたまま残すと、Instance が消えていると誰も閉じられない。
    /// </summary>
    static void OnSceneLoadedTitleGuard(Scene scene, LoadSceneMode mode)
    {
        if (!IsTitleSceneName(scene.name))
            return;

        ForceCloseForTitle(scene);
        UiCursorPolicy.ApplyMenuCursor();
    }

    static bool IsTitleSceneName(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
            return false;

        if (sceneName == TitleSceneIntent.TitleScene)
            return true;

        SystemMenuOverlay overlay = Instance;
        if (overlay == null || string.IsNullOrWhiteSpace(overlay.titleSceneName))
            return false;

        return sceneName == overlay.titleSceneName.Trim();
    }

    /// <summary>タイトル復帰時の強制クローズ。開いていたかどうかを問わず畳む。</summary>
    /// <summary>タイトル復帰時の強制クローズ。開いていたかどうかを問わず畳む。</summary>
    static void ForceCloseForTitle(Scene titleScene)
    {
        IsMenuOpen = false;
        QuitConfirmDialog.CloseIfOpen();

        SystemMenuOverlay overlay = Instance;
        if (overlay != null)
        {
            DeactivateOwnedPanel(overlay._activatedMenuRoot, titleScene);
            DeactivateOwnedPanel(overlay._activatedSettingsRoot, titleScene);
            DeactivateOwnedPanel(overlay._menuRoot, titleScene);
            DeactivateOwnedPanel(overlay._settingsRoot, titleScene);
            overlay._activatedMenuRoot = null;
            overlay._activatedSettingsRoot = null;
            overlay._menuDefaultFocus = null;
            overlay._playerOperationPanel = null;
        }

        DeactivateStrayMenuPanels(titleScene);

        // 演出中に抜けた場合、ブロックやポーズが立ったまま残ることがある。
        UiPanelStack.ForceClearAll();

        if (!WorldSimulationPause.IsTimeFrozen && !GameplayGuidePause.IsPaused)
            Time.timeScale = 1f;
    }

    static void DeactivateOwnedPanel(GameObject panel, Scene titleScene)
    {
        if (panel == null || !panel.activeSelf)
            return;

        // タイトルシーン自身のメニュー（はじめから／続きから 等）は閉じない。
        // SystemMenuPanel は名前が一意なので例外的に閉じる。
        if (panel.scene == titleScene && panel.name != "SystemMenuPanel")
            return;

        panel.SetActive(false);
    }

    /// <summary>
    /// タイトルシーン自身のパネル（タイトルメニュー等）は触らない。
    /// 持ち越されてきた（DontDestroyOnLoad / 常駐 Canvas 上の）メニュー・設定パネルだけを閉じる。
    /// SystemMenuPanel は名前が一意なのでタイトル側にあっても閉じる。
    /// </summary>
    static void DeactivateStrayMenuPanels(Scene titleScene)
    {
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null)
                continue;

            DeactivatePanelByName(canvas.transform, "SystemMenuPanel", titleScene, true);
            DeactivatePanelByName(canvas.transform, "MenuPanel", titleScene, false);
            DeactivatePanelByName(canvas.transform, "SettingsPanel", titleScene, false);
            DeactivatePanelByName(canvas.transform, "OptionPanel", titleScene, false);
        }
    }

    static void DeactivatePanelByName(Transform root, string panelName, Scene titleScene, bool includeTitleScene)
    {
        Transform tr = FindByNameRecursive(root, panelName);
        if (tr == null)
            return;

        if (!includeTitleScene && tr.gameObject.scene == titleScene)
            return;

        if (tr.gameObject.activeSelf)
            tr.gameObject.SetActive(false);
    }

    /// <summary>
    /// ゲームを終了する。<b>保存はしない。</b>
    ///
    /// <para>
    /// セーブは層・拠点に入ったときだけ（<see cref="GameSessionState.SaveCheckpoint"/>）。
    /// 次に Continue すると、最後に入った層（拠点）の入口から始まる。
    /// その層に入ってからの記録は残らないので、やめる前に確認を出す。
    /// </para>
    /// </summary>
    public void OnClickQuitGame()
    {
        ConfirmLeaveThen(toTitle: false, QuitGameWithoutSaving);
    }

    static void QuitGameWithoutSaving()
    {
        Debug.Log("[SystemMenu] ゲームを終了します（保存はしない。次は最後に入った層・拠点から）。");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    /// <summary>
    /// ラン中なら「この層に入ってからの記録は残りません」と確認してから <paramref name="leave"/> を呼ぶ。
    /// ラン中でなければ（デバッグ起動など）確認せずにそのまま呼ぶ。
    /// </summary>
    void ConfirmLeaveThen(bool toTitle, System.Action leave)
    {
        string body = BuildLeaveWarningBody();
        if (body == null)
        {
            leave?.Invoke();
            return;
        }

        QuitConfirmDialog.Show(
            transform,
            GameStrings.Get(toTitle ? "quit_confirm.heading.to_title" : "quit_confirm.heading.quit"),
            body,
            GameStrings.Get(toTitle ? "quit_confirm.confirm.to_title" : "quit_confirm.confirm.quit"),
            leave,
            () =>
            {
                if (!IsMenuOpen)
                    return;
                UiCursorPolicy.ApplyMenuCursor();
                RefreshMenuFocus();
            });
    }

    static string BuildLeaveWarningBody()
    {
        GameSessionState session = GameSessionState.Instance;
        GameSlotSaveData save = session != null && session.HasActiveSlot ? session.ActiveSave : null;
        if (save == null || !save.HasActiveRun)
            return null;

        RunSaveData run = save.run;
        if (run.phase == RunPhase.InDungeon)
            return GameStrings.Format("quit_confirm.body.dungeon", Mathf.Max(0, run.dungeonDepth) + 1);

        if (run.phase == RunPhase.AtGuildHub)
            return GameStrings.Get("quit_confirm.body.hub");

        return null;
    }

    /// <summary>メニューからタイトルシーンへ戻る（Single 読み込み）。保存はしない。確認を出してから戻る。</summary>
    public void OnClickReturnToTitle()
    {
        ConfirmLeaveThen(toTitle: true, ReturnToTitleWithoutSaving);
    }

    void ReturnToTitleWithoutSaving()
    {
        CloseMenuForSceneTransition();
        TitleSceneIntent.Clear();
        PlayerSpawnUtility.ClearPreferredSpawn();

        string scene = string.IsNullOrWhiteSpace(titleSceneName)
            ? TitleSceneIntent.TitleScene
            : titleSceneName.Trim();

        SceneFlowCoordinator coord = SceneFlowCoordinator.Instance;
        if (coord != null)
            coord.RequestFullGameRestartFromSceneName(scene);
        else
        {
            PersistentSceneLoadFlow.TearDownAllGameplayHosts();
            SceneManager.LoadScene(scene, LoadSceneMode.Single);
        }
    }

    /// <summary> メニューからゲーム全体をブートストラップ相当へ再読み込み（<see cref="BossDefeatReloadDungeonScene"/> と同系）。 </summary>
    public void OnClickRestart()
    {
        CloseMenuForSceneTransition();

        string byName = restartBootstrapSceneName != null ? restartBootstrapSceneName.Trim() : string.Empty;
        SceneFlowCoordinator coord = SceneFlowCoordinator.Instance;
        if (!string.IsNullOrEmpty(byName))
        {
            if (coord != null)
                coord.RequestFullGameRestartFromSceneName(byName);
            else
            {
                PersistentSceneLoadFlow.TearDownAllGameplayHosts();
                SceneManager.LoadScene(byName, LoadSceneMode.Single);
            }
            return;
        }

        if (coord != null)
            coord.RequestFullGameRestartFromBuildIndex(restartFallbackBuildIndex);
        else
        {
            PersistentSceneLoadFlow.TearDownAllGameplayHosts();
            SceneManager.LoadScene(restartFallbackBuildIndex, LoadSceneMode.Single);
        }
    }

    public void OnClickCloseMenu()
    {
        Close();
    }

    public void OnClickOpenSettings()
    {
        if (GameSettings.SettingsOnlyOnTitle)
        {
            Debug.Log("[SystemMenuOverlay] " + GameStrings.Get("menu.settings_title_only"));
            return;
        }

        if (!EnsureSettingsRootResolved())
        {
            if (!_warnedSettingsRootMissingOnce)
            {
                _warnedSettingsRootMissingOnce = true;
                Debug.LogWarning(
                    "[SystemMenuOverlay] 設定パネル（SettingsPanel）を解決できませんでした。Main Canvas 配下に SettingsPanel があるか、" +
                    "Inspector の settingsRootOverride を割り当ててください。メニュー用 MenuPanel も見つからないとフォールバック生成もできません。",
                    this);
            }
            return;
        }

        if (_menuRoot != null)
            _menuRoot.SetActive(false);
        if (_settingsRoot != null)
        {
            UiPanelStack.BringPanelToFront(_settingsRoot);            _activatedSettingsRoot = _settingsRoot;

            EnsureSettingsButtonsWired(_settingsRoot.transform);
            SetPlayerOperationPanelVisible(false);

            SettingsPanelController controller = _settingsRoot.GetComponent<SettingsPanelController>();
            if (controller != null)
            {
                controller.Open();
            }
            else
            {
                _settingsRoot.SetActive(true);
                _settingsRoot.GetComponent<SettingsMenuPanel>()?.ShowPlayPanel();
                RefreshMenuFocus();
                SnapMenuCursorToFirstSelectable(_settingsRoot);
            }
        }
    }

    public void OnClickBackToMenu()
    {
        if (_settingsRoot != null)
            _settingsRoot.SetActive(false);
        _activatedSettingsRoot = null;
        SetPlayerOperationPanelVisible(true);
        if (_menuRoot != null)
        {
            _menuRoot.SetActive(true);
            _activatedMenuRoot = _menuRoot;
            RefreshMenuFocus();
            SnapMenuCursorToFirstSelectable(_menuRoot);
        }
    }

    bool EnsureMenuRootResolved()
    {
        if (_menuRoot != null)
            return true;

        if (menuRootOverride != null)
        {
            _menuRoot = menuRootOverride;
            return true;
        }

        _menuRoot = FindPrebuiltMenuRoot();
        return _menuRoot != null;
    }

    // --- ボタン自動結線（Prefab の OnClick 未設定対策） ---
    void EnsureMenuButtonsWired(Transform menuRoot)
    {
        if (menuRoot == null) return;

        // よくある命名ゆれに対応
        BindButtonIfMissing(menuRoot, "BackButton", OnClickCloseMenu);
        BindButtonIfMissing(menuRoot, "CloseButton", OnClickCloseMenu);
        BindButtonIfMissing(menuRoot, "ResumeButton", OnClickCloseMenu);

        BindButtonIfMissing(menuRoot, "RestartButton", OnClickRestart);

        BindButtonIfMissing(menuRoot, "FinishButton", OnClickQuitGame);
        BindButtonIfMissing(menuRoot, "QuitButton", OnClickQuitGame);
        BindButtonIfMissing(menuRoot, "ExitButton", OnClickQuitGame);

        BindButtonIfMissing(menuRoot, "SettingsButton", OnClickOpenSettings);
        BindButtonIfMissing(menuRoot, "SettingButton", OnClickOpenSettings);
        BindButtonIfMissing(menuRoot, "OptionButton", OnClickOpenSettings);

        if (GameSettings.SettingsOnlyOnTitle)
            HideMenuButton(menuRoot, "SettingsButton", "SettingButton", "OptionButton");

        BindButtonIfMissing(menuRoot, "TitleButton", OnClickReturnToTitle);
        BindButtonIfMissing(menuRoot, "ReturnToTitleButton", OnClickReturnToTitle);
        BindButtonIfMissing(menuRoot, "BackToTitleButton", OnClickReturnToTitle);

        EnsureWishlistMenuButton(menuRoot);

        ApplyMenuButtonLabels(menuRoot);
        EnsureMenuButtonChrome(menuRoot);
        WireSystemMenuNavigation(menuRoot);
        _menuDefaultFocus = ResolveDefaultMenuFocus(menuRoot);
    }

    /// <summary>
    /// ボタン文言を GameStrings から当て直す。
    /// シーンに直接書いた文字列だと言語切替で取り残されるうえ、
    /// 「セーブして終了」のような文言変更のたびにシーンを開くことになる。
    /// </summary>
    static void ApplyMenuButtonLabels(Transform menuRoot)
    {
        SetMenuButtonLabel(menuRoot, "menu.quit", "FinishButton", "QuitButton", "ExitButton");
        SetMenuButtonLabel(menuRoot, "menu.to_title", "TitleButton", "ReturnToTitleButton", "BackToTitleButton");
        SetMenuButtonLabel(menuRoot, "menu.settings", "SettingsButton", "SettingButton", "OptionButton");
    }

    static void SetMenuButtonLabel(Transform menuRoot, string stringKey, params string[] buttonNames)
    {
        Button button = FindMenuButton(menuRoot, buttonNames);
        if (button == null)
            return;

        var label = button.GetComponentInChildren<TMPro.TMP_Text>(true);
        if (label != null)
            label.text = GameStrings.Get(stringKey);
    }

    const string WishlistMenuButtonName = "WishlistButton";

    /// <summary>ウィッシュリストのボタンの文字をパネル内に収め直す。ボタンを作ったときだけ入る。</summary>
    System.Action _refitWishlistLabel;

    /// <summary>
    /// 体験版 (Steam) のときだけ、「タイトルに戻る」と「ゲームを終了」のあいだにウィッシュリストのボタンを差し込む。
    /// やめる直前に目に入る位置。「タイトルに戻る」を複製するので見た目は他の項目と揃う。
    /// 一度作ったら作り直さない（Open のたびにこの関数を通るため）。
    /// </summary>
    void EnsureWishlistMenuButton(Transform menuRoot)
    {
        if (!WishlistPrompt.IsAvailable || menuRoot == null)
            return;

        if (FindMenuButton(menuRoot, WishlistMenuButtonName) != null)
            return;

        Button title = FindMenuButton(menuRoot, "TitleButton", "ReturnToTitleButton", "BackToTitleButton");
        if (title == null)
            return;

        var titleRect = (RectTransform)title.transform;
        GameObject clone = Instantiate(title.gameObject, titleRect.parent, false);
        clone.name = WishlistMenuButtonName;
        clone.transform.SetSiblingIndex(titleRect.GetSiblingIndex() + 1);

        // 縦の並びは anchoredPosition.y で決まる（WireSystemMenuNavigation も y で並べる）。
        // 「ゲームを終了」が下にあればその中間、無ければ一段下に置く。
        float y = titleRect.anchoredPosition.y - 80f;
        Button quit = FindMenuButton(menuRoot, "FinishButton", "QuitButton", "ExitButton");
        if (quit != null && quit.transform.parent == titleRect.parent)
        {
            float quitY = ((RectTransform)quit.transform).anchoredPosition.y;
            if (quitY < titleRect.anchoredPosition.y)
                y = (titleRect.anchoredPosition.y + quitY) * 0.5f;
        }

        var rect = (RectTransform)clone.transform;
        rect.anchoredPosition = new Vector2(titleRect.anchoredPosition.x, y);

        Button button = clone.GetComponent<Button>();
        // 複製元（タイトルに戻る）の OnClick を持ち越さない。持ち越すと押した瞬間にタイトルへ戻ってしまう。
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(OnClickWishlist);

        // 「タイトルに戻る」の枠のままだと文言が長くて 2 行に折り返すので、1 行に保ち、押せる範囲も文言の幅に広げる。
        TMP_Text label = clone.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
        }

        LocalizedText localized = clone.GetComponentInChildren<LocalizedText>(true);
        if (localized != null)
            localized.SetKey(WishlistPrompt.ButtonLabelKey);
        else if (label != null)
            label.text = WishlistPrompt.ButtonLabel;

        if (label != null)
        {
            float baseFontSize = label.fontSize;
            float baseWidth = rect.sizeDelta.x;

            // 元の大きさから測り直す。Awake の時点ではキャンバスの拡大がまだ効いておらず正しく測れないので、
            // メニューを開くたび（Open）と言語を切り替えたときに呼ぶ。
            _refitWishlistLabel = () =>
            {
                if (label == null || rect == null)
                    return;
                label.fontSize = baseFontSize;
                rect.sizeDelta = new Vector2(baseWidth, rect.sizeDelta.y);
                FitWishlistLabelInsidePanel(rect, label);
            };

            if (localized != null)
                localized.TextRefreshed += _ => _refitWishlistLabel?.Invoke();
        }
    }

    /// <summary>
    /// メニューの項目は画面の左寄りに中央揃えで置かれているので、長い文言は左端で切れる。
    /// パネルの左端（余白込み）に収まるまで文字を小さくし、押せる範囲は文言の幅に合わせる。
    /// 日本語「ウィッシュリストに追加」で切れた（英語は収まる）。
    /// </summary>
    static void FitWishlistLabelInsidePanel(RectTransform buttonRect, TMP_Text label)
    {
        const float EdgeMarginRatio = 0.02f;   // パネル幅に対する左右の余白

        float preferred = label.GetPreferredValues(label.text).x;
        var parentRect = buttonRect.parent as RectTransform;

        // ワールド座標で比べる（CanvasScaler の反映前後やボタンの拡大率に左右されない）。
        if (parentRect != null && preferred > 1f)
        {
            var corners = new Vector3[4];
            parentRect.GetWorldCorners(corners);
            float left = corners[0].x;
            float right = corners[2].x;
            float margin = (right - left) * EdgeMarginRatio;
            float centerX = buttonRect.TransformPoint(buttonRect.rect.center).x;
            float halfRoomWorld = Mathf.Min(centerX - left, right - centerX) - margin;

            float worldPerLocal = Mathf.Abs(label.rectTransform.lossyScale.x);
            if (halfRoomWorld > 0f && worldPerLocal > 0.0001f)
            {
                float room = halfRoomWorld * 2f / worldPerLocal;
                if (preferred > room)
                {
                    label.fontSize *= room / preferred;
                    preferred = room;
                }
            }
        }

        // 文字の枠はボタンより左右の余白ぶん狭いので、その余白も足す（ポルトガル語で文字が枠を 20 はみ出していた 2026-11-15）
        float pad = Mathf.Max(12f, buttonRect.rect.width - label.rectTransform.rect.width + 4f);
        float width = Mathf.Max(buttonRect.sizeDelta.x, preferred + pad);
        buttonRect.sizeDelta = new Vector2(width, buttonRect.sizeDelta.y);
    }

    /// <summary>メニューは開いたまま（ゲームは止まったまま）ストアを開く。</summary>
    public void OnClickWishlist()
    {
        WishlistPrompt.Open(WishlistPrompt.PlacementPause);
    }

    static void EnsureMenuButtonChrome(Transform menuRoot)
    {
        WireMenuButtonChrome(FindMenuButton(menuRoot, "BackButton", "CloseButton", "ResumeButton"));
        WireMenuButtonChrome(FindMenuButton(menuRoot, "SettingButton", "SettingsButton", "OptionButton"));
        WireMenuButtonChrome(FindMenuButton(menuRoot, "TitleButton", "ReturnToTitleButton", "BackToTitleButton"));
        WireMenuButtonChrome(FindMenuButton(menuRoot, "FinishButton", "QuitButton", "ExitButton"));
        WireMenuButtonChrome(FindMenuButton(menuRoot, "RestartButton"));
        WireMenuButtonChrome(FindMenuButton(menuRoot, WishlistMenuButtonName));
    }

    static void WireMenuButtonChrome(Button button)
    {
        if (button == null || !button.gameObject.activeInHierarchy)
            return;

        button.transition = Selectable.Transition.None;

        if (button.GetComponent<UiTextMenuButton>() == null)
            button.gameObject.AddComponent<UiTextMenuButton>();

        if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
            button.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    static void WireSystemMenuNavigation(Transform menuRoot)
    {
        var buttons = new System.Collections.Generic.List<Button>(6);
        TryAddMenuNavButton(menuRoot, buttons, "BackButton", "CloseButton", "ResumeButton");
        TryAddMenuNavButton(menuRoot, buttons, "SettingButton", "SettingsButton", "OptionButton");
        TryAddMenuNavButton(menuRoot, buttons, "TitleButton", "ReturnToTitleButton", "BackToTitleButton");
        TryAddMenuNavButton(menuRoot, buttons, "FinishButton", "QuitButton", "ExitButton");
        TryAddMenuNavButton(menuRoot, buttons, "RestartButton");
        TryAddMenuNavButton(menuRoot, buttons, WishlistMenuButtonName);

        if (buttons.Count == 0)
            return;

        buttons.Sort(CompareMenuButtonVerticalOrder);

        for (int i = 0; i < buttons.Count; i++)
        {
            Button button = buttons[i];
            if (button == null)
                continue;

            Selectable up = i > 0 ? buttons[i - 1] : null;
            Selectable down = i < buttons.Count - 1 ? buttons[i + 1] : null;

            Navigation nav = button.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = up;
            nav.selectOnDown = down;
            nav.selectOnLeft = null;
            nav.selectOnRight = null;
            button.navigation = nav;
        }
    }

    static int CompareMenuButtonVerticalOrder(Button a, Button b)
    {
        float ay = GetMenuButtonSortY(a);
        float by = GetMenuButtonSortY(b);
        return by.CompareTo(ay);
    }

    static float GetMenuButtonSortY(Button button)
    {
        if (button == null)
            return float.MinValue;

        RectTransform rt = button.transform as RectTransform;
        return rt != null ? rt.anchoredPosition.y : button.transform.localPosition.y;
    }

    static void TryAddMenuNavButton(Transform menuRoot, System.Collections.Generic.List<Button> buttons, params string[] names)
    {
        Button button = FindMenuButton(menuRoot, names);
        if (button == null || !button.gameObject.activeInHierarchy || !button.interactable)
            return;

        if (!buttons.Contains(button))
            buttons.Add(button);
    }

    static Button FindMenuButton(Transform menuRoot, params string[] names)
    {
        if (menuRoot == null || names == null)
            return null;

        for (int i = 0; i < names.Length; i++)
        {
            Transform tr = FindByNameRecursive(menuRoot, names[i]);
            if (tr == null)
                continue;

            Button button = tr.GetComponent<Button>();
            if (button != null)
                return button;
        }

        return null;
    }

    void CloseMenuForSceneTransition()
    {
        if (_menuRoot != null)
            _menuRoot.SetActive(false);
        if (_settingsRoot != null)
            _settingsRoot.SetActive(false);
        _activatedMenuRoot = null;
        _activatedSettingsRoot = null;
        IsMenuOpen = false;
        PlayerInputModeState.SetSystemMenuOpen(false);

        // Pop で GameplayMenuPause が再評価して timeScale を戻す。ここでの直書きは保険。
        // ロード側が時間を止めている区間で 1 に戻すと、ロード演出の停止が壊れる。
        if (!WorldSimulationPause.IsTimeFrozen && !GameplayGuidePause.IsPaused)
            Time.timeScale = 1f;
    }

    public static void CloseIfOpen()
    {
        if (Instance == null || !IsMenuOpen)
            return;

        Instance.CloseMenuForSceneTransition();
    }

    void EnsureSettingsButtonsWired(Transform settingsRoot)
    {
        if (settingsRoot == null) return;
        BindButtonIfMissing(settingsRoot, "BackButton", OnClickBackToMenu);
        BindButtonIfMissing(settingsRoot, "CloseButton", OnClickBackToMenu);
        BindButtonIfMissing(settingsRoot, "MenuButton", OnClickBackToMenu);
        SettingsPanelBootstrap.Prepare(settingsRoot);
    }

    void BindButtonIfMissing(Transform root, string buttonName, UnityEngine.Events.UnityAction action)
    {
        if (root == null || string.IsNullOrEmpty(buttonName) || action == null) return;
        var tr = FindByNameRecursive(root, buttonName);
        if (tr == null) return;
        var btn = tr.GetComponent<Button>();
        if (btn == null) return;
        if (HasValidPersistentOnClick(btn)) return;
        btn.onClick.AddListener(action);
    }

    static bool HasValidPersistentOnClick(Button button)
    {
        if (button == null) return false;
        int count = button.onClick.GetPersistentEventCount();
        for (int i = 0; i < count; i++)
        {
            var target = button.onClick.GetPersistentTarget(i);
            var method = button.onClick.GetPersistentMethodName(i);
            if (target != null && !string.IsNullOrEmpty(method))
                return true;
        }
        return false;
    }

    static Transform FindByNameRecursive(Transform root, string name)
    {
        if (root == null || string.IsNullOrEmpty(name)) return null;
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i);
            if (c.name == name) return c;
            var found = FindByNameRecursive(c, name);
            if (found != null) return found;
        }
        return null;
    }

    static void HideMenuButton(Transform root, params string[] buttonNames)
    {
        if (root == null || buttonNames == null)
            return;

        for (int i = 0; i < buttonNames.Length; i++)
        {
            Transform tr = FindByNameRecursive(root, buttonNames[i]);
            if (tr != null)
                tr.gameObject.SetActive(false);
        }
    }

    void WarnMenuRootMissingOnce()
    {
        if (_missingMenuRootWarned)
            return;
        _missingMenuRootWarned = true;
        Debug.LogWarning("[SystemMenuOverlay] メニューパネル（SystemMenuPanel / MenuPanel）が見つかりません。Main Canvas 直下に配置するか menuRootOverride を指定してください。", this);
    }

    GameObject FindPrebuiltMenuRoot()
    {
        Transform direct = transform.Find("SystemMenuPanel");
        if (direct != null)
            return direct.gameObject;
        direct = transform.Find("MenuPanel");
        if (direct != null)
            return direct.gameObject;

        Transform nested = transform.Find("SystemMenuDriver/SystemMenuPanel");
        if (nested != null)
            return nested.gameObject;
        nested = transform.Find("SystemMenuDriver/MenuPanel");
        if (nested != null)
            return nested.gameObject;

        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas c = canvases[i];
            if (c == null || c.name != "Main Canvas")
                continue;
            Transform underMainCanvas = FindByNameRecursive(c.transform, "SystemMenuPanel");
            if (underMainCanvas != null) return underMainCanvas.gameObject;
            underMainCanvas = FindByNameRecursive(c.transform, "MenuPanel");
            if (underMainCanvas != null) return underMainCanvas.gameObject;
        }

        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas c = canvases[i];
            if (c == null)
                continue;
            Transform panel = FindByNameRecursive(c.transform, "SystemMenuPanel");
            if (panel != null) return panel.gameObject;
            panel = FindByNameRecursive(c.transform, "MenuPanel");
            if (panel != null) return panel.gameObject;
        }

        return null;
    }

    bool EnsureSettingsRootResolved()
    {
        if (_settingsRoot != null)
            return true;

        if (settingsRootOverride != null)
        {
            _settingsRoot = settingsRootOverride;
            return true;
        }

        _settingsRoot = FindPrebuiltSettingsRoot();
        if (_settingsRoot == null && !_warnedSettingsRootMissingOnce)
        {
            _warnedSettingsRootMissingOnce = true;
            Debug.LogError(
                "[SystemMenuOverlay] SettingsPanel が見つかりません。Main Canvas に手置きするか settingsRootOverride を設定してください。",
                this);
        }

        return _settingsRoot != null;
    }

    void SetPlayerOperationPanelVisible(bool visible)
    {
        if (visible)
            return;

        if (!EnsurePlayerOperationPanelResolved())
            return;

        _playerOperationPanel.SetActive(false);
    }

    bool EnsurePlayerOperationPanelResolved()
    {
        if (_playerOperationPanel != null)
            return true;

        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null || canvas.name != "Main Canvas")
                continue;

            Transform panel = FindByNameRecursive(canvas.transform, "PlayerOperationPanel");
            if (panel != null)
            {
                _playerOperationPanel = panel.gameObject;
                return true;
            }
        }

        return false;
    }

    GameObject FindPrebuiltSettingsRoot()
    {
        Transform direct = transform.Find("SettingsPanel");
        if (direct != null) return direct.gameObject;
        direct = transform.Find("OptionPanel");
        if (direct != null) return direct.gameObject;

        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas c = canvases[i];
            if (c == null || c.name != "Main Canvas")
                continue;
            Transform p = FindByNameRecursive(c.transform, "SettingsPanel");
            if (p != null) return p.gameObject;
            p = FindByNameRecursive(c.transform, "OptionPanel");
            if (p != null) return p.gameObject;
        }
        return null;
    }
}
