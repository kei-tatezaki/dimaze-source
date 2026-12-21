using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// シーン読み込み中の全画面オーバーレイ。Prefab 手置き必須（実行時 UI 生成なし）。
/// </summary>
[DisallowMultipleComponent]
public sealed class SceneLoadOverlay : MonoBehaviour
{
    public static SceneLoadOverlay Instance { get; private set; }

    const int DefaultSortingOrder = 32760;

    [SerializeField] bool registerAsSingleton = true;
    [SerializeField] int sortingOrder = DefaultSortingOrder;
    [SerializeField] Canvas rootCanvas;
    [SerializeField] CanvasGroup overlayGroup;
    [SerializeField] TextMeshProUGUI statusText;
    [SerializeField] TextMeshProUGUI statsText;

    [Header("表示時間")]
    [Tooltip("読み込みが早く終わっても、最低これだけは出しておく秒数。ロード画面を読ませるため。")]
    [SerializeField, Min(0f)] float minimumVisibleSeconds = 2f;

    [Header("ロード画面の内容")]
    [Tooltip("表示のたびにライブラリから1枚引く。未設定でも動く。")]
    [SerializeField] LoadingTipPresenter tipPresenter;

    string _statsLine = string.Empty;
    bool _visible;
    bool _referencesValid;
    float _shownAtUnscaled;
    Coroutine _pendingHide;

    public static SceneLoadOverlay EnsureExists(Transform host)
    {
        if (Instance != null)
            return Instance;

        if (host != null)
        {
            SceneLoadOverlay onHost = host.GetComponentInChildren<SceneLoadOverlay>(true);
            if (onHost != null)
                return onHost;
        }

        SceneLoadOverlay existing =
            Object.FindFirstObjectByType<SceneLoadOverlay>(FindObjectsInactive.Include);
        if (existing != null)
            return existing;

        Debug.LogError(
            "[SceneLoadOverlay] 手置きの SceneLoadOverlay が見つかりません。"
            + " PersistentAppRoot または TitleScene に SceneLoadOverlayCanvas Prefab を配置してください.",
            host);
        return null;
    }

    void Awake()
    {
        if (registerAsSingleton)
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        _referencesValid = ValidateReferences();
        ApplyInitialHiddenState();
    }

    void OnDestroy()
    {
        if (_visible)
            ReleaseVisible();

        if (Instance == this)
            Instance = null;
    }

    public void Show(string status = "読み込み中…")
    {
        if (!_referencesValid && !ValidateReferences())
            return;

        AcquireVisible();
        overlayGroup.alpha = 1f;
        overlayGroup.blocksRaycasts = true;
        overlayGroup.interactable = false;
        SetStatus(status);
    }

    /// <summary>最低表示時間の残り。0 なら即座に閉じてよい。</summary>
    float RemainingMinimumSeconds =>
        Mathf.Max(0f, minimumVisibleSeconds - (Time.unscaledTime - _shownAtUnscaled));

    void BeginShow()
    {
        _shownAtUnscaled = Time.unscaledTime;

        if (_pendingHide != null)
        {
            StopCoroutine(_pendingHide);
            _pendingHide = null;
        }

        if (tipPresenter != null)
            tipPresenter.ShowRandom();
    }

    /// <summary>
    /// 閉じる。読み込みが早く終わっても minimumVisibleSeconds は表示を維持する。
    /// ロード画面が一瞬で消えて読めない事態を防ぐため。
    /// </summary>
    public void Hide()
    {
        float remaining = _visible ? RemainingMinimumSeconds : 0f;
        if (remaining > 0f && isActiveAndEnabled)
        {
            if (_pendingHide == null)
                _pendingHide = StartCoroutine(CoHideAfterMinimum(remaining));
            return;
        }

        HideImmediate();
    }

    System.Collections.IEnumerator CoHideAfterMinimum(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        _pendingHide = null;
        HideImmediate();
    }

    void HideImmediate()
    {
        ReleaseVisible();
        GameViewFallbackCamera.Refresh();

        if (!_referencesValid || overlayGroup == null)
            return;

        overlayGroup.alpha = 0f;
        overlayGroup.blocksRaycasts = false;

        if (rootCanvas != null)
            rootCanvas.gameObject.SetActive(false);
    }

