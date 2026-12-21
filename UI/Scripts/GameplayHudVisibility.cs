using System.Collections;
using UnityEngine;

/// <summary>
/// ゲーム中の HUD をまとめて隠す／戻す。Main Canvas に付けて使う。
/// ボスの登場演出のように「画面から UI を退かせたい」場面で、
/// GameplayHudVisibility.HideImmediate() / FadeIn() を呼ぶだけでよい。
///
/// 隠している間はレイキャストも切るので、見えない UI を誤って押すことはない。
/// 何かの拍子に隠したまま戻せなくなっても、OnDisable / OnDestroy で必ず戻す。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public sealed class GameplayHudVisibility : MonoBehaviour
{
    const string HudCanvasName = "Main Canvas";

    static GameplayHudVisibility instance;

    [Tooltip("戻すときのフェード秒数。")]
    [SerializeField, Range(0.05f, 2f)] float fadeInSeconds = 0.35f;

    [Tooltip("隠れている間の不透明度。0 で完全に消える。")]
    [SerializeField, Range(0f, 1f)] float hiddenAlpha = 0f;

    [Tooltip("ログに切り替えを出す。")]
    [SerializeField] bool logChanges = false;

    CanvasGroup group;
    Coroutine fadeRoutine;
    bool interactableDefault = true;
    bool blocksRaycastsDefault = true;

    /// <summary>いま隠れているか。</summary>
    public static bool IsHidden => instance != null && instance.hidden;

    bool hidden;

    void Awake()
    {
        group = GetComponent<CanvasGroup>();
        interactableDefault = group.interactable;
        blocksRaycastsDefault = group.blocksRaycasts;

        if (instance == null)
            instance = this;
    }

    void OnEnable()
    {
        if (instance == null)
            instance = this;
    }

    void OnDisable()
    {
        RestoreNow();

        if (instance == this)
            instance = null;
    }

    void OnDestroy()
    {
        RestoreNow();

        if (instance == this)
            instance = null;
    }

    /// <summary>即座に隠す。</summary>
    public static void HideImmediate()
    {
        Resolve();
        if (instance != null)
            instance.DoHide();
    }

    /// <summary>フェードで戻す。</summary>
    public static void FadeIn()
    {
        Resolve();
        if (instance != null)
            instance.DoFadeIn(instance.fadeInSeconds);
    }

    /// <summary>秒数を指定してフェードで戻す。</summary>
    public static void FadeIn(float seconds)
    {
        Resolve();
        if (instance != null)
            instance.DoFadeIn(seconds);
    }

    /// <summary>演出の中断など、待たずに戻したいとき。</summary>
    public static void ShowImmediate()
    {
        if (instance != null)
            instance.RestoreNow();
    }

    static void Resolve()
    {
        if (instance == null)
            instance = FindAnyObjectByType<GameplayHudVisibility>(FindObjectsInactive.Include);

        if (instance == null)
            instance = AutoAttach();
    }

    /// <summary>
    /// シーンに付け忘れていた場合の保険。HUD のキャンバスを名前で探して自分で付く。
    /// </summary>
    static GameplayHudVisibility AutoAttach()
    {
        Canvas target = null;

        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (canvas.name == HudCanvasName)
            {
                target = canvas;
                break;
            }
        }

        if (target == null)
        {
            Debug.LogWarning(
                $"[{nameof(GameplayHudVisibility)}] 「{HudCanvasName}」が見つからず、HUD の開閉をスキップしました。");
            return null;
        }

        if (target.GetComponent<CanvasGroup>() == null)
            target.gameObject.AddComponent<CanvasGroup>();

        return target.gameObject.AddComponent<GameplayHudVisibility>();
    }

    void DoHide()
    {
        if (group == null)
            group = GetComponent<CanvasGroup>();

        if (group == null)
            return;

        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
            fadeRoutine = null;
        }

        hidden = true;
        group.alpha = hiddenAlpha;
        group.interactable = false;
        group.blocksRaycasts = false;

        if (logChanges)
            Debug.Log($"[{nameof(GameplayHudVisibility)}] HUD を隠しました。", this);
    }

    void DoFadeIn(float seconds)
    {
        if (!hidden)
            return;

        if (fadeRoutine != null)
            StopCoroutine(fadeRoutine);

        if (!isActiveAndEnabled || seconds <= 0f)
        {
            RestoreNow();
            return;
        }

        fadeRoutine = StartCoroutine(CoFadeIn(seconds));
    }

    IEnumerator CoFadeIn(float seconds)
    {
        // 演出中は timeScale が触られていることがあるので unscaled で回す。
        float from = group.alpha;

        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            group.alpha = Mathf.SmoothStep(from, 1f, t / seconds);
            yield return null;
        }

        fadeRoutine = null;
        RestoreNow();
    }

    void RestoreNow()
    {
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
            fadeRoutine = null;
        }

        hidden = false;

        if (group == null)
            group = GetComponent<CanvasGroup>();

        if (group == null)
            return;

        group.alpha = 1f;
        group.interactable = interactableDefault;
        group.blocksRaycasts = blocksRaycastsDefault;

        if (logChanges)
            Debug.Log($"[{nameof(GameplayHudVisibility)}] HUD を戻しました。", this);
    }
}
