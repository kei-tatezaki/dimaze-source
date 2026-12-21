using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif
/// <summary>
/// EventSystem は Persistent ブートストラップに1つだけ置き、Additive シーン側は読み込み前に無効化する。
/// </summary>
public static class UiEventSystemUtility
{
    static bool applicationQuitting;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetQuitFlag()
    {
        applicationQuitting = false;
        Application.quitting -= HandleApplicationQuitting;
        Application.quitting += HandleApplicationQuitting;
    }

    static void HandleApplicationQuitting() => applicationQuitting = true;

    public static EventSystem EnsureSingleEventSystem()
    {
        return EnforceSingleEventSystemImmediate();
    }

    /// <summary>
    /// 余剰 EventSystem を無効化・破棄する。
    /// </summary>
    public static EventSystem EnforceSingleEventSystemImmediate()
    {
        if (!Application.isPlaying || applicationQuitting)
            return EventSystem.current;

        var systems = Object.FindObjectsByType<EventSystem>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        if (systems == null || systems.Length == 0)
            return EventSystem.current;

        if (systems.Length == 1)
        {
            EnsureInputModule(systems[0]);
            ActivateEventSystem(systems[0]);
            return systems[0];
        }

        EventSystem keep = PickPrimary(systems);
        for (int i = 0; i < systems.Length; i++)
        {
            EventSystem es = systems[i];
            if (es == null || es == keep)
                continue;
            RemoveEventSystem(es);
        }

        EnsureInputModule(keep);
        ActivateEventSystem(keep);
        return keep;
    }

    static EventSystem CreateRuntimeEventSystem()
    {
        if (!Application.isPlaying || applicationQuitting)
            return EventSystem.current;

        var go = new GameObject("EventSystem");
        var es = go.AddComponent<EventSystem>();
        EnsureInputModule(es);
        ActivateEventSystem(es);
        return es;
    }

    static void ActivateEventSystem(EventSystem es)
    {
        if (es == null)
            return;
        if (!es.gameObject.activeSelf)
            es.gameObject.SetActive(true);
        if (!es.enabled)
            es.enabled = true;
    }

    /// <summary>
    /// Additive 読み込みで allowSceneActivation=false のあいだに呼び、既存 EventSystem があるとき追加シーン側を止める。
    /// </summary>
    public static void SuppressDuplicateEventSystemsInSceneBeforeActivation(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        EventSystem[] activeElsewhere = Object.FindObjectsByType<EventSystem>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        bool hasActiveOutsideScene = false;
        for (int i = 0; i < activeElsewhere.Length; i++)
        {
            EventSystem es = activeElsewhere[i];
            if (es != null && es.gameObject.scene != scene)
            {
                hasActiveOutsideScene = true;
                break;
            }
        }

        if (!hasActiveOutsideScene)
            return;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int r = 0; r < roots.Length; r++)
        {
            EventSystem[] inScene = roots[r].GetComponentsInChildren<EventSystem>(true);
            for (int i = 0; i < inScene.Length; i++)
            {
                EventSystem es = inScene[i];
                if (es == null)
                    continue;
                es.enabled = false;
                es.gameObject.SetActive(false);
            }
        }
    }

    static void RemoveEventSystem(EventSystem es)
    {
        if (es == null)
            return;
        GameObject go = es.gameObject;
        es.enabled = false;
        if (go != null)
            go.SetActive(false);
        if (!Application.isPlaying)
            Object.DestroyImmediate(go);
        else
            Object.Destroy(go);
    }

    static EventSystem PickPrimary(EventSystem[] systems)
    {
        EventSystem best = systems[0];
        int bestScore = Score(best);
        for (int i = 1; i < systems.Length; i++)
        {
            int s = Score(systems[i]);
            if (s > bestScore)
            {
                bestScore = s;
                best = systems[i];
            }
        }
        return best;
    }

    static int Score(EventSystem es)
    {
        if (es == null)
            return -1;
        int score = 0;
        if (es.isActiveAndEnabled)
            score += 2;
        if (es.GetComponent<BaseInputModule>() != null)
            score += 2;
        if (es.gameObject.scene.IsValid())
        {
            string sceneName = es.gameObject.scene.name;
            if (sceneName.IndexOf("Persistent", System.StringComparison.OrdinalIgnoreCase) >= 0
                || sceneName.IndexOf("Bootstrap", System.StringComparison.OrdinalIgnoreCase) >= 0)
                score += 8;
            else if (sceneName != "DontDestroyOnLoad")
                score += 2;
            else
                score -= 2;
        }
        return score;
    }

    static void EnsureInputModule(EventSystem es)
    {
        if (es == null)
            return;

        BaseInputModule existing = es.GetComponent<BaseInputModule>();
#if ENABLE_INPUT_SYSTEM
        if (existing is InputSystemUIInputModule inputModule)
        {
            WireInputModuleActions(inputModule);
            return;
        }

        if (existing != null && existing is not InputSystemUIInputModule)
        {
            if (!Application.isPlaying)
                Object.DestroyImmediate(existing);
            else
                Object.Destroy(existing);
        }

        inputModule = es.gameObject.AddComponent<InputSystemUIInputModule>();
        WireInputModuleActions(inputModule);
#else
        if (existing != null)
            return;
        es.gameObject.AddComponent<StandaloneInputModule>();
#endif
    }

