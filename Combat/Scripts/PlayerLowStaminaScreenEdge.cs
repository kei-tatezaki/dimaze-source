using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スタミナが減ってきたときに画面のふちを青くパルスさせるヴィネット演出。
///
/// スタミナバーは画面左上にあり、戦闘中は視線が届かない。
/// 「いつの間にか空になっていた」を防ぐため、残量が低い間だけ視界の周辺に情報を出す。
/// 作りは <see cref="PlayerDamageScreenEdgeFeedback"/> に合わせてあり、
/// 実行時に ScreenSpaceOverlay の Canvas を 1 枚生成して CanvasGroup.alpha を動かす。
///
/// 描画順は被弾フラッシュ(4000)・低HPハートビート(3900)より下に置き、
/// 危険度の高い赤系の演出を隠さないようにしている。
/// </summary>
[DisallowMultipleComponent]
public class PlayerLowStaminaScreenEdge : MonoBehaviour
{
    const int SortingOrder = 3800;

    [SerializeField] PlayerLocomotionStamina stamina;

    [Header("しきい値")]
    [Tooltip("この割合を下回ると演出が出はじめる。0 に近づくほど強くなる。")]
    [SerializeField, Range(0.05f, 0.9f)] float lowThreshold = 0.35f;

    [Header("色と濃さ")]
    [Tooltip("ふちの色。スタミナバーと同系の青にしてどのゲージの警告か分かるようにする。")]
    [SerializeField] Color edgeColor = new(0.30f, 0.72f, 1f, 1f);
    [Tooltip("しきい値ちょうどのときの常時分の濃さ。")]
    [SerializeField, Range(0f, 1f)] float baseAlphaAtThreshold = 0.01f;
    [Tooltip("スタミナ 0 のときの常時分の濃さ。")]
    [SerializeField, Range(0f, 1f)] float baseAlphaAtEmpty = 0.075f;
    [Tooltip("しきい値ちょうどのときの脈打ち幅。")]
    [SerializeField, Range(0f, 1f)] float pulseAlphaAtThreshold = 0.025f;
    [Tooltip("スタミナ 0 のときの脈打ち幅。")]
    [SerializeField, Range(0f, 1f)] float pulseAlphaAtEmpty = 0.12f;

    [Header("脈のテンポ")]
    [Tooltip("しきい値ちょうどでの脈の速さ（回/秒）。")]
    [SerializeField, Min(0.1f)] float pulseHzAtThreshold = 1.1f;
    [Tooltip("スタミナ 0 での脈の速さ（回/秒）。息が上がる感じを出す。")]
    [SerializeField, Min(0.1f)] float pulseHzAtEmpty = 2.6f;

    [Header("息切れした瞬間")]
    [Tooltip("スタミナを使い切った瞬間に一度だけ強く光らせる。")]
    [SerializeField] bool enableEmptyBurst = true;
    [Tooltip("息切れバーストの濃さ。")]
    [SerializeField, Range(0f, 1f)] float emptyBurstAlpha = 0.20f;
    [Tooltip("息切れバーストが消えるまでの秒数。")]
    [SerializeField, Min(0.05f)] float emptyBurstFadeSeconds = 0.45f;
    [Tooltip("再びこの割合まで回復するまで、バーストは鳴らさない。連打防止。")]
    [SerializeField, Range(0.05f, 0.9f)] float emptyBurstRearmRatio = 0.25f;

    [Header("ヴィネットの形")]
    [Tooltip("透明なままの中心の広さ。大きいほど視界の中央が空く。")]
    [SerializeField, Range(0.1f, 0.95f)] float innerRadius = 0.74f;
    [SerializeField, Range(0.2f, 1.5f)] float outerRadius = 1f;

    Canvas canvas;
    CanvasGroup group;
    Image image;

    float pulsePhase;
    float burstAlpha;
    bool burstArmed = true;

    void Awake()
    {
        if (stamina == null)
            stamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
                ?? GetComponentInChildren<PlayerLocomotionStamina>(true);
    }

    void OnDisable()
    {
        burstAlpha = 0f;
        pulsePhase = 0f;
        if (group != null)
            group.alpha = 0f;
    }

    void OnDestroy()
    {
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    void LateUpdate()
    {
        if (stamina == null)
        {
            stamina = PlayerLocomotionStamina.FindPlayerInstance();
            if (stamina == null)
                return;
        }

        float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
        float ratio = Mathf.Clamp01(stamina.Normalized);

        // 0 に近いほど 1 に近づく危険度
        float danger = lowThreshold <= 0.0001f ? 0f : Mathf.Clamp01(1f - ratio / lowThreshold);

        TickEmptyBurst(ratio, dt);

        if (danger <= 0.0001f && burstAlpha <= 0.0001f)
        {
            pulsePhase = 0f;
            if (group != null && group.alpha > 0f)
                group.alpha = 0f;
            return;
        }

        EnsureOverlay();
        if (group == null)
            return;

        float alpha = burstAlpha;

        if (danger > 0.0001f)
        {
            float hz = Mathf.Lerp(pulseHzAtThreshold, pulseHzAtEmpty, danger);
            pulsePhase = Mathf.Repeat(pulsePhase + hz * dt, 1f);

            // 0..1 の山。sin をそのまま使うと下半分が死ぬので絶対値側へ寄せる
            float pulse = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);

            float baseAlpha = Mathf.Lerp(baseAlphaAtThreshold, baseAlphaAtEmpty, danger);
            float pulseAmp = Mathf.Lerp(pulseAlphaAtThreshold, pulseAlphaAtEmpty, danger);
            alpha = Mathf.Max(alpha, baseAlpha + pulseAmp * pulse);
        }

        group.alpha = Mathf.Clamp01(alpha);
    }

    /// <summary>使い切った瞬間の一発。回復して rearm 比率を超えるまで再武装しない。</summary>
    void TickEmptyBurst(float ratio, float dt)
    {
        if (burstAlpha > 0f)
        {
            burstAlpha -= dt * (emptyBurstAlpha / Mathf.Max(0.05f, emptyBurstFadeSeconds));
            if (burstAlpha < 0f)
                burstAlpha = 0f;
        }

        if (!enableEmptyBurst)
            return;

        if (ratio >= emptyBurstRearmRatio)
        {
            burstArmed = true;
            return;
        }

        if (burstArmed && ratio <= 0.001f)
        {
            burstArmed = false;
            burstAlpha = emptyBurstAlpha;
            EnsureOverlay();
        }
    }

    void EnsureOverlay()
    {
        if (canvas != null)
            return;

        var canvasGo = new GameObject("PlayerLowStaminaEdgeOverlay");
        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;

        group = canvasGo.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        var imageGo = new GameObject("Vignette");
        imageGo.transform.SetParent(canvasGo.transform, false);
        image = imageGo.AddComponent<Image>();
        image.sprite = ScreenVignetteSpriteFactory.Get(innerRadius, outerRadius);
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
