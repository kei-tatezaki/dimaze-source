using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 四隅の △ が常時表示され、右クリック中は中央へ集まってひし形クロスヘアになる HUD。
/// Main Canvas 配下に載せ、参照解像度いったいの Rect サイズで四隅座標を計算する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public class CombatCrosshairUI : MonoBehaviour
{
    static Sprite s_triangleSprite;

    const string MainCanvasName = "Main Canvas";

    [Header("有効化")]
    [Tooltip("OFF: 俯瞰カメラ向けにクロスヘア／注視 UI を出さない。")]
    [SerializeField] bool enableCombatCrosshair;

    [Header("参照（未設定なら Main Canvas または自動生成）")]
    [SerializeField] RectTransform hudRoot;
    [SerializeField] RectTransform[] cornerMarkers = new RectTransform[4];
    [SerializeField] Image[] markerImages = new Image[4];

    [Header("入力")]
    [SerializeField] InputActionReference focusAction;

    [Header("レイアウト")]
    [Tooltip("画面端からの余白（1920x1080 基準のピクセル）。")]
    [SerializeField] float cornerInset = 48f;
    [Tooltip("右クリック時、画面中央の◇の中心から各△までの距離（ピクセル）。")]
    [SerializeField, Min(4f)] float focusArmLength = 40f;
    [SerializeField] Vector2 markerSize = new Vector2(36f, 36f);
    [SerializeField, Min(1f)] float blendSpeed = 18f;
    [SerializeField] Color markerColor = new Color(1f, 1f, 1f, 0.95f);
    [Tooltip("右クリック注視中の移動速度倍率。moveSpeed（通常走行）に掛ける。")]
    [SerializeField, Range(0.4f, 1.25f)] float crosshairStrafeMoveSpeedMultiplier = 0.92f;

    float _focusBlend;
    Vector2 _layoutHalfSize = new Vector2(960f, 540f);
    int _lastScreenWidth;
    int _lastScreenHeight;
    bool _suppressedByMapOverlay;

    public void SetSuppressedByMapOverlay(bool suppressed)
    {
        _suppressedByMapOverlay = suppressed;
        if (hudRoot != null)
            hudRoot.gameObject.SetActive(!suppressed);
    }

    void Awake()
    {
        if (!enableCombatCrosshair)
        {
            EnsureCrosshairPanelHidden();
            enabled = false;
            return;
        }

        EnsureHud();
        if (!HasValidHud())
            return;

        RefreshLayoutHalfSize(force: true);
        ApplyVisual(0f);
    }

    void Start()
    {
        if (!enableCombatCrosshair)
            return;

        if (!HasValidHud())
        {
            EnsureHud();
            if (!HasValidHud())
                return;

            RefreshLayoutHalfSize(force: true);
            ApplyVisual(_focusBlend);
        }
    }

    void OnEnable()
    {
        if (!enableCombatCrosshair)
            return;

        if (focusAction != null && focusAction.action != null)
            focusAction.action.Enable();
        RefreshLayoutHalfSize(force: true);
        PlayerGameplayGates.IsCombatCrosshairFocusActive = () => _focusBlend > 0.92f;
        PlayerGameplayGates.CombatCrosshairMoveSpeedMultiplier = () => crosshairStrafeMoveSpeedMultiplier;
    }

    void OnDisable()
    {
        if (focusAction != null && focusAction.action != null)
            focusAction.action.Disable();
        if (PlayerGameplayGates.IsCombatCrosshairFocusActive != null)
            PlayerGameplayGates.IsCombatCrosshairFocusActive = null;
        if (PlayerGameplayGates.CombatCrosshairMoveSpeedMultiplier != null)
            PlayerGameplayGates.CombatCrosshairMoveSpeedMultiplier = null;
    }

    void Update()
    {
        if (!enableCombatCrosshair || _suppressedByMapOverlay || UiCursorPolicy.ShouldUseMenuCursor())
        {
            if (hudRoot != null && hudRoot.gameObject.activeSelf)
                hudRoot.gameObject.SetActive(false);
            return;
        }

        if (hudRoot != null && !hudRoot.gameObject.activeSelf)
            hudRoot.gameObject.SetActive(true);

        if (hudRoot == null || cornerMarkers == null || cornerMarkers.Length < 4)
            return;

        if (Screen.width != _lastScreenWidth || Screen.height != _lastScreenHeight)
            RefreshLayoutHalfSize(force: true);

        bool wantFocus = PlayerInputModeState.AllowsCombatInput
            && ReadFocusHeld();
        float target = wantFocus ? 1f : 0f;
        float step = 1f - Mathf.Exp(-Mathf.Max(0.01f, blendSpeed) * Time.unscaledDeltaTime);
        _focusBlend = Mathf.Lerp(_focusBlend, target, step);
        ApplyVisual(_focusBlend);
    }

    bool ReadFocusHeld()
    {
        if (focusAction != null && focusAction.action != null)
            return focusAction.action.IsPressed();

        return false;
    }

    public void RefreshLayoutAfterResolve()
    {
        RefreshLayoutHalfSize(force: true);
        ApplyVisual(_focusBlend);
    }

    void RefreshLayoutHalfSize(bool force = false)
    {
        if (!force && hudRoot == null)
            return;

        Canvas.ForceUpdateCanvases();
        if (hudRoot != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(hudRoot);
            Vector2 size = hudRoot.rect.size;
            if (size.x >= 64f && size.y >= 64f)
            {
                _layoutHalfSize = size * 0.5f;
                return;
            }
        }

        CanvasScaler scaler = hudRoot != null ? hudRoot.GetComponentInParent<CanvasScaler>() : null;
        if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
        {
            _layoutHalfSize = scaler.referenceResolution * 0.5f;
            return;
        }

        _layoutHalfSize = new Vector2(Screen.width, Screen.height) * 0.5f;
    }

    void ApplyVisual(float blend)
    {
        if (cornerMarkers == null || cornerMarkers.Length < 4)
            return;

        float eased = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blend));
        for (int i = 0; i < 4; i++)
        {
            RectTransform rt = cornerMarkers[i];
            if (rt == null)
                continue;

            GetLayoutForIndex(i, eased, out Vector2 anchor, out Vector2 position, out float rotationZ);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.localEulerAngles = new Vector3(0f, 0f, rotationZ);
            rt.sizeDelta = markerSize;

            if (markerImages != null && i < markerImages.Length && markerImages[i] != null)
            {
                Color c = markerColor;
                c.a *= Mathf.Lerp(0.9f, 1f, eased);
                markerImages[i].color = c;
            }
        }
    }

    void GetLayoutForIndex(int index, float focusBlend, out Vector2 anchor, out Vector2 position, out float rotationZ)
    {
        // 常に画面中心アンカー。四隅アンカーとの補間は経路が崩れ◇にならない。
        anchor = new Vector2(0.5f, 0.5f);

        float inset = Mathf.Max(8f, cornerInset);
        float arm = Mathf.Max(6f, focusArmLength);
        float hx = Mathf.Max(inset, _layoutHalfSize.x - inset);
        float hy = Mathf.Max(inset, _layoutHalfSize.y - inset);

        Vector2 cornerPos = index switch
        {
            0 => new Vector2(-hx, hy),
            1 => new Vector2(hx, hy),
            2 => new Vector2(hx, -hy),
            3 => new Vector2(-hx, -hy),
            _ => Vector2.zero,
        };

        Vector2 diamondPos = index switch
        {
            0 => new Vector2(0f, arm),
            1 => new Vector2(arm, 0f),
            2 => new Vector2(0f, -arm),
            3 => new Vector2(-arm, 0f),
            _ => Vector2.zero,
        };

        position = Vector2.Lerp(cornerPos, diamondPos, focusBlend);
        rotationZ = Mathf.LerpAngle(GetCornerRotationZ(index), GetDiamondRotationZ(index), focusBlend);
    }

    static float GetCornerRotationZ(int index) =>
        index switch
        {
            0 => -135f,
            1 => -45f,
            2 => 45f,
            3 => 135f,
            _ => 0f,
        };

    /// <summary>中央◇：各△の先端が外側（上下左右）を向く。</summary>
    static float GetDiamondRotationZ(int index) =>
        index switch
        {
            0 => 0f,
            1 => -90f,
            2 => 180f,
            3 => 90f,
            _ => 0f,
        };

    void EnsureCrosshairPanelHidden()
    {
        if (hudRoot != null)
        {
            hudRoot.gameObject.SetActive(false);
            return;
        }

        GameObject mainCanvas = FindMainCanvasInScene();
        if (mainCanvas == null)
            return;

        Transform playerPanel = mainCanvas.transform.Find("PlayerPanel");
        if (playerPanel == null)
            return;

        Transform panel = playerPanel.Find("CrosshairPanel");
        if (panel != null)
            panel.gameObject.SetActive(false);
    }

    public void EnsureHud()
    {
        if (HasValidHud())
            return;

        // 自動生成はしない。Main Canvas の PlayerPanel 配下に手置きした CrosshairPanel を探す。
        DestroyStaleGeneratedHud();
        TryResolveHudFromScene();

        if (!HasValidHud())
        {
            Debug.LogWarning("[CombatCrosshairUI] CrosshairPanel が見つかりません。Main Canvas/PlayerPanel/CrosshairPanel を作成してください。");
            enabled = false;
        }
    }

    void TryResolveHudFromScene()
    {
        GameObject mainCanvas = FindMainCanvasInScene();
        if (mainCanvas == null)
            return;

        Transform playerPanel = mainCanvas.transform.Find("PlayerPanel");
        if (playerPanel == null)
            return;

        Transform panel = playerPanel.Find("CrosshairPanel");
        if (panel == null)
            return;

        hudRoot = panel as RectTransform;
        if (hudRoot == null)
            hudRoot = panel.GetComponent<RectTransform>();

        cornerMarkers = new RectTransform[4];
        markerImages = new Image[4];
        string[] names = { "Marker_TL", "Marker_TR", "Marker_BR", "Marker_BL" };
        for (int i = 0; i < 4; i++)
        {
            Transform t = panel.Find(names[i]);
            if (t == null)
                continue;

            cornerMarkers[i] = t as RectTransform ?? t.GetComponent<RectTransform>();
            markerImages[i] = t.GetComponent<Image>();
            if (markerImages[i] != null)
            {
                markerImages[i].raycastTarget = false;
                if (markerImages[i].sprite == null)
                    markerImages[i].sprite = GetTriangleSprite();
                markerImages[i].color = markerColor;
            }
        }
    }

    bool HasValidHud() =>
        hudRoot != null
        && cornerMarkers != null
        && cornerMarkers.Length >= 4
        && cornerMarkers[0] != null
        && cornerMarkers[0].parent == hudRoot;

    void DestroyStaleGeneratedHud()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name == "CombatCrosshairCanvas")
                Destroy(child.gameObject);
        }
    }

    static Transform ResolveHudParent(out bool ownsCanvas)
    {
        ownsCanvas = false;
        GameObject mainCanvas = GameObject.Find(MainCanvasName);
        if (mainCanvas != null)
            return mainCanvas.transform;

        ownsCanvas = true;
        return null;
    }

    static void StretchFullScreen(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
        rt.localPosition = Vector3.zero;
    }

    static Sprite GetTriangleSprite()
    {
        if (s_triangleSprite != null)
            return s_triangleSprite;

        const int w = 64;
        const int h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Color clear = new Color(0f, 0f, 0f, 0f);
        Color fill = Color.white;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
                tex.SetPixel(x, y, clear);

            int halfWidth = Mathf.Max(1, (y * w) / (2 * h));
            int cx = w / 2;
            for (int x = cx - halfWidth; x <= cx + halfWidth; x++)
            {
                if (x < 0 || x >= w)
                    continue;
                tex.SetPixel(x, y, fill);
            }
        }

        tex.Apply();
        s_triangleSprite = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
        return s_triangleSprite;
    }

    static GameObject FindMainCanvasInScene()
    {
        Canvas[] canvases = Object.FindObjectsByType<Canvas>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas != null && canvas.name == "Main Canvas")
                return canvas.gameObject;
        }

        return null;
    }
}
