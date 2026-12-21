using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// プレイヤー子の手作りワールドスペース <see cref="PlayerStaminaBar"/> を
/// <see cref="PlayerLocomotionStamina"/> に紐付ける。ランタイム生成はしない。
/// </summary>
[DefaultExecutionOrder(10)]
[DisallowMultipleComponent]
public class PlayerWorldStaminaBar : MonoBehaviour
{
    [Header("スタミナバー（Inspector で割り当て）")]
    [SerializeField] Slider staminaSlider;
    [SerializeField] Image fillImage;
    [SerializeField] TextMeshProUGUI valueLabel;
    [Tooltip("ビルボード対象。空なら Slider の親 Canvas を使う。")]
    [SerializeField] Transform worldBarRoot;
    [SerializeField] Canvas worldBarCanvas;

    [Header("未割当時の検索名（生成はしない）")]
    [SerializeField] string staminaBarRootObjectName = "PlayerStaminaBar";
    [SerializeField] string staminaSliderObjectName = "StaminaSlider";
    [SerializeField] string staminaValueLabelObjectName = "StaminaValueLabel";

    [Header("挙動")]
    [SerializeField] bool billboardToMainCamera = true;
    [SerializeField] Camera overrideCamera;
    [SerializeField] bool assignWorldCameraToCanvas = true;
    [SerializeField, Min(1f)] float fillSmoothSpeed = 16f;

    [Header("色")]
    // 2026-10-18: 水色は魔力リングと同じ色で紛れるので黄色に。スピードポーションと揃える。
    // 少ない時の橙は黄色と近いので赤寄りに（元: full 0.34,0.92,1 / boost 0.62,1,1 / low 1,0.62,0.22）
    [SerializeField] Color fullColor = new Color(1f, 0.8f, 0.25f, 1f);
    [SerializeField] Color boostColor = new Color(1f, 0.93f, 0.62f, 1f);
    [SerializeField] Color lowColor = new Color(1f, 0.4f, 0.18f, 1f);
    [SerializeField] Color emptyColor = new Color(0.72f, 0.72f, 0.78f, 1f);
    [SerializeField, Range(0f, 1f)] float lowThreshold = 0.22f;
    [SerializeField] bool showNumericLabel = true;

    PlayerLocomotionStamina stamina;
    Transform canvasTransform;
    float displayedNormalized = 1f;

    void Awake()
    {
        stamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
            ?? GetComponentInChildren<PlayerLocomotionStamina>(true);

        Camera cam = overrideCamera != null ? overrideCamera : Camera.main;
        if (!TryBindExistingBar(cam))
        {
            Debug.LogWarning(
                $"[PlayerWorldStaminaBar] {name}: スタミナバーが未設定です。Player の子に PlayerStaminaBar プレハブを置き、" +
                "Stamina Slider / Fill Image を割り当ててください。",
                this);
        }
    }

    bool TryBindExistingBar(Camera cam)
    {
        if (staminaSlider == null)
            staminaSlider = FindOwnedSlider();

        if (staminaSlider == null)
            return false;

        if (!IsTransformUnder(transform, staminaSlider.transform))
        {
            Debug.LogWarning(
                $"[PlayerWorldStaminaBar] {name}: Slider「{staminaSlider.name}」はこのプレイヤーの子ではありません。",
                this);
            return false;
        }

        if (fillImage == null && staminaSlider.fillRect != null)
            fillImage = staminaSlider.fillRect.GetComponent<Image>();

        if (valueLabel == null && !string.IsNullOrEmpty(staminaValueLabelObjectName))
        {
            Transform label = FindChildRecursive(transform, staminaValueLabelObjectName);
            if (label != null)
                valueLabel = label.GetComponent<TextMeshProUGUI>();
        }

        EnsureValueLabelLayout();

        ResolveBarRootAndCanvas(cam);
        if (stamina != null)
            displayedNormalized = stamina.Normalized;
        RefreshVisuals(stamina != null ? stamina.Normalized : 1f);
        SetBarVisible(!IsStaminaFull());
        return true;
    }

    Slider FindOwnedSlider()
    {
        if (!string.IsNullOrEmpty(staminaBarRootObjectName))
        {
            Transform root = FindChildRecursive(transform, staminaBarRootObjectName);
            if (root != null)
            {
                Slider fromRoot = root.GetComponentInChildren<Slider>(true);
                if (fromRoot != null)
                    return fromRoot;
            }
        }

        if (!string.IsNullOrEmpty(staminaSliderObjectName))
        {
            Transform t = FindChildRecursive(transform, staminaSliderObjectName);
            if (t != null)
            {
                Slider named = t.GetComponent<Slider>();
                if (named != null)
                    return named;
            }
        }

        Slider[] sliders = GetComponentsInChildren<Slider>(true);
        if (sliders.Length == 1)
            return sliders[0];

        if (sliders.Length > 1)
        {
            Debug.LogWarning(
                $"[PlayerWorldStaminaBar] {name}: 子に Slider が {sliders.Length} 個あります。" +
                "Stamina Slider に使うものを Inspector で指定してください。",
                this);
        }

        return null;
    }

