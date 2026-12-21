using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Persistent 上でシーン遷移用の全画面暗転を行う。
/// </summary>
[DisallowMultipleComponent]
public sealed class SceneTransitionScreenFade : MonoBehaviour
{
    public static SceneTransitionScreenFade Instance { get; private set; }

    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.45f;
    [SerializeField, Min(0.05f)] float fadeInSeconds = 0.55f;
    [SerializeField] int sortingOrder = 32755;

    CanvasGroup _fadeGroup;
    Canvas _fadeCanvas;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        EnsureFadeCanvas();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public static SceneTransitionScreenFade Resolve(Component host = null)
    {
        if (Instance != null)
            return Instance;

        if (host != null)
        {
            SceneTransitionScreenFade onHost = host.GetComponent<SceneTransitionScreenFade>();
            if (onHost != null)
                return onHost;
        }

        return FindFirstObjectByType<SceneTransitionScreenFade>(FindObjectsInactive.Include);
    }

    public IEnumerator CoFadeOut()
    {
        EnsureFadeCanvas();
        if (_fadeGroup == null)
            yield break;

        _fadeCanvas.gameObject.SetActive(true);
        _fadeGroup.blocksRaycasts = true;

        float duration = Mathf.Max(0.05f, fadeOutSeconds);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            _fadeGroup.alpha = Ease(Mathf.Clamp01(elapsed / duration));
            yield return null;
        }

        _fadeGroup.alpha = 1f;
    }

    public IEnumerator CoFadeIn()
    {
        EnsureFadeCanvas();
        if (_fadeGroup == null)
            yield break;

        float duration = Mathf.Max(0.05f, fadeInSeconds);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            _fadeGroup.alpha = 1f - Ease(Mathf.Clamp01(elapsed / duration));
            yield return null;
        }

        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        if (_fadeCanvas != null)
            _fadeCanvas.gameObject.SetActive(false);
    }

    /// <summary>ポータル演出などで暗転済みのとき、通常遷移のフェードを省略しても画面を戻す。</summary>
    public IEnumerator CoFadeInIfOpaque()
    {
        EnsureFadeCanvas();
        if (_fadeGroup == null || _fadeGroup.alpha <= 0.001f)
            yield break;

        yield return CoFadeIn();
    }

    public bool IsOpaque => _fadeGroup != null && _fadeGroup.alpha > 0.001f;

    /// <summary>
    /// フェードを待たずに即座に真っ暗にする。
    ///
    /// <para>
    /// 自前の暗幕で画面を覆っている演出が、その暗幕を畳む「前」に呼ぶ。
    /// こうしておくと、演出を片付けている数フレームのあいだも画面は暗いままで、
    /// 次の演出（登場演出など）が下で準備を終えてから <see cref="CoFadeInIfOpaque"/> で明ける。
    /// 呼んだ側は必ず誰かに明転を任せること。放置すると暗転したまま止まる。
    /// </para>
    /// </summary>
    public void SetOpaqueImmediate()
    {
        EnsureFadeCanvas();
        if (_fadeGroup == null)
            return;

        _fadeCanvas.gameObject.SetActive(true);
        _fadeGroup.alpha = 1f;
        _fadeGroup.blocksRaycasts = true;
    }

    /// <summary>
    /// フェードを待たずに即座に透明へ戻す。
    ///
    /// <para>
    /// 自前の暗幕で画面を既に真っ黒に覆っている演出が、その<b>裏で</b>遷移フェードを外すために使う
    /// （1層ゲート到着のセリフ）。暗幕より手前にあるこのフェードが残っているとセリフが隠れるが、
    /// 暗幕の裏なのでフェードの尺を待つ必要は無い。暗幕を張らずに呼ぶと素の画面がいきなり出る。
    /// </para>
    /// </summary>
    public void ClearImmediate()
    {
        EnsureFadeCanvas();
        if (_fadeGroup == null)
            return;

        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        if (_fadeCanvas != null)
            _fadeCanvas.gameObject.SetActive(false);
    }

    void EnsureFadeCanvas()
    {
        if (_fadeGroup != null)
            return;

        var go = new GameObject("SceneTransitionFadeCanvas");
        go.transform.SetParent(transform, false);

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        go.AddComponent<GraphicRaycaster>();
        UiCanvasScalerUtility.Apply(go);
        _fadeCanvas = canvas;

        var bgGo = new GameObject("Fade");
        bgGo.transform.SetParent(go.transform, false);
        var rect = bgGo.AddComponent<RectTransform>();
        StretchFull(rect);

        var image = bgGo.AddComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = true;

        _fadeGroup = go.AddComponent<CanvasGroup>();
        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        _fadeGroup.interactable = false;
        go.SetActive(false);
    }

    /// <summary>線形 t を smoothstep で滑らかに（暗転の入り／抜けを柔らかくする）。</summary>
    static float Ease(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
