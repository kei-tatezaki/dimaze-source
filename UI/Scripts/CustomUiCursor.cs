using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// OS カーソルの代わりに画面上へ独自カーソルを描画する。
/// Persistent 等に手置きし、cursorSprite を Inspector で割り当てる。
/// </summary>
[DefaultExecutionOrder(-800)]
[DisallowMultipleComponent]
public sealed class CustomUiCursor : MonoBehaviour
{
    public static CustomUiCursor Instance { get; private set; }

    /// <summary>Screen Space Overlay の実効上限付近。他 UI（フェード 55000 等）より常に手前。</summary>
    const int OverlaySortOrder = 32767;

    [Header("参照")]
    [SerializeField] GameObject overlayCanvasRoot;
    [SerializeField] RectTransform cursorRect;
    [SerializeField] Image cursorImage;

    [Header("見た目")]
    [SerializeField] Sprite cursorSprite;
    [SerializeField] bool useSpriteNativeSize = true;
    [SerializeField] Vector2 cursorVisualSize = new(32f, 32f);
    [SerializeField] Color cursorTint = Color.white;
    [SerializeField] bool tintCursorOnUiHover = true;
    [SerializeField] Color cursorHoverTint = new(0.45f, 0.92f, 1f, 1f);

    [Header("操作")]
    [SerializeField, Min(8f)] float gamepadMoveSpeedPixelsPerSecond = 2800f;
    [SerializeField, Min(8f)] float gamepadNavigateSpeedPixelsPerSecond = 2200f;
    [SerializeField, Min(0.01f)] float gamepadStickDeadzone = 0.15f;

    [Header("ホバー強調")]
    [SerializeField] bool amplifyHoverFeedback = true;
    [SerializeField, Min(1f)] float hoverScaleMultiplier = 1.07f;
    [SerializeField, Range(0.3f, 1f)] float hoverColorMultiplier = 0.62f;
    [SerializeField, Min(1f)] float hoverAlphaMultiplier = 2.5f;

    [Header("クリック")]
    [SerializeField] bool squashOnClick = true;
    [SerializeField, Range(0.5f, 1f)] float clickSquashScale = 0.82f;
    [SerializeField, Min(0.01f)] float clickSquashDurationSeconds = 0.07f;

    RectTransform _canvasRect;
    Vector3 _cursorRestLocalScale = Vector3.one;
    Coroutine _clickSquashRoutine;
    Vector2 _screenPosition;
    GameObject _lastHovered;
    Selectable _hoveredSelectable;
    Transform _hoveredTransform;
    Vector3 _hoveredOriginalLocalScale;
    Color _hoveredOriginalGraphicColor;
    bool _hasHoverVisualBaseline;
    readonly List<RaycastResult> _raycastResults = new();
    bool _visible;
    bool _uiInteractionMode;
    bool _preferGamepadPointer;
    bool _usesGamepadInput;
    bool _gamepadSelectionMode;

    // 押しっぱなしのドラッグ（スライダー・スクロールバー）用。
    PointerEventData _mousePointer;
    GameObject _mousePressTarget;
    GameObject _mouseDragTarget;
    bool _mouseDragging;

    public Vector2 ScreenPosition => _screenPosition;
    public bool IsGamepadSelectionMode => _gamepadSelectionMode;
    public bool IsVisible => _visible;
    public bool IsMenuVisible => _visible && _uiInteractionMode;

