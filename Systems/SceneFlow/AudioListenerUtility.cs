using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Additive ロード時の AudioListener 二重化を解消する。</summary>
public static class AudioListenerUtility
{
    static float nextEnforceAt;

    /// <summary>
    /// 主人公に付けた聞き手（PlayerAudioListenerRig）。ある間はこれを最優先で残す。
    /// カメラに聞き手を置くと、カメラが主人公の周りを公転するたびに音が振り回される
    /// （相対速度でピッチが揺れる＝ドップラー、左右のパンも振れる）ため。
    /// </summary>
    public static AudioListener Preferred { get; private set; }

    public static void SetPreferred(AudioListener listener)
    {
        Preferred = listener;
        EnforceSingleListener();
    }

    public static void ClearPreferred(AudioListener listener)
    {
        if (Preferred != listener)
            return;

        Preferred = null;
        EnforceSingleListener();
    }

    static AudioListener ValidPreferred()
    {
        if (Preferred == null)
            return null;

        return Preferred.gameObject.activeInHierarchy ? Preferred : null;
    }

    /// <summary>今この瞬間に音を聞いている AudioListener（ローパスを挿す先などに使う）。</summary>
    public static AudioListener ResolveActiveListener()
    {
        AudioListener preferred = ValidPreferred();
        if (preferred != null)
            return preferred;

        AudioListener[] listeners = Object.FindObjectsByType<AudioListener>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i] != null && listeners[i].isActiveAndEnabled)
                return listeners[i];
        }

        return listeners.Length > 0 ? listeners[0] : null;
    }

    public static void EnforceSingleListenerIfNeeded()
    {
        if (Time.unscaledTime < nextEnforceAt)
            return;

        nextEnforceAt = Time.unscaledTime + 0.25f;
        if (CountEnabledListeners() <= 1)
            return;

        EnforceSingleListener();
    }

    public static void EnforceSingleListener()
    {
        AudioListener[] listeners = Object.FindObjectsByType<AudioListener>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        if (listeners == null || listeners.Length == 0)
            return;

        AudioListener keep = ValidPreferred();
        if (keep == null)
        {
            keep = ChoosePrimaryListener(listeners) ?? listeners[0];
            keep = EnsureListenerOnActiveCamera(keep, listeners);
        }

        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            if (listener == null)
                continue;

            listener.enabled = listener == keep;
        }
    }

    public static int CountEnabledListeners()
    {
        AudioListener[] listeners = Object.FindObjectsByType<AudioListener>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        int count = 0;
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i] != null && listeners[i].enabled)
                count++;
        }

        return count;
    }

    static AudioListener ChoosePrimaryListener(AudioListener[] listeners)
    {
        Camera main = Camera.main;
        if (main != null && main.isActiveAndEnabled && main.gameObject.activeInHierarchy)
        {
            if (main.TryGetComponent(out AudioListener onMain) && onMain != null)
                return onMain;
        }

        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            if (listener == null || !listener.isActiveAndEnabled)
                continue;

            Camera cam = listener.GetComponent<Camera>();
            if (cam == null || !cam.enabled || !cam.gameObject.activeInHierarchy)
                continue;
            if (cam.targetTexture != null || cam.targetDisplay != 0)
                continue;
            if (cam.GetComponent<GameViewFallbackCamera>() != null)
                continue;

            return listener;
        }

        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            if (listener != null && listener.isActiveAndEnabled)
                return listener;
        }

        return null;
    }

    static AudioListener EnsureListenerOnActiveCamera(AudioListener preferred, AudioListener[] listeners)
    {
        if (preferred != null)
        {
            Camera preferredCam = preferred.GetComponent<Camera>();
            if (preferredCam != null && preferredCam.enabled && preferredCam.gameObject.activeInHierarchy)
                return preferred;
        }

        Camera activeCamera = FindActiveGameplayCamera();
        if (activeCamera == null)
            return preferred ?? (listeners.Length > 0 ? listeners[0] : null);

        if (!activeCamera.TryGetComponent(out AudioListener listener) || listener == null)
            listener = activeCamera.gameObject.AddComponent<AudioListener>();

        return listener;
    }

    static Camera FindActiveGameplayCamera()
    {
        Camera main = Camera.main;
        if (main != null && main.isActiveAndEnabled && main.gameObject.activeInHierarchy
            && main.targetTexture == null && main.targetDisplay == 0
            && main.GetComponent<GameViewFallbackCamera>() == null)
        {
            return main;
        }

        Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera cam = cameras[i];
            if (cam == null || !cam.enabled || !cam.gameObject.activeInHierarchy)
                continue;
            if (cam.targetTexture != null || cam.targetDisplay != 0)
                continue;
            if (cam.GetComponent<GameViewFallbackCamera>() != null)
                continue;

            return cam;
        }

        return null;
    }
}