    void ResolveBarRootAndCanvas(Slider slider, Camera cam)
    {
        if (worldBarRoot != null)
        {
            if (worldBarCanvas == null)
                worldBarCanvas = worldBarRoot.GetComponentOrNull<Canvas>()
                    ?? worldBarRoot.GetComponentInChildren<Canvas>(true);
        }
        else if (worldBarCanvas != null)
            worldBarRoot = worldBarCanvas.transform;
        else
        {
            Canvas canvas = slider.GetComponentInParent<Canvas>(true);
            if (canvas != null)
            {
                worldBarCanvas = canvas;
                worldBarRoot = canvas.transform;
            }
            else
                worldBarRoot = slider.transform;
        }

        if (worldBarCanvas != null)
        {
            canvasTransform = worldBarCanvas.transform;
            if (assignWorldCameraToCanvas && cam != null)
                worldBarCanvas.worldCamera = cam;
            NormalizeWorldCanvasScale();
        }
        else
            canvasTransform = slider.transform;
    }

    void ResolveBarRootAndCanvas(Camera cam)
    {
        if (staminaSlider != null)
            ResolveBarRootAndCanvas(staminaSlider, cam);
    }

    void LateUpdate()
    {
        if (stamina == null)
            stamina = GetComponent<PlayerLocomotionStamina>();

        Camera cam = overrideCamera != null ? overrideCamera : Camera.main;

        if (stamina == null || staminaSlider == null)
            return;

        bool showBar = !IsStaminaFull();
        SetBarVisible(showBar);
        if (!showBar)
            return;

        if (assignWorldCameraToCanvas && worldBarCanvas != null && cam != null)
            worldBarCanvas.worldCamera = cam;

        if (billboardToMainCamera && canvasTransform != null && cam != null)
            ApplyBillboardRotation(cam);

        float target = stamina.Normalized;
        float t = 1f - Mathf.Exp(-Mathf.Max(1f, fillSmoothSpeed) * Time.unscaledDeltaTime);
        displayedNormalized = Mathf.Lerp(displayedNormalized, target, t);
        RefreshVisuals(target);
    }

    void ApplyBillboardRotation(Camera cam)
    {
        if (canvasTransform == null || cam == null)
            return;

        // LookRotation だとワールド Canvas の TMP が逆さになる。カメラと同じ向きに合わせる。
        canvasTransform.rotation = cam.transform.rotation;
    }

    void NormalizeWorldCanvasScale()
    {
        if (canvasTransform == null)
            return;

        Vector3 scale = canvasTransform.localScale;
        float uniform = Mathf.Max(Mathf.Abs(scale.x), 1e-6f);
        if (Mathf.Abs(scale.y - uniform) > 1e-5f || Mathf.Abs(scale.z - uniform) > 1e-5f)
            canvasTransform.localScale = new Vector3(uniform, uniform, uniform);
    }

    void EnsureValueLabelLayout()
    {
        if (valueLabel == null || staminaSlider == null)
            return;

        RectTransform labelRect = valueLabel.rectTransform;
        RectTransform sliderRect = staminaSlider.transform as RectTransform;
        if (labelRect == null || sliderRect == null)
            return;

        if (labelRect.parent != sliderRect)
            labelRect.SetParent(sliderRect, false);

        labelRect.localRotation = Quaternion.identity;
        labelRect.localScale = Vector3.one;
    }

    void RefreshVisuals(float actualNormalized)
    {
        staminaSlider.minValue = 0f;
        staminaSlider.maxValue = 1f;
        staminaSlider.value = displayedNormalized;

        if (fillImage != null)
            fillImage.color = ResolveFillColor(actualNormalized);

        if (valueLabel != null && stamina != null)
            valueLabel.text = showNumericLabel ? $"{Mathf.CeilToInt(stamina.Current)}" : string.Empty;
    }

    Color ResolveFillColor(float actualNormalized)
    {
        if (actualNormalized <= 0.01f)
            return emptyColor;
        if (PlayerGameplayGates.GetLocomotionBoostActive())
            return boostColor;
        if (actualNormalized <= lowThreshold)
            return lowColor;
        return fullColor;
    }

    bool IsStaminaFull()
    {
        if (stamina == null)
            return true;

        return stamina.Current >= stamina.MaxStamina - 0.001f;
    }

    void SetBarVisible(bool visible)
    {
        GameObject root = ResolveBarRootGameObject();
        if (root != null && root.activeSelf != visible)
            root.SetActive(visible);
    }

    GameObject ResolveBarRootGameObject()
    {
        if (worldBarRoot != null)
            return worldBarRoot.gameObject;

        return staminaSlider != null ? staminaSlider.gameObject : null;
    }

    static Transform FindChildRecursive(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;
        if (root.name == objectName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static bool IsTransformUnder(Transform root, Transform t)
    {
        for (Transform p = t; p != null; p = p.parent)
        {
            if (p == root)
                return true;
        }

        return false;
    }
}