#if ENABLE_INPUT_SYSTEM
    static InputActionReference fallbackMoveRef;
    static InputActionReference fallbackSubmitRef;
    static InputActionReference fallbackCancelRef;
    static InputActionReference fallbackPointRef;
    static InputActionReference fallbackLeftClickRef;
    static InputActionReference projectMoveRef;
    static InputActionReference projectSubmitRef;
    static InputActionReference projectCancelRef;
    static InputActionReference projectPointRef;
    static InputActionReference projectLeftClickRef;
    static bool deselectOnBackgroundClickBackupCaptured;
    static bool deselectOnBackgroundClickBackup = true;

    static void WireInputModuleActions(InputSystemUIInputModule module)
    {
        if (module == null)
            return;

        // シーンに保存された参照は InputSystem パッケージ既定アセット（Submit=A / Cancel=B 固定）を指している。
        // 決定・キャンセルの割り当てをプロジェクトのアセットへ一本化する。
        if (InputSystem.actions != null && module.actionsAsset != InputSystem.actions)
            module.actionsAsset = InputSystem.actions;

        CaptureModuleActionBackups(module);

        ApplyUiNavigationEnabled(module, uiNavigationEnabled);
        module.enabled = true;
    }

    static bool uiNavigationEnabled;

    /// <summary>
    /// EventSystem の move / submit / cancel を有効化する（タイトル等のパッド選択式 UI）。
    /// 無効時は CustomUiCursor のポインター操作に任せる。
    /// </summary>
    public static void SetUiNavigationEnabled(bool enabled)
    {
        uiNavigationEnabled = enabled;

        EventSystem es = EnsureSingleEventSystem();
        if (es == null)
            return;

        var module = es.GetComponent<InputSystemUIInputModule>();
        if (module != null)
            ApplyUiNavigationEnabled(module, enabled);
    }

    static void CaptureModuleActionBackups(InputSystemUIInputModule module)
    {
        if (module == null)
            return;

        if (module.move != null && fallbackMoveRef == null)
            fallbackMoveRef = module.move;
        if (module.submit != null && fallbackSubmitRef == null)
            fallbackSubmitRef = module.submit;
        if (module.cancel != null && fallbackCancelRef == null)
            fallbackCancelRef = module.cancel;
        if (module.point != null && fallbackPointRef == null)
            fallbackPointRef = module.point;
        if (module.leftClick != null && fallbackLeftClickRef == null)
            fallbackLeftClickRef = module.leftClick;

        if (!deselectOnBackgroundClickBackupCaptured)
        {
            deselectOnBackgroundClickBackup = module.deselectOnBackgroundClick;
            deselectOnBackgroundClickBackupCaptured = true;
        }
    }

    static void ApplyUiNavigationEnabled(InputSystemUIInputModule module, bool enabled)
    {
        if (module == null)
            return;

        CaptureModuleActionBackups(module);

        // Point は位置用に常時。Click はモードで担当を分ける:
        // - Selection（パッド）: EventSystem がマウスクリックも受け取る
        // - Pointer（キーマウ）: CustomUiCursor がクリック担当（二重発火防止で leftClick は切る）
        module.point = ResolveRef(ref projectPointRef, ProjectInputActions.UiPoint, fallbackPointRef);

        if (enabled)
        {
            ProjectInputActions.SetUiMapEnabled(true);
            module.move = ResolveRef(ref projectMoveRef, ProjectInputActions.UiNavigate, fallbackMoveRef);
            module.submit = ResolveRef(ref projectSubmitRef, ProjectInputActions.UiSubmit, fallbackSubmitRef);
            module.cancel = ResolveRef(ref projectCancelRef, ProjectInputActions.UiCancel, fallbackCancelRef);
            module.leftClick = ResolveRef(ref projectLeftClickRef, ProjectInputActions.UiClick, fallbackLeftClickRef);
            module.deselectOnBackgroundClick = false;
        }
        else
        {
            module.move = null;
            module.submit = null;
            module.cancel = null;
            // CustomUiCursor があるキーマウではクリックをカーソル側に任せる
            bool cursorOwnsClick = CustomUiCursor.Instance != null;
            module.leftClick = cursorOwnsClick
                ? null
                : ResolveRef(ref projectLeftClickRef, ProjectInputActions.UiClick, fallbackLeftClickRef);
            module.deselectOnBackgroundClick = deselectOnBackgroundClickBackup;
        }
    }

    /// <summary>プロジェクトのアクションを最優先で使い、取得できないときだけ元の参照へ戻す。</summary>
    static InputActionReference ResolveRef(ref InputActionReference cache, InputAction action, InputActionReference fallback)
    {
        if (action == null)
            return cache != null ? cache : fallback;

        if (cache == null || cache.action != action)
            cache = InputActionReference.Create(action);

        return cache;
    }
#endif

    /// <summary>ゲームパッド操作向けに、指定ルート内の最初の Selectable をフォーカスする。</summary>
    public static void FocusFirstSelectable(GameObject root)
    {
        if (root == null)
            return;

        EventSystem es = EnsureSingleEventSystem();
        if (es == null)
            return;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
                continue;

            es.SetSelectedGameObject(selectable.gameObject);
            return;
        }
    }

    public static void FocusSelectable(Selectable selectable)
    {
        if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
            return;

        EventSystem es = EnsureSingleEventSystem();
        if (es == null)
            return;

        es.SetSelectedGameObject(selectable.gameObject);
    }

    public static void ClearSelected()
    {
        EventSystem es = EventSystem.current;
        if (es != null)
            es.SetSelectedGameObject(null);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AfterSceneLoadDedupeEventSystems() => EnsureSingleEventSystem();
}
