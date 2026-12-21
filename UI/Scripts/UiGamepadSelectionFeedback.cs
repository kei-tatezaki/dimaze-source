using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// メニュー中の「今ここ」枠。
/// パッド Selection: EventSystem 選択中に表示。
/// キーマウ Pointer: カーソル下（Pointer Enter）で表示。
/// </summary>
[DisallowMultipleComponent]
public sealed class UiGamepadSelectionFeedback : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
    const string OutlineRootName = "GamepadSelectionOutline";

    static Sprite whiteSprite;

    [SerializeField] Selectable selectable;
    [SerializeField] float outlinePadding = 5f;
    [SerializeField] float outlineThickness = 3f;
    [SerializeField] Color outlineColor = new(0.45f, 0.92f, 1f, 1f);

    RectTransform _outlineRoot;
    bool _selected;
    bool _pointerHovered;

    void Awake()
    {
        if (selectable == null)
            selectable = GetComponent<Selectable>();

        EnsureOutlineFrame();
    }

    /// <summary>
    /// 枠線の太さ・位置を差し替える。
    /// 装備枠のように localScale が小さい UI では、そのままだと線が細すぎて見えないため、
    /// 呼び出し側でスケールを打ち消した値を渡す。
    /// padding は正で外側、負で内側に寄る。
    /// </summary>
    public void ConfigureOutline(float padding, float thickness)
    {
        outlinePadding = padding;
        outlineThickness = thickness;

        if (_outlineRoot != null)
        {
            Destroy(_outlineRoot.gameObject);
            _outlineRoot = null;
        }

        // Destroy は遅延するので、名前で拾い直されないよう即座に無効化しておく。
        Transform stale = transform.Find(OutlineRootName);
        if (stale != null)
        {
            stale.name = OutlineRootName + "_Old";
            stale.gameObject.SetActive(false);
        }

        EnsureOutlineFrame();
        ApplyVisual();
    }

    /// <summary>
    /// この UI の実スケールを打ち消した太さで枠線を引き直す。
    /// 枠の内側に線が収まるよう padding は負値にする。
    /// </summary>
    public void ConfigureOutlineScaleCompensated(float screenPadding, float screenThickness)
    {
        float scale = Mathf.Abs(transform.lossyScale.x);
        if (scale <= 0.0001f)
            scale = 1f;

        ConfigureOutline(screenPadding / scale, screenThickness / scale);
    }

    void OnEnable()
    {
        GameSettings.InteractionInputDeviceChanged += HandleInteractionDeviceChanged;
        bool isSelected = EventSystem.current != null
            && EventSystem.current.currentSelectedGameObject == gameObject;
        SetSelected(isSelected);
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= HandleInteractionDeviceChanged;
        _pointerHovered = false;
        SetOutlineVisible(false);
    }

    void HandleInteractionDeviceChanged(GameSettings.InteractionInputDevice _) => ApplyVisual();

    public void OnSelect(BaseEventData eventData) => SetSelected(true);

    public void OnDeselect(BaseEventData eventData) => SetSelected(false);

    public void OnPointerEnter(PointerEventData eventData)
    {
        _pointerHovered = true;
        ApplyVisual();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _pointerHovered = false;
        ApplyVisual();
    }

    void SetSelected(bool selected)
    {
        _selected = selected;
        ApplyVisual();
    }

    void ApplyVisual()
    {
        SetOutlineVisible(ShouldShowOutline());
    }

    void SetOutlineVisible(bool visible)
    {
        if (_outlineRoot != null)
            _outlineRoot.gameObject.SetActive(visible);
    }

    void EnsureOutlineFrame()
    {
        Transform existing = transform.Find(OutlineRootName);
        if (existing != null)
        {
            _outlineRoot = existing as RectTransform;
            SetOutlineVisible(false);
            return;
        }

        var rootGo = new GameObject(OutlineRootName, typeof(RectTransform));
        rootGo.layer = gameObject.layer;
        rootGo.transform.SetParent(transform, false);
        rootGo.transform.SetAsLastSibling();

        _outlineRoot = rootGo.GetComponent<RectTransform>();
        _outlineRoot.anchorMin = Vector2.zero;
        _outlineRoot.anchorMax = Vector2.one;
        _outlineRoot.offsetMin = new Vector2(-outlinePadding, -outlinePadding);
        _outlineRoot.offsetMax = new Vector2(outlinePadding, outlinePadding);

        float t = outlineThickness;
        CreateBar(_outlineRoot, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -t), Vector2.zero, outlineColor);
        CreateBar(_outlineRoot, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, t), outlineColor);
        CreateBar(_outlineRoot, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(t, 0f), outlineColor);
        CreateBar(_outlineRoot, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-t, 0f), Vector2.zero, outlineColor);

        SetOutlineVisible(false);
    }

    static void CreateBar(
        RectTransform parent,
        string barName,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 offsetMin,
        Vector2 offsetMax,
        Color color)
    {
        var barGo = new GameObject(barName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        barGo.layer = parent.gameObject.layer;
        barGo.transform.SetParent(parent, false);

        RectTransform barRect = barGo.GetComponent<RectTransform>();
        barRect.anchorMin = anchorMin;
        barRect.anchorMax = anchorMax;
        barRect.offsetMin = offsetMin;
        barRect.offsetMax = offsetMax;

        Image image = barGo.GetComponent<Image>();
        image.sprite = GetWhiteSprite();
        image.type = Image.Type.Simple;
        image.raycastTarget = false;
        image.color = color;
    }

    static Sprite GetWhiteSprite()
    {
        if (whiteSprite != null)
            return whiteSprite;

        Texture2D tex = Texture2D.whiteTexture;
        whiteSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, tex.width, tex.height),
            new Vector2(0.5f, 0.5f),
            100f);
        return whiteSprite;
    }

    bool ShouldShowOutline()
    {
        if (!UiCursorPolicy.ShouldUseMenuCursor())
            return false;

        if (InputDevicePreference.UsesGamepadInput() && UiInputMode.IsSelectionMode)
            return _selected;

        if (!InputDevicePreference.UsesGamepadInput())
            return _pointerHovered;

        return false;
    }
}
