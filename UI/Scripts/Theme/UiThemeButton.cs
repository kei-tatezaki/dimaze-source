using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// UiTheme（墨の地・真鍮の細い枠・明朝の見出し）のボタン。2026-10-13
/// タイトルのお知らせパネルとバックパックのタブに合わせた見た目を、拠点・設定・メニューのボタンにも使う。
///
///   板（plate）… UiPlateCham を色で染める
///   枠（frame）… UiFrameCham。乗せる／パッドで選ぶと明るい真鍮になる
///   文字（label）
///
/// 状態: ふだん / 乗せた・選んだ（hot）/ 押している / 押せない / 選択中のタブ（current）。
/// 拡大はしない（隣の UI に被るため）。押したときの縮みは UiButtonClickPunch が中央から行う。
/// Button の Transition は None にしておく（色をこのクラスが持つ）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Selectable))]
public sealed class UiThemeButton : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler,
    IPointerDownHandler, IPointerUpHandler, IUiHoverVisualOwner
{
    public enum Variant
    {
        /// <summary>墨の板に真鍮の枠。ほとんどのボタン。</summary>
        Normal,
        /// <summary>真鍮の板。決定・購入など、押してほしい 1 つ。</summary>
        Accent,
        /// <summary>地を薄くした控えめなボタン（閉じる×など）。</summary>
        Quiet,
    }

    public Variant variant = Variant.Normal;
    public Image plate;
    public Image frame;
    public TMP_Text label;

    [Tooltip("タブの「いま開いている」。ApplyTabSelection などから SetCurrent で切り替える")]
    [SerializeField] bool current;

    Selectable _selectable;
    bool _hover;
    bool _selected;
    bool _pressed;
    bool _lastInteractable = true;

    public bool Current => current;

    void Awake()
    {
        _selectable = GetComponent<Selectable>();
        if (_selectable != null)
            _selectable.transition = Selectable.Transition.None;
    }

    void OnEnable()
    {
        _hover = false;
        _pressed = false;
        _selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
        Apply();
    }

    void LateUpdate()
    {
        // interactable は外から切り替わる（買えない・端まで来た など）。変わったときだけ塗り直す。
        bool interactable = IsInteractable();
        if (interactable != _lastInteractable)
            Apply();
    }

    public void SetCurrent(bool value)
    {
        if (current == value)
            return;
        current = value;
        Apply();
    }

    public void OnPointerEnter(PointerEventData eventData) { _hover = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { _hover = false; _pressed = false; Apply(); }
    public void OnSelect(BaseEventData eventData) { _selected = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { _selected = false; Apply(); }
    public void OnPointerDown(PointerEventData eventData) { _pressed = true; Apply(); }
    public void OnPointerUp(PointerEventData eventData) { _pressed = false; Apply(); }

    bool IsInteractable() => _selectable == null || _selectable.IsInteractable();

    /// <summary>今の状態で板・枠・文字を塗る。エディタで焼くときも呼ぶ（ふだんの色になる）。</summary>
    public void Apply()
    {
        bool interactable = IsInteractable();
        _lastInteractable = interactable;
        bool hot = interactable && (_hover || _selected);
        bool pressed = interactable && _pressed;

        Color plateColor, frameColor, labelColor;
        switch (variant)
        {
            case Variant.Accent:
                plateColor = pressed ? UiTheme.BrassDim : hot ? UiTheme.BrassLight : UiTheme.Brass;
                frameColor = hot ? UiTheme.TextStrong : UiTheme.BrassLight;
                labelColor = UiTheme.TextOnBrass;
                break;

            case Variant.Quiet:
                plateColor = pressed ? UiTheme.Ink : hot ? UiTheme.SurfaceLight : UiTheme.WithAlpha(UiTheme.Surface, 0.72f);
                frameColor = hot ? UiTheme.BrassLight : UiTheme.WithAlpha(UiTheme.BrassDim, 0.8f);
                labelColor = hot ? UiTheme.BrassLight : UiTheme.TextSub;
                break;

            default:
                if (current)
                {
                    plateColor = pressed ? UiTheme.Ink : Color.Lerp(UiTheme.Surface, UiTheme.BrassDeep, hot ? 0.75f : 0.6f);
                    frameColor = UiTheme.BrassLight;
                    labelColor = UiTheme.BrassLight;
                }
                else
                {
                    plateColor = pressed ? UiTheme.Ink : hot ? UiTheme.SurfaceLight : UiTheme.WithAlpha(UiTheme.Surface, 0.94f);
                    frameColor = hot ? UiTheme.BrassLight : UiTheme.BrassDim;
                    labelColor = hot ? UiTheme.BrassLight : UiTheme.TextBody;
                }
                break;
        }

        if (!interactable)
        {
            plateColor = UiTheme.WithAlpha(plateColor, plateColor.a * 0.5f);
            frameColor = UiTheme.WithAlpha(UiTheme.BrassDeep, 0.6f);
            labelColor = UiTheme.TextMuted;
        }

        if (plate != null) plate.color = plateColor;
        if (frame != null) frame.color = frameColor;
        if (label != null) label.color = labelColor;
    }
}
