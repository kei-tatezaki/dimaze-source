using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// 設定行 1 行分。パッド ↑↓ は行単位で移動し、左右入力を Slider / ToggleGroupUI に転送する。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsRowNav : Selectable
{
    [Header("Row Controls")]
    [SerializeField] SettingsToggleGroupUI toggleGroupUI;
    [SerializeField] Slider slider;

    [Header("Visual Feedback")]
    [Tooltip("選択時に色が変わる背景 Image を指定")]
    [SerializeField] Image highlightImage;
    [SerializeField] Color normalColor = new Color(1f, 1f, 1f, 0f);
    [SerializeField] Color selectedColor = new Color(1f, 1f, 1f, 0.18f);
    [Tooltip("マウスを乗せたときの色。選択中の色より弱く。")]
    [SerializeField] Color hoverColor = new Color(1f, 1f, 1f, 0.10f);

    bool _hovered;

    public Selectable GetRowFocusSelectable() => this;

    protected override void OnEnable()
    {
        base.OnEnable();
        SetHighlight(false);
    }

    public override void OnSelect(BaseEventData eventData)
    {
        base.OnSelect(eventData);
        RefreshHighlight();
        // マウスで押したときは寄せない（UiScrollIntoViewOnSelect と同じ理由）
        if (eventData is not PointerEventData)
            ScrollToView();
    }

    public override void OnDeselect(BaseEventData eventData)
    {
        base.OnDeselect(eventData);
        RefreshHighlight();
    }

    // マウスでも行が光るようにする。キーコンフィグのセルはホバーで明るくなるのに、
    // スライダーの行だけ無反応だと「押せない物」に見える。
    public override void OnPointerEnter(PointerEventData eventData)
    {
        base.OnPointerEnter(eventData);
        _hovered = true;
        RefreshHighlight();
    }

    public override void OnPointerExit(PointerEventData eventData)
    {
        base.OnPointerExit(eventData);
        _hovered = false;
        RefreshHighlight();
    }

    // ── ハイライト ──────────────────────────────────────────
    void SetHighlight(bool selected)
    {
        _hovered = false;
        if (highlightImage == null) return;
        highlightImage.color = selected ? selectedColor : normalColor;
    }

    /// <summary>選択 ＞ ホバー ＞ 通常 の順で決める。通常色は行の縞模様そのもの。</summary>
    void RefreshHighlight()
    {
        if (highlightImage == null) return;

        bool selected = EventSystem.current != null
            && EventSystem.current.currentSelectedGameObject == gameObject;

        highlightImage.color = selected ? selectedColor : (_hovered ? hoverColor : normalColor);
    }

    // ── パッド入力の転送 ───────────────────────────────────
    public override void OnMove(AxisEventData eventData)
    {
        switch (eventData.moveDir)
        {
            case MoveDirection.Left:
                if (!UsesHeldStickForSlider)
                    HandleLR(-1);
                break;
            case MoveDirection.Right:
                if (!UsesHeldStickForSlider)
                    HandleLR(1);
                break;
            default:
                base.OnMove(eventData); // Up / Down は標準の行移動に任せる
                break;
        }
    }

    // ── スライダーの「倒しっぱなし」入力 ─────────────────────
    //
    // EventSystem の Move イベントは**キーリピート**なので、初回入力から次までに
    // 待ちが入り、スティックを倒し続けても音量がカクカクとしか動かない。
    // マウスのドラッグに相当する連続操作をパッドでも出すため、
    // 選択中の行だけ毎フレーム軸を読んで直接動かす。
    [Header("Slider Hold Input")]
    [Tooltip("倒した瞬間に動く量（最小〜最大の比）")]
    [SerializeField] float sliderStep = 0.05f;
    [Tooltip("倒しっぱなしで連続変化に入るまでの秒数")]
    [SerializeField] float sliderHoldDelay = 0.3f;
    [Tooltip("連続変化の速さ（最小〜最大の比／秒）")]
    [SerializeField] float sliderHoldRate = 0.7f;
    [Tooltip("スティックがこの値を超えたら入力とみなす")]
    [SerializeField] float stickDeadzone = 0.4f;

    int _holdDir;
    float _holdTime;

    /// <summary>スライダー行かつ軸を直接読める環境なら、Move イベントは使わない。</summary>
    bool UsesHeldStickForSlider
    {
        get
        {
#if ENABLE_INPUT_SYSTEM
            return slider != null;
#else
            return false;
#endif
        }
    }

    void Update()
    {
        if (!UsesHeldStickForSlider || !IsRowFocused())
        {
            _holdDir = 0;
            _holdTime = 0f;
            return;
        }

        int dir = ReadHorizontalAxis();
        if (dir == 0)
        {
            _holdDir = 0;
            _holdTime = 0f;
            return;
        }

        if (dir != _holdDir)
        {
            // 倒した瞬間に 1 段階。これが無いと「ちょっとだけ」動かせない。
            _holdDir = dir;
            _holdTime = 0f;
            ApplySliderDelta(dir * sliderStep);
            return;
        }

        _holdTime += Time.unscaledDeltaTime;
        if (_holdTime < sliderHoldDelay)
            return;

        // 設定画面は timeScale=0 で開くので unscaled で進める。
        ApplySliderDelta(dir * sliderHoldRate * Time.unscaledDeltaTime);
    }

    bool IsRowFocused() =>
        EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;

    void ApplySliderDelta(float ratio)
    {
        if (slider == null)
            return;

        float range = slider.maxValue - slider.minValue;
        slider.value = Mathf.Clamp(slider.value + range * ratio, slider.minValue, slider.maxValue);
    }

    int ReadHorizontalAxis()
    {
#if ENABLE_INPUT_SYSTEM
        float x = 0f;

        var pad = UnityEngine.InputSystem.Gamepad.current;
        if (pad != null)
        {
            x = pad.leftStick.x.ReadValue();
            if (Mathf.Abs(x) < 0.01f)
            {
                if (pad.dpad.left.isPressed) x = -1f;
                else if (pad.dpad.right.isPressed) x = 1f;
            }
        }

        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard != null && Mathf.Abs(x) < 0.01f)
        {
            if (keyboard.leftArrowKey.isPressed || keyboard.aKey.isPressed) x = -1f;
            else if (keyboard.rightArrowKey.isPressed || keyboard.dKey.isPressed) x = 1f;
        }

        return Mathf.Abs(x) < stickDeadzone ? 0 : (x > 0f ? 1 : -1);
#else
        return 0;
#endif
    }

    void HandleLR(int dir)
    {
        if (slider != null)
        {
            // 範囲の 5% ずつ変化
            float step = (slider.maxValue - slider.minValue) * 0.05f;
            slider.value = Mathf.Clamp(slider.value + step * dir, slider.minValue, slider.maxValue);
            return;
        }
        if (toggleGroupUI != null)
        {
            if (dir > 0) toggleGroupUI.SelectNext();
            else         toggleGroupUI.SelectPrevious();
            return;
        }

        CycleOptionButtons(dir);
    }

    /// <summary>
    /// Slider も ToggleGroupUI も持たない行（言語・操作デバイスなど）の左右。
    ///
    /// <para>
    /// これらの行は選択肢を素の Button で並べていて、行には何も紐付いていない。
    /// 行が移動単位になった以上、ここで受け止めないと**左右を押しても何も起きない**
    /// ＝ パッドから言語も操作デバイスも変えられない。
    /// どれが選ばれているかは見た目からは読めないので、行の中身に答えさせる
    /// （<see cref="ISettingsOptionRow"/>）。
    /// </para>
    /// </summary>
    void CycleOptionButtons(int dir)
    {
        if (_optionRow == null)
            _optionRow = GetComponentInChildren<ISettingsOptionRow>(true);

        if (_optionRow == null)
            return;

        int count = _optionRow.OptionCount;
        if (count < 2)
            return;

        int next = _optionRow.ActiveOptionIndex + dir;

        // 端では止める。回り込むと押すたびに戻ってきて、選べた手応えが無い。
        if (next < 0 || next >= count)
            return;

        _optionRow.SelectOption(next);
    }

    ISettingsOptionRow _optionRow;

    // ── スクロール追従 ─────────────────────────────────────
    void ScrollToView()
    {
        ScrollRect scrollRect = GetComponentInParent<ScrollRect>();
        if (scrollRect == null) return;

        RectTransform rowRect      = (RectTransform)transform;
        RectTransform contentRect  = scrollRect.content;
        RectTransform viewportRect = scrollRect.viewport;

        Vector3 localPos  = contentRect.InverseTransformPoint(rowRect.position);
        float rowTop      = localPos.y + rowRect.rect.height * (1f - rowRect.pivot.y);
        float rowBottom   = localPos.y - rowRect.rect.height * rowRect.pivot.y;

        float contentY    = contentRect.anchoredPosition.y;
        float vpTop       = -contentY;
        float vpBottom    = vpTop - viewportRect.rect.height;

        if (rowTop > vpTop)
        {
            contentRect.anchoredPosition += new Vector2(0, rowTop - vpTop);
        }
        else if (rowBottom < vpBottom)
        {
            contentRect.anchoredPosition += new Vector2(0, rowBottom - vpBottom);
        }
    }

#if UNITY_EDITOR
    public void EditorBind(SettingsToggleGroupUI control, Slider rowSlider = null)
    {
        toggleGroupUI = control;
        slider = rowSlider;
    }
#endif
}
