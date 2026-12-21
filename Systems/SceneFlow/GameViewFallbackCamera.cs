using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Display 1 に有効な Camera が無い間、黒クリアだけ行うカメラ。
/// Unity の「No cameras rendering」表示がロード UI の上に出るのを防ぐ。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class GameViewFallbackCamera : MonoBehaviour
{
    const int FallbackDepth = -100;
    const float WatchIntervalSeconds = 0.12f;

    static GameViewFallbackCamera s_instance;

    Camera _camera;
    int _loadHoldCount;
    Coroutine _watchRoutine;

    public static GameViewFallbackCamera EnsureExists(Transform host)
    {
        if (host == null)
            return s_instance;

        if (s_instance != null && !IsHostedOn(host))
            s_instance = null;

        if (s_instance != null)
            return s_instance;

        GameViewFallbackCamera existing = host.GetComponentInChildren<GameViewFallbackCamera>(true);
        if (existing != null)
            return existing;

        var dedicated = new GameObject("GameViewFallbackCamera");
        dedicated.transform.SetParent(host, false);
        return dedicated.AddComponent<GameViewFallbackCamera>();
    }

    /// <summary>ロード hold が残ったまま黒画面になるのを防ぐ（Bootstrap 完了時など）。</summary>
    public static void ResetLoadHold()
    {
        if (s_instance == null)
            return;

        s_instance._loadHoldCount = 0;
        s_instance.ApplyEnabled();
    }

    static bool IsHostedOn(Transform host) =>
        host != null && s_instance != null && s_instance.transform.IsChildOf(host);

    public static void HoldForLoad()
    {
        if (s_instance == null)
            return;

        s_instance._loadHoldCount++;
        s_instance.ApplyEnabled();
    }

    public static void ReleaseLoadHold()
    {
        if (s_instance == null)
            return;

        s_instance._loadHoldCount = Mathf.Max(0, s_instance._loadHoldCount - 1);
        s_instance.ApplyEnabled();
    }

    public static void Refresh()
    {
        s_instance?.ApplyEnabled();
    }

    void Awake()
    {
        if (s_instance != null && s_instance != this)
        {
            Destroy(this);
            return;
        }

        s_instance = this;
        _loadHoldCount = 0;
        EnsureCamera();
        ApplyEnabled();
    }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        StopWatchRoutine();
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;

        StopWatchRoutine();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Refresh();

    static void OnSceneUnloaded(Scene scene) => Refresh();

    void EnsureCamera()
    {
        if (_camera != null)
            return;

        _camera = GetComponent<Camera>();
        if (_camera == null)
            _camera = gameObject.AddComponent<Camera>();

        _camera.depth = FallbackDepth;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = Color.black;
        _camera.cullingMask = 0;
        _camera.orthographic = true;
        _camera.orthographicSize = 1f;
        _camera.nearClipPlane = 0.1f;
        _camera.farClipPlane = 10f;
        _camera.useOcclusionCulling = false;
        _camera.allowHDR = false;
        _camera.allowMSAA = false;

        if (TryGetComponent(out AudioListener listener))
            listener.enabled = false;
    }

    void ApplyEnabled()
    {
        EnsureCamera();
        if (_camera == null)
            return;

        if (_loadHoldCount > 0)
        {
            StopWatchRoutine();
            _camera.enabled = true;
            return;
        }

        bool needFallback = CountActiveGameViewCameras() == 0;
        _camera.enabled = needFallback;

        if (needFallback)
            StartWatchRoutineIfNeeded();
        else
            StopWatchRoutine();
    }

    void StartWatchRoutineIfNeeded()
    {
        if (_watchRoutine != null || !isActiveAndEnabled)
            return;

        _watchRoutine = StartCoroutine(CoWatchForGameViewCamera());
    }

    void StopWatchRoutine()
    {
        if (_watchRoutine == null)
            return;

        StopCoroutine(_watchRoutine);
        _watchRoutine = null;
    }

    IEnumerator CoWatchForGameViewCamera()
    {
        var wait = new WaitForSeconds(WatchIntervalSeconds);
        while (_loadHoldCount <= 0 && CountActiveGameViewCameras() == 0)
            yield return wait;

        _watchRoutine = null;
        ApplyEnabled();
    }

    static int CountActiveGameViewCameras()
    {
        Camera[] all = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        int count = 0;
        for (int i = 0; i < all.Length; i++)
        {
            Camera cam = all[i];
            if (cam == null || !cam.enabled || !cam.gameObject.activeInHierarchy)
                continue;
            if (cam.targetTexture != null || cam.targetDisplay != 0)
                continue;
            if (s_instance != null && cam == s_instance._camera)
                continue;

            count++;
        }

        return count;
    }
}