    public static CustomUiCursor EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        Instance = FindAnyObjectByType<CustomUiCursor>(FindObjectsInactive.Include);
        if (Instance == null)
        {
            Debug.LogWarning(
                "[CustomUiCursor] シーンに CustomUiCursor がありません。"
                + " PersistentAppRoot 等に配置し cursorSprite を割り当ててください。");
        }

        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveVisualRefs();
        ConfigureVisual();
        _screenPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        ClampScreenPositionToViewport();
        SyncGamepadInputModeFromSettings();
        UiCursorPolicy.ApplyForCurrentMode();
    }

    void OnEnable()
    {
        GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
    }

    void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        SyncGamepadInputModeFromSettings();
        UiCursorPolicy.ApplyForCurrentMode();
    }

    void SyncGamepadInputModeFromSettings()
    {
        _usesGamepadInput = InputDevicePreference.UsesGamepadInput();
        _preferGamepadPointer = _usesGamepadInput && !_gamepadSelectionMode && _uiInteractionMode;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Update()
    {
        // デバイス設定は GameSettings 側で自動切替されるので、毎フレーム読み直す。
        // ここを取りこぼすと**パッドに持ち替えてもカーソルが残る。**
        // 非表示のあいだも読む ―― 隠れている間に持ち替えられると、
        // 次に出したフレームで古い判定のまま表示してしまう。
        bool usesGamepadNow = InputDevicePreference.UsesGamepadInput();
        if (usesGamepadNow != _usesGamepadInput)
        {
            _usesGamepadInput = usesGamepadNow;
            if (_usesGamepadInput)
                ClearHover();
        }

        if (!_visible)
        {
            CancelMouseDrag();
            return;
        }

        bool hideForScreenFade = SceneTransitionScreenFade.Resolve()?.IsOpaque == true;
        RefreshCursorVisualVisibility(hideForScreenFade);
        if (hideForScreenFade)
            return;

        UpdatePointerSource();
        UpdateCursorTransform();

        if (_uiInteractionMode)
        {
            if (!_gamepadSelectionMode)
            {
                UpdateHoverTarget();
                PollMousePointer();
                PollGamepadSubmit();
                PollGamepadContextMenu();
            }
        }
        else
        {
            ClearHover();
        }
    }

    void LateUpdate()
    {
        if (UiCursorPolicy.IsCursorSuppressed)
        {
            // 演出カメラは SetCinematicBlock だけで始まり、カーソル側へ知らせが来ない。ここで隠す。
            if (_visible)
            {
                SetActiveForKeyboardMouse(false, false);
                Cursor.visible = false;
                Cursor.lockState = CursorLockMode.Locked;
            }
            return;
        }

        if (UiCursorPolicy.IsMoveMode)
        {
            if (!_visible || _uiInteractionMode)
                SetActiveForKeyboardMouse(true, uiInteractionMode: false);
        }
        else if (!InputDevicePreference.UsesGamepadInput())
        {
            if (!_visible || !_uiInteractionMode)
                SetActiveForKeyboardMouse(true, uiInteractionMode: true);
        }
        else if (UiCursorPolicy.ShouldUseMenuCursor() && (!_visible || !_uiInteractionMode))
        {
            SetActiveForKeyboardMouse(true, uiInteractionMode: true);
        }

        if (_visible && !UiCursorPolicy.IsMoveMode && Cursor.lockState != CursorLockMode.None)
            Cursor.lockState = CursorLockMode.None;
    }

    /// <summary>
    /// キーマウ Pointer モード: カーソル位置で UI を押す／引きずる／離す。
    /// EventSystem の leftClick は Pointer 時に切ってあるので、ここが唯一の経路。
    ///
    /// <para>
    /// 以前は押した瞬間に down→up→click をまとめて出していた。ボタンはそれで足りるが、
    /// **スライダーとスクロールバーが動かせなかった。** あれらは押したあとの drag で値が動くので、
    /// 押しっぱなしのあいだ drag を出し続ける必要がある。
    /// </para>
    ///
    /// <para>
    /// click は今までどおり<b>押した瞬間</b>に出す。離すまで待つ形にすると、
    /// 押した瞬間に閉じる・切り替わる既存のボタンの手応えが変わってしまうため。
    /// </para>
    /// </summary>
    void PollMousePointer()
    {
        if (_preferGamepadPointer)
        {
            CancelMouseDrag();
            return;
        }

        Mouse mouse = Mouse.current;
        if (mouse == null)
        {
            CancelMouseDrag();
            return;
        }

        if (mouse.leftButton.wasPressedThisFrame)
            BeginMousePress(_screenPosition);
        else if (mouse.leftButton.isPressed)
            UpdateMousePress(_screenPosition);

        if (mouse.leftButton.wasReleasedThisFrame)
            EndMousePress(_screenPosition);
    }

    void BeginMousePress(Vector2 screenPosition)
    {
        CancelMouseDrag();

        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        GameObject target = RaycastUiAt(screenPosition, out RaycastResult raycastResult);
        if (target == null)
            return;

        GameObject pressTarget = ResolveClickHandler(target)
            ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(target);

        var pointer = new PointerEventData(es)
        {
            position = screenPosition,
            pressPosition = screenPosition,
            button = PointerEventData.InputButton.Left,
            clickCount = 1,
            pointerEnter = pressTarget,
            pointerPress = pressTarget,
            rawPointerPress = target,
            pointerCurrentRaycast = raycastResult,
            pointerPressRaycast = raycastResult,
            useDragThreshold = true,
        };

        if (pressTarget != null)
        {
            ExecuteEvents.Execute(pressTarget, pointer, ExecuteEvents.pointerDownHandler);
            PlayClickSquash();
            ExecuteEvents.Execute(pressTarget, pointer, ExecuteEvents.pointerClickHandler);
        }

        // ドラッグの相手はクリックの相手と別。行の上で押してもスクロールは Scroll View が受ける。
        GameObject dragTarget = ExecuteEvents.GetEventHandler<IDragHandler>(target);
        pointer.pointerDrag = dragTarget;

        // スライダーはここで useDragThreshold を false にする（＝つまんだ瞬間から追従する）。
        if (dragTarget != null)
            ExecuteEvents.Execute(dragTarget, pointer, ExecuteEvents.initializePotentialDrag);

        _mousePointer = pointer;
        _mousePressTarget = pressTarget;
        _mouseDragTarget = dragTarget;
        _mouseDragging = false;
    }

    void UpdateMousePress(Vector2 screenPosition)
    {
        if (_mousePointer == null)
            return;

        _mousePointer.delta = screenPosition - _mousePointer.position;
        _mousePointer.position = screenPosition;

        if (_mouseDragTarget == null)
            return;

        if (!_mouseDragging && ShouldStartDrag(screenPosition))
        {
            _mouseDragging = true;
            _mousePointer.dragging = true;
            ExecuteEvents.Execute(_mouseDragTarget, _mousePointer, ExecuteEvents.beginDragHandler);
        }

        if (_mouseDragging)
            ExecuteEvents.Execute(_mouseDragTarget, _mousePointer, ExecuteEvents.dragHandler);
    }

    bool ShouldStartDrag(Vector2 screenPosition)
    {
        if (!_mousePointer.useDragThreshold)
            return true;

        EventSystem es = EventSystem.current;
        float threshold = es != null ? es.pixelDragThreshold : 10f;
        return (screenPosition - _mousePointer.pressPosition).sqrMagnitude >= threshold * threshold;
    }

    void EndMousePress(Vector2 screenPosition)
    {
        if (_mousePointer == null)
            return;

        _mousePointer.delta = screenPosition - _mousePointer.position;
        _mousePointer.position = screenPosition;

        if (_mouseDragging && _mouseDragTarget != null)
        {
            // 離した場所へ drop を届ける（標準の入力モジュールと同じく drop → endDrag の順）。
            // これが無いと、スキル画面や持ち物のドラッグ＆ドロップで「置いた先」が分からない（2026-10-08）
            GameObject under = RaycastUiAt(screenPosition, out RaycastResult dropRaycast);
            _mousePointer.pointerCurrentRaycast = dropRaycast;
            if (under != null)
                ExecuteEvents.ExecuteHierarchy(under, _mousePointer, ExecuteEvents.dropHandler);

            ExecuteEvents.Execute(_mouseDragTarget, _mousePointer, ExecuteEvents.endDragHandler);
        }

        if (_mousePressTarget != null)
            ExecuteEvents.Execute(_mousePressTarget, _mousePointer, ExecuteEvents.pointerUpHandler);

        ClearMousePressState();
    }

    /// <summary>離した通知だけ出して捨てる（パッドへ持ち替え・カーソルが消えたとき）。</summary>
    void CancelMouseDrag()
    {
        if (_mousePointer == null)
            return;

        if (_mouseDragging && _mouseDragTarget != null)
            ExecuteEvents.Execute(_mouseDragTarget, _mousePointer, ExecuteEvents.endDragHandler);

        if (_mousePressTarget != null)
            ExecuteEvents.Execute(_mousePressTarget, _mousePointer, ExecuteEvents.pointerUpHandler);

        ClearMousePressState();
    }

    void ClearMousePressState()
    {
        if (_mousePointer != null)
            _mousePointer.dragging = false;

        _mousePointer = null;
        _mousePressTarget = null;
        _mouseDragTarget = null;
        _mouseDragging = false;
    }

    void PlayClickSquash()
    {
        if (!squashOnClick || cursorRect == null)
            return;

        if (_clickSquashRoutine != null)
            StopCoroutine(_clickSquashRoutine);

        _clickSquashRoutine = StartCoroutine(ClickSquashRoutine());
    }

    IEnumerator ClickSquashRoutine()
    {
        Vector3 restScale = _cursorRestLocalScale;
        Vector3 pressedScale = restScale * clickSquashScale;
        float halfDuration = clickSquashDurationSeconds * 0.5f;

        float elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = halfDuration > 0f ? Mathf.Clamp01(elapsed / halfDuration) : 1f;
            cursorRect.localScale = Vector3.Lerp(restScale, pressedScale, t);
            yield return null;
        }

        elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = halfDuration > 0f ? Mathf.Clamp01(elapsed / halfDuration) : 1f;
            cursorRect.localScale = Vector3.Lerp(pressedScale, restScale, t);
            yield return null;
        }

        cursorRect.localScale = restScale;
        _clickSquashRoutine = null;
    }

    /// <summary>パッド選択式 UI 中はスティックカーソル移動・仮想クリックを止め、EventSystem ナビゲーションに任せる。</summary>
    public void SetGamepadSelectionMode(bool enabled)
    {
        _gamepadSelectionMode = enabled;

        if (enabled)
        {
            _preferGamepadPointer = false;
            ClearHover();
        }
        else
        {
            SyncGamepadInputModeFromSettings();
        }

        RefreshCursorVisualVisibility();
    }

    void RefreshCursorVisualVisibility(bool hideForScreenFade = false)
    {
        // パッド: Move モード（中央固定）以外はカーソル非表示。キーマウ: メニュー中は表示。
        // 選択式ナビ中は「今ここ」を枠が示すので、カーソルが残っていると指す物が二つになる。
        bool hideForGamepad = _gamepadSelectionMode || (_usesGamepadInput && _uiInteractionMode);
        bool showCursor = _visible
            && !hideForScreenFade
            && !hideForGamepad;

        if (overlayCanvasRoot != null)
            overlayCanvasRoot.SetActive(_visible && !hideForScreenFade);

        if (cursorRect != null)
            cursorRect.gameObject.SetActive(showCursor);
    }

    public void SetActiveForKeyboardMouse(bool visible, bool uiInteractionMode)
    {
        // LateUpdate から呼ばれる。ここで読み直さないと、表示に切り替わる最初の 1 フレームだけ
        // 古い判定でカーソルが出る（＝パッドなのに一瞬ちらつく）。
        _usesGamepadInput = InputDevicePreference.UsesGamepadInput();

        _visible = visible;
        _uiInteractionMode = visible && uiInteractionMode;

        if (!visible)
        {
            if (cursorRect != null)
                cursorRect.gameObject.SetActive(false);
            if (overlayCanvasRoot != null)
                overlayCanvasRoot.SetActive(false);
            ClearHover();
            _preferGamepadPointer = false;
            _gamepadSelectionMode = false;
            return;
        }

        if (overlayCanvasRoot != null)
            overlayCanvasRoot.SetActive(true);

        RefreshCursorVisualVisibility();

        _preferGamepadPointer = _usesGamepadInput && !_gamepadSelectionMode;
        if (_uiInteractionMode)
            SyncToMouseIfAvailable();
        else
            PinToScreenCenter();

        UpdateCursorTransform();
    }

    void PinToScreenCenter()
    {
        _screenPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        ClampScreenPositionToViewport();
    }

    void ResolveVisualRefs()
    {
        if (overlayCanvasRoot == null)
        {
            Transform foundCanvas = transform.Find("CustomUiCursorCanvas");
            if (foundCanvas != null)
                overlayCanvasRoot = foundCanvas.gameObject;
        }

        if (overlayCanvasRoot == null)
            EnsureRuntimeCursorHierarchy();

        if (overlayCanvasRoot == null)
            return;

        if (cursorRect == null)
        {
            Transform foundCursor = overlayCanvasRoot.transform.Find("CursorImage");
            if (foundCursor != null)
            {
                cursorRect = foundCursor as RectTransform;
                cursorImage = foundCursor.GetComponent<Image>();
            }
        }

        _canvasRect = overlayCanvasRoot.GetComponent<RectTransform>();
    }

    void EnsureRuntimeCursorHierarchy()
    {
        var canvasGo = new GameObject("CustomUiCursorCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(transform, false);

        overlayCanvasRoot = canvasGo;
        _canvasRect = canvasGo.GetComponent<RectTransform>();
        StretchRectToFullScreen(_canvasRect);

        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = OverlaySortOrder;
        canvas.pixelPerfect = false;

        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;

        var cursorGo = new GameObject("CursorImage", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        cursorGo.transform.SetParent(canvasGo.transform, false);
        cursorRect = cursorGo.GetComponent<RectTransform>();
        cursorImage = cursorGo.GetComponent<Image>();
        cursorRect.pivot = new Vector2(0.5f, 0.5f);
        cursorRect.anchorMin = new Vector2(0.5f, 0.5f);
        cursorRect.anchorMax = new Vector2(0.5f, 0.5f);
        cursorRect.anchoredPosition = Vector2.zero;
        overlayCanvasRoot.SetActive(false);
    }

    void ConfigureVisual()
    {
        if (overlayCanvasRoot == null || cursorRect == null || cursorImage == null)
        {
            Debug.LogError(
                "[CustomUiCursor] CustomUiCursorCanvas / CursorImage が未配置です。"
                + " PersistentAppRoot 配下に手置きするか、実行時に自動生成されます。",
                this);
            return;
        }

        if (cursorSprite == null)
            cursorSprite = CreateFallbackCursorSprite();

        Canvas canvas = overlayCanvasRoot.GetComponent<Canvas>();
        if (canvas != null)
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = OverlaySortOrder;
            canvas.pixelPerfect = false;
        }

        CanvasScaler scaler = overlayCanvasRoot.GetComponent<CanvasScaler>();
        if (scaler != null)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
        }

        if (_canvasRect != null)
        {
            StretchRectToFullScreen(_canvasRect);
            if (_canvasRect.localScale == Vector3.zero)
                _canvasRect.localScale = Vector3.one;
        }

        overlayCanvasRoot.transform.SetAsLastSibling();
        cursorRect.sizeDelta = ResolveVisualSize();
        cursorRect.pivot = GetSpriteNormalizedPivot(cursorSprite);
        cursorImage.raycastTarget = false;
        cursorImage.preserveAspect = true;
        cursorImage.color = cursorTint;
        cursorImage.sprite = cursorSprite;
        _cursorRestLocalScale = cursorRect.localScale;
    }

    static void StretchRectToFullScreen(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    Vector2 ResolveVisualSize()
    {
        if (useSpriteNativeSize && cursorSprite != null)
            return cursorSprite.rect.size;

        return cursorVisualSize;
    }

    static Vector2 GetSpriteNormalizedPivot(Sprite sprite)
    {
        if (sprite == null)
            return new Vector2(0.5f, 0.5f);

        Vector2 size = sprite.rect.size;
        if (size.x <= 0f || size.y <= 0f)
            return new Vector2(0.5f, 0.5f);

        return new Vector2(sprite.pivot.x / size.x, sprite.pivot.y / size.y);
    }

    void UpdatePointerSource()
    {
        if (!_uiInteractionMode)
        {
            PinToScreenCenter();
            return;
        }

        if (_gamepadSelectionMode)
            return;

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            _preferGamepadPointer = false;
            _screenPosition = mouse.position.ReadValue();
            ClampScreenPositionToViewport();
            return;
        }

        _preferGamepadPointer = _usesGamepadInput;

        Vector2 moveInput = Vector2.zero;

        Gamepad gp = Gamepad.current;
        if (gp != null)
        {
            Vector2 rightStick = gp.rightStick.ReadValue();
            if (rightStick.sqrMagnitude >= gamepadStickDeadzone * gamepadStickDeadzone)
                moveInput = rightStick;
        }

        InputAction navigate = ProjectInputActions.UiNavigate;
        if (navigate != null)
        {
            Vector2 navigateInput = navigate.ReadValue<Vector2>();
            if (navigateInput.sqrMagnitude >= gamepadStickDeadzone * gamepadStickDeadzone)
            {
                if (moveInput.sqrMagnitude < navigateInput.sqrMagnitude)
                    moveInput = navigateInput;
            }
        }

        if (moveInput.sqrMagnitude < gamepadStickDeadzone * gamepadStickDeadzone)
            return;

        float speed = moveInput.sqrMagnitude > 0.5f
            ? gamepadMoveSpeedPixelsPerSecond
            : gamepadNavigateSpeedPixelsPerSecond;
        _screenPosition += moveInput * speed * GameSettings.LookSensitivity * Time.unscaledDeltaTime;
        ClampScreenPositionToViewport();
    }

    public void SnapToScreenPosition(Vector2 screenPosition)
    {
        _screenPosition = screenPosition;
        ClampScreenPositionToViewport();
        UpdateCursorTransform();
    }

    public void SnapToMouse()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        SnapToScreenPosition(mouse.position.ReadValue());
    }

    public void SnapToRectTransform(RectTransform rectTransform)
    {
        if (rectTransform == null)
            return;

        Camera cam = null;
        Canvas canvas = rectTransform.GetComponentInParent<Canvas>();
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            cam = canvas.worldCamera;

        Vector3[] corners = new Vector3[4];
        rectTransform.GetWorldCorners(corners);
        Vector2 center = RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) * 0.5f);
        SnapToScreenPosition(center);
    }

    void ClampScreenPositionToViewport()
    {
        Vector2 size = ResolveVisualSize();
        Vector2 pivot = GetSpriteNormalizedPivot(cursorSprite);

        float minX = pivot.x * size.x;
        float maxX = Screen.width - (1f - pivot.x) * size.x;
        float minY = pivot.y * size.y;
        float maxY = Screen.height - (1f - pivot.y) * size.y;

        if (maxX < minX)
        {
            minX = 0f;
            maxX = Screen.width;
        }

        if (maxY < minY)
        {
            minY = 0f;
            maxY = Screen.height;
        }

        _screenPosition.x = Mathf.Clamp(_screenPosition.x, minX, maxX);
        _screenPosition.y = Mathf.Clamp(_screenPosition.y, minY, maxY);
    }

    void SyncToMouseIfAvailable()
    {
        if (_preferGamepadPointer)
            return;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        _screenPosition = mouse.position.ReadValue();
        ClampScreenPositionToViewport();
    }

    void UpdateCursorTransform()
    {
        if (cursorRect == null || _canvasRect == null)
            return;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRect,
                _screenPosition,
                null,
                out Vector2 localPoint))
        {
            cursorRect.localPosition = localPoint;
        }
    }

    void PollGamepadSubmit()
    {
        if (!_preferGamepadPointer)
            return;

        InputAction submit = ProjectInputActions.UiSubmit;
        if (submit == null || !submit.WasPerformedThisFrame())
            return;

        if (_lastHovered != null)
            SimulatePointerClick(_screenPosition);
    }

    void PollGamepadContextMenu()
    {
        if (!_preferGamepadPointer)
            return;

        Gamepad gp = Gamepad.current;
        if (gp == null || !gp.buttonNorth.wasPressedThisFrame)
            return;

        GameObject target = RaycastUiAt(_screenPosition, out RaycastResult raycastResult);
        if (target == null)
            return;

        var pointer = CreatePointerEventData(EventSystem.current, _screenPosition, raycastResult, target);
        pointer.button = PointerEventData.InputButton.Right;
        ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerDownHandler);

        // down だけ撃って up を撃たないと、押した見た目を持つ相手が**押されたまま固まる。**
        ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerUpHandler);
    }

    void UpdateHoverTarget()
    {
        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        GameObject hit = RaycastUiAt(_screenPosition, out RaycastResult raycastResult);

        // レイキャストが当たるのは Label や Underline といった**子**であることが多い。
        // そこに直接 enter/exit を撃つと、ハンドラを持つ親の Button まで届かない。
        // （設定タブがホバーで光らなかったのはこれ。Unity 標準は ExecuteHierarchy で親を辿る。）
        GameObject hoverHandler = ResolveHoverHandler(hit);
        if (hoverHandler == _lastHovered)
            return;

        if (_lastHovered != null)
        {
            var exitPointer = CreatePointerEventData(es, _screenPosition, raycastResult, hoverHandler);
            ExecuteEvents.ExecuteHierarchy(_lastHovered, exitPointer, ExecuteEvents.pointerExitHandler);
            RestoreHoverAmplify();
        }

        _lastHovered = hoverHandler;
        UpdateCursorHoverTint(IsInteractableHoverTarget(hit));
        if (_lastHovered == null)
            return;

        if (amplifyHoverFeedback && IsInteractableHoverTarget(_lastHovered))
            CaptureHoverVisualBaseline(_lastHovered);

        var enterPointer = CreatePointerEventData(es, _screenPosition, raycastResult, _lastHovered);
        ExecuteEvents.ExecuteHierarchy(_lastHovered, enterPointer, ExecuteEvents.pointerEnterHandler);
        ApplyHoverAmplify(_lastHovered);
    }

    /// <summary>
    /// ホバーの相手を「ハンドラを持つ側」に寄せる。
    ///
    /// <para>
    /// 当たった子（Label 等）のままだと、Button 上を動き回るたびに子をまたいで
    /// exit/enter が連発する。**光ってはすぐ消える**ので、押せる物に見えない。
    /// </para>
    /// </summary>
    static GameObject ResolveHoverHandler(GameObject hit)
    {
        if (hit == null)
            return null;

        GameObject handler = ExecuteEvents.GetEventHandler<IPointerEnterHandler>(hit);
        if (handler != null)
            return handler;

        Selectable selectable = hit.GetComponentInParent<Selectable>();
        return selectable != null ? selectable.gameObject : hit;
    }

    void ClearHover()
    {
        if (_lastHovered == null)
            return;

        EventSystem es = EventSystem.current;
        if (es != null)
        {
            var pointer = CreatePointerEventData(es, _screenPosition, default, null);
            ExecuteEvents.ExecuteHierarchy(_lastHovered, pointer, ExecuteEvents.pointerExitHandler);
        }

        RestoreHoverAmplify();

        _lastHovered = null;
        UpdateCursorHoverTint(false);
    }

    void CaptureHoverVisualBaseline(GameObject target)
    {
        _hasHoverVisualBaseline = false;
        _hoveredSelectable = null;
        _hoveredTransform = null;

        if (target == null)
            return;

        Button button = target.GetComponent<Button>();
        if (button == null || !button.IsInteractable())
            return;

        if (button.GetComponent<UiGamepadSelectionFeedback>() != null || button.GetComponent<IUiHoverVisualOwner>() != null)
            return;

        _hoveredSelectable = button;
        _hoveredTransform = button.transform;
        _hoveredOriginalLocalScale = _hoveredTransform.localScale;

        Graphic graphic = button.targetGraphic;
        if (graphic == null)
            return;

        _hoveredOriginalGraphicColor = graphic.color;
        _hasHoverVisualBaseline = true;
    }

    void UpdateCursorHoverTint(bool overInteractable)
    {
        if (cursorImage == null || !tintCursorOnUiHover)
            return;

        cursorImage.color = overInteractable ? cursorHoverTint : cursorTint;
    }

    static bool IsInteractableHoverTarget(GameObject target)
    {
        if (target == null)
            return false;

        Selectable selectable = target.GetComponentInParent<Selectable>();
        if (selectable != null && selectable.IsInteractable())
            return true;

        return target.GetComponentInParent<IPointerClickHandler>() != null;
    }

    static bool IsClickableUiTarget(GameObject target)
    {
        if (target == null)
            return false;

        Selectable selectable = target.GetComponentInParent<Selectable>();
        if (selectable != null && selectable.IsInteractable())
            return true;

        return target.GetComponentInParent<IPointerClickHandler>() != null;
    }

    PointerEventData CreatePointerEventData(
        EventSystem es,
        Vector2 screenPosition,
        RaycastResult raycastResult,
        GameObject pointerEnter)
    {
        var pointer = new PointerEventData(es)
        {
            position = screenPosition,
            pointerEnter = pointerEnter,
        };

        if (raycastResult.gameObject != null)
            pointer.pointerCurrentRaycast = raycastResult;

        return pointer;
    }

    void ApplyHoverAmplify(GameObject target)
    {
        if (!amplifyHoverFeedback || target == null)
            return;

        Button button = target.GetComponent<Button>();
        if (button == null || !button.IsInteractable())
            return;

        if (button.GetComponent<UiGamepadSelectionFeedback>() != null || button.GetComponent<IUiHoverVisualOwner>() != null)
            return;

        if (_hoveredTransform != null)
            _hoveredTransform.localScale = _hoveredOriginalLocalScale * hoverScaleMultiplier;

        Graphic graphic = button.targetGraphic;
        if (graphic == null)
            return;

        Color baseColor = button.colors.normalColor;
        Color hoverColor = baseColor;
        hoverColor.r *= hoverColorMultiplier;
        hoverColor.g *= hoverColorMultiplier;
        hoverColor.b *= hoverColorMultiplier;
        hoverColor.a = Mathf.Min(1f, baseColor.a * hoverAlphaMultiplier);
        graphic.color = hoverColor;
    }

    void RestoreHoverAmplify()
    {
        if (_hoveredTransform != null)
        {
            _hoveredTransform.localScale = _hoveredOriginalLocalScale;
            _hoveredTransform = null;
        }

        if (_hasHoverVisualBaseline && _hoveredSelectable != null)
        {
            Graphic graphic = _hoveredSelectable.targetGraphic;
            if (graphic != null)
                graphic.color = _hoveredOriginalGraphicColor;
        }

        _hoveredSelectable = null;
        _hasHoverVisualBaseline = false;
    }

    GameObject RaycastUiAt(Vector2 screenPosition) =>
        RaycastUiAt(screenPosition, out _);

    GameObject RaycastUiAt(Vector2 screenPosition, out RaycastResult topResult)
    {
        topResult = default;
        EventSystem es = EventSystem.current;
        if (es == null)
            return null;

        var pointer = new PointerEventData(es) { position = screenPosition };
        _raycastResults.Clear();
        es.RaycastAll(pointer, _raycastResults);

        GameObject fallback = null;
        RaycastResult fallbackResult = default;

        for (int i = 0; i < _raycastResults.Count; i++)
        {
            RaycastResult result = _raycastResults[i];
            GameObject go = result.gameObject;
            if (go == null || go.GetComponentInParent<Graphic>() == null)
                continue;

            if (fallback == null)
            {
                fallback = go;
                fallbackResult = result;
            }

            if (!IsClickableUiTarget(go))
                continue;

            topResult = result;
            return go;
        }

        if (fallback == null)
            return null;

        topResult = fallbackResult;
        return fallback;
    }

    public static void SimulatePointerClick(Vector2 screenPosition)
    {
        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        CustomUiCursor cursor = Instance ?? EnsureInstance();
        if (cursor == null)
            return;

        GameObject target = cursor.RaycastUiAt(screenPosition, out RaycastResult raycastResult);
        if (target == null)
            return;

        GameObject clickHandler = ResolveClickHandler(target);
        if (clickHandler == null)
            return;

        var pointer = new PointerEventData(es)
        {
            position = screenPosition,
            button = PointerEventData.InputButton.Left,
            clickCount = 1,
            pressPosition = screenPosition,
            pointerEnter = clickHandler,
            pointerPress = clickHandler,
            rawPointerPress = target,
            pointerCurrentRaycast = raycastResult,
        };

        ExecuteEvents.Execute(clickHandler, pointer, ExecuteEvents.pointerDownHandler);
        cursor.PlayClickSquash();
        ExecuteEvents.Execute(clickHandler, pointer, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(clickHandler, pointer, ExecuteEvents.pointerClickHandler);
    }

    /// <summary>
    /// ネストした子 Button（Play (1) 等）より、外側の親 Button を優先する。
    /// </summary>
    static GameObject ResolveClickHandler(GameObject target)
    {
        if (target == null)
            return null;

        Button outermost = null;
        Transform current = target.transform;
        while (current != null)
        {
            Button button = current.GetComponent<Button>();
            if (button != null && button.isActiveAndEnabled && button.IsInteractable())
                outermost = button;

            current = current.parent;
        }

        if (outermost != null)
            return outermost.gameObject;

        GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
        if (handler != null)
            return handler;

        Selectable selectable = target.GetComponentInParent<Selectable>();
        return selectable != null && selectable.IsInteractable() ? selectable.gameObject : null;
    }

    static Sprite CreateFallbackCursorSprite()
    {
        const int size = 24;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool inCross = x == size / 2 || y == size / 2;
                bool inTip = x >= size - 4 && y <= 4;
                pixels[y * size + x] = (inCross || inTip)
                    ? new Color32(255, 255, 255, 255)
                    : new Color32(0, 0, 0, 0);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        texture.filterMode = FilterMode.Bilinear;
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}
