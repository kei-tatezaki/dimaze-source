using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// UI モードに応じて Player / UI アクションマップを切り替え、カーソル方針を同期する。
/// </summary>
[DefaultExecutionOrder(-450)]
[DisallowMultipleComponent]
public class PlayerInputMapRouter : MonoBehaviour
{
    public static PlayerInputMapRouter Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootstrapIfMissing()
    {
        if (!Application.isPlaying)
            return;

        if (FindAnyObjectByType<PlayerInputMapRouter>(FindObjectsInactive.Include) != null)
            return;

        var go = new GameObject(nameof(PlayerInputMapRouter));
        DontDestroyOnLoad(go);
        go.AddComponent<PlayerInputMapRouter>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        PlayerInputModeState.ModeChanged += OnModeChanged;
        UiPanelStack.Changed += OnPanelStackChanged;
        GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void Start()
    {
        ApplyForCurrentState();
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        PlayerInputModeState.ModeChanged -= OnModeChanged;
        UiPanelStack.Changed -= OnPanelStackChanged;
        GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
        if (Instance == this)
            Instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyForCurrentState();

    void OnModeChanged(PlayerInputModeState.Mode _) => ApplyForCurrentState();

    void OnPanelStackChanged() => ApplyForCurrentState();

    void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _) => ApplyForCurrentState();

    void ApplyForCurrentState()
    {
        bool menuLike = UiCursorPolicy.ShouldUseMenuCursor();
        ProjectInputActions.SetPlayerMapEnabled(!menuLike);
        ProjectInputActions.SetUiMapEnabled(menuLike);
        UiCursorPolicy.ApplyForCurrentMode();

        if (menuLike)
            UiEventSystemUtility.EnsureSingleEventSystem();
    }
}
