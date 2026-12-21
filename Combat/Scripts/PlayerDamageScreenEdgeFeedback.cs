using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 被弾時に画面のふちを赤くフラッシュさせるヴィネット演出。
/// <see cref="Health.DamageApplied"/> を購読し、スクリーンオーバーレイを実行時に生成する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerDamageScreenEdgeFeedback : MonoBehaviour
{
    [SerializeField] Health health;
    [Tooltip("ふちの赤色。")]
    [SerializeField] Color edgeColor = new(0.75f, 0.03f, 0.03f, 1f);
    [Tooltip("被弾直後のふちの最大濃さ（0-1）。")]
    [SerializeField, Range(0f, 1f)] float peakAlpha = 0.65f;
    [Tooltip("被弾から消えるまでの秒数。")]
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.6f;
    [Tooltip("画面に重ねる順。HUD（Main Canvas の 0）より小さくして、HUD は赤く塗らない（2026-10-27。前は 4000）。")]
    [SerializeField] int sortingOrder = -10;

    /// <summary>赤を画面の縁と角だけに寄せる。false で前の広い赤。</summary>
    public static bool EdgeOnly = true;

    Canvas canvas;
    CanvasGroup group;
    Image image;
    float currentAlpha;

    void Awake()
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
    }

    void OnEnable()
    {
        if (health != null)
            health.DamageApplied += HandleDamageApplied;
    }

    void OnDisable()
    {
        if (health != null)
            health.DamageApplied -= HandleDamageApplied;

        currentAlpha = 0f;
        if (group != null)
            group.alpha = 0f;
    }

    void OnDestroy()
    {
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    void HandleDamageApplied(float amount, DamageHitContext context)
    {
        if (amount <= 0f)
            return;

        // 毒・火傷のティックはここでは光らせない。
        // この赤フラッシュは「今この瞬間、何かが当たった」という合図で、
        // 毎秒刻む継続ダメージに使うと、意味が「HP が減った」に薄まってしまう。
        // 継続ダメージ側は PlayerStatusAilmentScreenEdge が属性色で出す。
        if (context.IsDamageOverTime)
            return;

        EnsureOverlay();
        currentAlpha = peakAlpha;
        if (group != null)
            group.alpha = currentAlpha;
    }

    void Update()
    {
        if (currentAlpha <= 0f)
            return;

        currentAlpha -= Time.unscaledDeltaTime * (peakAlpha / Mathf.Max(0.05f, fadeOutSeconds));
        if (currentAlpha < 0f)
            currentAlpha = 0f;

        if (group != null)
            group.alpha = currentAlpha;
    }

    void EnsureOverlay()
    {
        if (canvas != null)
            return;

        var canvasGo = new GameObject("PlayerDamageEdgeOverlay");
        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // HUD（Main Canvas、0）より下に描く。上に描くと、低 HP の縁と重なったときに HP ゲージや技の枠まで
        // 赤く塗りつぶされて読めなくなっていた（2026-10-27）。縁は 3D の画面にだけかかる。
        canvas.sortingOrder = sortingOrder;

        group = canvasGo.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        var imageGo = new GameObject("Vignette");
        imageGo.transform.SetParent(canvasGo.transform, false);
        image = imageGo.AddComponent<Image>();
        // 縁だけを赤くする（2026-11-16）。前の 0.55〜1.0 は画面の左右の端で完全に不透明になり、
        // 被弾のたびに画面のほぼ全面が赤く曇っていた。他のゲームと同じく、角と縁に寄せる。
        image.sprite = EdgeOnly ? ScreenVignetteSpriteFactory.Get(0.72f, 1.3f) : ScreenVignetteSpriteFactory.Get();
        image.type = Image.Type.Simple;
        image.color = edgeColor;
        image.raycastTarget = false;

        RectTransform rt = image.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
