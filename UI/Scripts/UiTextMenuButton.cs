using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// スプライト背景なしのテキストメニューボタン。シーン上の Button に手置きする。
/// ホバー / 選択 / 押下はポインターイベントで判定する。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class UiTextMenuButton : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler,
    IPointerDownHandler,
    IPointerUpHandler,
    ISelectHandler,
    IDeselectHandler
{
    const string HoverPrefix = "> ";

    [SerializeField] TextMeshProUGUI label;
    [SerializeField] Color normalColor = new(0.78f, 0.78f, 0.78f, 1f);
    [SerializeField] Color highlightColor = Color.white;
    [SerializeField] Color pressedColor = new(0.62f, 0.88f, 1f, 1f);
    [SerializeField] Color disabledColor = new(0.42f, 0.42f, 0.42f, 0.55f);
    [SerializeField] bool useHoverPrefix = true;
    [SerializeField] bool useUnderlineOnHover = true;

    Button _button;
    LocalizedText _localized;
    string _baseText = string.Empty;
    bool _hovered;
    bool _pressed;
    bool _selected;

    void Awake()
    {
        _button = GetComponent<Button>();
        if (label == null)
            label = GetComponentInChildren<TextMeshProUGUI>(true);

        ResolveLocalizedSource();
    }

    void OnEnable()
    {
        ResolveLocalizedSource();

        GameSettings.LanguageChanged += HandleLanguageChanged;
        if (_localized != null)
            _localized.TextRefreshed += HandleLocalizedTextRefreshed;

        RefreshBaseText();
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        if (_localized != null)
            _localized.TextRefreshed -= HandleLocalizedTextRefreshed;

        _hovered = false;
        _pressed = false;
        _selected = false;
        ApplyVisual();
    }

    void ResolveLocalizedSource()
    {
        if (label == null)
        {
            _localized = null;
            return;
        }

        if (_localized == null || _localized.gameObject != label.gameObject)
            _localized = label.GetComponent<LocalizedText>();
    }

    void HandleLanguageChanged(GameLanguage _) => RefreshBaseText();

    /// <summary>LocalizedText がラベルを書き換えた直後。ホバー装飾を付け直す。</summary>
    void HandleLocalizedTextRefreshed(LocalizedText _) => RefreshBaseText();

    public void RefreshBaseText()
    {
        if (label == null)
        {
            _baseText = string.Empty;
            return;
        }

        // ラベルの現在値をキャッシュすると、LocalizedText より先に OnEnable が走る親側では
        // シーンに焼かれた旧言語の文字列を掴んでしまう（ホバーで日本語に戻る原因）。
        // LocalizedText があるときはキーから直接引く。
        ResolveLocalizedSource();
        string localized = _localized != null ? _localized.ResolveText() : null;

        _baseText = !string.IsNullOrEmpty(localized)
            ? localized
            : StripHoverPrefix(label.text);

        ApplyVisual();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!InputDevicePreference.UsesGamepadInput())
        {
            UiEventSystemUtility.ClearSelected();
            _hovered = true;
            ApplyVisual();
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (!InputDevicePreference.UsesGamepadInput())
        {
            _hovered = false;
            _pressed = false;
            ApplyVisual();
        }
    }

    public void OnSelect(BaseEventData eventData)
    {
        _selected = true;
        ApplyVisual();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        _selected = false;
        ApplyVisual();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        _pressed = true;
        ApplyVisual();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        _pressed = false;
        ApplyVisual();
    }

    void ApplyVisual()
    {
        if (label == null || _button == null)
            return;

        if (!_button.interactable)
        {
            label.color = disabledColor;
            label.fontStyle = FontStyles.Normal;
            label.text = _baseText;
            return;
        }

        bool gamepad = InputDevicePreference.UsesGamepadInput();
        bool showActiveStyle = _pressed || (gamepad ? _selected : _hovered);

        label.color = _pressed ? pressedColor : showActiveStyle ? highlightColor : normalColor;
        label.fontStyle = FontStyles.Normal;
        if (useUnderlineOnHover && showActiveStyle)
            label.fontStyle |= FontStyles.Underline;
        if (gamepad && _selected)
            label.fontStyle |= FontStyles.Bold;
        label.text = useHoverPrefix && showActiveStyle ? HoverPrefix + _baseText : _baseText;
    }

    string StripHoverPrefix(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        if (useHoverPrefix && text.StartsWith(HoverPrefix))
            return text.Substring(HoverPrefix.Length);

        return text;
    }
}
