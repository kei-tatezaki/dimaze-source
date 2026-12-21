using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 毒・火傷にかかっている間、画面のふちを属性色で<b>ずっと</b>脈打たせる。
///
/// <para>
/// <see cref="PlayerDamageScreenEdgeFeedback"/> の赤フラッシュとは、わざと文法を変えてある。
/// あちらは「一瞬強く光ってすぐ消える」＝出来事。こちらは「薄くゆっくり呼吸し続ける」＝状態。
/// 形が違えば、色を見る前に区別がつく。逆に言うと、
/// <b>ここでフラッシュ型の演出を足した瞬間に、この分離は壊れる。</b>
/// ティック時の強調（<see cref="tickBumpAlpha"/>）を控えめにしてあるのはそのため。
/// </para>
///
/// <para>
/// プレイヤーの GameObject に付ける（<see cref="PlayerStatusAilmentController"/> と同じ階層）。
/// オーバーレイ用の Canvas は実行時にここが作るので、シーン側の準備は要らない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class PlayerStatusAilmentScreenEdge : MonoBehaviour
{
    [SerializeField] PlayerStatusAilmentController ailmentController;

    [Header("濃さ")]
    [Tooltip("効果中の基本の濃さ。被弾フラッシュ（既定 0.65）より必ず薄くする。"
        + "同じくらい濃いと、ずっと出ている側が視界を潰して被弾に気づけなくなる。")]
    [SerializeField, Range(0f, 1f)] float baseAlpha = 0.22f;

    [Tooltip("脈の振れ幅。baseAlpha を中心に上下する。")]
    [SerializeField, Range(0f, 0.5f)] float pulseAmplitude = 0.10f;

    [Tooltip("脈の速さ（Hz）。心拍より遅くする。速いと焦らせるだけで情報にならない。")]
    [SerializeField, Min(0.05f)] float pulseHz = 0.55f;

    [Header("ティック")]
    [Tooltip("1 ティック削られた瞬間に上乗せする濃さ。"
        + "0 にすると『いつ削れたか』が分からなくなり、1 に近づけるとフラッシュになって被弾と紛らわしくなる。")]
    [SerializeField, Range(0f, 0.5f)] float tickBumpAlpha = 0.14f;

    [Tooltip("上乗せぶんが引くまでの秒数。")]
    [SerializeField, Min(0.05f)] float tickBumpFadeSeconds = 0.35f;

    [Header("出入り")]
    [Tooltip("かかった／切れたときの馴染む速さ（秒）。パッと消えると『何か起きた』と誤読される。")]
    [SerializeField, Min(0.05f)] float blendSeconds = 0.45f;

    Canvas canvas;
    CanvasGroup group;
    Image image;

    /// <summary>今出したい濃さ（脈・ティック込み）。</summary>
    float targetAlpha;
    /// <summary>実際に出ている濃さ。targetAlpha へ blendSeconds で寄る。</summary>
    float currentAlpha;
    float tickBump;
    Color currentColor = PlayerStatusAilmentPalette.Unknown;

    void Awake()
    {
        if (ailmentController == null)
            ailmentController = this.GetComponentOrNull<PlayerStatusAilmentController>()
                ?? GetComponentInParent<PlayerStatusAilmentController>(true)
                ?? GetComponentInChildren<PlayerStatusAilmentController>(true);
    }

    void OnEnable()
    {
        if (ailmentController != null)
            ailmentController.AilmentTickDamage += HandleTickDamage;
    }

    void OnDisable()
    {
        if (ailmentController != null)
            ailmentController.AilmentTickDamage -= HandleTickDamage;

        tickBump = 0f;
        currentAlpha = 0f;
        targetAlpha = 0f;
        if (group != null)
            group.alpha = 0f;
    }

    void OnDestroy()
    {
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    void HandleTickDamage(PlayerStatusAilmentKind kind, int level, float amount)
    {
        if (amount <= 0f)
            return;

        tickBump = tickBumpAlpha;
    }

    void LateUpdate()
    {
        bool active = PlayerStatusAilmentPalette.TryResolveDominant(
            ailmentController, out Color color, out _);

        if (active)
        {
            EnsureOverlay();
            currentColor = color;

            float wave = Mathf.Sin(Time.unscaledTime * pulseHz * Mathf.PI * 2f);
            targetAlpha = Mathf.Max(0f, baseAlpha + wave * pulseAmplitude) + tickBump;
        }
        else
        {
            targetAlpha = 0f;
        }

        tickBump = Mathf.Max(0f, tickBump - Time.unscaledDeltaTime * (tickBumpAlpha / Mathf.Max(0.05f, tickBumpFadeSeconds)));

        // 目標へ寄せるのは、かかった瞬間と切れた瞬間を「馴染ませる」ため。
        // ここを直接代入にすると、切れた瞬間に画面が急に明るくなって被弾と紛らわしい。
        float step = Time.unscaledDeltaTime / Mathf.Max(0.05f, blendSeconds);
        currentAlpha = Mathf.MoveTowards(currentAlpha, targetAlpha, step);

        if (group == null)
            return;

        if (currentAlpha <= 0.0005f && targetAlpha <= 0f)
        {
            if (group.alpha != 0f)
                group.alpha = 0f;
            return;
        }

        if (image != null)
        {
            Color c = currentColor;
            c.a = 1f;
            if (image.color != c)
                image.color = c;
        }

        group.alpha = currentAlpha;
    }

    void EnsureOverlay()
    {
        if (canvas != null)
            return;

        var canvasGo = new GameObject("PlayerAilmentEdgeOverlay");
        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        // 被弾フラッシュ（4000）より下に敷く。殴られた合図は常に最前面で読めること。
        canvas.sortingOrder = 3990;

        group = canvasGo.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        var imageGo = new GameObject("Vignette");
        imageGo.transform.SetParent(canvasGo.transform, false);
        image = imageGo.AddComponent<Image>();
        image.sprite = ScreenVignetteSpriteFactory.Get();
        image.type = Image.Type.Simple;
        image.color = currentColor;
        image.raycastTarget = false;

        RectTransform rt = image.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (ailmentController == null)
            ailmentController = this.GetComponentOrNull<PlayerStatusAilmentController>()
                ?? GetComponentInParent<PlayerStatusAilmentController>(true);
    }
#endif
}