    /// <summary>
    /// 状態の文言。呼び出し側は「読み込み中…」などの日本語やキーをそのまま渡してよい。
    /// 表示する前に今の言語へ直す（<see cref="GameStrings.ResolveLabel"/>）。
    /// </summary>
    public void SetStatus(string status)
    {
        if (statusText != null && !string.IsNullOrEmpty(status))
            statusText.text = GameStrings.ResolveLabel(status);
    }

    public void SetStats(string statsLine)
    {
        _statsLine = statsLine ?? string.Empty;
        ApplyStatsText();
    }

    public void SetProgress(float normalized, string prefix = "読み込み中…")
    {
        int pct = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(normalized) * 100f), 0, 100);
        SetStatus($"{GameStrings.ResolveLabel(prefix)} {pct}%");
    }

    public bool IsVisible => _visible;

    public IEnumerator CoShowFade(string status, float duration)
    {
        if (!_referencesValid && !ValidateReferences())
            yield break;

        AcquireVisible();
        overlayGroup.blocksRaycasts = true;
        overlayGroup.interactable = false;
        SetStatus(status);

        float fadeDuration = Mathf.Max(0.05f, duration);
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            overlayGroup.alpha = Mathf.Clamp01(elapsed / fadeDuration);
            yield return null;
        }

        overlayGroup.alpha = 1f;
    }

    public IEnumerator CoHideFade(float duration)
    {
        if (!_referencesValid && !ValidateReferences())
            yield break;

        if (!_visible)
            yield break;

        float wait = RemainingMinimumSeconds;
        if (wait > 0f)
            yield return new WaitForSecondsRealtime(wait);

        float fadeDuration = Mathf.Max(0.05f, duration);
        float startAlpha = overlayGroup.alpha;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            overlayGroup.alpha = Mathf.Lerp(startAlpha, 0f, Mathf.Clamp01(elapsed / fadeDuration));
            yield return null;
        }

        HideImmediate();
    }

    bool ValidateReferences()
    {
        if (overlayGroup == null)
        {
            Debug.LogError("[SceneLoadOverlay] overlayGroup が未設定です。", this);
            return false;
        }

        if (statusText == null)
        {
            Debug.LogError("[SceneLoadOverlay] statusText が未設定です。", this);
            return false;
        }

        if (statsText == null)
        {
            Debug.LogError("[SceneLoadOverlay] statsText が未設定です。", this);
            return false;
        }

        if (rootCanvas == null)
            rootCanvas = overlayGroup.GetComponent<Canvas>();

        if (rootCanvas == null)
        {
            Debug.LogError("[SceneLoadOverlay] rootCanvas が未設定です。", this);
            return false;
        }

        rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        rootCanvas.sortingOrder = sortingOrder;
        return true;
    }

    void ApplyInitialHiddenState()
    {
        if (!_referencesValid || overlayGroup == null)
            return;

        // 非アクティブで置かれた Overlay は、最初の Show() の SetActive(true) で初めて Awake が走る。
        // そこで隠してしまうと「表示中なのに何も映らない」状態になり、ロード中のゲーム画面が丸見えになる。
        if (_visible)
            return;

        overlayGroup.alpha = 0f;
        overlayGroup.blocksRaycasts = false;
        overlayGroup.interactable = false;

        if (rootCanvas != null)
            rootCanvas.gameObject.SetActive(false);

        ApplyStatsText();
    }

    void ApplyStatsText()
    {
        if (statsText == null)
            return;

        bool hasStats = !string.IsNullOrEmpty(_statsLine);
        statsText.gameObject.SetActive(hasStats);
        statsText.text = hasStats ? _statsLine : string.Empty;
    }

    void AcquireVisible()
    {
        if (_visible)
            return;

        GameViewFallbackCamera.HoldForLoad();
        WorldSimulationPause.EnterLoadHold();
        _visible = true;

        if (rootCanvas != null)
            rootCanvas.gameObject.SetActive(true);

        // Canvas を有効化してから引く。無効なままだと Presenter の OnEnable と
        // 順序が入れ替わり、引いた結果が上書きされる余地がある。
        BeginShow();
    }

    void ReleaseVisible()
    {
        if (!_visible)
            return;

        GameViewFallbackCamera.ReleaseLoadHold();
        WorldSimulationPause.ExitLoadHold();
        _visible = false;
    }
}
