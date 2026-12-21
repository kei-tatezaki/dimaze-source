using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// <see cref="PlayerLowHpHeartbeat"/> の拍に合わせて画面のふちを脈動させる。
///
/// 濃度は「常時のベース」＋「拍ごとのスパイク」の二層構成。
/// ベースが無いとただの点滅に見え、拍と拍の間に瀕死感が途切れる。
/// </summary>
[DisallowMultipleComponent]
public class HeartbeatVignetteChannel : MonoBehaviour
{
    [SerializeField] PlayerLowHpHeartbeat heartbeat;

    Canvas canvas;
    CanvasGroup group;
    Image image;

    // 現在のパルス包絡。attack 中は「その時点の値」から peak へ繋ぐことで、
    // 拍が重なったときに一度 0 まで落ちてカクつくのを防ぐ。
    float pulseElapsed = Mathf.Infinity;
    float pulsePeak;
    float pulseStartValue;
    float pulseValue;

    void Awake()
    {
        if (heartbeat == null)
            heartbeat = this.GetComponentOrNull<PlayerLowHpHeartbeat>() ?? GetComponentInChildren<PlayerLowHpHeartbeat>(true);
    }

    void OnEnable()
    {
        pulseElapsed = Mathf.Infinity;
        pulseValue = 0f;
        pulsePeak = 0f;
        pulseStartValue = 0f;

        if (heartbeat != null)
            heartbeat.Beat += HandleBeat;
    }

    void OnDisable()
    {
        if (heartbeat != null)
            heartbeat.Beat -= HandleBeat;

        if (group != null)
            group.alpha = 0f;
    }

    void OnDestroy()
    {
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    void HandleBeat(float strength, bool isPrimary)
    {
        pulseStartValue = pulseValue;
        pulsePeak = Mathf.Clamp01(strength);
        pulseElapsed = 0f;
    }

    void LateUpdate()
    {
        if (heartbeat == null)
        {
            heartbeat = GetComponent<PlayerLowHpHeartbeat>();
            if (heartbeat == null)
                return;
        }

        PlayerLowHpHeartbeatProfile p = heartbeat.Profile;
        float presence = heartbeat.Presence01;

        // 完全に消えている間はオーバーレイを作らない・触らない。
        if (presence <= 0.0001f)
        {
            if (group != null)
                group.alpha = 0f;
            return;
        }

        AdvancePulse(p);

        float danger = heartbeat.Danger01;
        float baseAlpha = Mathf.Lerp(p.VignetteBaseAlphaMin, p.VignetteBaseAlphaMax, danger);
        float pulseAlpha = Mathf.Lerp(p.VignettePulseAlphaMin, p.VignettePulseAlphaMax, danger);

        float alpha = (baseAlpha + pulseAlpha * pulseValue) * presence;

        EnsureOverlay(p);
        if (group != null)
            group.alpha = Mathf.Clamp01(alpha);
    }

    void AdvancePulse(PlayerLowHpHeartbeatProfile p)
    {
        float attack = Mathf.Max(0.01f, p.VignetteAttackSeconds);
        float decay = Mathf.Max(0.01f, p.VignetteDecaySeconds);

        pulseElapsed += Time.unscaledDeltaTime;

        if (pulseElapsed >= attack + decay)
        {
            pulseValue = 0f;
            return;
        }

        pulseValue = pulseElapsed < attack
            ? Mathf.Lerp(pulseStartValue, pulsePeak, pulseElapsed / attack)
            : Mathf.Lerp(pulsePeak, 0f, (pulseElapsed - attack) / decay);
    }

    void EnsureOverlay(PlayerLowHpHeartbeatProfile p)
    {
        if (canvas != null)
        {
            image.color = p.VignetteColor;
            canvas.sortingOrder = p.VignetteSortingOrder;
            return;
        }

        var canvasGo = new GameObject("LowHpHeartbeatVignette");
        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = p.VignetteSortingOrder;

        group = canvasGo.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        var imageGo = new GameObject("Vignette");
        imageGo.transform.SetParent(canvasGo.transform, false);
        image = imageGo.AddComponent<Image>();
        image.sprite = ScreenVignetteSpriteFactory.Get(p.VignetteInnerRadius, p.VignetteOuterRadius);
        image.type = Image.Type.Simple;
        image.color = p.VignetteColor;
        image.raycastTarget = false;

        RectTransform rt = image.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
