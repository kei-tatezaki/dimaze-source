using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 共有 Overlay Canvas とダメージ数字プールを所有する。
/// 初回にだけ生成し、以後は Image と Popup を再利用する。
/// </summary>
public sealed class DamagePopupSpawner : MonoBehaviour
{
    public static DamagePopupSpawner Instance { get; private set; }

    const string DefaultContainerResourcesPath = "Combat/DamagePopup_Container";

    [SerializeField] DamagePopup containerPrefab;
    [SerializeField, Min(1)] int prewarmCount = 8;
    [SerializeField, Min(1)] int maxPoolSize = 24;
    [SerializeField] Vector2 referenceResolution = new(1920f, 1080f);

    readonly Stack<DamagePopup> _inactive = new();
    readonly List<DamagePopup> _active = new();

    Canvas _canvas;
    RectTransform _canvasRect;
    int _createdCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootstrapIfMissing()
    {
        if (Instance != null)
            return;

        DamagePopupSpawner existing = FindFirstObjectByType<DamagePopupSpawner>();
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var go = new GameObject(nameof(DamagePopupSpawner));
        go.AddComponent<DamagePopupSpawner>();
        DontDestroyOnLoad(go);
    }

    public static DamagePopupSpawner Ensure()
    {
        if (Instance == null)
            BootstrapIfMissing();
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent == null)
            DontDestroyOnLoad(gameObject);

        EnsureContainerPrefabAssigned();
        EnsureCanvas();
        Prewarm();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public bool TrySpawn(float amount, Vector3 worldPosition, float displayScale = 1f, Color? fillOverride = null, Color? backdropColor = null)
    {
        if (amount < 0f)   // 0 は「0」と出す（2026-11-14）
            return false;
        if (!ExtraSettings.DamageNumbers)   // 設定「ダメージの数字」（2026-11-14）
            return false;

        EnsureContainerPrefabAssigned();
        EnsureCanvas();
        if (containerPrefab == null || _canvas == null)
            return false;

        DamagePopup popup = Acquire();
        if (popup == null)
            return false;

        _active.Add(popup);
        popup.Play(amount, worldPosition, displayScale, fillOverride, backdropColor);
        return true;
    }

    DamagePopup Acquire()
    {
        if (_inactive.Count > 0)
            return _inactive.Pop();

        if (_createdCount < Mathf.Max(1, maxPoolSize))
            return CreatePopup();

        // 同時表示上限を超えた場合は最古を再利用し、生成数を増やさない。
        if (_active.Count == 0)
            return null;

        DamagePopup oldest = _active[0];
        _active.RemoveAt(0);
        oldest.gameObject.SetActive(false);
        return oldest;
    }

    void Release(DamagePopup popup)
    {
        if (popup == null)
            return;

        _active.Remove(popup);
        popup.gameObject.SetActive(false);
        if (!_inactive.Contains(popup))
            _inactive.Push(popup);
    }

    void Prewarm()
    {
        if (containerPrefab == null || _canvas == null)
            return;

        int count = Mathf.Min(Mathf.Max(1, prewarmCount), Mathf.Max(1, maxPoolSize));
        while (_createdCount < count)
        {
            DamagePopup popup = CreatePopup();
            if (popup == null)
                break;
            _inactive.Push(popup);
        }
    }

    DamagePopup CreatePopup()
    {
        if (_canvasRect == null)
            return null;

        var go = new GameObject(
            $"DamagePopup_{_createdCount}",
            typeof(RectTransform),
            typeof(DamagePopup));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(_canvasRect, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        DamagePopup popup = go.GetComponent<DamagePopup>();
        popup.Initialize(containerPrefab, _canvas, Release);
        _createdCount++;
        return popup;
    }

    void EnsureContainerPrefabAssigned()
    {
        if (containerPrefab == null)
            containerPrefab = Resources.Load<DamagePopup>(DefaultContainerResourcesPath);

        if (containerPrefab == null)
        {
            Debug.LogWarning(
                $"[{nameof(DamagePopupSpawner)}] Resources/{DefaultContainerResourcesPath} が見つかりません。",
                this);
        }
    }

    void EnsureCanvas()
    {
        if (_canvas != null)
            return;

        var canvasObject = new GameObject(
            "DamagePopupCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        _canvasRect = (RectTransform)canvasObject.transform;
        _canvasRect.SetParent(transform, false);

        _canvas = canvasObject.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 32000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
    }
}
